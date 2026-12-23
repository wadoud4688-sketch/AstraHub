using System.Windows.Threading;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Gestion automatique de l'onglet Émulateurs, en arrière-plan (même fenêtre fermée, AstraHub dans la zone de notification) :
/// <list type="bullet">
/// <item>nouvel émulateur installé : reconnu, ajouté avec ses arguments, son icône et ses dossiers de jeux (ceux qu'il
/// connaît lui-même, lus dans ses réglages, et les dossiers « ROM » / « ISO » qui contiennent ses jeux) ;</item>
/// <item>nouveau jeu dans un dossier : sa jaquette officielle est cherchée et gardée tout de suite, ses réglages
/// optimisés sont écrits si l'option est active, et une notification l'annonce ;</item>
/// <item>dossier de jeux déplacé, jeu rangé n'importe où : retrouvé en cherchant sur tout le PC (<see cref="RomFinder"/>) ;
/// un jeu connu qui n'est plus nulle part est signalé une seule fois ;</item>
/// <item>la bibliothèque ouverte se met à jour d'elle-même.</item>
/// </list>
/// Vérification complète au démarrage puis toutes les 15 minutes ; les dossiers de jeux sont surveillés en continu. La
/// recherche sur tout le PC a lieu avec elle, à l'ouverture de l'onglet, dès qu'un emplacement connu disparaît et sur
/// demande ; jamais pendant une partie, et plus rarement si elle est longue (gros disque dur).
/// AstraHub ne télécharge ni micrologiciel, ni BIOS, ni clés : ces fichiers appartiennent aux fabricants des consoles.
/// </summary>
public sealed class EmuWatcher : IDisposable
{
    /// <summary>Émulateurs ou jeux changés (sur le fil d'interface).</summary>
    public event Action? Changed;
    /// <summary>Compteur de changements : un onglet qui n'était pas affiché au moment d'un changement le rattrape à son retour.</summary>
    public int Revision { get; private set; }
    public DateTime LastCheck { get; private set; }
    public string LastReport { get; private set; } = "";
    /// <summary>Enregistrement des réglages (remplaçable pour les tests, qui ne doivent pas toucher aux vrais réglages).</summary>
    public Action Save { get; set; } = () => App.SaveSettings();
    /// <summary>Derniers jeux annoncés (pour les tests et le journal).</summary>
    public List<string> LastNewGames { get; } = new();
    /// <summary>Où chercher sur tout le PC (vrai : clés USB comprises) ; remplaçable pour les tests.</summary>
    public Func<bool, List<string>> Roots { get; set; } = RomFinder.Drives;
    /// <summary>Recherches terminées sur tout le PC depuis le démarrage.</summary>
    public int Searches { get; private set; }
    private bool _asked, _look;
    private string _searchText = "";
    private TimeSpan _searchCost;
    private DateTime _lastSearch;

    private DispatcherTimer? _timer, _debounce, _retry;
    private DeferredScan _deferred = new();

    private Task ScheduleAsync(bool full)
    {
        if (_timer == null) return Task.CompletedTask;
        _retry?.Stop();
        // Une partie lancée hors d’AstraHub peut se terminer sans événement du lanceur.
        if (_deferred.Request(full, UpdateService.Playing) is bool requested) return CheckAsync(requested);
        if (_retry == null)
        {
            _retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _retry.Tick += async (_, _) => await ScheduleAsync(false);
        }
        _retry.Start();
        return Task.CompletedTask;
    }
    private readonly List<FileSystemWatcher> _watchers = new();
    /// <summary>Dossiers et fichiers de jeux suivis (sans barre finale) : le reste des dossiers surveillés ne compte pas.</summary>
    private volatile string[] _followed = Array.Empty<string>();
    /// <summary>Attente après le dernier changement (copie d'un gros jeu) avant de vérifier ; remplaçable pour les tests.</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(8);
    private bool _running, _pendingFull, _pendingQuick;

    public void Start()
    {
        Stop();
        if (!App.Settings.Emu.AutoManage) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += async (_, _) =>
        {
            _timer!.Interval = TimeSpan.FromMinutes(15);
            await ScheduleAsync(full: true);
        };
        _timer.Start();
        // Fin d'une partie : l'émulateur a pu changer ses dossiers de jeux (jeu ajouté dans PCSX2, Eden…) → relecture rapide.
        App.Launcher.Finished += OnGameFinished;
    }

    private void OnGameFinished(Game game, bool ok, TimeSpan duration) =>
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => _ = ScheduleAsync(full: false));

    /// <summary>Relecture rapide (dossiers déclarés par les émulateurs, jeux) et recherche des jeux déplacés : à l'ouverture de l'onglet Émulateurs.</summary>
    public void Nudge()
    {
        if (!App.Settings.Emu.AutoManage || DateTime.Now - LastCheck <= TimeSpan.FromSeconds(20)) return;
        _look = true;
        _ = ScheduleAsync(full: false);
    }

    /// <summary>
    /// Recherche demandée par l'utilisateur : tous les jeux, sur tous les disques et clés USB, tout de suite. Rend une phrase
    /// qui dit ce qui a été trouvé. À appeler sur le fil d'interface.
    /// </summary>
    public async Task<string> SearchNowAsync()
    {
        while (_running) await Task.Delay(100);
        if (UpdateService.Playing) return "Une partie est en cours : la recherche des jeux sur tout le PC se fera après.";
        _asked = true;
        _searchText = "";
        await CheckAsync(full: false);
        return _searchText.Length > 0 ? _searchText : LastReport;
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        _retry?.Stop();
        _deferred = new();
        _pendingQuick = _pendingFull = false;
        App.Launcher.Finished -= OnGameFinished;
        _debounce?.Stop();
        foreach (var w in _watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
        _watchers.Clear();
    }

    /// <summary>
    /// Vérification : <paramref name="full"/> cherche aussi les nouveaux émulateurs et dossiers ; sinon, seulement les
    /// jeux (après un changement dans un dossier). À appeler sur le fil d'interface.
    /// </summary>
    public async Task CheckAsync(bool full)
    {
        if (_running) { if (full) _pendingFull = true; else _pendingQuick = true; return; }
        _running = true;
        bool changed = false, newEmulator = false, asked = _asked, look = full || _look;
        _asked = _look = false;
        var report = new List<string>();
        try
        {
            var settings = App.Settings;
            // 1) Nouveaux émulateurs
            if (full)
            {
                // Émulateur déplacé avant la 2.20 : deux fiches, l'ancienne (exécutable disparu) et la nouvelle → réunies.
                foreach (var live in settings.Emulators.Where(e => e.Exists).ToList())
                    if (EmulatorService.MovedFrom(live, settings.Emulators) is { } dead)
                    {
                        string was = dead.ExePath;
                        EmulatorService.Merge(dead, live, settings);
                        changed = true;
                        report.Add($"{live.Name} : ancienne fiche réunie");
                        Log.Info($"Gestion automatique : {live.Name} a été déplacé ({was} → {live.ExePath}) ; l'ancienne fiche, introuvable, est réunie avec la nouvelle.");
                    }
                var existing = settings.Emulators.ToList();
                var found = await Task.Run(() => EmulatorService.Detect(existing));
                var added = new List<Emulator>();
                foreach (var emu in found)
                {
                    // Émulateur déplacé : sa fiche le suit (nom, historique des parties, réglages) au lieu d'en créer une autre.
                    if (EmulatorService.MovedFrom(emu, settings.Emulators) is { } old)
                    {
                        Log.Info($"Gestion automatique : {old.Name} a été déplacé ({old.ExePath} → {emu.ExePath}) ; sa fiche le suit.");
                        old.ExePath = emu.ExePath;
                        foreach (string f in emu.RomFolders) if (!old.RomFolders.Any(x => SameOrInside(f, x))) old.RomFolders.Add(f);
                        old.Refresh();
                        changed = true;
                        report.Add($"{old.Name} déplacé");
                        continue;
                    }
                    await EmulatorService.EnsureIconAsync(emu);
                    settings.Emulators.Add(emu);
                    added.Add(emu);
                }
                if (added.Count > 0)
                {
                    changed = newEmulator = true;
                    report.Add($"{added.Count} émulateur{(added.Count > 1 ? "s" : "")} ajouté{(added.Count > 1 ? "s" : "")}");
                    App.Tray.Notify("Nouvel émulateur", string.Join(", ", added.Select(f => $"{f.Name} ({f.Platform})")) + " : ajouté à AstraHub avec ses dossiers de jeux.");
                }
                settings.EmulatorsScanned = true;
                // Tout de suite dans l'onglet ouvert : la suite peut durer, et un réglage changé entre-temps ne doit pas les effacer.
                if (newEmulator) { Save(); Revision++; Changed?.Invoke(); }
            }

            // 2) Dossiers de jeux : ceux que l'émulateur connaît lui-même, et les dossiers « ROM » / « ISO »
            foreach (var emu in settings.Emulators.ToList())
            {
                var e = emu;
                var extra = await Task.Run(() => EmuImport.Folders(e).Concat(full ? EmulatorService.SuggestRomFolders(e) : Enumerable.Empty<string>()).ToList());
                foreach (string folder in extra)
                {
                    if (e.RomFolders.Any(f => SameOrInside(folder, f)) || EmulatorService.Ignored(e, folder)) continue;
                    e.RomFolders.Add(folder);
                    changed = true;
                    report.Add($"dossier ajouté pour {e.Name} : {folder}");
                    Log.Info($"Gestion automatique : dossier {folder} ajouté à {e.Name}.");
                }
            }

            // 3) Jeux : jaquettes préparées tout de suite, nouveaux jeux annoncés
            var games = await EmuLibrary.ScanAsync(settings.Emulators.ToList());
            var search = await FollowAsync(settings, games, look, asked, newEmulator, report);
            games = search.Games;
            changed |= search.Changed;
            var known = settings.Emu.KnownGames.ToHashSet();
            var fresh = games.Where(g => !known.Contains(g.Key)).ToList();
            foreach (var g in games.Where(g => !RomCovers.IsFinal(g.Key)))
            {
                try { await g.ResolveAsync(); } catch (Exception ex) { Log.Error("Jaquette de " + g.Title, ex); }
            }
            if (settings.Emu.Optimize)
                foreach (var g in fresh)
                    if (g.PlayCopy() is GameCopy c && EmuTuning.Supports(c.Emulator))
                    {
                        var copy = c;
                        await Task.Run(() => EmuTuning.Apply(copy.Emulator, copy.Rom, g.Title));
                    }
            LastNewGames.Clear();
            if (settings.Emu.KnownInitialized) LastNewGames.AddRange(fresh.Select(g => g.Title + (g.HasArt ? " (jaquette : " + RomCovers.SourceOf(g.Key) + ")" : " (sans jaquette)")));
            if (fresh.Count > 0)
            {
                changed = true;
                settings.Emu.KnownGames = games.Select(g => g.Key).Union(known).ToList();
                if (settings.Emu.KnownInitialized)
                {
                    report.Add($"{fresh.Count} nouveau{(fresh.Count > 1 ? "x" : "")} jeu{(fresh.Count > 1 ? "x" : "")}");
                    string names = string.Join(", ", fresh.Take(3).Select(g => g.Title)) + (fresh.Count > 3 ? Fmt.Agree(fresh.Count - 3, $" et {fresh.Count - 3} autre(s)") : "");
                    int withArt = fresh.Count(g => g.HasArt);
                    App.Tray.Notify(fresh.Count == 1 ? "Nouveau jeu dans la bibliothèque" : $"{fresh.Count} nouveaux jeux dans la bibliothèque",
                        names + (withArt == fresh.Count ? " — jaquette prête." : Fmt.Agree(withArt, $" — {withArt} jaquette(s) trouvée(s) sur {fresh.Count}.")));
                }
            }
            settings.Emu.KnownInitialized = true;
            if (changed | search.Noted) Save();
            if (asked && search.Text is { } text)
                _searchText = fresh.Count == 0 ? text : (fresh.Count == 1 ? "Nouveau jeu : " : $"{fresh.Count} nouveaux jeux : ") + Names(fresh.Select(g => g.Title)) + "." + (search.Told ? " " + text : "");
            if (_timer != null || !asked) RefreshWatchers();
            LastCheck = DateTime.Now;
            LastReport = report.Count == 0 ? "rien de nouveau" : string.Join(" · ", report);
            if (changed) { Revision++; Changed?.Invoke(); }
        }
        catch (Exception ex) { Log.Error("Gestion automatique des émulateurs", ex); LastReport = "échec : " + ex.Message; }
        finally
        {
            _running = false;
            if (_pendingFull || _pendingQuick)
            {
                bool again = _pendingFull;
                _pendingFull = _pendingQuick = false;
                _ = ScheduleAsync(again);
            }
        }
    }

    private static string Names(IEnumerable<string> titles)
    {
        var all = titles.Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        return string.Join(", ", all.Take(3)) + (all.Count > 3 ? $" et {all.Count - 3} autre{(all.Count > 4 ? "s" : "")}" : "");
    }

    /// <param name="Changed">Des jeux ou des dossiers ont bougé : l'onglet doit se mettre à jour.</param>
    /// <param name="Noted">Emplacements notés : à enregistrer, rien à montrer.</param>
    /// <param name="Text">Résultat d'une recherche terminée, en une phrase ; null si elle n'a pas eu lieu.</param>
    /// <param name="Told">Le texte annonce quelque chose (jeu retrouvé ou introuvable).</param>
    private sealed record Followed(List<EmuGame> Games, bool Changed, bool Noted, string? Text, bool Told);

    /// <summary>
    /// Suit les jeux : cherche sur tout le PC ceux qui ont changé de place et ceux qu'aucun dossier connu ne contient, retire
    /// les dossiers disparus dont tous les jeux sont retrouvés, signale une fois un jeu introuvable et note où est chaque jeu.
    /// </summary>
    private async Task<Followed> FollowAsync(AppSettings settings, List<EmuGame> games, bool look, bool asked, bool newEmulator, List<string> report)
    {
        var emu = settings.Emu;
        bool changed = false, noted = false, told = false;
        string? text = null;
        var here = games.Select(g => g.Key).ToHashSet();
        var known = RomFinder.Known(settings);
        var folders = settings.Emulators.SelectMany(e => e.RomFolders).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var (missing, dead) = await Task.Run(() => (known.Where(k => !here.Contains(k.Key) && RomFinder.Gone(k.Path)).ToList(), folders.Where(RomFinder.Gone).ToList()));
        var gone = missing.Select(m => m.Path).Concat(dead).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var emulators = settings.Emulators.Where(e => e.Exists).ToList();
        if (emulators.Count > 0 && (asked || newEmulator || gone.Except(emu.Searched, StringComparer.OrdinalIgnoreCase).Any() || look && DateTime.Now - _lastSearch > TimeSpan.FromMinutes(1) + _searchCost * 200))
        {
            var roots = Roots(asked);
            var time = System.Diagnostics.Stopwatch.StartNew();
            var found = await RomFinder.SearchAsync(emulators, missing, roots, background: !asked, () => UpdateService.Playing);
            if (found == null)
            {
                Log.Info("Recherche des jeux sur tout le PC interrompue par une partie : elle reprendra après.");
                _pendingFull = true;
            }
            else
            {
                var general = RomFinder.General(settings);
                var plan = await Task.Run(() => RomFinder.Place(emulators, found, general));
                Searches++;
                _searchCost = time.Elapsed;
                if (asked || Searches == 1 || plan.Count > 0) Log.Info($"Recherche des jeux sur {string.Join(" ", roots)} : {found.Count(f => !f.Extra)} jeu(x) reconnu(s) en {time.Elapsed.TotalSeconds:0.0} s.");
                foreach (var (e, addedFolders, addedFiles) in plan)
                {
                    // Listes remplacées, pas modifiées : l'onglet ouvert peut être en train de les lire.
                    e.RomFolders = e.RomFolders.Concat(addedFolders).ToList();
                    e.RomFiles = e.RomFiles.Where(f => !addedFolders.Any(d => SameOrInside(f, d))).Concat(addedFiles).ToList();
                    foreach (string place in addedFolders.Concat(addedFiles))
                    {
                        report.Add($"{(addedFolders.Contains(place) ? "dossier" : "jeu")} ajouté pour {e.Name} : {place}");
                        Log.Info($"Recherche des jeux : {place} ajouté à {e.Name}.");
                    }
                }
                if (plan.Count > 0)
                {
                    changed = true;
                    games = await EmuLibrary.ScanAsync(settings.Emulators.ToList());
                    here = games.Select(g => g.Key).ToHashSet();
                }
                var moved = missing.Where(m => here.Contains(m.Key)).Select(m => games.First(g => g.Key == m.Key)).ToList();
                var lost = missing.Where(m => !here.Contains(m.Key)).ToList();
                // Un jeu jamais lancé et retiré d'un dossier toujours là : supprimé exprès, il n'y a rien à signaler.
                foreach (var m in lost.Where(m => !settings.RomPlays.ContainsKey(m.Key) && Directory.Exists(Path.GetDirectoryName(m.Path))).ToList())
                {
                    emu.Places.Remove(m.Key);
                    lost.Remove(m);
                }
                var news = lost.Where(m => !emu.Lost.Contains(m.Key)).ToList();
                emu.Lost.AddRange(news.Select(m => m.Key));
                _lastSearch = DateTime.Now;
                noted = news.Count > 0 || !gone.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(emu.Searched);
                emu.Searched = gone;

                var lines = new List<string>();
                if (moved.Count > 0)
                {
                    var to = moved.Select(g => Path.GetDirectoryName(g.Copies[0].Rom.Path.TrimEnd('\\'))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    lines.Add((moved.Count == 1 ? "Jeu retrouvé : " : $"{moved.Count} jeux retrouvés : ") + Names(moved.Select(g => g.Title)) + (to.Count == 1 ? $" (dans {to[0]})." : "."));
                }
                var tell = asked ? lost : news;
                if (tell.Count > 0)
                {
                    var files = tell.DistinctBy(m => m.Path, StringComparer.OrdinalIgnoreCase).ToList();
                    lines.Add((files.Count == 1 ? "Introuvable sur ce PC : " : $"{files.Count} jeux introuvables sur ce PC : ") + Names(files.Select(m => EmulatorService.CleanName(m.Path.TrimEnd('\\'))))
                        + $" (dernier emplacement : {Path.GetDirectoryName(files[0].Path.TrimEnd('\\'))}). Remettez {(files.Count == 1 ? "le fichier" : "les fichiers")} dans n'importe quel dossier, AstraHub {(files.Count == 1 ? "le" : "les")} retrouvera.");
                }
                told = lines.Count > 0;
                text = told ? string.Join(" ", lines) : "Tous les jeux de ce PC sont déjà dans AstraHub.";
                if (told)
                {
                    report.AddRange(lines);
                    Log.Info("Recherche des jeux : " + text);
                    if (!asked) App.Tray.Notify(moved.Count > 0 ? moved.Count > 1 ? "Jeux déplacés" : "Jeu déplacé" : news.Count > 1 ? "Jeux introuvables" : "Jeu introuvable", string.Join("\n", lines));
                }
            }
        }

        // Dossier disparu dont tous les jeux connus sont ailleurs : il ne sert plus. S'il reste un jeu à retrouver, il est gardé.
        foreach (string d in dead)
        {
            var inside = known.Where(k => SameOrInside(k.Path, d)).ToList();
            if (inside.Count == 0 || inside.Any(k => !here.Contains(k.Key))) continue;
            foreach (var e in settings.Emulators.Where(e => e.RomFolders.Contains(d, StringComparer.OrdinalIgnoreCase)))
                e.RomFolders = e.RomFolders.Where(f => !f.Equals(d, StringComparison.OrdinalIgnoreCase)).ToList();
            changed = true;
            report.Add("dossier disparu retiré : " + d);
            Log.Info($"Gestion automatique : le dossier {d} n'existe plus et ses jeux sont ailleurs ; il est retiré.");
        }
        foreach (var e in settings.Emulators)
            if (e.RomFiles.Any(RomFinder.Gone)) { e.RomFiles = e.RomFiles.Where(f => !RomFinder.Gone(f)).ToList(); noted = true; }

        // Où est chaque jeu, pour le retrouver s'il bouge ; et l'exemplaire de la dernière partie, s'il a bougé.
        noted |= emu.Lost.RemoveAll(here.Contains) > 0;
        foreach (var g in games)
        {
            if (!(emu.Places.TryGetValue(g.Key, out var place) && g.Copies.Any(c => c.Rom.Path.Equals(place.Path, StringComparison.OrdinalIgnoreCase)))
                && (emu.Places.Count < 3000 || place != null || settings.RomPlays.ContainsKey(g.Key)))
            {
                emu.Places[g.Key] = new EmuPlace { Path = g.Copies[0].Rom.Path, Size = g.Copies[0].Rom.Size };
                noted = true;
            }
            if (settings.RomPlays.TryGetValue(g.Key, out var play) && !g.Copies.Any(c => c.Rom.Path.Equals(play.RomPath, StringComparison.OrdinalIgnoreCase))
                && g.Copies.FirstOrDefault(c => c.Emulator.Id == play.EmulatorId) is { } copy)
            {
                play.RomPath = copy.Rom.Path;
                noted = true;
            }
        }
        return new Followed(games, changed, noted, text, told);
    }

    private static bool SameOrInside(string folder, string existing)
    {
        string a = Path.GetFullPath(folder).TrimEnd('\\') + "\\", b = Path.GetFullPath(existing).TrimEnd('\\') + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Surveillance des dossiers de jeux : un jeu ajouté, renommé, déplacé ou supprimé relance une vérification.</summary>
    private void RefreshWatchers()
    {
        var games = App.Settings.Emulators.SelectMany(e => e.RomFolders.Where(Directory.Exists)).Select(f => Path.GetFullPath(f).TrimEnd('\\')).ToList();
        var files = App.Settings.Emulators.SelectMany(e => e.RomFiles).Select(f => Path.GetFullPath(f).TrimEnd('\\')).ToList();
        _followed = games.Concat(files).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var folders = games.Concat(files.Select(f => Path.GetDirectoryName(f)!)).Select(RomFinder.WatchPoint).OfType<string>().Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Un dossier inclus dans un autre déjà surveillé n'a pas besoin du sien.
        folders = folders.Where(f => !folders.Any(o => o != f && SameOrInside(f, o))).ToList();
        if (folders.SequenceEqual(_watchers.Select(w => w.Path), StringComparer.OrdinalIgnoreCase)) return;
        foreach (var w in _watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
        _watchers.Clear();
        foreach (string folder in folders)
        {
            try
            {
                var w = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName, InternalBufferSize = 32 * 1024 };
                w.Created += OnFolderChanged;
                w.Deleted += OnFolderChanged;
                w.Renamed += OnFolderChanged;
                w.Error += OnWatcherError;
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Error("Surveillance de " + folder, ex); }
        }
    }

    /// <summary>Le changement touche un dossier ou un fichier de jeux suivi, ou un dossier qui en contient un.</summary>
    private bool Concerns(string? path)
    {
        if (path == null) return false;
        static bool Within(string a, string b) => a.Length >= b.Length && a.StartsWith(b, StringComparison.OrdinalIgnoreCase) && (a.Length == b.Length || a[b.Length] == '\\');
        foreach (string f in _followed) if (Within(path, f) || Within(f, path)) return true;
        return false;
    }

    /// <summary>Plusieurs changements rapprochés (copie d'un gros jeu) : une seule vérification, quelques secondes après le dernier.</summary>
    private void OnFolderChanged(object sender, FileSystemEventArgs e)
    {
        if (!Concerns(e.FullPath) && !Concerns((e as RenamedEventArgs)?.OldFullPath)) return;
        SettleThenCheck();
    }

    private void SettleThenCheck()
    {
        App.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_timer == null) return;
            if (_debounce == null)
            {
                _debounce = new DispatcherTimer { Interval = Settle };
                _debounce.Tick += async (_, _) => { _debounce!.Stop(); await ScheduleAsync(full: false); };
            }
            _debounce.Stop();
            _debounce.Start();
        });
    }

    /// <summary>
    /// Surveillance interrompue (trop de changements d'un coup, disque débranché) : Windows l'arrête sans prévenir. Elle est
    /// recréée et les jeux revérifiés, au lieu d'attendre la vérification suivante (jusqu'à 15 minutes).
    /// </summary>
    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        App.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_timer == null) return;   // gestion automatique arrêtée entre-temps
            Log.Info($"Surveillance des dossiers de jeux interrompue ({e.GetException().GetType().Name}) : relancée.");
            foreach (var w in _watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
            _watchers.Clear();   // la prochaine vérification les recrée
            SettleThenCheck();
        });
    }

    public void Dispose() => Stop();
}
