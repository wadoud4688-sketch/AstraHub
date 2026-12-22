using System.Buffers.Binary;
using System.Text;

namespace AstraHub.Core;

/// <summary>
/// Lit, dans le BIOS que l'utilisateur a mis à son émulateur PlayStation 2, les sons et les textures du menu de la console.
/// Lecture seule, en mémoire : AstraHub ne copie, ne fournit et ne télécharge aucun BIOS.
/// </summary>
internal sealed class Ps2Bios
{
    private readonly byte[] _rom;
    private readonly Dictionary<string, (int At, int Size)> _files;

    private Ps2Bios(byte[] rom) => (_rom, _files) = (rom, Directory(rom, 0, rom.Length));

    /// <summary>BIOS lisible avec les sons de son menu, ou null (fichier absent, abîmé, ou console sans ce menu).</summary>
    public static Ps2Bios? Open(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length is < 0x100000 or > 0x2000000) return null;
            var bios = new Ps2Bios(File.ReadAllBytes(file));
            return bios._files.ContainsKey("SNDIMAGE") && bios._files.ContainsKey("OSDSND") ? bios : null;
        }
        catch (Exception ex) { Log.Error("BIOS PlayStation 2 illisible", ex); return null; }
    }

    /// <summary>Fichier du BIOS, tel quel.</summary>
    public byte[] Raw(string name) => _files.TryGetValue(name, out var f) ? _rom.AsSpan(f.At, f.Size).ToArray() : [];

    /// <summary>Élément d'une image du BIOS (« SNDIMAGE », « TEXIMAGE »), déplié ; vide s'il n'y est pas.</summary>
    public byte[] Item(string image, string name)
    {
        if (!_files.TryGetValue(image, out var i)) return [];
        var inside = Directory(_rom, i.At, i.Size);
        return inside.TryGetValue(name, out var f) ? Expand(_rom.AsSpan(f.At, f.Size)) : [];
    }

    /// <summary>Programme du menu (« OSDSYS »), déplié en mémoire pour y lire ses tables ; vide s'il est rangé autrement.</summary>
    public byte[] Program()
    {
        if (!_files.TryGetValue("OSDSYS", out var f)) return [];
        for (int at = 0; at < Math.Min(f.Size - 8, 0x4000); at += 16)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(_rom.AsSpan(f.At + at));
            if (size is < 0x60000 or > 0x200000) continue;
            try { if (Expand(_rom.AsSpan(f.At + at, f.Size - at)) is { Length: > 0 } program) return program; }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException) { }   // pas le début du programme
        }
        return [];
    }

    /// <summary>Table des fichiers (« ROMDIR ») : 16 octets par nom, dans l'ordre où ils sont rangés.</summary>
    private static Dictionary<string, (int At, int Size)> Directory(byte[] rom, int start, int length)
    {
        var files = new Dictionary<string, (int At, int Size)>();
        int table = rom.AsSpan(start, length).IndexOf("RESET\0\0\0\0\0"u8);
        if (table < 0) return files;
        long at = start;
        for (int i = start + table; i + 16 <= start + length && rom[i] != 0; i += 16)
        {
            int size = BinaryPrimitives.ReadInt32LittleEndian(rom.AsSpan(i + 12));
            if (size < 0 || at + size > start + length) break;
            files.TryAdd(Encoding.ASCII.GetString(rom, i, 10).TrimEnd('\0'), ((int)at, size));
            at += (size + 15L) & ~15L;
        }
        return files;
    }

    /// <summary>Déplie un élément compressé : des octets tels quels, ou un renvoi à ce qui précède.</summary>
    private static byte[] Expand(ReadOnlySpan<byte> from)
    {
        if (from.Length < 8) return [];
        int size = BinaryPrimitives.ReadInt32LittleEndian(from), at = 4, count = 0, wide = 0;
        if (size is <= 0 or > 8 << 20) return [];
        var to = new byte[size];
        uint flags = 0;
        for (int n = 0; n < size; count--, flags <<= 1)
        {
            if (count == 0)
            {
                count = 30;
                flags = BinaryPrimitives.ReadUInt32BigEndian(from[at..]);
                at += 4;
                wide = (int)(flags & 3);
            }
            if ((flags & 0x80000000) == 0) { to[n++] = from[at++]; continue; }
            int link = BinaryPrimitives.ReadUInt16BigEndian(from[at..]), back = (link & 0x3FFF >> wide) + 1;
            at += 2;
            if (back > n) return [];
            for (int more = (link >> 14 - wide) + 3; more > 0 && n < size; more--, n++) to[n] = to[n - back];
        }
        return to;
    }
}
