using System;
using System.IO;
using System.Linq;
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
            SetAside(Path.Combine(root, "vide"), Path.Combine(root, "steam"));
            Accounts(Path.Combine(root, "stats"));
            Bar();
        }
        finally
        {
            StoryReader.CyberOverride = null;
            StoryReader.SoloOverride = null;
            SteamAchievements.FolderOverride = null;
            SteamAchievements.AccountOverride = null;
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

    /// <summary>Steam a changé de compte : il a mis les parties de côté, et le dossier de Windows est vide.</summary>
    private static void SetAside(string normal, string steam)
    {
        StoryReader.CyberOverride = normal;
        string Account(string id) => Path.Combine(steam, "userdata", id, "1091500", "ac", "WinSavedGames", "CD Projekt Red", "Cyberpunk 2077");
        void Save(string folder, string finished, string at)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "metadata.9.json"), "{\"Data\":{\"metadata\":{\"playthroughID\":\"" + finished.Length + "\",\"finishedQuests\":\"" + finished + "\",\"timestampString\":\"" + at + "\"}}}");
        }
        Directory.CreateDirectory(Path.Combine(normal, "QuickSave-0"));
        Directory.CreateDirectory(Path.Combine(steam, "userdata", "9", "1091500", "remote"));
        Must(StoryReader.Of(steam, "1091500", "") == null, "Aucune sauvegarde nulle part : aucune barre.");
        Save(Path.Combine(Account("7"), "QuickSave-1"), "q000 q001 q003 q004", "10:00:00, 1.12.2026");
        Save(Path.Combine(Account("8"), "AutoSave-1"), "q000", "10:00:00, 1.11.2026");
        Must(StoryReader.Of(steam, "1091500", "") is { Done: 4, FromSaves: true }, "Sauvegardes mises de côté par Steam non lues.");
        Save(Path.Combine(normal, "QuickSave-0"), "q000 q001", "10:00:00, 2.12.2026");
        Must(StoryReader.Of(steam, "1091500", "") is { Done: 2 }, "La partie sauvegardée en dernier doit gagner.");
    }

    /// <summary>Le compte connecté n'a rien fait dans ce jeu : la partie d'un autre compte de ce PC compte.</summary>
    private static void Accounts(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "UserGameStatsSchema_42.bin"), ClassicChecks.Schema());
        void User(int account, uint bits, int day)
        {
            string file = Path.Combine(folder, $"UserGameStats_{account}_42.bin");
            File.WriteAllBytes(file, ClassicChecks.User(bits));
            File.SetLastWriteTime(file, new DateTime(2026, 12, day));
        }
        (SteamAchievements.FolderOverride, SteamAchievements.AccountOverride, StoryReader.SoloOverride) = (folder, 7, _ => true);
        User(7, 0, 9);
        User(8, 0b011, 5);
        User(9, 0b001, 2);
        Must(StoryReader.Of("", "42", "") is { Trophies: true, Done: 2, Total: 3 }, "Succès de l'autre compte non repris.");
        User(7, 0b100, 10);
        Must(StoryReader.Of("", "42", "") is { Trophies: true, Done: 1 }, "Le compte connecté passe d'abord dès qu'il a un succès.");
        User(7, 0, 11); User(8, 0, 11); User(9, 0, 11);
        Must(StoryReader.Of("", "42", "") is { Shown: false } && StoryReader.Of("", "42", "", played: true) is { Shown: true, Short: "0/3" }, "Barre vide d'un jeu jamais joué, ou absente d'un jeu joué.");
        StoryReader.SoloOverride = _ => false;
        Must(StoryReader.Of("", "42", "", played: true) == null, "Un jeu en ligne ne doit pas montrer ses succès à la place d'une histoire.");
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
        bar.Story = new Story(5, 21, "succès", Trophies: true);
        Must(bar.Visibility == Visibility.Visible && UIElementAutomationPeer.CreatePeerForElement(bar).GetName() == "5 succès sur 21", "Barre des succès mal annoncée.");
        bar.Story = null;
        Must(bar.Visibility == Visibility.Collapsed, "La barre doit disparaître avec sa progression.");

        static string Words(StoryLabel label) => string.Concat(label.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text));
        var label = new StoryLabel { Story = new Story(5, 21, "succès", Trophies: true) };
        Must(label.Visibility == Visibility.Visible && Words(label) == "\uE735 5/21", "Succès mal écrits sous la pochette.");
        label.Story = new Story(7, 14);
        Must(Words(label) == "50\u00A0%", "Histoire mal écrite sous la pochette.");
        label.Story = null;
        Must(label.Visibility == Visibility.Collapsed, "Texte resté sans progression.");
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
