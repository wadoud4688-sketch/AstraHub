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

    private static void OnGameEnded(string key, string name) => _ = SaveBackup.AfterPlayAsync(key, name);

    internal void StartMaintenance()
    {
        try { App.EmuWatch.Start(); } catch (Exception ex) { Log.Error("Gestion automatique des émulateurs", ex); }
        App.Guard.SetRules(App.Settings.Security.Rules);
        if (App.Settings.Security.GuardEnabled) App.Guard.Start();
        _ = App.Library.RescanAsync(App.Settings);
        App.Updates.Start();
        _driverTimer = new Timer(_ => _ = App.RunDriverAutoUpdateAsync(), null,
            TimeSpan.FromSeconds(20), TimeSpan.FromHours(6));
    }

    internal bool Busy => UpdateService.Playing || App.Library.Snapshot().Any(g => g.IsRunning) ||
        App.Perf.Measuring || App.Boost.NeedsRestore || App.Latency.IsActive || File.Exists(AppPaths.PictureState) ||
        App.Library.IsScanning || App.EmuWatch.Busy || SaveBackup.Busy || App.Updates.Busy || UpdateService.Installing;

    public void Dispose()
    {
        _driverTimer?.Dispose();
        App.Play.Ended -= OnGameEnded;
    }
}
