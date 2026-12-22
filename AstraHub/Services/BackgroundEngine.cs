using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Services de la session. Leur durée de vie ne dépend pas des pages du tableau de bord.</summary>
internal sealed class BackgroundEngine : IDisposable
{
    private Timer? _driverTimer;

    internal void Start()
    {
        // Les trois moniteurs restent en pause jusqu'à la première fenêtre visible.
        App.Sys.Start();
        App.Disk.Start();
        App.Power.Start();
        App.Play.Ended += OnGameEnded;
        App.Play.Start();
        Labo.Attach();
        App.Perf.Start();
        NetworkService.StartGamePriority();
    }

    private static void OnGameEnded(string key, string name)
    {
        _ = SaveBackup.AfterPlayAsync(key, name);
        // Sans mesures ETW, StopEngine ne sera jamais appelé pour reprendre le nettoyage différé.
        if (!App.Quitting && App.Current is App app && !app.Dispatcher.HasShutdownStarted)
            app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                () => App.Shell?.ResumeBackgroundRelease());
    }

    internal void StartMaintenance()
    {
        App.Guard.SetRules(App.Settings.Security.Rules);
        if (App.Settings.Security.GuardEnabled) App.Guard.Start();
    }

    internal void StartScans(bool background)
    {
        try { App.EmuWatch.Start(); } catch (Exception ex) { Log.Error("Gestion automatique des émulateurs", ex); }
        // Son des trophées PlayStation 3 : suivi repris quand un RPCS3 est ajouté ou déplacé.
        App.EmuWatch.Changed += WatchTrophies;
        WatchTrophies();
        _ = ScanLibraryAsync(background);
        // Jeux installés ou désinstallés ensuite : la bibliothèque suit d'elle-même.
        try { _installs.Start(); } catch (Exception ex) { Log.Error("Surveillance des installations", ex); }
        App.Updates.Start();
        _driverTimer = new Timer(_ => _ = App.RunDriverAutoUpdateAsync(), null,
            TimeSpan.FromSeconds(20), TimeSpan.FromHours(6));
    }

    private readonly TrophyWatcher _trophies = new();
    private readonly InstallWatcher _installs = new();

    private void WatchTrophies() => Task.Run(() =>
    {
        try { _trophies.Start(); } catch (Exception ex) { Log.Error("Suivi des trophées PlayStation 3", ex); }
    });

    private static async Task ScanLibraryAsync(bool background)
    {
        if (!background)
        {
            // Laisser le premier clic et la première transition passer avant la fusion de la bibliothèque.
            int generation = App.Library.Generation;
            await Task.Delay(500);
            if (App.Quitting || App.Current?.Dispatcher.HasShutdownStarted != false ||
                generation != App.Library.Generation) return;
        }
        try { await App.Library.RescanAsync(App.Settings); }
        catch (Exception ex) { Log.Error("Analyse initiale de la bibliothèque", ex); }
    }

    public void Dispose()
    {
        _driverTimer?.Dispose();
        App.EmuWatch.Changed -= WatchTrophies;
        _trophies.Dispose();
        _installs.Dispose();
        App.Play.Ended -= OnGameEnded;
    }
}
