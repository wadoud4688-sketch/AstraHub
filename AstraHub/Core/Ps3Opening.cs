using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace AstraHub.Core;

/// <summary>
/// Les trois images de l'allumage de la PlayStation 3 (le nom de la console, sa ligne du bas et leur halo), lues en mémoire dans le firmware
/// que l'utilisateur a installé dans RPCS3 (« coldboot.raf »). Rien n'est fourni avec AstraHub : sans firmware, pas d'allumage.
/// </summary>
internal sealed class Ps3Opening
{
    /// <summary>Taille des images, un octet par point.</summary>
    public const int Width = 700, Height = 350;
    public required byte[] Logo, Footer, Halo;

    private static readonly object Gate = new();
    private static (string Folder, Ps3Opening? Opening)? _known;

    public static Ps3Opening? Load()
    {
        lock (Gate)
        {
            if (ConsoleFiles.Ps3() is not { Length: > 0 } folder) return null;
            if (_known?.Folder != folder)
            {
                Ps3Opening? made = null;
                try { made = Read(Path.Combine(folder, "coldboot.raf")); }
                catch (Exception ex) { Log.Error("Allumage de la PlayStation 3", ex); }
                _known = (folder, made);
            }
            return _known?.Opening;
        }
    }

    public static void Forget() { lock (Gate) _known = null; }

    private static Ps3Opening? Read(string path)
    {
        if (!File.Exists(path)) return null;
        var packed = File.ReadAllBytes(path);
        if (!packed.AsSpan(0, 4).SequenceEqual("_RAF"u8)) return null;
        using var plain = new MemoryStream();
        using (var unpack = new ZLibStream(new MemoryStream(packed, 8, packed.Length - 8), CompressionMode.Decompress)) unpack.CopyTo(plain);
        var file = plain.ToArray();
        int Big(int at) => BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
        string Name(int at) => Encoding.ASCII.GetString(file, at, Array.IndexOf(file, (byte)0, at) - at);
        int tree = Big(8), end = tree + Big(12), names = Big(16), words = Big(24), data = Big(48);

        // Un arbre : chaque élément a sept nombres, puis ses attributs (nom, type, deux valeurs). On n'en retient que les fichiers.
        var images = new Dictionary<string, byte[]>();
        for (int at = tree; at + 28 <= end;)
        {
            int count = Big(at + 4), first = at + 28;
            if (count is < 0 or > 64) return null;
            if (Name(words + Big(at)) == "file")
            {
                string id = "";
                int from = 0, size = 0;
                for (int i = 0; i < count; i++)
                {
                    int entry = first + i * 16;
                    switch (Name(words + Big(entry)))
                    {
                        case "id": id = Name(names + Big(entry + 8) + 4); break;
                        case "src": (from, size) = (data + Big(entry + 8), Big(entry + 12)); break;
                    }
                }
                // Image « GTF » : 128 octets d'en-tête, puis les points ligne par ligne.
                if (size >= 128 + Width * Height && file[from + 24] == 0xA1 && BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(from + 32)) == Width && BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(from + 34)) == Height)
                    images[id] = file.AsSpan(from + 128, Width * Height).ToArray();
            }
            at = first + count * 16;
        }
        return images.TryGetValue("new_logo.gtf", out var logo) && images.TryGetValue("new_logo_footer.gtf", out var footer) && images.TryGetValue("new_logo_blur.gtf", out var halo)
            ? new() { Logo = logo, Footer = footer, Halo = halo } : null;
    }
}
