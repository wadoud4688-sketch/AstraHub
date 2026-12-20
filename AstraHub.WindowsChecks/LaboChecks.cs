using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

internal static class LaboChecks
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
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
            var card = LaboPanel.Card(new(game, state, [], [], null, 280));
            card.Measure(new Size(900, double.PositiveInfinity));
            card.Arrange(new Rect(card.DesiredSize));
            card.UpdateLayout();
            var bmp = new RenderTargetBitmap(900, (int)Math.Ceiling(card.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(card);
            int[] pixels = new int[bmp.PixelWidth * bmp.PixelHeight];
            bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
            Check(pixels.Any(p => p != pixels[0]), "Rendu du Labo vide");
        }
        try
        {
            var st = Trial();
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
