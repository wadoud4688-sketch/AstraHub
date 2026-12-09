using Microsoft.Win32;

namespace AstraHub.Core;

/// <summary>
/// Caractéristiques annoncées par l'écran lui-même (EDID) : nom, couleurs primaires (CIE xy) et luminances HDR. Elles ne
/// dépendent pas des profils de couleur posés dans Windows, contrairement à ce que DXGI rapporte aux jeux.
/// Luminances : null si l'écran ne les donne pas.
/// </summary>
public record EdidInfo(string Model, double[] Red, double[] Green, double[] Blue, double[] White, bool Pq, double? MaxNits, double? MaxAverageNits, double? MinNits);

public static class Edid
{
    /// <summary>EDID d'un écran d'après son chemin Windows (\\?\DISPLAY#ABC1234#5&amp;…#{…}), lu dans le registre. Lecture seule.</summary>
    public static byte[]? Read(string monitorPath)
    {
        try
        {
            var parts = monitorPath.Split('#');
            if (parts.Length < 3 || parts[1].Length == 0 || parts[2].Length == 0) return null;
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters");
            return key?.GetValue("EDID") as byte[];
        }
        catch (Exception e) { Log.Error("EDID de l'écran", e); return null; }
    }

    public static EdidInfo? Parse(byte[]? e)
    {
        if (e == null || e.Length < 128 || e[0] != 0 || e[1] != 0xFF || e[7] != 0) return null;
        // Bloc de base : coordonnées 10 bits (octets 25 et 26 : bits faibles, 27 à 34 : bits forts).
        double C(int high, int low, int shift) => ((e[high] << 2) | ((e[low] >> shift) & 3)) / 1024.0;
        double[] red = { C(27, 25, 6), C(28, 25, 4) }, green = { C(29, 25, 2), C(30, 25, 0) };
        double[] blue = { C(31, 26, 6), C(32, 26, 4) }, white = { C(33, 26, 2), C(34, 26, 0) };
        string model = "";
        for (int d = 54; d <= 108; d += 18)
            if (e[d] == 0 && e[d + 1] == 0 && e[d + 3] == 0xFC)
                model = System.Text.Encoding.ASCII.GetString(e, d + 5, 13).Split('\n')[0].Trim();

        bool pq = false;
        double? max = null, average = null, min = null;
        // Bloc « HDR static metadata » (CTA-861.3) : dans une extension CTA, ou dans un bloc CTA d'une extension DisplayID.
        void Cta(int from, int end)
        {
            for (int i = from; i < end && i < e.Length;)
            {
                int tag = e[i] >> 5, len = e[i] & 31;
                if (i + len >= e.Length) return;
                if (tag == 7 && len >= 3 && e[i + 1] == 6)
                {
                    pq |= (e[i + 2] & 0x04) != 0;
                    if (len >= 4 && e[i + 4] != 0) max = 50 * Math.Pow(2, e[i + 4] / 32.0);
                    if (len >= 5 && e[i + 5] != 0) average = 50 * Math.Pow(2, e[i + 5] / 32.0);
                    if (len >= 6 && max is double top) min = top * Math.Pow(e[i + 6] / 255.0, 2) / 100;
                }
                i += len + 1;
            }
        }
        int blocks = Math.Min(e[126], e.Length / 128 - 1);
        for (int b = 1; b <= blocks; b++)
        {
            int o = b * 128;
            if (e[o] == 0x02)
            {
                int dtd = e[o + 2];
                Cta(o + 4, dtd >= 4 ? o + dtd : o + 127);
            }
            else if (e[o] == 0x70)
            {
                // DisplayID : section à partir de o + 1 (version, longueur, type, extensions), blocs dès o + 5.
                int end = Math.Min(o + 5 + e[o + 2], o + 127);
                for (int i = o + 5; i + 3 <= end;)
                {
                    int tag = e[i], len = e[i + 2];
                    if (i + 3 + len > end) break;
                    if (tag == 0x81) Cta(i + 3, i + 3 + len);              // bloc CTA de DisplayID 2.0
                    else if (tag == 0x21 && len >= 29)                      // paramètres d'affichage DisplayID 2.0
                    {
                        double Half(int at) => (double)BitConverter.UInt16BitsToHalf((ushort)(e[at] | e[at + 1] << 8));
                        int p = i + 3;
                        double full = Half(p + 21), peak = Half(p + 23), low = Half(p + 25);
                        if (peak > 0) max ??= peak;
                        if (full > 0) average ??= full;
                        if (peak > 0 && low >= 0) min ??= low;
                    }
                    i += 3 + len;
                }
            }
        }
        return new EdidInfo(model, red, green, blue, white, pq, max, average, min);
    }
}
