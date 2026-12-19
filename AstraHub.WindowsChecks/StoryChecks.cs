using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

internal static class StoryChecks
{
    internal static StoryProgress Local() => StoryProgress.ReadLatest(StoryProgress.CyberpunkFolder)
        ?? throw new InvalidOperationException("Progression indisponible.");

    internal static void Verify()
    {
        static StoryProgress? Parse(string ids) =>
            StoryProgress.FromMetadata(JsonSerializer.SerializeToElement(new { Data = new { metadata = new { finishedQuests = ids } } }));
        if (Parse("q000 q000 sq001 q304 q0010 ") != new StoryProgress(1, 12) ||
            Parse("q000 q001 q003 q004 q005 q101 q103 q104 q105 q110 q112 q201 q202")?.Fraction != 1 ||
            Parse("sq001") != null || Parse("") != null ||
            StoryProgress.FromMetadata(JsonSerializer.SerializeToElement(new { Data = 1 })) != null ||
            StoryProgress.Supports(new Game { Name = "Cyberpunk 2077" }) ||
            !StoryProgress.Supports(new Game { SteamAppId = "1091500" }))
            throw new InvalidOperationException("Jalons de campagne incorrects.");
        Render(new StoryProgress(4, 12));
    }

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T result) return result;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (Find<T>(VisualTreeHelper.GetChild(node, i)) is { } child) return child;
        return null;
    }

    internal static void Render(StoryProgress progress, bool automatic = false)
    {
        var saved = App.Settings.LibraryList;
        var window = new Window { Width = 1000, Height = 520, ShowActivated = false,
            ShowInTaskbar = false, Left = -30000, Top = -30000 };
        void Flush() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var game = new Game { Id = "story-test", Name = "Test", SteamAppId = automatic ? "1091500" : "" };
        try
        {
            App.Library.LoadGames([game]);
            window.Show();
            foreach (bool rows in new[] { false, true })
            {
                App.Settings.LibraryList = rows;
                game.Story = automatic ? null : progress;
                game.IsRunning = false;
                var view = new LibraryView();
                window.Content = view;
                Flush();
                if (automatic)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (game.Story == null && clock.ElapsedMilliseconds < 5000)
                    {
                        System.Threading.Thread.Sleep(10);
                        Flush();
                    }
                    if (game.Story != progress) throw new InvalidOperationException("Lecture automatique incorrecte.");
                }
                var item = (ContentPresenter)view.GameList.ItemContainerGenerator.ContainerFromIndex(0);
                var bar = (ContentPresenter)view.GameList.ItemTemplate.FindName("StoryBar", item);
                if (Find<TextBlock>(bar)?.Text != progress.Label || bar.ActualHeight <= 0 ||
                    Find<Grid>(bar)?.Children[1].RenderTransform is not ScaleTransform fill ||
                    Math.Abs(fill.ScaleX - progress.Fraction) > 0.0001)
                    throw new InvalidOperationException("Barre de campagne absente ou incorrecte.");
                game.IsRunning = true;
                Flush();
                foreach (int percent in new[] { 0, 8, 50, 100 })
                {
                    game.Story = new StoryProgress(percent, 100);
                    Flush();
                    if (Find<TextBlock>(bar)?.Text != $"Histoire · {percent} %" ||
                        Find<Grid>(bar)?.Children[1].RenderTransform is not ScaleTransform scale ||
                        Math.Abs(scale.ScaleX - percent / 100d) > 0.0001)
                        throw new InvalidOperationException("Pourcentage incorrect.");
                    if (!rows)
                    {
                        var jacket = (Grid)view.GameList.ItemTemplate.FindName("Jacket", item);
                        if (bar.TranslatePoint(new Point(0, bar.ActualHeight), jacket).Y > 0 ||
                            Math.Abs(bar.ActualWidth - jacket.ActualWidth) > 0.1)
                            throw new InvalidOperationException("Barre mal positionnée.");
                    }
                }
                game.Story = null;
                Flush();
                if (Find<TextBlock>(bar) != null || bar.ActualHeight > 0)
                    throw new InvalidOperationException("Barre visible sans progression.");
                window.Content = null;
            }
            Console.WriteLine($"{progress.Label} · grille, liste, badge et masquage vérifiés.");
        }
        finally { window.Close(); App.Library.LoadGames([]); App.Settings.LibraryList = saved; }
    }
}
