using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Ce qu'une analyse a changé : jeux apparus et jeux désinstallés.</summary>
public sealed record LibraryChange(IReadOnlyList<Game> Added, IReadOnlyList<Game> Removed);

/// <summary>Bibliothèque : fusion des jeux Steam, des dossiers analysés et des ajouts manuels.</summary>
public class LibraryService
{
    private sealed class GameCollection : ObservableCollection<Game>
    {
        public void Replace(Game[] sorted)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var game in sorted) Items.Add(game);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    private readonly GameCollection _games = new();
    public ObservableCollection<Game> Games => _games;
    public event Action? Changed;

    // Copie figée de la liste, refaite après chaque changement par le fil d'interface, seul à modifier la liste. Les
    // autres fils (boost, journal, Auto IA, nettoyage RAM…) la lisent sans risque : parcourir Games pendant une
    // analyse levait une exception, et le service concerné perdait la liste des jeux pour ce relevé.
    private volatile Game[] _snapshot = Array.Empty<Game>();

    public LibraryService() => Games.CollectionChanged += (_, _) => _snapshot = Games.ToArray();

    public bool IsScanning { get; private set; }

    private static readonly Regex NotAGame = new(
        @"unins|setup|install|redist|dxsetup|dxwebsetup|crash|report|helper|updat|patch|config|prereq|dotnet|directx|physx|oalinst|" +
        @"anticheat|battleye|beservice|cefprocess|subprocess|benchmark|dedicated|server|editor|7z|touchup|activation|cleanup|diagnos|" +
        @"handler|notification|overlay|bootstrap|quicksfv|dump|vc_|vcredist",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public void Load() => LoadGames(ReadGames(AppPaths.Library));

    internal static List<Game> ReadGames(string path)
    {
        var games = Store.LoadProfile<List<Game>>(path);
        var ids = new HashSet<string>(games.Count, StringComparer.Ordinal);
        foreach (var game in games)
            if (game == null || string.IsNullOrWhiteSpace(game.Id) || !ids.Add(game.Id))
                throw new InvalidDataException("Jeu absent ou identifiant invalide ou dupliqué.");
        return games;
    }

    // Matérialiser avant de remplacer la liste : un seul événement WPF et une seule copie pour les services.
    internal void LoadGames(IEnumerable<Game> games) =>
        _games.Replace(games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToArray());

    public void Save() => Store.Save(AppPaths.Library, Snapshot());

    /// <summary>Liste des jeux, sûre depuis n'importe quel fil : copie à jour du dernier changement, jamais modifiée.</summary>
    public Game[] Snapshot() => _snapshot;

    /// <summary>Dossiers d'installation de tous les jeux connus (pour les protéger du nettoyage RAM).</summary>
    public List<string> InstallDirs() => Snapshot().Select(g => g.InstallDir).Where(ProcessUtil.IsSafeGameDir).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // ───────────── Analyse ─────────────
    private int _generation;
    private DateTime _soonAt;

    /// <summary>Augmente à chaque analyse terminée : un « jeu inconnu » gardé en cache doit alors être recherché de nouveau.</summary>
    public int Generation => Volatile.Read(ref _generation);

    /// <summary>
    /// Nouvelle analyse demandée depuis n'importe quel fil, au plus une par minute : un jeu installé pendant qu'AstraHub
    /// tourne n'est connu qu'après une analyse, et sans elle sa partie n'est ni suivie ni mesurée.
    /// </summary>
    public bool RescanSoon(string why)
    {
        var now = DateTime.UtcNow;
        if (now - _soonAt < TimeSpan.FromMinutes(1) || System.Windows.Application.Current?.Dispatcher is not { } ui) return false;
        _soonAt = now;
        Log.Info("Analyse relancée : " + why + ".");
        ui.InvokeAsync(async () => { try { await RescanAsync(App.Settings); } catch (Exception e) { Log.Error("Analyse", e); } });
        return true;
    }

    /// <summary>Dossier du jeu si l'exécutable est rangé dans une bibliothèque de lanceur ou un dossier de jeux de l'utilisateur.</summary>
    public static string? LauncherDir(string exePath, IEnumerable<string>? gameFolders = null)
    {
        var m = LauncherPath.Match(exePath);
        if (m.Success) return m.Groups[1].Value;
        foreach (string folder in gameFolders ?? Enumerable.Empty<string>())
        {
            string root = folder.TrimEnd('\\') + "\\";
            if (folder.Length > 3 && exePath.StartsWith(root, StringComparison.OrdinalIgnoreCase) && exePath.IndexOf('\\', root.Length) is int end and > 0)
                return exePath[..end];
        }
        return null;
    }

    private static readonly Regex LauncherPath = new(
        @"^(.+?\\(?:steamapps\\common|Epic Games|XboxGames|GOG Games|GOG Galaxy\\Games|EA Games|Ubisoft Game Launcher\\games)\\[^\\]+)\\",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Où chercher les jeux : copie des réglages, lue hors du fil d'interface.</summary>
    internal sealed record Sources(bool Steam, string SteamPath, bool Stores, IReadOnlyList<string> Folders)
    {
        public static Sources Of(AppSettings s) => new(s.ScanSteam, s.SteamPath, s.ScanStores, s.GameFolders.ToList());
    }

    /// <summary>Jeux présents sur ce PC, sans toucher à la bibliothèque. Lecture de fichiers : à appeler hors du fil d'interface.</summary>
    private static (List<Game> Found, string SteamPath) Find(Sources from)
    {
        string path = from.Steam ? SteamScanner.FindSteamPath(from.SteamPath) : "";
        var list = new List<Game>();
        if (path.Length > 0) list.AddRange(SteamScanner.Scan(path));
        if (from.Stores) list.AddRange(StoreScanner.Scan());
        // Un jeu de Steam ou d'un autre lanceur n'est pas compté une seconde fois par l'analyse des dossiers.
        var launcherDirs = list.Select(g => g.InstallDir).ToList();
        foreach (string folder in from.Folders)
        {
            try { list.AddRange(ScanFolder(folder).Where(g => !launcherDirs.Any(d => SameOrNested(d, g.InstallDir)))); }
            catch (Exception e) { Log.Error("Analyse de " + folder, e); }
        }
        return (list.GroupBy(g => g.Id).Select(g => g.First()).ToList(), path);
    }

    /// <summary>Un jeu a été installé ou désinstallé depuis la dernière analyse. Compare seulement, ne change rien.</summary>
    public async Task<bool> DiffersAsync(AppSettings settings)
    {
        var from = Sources.Of(settings);
        var known = Snapshot();
        return await Task.Run(() =>
        {
            var (found, steamPath) = Find(from);
            var ids = known.Select(g => g.Id).ToHashSet();
            return found.Any(g => !ids.Contains(g.Id)) || Uninstalled(known, found, from, steamPath.Length > 0).Count > 0;
        });
    }

    /// <summary>
    /// Jeux de la bibliothèque qui ne sont plus sur ce PC. Un jeu ajouté à la main n'est retiré que si son dossier entier a
    /// disparu, et aucun jeu ne l'est tant que son disque est débranché : il n'est pas désinstallé, ses réglages l'attendent.
    /// </summary>
    internal static List<Game> Uninstalled(IEnumerable<Game> known, IEnumerable<Game> found, Sources from, bool steamScanned)
    {
        var ids = found.Select(g => g.Id).ToHashSet();
        return known.Where(g => !ids.Contains(g.Id)).Where(g => g.Source == GameSource.Manuel
            ? Path.IsPathFullyQualified(g.ExePath) && !File.Exists(g.ExePath) && !Directory.Exists(g.InstallDir) && !DriveAway(g.ExePath)
            : !KeepMissing(g, steamScanned, from.Stores) && !(Followed(g, from) && DriveAway(g.InstallDir))).ToList();
    }

    /// <summary>Les réglages demandent toujours de chercher ce jeu là où il était.</summary>
    private static bool Followed(Game g, Sources from) => g.Source switch
    {
        GameSource.Steam => from.Steam,
        GameSource.Dossier => from.Folders.Any(f => ProcessUtil.IsUnder(g.InstallDir, f) || SameOrNested(f, g.InstallDir)),
        _ => from.Stores,
    };

    private static bool DriveAway(string path) => Path.IsPathFullyQualified(path) && Path.GetPathRoot(path) is { Length: > 0 } root && !Directory.Exists(root);

    /// <summary>Nouvelle analyse, fusionnée avec la bibliothèque. Renvoie les jeux ajoutés et retirés, ou null si une analyse est déjà en cours.</summary>
    public async Task<LibraryChange?> RescanAsync(AppSettings settings)
    {
        if (IsScanning) return null;
        IsScanning = true;
        Changed?.Invoke();
        try
        {
            var from = Sources.Of(settings);
            var known = Snapshot();
            var (found, steamPath, gone) = await Task.Run(() =>
            {
                var (list, path) = Find(from);
                // Exécutables de chaque jeu : sert au lancement et à la préférence GPU du boost.
                foreach (var g in list)
                {
                    g.Executables = RankExes(g.InstallDir, g.Name).Where(e => !NotAGame.IsMatch(Path.GetFileNameWithoutExtension(e))).ToList();
                    if (g.ExePath.Length == 0) g.ExePath = g.Executables.FirstOrDefault() ?? "";
                }
                return (list, path, Uninstalled(known, list, from, path.Length > 0).Select(g => g.Id).ToHashSet());
            });

            // Fusion sur le fil d'interface : on conserve les réglages propres à chaque jeu.
            var byId = Games.ToDictionary(g => g.Id);
            var foundIds = new HashSet<string>(found.Select(g => g.Id));
            var removed = Games.Where(g => gone.Contains(g.Id)).ToList();
            int kept = Games.Count(g => g.Source != GameSource.Manuel && !foundIds.Contains(g.Id) && !gone.Contains(g.Id));
            if (kept > 0) Log.Info($"Analyse : {kept} jeu(x) non relu(s) mais toujours installé(s) ou sur un disque débranché, gardé(s) avec leurs réglages.");
            // Jeu désinstallé : gardé pour « À finir » (accueil) avec son temps de jeu, avant qu'il quitte la bibliothèque.
            foreach (var old in removed) UnfinishedGames.Remember(old);
            var added = new List<Game>();
            foreach (var g in found)
            {
                if (byId.TryGetValue(g.Id, out var existing))
                {
                    if (!existing.CustomName) existing.Name = g.Name;
                    existing.InstallDir = g.InstallDir;
                    existing.Executables = g.Executables;
                    if (!existing.CustomExe && g.ExePath.Length > 0) existing.ExePath = g.ExePath;
                    if (g.LastPlayed > existing.LastPlayed) existing.LastPlayed = g.LastPlayed;
                    existing.StoreId = g.StoreId;
                    existing.StoreArgs = g.StoreArgs;
                }
                else
                {
                    // Jeu connu jusqu'ici par l'analyse des dossiers, désormais reconnu par son lanceur : ses réglages le suivent.
                    if (g.IsStore && removed.FirstOrDefault(o => o.Source == GameSource.Dossier && SameOrNested(o.InstallDir, g.InstallDir)) is { } twin)
                    {
                        g.Settings = twin.Settings;
                        g.Hidden = twin.Hidden;
                        if (twin.LastPlayed > g.LastPlayed) g.LastPlayed = twin.LastPlayed;
                        if (twin.CustomName) { g.Name = twin.Name; g.CustomName = true; }
                        if (twin.CustomCover) { g.CoverPath = twin.CoverPath; g.CoverIsIcon = twin.CoverIsIcon; g.CustomCover = true; }
                        if (twin.CustomExe) { g.ExePath = twin.ExePath; g.CustomExe = true; }
                    }
                    added.Add(g);
                }
            }
            if (removed.Count != 0 || added.Count != 0)
            {
                var removedIds = removed.Select(g => g.Id).ToHashSet();
                LoadGames(Games.Where(g => !removedIds.Contains(g.Id)).Concat(added));
            }
            Interlocked.Increment(ref _generation);
            Save();
            Log.Info($"Analyse : {found.Count} jeux détectés ({found.Count(g => g.Source == GameSource.Steam)} Steam, {found.Count(g => g.IsStore)} autres lanceurs).");
            if (await ResolveCoversAsync(steamPath, settings.DownloadCovers)) Save();
            return new LibraryChange(added, removed);
        }
        finally
        {
            IsScanning = false;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Jeu de lanceur absent d'une analyse mais toujours installé (fichier du lanceur lu pendant qu'il le réécrivait) :
    /// il reste dans la bibliothèque avec ses réglages. Seule une vraie désinstallation le retire.
    /// </summary>
    public static bool KeepMissing(Game g, bool steamScanned, bool storesScanned)
    {
        try
        {
            if (g.Source == GameSource.Steam) return steamScanned && SteamScanner.StillInstalled(g);
            return g.IsStore && storesScanned && g.ExePath.Length > 0 && File.Exists(g.ExePath);
        }
        catch { return false; }
    }

    /// <summary>Même dossier, ou l'un dans l'autre.</summary>
    public static bool SameOrNested(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        string x = a.TrimEnd('\\', '/'), y = b.TrimEnd('\\', '/');
        return x.Equals(y, StringComparison.OrdinalIgnoreCase) || ProcessUtil.IsUnder(x, y) || ProcessUtil.IsUnder(y, x);
    }

    private void InsertSorted(Game g)
    {
        int i = 0;
        while (i < Games.Count && string.Compare(Games[i].Name, g.Name, StringComparison.CurrentCultureIgnoreCase) < 0) i++;
        Games.Insert(i, g);
    }

    /// <summary>
    /// Analyse un emplacement : si le dossier contient directement un exécutable de jeu, c'est UN jeu ;
    /// sinon chaque sous-dossier contenant un exécutable est un jeu.
    /// </summary>
    public static List<Game> ScanFolder(string folder)
    {
        var games = new List<Game>();
        if (!Directory.Exists(folder)) return games;

        bool rootHasExe = Directory.EnumerateFiles(folder, "*.exe").Any(f => !NotAGame.IsMatch(Path.GetFileNameWithoutExtension(f)));
        if (rootHasExe)
        {
            var g = BuildFolderGame(folder, true);
            if (g != null) games.Add(g);
            return games;
        }
        foreach (string dir in Directory.EnumerateDirectories(folder))
        {
            try
            {
                var attr = File.GetAttributes(dir);
                if ((attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                var g = BuildFolderGame(dir, false);
                if (g != null) games.Add(g);
            }
            catch { }
        }
        return games;
    }

    private static Game? BuildFolderGame(string dir, bool nameFromExe)
    {
        string? exe = GuessExe(dir, Path.GetFileName(dir.TrimEnd('\\')));
        if (exe == null) return null;
        string name = Path.GetFileName(dir.TrimEnd('\\'));
        if (nameFromExe) name = NameFromExe(exe);
        return new Game
        {
            Id = "dir_" + Fmt.ShortHash(dir),
            Name = name,
            Source = GameSource.Dossier,
            InstallDir = dir,
            ExePath = exe,
        };
    }

    public static string NameFromExe(string exe)
    {
        try
        {
            string? product = FileVersionInfo.GetVersionInfo(exe).ProductName?.Trim();
            if (!string.IsNullOrEmpty(product) && product.Length is > 2 and < 60) return product;
        }
        catch { }
        string n = Path.GetFileNameWithoutExtension(exe);
        n = Regex.Replace(n, @"([-_ ]?(win)?(64|32)|[-_ ]?x(64|86)|-shipping|[-_ ]?launcher)+$", "", RegexOptions.IgnoreCase);
        return n.Length > 0 ? n : Path.GetFileNameWithoutExtension(exe);
    }

    /// <summary>Choisit l'exécutable principal le plus probable d'un dossier de jeu.</summary>
    public static string? GuessExe(string dir, string gameName) => RankExes(dir, gameName).FirstOrDefault();

    /// <summary>
    /// Exécutables d'un dossier de jeu, du plus au moins probable. Les utilitaires (désinstalleur,
    /// redistribuables, rapport de plantage…) sont relégués en fin de liste ou écartés.
    /// </summary>
    public static List<string> RankExes(string dir, string gameName, int max = 8)
    {
        var ranked = new List<(string path, double score)>();
        try
        {
            var opt = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
            string key = Normalize(gameName);
            // Sigle du nom : « Counter-Strike 2 » → « cs2 »
            string acronym = string.Concat(Regex.Split(gameName, @"[^\p{L}\p{N}]+").Where(w => w.Length > 0)
                .Select(w => char.IsDigit(w[0]) ? w : w[..1])).ToLowerInvariant();
            int seen = 0;
            foreach (string exe in Directory.EnumerateFiles(dir, "*.exe", opt))
            {
                if (++seen > 400) break;
                string file = Path.GetFileNameWithoutExtension(exe);
                if (Regex.IsMatch(file, @"^unins|setup|redist|crashhandler|vc_", RegexOptions.IgnoreCase)) continue;
                string rel = Path.GetRelativePath(dir, exe);
                if (Regex.IsMatch(rel, @"(^|\\)(_?commonredist|redist|redistributables|support|tools|engine\\extras|__installer|directx|dotnet)(\\)", RegexOptions.IgnoreCase)) continue;
                int depth = rel.Count(c => c == '\\');
                double sizeMb = new FileInfo(exe).Length / 1048576.0;
                string norm = Normalize(file);
                double score = Math.Min(sizeMb, 60) * 0.5 - depth * 15;
                if (key.Length > 2 && norm == key) score += 100;
                else if (key.Length > 2 && (norm.Contains(key) || (norm.Length > 3 && key.Contains(norm)))) score += 50;
                else if (acronym.Length >= 2 && norm == acronym) score += 60;
                if (file.Contains("launcher", StringComparison.OrdinalIgnoreCase)) score -= 10;
                if (NotAGame.IsMatch(file)) score -= 200;   // utilitaire probable : seulement en dernier recours
                ranked.Add((exe, score));
            }
        }
        catch (Exception e) { Log.Error("Recherche d'exécutable dans " + dir, e); }
        return ranked.OrderByDescending(r => r.score).Take(max).Select(r => r.path).ToList();
    }

    private static string Normalize(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    // ───────────── Ajouts manuels ─────────────
    public Game? AddManual(string exePath)
    {
        if (!File.Exists(exePath)) return null;
        string id = "exe_" + Fmt.ShortHash(exePath);
        var existing = Games.FirstOrDefault(g => g.Id == id || string.Equals(g.ExePath, exePath, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { existing.Hidden = false; return existing; }
        var g = new Game
        {
            Id = id,
            Name = Path.GetExtension(exePath).Equals(".exe", StringComparison.OrdinalIgnoreCase) ? NameFromExe(exePath) : Path.GetFileNameWithoutExtension(exePath),
            Source = GameSource.Manuel,
            InstallDir = Path.GetDirectoryName(exePath) ?? "",
            ExePath = exePath,
            CustomExe = true,
        };
        InsertSorted(g);
        Save();
        _ = ResolveCoversAsync(SteamScanner.FindSteamPath(App.Settings.SteamPath), false);
        return g;
    }

    public void Remove(Game g)
    {
        Games.Remove(g);
        Save();
    }

    // ───────────── Pochettes ─────────────
    /// <summary>Indique si des recherches ont pu modifier la bibliothèque depuis le dernier enregistrement.</summary>
    public async Task<bool> ResolveCoversAsync(string steamPath, bool allowDownload)
    {
        var now = DateTime.Now;
        // Jeu installé hors de Steam : sa pochette Steam est cherchée par son nom, une fois par mois au plus.
        bool Search(Game g) => allowDownload && g.Source != GameSource.Steam && !g.Id.StartsWith("emu_") && now - g.CoverSearched > TimeSpan.FromDays(30);
        var pending = Games.Where(g => !g.CustomCover && (g.CoverPath.Length == 0 || !File.Exists(g.CoverPath)
            || (g.CoverIsIcon && (g.Source == GameSource.Steam || Search(g))))).ToList();
        if (pending.Count == 0) return false;

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"AstraHub/{App.VersionLabel} (Windows)");
        foreach (var g in pending)
        {
            try
            {
                string? cover = null; bool isIcon = false;
                if (g.Source != GameSource.Steam)
                {
                    // Pochette déjà téléchargée lors d'une analyse précédente.
                    string saved = Path.Combine(AppPaths.Covers, g.Id + ".jpg");
                    if (File.Exists(saved)) cover = saved;
                    // Epic : la pochette indiquée par le catalogue que le lanceur garde sur ce PC.
                    if (cover == null && g.Source == GameSource.Epic && allowDownload && StoreScanner.EpicCoverUrl(g) is string url)
                        cover = await DownloadImageAsync(http, url, Path.Combine(AppPaths.Covers, g.Id + ".jpg"));
                    if (cover == null && Search(g))
                    {
                        g.CoverSearched = now;
                        cover = await SteamCoverByNameAsync(http, g);
                    }
                    // Xbox : le logo du paquet, à défaut.
                    if (cover == null && g.Source == GameSource.Xbox && StoreScanner.XboxLogo(g) is string logo) { cover = logo; isIcon = true; }
                }
                if (g.Source == GameSource.Steam)
                {
                    cover = SteamScanner.FindLocalCover(steamPath, g.SteamAppId);
                    if (cover == null && allowDownload)
                    {
                        string target = Path.Combine(AppPaths.Covers, g.Id + ".jpg");
                        if (File.Exists(target)) cover = target;
                        else
                        {
                            try
                            {
                                // Seul l'identifiant public du jeu est envoyé au CDN de Steam.
                                using var resp = await http.GetAsync($"https://cdn.cloudflare.steamstatic.com/steam/apps/{g.SteamAppId}/library_600x900.jpg");
                                if (resp.IsSuccessStatusCode && (resp.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image"))
                                {
                                    await File.WriteAllBytesAsync(target, await resp.Content.ReadAsByteArrayAsync());
                                    cover = target;
                                }
                            }
                            catch { /* hors ligne : on retombera sur l'icône */ }
                        }
                    }
                }
                if (cover == null)
                {
                    if (g.ExePath.Length == 0 || !File.Exists(g.ExePath))
                        g.ExePath = await Task.Run(() => GuessExe(g.InstallDir, g.Name)) ?? g.ExePath;
                    if (g.ExePath.Length > 0 && File.Exists(g.ExePath))
                    {
                        string png = Path.Combine(AppPaths.Covers, g.Id + "_icon.png");
                        if (File.Exists(png) || await IconExtractor.SaveAsync(g.ExePath, png)) { cover = png; isIcon = true; }
                    }
                }
                if (cover != null) { g.CoverIsIcon = isIcon; g.CoverPath = cover; }
            }
            catch (Exception e) { Log.Error("Pochette de " + g.Name, e); }
        }
        return true;
    }

    private static async Task<string?> DownloadImageAsync(HttpClient http, string url, string target)
    {
        try
        {
            using var resp = await http.GetAsync(url);
            if (!resp.IsSuccessStatusCode || !(resp.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image")) return null;
            byte[] data = await resp.Content.ReadAsByteArrayAsync();
            if (data.Length < 1024) return null;
            await File.WriteAllBytesAsync(target, data);
            return target;
        }
        catch { return null; }   // hors ligne : l'icône du jeu reste
    }

    /// <summary>
    /// Pochette Steam d'un jeu installé ailleurs (autre lanceur, dossier), si un jeu Steam porte exactement le même nom.
    /// Seul le nom du jeu est envoyé à Steam.
    /// </summary>
    private static async Task<string?> SteamCoverByNameAsync(HttpClient http, Game g)
    {
        string? appId = await SteamAppIdByNameAsync(http, g.Name);
        if (appId == null) return null;
        Log.Info($"Pochette de {g.Name} : celle du jeu Steam {appId}.");
        return await DownloadImageAsync(http, $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900.jpg", Path.Combine(AppPaths.Covers, g.Id + ".jpg"));
    }

    /// <summary>Numéro du jeu Steam qui porte exactement ce nom (aux majuscules, accents de ponctuation et version près), ou null.</summary>
    public static async Task<string?> SteamAppIdByNameAsync(HttpClient http, string gameName)
    {
        string clean = CleanName(gameName);
        string want = Normalize(clean), raw = Normalize(gameName);
        if (want.Length < 3) return null;
        try
        {
            using var resp = await http.GetAsync("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(clean));
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var it in items.EnumerateArray())
                {
                    string norm = Normalize(it.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "");
                    if ((norm == want || norm == raw) && it.TryGetProperty("id", out var id) && id.TryGetInt64(out long app) && app > 0)
                        return app.ToString();
                }
        }
        catch { }   // hors ligne, réponse illisible : pas de pochette cette fois
        return null;
    }

    /// <summary>Nom d'un jeu sans les mentions ajoutées au dossier : « [Repack] », « (GOG) », numéro de version final (« .v1.6.7 »).</summary>
    public static string CleanName(string name)
    {
        string s = Regex.Replace(name, @"\[[^\]]*\]|\([^)]*\)", " ");
        s = Regex.Replace(s, @"[\s._-]+v?\d+(?:[._]\d+)+[a-z]?\s*$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"[._]+", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }
}

/// <summary>Extraction de l'icône 256 px d'un exécutable vers un PNG (sur un fil STA dédié).</summary>
public static class IconExtractor
{
    public static Task<bool> SaveAsync(string exePath, string pngPath)
    {
        var tcs = new TaskCompletionSource<bool>();
        var t = new Thread(() =>
        {
            try { tcs.SetResult(Save(exePath, pngPath)); }
            catch (Exception e) { Log.Error("Icône de " + exePath, e); tcs.SetResult(false); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        return tcs.Task;
    }

    private static bool Save(string exePath, string pngPath)
    {
        var info = new Native.SHFILEINFO();
        if (Native.SHGetFileInfoW(exePath, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), Native.SHGFI_SYSICONINDEX) == IntPtr.Zero) return false;

        BitmapSource? bmp = Extract(info.iIcon, Native.SHIL_JUMBO);
        if (bmp != null && IsMostlyEmpty(bmp)) bmp = Extract(info.iIcon, Native.SHIL_EXTRALARGE) ?? bmp; // icône sans version 256 px
        if (bmp == null) return false;

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(pngPath);
        encoder.Save(fs);
        return true;
    }

    /// <summary>Icône de 48 px d'un exécutable, prête pour l'interface ; null s'il n'en a pas.</summary>
    /// <remarks>Une à la fois : la liste d'images de Windows ne répond pas toujours à plusieurs fils ensemble.</remarks>
    public static Task<BitmapSource?> LoadAsync(string exePath)
    {
        var tcs = new TaskCompletionSource<BitmapSource?>();
        var t = new Thread(() =>
        {
            try
            {
                BitmapSource? icon;
                lock (OneAtATime)
                {
                    var info = new Native.SHFILEINFO();
                    icon = Native.SHGetFileInfoW(exePath, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), Native.SHGFI_SYSICONINDEX) == IntPtr.Zero
                        ? null : Extract(info.iIcon, Native.SHIL_EXTRALARGE);
                }
                tcs.SetResult(icon);
            }
            catch (Exception e) { Log.Error("Icône de " + exePath, e); tcs.SetResult(null); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        return tcs.Task;
    }

    private static readonly object OneAtATime = new();

    private static BitmapSource? Extract(int index, int listKind)
    {
        Guid iid = typeof(Native.IImageList).GUID;
        if (Native.SHGetImageList(listKind, ref iid, out var list) != 0 || list == null) return null;
        if (list.GetIcon(index, Native.ILD_TRANSPARENT, out IntPtr hIcon) != 0 || hIcon == IntPtr.Zero) return null;
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally { Native.DestroyIcon(hIcon); }
    }

    /// <summary>Vrai si l'image 256 px ne contient qu'une petite icône dans le coin supérieur gauche.</summary>
    private static bool IsMostlyEmpty(BitmapSource bmp)
    {
        var conv = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
        if (w < 128) return false;
        byte[] px = new byte[stride * h];
        conv.CopyPixels(px, stride, 0);
        for (int y = 0; y < h; y += 4)
            for (int x = 0; x < w; x += 4)
                if ((x >= 72 || y >= 72) && px[y * stride + x * 4 + 3] != 0) return false;
        return true;
    }
}
