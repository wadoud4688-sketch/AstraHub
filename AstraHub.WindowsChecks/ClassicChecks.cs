using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

/// <summary>Accueil, fiche et bilan du mois en plein écran ; jeux installés et désinstallés. Aucun fichier de l'utilisateur n'est lu ni écrit.</summary>
internal static class ClassicChecks
{
    private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    internal static void Verify()
    {
        string root = Path.Combine(Path.GetTempPath(), "astrahub-classique-" + Environment.ProcessId);
        Directory.CreateDirectory(root);
        try
        {
            Achievements(Path.Combine(root, "stats"));
            Month();
            Installs(root);
        }
        finally
        {
            SteamAchievements.FolderOverride = null;
            SteamAchievements.AccountOverride = null;
            Directory.Delete(root, true);
        }
        Console.WriteLine("Succès Steam, bilan du mois et jeux désinstallés vérifiés");
    }

    // ───────────── Succès Steam : fichiers au format binaire de Steam, entièrement inventés ─────────────
    private static byte[] Map(string key, params byte[][] inside) => [0, .. Encoding.UTF8.GetBytes(key), 0, .. inside.SelectMany(b => b), 8];
    private static byte[] Str(string key, string value) => [1, .. Encoding.UTF8.GetBytes(key), 0, .. Encoding.UTF8.GetBytes(value), 0];
    private static byte[] Int(string key, uint value) => [2, .. Encoding.UTF8.GetBytes(key), 0, .. BitConverter.GetBytes(value)];
    private static uint Unix(DateTime local) => (uint)new DateTimeOffset(local).ToUnixTimeSeconds();
    private static readonly string Icon = new string('a', 40) + ".jpg";

    internal static byte[] Schema() => [.. Map("42", Map("stats", Map("1", Map("bits",
        Map("0", Str("name", "A"), Map("display", Map("name", Str("english", "First"), Str("french", "Premier")), Map("desc", Str("english", "Go")), Str("hidden", "0"), Str("icon", Icon), Str("icon_gray", "../../x.jpg"))),
        Map("1", Str("name", "B"), Map("display", Map("name", Str("english", "Second")), Str("hidden", "1"))),
        Map("2", Str("name", "C"), Map("display", Map("name", Str("english", "Third")))))))), 8];

    internal static byte[] User(uint bits, params (string Bit, DateTime When)[] times) =>
        [.. Map("cache", Map("1", Int("data", bits), Map("AchievementTimes", times.Select(t => Int(t.Bit, Unix(t.When))).ToArray()))), 8];

    private static void Achievements(string folder)
    {
        Directory.CreateDirectory(folder);
        var evening = new DateTime(2026, 12, 5, 21, 0, 0);
        File.WriteAllBytes(Path.Combine(folder, "UserGameStatsSchema_42.bin"), Schema());
        File.WriteAllBytes(Path.Combine(folder, "UserGameStats_7_42.bin"), User(0b011, ("0", evening), ("1", evening.AddDays(-20))));
        File.WriteAllBytes(Path.Combine(folder, "UserGameStats_8_42.bin"), User(0b100, ("2", evening)));
        File.SetLastWriteTime(Path.Combine(folder, "UserGameStats_7_42.bin"), evening.AddDays(1));
        File.SetLastWriteTime(Path.Combine(folder, "UserGameStats_8_42.bin"), evening.AddDays(2));
        SteamAchievements.FolderOverride = folder;

        SteamAchievements.AccountOverride = 7;
        var mine = SteamAchievements.Read("", "42");
        Must(mine.Count == 3 && mine.Count(a => a.Unlocked) == 2 && mine[0] is { Name: "Premier", Unlocked: true, Hidden: false } first && first.When == evening &&
            first.Icon == Icon && first.GrayIcon.Length == 0 && mine[1].Hidden, "Succès Steam du compte connecté mal lus.");
        Must(SteamAchievements.During(mine, evening.AddMinutes(-30), 45).Single().Name == "Premier" && SteamAchievements.During(mine, evening.AddMinutes(5), 45).Count == 0,
            "Succès rattachés à la mauvaise partie.");
        Must(SteamAchievements.Between("", new DateTime(2026, 12, 1), new DateTime(2027, 1, 1)) is [("42", 1)], "Succès du mois mal comptés.");
        SteamAchievements.AccountOverride = 0;   // aucun compte connu : le dernier qui a joué
        Must(SteamAchievements.Read("", "42").Single(a => a.Unlocked).Name == "Third", "Succès du dernier compte mal lus.");

        // Fichier coupé pendant que Steam l'écrit, jeu inconnu ou numéro fantaisiste : liste vide, jamais d'erreur.
        SteamAchievements.AccountOverride = 7;
        File.WriteAllBytes(Path.Combine(folder, "UserGameStats_7_42.bin"), User(1, ("0", evening))[..20]);
        Must(SteamAchievements.Read("", "42").Count == 0 && SteamAchievements.Read("", "43").Count == 0 && SteamAchievements.Read("", @"..\42").Count == 0, "Fichier de succès abîmé mal géré.");
    }

    // ───────────── Bilan du mois ─────────────
    internal static MonthSummary Sample() => MonthSummary.Of(
    [
        new() { Key = "pc:a", Name = "Alpha", Start = new(2026, 11, 30, 20, 0, 0), Minutes = 60 },
        new() { Key = "pc:a", Name = "Alpha", Start = new(2026, 12, 3, 23, 30, 0), Minutes = 90, Wh = 100 },
        new() { Key = "pc:b", Name = "Beta", Start = new(2026, 12, 5, 18, 0, 0), Minutes = 45 },
        new() { Key = "pc:a", Name = "Alpha", Start = new(2026, 12, 5, 20, 0, 0), Minutes = 30, Wh = 50 },
    ], new DateTime(2026, 12, 1), new DateTime(2026, 12, 6))!;

    private static void Month()
    {
        var month = Sample();
        Must(month.Parties == 3 && month.Games == 2 && Math.Abs(month.Minutes - 165) < 0.01 && month.Days.Count == 6 && month.Wh == 150, "Chiffres du mois incorrects.");
        // Une partie qui passe minuit compte pour ses deux jours.
        Must(Math.Abs(month.Days[2].Minutes - 30) < 0.01 && Math.Abs(month.Days[3].Minutes - 60) < 0.01 && month.Best.Day == new DateTime(2026, 12, 5), "Jours du mois incorrects.");
        Must(month.Top[0] is { Name: "Alpha", Parties: 2 } && month.Longest.Minutes == 90, "Jeu du mois incorrect.");
        Must(MonthSummary.Of([], new DateTime(2026, 12, 1), new DateTime(2026, 12, 6)) == null, "Un mois sans partie n'a pas de bilan.");
    }

    // ───────────── Jeux installés et désinstallés ─────────────
    private static void Installs(string root)
    {
        string games = Path.Combine(root, "Jeux"), here = Path.Combine(games, "Present"), apps = Path.Combine(root, "Steam", "steamapps");
        Directory.CreateDirectory(here);
        Directory.CreateDirectory(Path.Combine(apps, "common", "Jeu"));
        void Manifest(int flags) => File.WriteAllText(Path.Combine(apps, "appmanifest_9.acf"),
            $"\"AppState\" {{ \"appid\" \"9\" \"name\" \"Jeu\" \"StateFlags\" \"{flags}\" \"installdir\" \"Jeu\" }}");
        Manifest(1026);
        Must(SteamScanner.Scan(Path.Combine(root, "Steam")).Count == 0, "Un premier téléchargement en cours n'est pas un jeu installé.");
        Manifest(6);
        Must(SteamScanner.Scan(Path.Combine(root, "Steam")).Count == 1, "Un jeu en attente de mise à jour reste installé.");

        // Lettre de lecteur libre : disque débranché.
        char free = Enumerable.Range('D', 23).Select(c => (char)c).Reverse().First(c => !Directory.Exists(c + @":\"));
        string away = free + @":\Jeux";
        Game Make(string id, GameSource source, string dir) => new() { Id = id, Name = id, Source = source, InstallDir = dir, ExePath = Path.Combine(dir, "jeu.exe") };
        Game[] known =
        [
            Make("present", GameSource.Dossier, here),
            Make("retire", GameSource.Dossier, Path.Combine(games, "Retire")),
            Make("debranche", GameSource.Dossier, Path.Combine(away, "Loin")),
            Make("oublie", GameSource.Dossier, free + @":\Autre\Loin"),
            Make("main-dossier", GameSource.Manuel, here),
            Make("main-disparu", GameSource.Manuel, Path.Combine(root, "Disparu")),
            Make("main-debranche", GameSource.Manuel, Path.Combine(away, "Main")),
        ];
        var from = new LibraryService.Sources(false, "", false, [games, away]);
        var gone = LibraryService.Uninstalled(known, [known[0]], from, false).Select(g => g.Id).Order().ToArray();
        Must(gone.SequenceEqual(["main-disparu", "oublie", "retire"]), "Jeux désinstallés mal reconnus : " + string.Join(", ", gone));

        Must(InstallWatcher.Message(new([], [])) == null &&
            InstallWatcher.Message(new([], [known[1]])) == "retire désinstallé, retiré de la bibliothèque." &&
            InstallWatcher.Message(new(known[..3], [])) == "present, retire et 1 autre ajoutés à la bibliothèque.", "Annonce des jeux incorrecte.");
    }
}
