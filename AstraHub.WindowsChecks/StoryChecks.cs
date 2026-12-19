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
        VerifyDiscovery();
        static StoryProgress? Parse(string ids) =>
            StoryProgress.FromMetadata(JsonSerializer.SerializeToElement(new { Data = new { metadata = new { finishedQuests = ids } } }));
        if (Parse("q000 q000 sq001 q304 q0010 ") != new StoryProgress(1, 12) ||
            Parse("q000 q001 q003 q004 q005 q101 q103 q104 q105 q110 q112 q201 q202")?.Fraction != 1 ||
            Parse("sq001") != null || Parse("") != null ||
            StoryProgress.FromMetadata(JsonSerializer.SerializeToElement(new { Data = 1 })) != null ||
            StoryProgress.IsCyberpunk(new Game { Name = "Cyberpunk 2077" }) ||
            !StoryProgress.IsCyberpunk(new Game { SteamAppId = "1091500" }))
            throw new InvalidOperationException("Jalons de campagne incorrects.");
        Render(new StoryProgress(4, 12));
    }

    private static void VerifyDiscovery()
    {
        void Check(string input, double? percent)
        {
            var value = StoryDiscovery.Parse(input, ini: true);
            if (percent == null ? value != null : value == null || Math.Abs(value.Fraction * 100 - percent.Value) > 0.001)
                throw new InvalidOperationException("Détection de progression incorrecte.");
        }
        Check("""{"save":{"main_story_progress_percent":0}}""", 0);
        Check("""{"Data":{"campaign":{"completionPercentage":100}}}""", 100);
        Check("""{"storyProgress":"56%"}""", 56);
        Check("""{"campaign":{"chaptersCompleted":3,"totalChapters":8}}""", 37.5);
        Check("""{"mainStory":{"completedChapters":4,"totalChapters":0}}""", null);
        Check("""{"campaign":{"currentChapter":3,"totalChapters":8}}""", null);
        Check("<save><story percent='32'/></save>", 32);
        Check("[Campaign]\nprogress_percent=41", 41);
        Check("""{"storyPercent":70,"campaignPercent":30}""", null);
        Check("""{"storyPercent":101}""", null);
        Check("""{"progress":50,"achievements":{"storyPercent":60},"storyProgress":0.8}""", null);
        Check("[Multiplayer]\nCampaignPercent=60", null);
        Check("<!DOCTYPE save><save storyPercentage='100'/>", null);
        Check("{", null);
        var root = Directory.CreateTempSubdirectory("AstraStory-");
        try
        {
            var sources = new[] { new SaveSource(root.FullName, true, "test") };
            string old = Path.Combine(root.FullName, "old.json");
            string current = Path.Combine(root.FullName, "current.sav");
            File.WriteAllText(old, """{"storyPercent":85}""");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
            File.WriteAllText(current, """{"storyPercent":12}""");
            if (StoryDiscovery.Read(sources)?.Label != "Histoire · 12 %") throw new InvalidOperationException("Nouvelle partie ignorée.");
            File.WriteAllText(current, "{");
            if (StoryDiscovery.Read(sources) != null) throw new InvalidOperationException("Ancienne progression réutilisée.");
            // Installation de type Unreal sans identifiant de boutique ni chemin de sauvegarde déclaré.
            string id = Guid.NewGuid().ToString("N");
            string project = Path.Combine(root.FullName, id);
            Directory.CreateDirectory(Path.Combine(project, "Binaries", "Win64"));
            string saves = Directory.CreateDirectory(Path.Combine(project, "Saved", "SaveGames")).FullName;
            string slot = Path.Combine(saves, "slot.sav");
            File.WriteAllText(slot, """{"data":{"story":{"completionPercent":42}}}""");
            var sample = new Game { Id = id, Name = id, InstallDir = root.FullName, Source = GameSource.Manuel };
            Render(new StoryProgress(4200, 10000), automatic: true, sample);
            File.WriteAllText(slot, """{"data":{"story":{"completionPercent":67}}}""");
            if (StoryDiscovery.Find(sample)?.Label != "Histoire · 67 %") throw new InvalidOperationException("Sauvegarde modifiée ignorée.");
            Console.WriteLine("Découverte sans fiche de jeu · 42 % puis 67 %.");
        }
        finally { root.Delete(true); }
    }

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T result) return result;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (Find<T>(VisualTreeHelper.GetChild(node, i)) is { } child) return child;
        return null;
    }

    internal static void Render(StoryProgress progress, bool automatic = false, Game? sample = null)
    {
        var saved = App.Settings.LibraryList;
        var window = new Window { Width = 1000, Height = 520, ShowActivated = false,
            ShowInTaskbar = false, Left = -30000, Top = -30000 };
        void Flush() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var game = sample ?? new Game { Id = "story-test", Name = "Test", SteamAppId = automatic ? "1091500" : "" };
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
                    if (game.Story?.Fraction != progress.Fraction) throw new InvalidOperationException("Lecture automatique incorrecte.");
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
