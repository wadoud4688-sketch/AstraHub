using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Profil de couleur posé par AstraHub sur un écran HDR, et ce qu'il y avait avant.</summary>
public class HdrAssociation
{
    public string Path { get; set; } = "";        // écran (identifiant stable)
    public int Scope { get; set; }                // 0 = tous les utilisateurs, 1 = cet utilisateur
    public string Previous { get; set; } = "";    // profil HDR par défaut d'origine (vide : aucun)
    public string Applied { get; set; } = "";     // profil AstraHub en place
}

/// <summary>
/// Correction d'image en HDR. Windows n'applique plus la table gamma en HDR (comportement non défini) : la seule voie
/// officielle est un profil ICC contenant une étiquette « MHC2 » (matrice + courbe de 4096 points), chargé par Windows
/// dans la carte graphique. Il agit sur toute l'image, jeux plein écran compris.
/// L'étalonnage HDR déjà en place (application « Windows HDR Calibration ») est repris dans le profil : luminances,
/// couleurs primaires, matrice et courbe ; le profil d'origine redevient celui par défaut quand AstraHub retire le sien.
/// </summary>
public static class HdrColor
{
    public const string Prefix = "AstraHub-HDR-";
    private const int Entries = 4096;

    // ───────────── Calculs ─────────────
    /// <summary>BT.2020 (D65) vers XYZ : les couleurs du signal HDR10 envoyé à l'écran.</summary>
    public static readonly double[,] RgbToXyz =
    {
        { 0.6369580, 0.1446169, 0.1688810 }, { 0.2627002, 0.6779981, 0.0593017 }, { 0.0000000, 0.0280727, 1.0609851 },
    };

    public static double[,] Multiply(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) r[i, j] += a[i, k] * b[k, j];
        return r;
    }

    public static double[,] Invert(double[,] m)
    {
        double C(int r1, int c1, int r2, int c2) => m[r1, c1] * m[r2, c2] - m[r1, c2] * m[r2, c1];
        double det = m[0, 0] * C(1, 1, 2, 2) - m[0, 1] * C(1, 0, 2, 2) + m[0, 2] * C(1, 0, 2, 1);
        return new[,]
        {
            { C(1, 1, 2, 2) / det, -C(0, 1, 2, 2) / det, C(0, 1, 1, 2) / det },
            { -C(1, 0, 2, 2) / det, C(0, 0, 2, 2) / det, -C(0, 0, 1, 2) / det },
            { C(1, 0, 2, 1) / det, -C(0, 0, 2, 1) / det, C(0, 0, 1, 1) / det },
        };
    }

    /// <summary>Saturation, nuance et température, en lumière linéaire BT.2020. Les gris restent gris (hors température).</summary>
    public static double[,] ColorMatrix(PictureValues v)
    {
        double s = Math.Clamp(v.Saturation, 0, 200) / 100.0, a = v.Hue * Math.PI / 180, c = Math.Cos(a), n = Math.Sin(a);
        double[] w = { 0.2627, 0.6780, 0.0593 };
        var m = new double[3, 3];
        // Rotation autour de l'axe des gris (formule de Rodrigues), puis mélange avec la luminance.
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                double id = i == j ? 1 : 0, cross = i == j ? 0 : (j == (i + 1) % 3 ? -1 : 1) / Math.Sqrt(3);
                m[i, j] = c * id + (1 - c) / 3 + n * cross;
            }
        var sat = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) sat[i, j] = (1 - s) * w[j] + (i == j ? s : 0);
        m = Multiply(sat, m);
        // Les gains de température sont définis sur le signal codé (table gamma) : convertis en lumière.
        double[] gain = PictureService.TemperatureGain(v.Temperature);
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) m[i, j] *= Math.Pow(gain[i], 2.2);
        return m;
    }

    private const double M1 = 2610.0 / 16384, M2 = 2523.0 / 4096 * 128, C1 = 3424.0 / 4096, C2 = 2413.0 / 4096 * 32, C3 = 2392.0 / 4096 * 32;

    /// <summary>Courbe PQ (ST.2084) : nits vers signal 0..1.</summary>
    public static double ToPq(double nits)
    {
        double y = Math.Pow(Math.Clamp(nits / 10000, 0, 1), M1);
        return Math.Pow((C1 + C2 * y) / (1 + C3 * y), M2);
    }

    /// <summary>Signal PQ 0..1 vers nits.</summary>
    public static double FromPq(double x)
    {
        double p = Math.Pow(Math.Clamp(x, 0, 1), 1 / M2);
        return 10000 * Math.Pow(Math.Max(p - C1, 0) / (C2 - C3 * p), 1 / M1);
    }

    /// <summary>
    /// Courbe dans l'espace du signal HDR : mêmes réglages qu'en SDR (ombres, gamma, contraste, luminosité) jusqu'au blanc
    /// SDR de Windows ; au-dessus, l'effet s'efface progressivement pour garder intactes les hautes lumières HDR.
    /// </summary>
    public static double[] Curve(PictureValues v, double white, double peak, int entries = Entries)
    {
        double pqWhite = ToPq(white), pqPeak = Math.Max(ToPq(Math.Max(peak, white * 1.5)), pqWhite + 0.02);
        double atWhite = Math.Pow(Math.Max(0.05, PictureService.Tone(v, 1)), 2.2);
        var lut = new double[entries];
        double previous = 0;
        for (int i = 0; i < entries; i++)
        {
            double x = i / (double)(entries - 1), y;
            if (x <= pqWhite)
                {
                // Les noirs profonds gardent leur détail (le contraste les couperait net, très visible sur un écran OLED).
                double tone = Math.Pow(FromPq(x) / white, 1 / 2.2);
                y = ToPq(white * Math.Pow(Math.Max(tone * 0.5, PictureService.Tone(v, tone)), 2.2));
            }
            else
            {
                double t = Math.Clamp((x - pqWhite) / (pqPeak - pqWhite), 0, 1);
                t = t * t * (3 - 2 * t);
                y = ToPq(FromPq(x) * (atWhite + (1 - atWhite) * t));
            }
            previous = lut[i] = Math.Clamp(Math.Max(y, previous), 0, 1);   // toujours croissante
        }
        return lut;
    }

    // ───────────── Fichier ICC ─────────────
    private static byte[] Fixed(params double[] values)
    {
        var b = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(i * 4), (int)Math.Round(values[i] * 65536));
        return b;
    }

    private static byte[] U32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        return b;
    }

    private static double S15(byte[] d, int o) => BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(o)) / 65536.0;
    private static uint R32(byte[] d, int o) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o));
    private static byte[] Join(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static byte[] Mluc(string text)
    {
        byte[] t = Encoding.BigEndianUnicode.GetBytes(text);
        return Join(Ascii("mluc"), U32(0), U32(1), U32(12), Ascii("enUS"), U32((uint)t.Length), U32(28), t);
    }

    public record Calibration(double Min, double Peak, double[,]? Matrix, double[][]? Luts);

    /// <summary>Étiquettes d'un profil ICC (nom → contenu), ou null si le fichier n'en est pas un.</summary>
    public static Dictionary<string, byte[]>? ReadTags(byte[] icc)
    {
        if (icc.Length < 132 || Encoding.ASCII.GetString(icc, 36, 4) != "acsp") return null;
        var tags = new Dictionary<string, byte[]>();
        uint count = R32(icc, 128);
        if (count > 200 || 132 + count * 12 > icc.Length) return null;
        for (int i = 0; i < count; i++)
        {
            int e = 132 + i * 12;
            uint o = R32(icc, e + 4), l = R32(icc, e + 8);
            if ((ulong)o + l > (ulong)icc.Length) return null;
            tags[Encoding.ASCII.GetString(icc, e, 4)] = icc[(int)o..(int)(o + l)];
        }
        return tags;
    }

    public static Calibration? ReadMhc2(byte[] tag)
    {
        if (tag.Length < 36) return null;
        int n = (int)R32(tag, 8), mo = (int)R32(tag, 20);
        double[,]? matrix = null;
        if (mo > 0 && mo + 48 <= tag.Length)
        {
            matrix = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) matrix[i, j] = S15(tag, mo + (i * 4 + j) * 4);
        }
        double[][]? luts = null;
        int[] offsets = { (int)R32(tag, 24), (int)R32(tag, 28), (int)R32(tag, 32) };
        if (n is >= 2 and <= 4096 && offsets.All(o => o > 0 && o + 8 + n * 4 <= tag.Length))
            luts = offsets.Select(o => Enumerable.Range(0, n).Select(i => S15(tag, o + 8 + i * 4)).ToArray()).ToArray();
        return new Calibration(S15(tag, 12), S15(tag, 16), matrix, luts);
    }

    private static byte[] WriteMhc2(double min, double peak, double[,] m, double[][] luts)
    {
        int n = luts[0].Length;
        uint size = (uint)(8 + n * 4), r = 84, g = r + size, b = g + size;
        byte[] matrix = Fixed(m[0, 0], m[0, 1], m[0, 2], 0, m[1, 0], m[1, 1], m[1, 2], 0, m[2, 0], m[2, 1], m[2, 2], 0);
        byte[] head = Join(Ascii("MHC2"), U32(0), U32((uint)n), Fixed(min, peak), U32(36), U32(r), U32(g), U32(b), matrix);
        return Join(new[] { head }.Concat(luts.SelectMany(l => new[] { Ascii("sf32"), U32(0), Fixed(l) })).ToArray());
    }

    private static double At(double[] lut, double x)
    {
        double p = Math.Clamp(x, 0, 1) * (lut.Length - 1);
        int i = Math.Min((int)p, lut.Length - 2);
        return lut[i] + (lut[i + 1] - lut[i]) * (p - i);
    }

    /// <summary>
    /// Profil complet. <paramref name="existing"/> : profil HDR déjà en place, dont tout est conservé (l'étalonnage
    /// s'applique après la correction) ; sinon les caractéristiques annoncées par l'écran (<paramref name="range"/>).
    /// </summary>
    public static byte[] Build(PictureValues v, double white, byte[]? existing, HdrRange? range)
    {
        var tags = existing == null ? null : ReadTags(existing);
        var cal = tags != null && tags.TryGetValue("MHC2", out var raw) ? ReadMhc2(raw) : null;
        if (cal == null || cal.Peak <= 0) { tags = null; cal = null; }
        double peak = cal?.Peak ?? (range is { Peak: > 80 } ? range.Peak : 1000), min = cal?.Min ?? Math.Max(0, range?.Min ?? 0);
        double full = range is { FullFrame: > 80 } ? range.FullFrame : peak;

        // Correction en XYZ (Windows ajoute lui-même les conversions depuis et vers le RVB du signal).
        var matrix = Multiply(Multiply(RgbToXyz, ColorMatrix(v)), Invert(RgbToXyz));
        if (cal?.Matrix != null) matrix = Multiply(cal.Matrix, matrix);
        double[] curve = Curve(v, white, peak);
        var luts = Enumerable.Range(0, 3).Select(ch => cal?.Luts == null ? curve : curve.Select(x => At(cal.Luts[ch], x)).ToArray()).ToArray();

        if (tags == null)
        {
            byte[] Xyz(double x, double y, double z) => Join(Ascii("XYZ "), U32(0), Fixed(x, y, z));
            double[] X(float[]? p, double x, double y)
            {
                if (p != null && p[1] > 0.01) { x = p[0]; y = p[1]; }
                return new[] { x / y, 1, (1 - x - y) / y };
            }
            double[] r = X(range?.Red, 0.68, 0.32), g = X(range?.Green, 0.265, 0.69), b = X(range?.Blue, 0.15, 0.06), w = X(range?.White, 0.3127, 0.329);
            var s = Invert(new[,] { { r[0], g[0], b[0] }, { r[1], g[1], b[1] }, { r[2], g[2], b[2] } });
            double[] k = Enumerable.Range(0, 3).Select(i => s[i, 0] * w[0] + s[i, 1] * w[1] + s[i, 2] * w[2]).ToArray();
            tags = new Dictionary<string, byte[]> { ["cprt"] = Mluc("AstraHub") };
            tags["rTRC"] = tags["gTRC"] = tags["bTRC"] = Join(Ascii("curv"), U32(0), U32(1), new byte[] { 0x02, 0x33, 0, 0 });
            tags["chad"] = Join(Ascii("sf32"), U32(0), Fixed(1, 0, 0, 0, 1, 0, 0, 0, 1));
            tags["rXYZ"] = Xyz(r[0] * k[0], k[0], r[2] * k[0]);
            tags["gXYZ"] = Xyz(g[0] * k[1], k[1], g[2] * k[1]);
            tags["bXYZ"] = Xyz(b[0] * k[2], k[2], b[2] * k[2]);
            tags["wtpt"] = Xyz(w[0], 1, w[2]);
            tags["lumi"] = Xyz(full, full, full);
        }
        tags["MHC2"] = WriteMhc2(min, peak, matrix, luts);
        bool v4 = existing == null || cal == null || existing[8] >= 4;
        tags["desc"] = v4 ? Mluc("AstraHub HDR") : Join(Ascii("desc"), U32(0), U32(13), Ascii("AstraHub HDR\0"), new byte[78]);

        byte[] header = new byte[128];
        if (existing != null && cal != null) Array.Copy(existing, header, 128);
        else
        {
            U32(0x04400000).CopyTo(header, 8);
            Ascii("mntrRGB XYZ ").CopyTo(header, 12);
            Ascii("acspMSFT").CopyTo(header, 36);
            Fixed(0.9642, 1, 0.8249).CopyTo(header, 68);
            int[] date = { 2026, 11, 30, 0, 0, 0 };   // date fixe : mêmes réglages, même fichier
            for (int i = 0; i < 6; i++) BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(24 + i * 2), (ushort)date[i]);
        }
        Array.Clear(header, 84, 16);   // empreinte du profil : à ne pas garder d'un fichier modifié

        int offset = 132 + tags.Count * 12;
        var table = new List<byte[]> { U32((uint)tags.Count) };
        var body = new List<byte[]>();
        foreach (var (name, data) in tags)
        {
            table.Add(Join(Ascii(name), U32((uint)offset), U32((uint)data.Length)));
            int padded = (data.Length + 3) / 4 * 4;
            body.Add(data);
            body.Add(new byte[padded - data.Length]);
            offset += padded;
        }
        byte[] icc = Join(new[] { header }.Concat(table).Concat(body).ToArray());
        U32((uint)icc.Length).CopyTo(icc, 0);
        return icc;
    }

    // ───────────── Windows (mscms.dll) ─────────────
    [StructLayout(LayoutKind.Sequential)] private struct LUID { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] private struct Mhc2Caps { public uint Size; public int Supported; public uint LutEntries, Rows, Columns; }

    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileAddDisplayAssociation(int scope, string profile, LUID adapter, uint source, bool setDefault, bool advancedColor);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileRemoveDisplayAssociation(int scope, string profile, LUID adapter, uint source, bool advancedColor);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileSetDisplayDefaultAssociation(int scope, string profile, int type, int subtype, LUID adapter, uint source);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileGetDisplayDefault(int scope, LUID adapter, uint source, int type, int subtype, out IntPtr profile);
    [DllImport("mscms.dll")] private static extern int ColorProfileGetDisplayUserScope(LUID adapter, uint source, out int scope);
    [DllImport("mscms.dll")] private static extern int ColorProfileGetDeviceCapabilities(int scope, LUID adapter, uint source, int capsType, ref Mhc2Caps caps);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool InstallColorProfileW(string? machine, string path);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool UninstallColorProfileW(string? machine, string name, bool delete);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

    private const int IccType = 0, HdrSubtype = 8;   // CPT_ICC, CPST_EXTENDED_DISPLAY_COLOR_MODE
    private static LUID Adapter(HdrDisplay d) => new() { Low = d.AdapterLow, High = d.AdapterHigh };
    private static string ColorFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "spool", "drivers", "color");

    /// <summary>
    /// Étalonnage HDR de Windows de l'écran (application « Étalonnage HDR » ou profil du fabricant), qu'il soit seul ou sous
    /// la correction d'AstraHub : luminances, matrice et courbes, et nom du profil. Null si l'écran n'en a pas. Lecture seule.
    /// </summary>
    public static (Calibration Cal, string Name)? Calibrated(HdrDisplay d, List<HdrAssociation> saved)
    {
        try
        {
            var (_, current) = Current(d);
            string profile = IsOurs(current) ? saved.FirstOrDefault(a => a.Path == d.Path)?.Previous ?? "" : current;
            if (profile.Length == 0 || !File.Exists(FullName(profile))) return null;
            var tags = ReadTags(File.ReadAllBytes(FullName(profile)));
            return tags != null && tags.TryGetValue("MHC2", out var raw) && ReadMhc2(raw) is { Peak: > 80 } cal
                ? (cal, Path.GetFileNameWithoutExtension(profile)) : null;
        }
        catch (Exception e) { Log.Error("Étalonnage HDR", e); return null; }
    }

    /// <summary>Profil HDR par défaut de l'écran (vide : aucun), et portée utilisée par Windows (−1 : API absente).</summary>
    public static (int Scope, string Profile) Current(HdrDisplay d)
    {
        try
        {
            if (ColorProfileGetDisplayUserScope(Adapter(d), d.SourceId, out int scope) < 0) scope = 0;
            if (ColorProfileGetDisplayDefault(scope, Adapter(d), d.SourceId, IccType, HdrSubtype, out IntPtr p) < 0 || p == IntPtr.Zero) return (scope, "");
            try { return (scope, Marshal.PtrToStringUni(p) ?? ""); } finally { LocalFree(p); }
        }
        catch (EntryPointNotFoundException) { return (-1, ""); }
    }

    /// <summary>La carte graphique et le pilote acceptent la correction matérielle (matrice + courbe) sur cet écran.</summary>
    public static (bool Ok, string Detail) Capability(HdrDisplay d)
    {
        try
        {
            var caps = new Mhc2Caps { Size = 20 };
            int hr = ColorProfileGetDeviceCapabilities(Math.Max(0, Current(d).Scope), Adapter(d), d.SourceId, 2 /*MicrosoftHardwareColorV2*/, ref caps);
            if (hr < 0) return (false, $"pilote graphique trop ancien (0x{hr:X8})");
            return caps.Supported != 0 ? (true, $"correction matérielle de la carte graphique ({caps.LutEntries} points)") : (false, "correction matérielle non prise en charge par le pilote");
        }
        catch (EntryPointNotFoundException) { return (false, "Windows 11 requis"); }
    }

    private static string FullName(string profile) => profile.Contains('\\') ? profile : Path.Combine(ColorFolder, profile);
    private static bool IsOurs(string profile) => Path.GetFileName(profile).StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Pose la correction sur un écran HDR. <paramref name="persist"/> est appelé dès que l'état d'origine est connu, AVANT
    /// toute modification. Le profil est relu dans Windows après coup : le succès annoncé est un succès constaté.
    /// </summary>
    public static (bool Ok, string Message) Apply(HdrDisplay d, PictureValues v, List<HdrAssociation> saved, Action persist)
    {
        if (!Admin.IsElevated) return (false, "droits administrateur requis");
        var (capable, detail) = Capability(d);
        if (!capable) return (false, detail);
        var (scope, current) = Current(d);
        if (scope < 0) return (false, "Windows 11 requis");
        var a = saved.FirstOrDefault(x => x.Path == d.Path);
        if (a == null)
        {
            saved.Add(a = new HdrAssociation { Path = d.Path, Scope = scope, Previous = IsOurs(current) ? "" : current });
            persist();
        }
        else if (current.Length > 0 && !IsOurs(current) && current != a.Previous) { a.Previous = current; persist(); }   // réétalonné entre-temps

        byte[]? existing = a.Previous.Length > 0 && File.Exists(FullName(a.Previous)) ? File.ReadAllBytes(FullName(a.Previous)) : null;
        byte[] icc = Build(v, d.SdrWhite, existing, existing == null ? HdrDisplays.Range(d.Device) : null);
        // Nom tiré du contenu et de l'écran : Windows ne relit pas un profil qui change sous le même nom.
        string name = Prefix + Convert.ToHexString(SHA256.HashData(Join(icc[128..], Encoding.UTF8.GetBytes(d.Path))))[..12] + ".icm";
        string kept = existing != null ? $" (étalonnage « {Path.GetFileNameWithoutExtension(a.Previous)} » conservé dessous)" : "";
        if (name.Equals(Path.GetFileName(current), StringComparison.OrdinalIgnoreCase)) return (true, kept);

        string temp = Path.Combine(Path.GetTempPath(), name);
        File.WriteAllBytes(temp, icc);
        try
        {
            if (!InstallColorProfileW(null, temp)) return (false, $"Windows a refusé le profil (code {Marshal.GetLastWin32Error()})");
        }
        finally { try { File.Delete(temp); } catch { } }
        string old = a.Applied;
        a.Applied = name;
        persist();
        int hr = ColorProfileAddDisplayAssociation(a.Scope, name, Adapter(d), d.SourceId, true, true);
        if (hr < 0)
        {
            a.Applied = old;
            persist();
            UninstallColorProfileW(null, name, true);
            return (false, $"association refusée par Windows (0x{hr:X8})");
        }
        if (old.Length > 0 && old != name) Drop(d, a.Scope, old);
        return Path.GetFileName(Current(d).Profile).Equals(name, StringComparison.OrdinalIgnoreCase) ? (true, kept) : (false, "Windows n'a pas activé le profil");
    }

    private static void Drop(HdrDisplay d, int scope, string name)
    {
        if (!IsOurs(name)) return;   // on ne retire jamais un profil qui n'est pas à nous
        ColorProfileRemoveDisplayAssociation(scope, name, Adapter(d), d.SourceId, true);
        UninstallColorProfileW(null, name, true);
    }

    /// <summary>
    /// Remet le profil HDR d'origine de chaque écran présent et retire le nôtre. Ce qui reste dans la liste (écran
    /// débranché, refus de Windows) est à refaire plus tard. Vrai si aucun écran présent n'a échoué.
    /// </summary>
    public static bool Restore(List<HdrAssociation> saved)
    {
        if (saved.Count == 0) return true;
        if (!Admin.IsElevated) return false;
        var displays = HdrDisplays.List();
        bool ok = true;
        foreach (var a in saved.ToList())
        {
            var d = displays.FirstOrDefault(x => x.Path == a.Path);
            if (d == null) continue;
            int hr = 0;
            if (a.Previous.Length > 0 && File.Exists(FullName(a.Previous)))
                hr = ColorProfileSetDisplayDefaultAssociation(a.Scope, Path.GetFileName(a.Previous), IccType, HdrSubtype, Adapter(d), d.SourceId);
            if (hr < 0) { Log.Info($"Image HDR : profil d'origine {a.Previous} non remis (0x{hr:X8})."); ok = false; continue; }
            if (a.Applied.Length > 0) Drop(d, a.Scope, a.Applied);
            if (IsOurs(Current(d).Profile)) ok = false; else saved.Remove(a);
        }
        return ok;
    }
}
