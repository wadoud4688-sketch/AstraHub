using System.Buffers.Binary;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Jeu trouvé sur un disque. <paramref name="Path"/> : fichier ou dossier à lancer ; <paramref name="Home"/> : ce qui forme
/// le jeu (le fichier lui-même, ou le dossier du jeu) ; <paramref name="Console"/> : console lue dans le fichier, vide pour
/// un fichier reconnu seulement parce que c'est un jeu connu qui a changé de place (<paramref name="Key"/>).
/// </summary>
public sealed record FoundRom(string Path, string Home, string Console, string Key = "", bool Extra = false);

/// <summary>Jeu connu dont le fichier n'est plus à sa place.</summary>
public sealed record MissingRom(string Key, string Path, long Size);

/// <summary>Ce qu'il faut ajouter à un émulateur pour que ses jeux trouvés apparaissent.</summary>
public sealed record RomPlacement(Emulator Emulator, List<string> Folders, List<string> Files);

/// <summary>
/// Recherche des jeux de console sur tout le PC, quel que soit le nom des dossiers : un fichier n'est retenu que si son
/// contenu prouve de quelle console il vient (en-tête de cartouche, système de fichiers du disque). Une image .iso de
/// Windows ou d'un pilote n'est donc jamais prise pour un jeu. Rien n'est déplacé, copié ni modifié.
/// Les formats qui ne disent pas leur console (.chd, .cue, .zip…) ne sont suivis que s'ils étaient déjà connus d'AstraHub.
/// </summary>
public static class RomFinder
{
    /// <summary>Profondeur des dossiers visités sous chaque disque.</summary>
    public const int Depth = 9;

    /// <summary>Dossiers visités nulle part : données des programmes, jeux PC, disques internes des émulateurs, contenu décompressé.</summary>
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "AppData", "node_modules", "site-packages", "__pycache__", "steamapps", "XboxGames", "WindowsApps", "WpSystem",
        "dev_hdd0", "dev_hdd1", "dev_flash", "dev_flash2", "dev_flash3", "nand", "sdmc", "romfs", "exefs", "System Volume Information",
    };
    /// <summary>Dossiers de Windows, à la racine d'un disque seulement.</summary>
    private static readonly HashSet<string> SkippedAtRoot = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "Recovery", "PerfLogs", "MSOCache", "Config.Msi", "Documents and Settings",
    };
    /// <summary>Extensions dont le contenu dit la console.</summary>
    private static readonly HashSet<string> Certain = new(StringComparer.OrdinalIgnoreCase)
    {
        ".nsp", ".xci", ".iso", ".gcm", ".rvz", ".wbfs", ".ciso", ".gcz", ".wua", ".wud", ".wux", ".rpx", ".3ds", ".cci", ".cia",
        ".nds", ".gba", ".gb", ".gbc", ".nes", ".n64", ".z64", ".v64", ".sfc", ".smc", ".sms", ".gg", ".gdi",
    };

    private readonly record struct Entry(string Name, bool Folder, long Size);

    // ───────────── Recherche ─────────────
    /// <summary>Disques où chercher : les disques du PC, et les clés USB quand la recherche est demandée par l'utilisateur.</summary>
    public static List<string> Drives(bool removable) =>
        DriveInfo.GetDrives().Where(d => (d.DriveType == DriveType.Fixed || removable && d.DriveType == DriveType.Removable) && d.IsReady)
            .Select(d => d.RootDirectory.FullName).ToList();

    /// <summary>
    /// Cherche les jeux des émulateurs donnés. Fil à part : en priorité d'arrière-plan de Windows (processeur, disque et
    /// mémoire) quand personne n'attend le résultat. <paramref name="stop"/> l'interrompt (une partie commence) : null.
    /// </summary>
    public static Task<List<FoundRom>?> SearchAsync(IReadOnlyList<Emulator> emulators, IReadOnlyList<MissingRom> missing, IReadOnlyList<string> roots, bool background, Func<bool> stop)
    {
        var done = new TaskCompletionSource<List<FoundRom>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            if (background) SetThreadPriority(GetCurrentThread(), BackgroundBegin);
            try { done.SetResult(Search(emulators, missing, roots, stop)); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Recherche des jeux", Priority = ThreadPriority.BelowNormal };
        thread.Start();
        return done.Task;
    }

    public static List<FoundRom>? Search(IReadOnlyList<Emulator> emulators, IReadOnlyList<MissingRom> missing, IReadOnlyList<string> roots, Func<bool> stop)
    {
        var found = new List<FoundRom>();
        var extensions = emulators.SelectMany(EmulatorService.ExtensionSet).Where(Certain.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool ps3 = emulators.Any(e => EmuImport.FamilyOf(e) == "rpcs3"), ps4 = emulators.Any(e => EmuImport.FamilyOf(e) == "shadps4");
        // Un nom trop banal (EBOOT.BIN, game.bin…) ne suffit pas à reconnaître un jeu connu.
        var wanted = missing.Where(m => Path.GetFileName(m.Path) is { Length: >= 8 } n && !n.Equals("EBOOT.BIN", StringComparison.OrdinalIgnoreCase)).GroupBy(m => Path.GetFileName(m.Path.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var byExtension = extensions.GetAlternateLookup<ReadOnlySpan<char>>();
        var byName = wanted.GetAlternateLookup<ReadOnlySpan<char>>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0, ReturnSpecialDirectories = false };
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var todo = new Stack<(string Dir, int Depth)>();
        foreach (string root in roots.Reverse()) todo.Push((root, 0));
        var folders = new List<string>();
        int turns = 0;
        while (todo.Count > 0)
        {
            if (++turns % 64 == 0 && stop()) return null;
            var (dir, depth) = todo.Pop();
            if (!visited.Add(Path.TrimEndingDirectorySeparator(dir))) continue;
            folders.Clear();
            bool game = false;
            try
            {
                var entries = new FileSystemEnumerable<Entry>(dir, (ref FileSystemEntry e) => new Entry(e.FileName.ToString(), e.IsDirectory, e.IsDirectory ? 0 : e.Length), options)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) =>
                    {
                        if (e.IsDirectory) return (e.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) == 0;
                        // Fichier resté dans le nuage (OneDrive…) : le lire le téléchargerait.
                        if ((e.Attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0) return false;
                        return byExtension.Contains(Path.GetExtension(e.FileName)) || byName.ContainsKey(e.FileName);
                    },
                };
                foreach (var (name, folder, size) in entries)
                {
                    if (!folder)
                    {
                        string path = Path.Combine(dir, name);
                        if (Certain.Contains(Path.GetExtension(name)) && Console(path, size) is { } console)
                            found.Add(new FoundRom(path, console == "wiiu" && path.EndsWith(".rpx", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dir)! : path, console, Extra: IsExtra(name)));
                        else if (wanted.TryGetValue(name, out var same))
                            found.AddRange(same.Where(m => m.Size <= 0 || m.Size == size).Select(m => new FoundRom(path, path, "", m.Key)));
                    }
                    else if (ps3 && name.Equals("PS3_GAME", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(dir, name, "PARAM.SFO")) && File.Exists(Path.Combine(dir, name, "USRDIR", "EBOOT.BIN")))
                    {
                        found.Add(new FoundRom(dir, dir, "ps3"));
                        game = true;
                    }
                    else if (ps4 && name.Equals("sce_sys", StringComparison.OrdinalIgnoreCase) && EmulatorService.SceGames(dir, vita: false).FirstOrDefault(g => Same(Path.GetDirectoryName(g.Path)!, dir)) is { } sce)
                    {
                        found.Add(new FoundRom(sce.Path, dir, "ps4"));
                        game = true;
                    }
                    else if (depth < Depth && !Skipped.Contains(name) && name[0] is not ('$' or '.') && !(depth == 0 && Path.GetPathRoot(dir) == dir && SkippedAtRoot.Contains(name)))
                        folders.Add(Path.Combine(dir, name));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            // Le contenu d'un jeu en dossier n'a pas à être visité.
            if (!game) foreach (string sub in folders) todo.Push((sub, depth + 1));
        }
        return found;
    }

    private static bool Same(string a, string b) => Path.TrimEndingDirectorySeparator(a).Equals(Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Mise à jour ou contenu additionnel : présent dans le dossier d'un jeu, mais pas un jeu à lui seul.</summary>
    private static bool IsExtra(string name) => EmuLibrary.NotAGame.IsMatch(name) || DiscIds.SwitchTitleId(name) is { } id && !DiscIds.IsSwitchBase(id);

    // ───────────── Console d'un fichier ─────────────
    /// <summary>Console (identifiant de <see cref="ConsoleCatalog"/>) prouvée par le contenu du fichier, ou null.</summary>
    public static string? Console(string path, long size)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            switch (ext)
            {
                case ".iso":
                    if (DiscIds.IsoConsole(path) is { } disc)
                        // Les disques PS1 et PS2 ont tous deux un SYSTEM.CNF : « BOOT2 » pour la PS2, « BOOT » pour la PS1.
                        return disc != "ps2" ? disc : DiscIds.IsoFile(path, "SYSTEM.CNF") is { } cnf && Encoding.ASCII.GetString(cnf).Contains("BOOT2", StringComparison.OrdinalIgnoreCase) ? "ps2" : "ps1";
                    return Nintendo();
                case ".gcm" or ".rvz" or ".wbfs" or ".ciso": return Nintendo();
                // Formats propres à Cemu : l'extension suffit, le poids écarte un fichier vide ou coupé.
                case ".wua" or ".wud" or ".wux": return size > 20_000_000 ? "wiiu" : null;
                case ".rpx": return DiscIds.WiiUMeta(path) != null ? "wiiu" : null;
            }
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = new byte[0x200];
            int n = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            if (n < 0x40) return null;
            uint first = BinaryPrimitives.ReadUInt32BigEndian(head);
            uint At(int offset) => BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(offset));
            return ext switch
            {
                ".nsp" => first == 0x50465330 && SwitchTitle(fs) ? "switch" : null,                          // PFS0
                ".xci" => At(0x100) == 0x48454144 ? "switch" : null,                                         // HEAD
                ".gcz" => first == 0x01C00BB1 ? head[4] == 1 ? "wii" : "gc" : null,
                ".3ds" or ".cci" => At(0x100) == 0x4E435344 ? "3ds" : null,                                  // NCSD
                ".cia" => first == 0x20200000 ? "3ds" : null,
                ".nds" => head[0x15C] == 0x56 && head[0x15D] == 0xCF ? "ds" : null,                          // somme de contrôle du logo
                ".gba" => head[0xB2] == 0x96 && At(4) == 0x24FFAE51 ? "gba" : null,
                ".gb" or ".gbc" => At(0x104) == 0xCEED6666 ? ext[1..] : null,
                ".nes" => first == 0x4E45531A ? "nes" : null,
                ".n64" or ".z64" or ".v64" => first is 0x80371240 or 0x40123780 or 0x37804012 ? "n64" : null,
                ".sfc" or ".smc" => Snes(fs) ? "snes" : null,
                ".sms" or ".gg" => Read(fs, 0x7FF0, 8) is { } sega && Encoding.ASCII.GetString(sega) == "TMR SEGA" ? ext[1..] : null,
                ".gdi" => size < 8192 && Regex.IsMatch(Encoding.ASCII.GetString(head, 0, n), @"^\s*\d+\s+1\s+0\s+4\s+2352\s") ? "dc" : null,
                _ => null,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }

        string? Nintendo() => DiscIds.Nintendo(path) is { } id ? id.Wii ? "wii" : "gc" : null;
    }

    /// <summary>
    /// Paquet Switch qui contient des .nca, comme tous les jeux : une copie de carte SD est pleine de fichiers .nsp
    /// (exefs.nsp, hbl.nsp…) qui sont des morceaux de système, pas des jeux.
    /// </summary>
    private static bool SwitchTitle(FileStream fs)
    {
        if (Read(fs, 4, 8) is not { } counts) return false;
        uint files = BinaryPrimitives.ReadUInt32LittleEndian(counts), names = BinaryPrimitives.ReadUInt32LittleEndian(counts.AsSpan(4));
        return files is > 0 and < 10000 && names < 1 << 20 && Read(fs, 16 + files * 24L, (int)names) is { } table && Encoding.ASCII.GetString(table).Contains(".nca", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Cartouche Super Nintendo : la somme de contrôle et son complément (aux adresses LoROM ou HiROM) se répondent.</summary>
    private static bool Snes(FileStream fs)
    {
        int copier = (int)(fs.Length % 1024);
        if (copier is not (0 or 512) || fs.Length is < 0x8000 or > 0x800000 + 512) return false;
        foreach (int at in new[] { 0x7FDC, 0xFFDC, 0x40FFDC })
            if (Read(fs, at + copier, 4) is { } sums && BinaryPrimitives.ReadUInt16LittleEndian(sums) is var a && BinaryPrimitives.ReadUInt16LittleEndian(sums.AsSpan(2)) is var b && a + b == 0xFFFF && a != 0 && b != 0)
                return true;
        return false;
    }

    private static byte[]? Read(FileStream fs, long at, int length)
    {
        if (at + length > fs.Length) return null;
        fs.Position = at;
        var bytes = new byte[length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    // ───────────── Rangement ─────────────
    /// <summary>
    /// Pour chaque émulateur, les dossiers et fichiers à ajouter pour que ses jeux trouvés soient listés. Le dossier d'un jeu
    /// est suivi (les prochains jeux y seront vus aussitôt) s'il ne contient que des jeux sûrs de la même console ; dans un
    /// dossier fourre-tout (Téléchargements, Bureau, racine d'un disque…), seul le fichier du jeu est ajouté.
    /// </summary>
    public static List<RomPlacement> Place(IReadOnlyList<Emulator> emulators, IReadOnlyList<FoundRom> found, IReadOnlyCollection<string> general)
    {
        bool Broad(string folder) => folder.Length <= 3 || general.Any(g => EmulatorService.IsSameOrInside(g, folder));
        var result = new List<RomPlacement>();
        foreach (var e in emulators)
        {
            var mine = found.Where(f => Fits(e, f)).ToList();
            if (mine.Count == 0) continue;
            var listed = EmulatorService.ScanRoms(e).Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var certain = mine.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var clean = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var ignored = e.IgnoredFolders.ToList();
            List<string> folders = new(), files = new();
            foreach (var game in mine.Where(f => !f.Extra && !listed.Contains(f.Path) && !ignored.Any(i => EmulatorService.IsSameOrInside(f.Path, i))))
            {
                if (folders.Any(d => EmulatorService.IsSameOrInside(game.Home, d))) continue;
                string folder = Path.GetDirectoryName(game.Home)!;
                if (Broad(folder) || !Clean(folder)) { files.Add(game.Path); continue; }
                // Un dossier par jeu : le dossier qui les réunit est suivi, pas chacun d'eux.
                while (Path.GetDirectoryName(folder) is { } up && !Broad(up) && mine.Any(o => EmulatorService.IsSameOrInside(o.Path, up) && !EmulatorService.IsSameOrInside(o.Path, folder)) && Clean(up)) folder = up;
                folders.RemoveAll(d => EmulatorService.IsSameOrInside(d, folder));
                files.RemoveAll(f => EmulatorService.IsSameOrInside(f, folder));
                folders.Add(folder);
            }
            if (folders.Count + files.Count > 0) result.Add(new RomPlacement(e, folders, files));

            // Vrai si l'émulateur ne listerait que des jeux sûrs dans ce dossier (ni homebrews, ni images d'autres systèmes).
            bool Clean(string folder)
            {
                if (clean.TryGetValue(folder, out bool known)) return known;
                var extensions = EmulatorService.ExtensionSet(e);
                int seen = 0;
                bool ok = true;
                try
                {
                    foreach (string file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = EmulatorService.RomDepth, IgnoreInaccessible = true }))
                        if (++seen > 20000 || extensions.Contains(Path.GetExtension(file)) && !certain.Contains(file)) { ok = false; break; }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ok = false; }
                return clean[folder] = ok && !ignored.Any(i => EmulatorService.IsSameOrInside(i, folder));
            }
        }
        return result;
    }

    /// <summary>Le jeu trouvé peut-il être lancé par cet émulateur ?</summary>
    private static bool Fits(Emulator e, FoundRom f)
    {
        string family = EmuImport.FamilyOf(e);
        if (f.Console == "ps4") return family == "shadps4";
        if (f.Console == "ps3" && Directory.Exists(f.Path)) return family == "rpcs3";
        if (!EmulatorService.ExtensionSet(e).Contains(Path.GetExtension(f.Path))) return false;
        string id = ConsoleCatalog.For(e, f.Path).Id;
        if (f.Console.Length == 0) return f.Key.StartsWith(id + ":", StringComparison.Ordinal);
        return id == f.Console || id is "wii" or "gc" && f.Console is "wii" or "gc";
    }

    /// <summary>Dossiers personnels de Windows (profil, Bureau, Téléchargements, Documents…).</summary>
    private static List<string> UserFolders()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<string> { user, Path.Combine(user, "Downloads"), Path.Combine(user, "OneDrive") };
        foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
                     Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonDocuments })
            list.Add(Environment.GetFolderPath(f));
        return list;
    }

    /// <summary>
    /// Dossier à surveiller pour suivre <paramref name="folder"/> : le plus haut que l'utilisateur peut déplacer ou renommer.
    /// Windows refuse de déplacer un dossier dont un sous-dossier est surveillé, et ne signale pas le déplacement du dossier
    /// surveillé lui-même : surveiller « C:\Jeux » plutôt que « C:\Jeux\ROM » évite les deux. Null à la racine d'un disque.
    /// </summary>
    public static string? WatchPoint(string folder)
    {
        if (folder.Length <= 3) return null;
        var firm = UserFolders();
        foreach (var f in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData,
                     Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.Windows })
            firm.Add(Environment.GetFolderPath(f));
        firm.RemoveAll(f => f.Length == 0);
        string point = folder;
        while (!firm.Any(f => EmulatorService.IsSameOrInside(f, point)) && Path.GetDirectoryName(point) is { Length: > 3 } up && !firm.Any(f => EmulatorService.IsSameOrInside(f, up))) point = up;
        return point;
    }

    /// <summary>Dossiers fourre-tout ou réservés à autre chose, à ne jamais suivre en entier (ni ceux qui les contiennent).</summary>
    public static List<string> General(AppSettings settings)
    {
        var list = UserFolders();
        list.AddRange(settings.GameFolders);
        list.AddRange(settings.Emulators.Select(e => Path.GetDirectoryName(e.ExePath) ?? ""));
        return list.Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ───────────── Jeux qui ne sont plus à leur place ─────────────
    /// <summary>Le fichier ou le dossier a disparu alors que son disque est bien là (un disque débranché ne compte pas).</summary>
    public static bool Gone(string path)
    {
        try { return path.Length > 3 && !File.Exists(path) && !Directory.Exists(path) && Path.GetPathRoot(path) is { Length: > 0 } drive && Directory.Exists(drive); }
        catch (Exception ex) when (ex is ArgumentException or IOException) { return false; }
    }

    /// <summary>Jeux connus et leur dernier emplacement : celui noté à la dernière vérification, sinon celui de la dernière partie.</summary>
    public static List<MissingRom> Known(AppSettings settings) =>
        settings.Emu.Places.Select(p => new MissingRom(p.Key, p.Value.Path, p.Value.Size))
            .Concat(settings.RomPlays.Where(p => !settings.Emu.Places.ContainsKey(p.Key)).Select(p => new MissingRom(p.Key, p.Value.RomPath, 0))).ToList();

    // ───────────── Windows ─────────────
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000, RecallOnDataAccess = (FileAttributes)0x400000;
    /// <summary>THREAD_MODE_BACKGROUND_BEGIN : processeur, disque et mémoire du fil passent après tout le reste.</summary>
    private const int BackgroundBegin = 0x10000;
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetThreadPriority(IntPtr thread, int priority);
}
