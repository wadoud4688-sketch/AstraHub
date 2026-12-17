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
/// <item>la bibliothèque ouverte se met à jour d'elle-même.</item>
/// </list>
/// Vérification complète au démarrage puis toutes les 15 minutes ; les dossiers de jeux sont surveillés en continu.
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
    private bool _running, _pendingFull, _pendingQuick;
    internal bool Busy => _running;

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

    /// <summary>Relecture rapide (dossiers déclarés par les émulateurs, jeux) : à l'ouverture de l'onglet Émulateurs.</summary>
    public void Nudge()
    {
        if (App.Settings.Emu.AutoManage && DateTime.Now - LastCheck > TimeSpan.FromSeconds(20)) _ = ScheduleAsync(full: false);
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
        bool changed = false;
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
                    changed = true;
                    report.Add($"{added.Count} émulateur{(added.Count > 1 ? "s" : "")} ajouté{(added.Count > 1 ? "s" : "")}");
                    App.Tray.Notify("Nouvel émulateur", string.Join(", ", added.Select(f => $"{f.Name} ({f.Platform})")) + " : ajouté à AstraHub avec ses dossiers de jeux.");
                }
                settings.EmulatorsScanned = true;
            }

            // 2) Dossiers de jeux : ceux que l'émulateur connaît lui-même, et les dossiers « ROM » / « ISO »
            foreach (var emu in settings.Emulators.ToList())
            {
                var e = emu;
                var extra = await Task.Run(() => EmuImport.Folders(e).Concat(full ? EmulatorService.SuggestRomFolders(e) : Enumerable.Empty<string>()).ToList());
                foreach (string folder in extra)
                {
                    if (e.RomFolders.Any(f => SameOrInside(folder, f))) continue;
                    e.RomFolders.Add(folder);
                    changed = true;
                    report.Add($"dossier ajouté pour {e.Name} : {folder}");
                    Log.Info($"Gestion automatique : dossier {folder} ajouté à {e.Name}.");
                }
            }

            // 3) Jeux : jaquettes préparées tout de suite, nouveaux jeux annoncés
            var games = await EmuLibrary.ScanAsync(settings.Emulators.ToList());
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
                    string names = string.Join(", ", fresh.Take(3).Select(g => g.Title)) + (fresh.Count > 3 ? $" et {fresh.Count - 3} autre(s)" : "");
                    int withArt = fresh.Count(g => g.HasArt);
                    App.Tray.Notify(fresh.Count == 1 ? "Nouveau jeu dans la bibliothèque" : $"{fresh.Count} nouveaux jeux dans la bibliothèque",
                        names + (withArt == fresh.Count ? " — jaquette prête." : $" — {withArt} jaquette(s) trouvée(s) sur {fresh.Count}."));
                }
            }
            settings.Emu.KnownInitialized = true;
            if (changed) Save();
            RefreshWatchers();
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

    private static bool SameOrInside(string folder, string existing)
    {
        string a = Path.GetFullPath(folder).TrimEnd('\\') + "\\", b = Path.GetFullPath(existing).TrimEnd('\\') + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Surveillance des dossiers de jeux : un fichier ajouté, renommé ou supprimé relance une vérification des jeux.</summary>
    private void RefreshWatchers()
    {
        var folders = App.Settings.Emulators.SelectMany(e => e.RomFolders).Where(Directory.Exists)
            .Select(f => Path.GetFullPath(f).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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

    /// <summary>Plusieurs changements rapprochés (copie d'un gros jeu) : une seule vérification, 8 secondes après le dernier.</summary>
    private void OnFolderChanged(object sender, FileSystemEventArgs e)
    {
        App.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_timer == null) return;
            if (_debounce == null)
            {
                _debounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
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
            OnFolderChanged(sender, new FileSystemEventArgs(WatcherChangeTypes.Changed, "", null));
        });
    }

    public void Dispose() => Stop();
}
