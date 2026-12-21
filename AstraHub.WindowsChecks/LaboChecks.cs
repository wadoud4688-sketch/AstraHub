using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

internal static class LaboChecks
{
    internal static void Preview(string journal, string output)
    {
        var sessions = JsonSerializer.Deserialize<JournalData>(File.ReadAllText(journal))!.Sessions
            .Where(s => s.Name == "Cyberpunk 2077").OrderBy(s => s.Start).ToList();
        Check(sessions.Count > 0, "Aucune partie de Cyberpunk");
        var game = new Game { Name = sessions.Last().Name };
        var state = new LaboGame { Target = 144 };
        string settings = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(journal))!, "..", "CD Projekt Red", "Cyberpunk 2077", "UserSettings.json");
        var data = new LaboData(game, state, sessions, Labo.Cyberpunk(settings), sessions.Last().Perf?.Settings, 280);
        var frame = new System.Windows.Controls.Border { Background = (Brush)Application.Current.FindResource("Bg0"),
            Padding = new Thickness(18), UseLayoutRounding = true };
        void SetGoal(int target)
        {
            state.Target = target;
            frame.Child = LaboPanel.Card(data, SetGoal);
        }
        SetGoal(144);
        if (output == "--window")
        {
            var win = new Window { Title = "AstraHub 2.29 · Aperçu du Labo · Lecture seule", Width = 1100, Height = 750,
                MinWidth = 640, MinHeight = 440, WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowActivated = false,
                Background = frame.Background, Content = new System.Windows.Controls.ScrollViewer { Content = frame,
                    VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled } };
            Application.Current.ShutdownMode = ShutdownMode.OnLastWindowClose;
            Application.Current.Run(win);
            return;
        }
        frame.Measure(new Size(1080, double.PositiveInfinity));
        frame.Arrange(new Rect(0,0,1080,frame.DesiredSize.Height));
        frame.UpdateLayout();
        var image = new RenderTargetBitmap(1080, (int)Math.Ceiling(frame.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(frame);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(output);
        png.Save(stream);
    }

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    // Processus dédié pour ne jamais charger ni sauvegarder les essais personnels.
    internal static void VerifyAbandon()
    {
        var folder = Directory.CreateTempSubdirectory("astra-labo-abandon-");
        try
        {
            Labo.FileOverride = Path.Combine(folder.FullName,"labo.json");
            AstraHub.Core.Log.Redirect = Path.Combine(folder.FullName,"test.log");
            string ini = Path.Combine(folder.FullName,"options.ini");
            var game = new Game { Id = "demo", Name = "Essai" };
            var state = new LaboGame { Trial = new LaboTrial { Place = ini, Section = "Video", Key = "Quality",
                Written = "2", Original = "3", PendingRestore = true, RestoreReason = "retour manuel", Baseline = new() } };
            File.WriteAllText(Labo.FileOverride,JsonSerializer.Serialize(new { demo = state }));
            game.IsRunning = true;
            Check(Labo.Abandon(game).Length > 0, "Abandon pendant le jeu");
            game.IsRunning = false;
            File.WriteAllText(ini,"[Video]\nQuality=2");
            Check(Labo.Abandon(game).Length > 0 && Labo.StateOf(game).Trial != null, "Abandon après retour de la clé");
            File.WriteAllText(ini,"[Video]\nOther=42");
            Check(Labo.Abandon(game) == "" && File.ReadAllText(ini) == "[Video]\nOther=42", "Abandon non isolé");
            var saved = AstraHub.Core.Store.Load<System.Collections.Generic.Dictionary<string,LaboGame>>(Labo.FileOverride)[game.Id];
            Check(saved.Trial == null && saved.History.Single().Verdict == "annulé" &&
                saved.History.Single().Note.Contains("retour manuel"), "Historique d’abandon non enregistré");
            Console.WriteLine("Labo : abandon manuel vérifié sur profil isolé.");
        }
        finally { folder.Delete(true); }
    }

    internal static void Verify()
    {
        var folder = Directory.CreateTempSubdirectory("astra-labo-");
        string file = Path.Combine(folder.FullName, "Game.ini");
        var game = new Game { Name = "Essai isolé" };
        var start = DateTime.Today;
        PlaySession Session(int n, double fps, double low, double minutes = 4) => new()
        {
            Start = start.AddHours(n),
            Perf = new() { Minutes = minutes, Fps = fps, Low1 = low, Settings = "test", Driver = "A" }
        };
        LaboGame Trial(bool raise = false)
        {
            File.WriteAllText(file, "[Video]\nQuality=2\nOther=42\n");
            return new LaboGame { Target = 90, Trial = new() {
                Place = file, Section = "Video", Key = "Quality", Label = "Qualité",
                Written = "2", Original = "3", Expected = "test", Noise = 4, Raise = raise, Applied = start,
                Baseline = new() { Minutes = 10, Fps = 100, Low1 = 80, Driver = "A" },
                BaselineSessions = 2, BaselineMinutes = 10 } };
        }
        void Feed(LaboGame state, PlaySession s) => Labo.Judge(game, state, state.Trial!, s);
        void Outcome(LaboGame state, string expected, string value)
        {
            Check(state.Trial == null && state.History.Single().Verdict == expected, "Verdict " + expected);
            Check(File.ReadAllText(file).Contains("Quality=" + value) && File.ReadAllText(file).Contains("Other=42"), "Fichier altéré");
        }
        void Render(LaboGame state)
        {
            var rows = Enumerable.Range(1,14).Select(i => Session(i, 100+i, i == 12 ? 0 : 80+i)).ToList();
            foreach (int count in new[] { 0, 1, 14 })
            {
                var card = LaboPanel.Card(new(game, state, rows.Take(count).ToList(), [], null, 280));
                var root = (StackPanel)card.Child;
                var tabs = ((DockPanel)root.Children[0]).Children.OfType<WrapPanel>().Single();
                var content = root.Children.OfType<ContentControl>().Single();
                var overview = content.Content;
                foreach (var (index,width) in new[] { (0,900), (1,580), (2,900), (0,580) })
                {
                    var tab = (ToggleButton)tabs.Children[index];
                    tab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(tab.IsChecked == true && tabs.Children.OfType<ToggleButton>().Count(b => b.IsChecked == true) == 1, "Sélection des onglets");
                    Check((content.Content == overview) == (index == 0), "Navigation du Labo");
                    card.Measure(new Size(width, double.PositiveInfinity));
                    card.Arrange(new Rect(0,0,width,card.DesiredSize.Height));
                    card.UpdateLayout();
                    Check(card.ActualWidth <= width + 1, "Débordement du Labo");
                    var bmp = new RenderTargetBitmap(width, (int)Math.Ceiling(card.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(card);
                    int[] pixels = new int[bmp.PixelWidth * bmp.PixelHeight];
                    bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
                    Check(pixels.Any(p => p != pixels[0]), "Rendu du Labo vide");
                }
            }
        }
        try
        {
            var st = Trial();
            for (int i = 1; i <= 16; i++)
            {
                Feed(st, Session(i, 100, 80, 1));
                Feed(st, Session(i, 100, 80, 1));
            }
            Check(st.Trial!.Ignored.Count == 12 && st.Trial.LastSession == Session(16, 100, 80).Start,
                "Historique des exclusions non borné ou doublons");
            st = JsonSerializer.Deserialize<LaboGame>(JsonSerializer.Serialize(st))!;
            Feed(st, Session(16, 100, 80));
            Check(st.Trial!.TestSessions == 0, "Partie écartée recomptée après reprise");

            st = Trial();
            Feed(st, Session(1, 100, 60));
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                Feed(st, Session(2, 90, 70));
            Check(st.Trial?.PendingRestore == true, "Régression non mise en attente");
            st = JsonSerializer.Deserialize<LaboGame>(JsonSerializer.Serialize(st))!;
            Render(st);
            File.WriteAllText(file, "[Video]\nOther=42\n");
            Feed(st, Session(3, 110, 75));
            Check(st.Trial?.PendingRestore == true, "Clé manquante prise pour une restauration");
            Check(Labo.Unreachable(st.Trial!), "Clé manquante sans sortie pour l'utilisateur");
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Check(!Labo.Unreachable(st.Trial!), "Fichier verrouillé pris pour un réglage disparu");
            File.Delete(file);
            Check(Labo.CancelOrRetry(st, st.Trial!, "annulé à la main") == null && Labo.Unreachable(st.Trial!), "Fichier supprimé sans sortie pour l'utilisateur");
            File.WriteAllText(file, "[Video]\nOther=42\n");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            Check(!Labo.Unreachable(st.Trial!), "Fichier en lecture seule pris pour un réglage disparu");
            File.SetAttributes(file, FileAttributes.Normal);
            File.WriteAllText(file, "[Video]\nQuality=2\nOther=42\n");
            Check(!Labo.Unreachable(st.Trial!), "Réglage revenu encore proposé à l’abandon");
            Labo.CancelOrRetry(st, st.Trial!, "annulé à la main");
            Outcome(st, "remis", "3");
            Check(st.History.Single() is { FpsGain: -5, LowGain: -25, Sessions: 2 } result &&
                result.Note.Contains("baisse du 1 % low"), "Verdict perdu après restauration différée");
            Render(st);

            st = Trial();
            File.SetAttributes(file, FileAttributes.ReadOnly);
            Check(Labo.CancelOrRetry(st, st.Trial!, "annulation manuelle") == null, "Annulation non vérifiée");
            st = JsonSerializer.Deserialize<LaboGame>(JsonSerializer.Serialize(st))!;
            File.SetAttributes(file, FileAttributes.Normal);
            Feed(st, Session(1, 90, 75));
            Outcome(st, "annulé", "3");
            Check(st.History.Single().Note.Contains("annulation manuelle"), "Motif de l’annulation perdu");

            st = Trial();
            Feed(st, Session(1, 115, 82, 12));
            Check(st.Trial?.Progress == .5, "Partie unique acceptée");
            Render(st);
            st = JsonSerializer.Deserialize<LaboGame>(JsonSerializer.Serialize(st))!;
            Feed(st, Session(1, 115, 82, 12));
            var other = Session(2, 115, 82);
            other.Perf!.Boost = true;
            Feed(st, other);
            Feed(st, Session(3, 110, 82, 2));
            Feed(st, Session(4, 110, 0));
            Check(st.Trial?.TestSessions == 1, "Doublon ou partie incompatible");
            Feed(st, Session(5, 110, 82));
            Outcome(st, "gardé", "2");
            Check(st.History.Single() is { Sessions: 2, BeforeFps: 100, AfterFps: 113.75 }, "Historique pondéré");
            Render(st);
            foreach (bool raise in new[] { false, true })
            {
                st = Trial(raise);
                Feed(st, Session(1, 115, 64));
                Feed(st, Session(2, 114, 75));
                Outcome(st, "remis", "3");
            }
            st = Trial();
            Feed(st, Session(1, 120, 80));
            Feed(st, Session(2, 101, 80));
            Outcome(st, "remis", "3");
            st = Trial();
            Feed(st, Session(1, 101, 81));
            Feed(st, Session(2, 103, 82));
            Outcome(st, "remis", "3");
            st = Trial();
            Feed(st, Session(1, 100, 91));
            Feed(st, Session(2, 100, 89));
            Outcome(st, "gardé", "2");
            st = Trial();
            File.WriteAllText(file, "[Video]\nQuality=1\nOther=42\n");
            Feed(st, Session(1, 85, 65));
            Outcome(st, "annulé", "1");
            st = Trial();
            for (int i = 1; i <= 3; i++) Feed(st, Session(i, 170, 90));
            Outcome(st, "remis", "3");
            st = Trial();
            st.Trial!.PendingRestore = true;
            File.Delete(file);
            Feed(st, Session(1, 100, 80));
            Check(st.Trial?.PendingRestore == true, "Fichier absent considéré comme restauré");
            File.WriteAllText(file, "[Video]\nQuality=4\nOther=42\n");
            Feed(st, Session(2, 100, 80));
            Outcome(st, "annulé", "4");
            st = Trial();
            st.Trial!.PendingRestore = true;
            File.SetAttributes(file, FileAttributes.ReadOnly);
            Feed(st, Session(1, 90, 75));
            Check(st.Trial?.PendingRestore == true, "Restauration perdue");
            File.SetAttributes(file, FileAttributes.Normal);
            Feed(st, Session(2, 90, 75));
            Outcome(st, "remis", "3");
            Console.WriteLine("Labo : comparaison, reprise, restauration INI et rendus validés.");
        }
        finally
        {
            if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
            folder.Delete(true);
        }
    }
}
