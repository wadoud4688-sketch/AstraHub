using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Identifiants officiels lus dans les fichiers de jeu (sans rien modifier) : ils désignent le jeu exact,
/// et donc sa jaquette exacte, mieux qu'un nom de fichier.
/// </summary>
public static class DiscIds
{
    private static readonly Regex Ps3IdRx = new(@"\b(B[CL][AEJKHU]S|NP[AEJHKU][A-Z]|BC[AEJKHU]X)[-_]?(\d{5})\b", RegexOptions.Compiled);
    private static readonly Regex SwitchIdRx = new(@"\[(01[0-9A-Fa-f]{14})\]", RegexOptions.Compiled);
    private static readonly Regex NintendoIdRx = new(@"^[A-Z0-9]{4}([A-Z0-9]{2})?$", RegexOptions.Compiled);

    /// <summary>Identifiant PS3 (BCES00791…) présent dans un texte (dossier, nom de fichier, détail).</summary>
    public static string? Ps3InText(string text)
    {
        var m = Ps3IdRx.Match(text.ToUpperInvariant());
        return m.Success ? m.Groups[1].Value + m.Groups[2].Value : null;
    }

    private static readonly Regex SceIdRx = new(@"\b([A-Z]{4}\d{5})\b", RegexOptions.Compiled);

    /// <summary>Identifiant PlayStation (CUSA00341, PCSE00000, BCES00791…) présent dans un chemin.</summary>
    public static string? SceTitleId(string text)
    {
        var m = SceIdRx.Match(text.ToUpperInvariant());
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Illustrations officielles fournies par un jeu PS4 / PS Vita dans son dossier sce_sys.</summary>
    public static (string? Icon, string? Background) SceArt(string romPath)
    {
        string dir = romPath.TrimEnd('\\');
        if (File.Exists(dir)) dir = Path.GetDirectoryName(dir)!;   // eboot.bin → dossier du jeu
        string sys = Path.Combine(dir, "sce_sys");
        if (!Directory.Exists(sys)) return (null, null);
        string? Find(params string[] names) => names.Select(n => Path.Combine(sys, n)).FirstOrDefault(File.Exists);
        return (Find("icon0.png"), Find("pic1.png", "pic0.png", Path.Combine("livearea", "contents", "bg.png"), Path.Combine("livearea", "contents", "bg0.png")));
    }

    /// <summary>Identifiant de titre Switch écrit entre crochets dans le nom du fichier ([0100FD8022DAA000]).</summary>
    public static string? SwitchTitleId(string fileName)
    {
        var m = SwitchIdRx.Match(fileName);
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
    }

    /// <summary>Jeu de base Switch (les mises à jour finissent par 800, les contenus additionnels ont un autre suffixe).</summary>
    public static bool IsSwitchBase(string titleId) => titleId.EndsWith("000", StringComparison.Ordinal) && (Convert.ToInt64(titleId[^4..], 16) & 0x1000) == 0;

    /// <summary>Image disque Wii / GameCube (ISO, GCM, WBFS, CISO, RVZ, WIA) : identifiant à 6 caractères et type de disque.</summary>
    public static (string Id, bool Wii)? Nintendo(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var head = new byte[0x8000 + 0x20];
            int n = fs.Read(head, 0, head.Length);
            if (n < 0x80) return null;
            string magic = Encoding.ASCII.GetString(head, 0, 4);
            int offset;
            bool? wii = null;
            if (magic is "RVZ\u0001" or "WIA\u0001")
            {
                uint type = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(0x48));
                wii = type == 2;
                offset = 0x58;
            }
            else if (magic == "WBFS") offset = 0x200;
            else if (magic == "CISO") offset = 0x8000;
            else offset = 0;
            if (n < offset + 0x20) return null;
            string id = Encoding.ASCII.GetString(head, offset, 6);
            if (!NintendoIdRx.IsMatch(id)) return null;
            if (wii == null)
            {
                bool isWii = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(offset + 0x18)) == 0x5D1C9EA3;
                bool isGc = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(offset + 0x1C)) == 0xC2339F3D;
                if (!isWii && !isGc) return null;
                wii = isWii;
            }
            return (id, wii.Value);
        }
        catch { return null; }
    }

    /// <summary>Cartouche Nintendo DS (code de jeu à 4 caractères) ou 3DS non chiffrée en .3ds/.cci (code produit CTR-P-XXXX).</summary>
    public static string? Handheld(string path)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".nds" or ".dsi" or ".3ds" or ".cci")) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var b = new byte[0x200];
            if (ext is ".nds" or ".dsi")
            {
                if (fs.Read(b, 0, 0x10) < 0x10) return null;
                string code = Encoding.ASCII.GetString(b, 0x0C, 4);
                return NintendoIdRx.IsMatch(code) ? code : null;
            }
            if (fs.Read(b, 0, 0x200) < 0x200 || Encoding.ASCII.GetString(b, 0x100, 4) != "NCSD") return null;
            long partition = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(0x120)) * 0x200L;
            fs.Position = partition;
            if (fs.Read(b, 0, 0x200) < 0x200 || Encoding.ASCII.GetString(b, 0x100, 4) != "NCCH") return null;
            string product = Encoding.ASCII.GetString(b, 0x150, 16).TrimEnd('\0');
            string last = product.Length >= 4 ? product[^4..] : "";
            return product.StartsWith("CTR-", StringComparison.Ordinal) && NintendoIdRx.IsMatch(last) ? last : null;
        }
        catch { return null; }
    }

    /// <summary>Image ISO de jeu PS3 : PARAM.SFO lu dans le système de fichiers ISO 9660 (PS3_GAME\PARAM.SFO).</summary>
    public static Dictionary<string, string>? Ps3Iso(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            const int Sector = 2048;
            var pvd = ReadAt(fs, 16L * Sector, Sector);
            if (pvd == null || pvd[0] != 1 || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001") return null;
            uint rootLba = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 2));
            uint rootLen = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 10));
            var game = Find(fs, rootLba, rootLen, "PS3_GAME", directory: true);
            if (game == null) return null;
            var sfo = Find(fs, game.Value.Lba, game.Value.Length, "PARAM.SFO", directory: false);
            if (sfo == null || sfo.Value.Length > 64 * 1024) return null;
            var data = ReadAt(fs, sfo.Value.Lba * (long)Sector, (int)sfo.Value.Length);
            return data == null ? null : ParamSfo.Parse(data);
        }
        catch (Exception e) { Log.Error("Lecture de l'ISO PS3 " + Path.GetFileName(path), e); return null; }

        static byte[]? ReadAt(FileStream fs, long position, int length)
        {
            if (position + length > fs.Length) return null;
            fs.Position = position;
            var buffer = new byte[length];
            int read = 0;
            while (read < length) { int r = fs.Read(buffer, read, length - read); if (r <= 0) return null; read += r; }
            return buffer;
        }

        static (uint Lba, uint Length)? Find(FileStream fs, uint lba, uint length, string name, bool directory)
        {
            if (length > 1024 * 1024) return null;
            var dir = ReadAt(fs, lba * 2048L, (int)length);
            if (dir == null) return null;
            int i = 0;
            while (i < dir.Length)
            {
                int len = dir[i];
                if (len == 0) { i = (i / 2048 + 1) * 2048; continue; }   // fin des entrées de ce secteur
                if (i + 33 > dir.Length) break;
                int nameLen = dir[i + 32];
                if (i + 33 + nameLen > dir.Length) break;
                string entry = Encoding.ASCII.GetString(dir, i + 33, nameLen);
                int semi = entry.IndexOf(';');
                if (semi >= 0) entry = entry[..semi];
                bool isDir = (dir[i + 25] & 2) != 0;
                if (isDir == directory && entry.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return (BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(i + 2)), BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(i + 10)));
                i += len;
            }
            return null;
        }
    }

    // ───────────── Fichier dans une image ISO 9660 (PS2, PSP) ─────────────
    /// <summary>Contenu d'un fichier d'une image ISO 9660 (chemin : dossiers puis fichier), ou null.</summary>
    public static byte[]? IsoFile(string isoPath, params string[] parts)
    {
        try
        {
            if (!File.Exists(isoPath)) return null;
            using var fs = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var pvd = Read(fs, 16L * 2048, 2048);
            if (pvd == null || pvd[0] != 1 || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001") return null;
            uint lba = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 2)), len = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 10));
            for (int i = 0; i < parts.Length; i++)
            {
                bool last = i == parts.Length - 1;
                var entry = FindEntry(fs, lba, len, parts[i], directory: !last);
                if (entry == null) return null;
                (lba, len) = entry.Value;
            }
            return len > 256 * 1024 ? null : Read(fs, lba * 2048L, (int)len);
        }
        catch { return null; }
    }

    /// <summary>Noms des dossiers contenus dans un dossier d'une image ISO 9660 ; vide s'il n'existe pas.</summary>
    public static List<string> IsoFolders(string isoPath, params string[] parts)
    {
        var names = new List<string>();
        using var fs = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var pvd = Read(fs, 16L * 2048, 2048);
        if (pvd == null || pvd[0] != 1 || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001") return names;
        uint lba = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 2)), len = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 10));
        foreach (string part in parts)
        {
            if (FindEntry(fs, lba, len, part, directory: true) is not { } entry) return names;
            (lba, len) = entry;
        }
        var dir = len > 1024 * 1024 ? null : Read(fs, lba * 2048L, (int)len);
        for (int i = 0; dir != null && i + 33 < dir.Length;)
        {
            if (dir[i] == 0) { i = (i / 2048 + 1) * 2048; continue; }
            int size = dir[i + 32];
            // Les deux premières entrées (ce dossier et son parent) portent un seul octet, 0 ou 1.
            if ((dir[i + 25] & 2) != 0 && size > 1 && i + 33 + size <= dir.Length) names.Add(Encoding.ASCII.GetString(dir, i + 33, size));
            i += dir[i];
        }
        return names;
    }

    private static byte[]? Read(FileStream fs, long position, int length)
    {
        if (position + length > fs.Length) return null;
        fs.Position = position;
        var buffer = new byte[length];
        int read = 0;
        while (read < length) { int r = fs.Read(buffer, read, length - read); if (r <= 0) return null; read += r; }
        return buffer;
    }

    private static (uint Lba, uint Length)? FindEntry(FileStream fs, uint lba, uint length, string name, bool directory)
    {
        if (length > 1024 * 1024) return null;
        var dir = Read(fs, lba * 2048L, (int)length);
        if (dir == null) return null;
        int i = 0;
        while (i < dir.Length)
        {
            int len = dir[i];
            if (len == 0) { i = (i / 2048 + 1) * 2048; continue; }
            if (i + 33 > dir.Length) break;
            int nameLen = dir[i + 32];
            if (i + 33 + nameLen > dir.Length) break;
            string entry = Encoding.ASCII.GetString(dir, i + 33, nameLen);
            int semi = entry.IndexOf(';');
            if (semi >= 0) entry = entry[..semi];
            if (((dir[i + 25] & 2) != 0) == directory && entry.Equals(name, StringComparison.OrdinalIgnoreCase))
                return (BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(i + 2)), BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(i + 10)));
            i += len;
        }
        return null;
    }

    // ───────────── PS2 ─────────────
    private static readonly Regex Ps2SerialRx = new(@"\b(S[CL][AEJKPU][SMDAX]|PBP[XU]|SCAJ|SCKA|SCPS|SLPM|SLPS|SLKA|SCED|SCUS|SLUS|SLES|SCES)[-_ ]?(\d{3})\.?(\d{2})\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Numéro de série PS2 (forme « SLES-53309 », celle des bases de jaquettes) dans un texte : nom de fichier, SYSTEM.CNF…</summary>
    public static string? Ps2SerialInText(string text)
    {
        var m = Ps2SerialRx.Match(text);
        return m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}-{m.Groups[2].Value}{m.Groups[3].Value}" : null;
    }

    /// <summary>Numéro de série d'une image ISO PS2 : ligne « BOOT2 = cdrom0:\SLES_533.09;1 » de SYSTEM.CNF.</summary>
    public static string? Ps2Serial(string isoPath)
    {
        var cnf = IsoFile(isoPath, "SYSTEM.CNF");
        if (cnf == null) return null;
        var m = Regex.Match(Encoding.ASCII.GetString(cnf), @"BOOT2?\s*=\s*cdrom0?:\\?([^;\r\n]+)", RegexOptions.IgnoreCase);
        return m.Success ? Ps2SerialInText(m.Groups[1].Value) : null;
    }

    /// <summary>
    /// Console d'une image ISO d'après son contenu (« ps3 » : PS3_GAME\PARAM.SFO ; « psp » : PSP_GAME\PARAM.SFO ;
    /// « ps2 » : SYSTEM.CNF), ou null si rien n'est reconnu (fichier illisible, autre système). Une extension .iso ne dit
    /// pas à elle seule de quelle console vient le jeu.
    /// </summary>
    public static string? IsoConsole(string isoPath)
    {
        if (Ps3Iso(isoPath) != null) return "ps3";
        if (IsoFile(isoPath, "PSP_GAME", "PARAM.SFO") != null) return "psp";
        if (IsoFile(isoPath, "SYSTEM.CNF") != null) return "ps2";
        return null;
    }

    // ───────────── PSP ─────────────
    private static readonly Regex PspIdRx = new(@"\b(U[CL][AEJKUP][SMBTD]|NP[EUJHAKG][GHZXJ])[-_ ]?(\d{5})\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string? PspIdInText(string text)
    {
        var m = PspIdRx.Match(text);
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() + m.Groups[2].Value : null;
    }

    /// <summary>Image ISO PSP : PSP_GAME\PARAM.SFO (DISC_ID « UCES00044 », TITLE).</summary>
    public static Dictionary<string, string>? PspIso(string isoPath)
    {
        var sfo = IsoFile(isoPath, "PSP_GAME", "PARAM.SFO");
        return sfo == null ? null : ParamSfo.Parse(sfo);
    }

    // ───────────── 3DS ─────────────
    /// <summary>Identifiant de titre 3DS (16 chiffres hexadécimaux, celui des réglages par jeu d'Azahar) d'une cartouche .3ds / .cci non chiffrée.</summary>
    public static string? N3dsTitleId(string path)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".3ds" or ".cci")) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var head = Read(fs, 0, 0x200);
            if (head == null || Encoding.ASCII.GetString(head, 0x100, 4) != "NCSD") return null;
            long partition = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(0x120)) * 0x200L;
            var ncch = Read(fs, partition, 0x200);
            if (ncch == null || Encoding.ASCII.GetString(ncch, 0x100, 4) != "NCCH") return null;
            ulong program = BinaryPrimitives.ReadUInt64LittleEndian(ncch.AsSpan(0x118));
            return program == 0 ? null : program.ToString("X16");
        }
        catch { return null; }
    }

    // ───────────── Wii U (jeu décompressé : meta\meta.xml) ─────────────
    /// <summary>
    /// meta\meta.xml d'un jeu Wii U décompressé (le .rpx est dans code\) : identifiant de titre (16 chiffres, celui des
    /// profils de jeu de Cemu), identifiant GameTDB (code produit + code éditeur, ex. ARPP01) et titre anglais.
    /// </summary>
    public static (string TitleId, string? TdbId, string? Title)? WiiUMeta(string romPath)
    {
        try
        {
            string p = romPath.TrimEnd('\\');
            string? gameDir = File.Exists(p) ? Path.GetDirectoryName(Path.GetDirectoryName(p)) : p;   // …\code\x.rpx → dossier du jeu
            string meta = Path.Combine(gameDir ?? "", "meta", "meta.xml");
            if (!File.Exists(meta)) return null;
            var doc = System.Xml.Linq.XDocument.Load(meta);
            string Get(string name) => doc.Root?.Element(name)?.Value.Trim() ?? "";
            string tid = Get("title_id");
            if (tid.Length == 0 || !ulong.TryParse(tid, System.Globalization.NumberStyles.HexNumber, null, out ulong id) || id == 0) return null;
            string product = Get("product_code"), company = Get("company_code");
            string? tdb = product.Length >= 4 && company.Length >= 2 ? product[^4..] + company[^2..] : null;
            string title = Get("longname_en").Replace('\n', ' ').Replace('\r', ' ').Trim();
            return (id.ToString("x16"), tdb, title.Length > 0 ? title : null);
        }
        catch { return null; }
    }

    /// <summary>Région d'après un identifiant Nintendo (4e caractère) ou PS3 (3e caractère).</summary>
    public static string RegionOf(string id)
    {
        if (id.Length == 9 && (id.StartsWith('B') || id.StartsWith('N')))
            return id[2] switch { 'E' => "eu", 'U' => "us", 'J' or 'A' or 'K' or 'H' => "jp", _ => "" };
        if (id.Length >= 4)
            return id[3] switch { 'E' => "us", 'J' or 'K' or 'W' => "jp", 'P' or 'D' or 'F' or 'S' or 'I' or 'H' or 'X' or 'Y' or 'Z' or 'U' or 'V' => "eu", _ => "" };
        return "";
    }
}
