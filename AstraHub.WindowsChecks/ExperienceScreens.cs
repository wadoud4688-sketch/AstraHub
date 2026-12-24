using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

internal static class ExperienceScreens
{
    internal static void Verify(string output)
    {
        Directory.CreateDirectory(output);
        var game = new Game { Id = Guid.NewGuid().ToString("N"), Name = "Jeu de démonstration", Source = GameSource.Manuel };
        game.CoverPath = Path.GetFullPath(Path.Combine(output,"art.png"));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Colors.OrangeRed, Colors.DarkRed, 75), null, new Rect(0,0,240,360));
            dc.DrawEllipse(Brushes.Gold, null, new Point(105,138), 65,65);
            dc.DrawEllipse(Brushes.Maroon, null, new Point(165,360), 240,140);
        }
        var art = new RenderTargetBitmap(240,360,96,96,PixelFormats.Pbgra32);
        art.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(art));
        using (var file = File.Create(game.CoverPath)) encoder.Save(file);
        App.Library.LoadGames([game]);
        App.Settings.DownloadCovers = false;
        ThemeService.Apply("sombre", ThemeService.DefaultId);
        var library = new LibraryView();
        library.ImmerseMode.IsChecked = true;
        library.Spotlight.Select(new Game { Name = "Ancien jeu" });
        library.Spotlight.Select(game);
        for (int i = 0; i < 80; i++)
            NetworkSession.Current.Record(DateTime.Today.AddHours(18).AddSeconds(i*2),
                i == 22 ? null : 2 + i%3, i is 46 or 47 ? null : i == 36 ? 65 : 18 + i*7%11);
        var parties = ClassicChecks.Sessions();
        var launch = new LaunchScreen(game, parties);
        foreach (var step in new[] { LaunchStep.Started, LaunchStep.Boost, LaunchStep.Profile, LaunchStep.Opening }) launch.OnStep(step, "");
        string opening = launch.Summary;
        launch.OnStep(LaunchStep.Running, "");
        launch.OnStep(LaunchStep.Priority, "refusée par le jeu");
        if (!opening.EndsWith("Busy ouverture du jeu") || !launch.Summary.EndsWith("Busy ouverture de sa fenêtre") || launch.IsClosed) throw new Exception("Étapes du lancement incorrectes : " + launch.Summary);
        var refused = new LaunchScreen(game, []);
        refused.OnStep(LaunchStep.Failed, "aucun programme du jeu détecté");
        if (!refused.Summary.EndsWith("Bad aucun programme du jeu détecté")) throw new Exception("Échec du lancement mal annoncé : " + refused.Summary);
        var home = new DashboardView();
        var screens = new (string Name, FrameworkElement Page)[] {
            ("lancement", launch), ("fin-de-partie", new SessionPage(parties[^1], parties, null)),
            ("bibliotheque", library),
            ("immersion", new GameView(game, () => { })), ("reseau", new NetworkView()), ("mods", new ModsView()), ("esthetique", new LooksView()),
            ("accueil", home), ("bilan", new MonthRecap(ClassicChecks.Sample(), null, null, null)),
            ("succes", new AchievementsPanel("42", SteamAchievements.Parse(ClassicChecks.Schema(), ClassicChecks.User(3, ("0", DateTime.Now.AddHours(-1)))), [])) };
        var loop = new DispatcherFrame();
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        wait.Tick += (_, _) => { wait.Stop(); loop.Continue = false; };
        wait.Start();
        Dispatcher.PushFrame(loop);
        if (library.Spotlight.Poster.Background is not ImageBrush || library.Spotlight.Selected != game ||
            (!SystemParameters.HighContrast && App.Settings.Couch.GameColors &&
             (library.Spotlight.Dot.Fill is not SolidColorBrush dot || dot.Color.R <= dot.Color.B)))
            throw new Exception("Jaquette ou teinte incorrecte après sélection rapide.");
        foreach (var (name, page) in screens)
        foreach (var width in new[] { 820, 1140 })
        {
            var host = new Border { Background = (Brush)Application.Current.FindResource("Bg0"),
                Padding = new Thickness(12), Child = page };
            host.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            host.Measure(new Size(width, 740));
            host.Arrange(new Rect(0,0,width,740));
            host.UpdateLayout();
            if (page is NetworkView)
            {
                var options = Descendants(host).OfType<RadioButton>().ToList();
                var minute = options.Single(b => b.Content as string == "Dernière minute");
                var whole = options.Single(b => b.Content as string == "Session complète");
                var p95 = Descendants(host).OfType<TextBlock>().Single(t => t.Text.StartsWith("P95 du graphique"));
                string summary = p95.Text;
                minute.IsChecked = true;
                host.UpdateLayout();
                if (!p95.Text.Contains("Internet 28 ms") || whole.IsChecked == true) throw new Exception("Zoom incorrect");
                whole.IsChecked = true;
                host.UpdateLayout();
                if (p95.Text != summary || minute.IsChecked == true) throw new Exception("Retour session incorrect");
            }
            // Le parcours de l'exécutable attend cet élément pour savoir que l'accueil est affiché.
            if (page == home && Descendants(host).Count(t => System.Windows.Automation.AutomationProperties.GetAutomationId(t) == "HomeState") != 1)
                throw new Exception("Repère de l'accueil absent");
            var bmp = new RenderTargetBitmap(width,740,96,96,PixelFormats.Pbgra32);
            bmp.Render(host);
            var pixels = new int[width*740];
            bmp.CopyPixels(pixels,width*4,0);
            if (Array.TrueForAll(pixels, p => p == pixels[0])) throw new Exception("Écran vide " + name);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(Path.Combine(output,$"{name}-{width}.png"));
            png.Save(file);
            host.Child = null;
        }
        library.Spotlight.Clear();
        if (library.Spotlight.Poster.Background != null) throw new Exception("Jaquette retenue.");
        Console.WriteLine($"2.30 : {screens.Length} écrans rendus à 820 et 1140 pixels.");
    }

    private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root,i);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
