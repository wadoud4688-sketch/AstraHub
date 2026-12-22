using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// AstraHub s'efface pendant une partie. La fenêtre se réduit quand le jeu est devant, jamais avant : l'écran de lancement
/// reste visible pendant que le jeu s'ouvre. Elle revient à la fin, comme elle était. Rouverte pendant la partie, elle
/// reste ouverte. Le jeu garde toujours la main : aucune fenêtre active n'est changée.
/// </summary>
internal sealed class StandAside
{
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    private const int ShowNoActivate = 4, MinimizeNoActivate = 7;
    private const uint KeepPlaceNoActivate = 0x1 | 0x2 | 0x10;   // taille, position et fenêtre active inchangées
    private const int LookMs = 500, GiveUpMs = 5 * 60_000;

    private readonly MainWindow _window;
    private readonly DispatcherTimer _look = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(LookMs) };
    private long _since;
    private bool _launched;

    /// <summary>La fenêtre est réduite par AstraHub, pas par l'utilisateur.</summary>
    internal bool Away { get; private set; }

    /// <summary>Un jeu suivi est au premier plan ; remplacé dans les contrôles.</summary>
    internal Func<bool> GameInFront = InFront;
    /// <summary>Une partie est en cours ; remplacé dans les contrôles.</summary>
    internal Func<bool> Playing = () => UpdateService.Playing;

    internal StandAside(MainWindow window)
    {
        _window = window;
        _look.Tick += (_, _) => Look();
        void Launched(Models.Game game) => window.Dispatcher.BeginInvoke(() => Begin(true));
        void Started() => window.Dispatcher.BeginInvoke(() => Begin(false));
        void Closed(string key, string name) => window.Dispatcher.BeginInvoke(End);
        void Finished(Models.Game game, bool started, TimeSpan duration) => window.Dispatcher.BeginInvoke(End);
        App.Launcher.GameStarted += Launched;
        App.Launcher.Finished += Finished;
        App.Play.SessionStarted += Started;
        App.Play.Ended += Closed;
        window.Closed += (_, _) =>
        {
            _look.Stop();
            App.Launcher.GameStarted -= Launched;
            App.Launcher.Finished -= Finished;
            App.Play.SessionStarted -= Started;
            App.Play.Ended -= Closed;
        };
        // Rouverte pendant la partie : elle appartient de nouveau à l'utilisateur.
        window.StateChanged += (_, _) => { if (window.WindowState != WindowState.Minimized) Away = false; };
    }

    private bool Shown => _window.IsVisible && _window.WindowState != WindowState.Minimized;

    /// <summary>Une partie commence. <paramref name="launched"/> : lancée depuis AstraHub.</summary>
    internal void Begin(bool launched)
    {
        App.UpdateMonitoring();
        _launched |= launched;
        if (!App.Settings.HideInGame || !Shown || Away) return;
        _since = Environment.TickCount64;
        _look.Start();
        Look();
    }

    private void Look()
    {
        if (!Shown || !Playing() || Environment.TickCount64 - _since > GiveUpMs) { _look.Stop(); return; }
        // Une question ouverte dans AstraHub attend sa réponse avant de disparaître.
        if (ComponentDispatcher.IsThreadModal || !GameInFront()) return;
        _look.Stop();
        Away = true;
        _window.CloseLaunch();
        ShowWindow(new WindowInteropHelper(_window).Handle, MinimizeNoActivate);
        Log.Info("Partie en cours : AstraHub réduit.");
    }

    private static bool InFront()
    {
        int front = ProcessUtil.ForegroundAppPid();
        return front > 0 && front != Environment.ProcessId &&
            (App.Launcher.RunningPids.ContainsKey(front) || App.Play.Running().Any(g => g.Pids.Contains(front)));
    }

    internal void End()
    {
        App.UpdateMonitoring();
        if (Playing()) return;   // un autre jeu tourne encore
        _look.Stop();
        Return();
        _launched = false;
    }

    /// <summary>Rend la fenêtre qu'AstraHub avait réduite. Derrière le mode canapé, elle attend qu'il se ferme.</summary>
    internal void Return()
    {
        if (!Away || CouchWindow.Instance != null) return;
        Away = false;
        if (!_window.IsVisible || _window.WindowState != WindowState.Minimized) return;
        // Partie lancée d'ici : AstraHub reprend sa place. Lancée d'ailleurs : il réapparaît sans prendre la main.
        if (_launched) { _window.Unminimize(); _window.Activate(); return; }
        IntPtr handle = new WindowInteropHelper(_window).Handle, front = Native.GetForegroundWindow();
        ShowWindow(handle, ShowNoActivate);
        if (front != IntPtr.Zero && front != handle) SetWindowPos(handle, front, 0, 0, 0, 0, KeepPlaceNoActivate);   // juste derrière l'application en cours
        // Windows active toujours une fenêtre qu'il agrandit : la main est rendue à l'application en cours.
        if (front != IntPtr.Zero && front != handle && Native.GetForegroundWindow() == handle) SetForegroundWindow(front);
    }
}
