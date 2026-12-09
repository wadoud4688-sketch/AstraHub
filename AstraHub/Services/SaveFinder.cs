using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Jeu dont les sauvegardes peuvent être mises à l'abri : jeu PC de la bibliothèque, ou jeu d'émulateur.</summary>
public sealed class SaveTarget
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public Game? Game { get; init; }
    public EmuGame? Emu { get; init; }
    public string Where => Emu?.Console.Name ?? Game?.StoreName ?? "PC";
    public string CoverPath => Game?.CoverPath ?? (Emu == null ? "" : RomCovers.Cached(Emu.Key) ?? "");
    public bool CoverIsIcon => Game?.CoverIsIcon ?? false;

    public static SaveTarget Of(Game g) => new() { Key = "pc:" + g.Id, Name = g.Name, Game = g };
    public static SaveTarget Of(EmuGame g) => new() { Key = "emu:" + g.Key, Name = g.Title, Emu = g };
}

/// <summary>Emplacement de sauvegarde trouvé : dossier entier ou fichier, et comment il a été trouvé.</summary>
public record SaveSource(string Path, bool IsDir, string Origin);

/// <summary>
/// Trouve où un jeu range ses sauvegardes, sans jamais deviner un dossier partagé :
/// <list type="number">
/// <item>dossiers choisis par l'utilisateur ;</item>
/// <item>liste publique Ludusavi (tirée de PCGamingWiki), par identifiant Steam puis par nom ;</item>
/// <item>moteur du jeu : Unity (app.info) et Unreal (nom du projet) rangent leurs sauvegardes à un endroit connu ;</item>
/// <item>émulateurs : emplacement documenté de chacun, par identifiant du jeu.</item>
/// </list>
/// </summary>
public static class SaveFinder
{
    public const string ListUrl = "https://raw.githubusercontent.com/mtkennerly/ludusavi-manifest/master/data/manifest.yaml";
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromMinutes(3) };

    private static string ListFile => Path.Combine(AppPaths.Root, "sauvegardes_liste.gz");
    private static string IndexFile => Path.Combine(AppPaths.Root, "sauvegardes_index.json");

    public class IndexedGame
    {
        public string Title { get; set; } = "";
        public List<string> Paths { get; set; } = new();
        /// <summary>Fichiers ou dossiers de réglages du jeu (étiquette « config » de la liste), pour <see cref="GameConfig"/>.</summary>
        public List<string> Config { get; set; } = new();
    }
    public class Index
    {
        public string ETag { get; set; } = "";
        public DateTime Checked { get; set; }
        /// <summary>Jeux de la bibliothèque pour lesquels la liste a été lue.</summary>
        public string Library { get; set; } = "";
        public Dictionary<string, IndexedGame> Games { get; set; } = new();
    }

    private static Index? _index;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    // ───────────── Liste publique ─────────────
    // « cfg » : index qui garde aussi les emplacements de réglages (2.13) ; un index plus ancien est relu une fois.
    private static string Signature(IEnumerable<Game> games) =>
        Fmt.ShortHash("cfg|" + string.Join("|", games.Select(g => g.Id + g.Name + g.SteamAppId + g.InstallDir).Order()));

    /// <summary>
    /// Prépare l'index des jeux de la bibliothèque. Une fois toutes les deux semaines, la liste publique est actualisée
    /// (simple téléchargement d'un fichier : rien sur les jeux ni sur l'utilisateur n'est envoyé).
    /// </summary>
    public static async Task PrepareAsync(IReadOnlyList<Game> games, bool allowDownload)
    {
        await Gate.WaitAsync();
        try
        {
            var index = _index ??= Store.Load<Index>(IndexFile);
            bool fresh = File.Exists(ListFile) && DateTime.Now - index.Checked < TimeSpan.FromDays(14);
            bool downloaded = false;
            if (allowDownload && !fresh)
            {
                try { downloaded = await DownloadAsync(index); index.Checked = DateTime.Now; }
                catch (Exception e) { Log.Error("Liste publique des sauvegardes", e); }
            }
            string signature = Signature(games);
            if (!File.Exists(ListFile)) return;
            if (!downloaded && index.Library == signature) { Store.Save(IndexFile, index); return; }
            index.Games = await Task.Run(() => { using var s = OpenList(); return Match(s, games); });
            index.Library = signature;
            Store.Save(IndexFile, index);
            Log.Info($"Sauvegardes : {index.Games.Values.Count(g => g.Paths.Count > 0)} jeu(x) de la bibliothèque trouvés dans la liste publique, {index.Games.Values.Count(g => g.Config.Count > 0)} avec leurs réglages.");
        }
        catch (Exception e) { Log.Error("Index des sauvegardes", e); }
        finally { Gate.Release(); }
    }

    private static StreamReader OpenList() => new(new GZipStream(File.OpenRead(ListFile), CompressionMode.Decompress));

    private static async Task<bool> DownloadAsync(Index index)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ListUrl);
        request.Headers.UserAgent.ParseAdd("AstraHub");
        if (index.ETag.Length > 0 && File.Exists(ListFile)) request.Headers.TryAddWithoutValidation("If-None-Match", index.ETag);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == HttpStatusCode.NotModified) return false;
        response.EnsureSuccessStatusCode();
        string tmp = ListFile + ".tmp";
        await using (var source = await response.Content.ReadAsStreamAsync())
        await using (var target = new GZipStream(File.Create(tmp), CompressionLevel.Fastest))
            await source.CopyToAsync(target);
        File.Move(tmp, ListFile, true);
        index.ETag = response.Headers.ETag?.ToString() ?? "";
        return true;
    }

    public static string Norm(string s)
    {
        s = Regex.Replace(s, @"[\s._-]v?\d+(\.\d+)+.*$", "");   // « TerraTech.v1.6.7 »
        return new string(s.Normalize(System.Text.NormalizationForm.FormD).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    private static string Unquote(string s)
    {
        s = s.Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"') return s[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
        if (s.Length >= 2 && s[0] == '\'' && s[^1] == '\'') return s[1..^1].Replace("''", "'");
        return s;
    }

    /// <summary>Clé d'une ligne « clé: » (entre guillemets ou non), ou null.</summary>
    private static string? KeyOf(string line)
    {
        line = line.Trim();
        if (line.EndsWith(": {}")) line = line[..^3];
        return line.EndsWith(':') ? Unquote(line[..^1]) : null;
    }

    /// <summary>Lit la liste (YAML régulier, un niveau = deux espaces) et garde les jeux de la bibliothèque.</summary>
    public static Dictionary<string, IndexedGame> Match(TextReader reader, IReadOnlyList<Game> games)
    {
        var bySteam = games.Where(g => g.SteamAppId.Length > 0).GroupBy(g => g.SteamAppId).ToDictionary(g => g.Key, g => g.First());
        var byName = new Dictionary<string, Game>();
        foreach (var g in games.Where(g => g.SteamAppId.Length == 0))
            foreach (string n in new[] { Norm(g.Name), Norm(Path.GetFileName(g.InstallDir.TrimEnd('\\'))) })
                if (n.Length >= 3) byName.TryAdd(n, g);
        var found = new Dictionary<string, (IndexedGame Game, int Rank)>();

        string title = "", section = "", steam = "", path = "", sub = "";
        var paths = new List<string>();
        var configs = new List<string>();
        var dirs = new List<string>();
        bool save = false, config = false, anyWhen = false, whenOk = false, os = true;
        void EndWhen() { if (anyWhen && os) whenOk = true; os = true; }
        void EndPath()
        {
            if (path.Length > 0)
            {
                if (sub == "when") EndWhen();
                if (save && (!anyWhen || whenOk)) paths.Add(path);
                if (config && (!anyWhen || whenOk)) configs.Add(path);
            }
            path = ""; sub = ""; save = config = false; anyWhen = whenOk = false; os = true;
        }
        void EndGame()
        {
            EndPath();
            if (title.Length > 0 && (paths.Count > 0 || configs.Count > 0))
            {
                Game? match = null; int rank = 0;
                if (steam.Length > 0 && bySteam.TryGetValue(steam, out var bs)) { match = bs; rank = 3; }
                else if (byName.TryGetValue(Norm(title), out var bn)) { match = bn; rank = 2; }
                else if (dirs.Select(Norm).FirstOrDefault(d => d.Length >= 6 && byName.ContainsKey(d)) is string dir) { match = byName[dir]; rank = 1; }
                if (match != null && (!found.TryGetValue(match.Id, out var old) || old.Rank < rank))
                    found[match.Id] = (new IndexedGame { Title = title, Paths = paths.Distinct().ToList(), Config = configs.Distinct().ToList() }, rank);
            }
            title = section = steam = "";
            paths = new(); configs = new(); dirs = new();
        }

        while (reader.ReadLine() is string line)
        {
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("---")) continue;
            int indent = 0;
            while (indent < line.Length && line[indent] == ' ') indent++;
            switch (indent)
            {
                case 0: EndGame(); title = KeyOf(line) ?? ""; break;
                case 2: EndPath(); section = KeyOf(line) ?? ""; break;
                case 4:
                    if (section == "files") { EndPath(); path = KeyOf(line) ?? ""; }
                    else if (section == "installDir") { if (KeyOf(line) is string d) dirs.Add(d); }
                    else if (section == "steam" && line.Trim() is var t && t.StartsWith("id: ")) steam = t[4..].Trim();
                    break;
                case 6 when section == "files":
                    if (sub == "when") EndWhen();
                    sub = KeyOf(line) ?? "";
                    break;
                case >= 8 when section == "files":
                    string v = line.Trim();
                    if (sub == "tags" && v == "- save") save = true;
                    else if (sub == "tags" && v == "- config") config = true;
                    else if (sub == "when")
                    {
                        if (v.StartsWith("- ")) { if (anyWhen) EndWhen(); anyWhen = true; v = v[2..]; }
                        if (v.StartsWith("os: ") && v != "os: windows") os = false;
                    }
                    break;
            }
        }
        EndGame();
        return found.ToDictionary(f => f.Key, f => f.Value.Game);
    }

    // ───────────── Emplacements d'un jeu ─────────────
    private static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    private static string Profile => Folder(Environment.SpecialFolder.UserProfile);
    private static string LocalLow => Path.Combine(Profile, "AppData", "LocalLow");

    /// <summary>Emplacements existants des sauvegardes d'un jeu (vide : aucun trouvé).</summary>
    public static List<SaveSource> Find(SaveTarget t)
    {
        var list = new List<SaveSource>();
        void Add(string path, string origin)
        {
            try
            {
                path = Path.GetFullPath(path).TrimEnd('\\');
                bool dir = Directory.Exists(path);
                if (!dir && !File.Exists(path) || dir && TooBroad(path, t)) return;
                if (list.Any(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || s.IsDir && ProcessUtil.IsUnder(path, s.Path))) return;
                list.RemoveAll(s => dir && ProcessUtil.IsUnder(s.Path, path));
                list.Add(new SaveSource(path, dir, origin));
            }
            catch (Exception e) { Log.Error("Emplacement de sauvegarde " + path, e); }
        }
        if (App.Settings.Saves.Custom.TryGetValue(t.Key, out var custom)) foreach (string c in custom) Add(c, "choisi par vous");
        if (t.Game is Game g)
        {
            var index = _index ??= Store.Load<Index>(IndexFile);
            if (index.Games.TryGetValue(g.Id, out var known))
                foreach (string template in known.Paths)
                    foreach (string p in Resolve(template, g)) Add(p, "liste publique");
            if (g.Source == GameSource.Steam && g.SteamAppId.Length > 0)
                foreach (string p in Resolve($"<root>/userdata/<storeUserId>/{g.SteamAppId}/remote", g)) Add(p, "Steam Cloud");
            foreach (string p in FromEngine(g)) Add(p, "moteur du jeu");
            if (list.Count == 0) foreach (string p in FromName(g)) Add(p, "même nom");
        }
        else if (t.Emu is EmuGame emu)
            foreach (var copy in emu.Copies)
                foreach (string p in FromEmulator(copy.Emulator, copy.Rom, emu.Key)) Add(p, copy.Emulator.Name);
        return list;
    }

    /// <summary>Modèles d'emplacements des réglages du jeu d'après la liste publique (vide : inconnus ou liste jamais lue).</summary>
    public static List<string> ConfigTemplates(Game g)
    {
        var index = _index ??= Store.Load<Index>(IndexFile);
        return index.Games.TryGetValue(g.Id, out var known) ? known.Config.ToList() : new List<string>();
    }

    /// <summary>Jamais un dossier partagé entier : racine d'un lecteur, dossier personnel, Documents, dossier du jeu lui-même…</summary>
    public static bool TooBroad(string path, SaveTarget? t)
    {
        string p = path.TrimEnd('\\');
        if (p.Length <= 3 || Path.GetDirectoryName(p) is not string parent || parent.Length <= 3 && t?.Game?.InstallDir != null && p.Equals(t.Game.InstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
        var shared = new[]
        {
            Profile, Path.Combine(Profile, "AppData"), LocalLow, Path.Combine(Profile, "Saved Games"), Path.Combine(Profile, "Downloads"),
            Folder(Environment.SpecialFolder.LocalApplicationData), Folder(Environment.SpecialFolder.ApplicationData), Folder(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Folder(Environment.SpecialFolder.MyDocuments), "My Games"), Folder(Environment.SpecialFolder.DesktopDirectory),
            Folder(Environment.SpecialFolder.CommonApplicationData), Folder(Environment.SpecialFolder.CommonDocuments), Folder(Environment.SpecialFolder.Windows),
            Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86), Path.GetDirectoryName(Profile) ?? "",
            Path.GetDirectoryName(Folder(Environment.SpecialFolder.CommonDocuments)) ?? "", t?.Game?.InstallDir ?? "",
        };
        if (shared.Any(s => s.Length > 0 && s.TrimEnd('\\').Equals(p, StringComparison.OrdinalIgnoreCase))) return true;
        return ProcessUtil.IsUnder(p, Folder(Environment.SpecialFolder.Windows));
    }

    // ───────────── Modèles de chemins (« <winDocuments>/Jeu/*.sav ») ─────────────
    public static IEnumerable<string> Resolve(string template, Game g)
    {
        string install = g.InstallDir.TrimEnd('\\');
        string path = template.Replace('/', '\\')
            .Replace("<base>", install).Replace("<game>", Path.GetFileName(install))
            .Replace("<storeUserId>", "*").Replace("<osUserName>", Environment.UserName)
            .Replace("<home>", Profile).Replace("<winAppData>", Folder(Environment.SpecialFolder.ApplicationData))
            .Replace("<winLocalAppDataLow>", LocalLow).Replace("<winLocalAppData>", Folder(Environment.SpecialFolder.LocalApplicationData))
            .Replace("<winDocuments>", Folder(Environment.SpecialFolder.MyDocuments))
            .Replace("<winPublic>", Path.GetDirectoryName(Folder(Environment.SpecialFolder.CommonDocuments)) ?? "")
            .Replace("<winProgramData>", Folder(Environment.SpecialFolder.CommonApplicationData))
            .Replace("<winDir>", Folder(Environment.SpecialFolder.Windows));
        if (path.Contains("<root>"))
        {
            string steam = SteamScanner.FindSteamPath(App.Settings.SteamPath);
            if (g.Source != GameSource.Steam || steam.Length == 0) return Array.Empty<string>();
            path = path.Replace("<root>", steam.Replace('/', '\\').TrimEnd('\\'));
        }
        if (path.Contains('<') || !Path.IsPathRooted(path)) return Array.Empty<string>();
        return Glob(path);
    }

    public static IEnumerable<string> Glob(string path)
    {
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<string> current = new[] { parts[0] + "\\" };
        bool recursive = false;
        for (int i = 1; i < parts.Length; i++)
        {
            string part = parts[i];
            bool last = i == parts.Length - 1;
            if (part == "**") { if (last) return current.Where(Directory.Exists).ToList(); recursive = true; continue; }
            bool deep = recursive;
            recursive = false;
            current = current.SelectMany(dir => Entries(dir, part, last, deep)).Take(5000).ToList();
        }
        return current;
    }

    private static IEnumerable<string> Entries(string dir, string pattern, bool last, bool deep)
    {
        if (!deep && pattern.IndexOfAny(new[] { '*', '?', '[' }) < 0)
        {
            string p = Path.Combine(dir, pattern);
            return last ? File.Exists(p) || Directory.Exists(p) ? new[] { p } : Array.Empty<string>() : Directory.Exists(p) ? new[] { p } : Array.Empty<string>();
        }
        if (pattern.Contains('[')) pattern = Regex.Replace(pattern, @"\[[^\]]*\]", "?");
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = deep, IgnoreInaccessible = true, MaxRecursionDepth = 8, AttributesToSkip = FileAttributes.ReparsePoint };
            return last ? Directory.EnumerateFileSystemEntries(dir, pattern, options).ToList() : Directory.EnumerateDirectories(dir, pattern, options).ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    // ───────────── Moteurs de jeu ─────────────
    public static IEnumerable<string> FromEngine(Game g)
    {
        string install = g.InstallDir;
        if (!ProcessUtil.IsSafeGameDir(install) || !Directory.Exists(install)) yield break;
        string[] Dirs(string d, string pattern = "*") { try { return Directory.GetDirectories(d, pattern); } catch { return Array.Empty<string>(); } }
        // Unity : <jeu>_Data\app.info donne l'éditeur et le produit, qui nomment le dossier de LocalLow.
        foreach (string data in Dirs(install, "*_Data"))
        {
            string[] info;
            try { info = File.ReadAllLines(Path.Combine(data, "app.info")); } catch { continue; }
            if (info.Length >= 2 && info[0].Trim().Length > 0 && info[1].Trim().Length > 0)
                yield return Path.Combine(LocalLow, info[0].Trim(), info[1].Trim());
        }
        // Unreal : le nom du projet (dossier qui contient Binaries\Win64 ou Content\Paks) nomme le dossier de AppData\Local.
        foreach (string root in new[] { install }.Concat(Dirs(install)))
            foreach (string project in Dirs(root))
            {
                string name = Path.GetFileName(project);
                if (name.Equals("Engine", StringComparison.OrdinalIgnoreCase)) continue;
                if (!Directory.Exists(Path.Combine(project, "Binaries", "Win64")) && !Directory.Exists(Path.Combine(project, "Binaries", "WinGDK")) && !Directory.Exists(Path.Combine(project, "Content", "Paks"))) continue;
                yield return Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), name, "Saved", "SaveGames");
                yield return Path.Combine(project, "Saved", "SaveGames");
            }
    }

    /// <summary>Dernier recours : dossier portant exactement le nom du jeu, aux endroits où les jeux rangent leurs sauvegardes.</summary>
    private static IEnumerable<string> FromName(Game g)
    {
        string documents = Folder(Environment.SpecialFolder.MyDocuments);
        var names = new[] { Norm(g.Name), Norm(Path.GetFileName(g.InstallDir.TrimEnd('\\'))) }.Where(n => n.Length >= 5).ToHashSet();
        foreach (string root in new[] { Path.Combine(Profile, "Saved Games"), Path.Combine(documents, "My Games"), documents })
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { continue; }
            foreach (string d in dirs) if (names.Contains(Norm(Path.GetFileName(d)))) yield return d;
        }
    }

    // ───────────── Émulateurs ─────────────
    private static string? IniValue(string file, string key)
    {
        try
        {
            foreach (string line in File.ReadLines(file))
                if (line.StartsWith(key, StringComparison.OrdinalIgnoreCase) && line[key.Length..].TrimStart() is { Length: > 0 } rest && rest[0] == '=')
                    return rest[1..].Trim().Trim('"');
        }
        catch { }
        return null;
    }

    public static IEnumerable<string> FromEmulator(Emulator e, RomEntry rom, string key)
    {
        string exeDir = Path.GetDirectoryName(e.ExePath) ?? "", appData = Folder(Environment.SpecialFolder.ApplicationData), documents = Folder(Environment.SpecialFolder.MyDocuments);
        string id = key.Contains(':') ? key[(key.IndexOf(':') + 1)..] : "";
        IEnumerable<string> Safe(Func<IEnumerable<string>> f) { try { return f().ToList(); } catch (Exception ex) { Log.Error("Sauvegardes de " + e.Name, ex); return Array.Empty<string>(); } }
        switch (EmuImport.FamilyOf(e))
        {
            case "yuzu":
                return Safe(() =>
                {
                    string? title = DiscIds.SwitchTitleId(Path.GetFileName(rom.Path.TrimEnd('\\')));
                    if (title == null || EmuTuning.YuzuConfigDir(e) is not string config) return Array.Empty<string>();
                    string nand = IniValue(Path.Combine(config, "qt-config.ini"), "nand_directory") is { Length: > 3 } custom && Directory.Exists(custom.Replace('/', '\\'))
                        ? custom.Replace('/', '\\') : Path.Combine(Path.GetDirectoryName(config)!, "nand");
                    return Glob(Path.Combine(nand, "user", "save", "0000000000000000", "*", title));
                });
            case "rpcs3":
                return Safe(() =>
                {
                    string? ps3 = DiscIds.Ps3InText(id) ?? DiscIds.Ps3InText(rom.Detail + " " + rom.Path);
                    return ps3 == null ? Array.Empty<string>() : Glob(Path.Combine(exeDir, "dev_hdd0", "home", "*", "savedata", ps3 + "*"));
                });
            case "pcsx2":
                return Safe(() =>
                {
                    // Cartes mémoire communes à tous les jeux PS2 : elles sont gardées entières.
                    string? ini = EmuTuning.TargetFor(e, rom).File;
                    if (ini == null) return Array.Empty<string>();
                    string root = Path.GetDirectoryName(Path.GetDirectoryName(ini))!;
                    string cards = IniValue(ini, "MemoryCards") is { Length: > 0 } c ? Path.IsPathRooted(c) ? c : Path.Combine(root, c) : Path.Combine(root, "memcards");
                    return Glob(Path.Combine(cards, "*.ps2"));
                });
            case "ppsspp":
                return Safe(() =>
                {
                    string? ini = EmuTuning.TargetFor(e, rom).File;
                    string? game = DiscIds.PspIdInText(id) ?? DiscIds.PspIdInText(rom.Path);
                    return ini == null || game == null ? Array.Empty<string>() : Glob(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ini))!, "SAVEDATA", game.Replace("-", "") + "*"));
                });
            case "citra":
                return Safe(() =>
                {
                    string? title = DiscIds.N3dsTitleId(rom.Path);
                    if (title is not { Length: 16 }) return Array.Empty<string>();
                    return new[] { Path.Combine(exeDir, "user"), Path.Combine(appData, "Azahar"), Path.Combine(appData, "Lime3DS"), Path.Combine(appData, "Citra") }
                        .Where(Directory.Exists).Take(1)
                        .SelectMany(u => Glob(Path.Combine(u, "sdmc", "Nintendo 3DS", "*", "*", "title", title[..8], title[8..], "data")));
                });
            case "cemu":
                return Safe(() =>
                {
                    if (DiscIds.WiiUMeta(rom.Path) is not { } meta || meta.TitleId is not { Length: 16 } title) return Array.Empty<string>();
                    return new[] { Path.Combine(exeDir, "portable"), exeDir, Path.Combine(appData, "Cemu") }
                        .SelectMany(r => Glob(Path.Combine(r, "mlc01", "usr", "save", title[..8], title[8..])));
                });
            case "dolphin":
                return Safe(() =>
                {
                    string user = new[] { Path.Combine(exeDir, "User"), Path.Combine(documents, "Dolphin Emulator"), Path.Combine(appData, "Dolphin Emulator") }.FirstOrDefault(Directory.Exists) ?? "";
                    if (user.Length == 0 || id.Length < 4) return Array.Empty<string>();
                    if (key.StartsWith("wii:", StringComparison.Ordinal))
                        return Glob(Path.Combine(user, "Wii", "title", "*", Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(id[..4])).ToLowerInvariant(), "data"));
                    return Glob(Path.Combine(user, "GC", "*", "Card *", "*-" + id[..4] + "-*.gci")).Concat(Glob(Path.Combine(user, "GC", "MemoryCard*.raw")));
                });
            case "vita3k":
                return Safe(() =>
                {
                    string? title = DiscIds.SceTitleId(rom.Path) ?? DiscIds.SceTitleId(id);
                    string pref = IniValue(Path.Combine(exeDir, "config.yml"), "pref-path") ?? "";
                    return title == null ? Array.Empty<string>() : new[] { pref, Path.Combine(appData, "Vita3K", "Vita3K"), exeDir }.Where(r => r.Length > 3)
                        .SelectMany(r => Glob(Path.Combine(r.Replace('/', '\\'), "ux0", "user", "*", "savedata", title)));
                });
            case "shadps4":
                return Safe(() => DiscIds.SceTitleId(rom.Detail + " " + rom.Path) is string ps4
                    ? new[] { Path.Combine(exeDir, "user"), Path.Combine(appData, "shadPS4") }.SelectMany(u => Glob(Path.Combine(u, "savedata", "*", ps4))) : Array.Empty<string>());
            default:
                // Consoles à cartouche : le fichier de sauvegarde est à côté du jeu, sous le même nom.
                return Safe(() =>
                {
                    string stem = Path.Combine(Path.GetDirectoryName(rom.Path) ?? "", Path.GetFileNameWithoutExtension(rom.Path));
                    return new[] { ".sav", ".srm", ".dsv", ".eep", ".sra", ".fla", ".mcd" }.Select(x => stem + x).Where(File.Exists);
                });
        }
    }
}
