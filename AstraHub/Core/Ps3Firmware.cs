using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace AstraHub.Core;

/// <summary>
/// Lit, dans le firmware PlayStation 3 que l'utilisateur a installé dans RPCS3, les sons du menu de la console (« system_plugin.rco »),
/// celui de son allumage et les couleurs de son fond. Lecture seule, en mémoire.
/// </summary>
internal static class Ps3Firmware
{
    /// <summary>Sons du menu par nom (« snd_cursor »…), en stéréo entrelacée à 48 kHz ; vide si le fichier n'a pas la forme attendue.</summary>
    /// <param name="only">Un seul son, ou null pour tous.</param>
    public static Dictionary<string, short[]> Sounds(string folder, string? only = null)
    {
        var sounds = new Dictionary<string, short[]>();
        try
        {
            if (Resource(Path.Combine(folder, "system_plugin.rco")) is not var (whole, file)) return sounds;
            int table = Big(file, 0x1C), names = Big(file, 0x40), data = Big(file, 0x88);
            if (table <= 0) return sounds;
            int first = Big(file, table + 8), entry = table + (first > 0 ? first : 40);
            for (int left = Big(file, table + 16); left > 0; left--)
            {
                int label = names + Big(file, entry + 4), end = Array.IndexOf(file, (byte)0, label), more = entry + 40, voices = file[more + 2];
                string name = Encoding.ASCII.GetString(file, label, end - label);
                var parts = new float[Math.Min(voices, 2)][];
                bool good = parts.Length > 0 && (only == null || only == name);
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

    /// <summary>Fichier de ressources du firmware : le contenu d'origine (images et sons y restent à leur place) et ses descriptions dépliées, ou null.</summary>
    private static (byte[] Whole, byte[] File)? Resource(string path)
    {
        var whole = File.ReadAllBytes(path);
        if (whole.Length < 0xB0 || !whole.AsSpan(0, 4).SequenceEqual("FRP\0"u8)) return null;
        if (Big(whole, 12) != 0x10) return (whole, whole);
        // Après l'en-tête : tailles pliée et dépliée, puis les descriptions compressées.
        using var plain = new MemoryStream();
        plain.Write(whole, 0, 0xA4);
        using (var packed = new ZLibStream(new MemoryStream(whole, 0xB0, whole.Length - 0xB0), CompressionMode.Decompress)) packed.CopyTo(plain);
        return (whole, plain.ToArray());
    }

    /// <summary>Images du menu de la console (« explore_plugin_full.rco ») par nom, en pixels rouge, vert, bleu, alpha. Celles qui manquent ne sont pas rendues.</summary>
    public static Dictionary<string, (int Width, int Height, byte[] Rgba)> Images(string folder, params string[] names)
    {
        var images = new Dictionary<string, (int, int, byte[])>();
        try
        {
            string path = Path.Combine(folder, "explore_plugin_full.rco");
            if (!File.Exists(path) || Resource(path) is not var (whole, file)) return images;
            int table = Big(file, 0x24), labels = Big(file, 0x40), data = Big(whole, 0x80);
            if (table <= 0) return images;
            int first = Big(file, table + 8), entry = table + (first > 0 ? first : 40);
            for (int left = Big(file, table + 16); left > 0; left--)
            {
                int label = labels + Big(file, entry + 4);
                string name = Encoding.ASCII.GetString(file, label, Array.IndexOf(file, (byte)0, label) - label);
                if (names.Contains(name))
                {
                    using var plain = new MemoryStream();
                    using (var packed = new ZLibStream(new MemoryStream(whole, data + Big(file, entry + 48), Big(file, entry + 44)), CompressionMode.Decompress)) packed.CopyTo(plain);
                    var image = plain.ToArray();
                    // GIM grand-boutiste, pixels de 32 bits (format 3), lignes alignées sur 16 octets.
                    int format = BinaryPrimitives.ReadUInt16BigEndian(image.AsSpan(0x44)), width = BinaryPrimitives.ReadUInt16BigEndian(image.AsSpan(0x48)), height = BinaryPrimitives.ReadUInt16BigEndian(image.AsSpan(0x4A)), line = (width * 4 + 15) & ~15;
                    if (image.AsSpan(0, 4).SequenceEqual(".GIM"u8) && format == 3 && width > 0 && image.Length >= 0x80 + line * height)
                    {
                        var pixels = new byte[width * height * 4];
                        for (int y = 0; y < height; y++) image.AsSpan(0x80 + y * line, width * 4).CopyTo(pixels.AsSpan(y * width * 4));
                        images[name] = (width, height, pixels);
                    }
                }
                int next = Big(file, entry + 20);
                if (next <= 0) break;
                entry += next;
            }
        }
        catch (Exception ex) { Log.Error("Images du firmware PlayStation 3", ex); }
        return images;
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

    /// <summary>
    /// Couleurs du fond : janvier à décembre le jour, puis la nuit, chacune en 64 x 32 pixels (bleu, vert, rouge, alpha), tirées de « qgl\\lines.qrc ».
    /// Null si le fichier manque ou n'a pas la forme attendue.
    /// </summary>
    public static byte[][]? Colours(string folder)
    {
        try
        {
            string path = Path.Combine(folder, "qgl", "lines.qrc");
            if (!File.Exists(path)) return null;
            var raw = File.ReadAllBytes(path);
            if (raw.AsSpan(0, 4).SequenceEqual("QRCC"u8))
            {
                using var plain = new MemoryStream();
                using (var packed = new ZLibStream(new MemoryStream(raw, 8, raw.Length - 8), CompressionMode.Decompress)) packed.CopyTo(plain);
                raw = plain.ToArray();
            }
            if (!raw.AsSpan(0, 4).SequenceEqual("QRCF"u8)) return null;
            int tree = Big(raw, 8), ids = Big(raw, 16), names = Big(raw, 24), data = Big(raw, 48);
            var found = new byte[24][];
            string Text(int at) => Encoding.ASCII.GetString(raw, at, Array.IndexOf(raw, (byte)0, at) - at);
            // Arbre d'éléments : nom, nombre d'attributs, parent, précédent, suivant, premier enfant, dernier enfant, puis les attributs.
            void Walk(int at)
            {
                for (; at != -1; at = Big(raw, tree + at + 16))
                {
                    int id = -1, from = -1, size = 0;
                    for (int i = Big(raw, tree + at + 4) - 1; i >= 0; i--)
                    {
                        int attribute = tree + at + 28 + 16 * i;
                        string name = Text(names + Big(raw, attribute));
                        if (name == "id") id = Big(raw, attribute + 8);
                        else if (name == "src") (from, size) = (Big(raw, attribute + 8), Big(raw, attribute + 12));
                    }
                    if (id >= 0 && from >= 0)
                    {
                        string file = Text(ids + id + 4);
                        bool night = file.StartsWith("textures/month_bg/night/", StringComparison.Ordinal);
                        if ((night || file.StartsWith("textures/month_bg/rgb/", StringComparison.Ordinal)) && int.TryParse(Path.GetFileNameWithoutExtension(file), out int month) && month is >= 1 and <= 12
                            && size >= 128 + 64 * 32 * 4 && BitConverter.ToInt32(raw, data + from + 12) == 32 && BitConverter.ToInt32(raw, data + from + 16) == 64)
                            found[month - 1 + (night ? 12 : 0)] = raw.AsSpan(data + from + 128, 64 * 32 * 4).ToArray();
                    }
                    if (Big(raw, tree + at + 20) is var first and not -1) Walk(first);
                }
            }
            Walk(0);
            return found.All(f => f != null) ? found : null;
        }
        catch (Exception ex) { Log.Error("Couleurs du firmware PlayStation 3", ex); return null; }
    }

    private static int Big(byte[] from, int at) => BinaryPrimitives.ReadInt32BigEndian(from.AsSpan(at));
}
