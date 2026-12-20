using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Models;
using AstraHub.Views;

internal static class TransitionChecks
{
    // Fenêtre hors écran par défaut, sans activation. Les rappels WPF ne mesurent pas la présentation physique.
    internal static void Run(bool home, bool visible, bool profile = false, bool stationary = false, bool present = false, bool shell = false)
    {
        if (profile) WpfMemory.Snapshot("Avant création");
        // Même valeur par défaut que dans App.OnStartup. La transition peut la surcharger.
        Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline),
            new FrameworkPropertyMetadata { DefaultValue = 60 });
        var shift = new TranslateTransform();
        var host = new ContentControl { RenderTransform = shift };
        var window = new Window { ShowActivated = false, ShowInTaskbar = false, Left = -30000, Top = -30000,
            Width = 1280, Height = 800, Content = host };
        if (visible)
        {
            host.IsHitTestVisible = false;
            window.Title = "AstraHub • Test de navigation sur données fictives";
            window.Left = Math.Max(0, (SystemParameters.PrimaryScreenWidth - window.Width) / 2);
            window.Top = Math.Max(0, (SystemParameters.PrimaryScreenHeight - window.Height) / 2);
            window.Background = new SolidColorBrush(Color.FromRgb(22, 23, 31));
        }
        App.Library.LoadGames(Enumerable.Range(0, 2000).Select(i =>
            new Game { Id = $"emu_{i}", Name = $"Test {i:D4}", Source = GameSource.Manuel }));
        var library = new LibraryView();
        App.Settings.ScanSteam = false;
        var empty = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        App.Settings.Saves.Folder = empty;
        AstraHub.Services.UnfinishedGames.FileOverride = System.IO.Path.Combine(empty, "test.json");
        FrameworkElement destination = home ? new DashboardView() : new Border();
        var gaps = new List<double>(1500);
        var first = new List<double>(24);
        var switchTimes = new List<double>(24);
        var playTimes = new List<double>(24);
        long allocated = 0, baseline = 0;
        void Memory(string step)
        {
            using var p = Process.GetCurrentProcess();
            Console.WriteLine($"{step} en Mio, résident {p.WorkingSet64/1048576d:F1}, privé engagé {p.PrivateMemorySize64/1048576d:F1}, tas estimé {GC.GetTotalMemory(false)/1048576d:F1}");
        }
        var watch = new Stopwatch();
        double last = 0;
        int cycles = 0;
        int entering = 0, leaving = 0;
        var spikes = new List<(int Cycle, double Start, double Gap, double Pause, double Work, DispatcherPriority Priority, double Available)>(128);
        var samples = new List<(long Second, bool Slow)>(1500);
        double available = -1;
        DispatcherOperation? pending = null;
        Action probe = () => available = watch.Elapsed.TotalMilliseconds - last;
        var starts = new Stack<long>();
        double longest = 0;
        DispatcherPriority priority = DispatcherPriority.Inactive;
        TimeSpan pause = default;
        void Started(object? sender, DispatcherHookEventArgs e) => starts.Push(Stopwatch.GetTimestamp());
        void Finished(object? sender, DispatcherHookEventArgs e)
        {
            if (!starts.TryPop(out long start)) return;
            double duration = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (duration <= longest) return;
            longest = duration;
            priority = e.Operation.Priority;
        }
        void Render(object? sender, EventArgs e)
        {
            double ms = watch.Elapsed.TotalMilliseconds;
            if (profile)
            {
                var now = GC.GetTotalPauseDuration();
                if (cycles >= 3 && last < 190 && ms - last > 16)
                    spikes.Add((cycles, last, ms - last, (now - pause).TotalMilliseconds, longest, priority, available));
                if (cycles >= 3 && ms <= 190 && last > 0)
                    samples.Add((DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ms - last > 16));
                // Un rappel de priorité inférieure au rendu peut-il passer entre deux images ?
                available = -1;
                if (ms < 190 && pending?.Status != DispatcherOperationStatus.Pending)
                    pending = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, probe);
                pause = now;
                longest = 0;
                priority = DispatcherPriority.Inactive;
            }
            if (cycles >= 3 && last == 0) first.Add(ms);
            if (cycles >= 3 && ms <= 190 && last > 0)
            {
                gaps.Add(ms - last);
                if (ms - last > 16)
                {
                    if (cycles % 2 == 1) entering++;
                    else leaving++;
                }
            }
            last = ms;
        }
        var loop = new DispatcherFrame();
        using var trace = present ? new AstraHub.Core.FrameTrace(true) : null;
        if (trace != null && !trace.Start()) throw new InvalidOperationException(trace.Error);
        var dates = new List<long>();
        var submissions = new List<double>();
        var delays = new List<double>();
        int measured = 0;
        void Collect()
        {
            if (trace == null || dates.Count <= measured) return;
            long start = dates[measured++];
            long[] times = trace.Starts(Environment.ProcessId, start, start + Stopwatch.Frequency * 190 / 1000);
            if (times.Length == 0) return;
            delays.Add(Stopwatch.GetElapsedTime(start, times[0]).TotalMilliseconds);
            for (int i = 1; i < times.Length; i++)
                submissions.Add(Stopwatch.GetElapsedTime(times[i-1], times[i]).TotalMilliseconds);
        }
        var button = new RadioButton { Content = "Navigation", Style = (Style)window.FindResource("Chip") };
        if (shell)
        {
            App.Settings.CloseToTray = false;
            window = new MainWindow { ShowActivated = false, ShowInTaskbar = false, IsHitTestVisible = false,
                Title = "AstraHub • Test de navigation sur données fictives" };
            host = (ContentControl)window.FindName("PageHost");
            shift = (TranslateTransform)host.RenderTransform;
        }
        else if (present)
        {
            var panel = new DockPanel();
            window.Content = panel;
            DockPanel.SetDock(button, Dock.Top);
            panel.Children.Add(button);
            panel.Children.Add(host);
        }
        var press = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        press.Tick += (_, _) =>
        {
            press.Stop();
            PageTransition.Press(shell ? (RadioButton)window.FindName(cycles % 2 == 0 ? "NavGames" : "NavHome") : button);
        };
        window.Closed += (_, _) => loop.Continue = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        timer.Tick += (_, _) =>
        {
            if (cycles == 26) { allocated = GC.GetAllocatedBytesForCurrentThread() - baseline; loop.Continue = false; return; }
            if (present) press.Start();
            if (cycles == 2) { Memory("Après chauffe"); baseline = GC.GetAllocatedBytesForCurrentThread(); }
            last = 0;
            if (profile) { longest = 0; available = -1; pause = GC.GetTotalPauseDuration(); }
            if (window is MainWindow main && cycles > 0 && main.FindName("DockMarker") is Border marker)
            {
                var active = (RadioButton)main.FindName(cycles % 2 == 1 ? "NavGames" : "NavHome");
                double y = marker.TranslatePoint(new Point(0, marker.ActualHeight / 2), active).Y;
                if (Math.Abs(y - active.ActualHeight / 2) > 1) throw new InvalidOperationException("Repère désaligné");
                if (main.FindName("GamesPage") is ContentControl games && games.IsVisible != (cycles % 2 == 1))
                    throw new InvalidOperationException("Mauvaise page visible");
            }
            if (present && cycles >= 2) dates.Add(Stopwatch.GetTimestamp());
            watch.Restart();
            cycles++;
            if (window is MainWindow shellWindow) shellWindow.Navigate(cycles % 2 == 1 ? "games" : "home");
            else if (!stationary || cycles == 1) host.Content = cycles % 2 == 1 ? library : destination;
            double change = watch.Elapsed.TotalMilliseconds;
            if (!shell) PageTransition.Play(host, shift);
            if (cycles >= 3)
            {
                switchTimes.Add(change);
                playTimes.Add(watch.Elapsed.TotalMilliseconds - change);
            }
        };
        try
        {
            Memory("Avant affichage");
            if (profile) WpfMemory.Snapshot("Avant Show");
            window.Show();
            var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);
            Console.WriteLine($"Écran sélectionné {AstraHub.Core.Screens.CurrentHz(screen.DeviceName)} Hz, niveau WPF {RenderCapability.Tier >> 16}");
            CompositionTarget.Rendering += Render;
            if (profile)
            {
                window.Dispatcher.Hooks.OperationStarted += Started;
                window.Dispatcher.Hooks.OperationCompleted += Finished;
            }
            timer.Start();
            Dispatcher.PushFrame(loop);
            press.Stop();
            timer.Stop();
            CompositionTarget.Rendering -= Render;
            if (present)
            {
                // Les tampons des différents cœurs arrivent en décalé. Lire les 8 s ensemble
                // après deux périodes de vidage ETW (historique de 30 s).
                System.Threading.Thread.Sleep(2100);
                while (measured < dates.Count) Collect();
                if (delays.Count != 24 || submissions.Count == 0) throw new InvalidOperationException($"Présentations incomplètes {delays.Count}/24");
                // La première présentation peut provenir de l'animation d'appui, avant la nouvelle page.
                Console.WriteLine($"D3D première présentation p95 {delays.Order().ElementAt(22):F2} ms, {delays.Count(d => d > 16)} > 16 ms. Intervalles {submissions.Count}, {submissions.Count(d => d > 16)} > 16 ms, max {submissions.Max():F2} ms");
            }
            if (host.CacheMode != null || shift.HasAnimatedProperties && shift.Y != 0)
                throw new InvalidOperationException("Transition non terminée.");
            Memory("Après navigation");
            if (profile)
            {
                window.Dispatcher.Hooks.OperationStarted -= Started;
                window.Dispatcher.Hooks.OperationCompleted -= Finished;
                Console.WriteLine($"Pics incluant premier rappel et fin {spikes.Count}");
                Console.WriteLine($"Pics avec pause GC {spikes.Count(s => s.Pause > 0)}, opération ≥ 8 ms {spikes.Count(s => s.Work >= 8)}");
                Console.WriteLine($"Dispatcher disponible en moins de 5 ms sur {spikes.Count(s => s.Start > 0 && s.Available is >= 0 and < 5)} des {spikes.Count(s => s.Start > 0)} pics entre rappels, fin incluse");
                foreach (var group in samples.GroupBy(s => s.Second))
                    Console.WriteLine($"WPF {group.Key} {group.Count()} {group.Count(s => s.Slow)}");
                foreach (var s in spikes.OrderByDescending(s => s.Gap).Take(12))
                    Console.WriteLine($"{s.Cycle} {(stationary || s.Cycle % 2 == 1 ? "bibliothèque" : "accueil")} à {s.Start:F1} ms, écart {s.Gap:F2}, pause GC {s.Pause:F2}, opération max {s.Work:F2} ({s.Priority})");
                WpfMemory.Snapshot("Après navigation");
                window.Hide();
                library.ReleaseCards();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                WpfMemory.Snapshot("Masquée sans cartes");
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
                WpfMemory.Snapshot("Après compactage");
            }
            if (gaps.Count == 0) throw new InvalidOperationException("Aucun intervalle WPF mesuré.");
            gaps.Sort();
            if (first.Count != 24) throw new InvalidOperationException("Transition sans rappel WPF.");
            first.Sort();
            switchTimes.Sort();
            playTimes.Sort();
            Console.WriteLine($"p95 / max en ms, changement {switchTimes[22]:F2} / {switchTimes[23]:F2}, animation {playTimes[22]:F2} / {playTimes[23]:F2}");
            Console.WriteLine($"Premier rappel p95 {first[22]:F2} ms ({first.Count(t => t > 16)} > 16 ms), allocations UI {allocated/1024d:F0} Kio");
            if (stationary) Console.WriteLine("Animation seule sur bibliothèque fixe");
            else Console.WriteLine($"Intervalles > 16 ms vers la bibliothèque {entering}, vers {(home ? "l’accueil" : "la page vide")} {leaving}");
            Console.WriteLine($"24 transitions, {gaps.Count} intervalles, {gaps.Count(x => x > 16)} > 16 ms, p95 {gaps[(int)Math.Ceiling(gaps.Count * .95)-1]:F2} ms, max {gaps[^1]:F2} ms.");
        }
        finally
        {
            timer.Stop();
            CompositionTarget.Rendering -= Render;
            if (profile)
            {
                window.Dispatcher.Hooks.OperationStarted -= Started;
                window.Dispatcher.Hooks.OperationCompleted -= Finished;
                pending?.Abort();
            }
            window.Close();
            App.Library.LoadGames([]);
        }
        if (profile) WpfMemory.Snapshot("Fenêtre fermée");
    }
}
