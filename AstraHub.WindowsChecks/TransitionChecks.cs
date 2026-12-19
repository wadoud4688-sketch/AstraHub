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
    internal static void Run(bool home, bool visible)
    {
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
        void Render(object? sender, EventArgs e)
        {
            double ms = watch.Elapsed.TotalMilliseconds;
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
        window.Closed += (_, _) => loop.Continue = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        timer.Tick += (_, _) =>
        {
            if (cycles == 26) { allocated = GC.GetAllocatedBytesForCurrentThread() - baseline; loop.Continue = false; return; }
            if (cycles == 2) { Memory("Après chauffe"); baseline = GC.GetAllocatedBytesForCurrentThread(); }
            last = 0;
            watch.Restart();
            host.Content = cycles++ % 2 == 0 ? library : destination;
            PageTransition.Play(host, shift);
        };
        try
        {
            Memory("Avant affichage");
            window.Show();
            var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);
            Console.WriteLine($"Écran sélectionné {AstraHub.Core.Screens.CurrentHz(screen.DeviceName)} Hz, niveau WPF {RenderCapability.Tier >> 16}");
            CompositionTarget.Rendering += Render;
            timer.Start();
            Dispatcher.PushFrame(loop);
            if (host.CacheMode != null || shift.HasAnimatedProperties && shift.Y != 0)
                throw new InvalidOperationException("Transition non terminée.");
            if (gaps.Count == 0) throw new InvalidOperationException("Aucun intervalle WPF mesuré.");
            gaps.Sort();
            Memory("Après navigation");
            if (first.Count != 24) throw new InvalidOperationException("Transition sans rappel WPF.");
            first.Sort();
            Console.WriteLine($"Premier rappel p95 {first[22]:F2} ms ({first.Count(t => t > 16)} > 16 ms), allocations UI {allocated/1024d:F0} Kio");
            Console.WriteLine($"Intervalles > 16 ms vers la bibliothèque {entering}, vers {(home ? "l’accueil" : "la page vide")} {leaving}");
            Console.WriteLine($"24 transitions, {gaps.Count} intervalles, {gaps.Count(x => x > 16)} > 16 ms, p95 {gaps[(int)Math.Ceiling(gaps.Count * .95)-1]:F2} ms, max {gaps[^1]:F2} ms.");
        }
        finally
        {
            timer.Stop();
            CompositionTarget.Rendering -= Render;
            window.Close();
            App.Library.LoadGames([]);
        }
    }
}
