using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Models;
using AstraHub.Views;

internal static class TransitionChecks
{
    // Fenêtre hors écran, sans activation. Les rappels WPF ne mesurent pas la présentation physique.
    internal static void Run()
    {
        var shift = new TranslateTransform();
        var host = new ContentControl { RenderTransform = shift };
        var window = new Window { ShowActivated = false, ShowInTaskbar = false, Left = -30000, Top = -30000,
            Width = 1280, Height = 800, Content = host };
        App.Library.LoadGames(Enumerable.Range(0, 2000).Select(i =>
            new Game { Id = $"emu_{i}", Name = $"Test {i:D4}", Source = GameSource.Manuel }));
        var library = new LibraryView();
        var blank = new Border();
        var gaps = new List<double>(1500);
        var watch = new Stopwatch();
        double last = 0;
        int cycles = 0;
        void Render(object? sender, EventArgs e)
        {
            double ms = watch.Elapsed.TotalMilliseconds;
            if (cycles >= 3 && ms <= 190 && last > 0) gaps.Add(ms - last);
            last = ms;
        }
        var loop = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        timer.Tick += (_, _) =>
        {
            if (cycles == 26) { loop.Continue = false; return; }
            last = 0;
            watch.Restart();
            host.Content = cycles++ % 2 == 0 ? library : blank;
            PageTransition.Play(host, shift);
        };
        try
        {
            window.Show();
            CompositionTarget.Rendering += Render;
            timer.Start();
            Dispatcher.PushFrame(loop);
            if (host.CacheMode != null || shift.HasAnimatedProperties && shift.Y != 0)
                throw new InvalidOperationException("Transition non terminée.");
            if (gaps.Count == 0) throw new InvalidOperationException("Aucun intervalle WPF mesuré.");
            gaps.Sort();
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
