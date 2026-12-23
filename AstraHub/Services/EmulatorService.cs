using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Émulateur connu : comment le reconnaître et le lancer avec un jeu.</summary>
public record EmulatorKind(string Name, string Platform, string[] ExeNames, string Args, string Extensions, string Hint = "", string Family = "");

/// <summary>Jeu (ROM, image disque ou dossier de jeu) trouvé dans un dossier de ROM.</summary>
public record RomEntry(string Name, string Detail, string Path, long Size)
{
    public string SizeText => Size <= 0 ? "" : Fmt.Bytes(Size);
}

/// <summary>
/// Émulateurs : détection des émulateurs installés, analyse des dossiers de ROM, lancement d'un jeu.
/// Le lancement passe par le lanceur d'AstraHub (processus non élevé, suivi, Super Boost facultatif).
/// </summary>
public class EmulatorService
{
    /// <summary>
    /// Émulateurs reconnus par le nom de leur exécutable. Les arguments sont ceux de la ligne de commande
    /// documentée de chaque émulateur ; ils restent modifiables dans l'onglet.
    /// </summary>
    /// <summary>
    /// PCSX2 : -batch ferme PCSX2 quand on quitte le jeu (sinon sa bibliothèque restait ouverte et la partie ne finissait
    /// jamais pour AstraHub), -fullscreen le lance en plein écran comme les autres émulateurs, -- annonce le jeu.
    /// </summary>
    public const string Pcsx2Args = "-batch -fullscreen -- \"{rom}\"";
    /// <summary>Arguments de PCSX2 avant la 2.20 : le jeu seul, dans une fenêtre ordinaire.</summary>
    public const string Pcsx2OldArgs = "\"{rom}\"";

    public static readonly EmulatorKind[] Known =
    {
        new("RPCS3", "PlayStation 3", new[] { "rpcs3" }, "--no-gui \"{rom}\"", ".iso", "Les jeux en dossier (PS3_GAME) et les jeux installés dans dev_hdd0 sont aussi listés.", "rpcs3"),
        new("Eden", "Nintendo Switch", new[] { "eden" }, "-f -g \"{rom}\"", ".nsp .xci .nca .nro .nso", "-f : plein écran, -g : jeu à lancer.", "yuzu"),
        new("yuzu", "Nintendo Switch", new[] { "yuzu" }, "-f -g \"{rom}\"", ".nsp .xci .nca .nro .nso", "-f : plein écran, -g : jeu à lancer.", "yuzu"),
        new("suyu", "Nintendo Switch", new[] { "suyu" }, "-f -g \"{rom}\"", ".nsp .xci .nca .nro .nso", "", "yuzu"),
        new("Sudachi", "Nintendo Switch", new[] { "sudachi" }, "-f -g \"{rom}\"", ".nsp .xci .nca .nro .nso", "", "yuzu"),
        new("Citron", "Nintendo Switch", new[] { "citron" }, "-f -g \"{rom}\"", ".nsp .xci .nca .nro .nso", "", "yuzu"),
        new("Ryujinx", "Nintendo Switch", new[] { "ryujinx" }, "\"{rom}\"", ".nsp .xci .nca .nro .nso"),
        new("Cemu", "Wii U", new[] { "cemu" }, "-g \"{rom}\"", ".wua .wud .wux .rpx", "Jeux en .wua conseillés ; un jeu décompressé est lancé par son .rpx (dossier code).", "cemu"),
        new("Dolphin", "GameCube / Wii", new[] { "dolphin" }, "-b -e \"{rom}\"", ".iso .rvz .gcm .wbfs .ciso .gcz .wad", "-b : ferme Dolphin en quittant le jeu, -e : jeu à lancer.", "dolphin"),
        new("PCSX2", "PlayStation 2", new[] { "pcsx2" }, Pcsx2Args, ".iso .chd .cso .gz .bin", "-batch : ferme PCSX2 en quittant le jeu, -fullscreen : plein écran.", "pcsx2"),
        new("DuckStation", "PlayStation", new[] { "duckstation" }, "\"{rom}\"", ".cue .chd .iso .pbp .m3u .bin"),
        new("PPSSPP", "PSP", new[] { "ppssppwindows64", "ppssppwindows" }, "\"{rom}\"", ".iso .cso .pbp .chd", "", "ppsspp"),
        new("Azahar", "Nintendo 3DS", new[] { "azahar" }, "\"{rom}\"", ".3ds .cci .cxi .cia .3dsx .app", "", "citra"),
        new("Lime3DS", "Nintendo 3DS", new[] { "lime3ds" }, "\"{rom}\"", ".3ds .cci .cxi .cia .3dsx .app", "", "citra"),
        new("Citra", "Nintendo 3DS", new[] { "citra-qt", "citra" }, "\"{rom}\"", ".3ds .cci .cxi .cia .3dsx .app", "", "citra"),
        new("melonDS", "Nintendo DS", new[] { "melonds" }, "\"{rom}\"", ".nds .dsi", "", "melonds"),
        new("DeSmuME", "Nintendo DS", new[] { "desmume" }, "\"{rom}\"", ".nds"),
        new("mGBA", "Game Boy / Advance", new[] { "mgba" }, "\"{rom}\"", ".gba .gbc .gb .zip"),
        new("Project64", "Nintendo 64", new[] { "project64" }, "\"{rom}\"", ".z64 .n64 .v64 .zip"),
        new("Snes9x", "Super Nintendo", new[] { "snes9x" }, "\"{rom}\"", ".sfc .smc .zip"),
        new("Mesen", "NES / SNES / Game Boy", new[] { "mesen" }, "\"{rom}\"", ".nes .sfc .smc .gb .gbc .zip"),
        new("FCEUX", "NES", new[] { "fceux64", "fceux" }, "\"{rom}\"", ".nes .zip"),
        new("Flycast", "Dreamcast", new[] { "flycast" }, "\"{rom}\"", ".gdi .cdi .chd .cue"),
        new("xemu", "Xbox", new[] { "xemu" }, "-dvd_path \"{rom}\"", ".iso .xiso"),
        new("Xenia", "Xbox 360", new[] { "xenia_canary", "xenia" }, "\"{rom}\"", ".iso .xex .zar"),
        new("shadPS4", "PlayStation 4", new[] { "shadps4" }, "\"{rom}\"", "", "Les jeux PS4 installés (dossier CUSA… avec sce_sys et eboot.bin) sont listés ; {rom} est leur eboot.bin.", "shadps4"),
        new("Vita3K", "PS Vita", new[] { "vita3k" }, "-r {titleid}", "", "Les jeux installés dans Vita3K (ux0\\app\\<identifiant>) sont listés ; -r lance un jeu installé par son identifiant.", "vita3k"),
        new("MAME", "Arcade", new[] { "mame64", "mame" }, "-rompath \"{romdir}\" {romname}", ".zip .7z", "MAME attend le nom court du jeu, pas le chemin du fichier."),
        new("BizHawk", "Multi-systèmes", new[] { "emuhawk" }, "\"{rom}\"", ".nes .sfc .smc .gb .gbc .gba .md .sms .gg .pce .n64 .z64 .zip"),
        new("ares", "Multi-systèmes", new[] { "ares" }, "\"{rom}\"", ".nes .sfc .gb .gbc .gba .md .sms .pce .n64 .z64 .zip"),
        new("RetroArch", "Multi-systèmes", new[] { "retroarch" }, "\"{rom}\"", ".zip .7z .iso .chd .cue",
            "RetroArch a besoin de savoir quel cœur utiliser. Exemple : -L \"{emudir}\\cores\\snes9x_libretro.dll\" \"{rom}\""),
    };

    private static readonly Regex NotAnEmulator = new(@"(cli|cmd|setup|unins|update|updater|crash|helper|installer|redist|room|tool|launcher)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex YuzuCompanion = new(@"^(eden|yuzu|suyu|sudachi|citron)-(cli|cmd)\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Tags = new(@"\s*(\[[^\]]*\]|\([^)]*\))", RegexOptions.Compiled);
    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
        { "Windows", "$Recycle.Bin", "System Volume Information", "ProgramData", "node_modules", ".git", "Temp", "Packages", "Microsoft", "WindowsApps", "Common Files" };

    public const int MaxRoms = 20000;
    /// <summary>Profondeur des sous-dossiers lus dans un dossier de jeux.</summary>
    public const int RomDepth = 5;

    // ───────────── Reconnaissance ─────────────
    /// <summary>Type d'émulateur d'après le nom de l'exécutable (« rpcs3.exe », « Dolphin.exe »…), ou null.</summary>
    public static EmulatorKind? Identify(string exePath)
    {
        string name = Path.GetFileNameWithoutExtension(exePath).ToLowerInvariant();
        foreach (var kind in Known)
            foreach (string prefix in kind.ExeNames)
            {
                if (!name.StartsWith(prefix)) continue;
                string rest = name[prefix.Length..];
                // « dolphin » oui, « dolphintool » non ; « pcsx2-qt », « mame64 », « duckstation-qt-x64 » oui.
                if (rest.Length > 0 && char.IsLetter(rest[0])) continue;
                if (NotAnEmulator.IsMatch(rest)) continue;
                return kind;
            }
        return null;
    }

    /// <summary>
    /// Variantes de yuzu sous un autre nom : le dossier contient « eden-cli.exe » ou « yuzu-cmd.exe » ;
    /// l'émulateur est alors le plus gros exécutable du dossier qui n'est pas un outil annexe.
    /// </summary>
    private static string? YuzuForkExe(string dir, string[] exes)
    {
        if (!exes.Any(e => YuzuCompanion.IsMatch(Path.GetFileName(e)))) return null;
        return exes.Where(e => !NotAnEmulator.IsMatch(Path.GetFileNameWithoutExtension(e)))
            .OrderByDescending(e => { try { return new FileInfo(e).Length; } catch { return 0L; } }).FirstOrDefault();
    }

    public static Emulator Create(string exePath, EmulatorKind? kind, string? name = null)
    {
        string fallback = Path.GetFileNameWithoutExtension(exePath);
        fallback = char.ToUpper(fallback[0]) + fallback[1..];
        return new Emulator
        {
            Name = name ?? kind?.Name ?? fallback,
            Platform = kind?.Platform ?? "Système à préciser",
            ExePath = exePath,
            Args = kind?.Args ?? "\"{rom}\"",
            Extensions = kind?.Extensions ?? "",
            Family = kind?.Family ?? "",
        };
    }

    public static string HintFor(Emulator e) =>
        Known.FirstOrDefault(k => k.Family.Length > 0 ? k.Family == e.Family && k.Name == e.Name : k.Name == e.Name)?.Hint
        ?? Known.FirstOrDefault(k => k.Family.Length > 0 && k.Family == e.Family)?.Hint ?? "";

    // ───────────── Détection ─────────────
    private static IEnumerable<(string dir, int depth)> DefaultRoots()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), 2);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), 2);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), 3);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), 2);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), 3);
        yield return (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 3);
        yield return (Path.Combine(user, "Downloads"), 2);
        foreach (string folder in App.Settings.GameFolders) yield return (folder, 3);
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)) yield return (drive.RootDirectory.FullName, 2);
    }

    private static void Walk(string dir, int depth, Action<string, string[]> visit)
    {
        string[] exes;
        try { exes = Directory.GetFiles(dir, "*.exe"); } catch { return; }
        if (exes.Length > 0) visit(dir, exes);
        if (depth <= 0) return;
        string[] subs;
        try { subs = Directory.GetDirectories(dir); } catch { return; }
        foreach (string sub in subs)
        {
            try
            {
                if (SkippedDirs.Contains(Path.GetFileName(sub))) continue;
                if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
            }
            catch { continue; }
            Walk(sub, depth - 1, visit);
        }
    }

    /// <summary>Cherche les émulateurs installés qui ne sont pas encore dans <paramref name="existing"/>.</summary>
    public static List<Emulator> Detect(ICollection<Emulator> existing, IEnumerable<(string dir, int depth)>? roots = null)
    {
        var known = new HashSet<string>(existing.Select(e => e.ExePath), StringComparer.OrdinalIgnoreCase);
        var found = new List<Emulator>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, depth) in roots ?? DefaultRoots())
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            Walk(root, depth, (dir, exes) =>
            {
                if (!visited.Add(dir)) return;
                var inDir = new List<(string exe, EmulatorKind? kind)>();
                foreach (string exe in exes)
                {
                    var kind = Identify(exe);
                    if (kind != null) inDir.Add((exe, kind));
                }
                // Un seul exécutable par type et par dossier (le premier nom de la liste connue l'emporte).
                var picked = inDir.GroupBy(x => x.kind!.Name).Select(g => g.OrderBy(x => Path.GetFileName(x.exe).Length).First()).ToList();
                if (!picked.Any(p => p.kind!.Family == "yuzu"))
                {
                    string? fork = YuzuForkExe(dir, exes);
                    if (fork != null) picked.Add((fork, null));
                }
                foreach (var (exe, kind) in picked)
                {
                    if (!known.Add(exe)) continue;
                    var emulator = kind != null ? Create(exe, kind) : Create(exe, Known.First(k => k.Name == "yuzu"), Fallback(exe));
                    found.Add(emulator);
                }
            });
        }
        // Deux installations du même émulateur : on les distingue par leur dossier.
        var names = new HashSet<string>(existing.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var e in found)
            if (!names.Add(e.Name))
            {
                e.Name += $" ({Path.GetFileName(Path.GetDirectoryName(e.ExePath))})";
                names.Add(e.Name);
            }
        foreach (var e in found) e.RomFolders = SuggestRomFolders(e);
        return found;

        static string Fallback(string exe)
        {
            string n = Path.GetFileNameWithoutExtension(exe);
            return char.ToUpper(n[0]) + n[1..];
        }
    }

    /// <summary>Dossiers système ou de développement où l'on ne cherche pas de jeux.</summary>
    private static readonly Regex SkipDirs = new(@"^(\$.*|Windows|Program Files.*|ProgramData|AppData|System Volume Information|Recovery|PerfLogs|MSOCache|Config\.Msi|node_modules|\..*)$", RegexOptions.IgnoreCase);
    private static readonly Regex RomDirName = new(@"(^|[ _\-.])(roms?|isos?)($|[ _\-.])", RegexOptions.IgnoreCase);

    /// <summary>
    /// Dossiers nommés « ROM », « Roms… », « ISO… » qui contiennent des jeux de cet émulateur, jusqu'à 3 niveaux sous les
    /// disques, les dossiers de jeux, Documents, Bureau, Téléchargements et le dossier qui contient l'émulateur
    /// (exemple : C:\Emulateurs\Rom Emulateur\Switch rom).
    /// </summary>
    public static List<string> SuggestRomFolders(Emulator e)
    {
        var result = new List<string>();
        var extensions = ExtensionSet(e);
        if (extensions.Count == 0) return result;
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? emuParent = Path.GetDirectoryName(Path.GetDirectoryName(e.ExePath) ?? "");
        var parents = App.Settings.GameFolders.Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName))
            .Append(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)).Append(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))
            .Append(Path.Combine(user, "Downloads"))
            .Concat(emuParent is { Length: > 3 } ? new[] { emuParent } : Array.Empty<string>())
            .Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };

        void Walk(string dir, int depth)
        {
            if (depth > 3 || !visited.Add(dir)) return;
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch { return; }
            foreach (string sub in subs)
            {
                string name = Path.GetFileName(sub);
                if (SkipDirs.IsMatch(name)) continue;
                try { if ((new DirectoryInfo(sub).Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue; } catch { continue; }
                if (RomDirName.IsMatch(name))
                {
                    try
                    {
                        if (Directory.EnumerateFiles(sub, "*", options).Take(5000).Any(f => extensions.Contains(Path.GetExtension(f)) && PlayableIso(e, f)))
                        {
                            if (!result.Any(r => IsSameOrInside(sub, r))) { result.RemoveAll(r => IsSameOrInside(r, sub)); result.Add(sub); }
                            continue;   // ses sous-dossiers sont déjà couverts par l'analyse des jeux
                        }
                    }
                    catch { }
                }
                Walk(sub, depth + 1);
            }
        }
        foreach (string parent in parents) Walk(parent, 1);
        result.RemoveAll(f => Ignored(e, f));
        return result;
    }

    /// <summary>Une image .iso ne compte que si elle est bien de la console de l'émulateur (ISO PS3 ≠ jeu PCSX2).</summary>
    private static bool PlayableIso(Emulator e, string file)
    {
        if (!file.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) return true;
        string id = ConsoleCatalog.For(e, file).Id;
        if (id is not ("ps2" or "ps3" or "psp")) return true;
        string? real = DiscIds.IsoConsole(file);
        return real == null || real == id;
    }

    /// <summary>Dossier ou jeu retiré par l'utilisateur : il n'est plus rajouté automatiquement.</summary>
    public static bool Ignored(Emulator e, string path) => e.IgnoredFolders.ToList().Any(i => IsSameOrInside(path, i));

    /// <summary>Vrai si <paramref name="folder"/> est <paramref name="root"/> ou l'un de ses sous-dossiers.</summary>
    public static bool IsSameOrInside(string folder, string root)
    {
        string f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return f.Equals(r, StringComparison.OrdinalIgnoreCase) || f.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // ───────────── Jeux ─────────────
    public static HashSet<string> ExtensionSet(Emulator e) =>
        new(e.Extensions.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => "." + x.TrimStart('*', '.')).Where(x => x.Length > 1), StringComparer.OrdinalIgnoreCase);

    public static string CleanName(string fileName)
    {
        string name = Tags.Replace(Path.GetFileNameWithoutExtension(fileName), "").Trim(' ', '-', '_');
        return name.Length > 0 ? name : Path.GetFileNameWithoutExtension(fileName);
    }

    public static List<RomEntry> ScanRoms(Emulator e)
    {
        var list = new List<RomEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extensions = ExtensionSet(e);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = RomDepth, IgnoreInaccessible = true };
        foreach (string folder in e.RomFolders.ToList())
        {
            if (!Directory.Exists(folder)) continue;
            try
            {
                if (extensions.Count > 0)
                    foreach (string file in Directory.EnumerateFiles(folder, "*", options))
                    {
                        if (!extensions.Contains(Path.GetExtension(file)) || !seen.Add(file)) continue;
                        long size = 0;
                        try { size = new FileInfo(file).Length; } catch { }
                        list.Add(new RomEntry(CleanName(file), Path.GetFileName(file), file, size));
                        if (list.Count >= MaxRoms) break;
                    }
                if (e.Family == "rpcs3")
                    foreach (string sfo in Directory.EnumerateFiles(folder, "PARAM.SFO", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }))
                    {
                        // Jeu disque en dossier : <jeu>\PS3_GAME\PARAM.SFO
                        string ps3Game = Path.GetDirectoryName(sfo)!;
                        if (Path.GetFileName(ps3Game).Equals("PS3_GAME", StringComparison.OrdinalIgnoreCase)) AddPs3Folder(Path.GetDirectoryName(ps3Game)!);
                    }
            }
            catch (Exception ex) { Log.Error("Analyse des ROM de " + folder, ex); }
        }

        // Jeux suivis un par un (rangés dans Téléchargements, sur le Bureau, à la racine d'un disque…).
        foreach (string file in e.RomFiles.ToList())
        {
            try
            {
                if (Directory.Exists(file)) AddPs3Folder(file);
                else if (!File.Exists(file)) continue;
                else if (EmuImport.FamilyOf(e) == "shadps4") { foreach (var game in SceGames(Path.GetDirectoryName(file)!, vita: false)) if (seen.Add(game.Path)) list.Add(game); }
                else if (extensions.Contains(Path.GetExtension(file)) && seen.Add(file)) list.Add(new RomEntry(CleanName(file), Path.GetFileName(file), file, new FileInfo(file).Length));
            }
            catch (Exception ex) { Log.Error("Lecture du jeu " + file, ex); }
        }

        void AddPs3Folder(string gameDir)
        {
            string sfo = Path.Combine(gameDir, "PS3_GAME", "PARAM.SFO");
            if (!File.Exists(sfo) || !File.Exists(Path.Combine(gameDir, "PS3_GAME", "USRDIR", "EBOOT.BIN")) || !seen.Add(gameDir)) return;
            var info = ParamSfo.Read(sfo);
            list.Add(new RomEntry(info.GetValueOrDefault("TITLE", Path.GetFileName(gameDir)), "Jeu en dossier · " + info.GetValueOrDefault("TITLE_ID", Path.GetFileName(gameDir)), gameDir, 0));
        }

        if (EmuImport.FamilyOf(e) is "shadps4" or "vita3k")
            foreach (string folder in e.RomFolders.ToList().Concat(EmuImport.FamilyOf(e) == "vita3k" ? EmuImport.Vita3KAppDirs(e) : Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var game in SceGames(folder, EmuImport.FamilyOf(e) == "vita3k"))
                    if (seen.Add(game.Path)) list.Add(game);

        if (e.Family == "rpcs3")
        {
            // Jeux installés sur le « disque dur » de RPCS3
            string hdd = Path.Combine(Path.GetDirectoryName(e.ExePath) ?? "", "dev_hdd0", "game");
            if (Directory.Exists(hdd))
                foreach (string dir in Directory.GetDirectories(hdd))
                {
                    string eboot = Path.Combine(dir, "USRDIR", "EBOOT.BIN"), sfo = Path.Combine(dir, "PARAM.SFO");
                    if (!File.Exists(eboot) || !File.Exists(sfo) || !seen.Add(eboot)) continue;
                    var info = ParamSfo.Read(sfo);
                    if (info.GetValueOrDefault("CATEGORY", "HG") is not ("HG" or "DG")) continue;   // ni mises à jour ni données
                    list.Add(new RomEntry(info.GetValueOrDefault("TITLE", Path.GetFileName(dir)), "Jeu installé · " + Path.GetFileName(dir), eboot, 0));
                }
        }
        return list.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Jeux PS4 (dossier avec sce_sys\param.sfo et eboot.bin) ou PS Vita (dossier ux0\app\<identifiant>).</summary>
    public static IEnumerable<RomEntry> SceGames(string folder, bool vita)
    {
        if (!Directory.Exists(folder)) yield break;
        IEnumerable<string> sfos;
        try { sfos = Directory.EnumerateFiles(folder, "param.sfo", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive }).ToList(); }
        catch { yield break; }
        foreach (string sfo in sfos)
        {
            string sceSys = Path.GetDirectoryName(sfo)!;
            if (!Path.GetFileName(sceSys).Equals("sce_sys", StringComparison.OrdinalIgnoreCase)) continue;
            string gameDir = Path.GetDirectoryName(sceSys)!;
            string eboot = Path.Combine(gameDir, "eboot.bin");
            if (!vita && !File.Exists(eboot)) continue;
            var info = ParamSfo.Read(sfo);
            string category = info.GetValueOrDefault("CATEGORY", "gd");
            // Mises à jour (gp…) et contenus additionnels (ac) : ce ne sont pas des jeux.
            if (category.StartsWith("gp", StringComparison.OrdinalIgnoreCase) || category.StartsWith("ac", StringComparison.OrdinalIgnoreCase)) continue;
            string id = info.GetValueOrDefault("TITLE_ID", Path.GetFileName(gameDir));
            string title = info.GetValueOrDefault("TITLE", Path.GetFileName(gameDir)).Replace("™", "").Replace("®", "").Replace('\n', ' ').Trim();
            yield return new RomEntry(title, (vita ? "Jeu PS Vita installé · " : "Jeu PS4 · ") + id, vita ? gameDir : eboot, 0);
        }
    }

    // ───────────── Lancement ─────────────
    public static string BuildArgs(Emulator e, string? romPath)
    {
        if (string.IsNullOrEmpty(romPath)) return "";
        string trimmed = romPath.TrimEnd('\\');
        return e.Args
            .Replace("{rom}", romPath)
            .Replace("{romname}", Path.GetFileNameWithoutExtension(trimmed))
            .Replace("{romdir}", Path.GetDirectoryName(trimmed) ?? "")
            .Replace("{emudir}", Path.GetDirectoryName(e.ExePath) ?? "")
            .Replace("{titleid}", DiscIds.SceTitleId(trimmed) ?? Path.GetFileName(trimmed))
            .Trim();
    }

    /// <summary>
    /// Lance l'émulateur, seul (rom null) ou avec un jeu. <paramref name="finished"/> reçoit, à la fermeture,
    /// si l'émulateur a bien démarré et combien de temps il a tourné.
    /// </summary>
    public static async Task<bool> LaunchAsync(Emulator e, RomEntry? rom, Action<bool, TimeSpan>? finished = null, string? state = null)
    {
        var game = LaunchGame(e, rom, state);
        Action<Game, bool, TimeSpan>? handler = null;
        if (finished != null)
        {
            handler = (g, started, duration) =>
            {
                if (!ReferenceEquals(g, game)) return;
                App.Launcher.Finished -= handler;
                finished(started, duration);
            };
            App.Launcher.Finished += handler;
        }
        bool ok = await App.Launcher.LaunchAsync(game);
        if (!ok && handler != null) App.Launcher.Finished -= handler;
        return ok;
    }

    private static Game LaunchGame(Emulator e, RomEntry? rom, string? state)
    {
        string args = BuildArgs(e, rom?.Path);
        var game = new Game
        {
            Id = "emu_" + e.Id,
            Name = rom == null ? e.Name : $"{rom.Name} ({e.Name})",
            Source = GameSource.Manuel,
            InstallDir = Path.GetDirectoryName(e.ExePath) ?? "",
            ExePath = e.ExePath,
            RomPath = rom?.Path ?? "",
            Settings = new GameSettings { LaunchArgs = state == null ? args : Ps2Resume.Args(args, state), BoostOnLaunch = e.BoostOnLaunch }
        };
        return game;
    }

    /// <summary>
    /// Ancienne fiche du même émulateur, restée à un emplacement disparu (dossier déplacé ou renommé) : même nom de fichier,
    /// même famille, et exécutable introuvable alors que son disque est bien là (un disque externe débranché ne compte pas).
    /// Le dossier du même nom est préféré s'il y en a plusieurs. Null s'il n'y en a pas.
    /// </summary>
    public static Emulator? MovedFrom(Emulator moved, IEnumerable<Emulator> candidates)
    {
        string file = Path.GetFileName(moved.ExePath), folder = Path.GetFileName(Path.GetDirectoryName(moved.ExePath)) ?? "";
        return candidates.Where(e => !ReferenceEquals(e, moved) && e.ExePath.Length > 3 && e.Family == moved.Family
                && Path.GetFileName(e.ExePath).Equals(file, StringComparison.OrdinalIgnoreCase) && !e.Exists
                && Path.GetPathRoot(e.ExePath) is { Length: > 0 } drive && Directory.Exists(drive))
            .OrderByDescending(e => string.Equals(Path.GetFileName(Path.GetDirectoryName(e.ExePath)), folder, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
    }

    /// <summary>
    /// Réunit l'ancienne fiche d'un émulateur déplacé (<paramref name="dead"/>) et celle de son nouvel emplacement : celle
    /// qui marche reste, et reprend le nom d'origine, l'historique des parties (émulateur choisi pour chaque jeu, réussites
    /// et échecs) et les dossiers de jeux encore présents de l'ancienne. L'ancienne fiche est retirée.
    /// </summary>
    public static void Merge(Emulator dead, Emulator live, AppSettings settings)
    {
        foreach (var play in settings.RomPlays.Values) if (play.EmulatorId == dead.Id) play.EmulatorId = live.Id;
        foreach (string key in settings.Emu.Tracks.Keys.Where(k => k.EndsWith("|" + dead.Id, StringComparison.Ordinal)).ToList())
        {
            var old = settings.Emu.Tracks[key];
            settings.Emu.Tracks.Remove(key);
            string to = key[..^dead.Id.Length] + live.Id;
            if (settings.Emu.Tracks.TryGetValue(to, out var t)) { t.Ok += old.Ok; t.Fail += old.Fail; t.Minutes += old.Minutes; if (old.Last > t.Last) t.Last = old.Last; }
            else settings.Emu.Tracks[to] = old;
        }
        foreach (string f in dead.RomFolders)
            if (Directory.Exists(f) && !live.RomFolders.Any(x => x.Equals(f, StringComparison.OrdinalIgnoreCase))) live.RomFolders.Add(f);
        live.RomFiles = live.RomFiles.Union(dead.RomFiles, StringComparer.OrdinalIgnoreCase).ToList();
        live.IgnoredFolders = live.IgnoredFolders.Union(dead.IgnoredFolders, StringComparer.OrdinalIgnoreCase).ToList();
        // « Eden (Eden) » : nom pris parce que l'ancienne fiche s'appelait déjà « Eden ».
        if (live.Name.StartsWith(dead.Name + " (", StringComparison.OrdinalIgnoreCase) && live.Name.EndsWith(')')) live.Name = dead.Name;
        live.BoostOnLaunch |= dead.BoostOnLaunch;
        settings.Emulators.Remove(dead);
        live.Refresh();
    }

    public static async Task EnsureIconAsync(Emulator e)
    {
        if (e.IconPath.Length > 0 && File.Exists(e.IconPath)) return;
        string png = Path.Combine(AppPaths.Covers, "emu_" + Fmt.ShortHash(e.ExePath.ToLowerInvariant()) + ".png");
        if (File.Exists(png) || await IconExtractor.SaveAsync(e.ExePath, png)) e.IconPath = png;
    }
}

/// <summary>Lecture du fichier PARAM.SFO d'un jeu PS3 (titre, identifiant, catégorie).</summary>
public static class ParamSfo
{
    public static Dictionary<string, string> Read(string path)
    {
        try { return Parse(File.ReadAllBytes(path)); }
        catch (Exception e) { Log.Error("PARAM.SFO " + path, e); return new(StringComparer.OrdinalIgnoreCase); }
    }

    public static Dictionary<string, string> Parse(byte[] d)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (d.Length < 20 || d[0] != 0 || d[1] != (byte)'P' || d[2] != (byte)'S' || d[3] != (byte)'F') return result;
            int keys = BitConverter.ToInt32(d, 8), data = BitConverter.ToInt32(d, 12), count = BitConverter.ToInt32(d, 16);
            for (int i = 0; i < count && 20 + (i + 1) * 16 <= d.Length; i++)
            {
                int entry = 20 + i * 16;
                int keyOffset = BitConverter.ToUInt16(d, entry), format = BitConverter.ToUInt16(d, entry + 2);
                int length = BitConverter.ToInt32(d, entry + 4), dataOffset = BitConverter.ToInt32(d, entry + 12);
                int keyStart = keys + keyOffset, keyEnd = Array.IndexOf(d, (byte)0, keyStart);
                if (keyStart >= d.Length || keyEnd < 0 || data + dataOffset + length > d.Length) continue;
                string key = Encoding.UTF8.GetString(d, keyStart, keyEnd - keyStart);
                if (format == 0x0404) result[key] = BitConverter.ToInt32(d, data + dataOffset).ToString();
                else result[key] = Encoding.UTF8.GetString(d, data + dataOffset, Math.Max(0, length)).TrimEnd('\0').Trim();
            }
        }
        catch { }
        return result;
    }
}
