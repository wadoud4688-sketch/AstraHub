using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace AstraHub.Core;

/// <summary>
/// Lit, dans le firmware PlayStation 3 que l'utilisateur a installé dans RPCS3, les sons du menu de la console (« system_plugin.rco »)
/// et celui de son allumage. Lecture seule, en mémoire.
/// </summary>
internal static class Ps3Firmware
{
    /// <summary>Sons du menu par nom (« snd_cursor »…), en stéréo entrelacée à 48 kHz ; vide si le fichier n'a pas la forme attendue.</summary>
    public static Dictionary<string, short[]> Sounds(string folder)
    {
        var sounds = new Dictionary<string, short[]>();
        try
        {
            var whole = File.ReadAllBytes(Path.Combine(folder, "system_plugin.rco"));
            var file = whole;   // descriptions ; les sons eux-mêmes restent à leur place dans le fichier d'origine
            if (file.Length < 0xB0 || !file.AsSpan(0, 4).SequenceEqual("FRP\0"u8)) return sounds;
            if (Big(file, 12) == 0x10)
            {
                // Après l'en-tête : tailles pliée et dépliée, puis les descriptions compressées.
                using var plain = new MemoryStream();
                plain.Write(file, 0, 0xA4);
                using (var packed = new ZLibStream(new MemoryStream(file, 0xB0, file.Length - 0xB0), CompressionMode.Decompress)) packed.CopyTo(plain);
                file = plain.ToArray();
            }
            int table = Big(file, 0x1C), names = Big(file, 0x40), data = Big(file, 0x88);
            if (table <= 0) return sounds;
            int first = Big(file, table + 8), entry = table + (first > 0 ? first : 40);
            for (int left = Big(file, table + 16); left > 0; left--)
            {
                int label = names + Big(file, entry + 4), end = Array.IndexOf(file, (byte)0, label), more = entry + 40, voices = file[more + 2];
                string name = Encoding.ASCII.GetString(file, label, end - label);
                var parts = new float[Math.Min(voices, 2)][];
                bool good = parts.Length > 0;
                for (int c = 0; c < parts.Length && good; c++)
                {
                    int size = Big(file, more + 12 + 8 * c), from = data + Big(file, more + 16 + 8 * c);
                    good = size > 64 && from + size <= whole.Length && whole.AsSpan(from, 4).SequenceEqual("VAGp"u8) && Big(whole, from + 16) == 48000;
                    if (good) parts[c] = Ps2Synth.Unpack(whole.AsSpan(from + 48, size - 48).ToArray(), 0).Wave;
                }
                if (good)
                {
                    var sound = new short[parts.Min(x => x.Length) * 2];
                    for (int i = 0; i < sound.Length; i++) sound[i] = (short)(parts[Math.Min(i & 1, parts.Length - 1)][i / 2] * 32767);
                    sounds[name] = sound;
                }
                int next = Big(file, entry + 20);
                if (next <= 0) break;
                entry += next;
            }
        }
        catch (Exception ex) { Log.Error("Sons du firmware PlayStation 3", ex); }
        return sounds;
    }

    /// <summary>L'orchestre qui s'accorde à l'allumage de la console, ou null.</summary>
    public static short[]? Boot(string folder)
    {
        try
        {
            string file = Path.Combine(folder, "coldboot_stereo.ac3");
            return File.Exists(file) ? Ac3.Decode(File.ReadAllBytes(file)) : null;
        }
        catch (Exception ex) { Log.Error("Son d'allumage de la PlayStation 3", ex); return null; }
    }

    private static int Big(byte[] from, int at) => BinaryPrimitives.ReadInt32BigEndian(from.AsSpan(at));
}
