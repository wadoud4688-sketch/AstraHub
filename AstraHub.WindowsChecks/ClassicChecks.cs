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
            SteamNames(Path.Combine(root, "Fiches"));
            Performance();
        }
        finally
        {
            SteamAchievements.FolderOverride = null;
            SteamAchievements.AccountOverride = null;
            Directory.Delete(root, true);
        }
        Console.WriteLine("Succès Steam, fiches des jeux, bilan du mois, performances et jeux désinstallés vérifiés");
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

    // ───────────── Fiches des jeux : le dossier de Steam (256 fichiers) et l'ancien fichier unique ─────────────
    private static readonly string[] Keys = ["appinfo", "common", "name", "type", "category", "category_2", "parent", "store_tags", "0", "1"];
    private static byte[] Key(byte type, string key) => [type, .. BitConverter.GetBytes(Array.IndexOf(Keys, key))];
    private static byte[] Text(string key, string value) => [.. Key(1, key), .. Encoding.UTF8.GetBytes(value), 0];
    private static byte[] Section(string key, params byte[][] inside) => [.. Key(0, key), .. inside.SelectMany(b => b), 8];
    private static byte[] Sheet(string name, string type, params int[] tags) =>
        [.. Section("appinfo", Section("common", Text("name", name), Text("type", type), Section("category", [.. Key(2, "category_2"), 1, 0, 0, 0]),
            Section("store_tags", tags.Select((t, i) => (byte[])[.. Key(2, i.ToString()), .. BitConverter.GetBytes(t)]).ToArray()))), 8];
    private static byte[] Table() => Keys.SelectMany(k => Encoding.UTF8.GetBytes(k).Append((byte)0)).ToArray();

    /// <summary>Un fichier du dossier. L'index d'une fiche peut porter quelques octets de plus que d'habitude, comme chez Steam.</summary>
    private static byte[] Part(params (uint Id, string Name, string Type, int Extra)[] apps) => Part([], apps);
    private static byte[] Part(int[] tags, params (uint Id, string Name, string Type, int Extra)[] apps)
    {
        var index = new List<byte>();
        var data = new List<byte>();
        foreach (var (id, name, type, extra) in apps)
        {
            byte[] sheet = [.. new byte[20], .. Sheet(name, type, tags)];
            foreach (uint v in new[] { id, (uint)data.Count, (uint)sheet.Length, (uint)(64 + extra) }) index.AddRange(BitConverter.GetBytes(v));
            index.AddRange(new byte[64 + extra]);
            data.AddRange(sheet);
        }
        byte[] table = Table();
        uint[] head = [0x0756442A, 1, 0, 256, (uint)apps.Length, (uint)index.Count, (uint)Keys.Length, (uint)table.Length, (uint)data.Count, 0, 0];
        return [.. head.SelectMany(BitConverter.GetBytes), .. index, .. table, .. data];
    }

    private static byte[] Single(uint id, string name)
    {
        byte[] sheet = Sheet(name, "Game"), entry = [.. BitConverter.GetBytes(id), .. BitConverter.GetBytes(60 + sheet.Length), .. new byte[60], .. sheet, 0, 0, 0, 0];
        return [.. BitConverter.GetBytes(0x07564429u), 1, 0, 0, 0, .. BitConverter.GetBytes(16L + entry.Length), .. entry, .. BitConverter.GetBytes(Keys.Length), .. Table()];
    }

    private static void SteamNames(string steam)
    {
        string cache = Path.Combine(steam, "appcache"), folder = Path.Combine(cache, "appinfo"), stats = Path.Combine(cache, "stats");
        Directory.CreateDirectory(cache);
        Must(SteamAppInfo.Read(steam).Count == 0, "Sans fiche, aucun jeu.");
        File.WriteAllBytes(Path.Combine(cache, "appinfo.vdf"), Single(42, "Ancien nom"));
        Must(SteamAppInfo.Read(steam) is { Count: 1 } old && old[42].Name == "Ancien nom", "Ancien fichier de Steam mal lu.");

        Directory.CreateDirectory(folder);
        byte[] second = Part((7, "Outil", "Tool", 0));
        File.WriteAllBytes(Path.Combine(folder, "appinfo_00.vdf"), Part((42, "Garry’s Mod", "game", 4), (43, "Deuxième", "Game", 0)));
        File.WriteAllBytes(Path.Combine(folder, "appinfo_01.vdf"), Part());
        File.WriteAllBytes(Path.Combine(folder, "appinfo_02.vdf"), second[..^9]);   // Steam est en train de l'écrire
        var read = SteamAppInfo.Read(steam);
        Must(read.Count == 2 && read[42] is { Name: "Garry’s Mod", Type: "game", Parent: false } mod && mod.Categories.SetEquals([2]) && read[43].Name == "Deuxième", "Dossier de fiches mal lu.");
        File.WriteAllBytes(Path.Combine(folder, "appinfo_02.vdf"), second);
        Must(SteamAppInfo.Read(steam) is { Count: 3 } all && all[7].Type == "tool", "Un fichier complété doit être relu.");
        Must(!read[42].Shooter, "Jeu sans étiquette pris pour un jeu de tir.");
        foreach (var (tags, shooter) in new (int[], bool)[] { ([1663], true), ([19, 1663], true), ([3814], false), ([3814, 1775], true), ([1775, 3878], false), ([176981, 5055], true) })
        {
            File.WriteAllBytes(Path.Combine(folder, "appinfo_03.vdf"), Part(tags, (50, "Essai", "game", 0)));
            File.SetLastWriteTimeUtc(Path.Combine(folder, "appinfo_03.vdf"), DateTime.UtcNow.AddMinutes(tags.Sum()));
            Must(SteamAppInfo.Read(steam)[50].Shooter == shooter, "Étiquettes de Steam mal lues : " + string.Join(", ", tags));
        }

        // Salle des succès : le bon compte, les vrais noms, les jeux sans succès débloqué laissés de côté.
        Directory.CreateDirectory(stats);
        var evening = new DateTime(2026, 12, 5, 21, 0, 0);
        void Game(int app, uint bits, params (string, DateTime)[] times)
        {
            File.WriteAllBytes(Path.Combine(stats, $"UserGameStatsSchema_{app}.bin"), Schema());
            File.WriteAllBytes(Path.Combine(stats, $"UserGameStats_7_{app}.bin"), User(bits, times));
        }
        Game(42, 0b011, ("0", evening), ("1", evening.AddDays(-20)));
        Game(43, 0);
        Game(99, 0b100, ("2", evening));
        File.WriteAllBytes(Path.Combine(stats, "UserGameStats_8_42.bin"), User(0b100, ("2", evening)));
        SteamAchievements.FolderOverride = null;
        SteamAchievements.AccountOverride = 7;
        var hall = SteamAchievements.All(steam).OrderBy(g => g.AppId).ToList();
        Must(hall.Count == 2 && hall[0] is { AppId: "42", Name: "Garry’s Mod", Total: 3, Left: 1 } game && game.Last == evening && hall[1].Name == "Jeu Steam 99", "Salle des succès incorrecte.");
        File.WriteAllBytes(Path.Combine(folder, "appinfo_01.vdf"), Part((99, "Arrivé après", "Game", 0)));
        Must(SteamAchievements.All(steam).Single(g => g.AppId == "99").Name == "Arrivé après", "Le nom d'un jeu doit être redemandé tant que Steam ne l'a pas écrit.");
    }

    // ───────────── Mes performances ─────────────
    internal static List<PlaySession> Sessions()
    {
        PlaySession Party(int day, double fps, double minutes, string? generated, bool changed = false) => new()
        {
            Key = "pc:a", Name = "Alpha", Start = new DateTime(2026, 12, day, 20, 0, 0), Minutes = minutes,
            Perf = new PerfReport { Fps = fps, Low1 = fps * .7, LatencyMs = 1000 / fps, Minutes = minutes, FrameGenOn = generated, SettingsChanged = changed, Stutters = day, GpuTempMax = 50 + day,
                FtAvg = Enumerable.Range(0, 60).Select(i => (float)(1000 / fps * (1 + .1 * Math.Sin(i)))).ToArray() },
        };
        return [Party(1, 60, 30, ""), Party(2, 70, 10, ""), Party(3, 140, 20, "FSR 4 x2"), Party(4, 100, 60, "FSR 4 x2"), Party(5, 200, 20, "FSR 4 x2")];
    }

    private static void Performance()
    {
        var all = Sessions();
        var (now, before) = PerformanceView.Setups(all);
        Must(now.Count == 3 && before.Count == 2 && PerformanceView.Change(all[1].Perf!, all[2].Perf!) == "Génération d'images activée" && PerformanceView.Change(all[2].Perf!, all[3].Perf!) == null,
            "Changement de réglages mal repéré.");
        // Moyenne selon la durée : 20 min à 140, 60 min à 100, 20 min à 200.
        Must(Math.Abs(PerformanceView.Mean(now, p => p.Fps)!.Value - 128) < .01 && PerformanceView.Mean(now, _ => null) == null, "Moyenne des parties incorrecte.");
        all[3].Perf!.SettingsChanged = true;   // réglages changés pendant la partie : on ne remonte pas au-delà
        Must(PerformanceView.Setups(all).Now.Count == 2 && PerformanceView.Setups([]) is { Now.Count: 0, Before.Count: 0 }, "Réglages changés en jeu mal pris en compte.");
        Must(SessionPage.Stutters(new() { Minutes = 10 }) == "Aucune saccade" && SessionPage.Stutters(new() { Minutes = 10, Stutters = 1 }) == "1 saccade" &&
            SessionPage.Stutters(new() { Minutes = 10, Stutters = 20 }) == "20 saccades, soit 2 par minute" &&
            SessionPage.Stutters(new() { Minutes = 10, Stutters = 20, StutterCauses = new() { ["gpu|vram"] = 12 } }) == "20 saccades, la plupart quand la carte graphique était à fond", "Phrase des saccades incorrecte.");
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
