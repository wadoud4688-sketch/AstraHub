using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Un succès Steam. <see cref="When"/> est null s'il est verrouillé, ou débloqué sans date connue.</summary>
internal sealed record SteamAchievement(string Name, string Text, bool Hidden, bool Unlocked, DateTime? When, string Icon, string GrayIcon)
{
    /// <summary>Nom interne du succès et texte anglais : les mêmes quelle que soit la langue de Steam.</summary>
    public string Id { get; init; } = "";
    public string English { get; init; } = "";
    /// <summary>Image à montrer : en couleur une fois débloqué, celle du succès verrouillé sinon.</summary>
    public string Shown => Unlocked || GrayIcon.Length == 0 ? Icon : GrayIcon;
}

/// <summary>Un jeu du compte Steam avec les succès déjà débloqués, du plus récent au plus ancien.</summary>
internal sealed record SteamGameAchievements(string AppId, string Name, int Total, List<SteamAchievement> Won)
{
    public int Left => Total - Won.Count;
    public DateTime? Last => Won.Count > 0 ? Won[0].When : null;
}

/// <summary>
/// Succès Steam d'un jeu, lus dans les fichiers que Steam garde sur ce PC (« appcache\stats ») : la liste du jeu et ce que
/// le joueur a débloqué, avec l'heure. Aucun compte ni clé demandés, rien n'est écrit chez Steam. Si Steam n'a pas la liste
/// d'un jeu, il n'y a rien à afficher.
/// </summary>
internal static class SteamAchievements
{
    private const int MaxFile = 32 << 20, MaxDepth = 16;

    /// <summary>Dossier « appcache\stats » imposé par un test.</summary>
    internal static string? FolderOverride;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (DateTime Schema, DateTime User, List<SteamAchievement> List)> Cache = new();

    /// <summary>Succès du jeu, dans l'ordre de Steam ; liste vide si Steam ne l'a pas. À appeler hors du fil d'interface.</summary>
    public static List<SteamAchievement> Read(string steamPath, string appId)
    {
        try
        {
            if (appId.Length is 0 or > 10 || !appId.All(char.IsAsciiDigit)) return [];
            if (Files(steamPath, appId) is not var (schema, user)) return [];
            DateTime schemaAt = schema.LastWriteTimeUtc, userAt = user.LastWriteTimeUtc;
            string key = user.FullName;
            lock (Gate) if (Cache.TryGetValue(key, out var known) && known.Schema == schemaAt && known.User == userAt) return known.List;
            var list = Parse(Bytes(schema), Bytes(user));
            lock (Gate) Cache[key] = (schemaAt, userAt, list);
            return list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("Succès Steam " + appId, ex);
            return [];
        }
    }

    /// <summary>La liste du jeu et le fichier du joueur, ou null s'il en manque un.</summary>
    private static (FileInfo Schema, FileInfo User)? Files(string steamPath, string appId) =>
        AllFiles(steamPath, appId) is { Users: [var user, ..] } files ? (files.Schema, user) : null;   // sans les siens, impossible de dire lesquels sont débloqués

    /// <summary>La liste du jeu et les fichiers de chaque compte de ce PC : celui qui est connecté à Steam, puis ceux qui y ont joué en dernier.</summary>
    private static (FileInfo Schema, List<FileInfo> Users)? AllFiles(string steamPath, string appId)
    {
        string folder = FolderOverride ?? Path.Combine(steamPath, "appcache", "stats");
        if ((FolderOverride == null && steamPath.Length == 0) || !Directory.Exists(folder)) return null;
        var schema = new FileInfo(Path.Combine(folder, $"UserGameStatsSchema_{appId}.bin"));
        if (!schema.Exists) return null;
        string mine = $"UserGameStats_{Account(steamPath)}_{appId}.bin";
        return (schema, new DirectoryInfo(folder).EnumerateFiles($"UserGameStats_*_{appId}.bin")
            .OrderByDescending(f => f.Name.Equals(mine, StringComparison.OrdinalIgnoreCase)).ThenByDescending(f => f.LastWriteTimeUtc).ToList());
    }

    private static readonly Dictionary<string, (string Key, Story? Story)> Stories = new();

    /// <summary>
    /// Progression de l'histoire d'après les succès du jeu, sinon ses succès eux-mêmes ; seule elle est gardée en mémoire, pas la liste.
    /// Le compte connecté d'abord ; s'il n'a rien fait dans ce jeu, celui de ce PC qui y a joué en dernier. À appeler hors du fil d'interface.
    /// </summary>
    internal static Story? StoryOf(string steamPath, string appId)
    {
        try
        {
            if (appId.Length is 0 or > 10 || !appId.All(char.IsAsciiDigit) || AllFiles(steamPath, appId) is not { Users.Count: > 0 } files) return null;
            var (schema, users) = files;
            string key = string.Join('|', users.Select(u => u.FullName + u.LastWriteTimeUtc.Ticks).Prepend(schema.LastWriteTimeUtc.Ticks.ToString()));
            lock (Stories) if (Stories.TryGetValue(appId, out var known) && known.Key == key) return known.Story;
            byte[] list = Bytes(schema);
            Story? best = null;
            foreach (var user in users)
            {
                var steps = Parse(list, Bytes(user)).Select(a => new StoryStep(a.Id, a.English, a.Unlocked, a.Hidden)).ToList();
                var story = StoryRules.Achievements(appId, steps) ?? StoryRules.Trophies(steps);
                best ??= story;
                if (story is { Done: > 0 }) { best = story; break; }
            }
            lock (Stories) Stories[appId] = (key, best);
            return best;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Error("Histoire d'après les succès Steam " + appId, ex);
            return null;
        }
    }

    /// <summary>Compte connecté à Steam sur ce PC, sinon le dernier à l'avoir été ; 0 s'il est inconnu.</summary>
    internal static uint? AccountOverride;
    private static uint Account(string steamPath)
    {
        if (AccountOverride is { } forced) return forced;
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess"))
                if (key?.GetValue("ActiveUser") is int id && id != 0) return unchecked((uint)id);
            string file = Path.Combine(steamPath, "config", "loginusers.vdf");
            if (steamPath.Length == 0 || !File.Exists(file) || Vdf.Parse(File.ReadAllText(file)).Obj("users") is not { } users) return 0;
            foreach (var (steamId, value) in users)
                if (value is Dictionary<string, object> user && user.Str("MostRecent") == "1" && ulong.TryParse(steamId, out ulong full)) return (uint)(full & uint.MaxValue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return 0;
    }

    private static readonly Dictionary<string, (DateTime Schema, DateTime User, SteamGameAchievements? Game)> Hall = new();

    /// <summary>
    /// Tous les jeux du compte connecté où au moins un succès est débloqué. Seuls les fichiers modifiés sont relus ; les succès
    /// restant à gagner ne sont que comptés. À appeler hors du fil d'interface.
    /// </summary>
    public static List<SteamGameAchievements> All(string steamPath)
    {
        var games = new List<SteamGameAchievements>();
        try
        {
            string folder = FolderOverride ?? Path.Combine(steamPath, "appcache", "stats");
            if ((FolderOverride == null && steamPath.Length == 0) || !Directory.Exists(folder)) return games;
            var files = new DirectoryInfo(folder).EnumerateFiles("UserGameStats_*_*.bin").Select(f => (File: f, Parts: Path.GetFileNameWithoutExtension(f.Name).Split('_'))).Where(f => f.Parts.Length == 3).ToList();
            string account = Account(steamPath).ToString();
            if (files.All(f => f.Parts[1] != account)) account = files.OrderByDescending(f => f.File.LastWriteTimeUtc).Select(f => f.Parts[1]).FirstOrDefault() ?? "";
            Dictionary<uint, SteamAppInfo.Entry>? names = null;
            lock (Hall)
                foreach (var (user, parts) in files.Where(f => f.Parts[1] == account))
                {
                    string app = parts[2];
                    var schema = new FileInfo(Path.Combine(folder, $"UserGameStatsSchema_{app}.bin"));
                    if (!schema.Exists || app.Length > 10 || !app.All(char.IsAsciiDigit)) continue;
                    if (!Hall.TryGetValue(user.FullName, out var known) || known.Schema != schema.LastWriteTimeUtc || known.User != user.LastWriteTimeUtc)
                    {
                        known = (schema.LastWriteTimeUtc, user.LastWriteTimeUtc, null);
                        try
                        {
                            var list = Parse(Bytes(schema), Bytes(user));
                            var won = list.Where(a => a.Unlocked).OrderByDescending(a => a.When ?? DateTime.MinValue).ToList();
                            if (won.Count > 0)
                            {
                                names ??= SteamAppInfo.Read(steamPath);
                                string name = names.TryGetValue(uint.Parse(app), out var entry) && entry.Name.Length > 0 ? entry.Name : "Jeu Steam " + app;
                                if (entry == null) known.Schema = default;   // fiche pas encore écrite par Steam : le nom sera redemandé
                                known.Game = new(app, name, list.Count, won);
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Log.Error("Succès Steam " + app, ex); continue; }
                        Hall[user.FullName] = known;
                    }
                    if (known.Game != null) games.Add(known.Game);
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Succès Steam du compte", ex); }
        return games;
    }

    private static byte[] Bytes(FileInfo file)
    {
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaxFile) throw new InvalidDataException("Fichier de succès trop grand.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    internal static List<SteamAchievement> Parse(byte[] schema, byte[] user)
    {
        var list = new List<SteamAchievement>();
        if (Root(schema)?.GetValueOrDefault("stats") is not Dictionary<string, object> stats) return list;
        var mine = Root(user);
        foreach (var (id, value) in stats)
        {
            if (value is not Dictionary<string, object> stat || stat.GetValueOrDefault("bits") is not Dictionary<string, object> bits) continue;
            var state = mine?.GetValueOrDefault(id) as Dictionary<string, object>;
            uint unlocked = state?.GetValueOrDefault("data") is uint d ? d : 0;
            var times = state?.GetValueOrDefault("AchievementTimes") as Dictionary<string, object>;
            foreach (var (bit, item) in bits)
            {
                if (item is not Dictionary<string, object> entry || entry.GetValueOrDefault("display") is not Dictionary<string, object> show || !int.TryParse(bit, out int index) || index is < 0 or > 31) continue;
                uint at = times?.GetValueOrDefault(bit) is uint t ? t : 0;
                bool won = at > 0 || (unlocked >> index & 1) != 0;
                string name = Text(show.GetValueOrDefault("name"));
                if (name.Length == 0) name = entry.GetValueOrDefault("name") as string ?? "";
                list.Add(new(name, Text(show.GetValueOrDefault("desc")), show.GetValueOrDefault("hidden") is "1" or 1u, won,
                    at > 0 ? DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime : null, Image(show.GetValueOrDefault("icon")), Image(show.GetValueOrDefault("icon_gray")))
                    { Id = entry.GetValueOrDefault("name") as string ?? "", English = show.GetValueOrDefault("desc") switch { string s => s, Dictionary<string, object> texts => texts.GetValueOrDefault("english") as string ?? "", _ => "" } });
            }
        }
        return list;
    }

    /// <summary>Texte en français, sinon en anglais, sinon dans la première langue du jeu.</summary>
    private static string Text(object? value) => value switch
    {
        string s => s.Trim(),
        Dictionary<string, object> d => ((d.GetValueOrDefault("french") as string is { Length: > 0 } fr ? fr : d.GetValueOrDefault("english") as string is { Length: > 0 } en ? en
            : d.Where(x => x.Key != "token").Select(x => x.Value).OfType<string>().FirstOrDefault(x => x.Length > 0)) ?? "").Trim(),
        _ => "",
    };

    // Le nom d'image vient d'un fichier : seule la forme exacte de Steam est acceptée, pour l'adresse comme pour le disque.
    private static readonly Regex ImageName = new(@"\A[0-9a-f]{40}\.(jpg|png)\z", RegexOptions.CultureInvariant);
    private static string Image(object? value) => value is string s && ImageName.IsMatch(s) ? s : "";

    // ───────────── Format binaire de Steam (clés et valeurs) ─────────────
    private static Dictionary<string, object>? Root(byte[] data)
    {
        int at = 0;
        return Map(data, ref at, 0).Values.OfType<Dictionary<string, object>>().FirstOrDefault();
    }

    private static Dictionary<string, object> Map(byte[] d, ref int at, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Succès Steam : trop de niveaux.");
        var map = new Dictionary<string, object>();
        while (at < d.Length)
        {
            byte type = d[at++];
            if (type is 8 or 11) return map;
            string key = Key(d, ref at);
            switch (type)
            {
                case 0: map[key] = key is "name" or "desc" ? Texts(d, ref at, depth + 1) : Map(d, ref at, depth + 1); break;
                case 1: map[key] = String(d, ref at); break;
                case 2: map[key] = BitConverter.ToUInt32(Take(d, ref at, 4)); break;
                case 3 or 4 or 6: Take(d, ref at, 4); break;
                case 7 or 10: Take(d, ref at, 8); break;
                default: throw new InvalidDataException("Succès Steam : valeur inconnue " + type + ".");
            }
        }
        // Un groupe se termine toujours par sa marque : sans elle, Steam est en train d'écrire le fichier.
        if (depth > 0) throw new InvalidDataException("Succès Steam : fichier coupé.");
        return map;
    }

    private static ReadOnlySpan<byte> Take(byte[] d, ref int at, int count)
    {
        if (d.Length - at < count) throw new InvalidDataException("Succès Steam : fichier coupé.");
        at += count;
        return d.AsSpan(at - count, count);
    }

    private static ReadOnlySpan<byte> Raw(byte[] d, ref int at)
    {
        int length = d.AsSpan(at).IndexOf((byte)0);
        if (length < 0) throw new InvalidDataException("Succès Steam : fichier coupé.");
        at += length + 1;
        return d.AsSpan(at - length - 1, length);
    }

    private static string String(byte[] d, ref int at) => Encoding.UTF8.GetString(Raw(d, ref at));

    /// <summary>Les mêmes noms reviennent pour chaque succès : gardés une seule fois.</summary>
    private static string Key(byte[] d, ref int at)
    {
        var raw = Raw(d, ref at);
        foreach (string known in Keys)
            if (raw.Length == known.Length && Ascii.Equals(raw, known)) return known;
        return Encoding.UTF8.GetString(raw);
    }
    private static readonly string[] Keys = ["name", "display", "desc", "hidden", "icon", "icon_gray", "bit", "english", "french", "bits", "type", "data", "AchievementTimes"];

    /// <summary>
    /// Textes d'un succès dans une trentaine de langues : seuls le français, l'anglais et la première autre langue sont gardés.
    /// Tout garder créait plus de trente Mo d'objets jetés aussitôt, à chaque ouverture d'AstraHub.
    /// </summary>
    private static Dictionary<string, object> Texts(byte[] d, ref int at, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Succès Steam : trop de niveaux.");
        var map = new Dictionary<string, object>(3);
        bool other = false;
        while (at < d.Length)
        {
            byte type = d[at++];
            if (type is 8 or 11) return map;
            var key = Raw(d, ref at);
            switch (type)
            {
                case 0: Map(d, ref at, depth + 1); break;
                case 1:
                    var text = Raw(d, ref at);
                    if (key.SequenceEqual("french"u8)) map["french"] = Encoding.UTF8.GetString(text);
                    else if (key.SequenceEqual("english"u8)) map["english"] = Encoding.UTF8.GetString(text);
                    else if (!other && text.Length > 0 && !key.SequenceEqual("token"u8)) { other = true; map["autre"] = Encoding.UTF8.GetString(text); }
                    break;
                case 2 or 3 or 4 or 6: Take(d, ref at, 4); break;
                case 7 or 10: Take(d, ref at, 8); break;
                default: throw new InvalidDataException("Succès Steam : valeur inconnue " + type + ".");
            }
        }
        throw new InvalidDataException("Succès Steam : fichier coupé.");
    }

    // ───────────── Rapprochement avec le journal ─────────────
    /// <summary>Succès débloqués pendant une partie, le plus récent d'abord (deux minutes de marge : Steam et le journal ont leur propre horloge).</summary>
    public static List<SteamAchievement> During(IEnumerable<SteamAchievement> all, DateTime start, double minutes) =>
        all.Where(a => a.When is DateTime w && w >= start.AddMinutes(-2) && w <= start.AddMinutes(minutes + 2)).OrderByDescending(a => a.When).ToList();

    /// <summary>Succès débloqués entre deux dates, par jeu (numéro Steam). Seuls les jeux dont le fichier a changé depuis sont relus.</summary>
    public static List<(string AppId, int Count)> Between(string steamPath, DateTime from, DateTime to)
    {
        var found = new List<(string AppId, int Count)>();
        try
        {
            string folder = FolderOverride ?? Path.Combine(steamPath, "appcache", "stats");
            if ((FolderOverride == null && steamPath.Length == 0) || !Directory.Exists(folder)) return found;
            var ids = new DirectoryInfo(folder).EnumerateFiles("UserGameStats_*_*.bin").Where(f => f.LastWriteTime >= from)
                .Select(f => Path.GetFileNameWithoutExtension(f.Name)).Select(n => n[(n.LastIndexOf('_') + 1)..]).Distinct().ToList();
            foreach (string id in ids)
                if (Read(steamPath, id).Count(a => a.When is DateTime w && w >= from && w < to) is > 0 and int n) found.Add((id, n));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Succès Steam du mois", ex); }
        return found.OrderByDescending(x => x.Count).ToList();
    }

    // ───────────── Images ─────────────
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly SemaphoreSlim Lanes = new(6);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task<string?>> Pending = new();

    /// <summary>Image d'un succès : déjà sur ce PC, sinon prise sur le serveur d'images de Steam si les jaquettes ont le droit d'être téléchargées. Seuls le numéro du jeu et le nom de l'image sont envoyés.</summary>
    public static async Task<string?> IconAsync(string appId, string name)
    {
        if (!ImageName.IsMatch(name) || appId.Length is 0 or > 10 || !appId.All(char.IsAsciiDigit)) return null;
        string folder = Path.Combine(AppPaths.Covers, "succes", appId), file = Path.Combine(folder, name);
        if (File.Exists(file)) return file;
        if (!App.Settings.DownloadCovers) return null;
        // Plusieurs cases peuvent vouloir la même image au même moment : une seule demande.
        try { return await Pending.GetOrAdd(file, _ => FetchAsync(appId, name, folder, file)); }
        finally { Pending.TryRemove(file, out _); }
    }

    private static async Task<string?> FetchAsync(string appId, string name, string folder, string file)
    {
        await Lanes.WaitAsync();
        try
        {
            if (File.Exists(file)) return file;
            using var resp = await Http.GetAsync($"https://cdn.cloudflare.steamstatic.com/steamcommunity/public/images/apps/{appId}/{name}", HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength is > 1 << 20) return null;
            await using var stream = await resp.Content.ReadAsStreamAsync();
            var data = new MemoryStream();
            var buffer = new byte[16384];
            for (int n; (n = await stream.ReadAsync(buffer)) > 0;) { data.Write(buffer, 0, n); if (data.Length > 1 << 20) return null; }
            var head = data.GetBuffer().AsSpan(0, (int)Math.Min(4, data.Length));
            if (!head.StartsWith<byte>([0xFF, 0xD8, 0xFF]) && !head.StartsWith<byte>([0x89, 0x50, 0x4E, 0x47])) return null;   // ni JPEG ni PNG
            Directory.CreateDirectory(folder);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(temp, data.ToArray());
            File.Move(temp, file, true);
            return file;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { return null; }   // hors ligne : la case reste sans image
        finally { Lanes.Release(); }
    }
}
