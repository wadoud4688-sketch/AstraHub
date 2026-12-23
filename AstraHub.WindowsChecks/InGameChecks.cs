using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

/// <summary>AstraHub pendant une partie : réduit quand le jeu est devant, pages et moteur 3D rendus, puis tout revient. Partie simulée.</summary>
internal static class InGameChecks
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern long Style(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("kernel32.dll")] private static extern bool GetProcessInformation(IntPtr process, int kind, ref Native.PROCESS_POWER_THROTTLING_STATE info, int size);
    [DllImport("kernel32.dll", EntryPoint = "GetProcessInformation")] private static extern bool GetMemoryPriority(IntPtr process, int kind, ref uint priority, int size);

    private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    private static void Pump(double seconds, Func<bool>? done = null)
    {
        var frame = new DispatcherFrame();
        var watch = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) => { if (watch.Elapsed.TotalSeconds >= seconds || done?.Invoke() == true) { timer.Stop(); frame.Continue = false; } };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static void Verify()
    {
        VerifyTracking();
        VerifyEfficiency();
        VerifyWindow();
        Console.WriteLine("En jeu : AstraHub réduit, pages et moteur 3D rendus puis remis, suivi du jeu vérifiés");
    }

    /// <summary>Le programme d'un jeu est suivi par sa liste légère, et oublié dès qu'il se ferme.</summary>
    private static void VerifyTracking()
    {
        string folder = Directory.CreateTempSubdirectory("astra-jeu-").FullName, exe = Path.Combine(folder, "jeu.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        var find = typeof(GameLauncher).GetMethod("FindProcesses", BindingFlags.NonPublic | BindingFlags.Static)!;
        var known = new Dictionary<int, bool>();
        var game = new Game { Id = "essai", Name = "Essai", InstallDir = folder };
        HashSet<int> Found() => (HashSet<int>)find.Invoke(null, [game, known])!;
        Must(Found().Count == 0 && known.Count > 10, "Un jeu fermé est vu ouvert, ou la liste des programmes est vide.");
        using (var process = Process.Start(new ProcessStartInfo(exe, "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
        {
            try
            {
                Must(Found().SetEquals([process.Id]) && Found().SetEquals([process.Id]), "Le programme du jeu n'est pas reconnu.");
                game.InstallDir = "";
                game.ExePath = exe;
                known.Clear();
                Must(Found().SetEquals([process.Id]), "Le jeu n'est pas reconnu par son exécutable.");
            }
            finally { process.Kill(); process.WaitForExit(); }
            Must(Found().Count == 0 && !known.ContainsKey(process.Id), "Le jeu fermé est encore suivi.");
        }
        Directory.Delete(folder, true);
    }

    /// <summary>Mode efficacité sans rien léguer aux jeux qu'AstraHub lance, et minuteur précis de Latency toujours honoré.</summary>
    private static void VerifyEfficiency()
    {
        using var me = Process.GetCurrentProcess();
        static (bool Eco, bool Timer, uint Memory) Read(Process p)
        {
            var state = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1 };
            uint memory = 0;
            GetProcessInformation(p.Handle, Native.ProcessPowerThrottling, ref state, Marshal.SizeOf(state));
            GetMemoryPriority(p.Handle, 0, ref memory, sizeof(uint));
            return ((state.StateMask & 1) != 0, (state.StateMask & 4) == 0, memory);
        }
        var before = (me.PriorityClass, Read(me).Memory);
        CouchBoost.Rest(true);
        try
        {
            var rest = Read(me);
            Must(rest is { Eco: true, Timer: true } && (me.PriorityClass, rest.Memory) == before, $"Mode discret incorrect : {rest}");
            using var child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            try { Must(Read(child) is { Eco: false } kid && kid.Memory == before.Memory && child.PriorityClass == before.PriorityClass, "Un jeu lancé par AstraHub hérite du mode discret."); }
            finally { child.Kill(); }
        }
        finally { CouchBoost.Rest(false); }
        Must(!Read(me).Eco, "Le mode discret reste après le retour.");
    }

    private static void VerifyWindow()
    {
        var app = Application.Current;
        var mode = app.ShutdownMode;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        bool tray = App.Settings.CloseToTray, hide = App.Settings.HideInGame;
        App.Settings.CloseToTray = false;
        App.Settings.HideInGame = true;
        var window = new MainWindow { ShowActivated = false, ShowInTaskbar = false, Width = 1100, Height = 720 };
        app.MainWindow = window;
        try
        {
            window.Show();
            Pump(10, () => Home(window));
            Must(Home(window), "L'accueil ne s'affiche pas.");
            IntPtr handle = new WindowInteropHelper(window).Handle;
            bool front = false, playing = true;
            window.Aside.GameInFront = () => front;
            window.Aside.Playing = () => playing;

            // Le jeu s'ouvre : rien ne bouge tant qu'il n'est pas devant.
            window.Aside.Begin(false);
            Pump(.8);
            Must(window.WindowState == WindowState.Normal && !window.Aside.Away, "AstraHub se réduit avant que le jeu soit devant.");
            front = true;
            Pump(10, () => window.Aside.Away);
            Must(window.Aside.Away && window.WindowState == WindowState.Minimized, $"AstraHub ne s'efface pas devant le jeu : {window.Aside.Away}, {window.WindowState}.");
            Pump(10, () => GetForegroundWindow() != handle);
            Must(GetForegroundWindow() != handle, "AstraHub réduit garde la main sur le clavier.");

            // Pages rendues, puis remises à la fin de la partie.
            Must(window.Park() && !Home(window) && !window.Park(), "Les pages ne sont pas rendues.");
            window.Aside.End();
            Must(window.Aside.Away, "La fenêtre revient alors que la partie continue.");
            playing = false;
            window.Aside.End();
            Pump(10, () => Home(window));
            Must(window.WindowState == WindowState.Normal && !window.Aside.Away && Home(window), "AstraHub ne revient pas comme il était à la fin de la partie.");

            // Rouvert pendant la partie : il ne se réduit plus. Réglage coupé : jamais.
            playing = true;
            window.Aside.Begin(true);
            Pump(10, () => window.Aside.Away);
            window.Unminimize();
            Pump(1.2);
            Must(window.WindowState == WindowState.Normal && !window.Aside.Away, "AstraHub rouvert par l'utilisateur se réduit encore.");
            App.Settings.HideInGame = false;
            window.Aside.Begin(true);
            Pump(.7);
            Must(window.WindowState == WindowState.Normal, "Le réglage coupé n'est pas respecté.");

            // Moteur 3D rendu, fenêtre réduite puis cachée près de l'horloge.
            var drop = typeof(MainWindow).GetMethod("DropEngineAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
            bool Drop() { var task = (System.Threading.Tasks.Task<bool>)drop.Invoke(window, null)!; Pump(10, () => task.IsCompleted); return task.Result; }
            if (RenderOptions.ProcessRenderMode == RenderMode.Default)
                foreach (bool hidden in new[] { false, true })
                {
                    long style = Style(handle, -20);
                    if (hidden) window.Hide(); else window.WindowState = WindowState.Minimized;
                    window.Park();
                    Must(Drop() && RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly && !Drop(), "Le moteur 3D n'est pas rendu.");
                    Must(IsWindowVisible(handle) != hidden && Style(handle, -20) == style, "La fenêtre cachée reste visible, ou perd son style.");
                    MainWindow.WakeEngine();
                    window.Show();
                    if (window.WindowState == WindowState.Minimized) window.Unminimize();
                    Pump(10, () => Home(window));
                    Must(RenderOptions.ProcessRenderMode == RenderMode.Default && window.WindowState == WindowState.Normal && Home(window), "L'accueil ne revient pas avec le moteur 3D.");
                }

            // Mode canapé ouvert : ses surfaces ne doivent jamais être recréées, et la fenêtre attend qu'il se ferme.
            App.Settings.HideInGame = true;
            var couch = new CouchWindow();
            var instance = typeof(CouchWindow).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)!;
            instance.SetValue(null, couch);
            try
            {
                window.Aside.Begin(true);
                Pump(10, () => window.Aside.Away);
                Must(window.Aside.Away && !Drop() && RenderOptions.ProcessRenderMode != RenderMode.SoftwareOnly, "Le moteur 3D est coupé sous le mode canapé.");
                playing = false;
                window.Aside.End();
                Must(window.Aside.Away && window.WindowState == WindowState.Minimized, "AstraHub revient derrière le mode canapé.");
            }
            finally { couch.Close(); instance.SetValue(null, null); }
            window.Aside.Return();
            Must(!window.Aside.Away && window.WindowState == WindowState.Normal, "AstraHub ne revient pas après le mode canapé.");
        }
        finally
        {
            window.Close();
            MainWindow.WakeEngine();
            app.MainWindow = null;
            app.ShutdownMode = mode;
            (App.Settings.CloseToTray, App.Settings.HideInGame) = (tray, hide);
        }
    }

    private static bool Home(MainWindow window) => window.FindName("RegularPage") is ContentControl { Content: DashboardView { IsVisible: true } };
}
