using System;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media.Imaging;
using AstraHub.Controls;
using AstraHub.Services;

/// <summary>Progression de l'histoire : lecture des fichiers (inventés, dans un dossier temporaire) et barre dessinée.</summary>
internal static class StoryChecks
{
    internal static void Verify()
    {
        string root = Path.Combine(Path.GetTempPath(), "astrahub-histoire-" + Environment.ProcessId);
        try
        {
            Saves(Path.Combine(root, "cyberpunk"));
            Bar();
        }
        finally
        {
            StoryReader.CyberOverride = null;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        Console.WriteLine("Progression de l'histoire vérifiée");
    }

    private static void Must(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    private static void Saves(string folder)
    {
        StoryReader.CyberOverride = folder;
        Must(StoryReader.Of("", "1091500", "") == null, "Aucune sauvegarde : aucune barre.");
        string Save(string name, string finished, string at)
        {
            string file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, name)).FullName, "metadata.9.json");
            File.WriteAllText(file, "{\"Data\":{\"metadata\":{\"playthroughID\":\"a\",\"finishedQuests\":\"" + finished + "\",\"timestampString\":\"" + at + "\"}}}");
            return file;
        }
        Directory.CreateDirectory(Path.Combine(folder, "vide"));
        string auto = Save("AutoSave-0", "q000 q001", "10:00:00, 1.12.2026");
        Save("QuickSave-0", "q000 q001 q003 ma_wat_lch_14", "11:00:00, 1.12.2026");
        Must(StoryReader.Of("", "1091500", "") is { Done: 3, Total: 14, FromSaves: true }, "Missions finies mal comptées.");
        Must(StoryReader.Of("", "", @"D:\Jeux\bin\x64\Cyberpunk2077.exe") is { Done: 3 }, "Cyberpunk hors de Steam non reconnu.");
        Must(StoryReader.Of("", "", @"D:\Jeux\autre.exe") == null, "Un jeu sans source ne doit pas avoir de barre.");

        // Une sauvegarde réécrite est relue ; une sauvegarde que le jeu est en train d'écrire garde sa dernière lecture.
        Save("AutoSave-0", "q000 q001 q003 q004 q005", "12:00:00, 1.12.2026");
        File.SetLastWriteTimeUtc(auto, DateTime.UtcNow.AddMinutes(1));
        Must(StoryReader.Of("", "1091500", "") is { Done: 5 }, "Sauvegarde réécrite non relue.");
        Save("AutoSave-0", "q000 q001 q003 q004 q005 q101", "13:00:00, 1.12.2026");
        File.SetLastWriteTimeUtc(auto, DateTime.UtcNow.AddMinutes(2));
        using (new FileStream(auto, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Must(StoryReader.Of("", "1091500", "") is { Done: 5 }, "Sauvegarde occupée mal gérée.");
        Must(StoryReader.Of("", "1091500", "") is { Done: 6 }, "Sauvegarde libérée non relue.");
    }

    private static void Bar()
    {
        var bar = new StoryBar { Width = 140, Height = 3 };
        Must(bar.Visibility == Visibility.Collapsed, "Barre visible sans progression.");
        bar.Story = new Story(0, 6, "acte");
        Must(bar.Visibility == Visibility.Collapsed, "Barre vide affichée sous une pochette.");
        bar.Story = new Story(7, 14);
        Must(bar.Visibility == Visibility.Visible && UIElementAutomationPeer.CreatePeerForElement(bar).GetName() == "Histoire : 50 %", "Barre cachée, ou sans nom pour un lecteur d'écran.");
        bar.Track = System.Windows.Media.Brushes.Blue; bar.Fill = System.Windows.Media.Brushes.Red;
        Must(Color(bar, 35) == 'R' && Color(bar, 105) == 'B', "Longueur de la barre fausse.");
        var page = new StoryBar { Always = true, Story = new Story(0, 6, "acte") };
        Must(page.Visibility == Visibility.Visible, "La fiche doit montrer la barre dès 0 %.");
        bar.Story = null;
        Must(bar.Visibility == Visibility.Collapsed, "La barre doit disparaître avec sa progression.");
    }

    private static char Color(FrameworkElement e, int x)
    {
        e.InvalidateVisual();
        e.Measure(new Size(140, 3)); e.Arrange(new Rect(0, 0, 140, 3)); e.UpdateLayout();
        var image = new RenderTargetBitmap(140, 3, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(e);
        var pixel = new byte[4];
        image.CopyPixels(new Int32Rect(x, 1, 1, 1), pixel, 4, 0);
        return pixel[2] > 200 ? 'R' : pixel[0] > 200 ? 'B' : '?';
    }
}
