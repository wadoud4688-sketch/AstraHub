using System.IO;
using System.Net.Http;
using System.Text;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Jeu désinstallé dont AstraHub se souvient : retiré de la bibliothèque par une analyse, avec son temps de jeu.</summary>
public sealed class PastGame
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public GameSource Source { get; set; }
    public string SteamAppId { get; set; } = "";
    public string Folder { get; set; } = "";
    public string Cover { get; set; } = "";
    public bool CoverIsIcon { get; set; }
    public double Minutes { get; set; }
    public DateTime LastPlayed { get; set; }
    public DateTime Removed { get; set; }
}

public sealed class UnfinishedData
{
    public List<PastGame> Past { get; set; } = new();
    /// <summary>Jeux marqués « Fini » par l'utilisateur.</summary>
    public List<string> Finished { get; set; } = new();
    /// <summary>Jeux à ne plus rappeler (multijoueur sans fin, essai abandonné…).</summary>
    public List<string> Hidden { get; set; } = new();
}

/// <summary>Un jeu de la section « À finir ». Mark : vide (à finir), « fini » ou « retiré ».</summary>
public sealed record Unfinished(string Key, string Name, string Cover, bool CoverIsIcon, double Minutes, DateTime? Last, string SteamAppId, string Where, string Mark);

/// <summary>
/// « À finir » : jeux joués puis désinstallés, sans marque « Fini ». Deux sources réelles, lues seulement :
/// les jeux qu'une analyse de la bibliothèque retire (AstraHub les retient à ce moment, avec leur temps de jeu) et
/// l'historique de Steam (temps de jeu de localconfig.vdf, nom et catégories du cache appinfo.vdf). Côté Steam, seuls
/// les jeux solo sans JcJ ni MMO, joués au moins une heure, sont proposés : un jeu multijoueur sans fin n'a pas à « être fini ».
/// AstraHub ne peut pas savoir qu'un jeu est terminé : c'est l'utilisateur qui le marque.
/// </summary>
public static class UnfinishedGames
{
    /// <summary>Temps minimal d'un jeu Steam pour qu'il soit proposé (un essai de quelques minutes n'est pas un jeu commencé).</summary>
    public const double SteamMinMinutes = 60;
    /// <summary>Pareil pour un jeu d'un dossier ou d'un autre lanceur : essayé moins de dix minutes puis désinstallé, il n'est pas « à finir ».</summary>
    public const double MinMinutes = 10;
    private static readonly HashSet<int> Endless = new() { 20, 36, 37, 47, 49 };   // MMO, JcJ en ligne, JcJ écran partagé, JcJ en réseau local, JcJ
    /// <summary>Applications Steam à part qui ne sont pas un jeu à finir : serveur de test, version d'essai, mode multijoueur séparé.</summary>
    private static readonly System.Text.RegularExpressions.Regex NotAStory = new(@"test server|public test|playtest|dedicated server|benchmark|\s-\s*multiplayer$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static string? FileOverride { get; set; }
    private static string DataFile => FileOverride ?? Path.Combine(AppPaths.Root, "jeux_a_finir.json");
    private static readonly object Gate = new();
    private static UnfinishedData? _data;

    public static event Action? Changed;

    private static UnfinishedData Data
    {
        get
        {
            lock (Gate) return _data ??= File.Exists(DataFile) ? Store.Load<UnfinishedData>(DataFile) : new UnfinishedData();
        }
    }

    private static void Save()
    {
        lock (Gate) Store.Save(DataFile, Data);
        Changed?.Invoke();
    }

    /// <summary>
    /// Jeu que l'analyse va retirer de la bibliothèque (désinstallé) : gardé avec son temps de jeu et une copie de sa
    /// pochette, s'il a été joué. Appelé avant le retrait, pour que le journal et Steam le trouvent encore.
    /// </summary>
    public static void Remember(Game g)
    {
        try
        {
            if (g.Source == GameSource.Manuel || g.Id.StartsWith("emu_")) return;
            string key = "pc:" + g.Id;
            double minutes = App.Play.TotalMinutes(key);
            DateTime? last = App.Play.LastPlayed(key);
            if (minutes <= 0 && last == null) return;   // jamais joué : rien à finir
            string cover = "";
            if (g.CoverPath.Length > 0 && File.Exists(g.CoverPath))
            {
                cover = g.CoverPath;
                // Pochette hors du dossier d'AstraHub (cache de Steam) : copiée, Steam peut la supprimer.
                if (!Path.GetFullPath(cover).StartsWith(Path.GetFullPath(AppPaths.Covers), StringComparison.OrdinalIgnoreCase))
                {
                    string copy = Path.Combine(AppPaths.Covers, "ancien_" + g.Id + Path.GetExtension(cover));
                    try { File.Copy(cover, copy, true); cover = copy; } catch { }
                }
            }
            var past = new PastGame
            {
                Id = g.Id, Name = g.Name, Source = g.Source, SteamAppId = g.SteamAppId, Folder = g.InstallDir, Cover = cover, CoverIsIcon = g.CoverIsIcon,
                Minutes = minutes, LastPlayed = last ?? default, Removed = DateTime.Now,
            };
            lock (Gate)
            {
                Data.Past.RemoveAll(p => p.Id == g.Id);
                Data.Past.Add(past);
            }
            Save();
            Log.Info($"À finir : {g.Name} désinstallé ({PlayTracker.Duration(minutes)} de jeu), gardé en mémoire.");
        }
        catch (Exception e) { Log.Error("À finir : " + g.Name, e); }
    }

    /// <summary>Marque un jeu « fini » ou « retiré » ; null le remet dans la liste.</summary>
    public static void Mark(string key, string? mark)
    {
        lock (Gate)
        {
            Data.Finished.Remove(key);
            Data.Hidden.Remove(key);
            if (mark == "fini") Data.Finished.Add(key);
            else if (mark == "retiré") Data.Hidden.Add(key);
        }
        Save();
    }

    /// <summary>
    /// Jeux à finir, du plus récemment joué au plus ancien ; avec <paramref name="marked"/>, ceux marqués finis ou retirés.
    /// Lecture de fichiers : à appeler hors du fil d'interface.
    /// </summary>
    public static List<Unfinished> List(bool marked = false) => marked ? Lists().Marked : Lists().Pending;

    // Les deux rayons utilisent exactement le même instantané de Steam et des sauvegardes.
    internal static (List<Unfinished> Pending, List<Unfinished> Marked) Lists()
    {
        UnfinishedData data;
        lock (Gate) data = new UnfinishedData { Past = Data.Past.ToList(), Finished = Data.Finished.ToList(), Hidden = Data.Hidden.ToList() };
        var library = App.Library.Snapshot();
        var installedIds = new HashSet<string>(library.Select(g => g.Id));
        var installedSteam = new HashSet<string>(library.Where(g => g.SteamAppId.Length > 0).Select(g => g.SteamAppId));
        // Jeu réinstallé dans un autre dossier : nouvel identifiant, même nom.
        HashSet<string>? installedNames = null;
        bool Installed(string name)
        {
            installedNames ??= new HashSet<string>(library.Select(g => SaveFinder.Norm(g.Name)).Where(n => n.Length > 0));
            return installedNames.Contains(SaveFinder.Norm(name));
        }
        var all = new Dictionary<string, Unfinished>();

        // Historique de Steam : jeux joués puis désinstallés.
        string steam = App.Settings.ScanSteam ? SteamScanner.FindSteamPath(App.Settings.SteamPath) : "";
        if (steam.Length > 0)
        {
            var info = SteamAppInfo.Read(steam);
            foreach (var (app, (minutes, last)) in SteamStats.All())
            {
                if (minutes < SteamMinMinutes || installedSteam.Contains(app)) continue;
                if (!uint.TryParse(app, out uint id) || !info.TryGetValue(id, out var a)) continue;
                if (a.Type != "game" || a.Parent || !a.Categories.Contains(2) || a.Categories.Overlaps(Endless) || a.Name.Length == 0 || NotAStory.IsMatch(a.Name)) continue;
                string cover = SteamScanner.FindLocalCover(steam, app) ?? Existing(Path.Combine(AppPaths.Covers, "steam_" + app + ".jpg"));
                all["steam:" + app] = new Unfinished("steam:" + app, a.Name, cover, false, minutes, last, app, "Steam", "");
            }
        }

        // Jeux retirés de la bibliothèque par AstraHub (dossiers, autres lanceurs, et Steam si son historique ne l'a pas).
        foreach (var p in data.Past)
        {
            if (p.Minutes is > 0 and < MinMinutes) continue;
            if (installedIds.Contains(p.Id) || (p.SteamAppId.Length > 0 && installedSteam.Contains(p.SteamAppId)) || Installed(p.Name)) continue;
            string key = p.SteamAppId.Length > 0 ? "steam:" + p.SteamAppId : "pc:" + p.Id;
            DateTime? last = p.LastPlayed == default ? null : p.LastPlayed;
            if (all.TryGetValue(key, out var known))
            {
                if (known.Cover.Length == 0 && Existing(p.Cover).Length > 0) all[key] = known with { Cover = p.Cover, CoverIsIcon = p.CoverIsIcon };
                continue;
            }
            string where = p.Source switch
            {
                GameSource.Dossier => p.Folder,
                GameSource.Steam => "Steam",
                GameSource.Epic => "Epic Games",
                GameSource.Gog => "GOG Galaxy",
                GameSource.Ubisoft => "Ubisoft Connect",
                GameSource.Ea => "EA app",
                GameSource.BattleNet => "Battle.net",
                GameSource.Xbox => "Xbox",
                _ => "",
            };
            all[key] = new Unfinished(key, p.Name, Existing(p.Cover), p.CoverIsIcon, p.Minutes, last, p.SteamAppId, where, "");
        }

        // Jeux d'un dossier ou d'un autre lanceur, désinstallés, dont AstraHub a mis les sauvegardes à l'abri (onglet
        // Sauvegardes) : la dernière archive date la dernière partie. Les jeux Steam viennent de son historique, filtré plus haut.
        foreach (var (archive, name, saved) in SaveBackup.Archived())
        {
            if (!archive.StartsWith("pc:") || archive.StartsWith("pc:steam_") || all.ContainsKey(archive) || installedIds.Contains(archive[3..])
                || Installed(name)) continue;
            string id = archive[3..];
            string cover = Existing(Path.Combine(AppPaths.Covers, id + ".jpg"));
            bool icon = cover.Length == 0 && (cover = Existing(Path.Combine(AppPaths.Covers, id + "_icon.png"))).Length > 0;
            all[archive] = new Unfinished(archive, name, cover, icon, App.Play.TotalMinutes(archive), saved, "", "", "");
        }

        return Split(all.Values, data);
    }

    internal static (List<Unfinished> Pending, List<Unfinished> Marked) Split(IEnumerable<Unfinished> games, UnfinishedData data)
    {
        var finished = new HashSet<string>(data.Finished);
        var hidden = new HashSet<string>(data.Hidden);
        var pending = new List<Unfinished>();
        var marked = new List<Unfinished>();
        foreach (var u in games.OrderByDescending(u => u.Last ?? DateTime.MinValue).ThenByDescending(u => u.Minutes))
        {
            if (finished.Contains(u.Key)) marked.Add(u with { Mark = "fini" });
            else if (hidden.Contains(u.Key)) marked.Add(u with { Mark = "retiré" });
            else pending.Add(u);
        }
        return (pending, marked);
    }

    private static string Existing(string path) => path.Length > 0 && File.Exists(path) ? path : "";

    /// <summary>
    /// Pochettes manquantes des jeux Steam de la liste, depuis le CDN de Steam (seul le numéro public du jeu est envoyé),
    /// si les téléchargements de pochettes sont permis. Vrai si au moins une a été ajoutée.
    /// </summary>
    public static async Task<bool> FetchCoversAsync(IEnumerable<Unfinished> games)
    {
        if (!App.Settings.DownloadCovers) return false;
        var missing = games.Where(g => g.Cover.Length == 0 && g.SteamAppId.Length > 0).Take(40).ToList();
        if (missing.Count == 0) return false;
        bool any = false;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"AstraHub/{App.VersionLabel} (Windows)");
        foreach (var g in missing)
        {
            try
            {
                using var resp = await http.GetAsync($"https://cdn.cloudflare.steamstatic.com/steam/apps/{g.SteamAppId}/library_600x900.jpg");
                if (!resp.IsSuccessStatusCode || !(resp.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image")) continue;
                byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length < 1024) continue;
                await File.WriteAllBytesAsync(Path.Combine(AppPaths.Covers, "steam_" + g.SteamAppId + ".jpg"), bytes);
                any = true;
            }
            catch { /* hors ligne : la carte garde le nom du jeu */ }
        }
        return any;
    }
}

/// <summary>
/// Cache des fiches de jeux de Steam, lu seulement : le dossier appcache\appinfo (256 fichiers, depuis décembre 2026), ou
/// l'ancien fichier appcache\appinfo.vdf (formats 27 à 29). Nom, type, catégories de
/// la boutique (solo, JcJ, MMO…) et présence d'un jeu parent (serveur de test, mode séparé).
/// </summary>
public static class SteamAppInfo
{
    public sealed record Entry(string Name, string Type, HashSet<int> Categories, bool Parent)
    {
        /// <summary>Numéros des étiquettes du jeu, de la plus votée à la moins votée.</summary>
        public int[] Tags { get; init; } = [];
    }

    private static Dictionary<uint, Entry> _cache = new();
    private static string _stamp = "";
    private static readonly object Gate = new();

    public static Dictionary<uint, Entry> Read(string steamPath)
    {
        lock (Gate)
        {
            try
            {
                // L'ancien fichier d'abord : s'il reste à côté du dossier, les fiches du dossier sont les plus récentes.
                var files = new List<FileInfo>();
                var single = new FileInfo(Path.Combine(steamPath, "appcache", "appinfo.vdf"));
                if (single.Exists) files.Add(single);
                var folder = new DirectoryInfo(Path.Combine(steamPath, "appcache", "appinfo"));
                if (folder.Exists) files.AddRange(folder.EnumerateFiles("appinfo_*.vdf").OrderBy(f => f.Name, StringComparer.Ordinal));
                if (files.Count == 0) return new();
                string stamp = $"{steamPath}|{files.Count}|{files.Max(f => f.LastWriteTimeUtc).Ticks}|{files.Sum(f => f.Length)}";
                if (stamp == _stamp) return _cache;
                var read = new Dictionary<uint, Entry>();
                bool whole = true;
                foreach (var file in files)
                    try
                    {
                        byte[] b;
                        using (var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            b = new byte[fs.Length];
                            fs.ReadExactly(b);
                        }
                        foreach (var (id, entry) in Parse(b)) read[id] = entry;
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or IndexOutOfRangeException)
                    {
                        whole = false;   // Steam est en train d'écrire ce fichier : relu à la prochaine demande
                        Log.Error("Fiches des jeux Steam, " + file.Name, e);
                    }
                _cache = read;
                _stamp = whole ? stamp : "";
            }
            catch (Exception e) { Log.Error("Fiches des jeux Steam", e); }
            return _cache;
        }
    }

    private static void Add(Dictionary<uint, Entry> result, uint id, Dictionary<string, object> root)
    {
        if (!root.TryGetValue("appinfo", out var ai) || ai is not Dictionary<string, object> appinfo
            || !appinfo.TryGetValue("common", out var co) || co is not Dictionary<string, object> common) return;
        var cats = new HashSet<int>();
        if (common.TryGetValue("category", out var c) && c is Dictionary<string, object> category)
            foreach (string k in category.Keys)
                if (k.StartsWith("category_") && int.TryParse(k[9..], out int n)) cats.Add(n);
        result[id] = new Entry(common.TryGetValue("name", out var name) ? name as string ?? "" : "",
            (common.TryGetValue("type", out var type) ? type as string ?? "" : "").ToLowerInvariant(), cats, common.ContainsKey("parent"))
        {
            Tags = common.TryGetValue("store_tags", out var st) && st is Dictionary<string, object> tags
                ? tags.Where(t => t.Value is int && int.TryParse(t.Key, out _)).OrderBy(t => int.Parse(t.Key)).Select(t => (int)t.Value).ToArray() : [],
        };
    }

    /// <summary>
    /// Un des 256 fichiers du dossier (0x0756442A) : en-tête de 44 octets, index (numéro du jeu, place et taille de sa fiche),
    /// table des noms de clés, puis les fiches, chacune précédée de son empreinte de 20 octets.
    /// </summary>
    private static Dictionary<uint, Entry> ParsePart(byte[] b)
    {
        const int header = 44, print = 20;
        var result = new Dictionary<uint, Entry>();
        if (b.Length < header) throw new InvalidDataException("Fiches Steam : en-tête coupé.");
        uint count = BitConverter.ToUInt32(b, 16), index = BitConverter.ToUInt32(b, 20), keys = BitConverter.ToUInt32(b, 24), table = BitConverter.ToUInt32(b, 28), data = BitConverter.ToUInt32(b, 32);
        if ((ulong)header + index + table + data != (ulong)b.Length || (ulong)count * 16 > index || keys > table) throw new InvalidDataException("Fiches Steam : tailles incohérentes.");
        var strings = new string[keys];
        int at = header + (int)index;
        for (int i = 0; i < strings.Length; i++) strings[i] = Text(b, ref at);
        int start = header + (int)index + (int)table;
        at = header;
        for (int i = 0; i < count; i++)
        {
            uint id = BitConverter.ToUInt32(b, at), place = BitConverter.ToUInt32(b, at + 4), extra = BitConverter.ToUInt32(b, at + 12);
            if (extra > index) throw new InvalidDataException("Fiches Steam : index incohérent.");
            at += 16 + (int)extra;
            if (place + print >= data) continue;
            try
            {
                int from = start + (int)place + print;
                Add(result, id, Node(b, ref from, strings));
            }
            catch { /* fiche illisible : ignorée */ }
        }
        return result;
    }

    public static Dictionary<uint, Entry> Parse(byte[] b)
    {
        var result = new Dictionary<uint, Entry>();
        uint magic = BitConverter.ToUInt32(b, 0);
        if (magic == 0x0756442A) return ParsePart(b);
        int version = magic switch { 0x07564427 => 27, 0x07564428 => 28, 0x07564429 => 29, _ => 0 };
        if (version == 0) return result;
        string[]? strings = null;
        int pos = 8;
        if (version == 29)
        {
            long table = BitConverter.ToInt64(b, 8);
            pos = 16;
            int count = BitConverter.ToInt32(b, (int)table);
            strings = new string[count];
            int at = (int)table + 4;
            for (int i = 0; i < count; i++)
            {
                int end = Array.IndexOf(b, (byte)0, at);
                strings[i] = Encoding.UTF8.GetString(b, at, end - at);
                at = end + 1;
            }
        }
        int head = version == 27 ? 40 : 60;   // état, mise à jour, jeton, empreinte, numéro de changement (+ empreinte binaire)
        while (pos + 8 <= b.Length)
        {
            uint id = BitConverter.ToUInt32(b, pos);
            if (id == 0) break;
            int size = BitConverter.ToInt32(b, pos + 4);
            int next = pos + 8 + size;
            try
            {
                int at = pos + 8 + head;
                Add(result, id, Node(b, ref at, strings));
            }
            catch { /* fiche illisible : ignorée */ }
            if (size <= 0 || next <= pos) break;
            pos = next;
        }
        return result;
    }

    /// <summary>Section binaire de Steam (KeyValues) : 0 section, 1 texte, 2 entier, 3 réel, 7 / 10 entier 64 bits, 8 fin.</summary>
    private static Dictionary<string, object> Node(byte[] b, ref int pos, string[]? strings)
    {
        var d = new Dictionary<string, object>();
        while (true)
        {
            byte t = b[pos++];
            if (t == 8) return d;
            string key;
            if (strings != null) { key = strings[BitConverter.ToInt32(b, pos)]; pos += 4; }
            else key = Text(b, ref pos);
            switch (t)
            {
                case 0: d[key] = Node(b, ref pos, strings); break;
                case 1: d[key] = Text(b, ref pos); break;
                case 2: case 3: case 4: case 6: d[key] = BitConverter.ToInt32(b, pos); pos += 4; break;
                case 7: case 10: d[key] = BitConverter.ToInt64(b, pos); pos += 8; break;
                default: throw new InvalidDataException("type " + t);
            }
        }
    }

    private static string Text(byte[] b, ref int pos)
    {
        int end = Array.IndexOf(b, (byte)0, pos);
        string s = Encoding.UTF8.GetString(b, pos, end - pos);
        pos = end + 1;
        return s;
    }
}
