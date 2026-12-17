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
        App.Guard.SetRules(App.Settings.Security.Rules);
        if (App.Settings.Security.GuardEnabled) App.Guard.Start();
    }

    internal void StartScans()
    {
        try { App.EmuWatch.Start(); } catch (Exception ex) { Log.Error("Gestion automatique des émulateurs", ex); }
        _ = App.Library.RescanAsync(App.Settings);
        App.Updates.Start();
        _driverTimer = new Timer(_ => _ = App.RunDriverAutoUpdateAsync(), null,
            TimeSpan.FromSeconds(20), TimeSpan.FromHours(6));
    }

    public void Dispose()
    {
        _driverTimer?.Dispose();
        App.Play.Ended -= OnGameEnded;
    }
}
