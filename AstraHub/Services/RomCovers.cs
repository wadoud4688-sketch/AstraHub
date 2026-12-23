using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Jeu à habiller : console, titre lisible, identifiant officiel s'il est connu, région déduite du nom du fichier.</summary>
public record CoverQuery(ConsoleDef Console, string Title, string? Id, string Region, string Key);

public class CoverRecord
{
    public string File { get; set; } = "";
    public string Source { get; set; } = "";
    /// <summary>Titre officiel du jeu dans la base GameTDB (vide si inconnu).</summary>
    public string Title { get; set; } = "";
    public DateTime Checked { get; set; }
    /// <summary>Tranche et dos officiels, découpés dans le scan complet de la jaquette (vide : pas encore cherchés ou introuvables).</summary>
    /// <summary>Règle de choix appliquée (2 : version française d'abord).</summary>
    public int Policy { get; set; }
    public string Spine { get; set; } = "";
    public string Back { get; set; } = "";
    public DateTime CaseChecked { get; set; }
    /// <summary>Mesures du scan : tranche / largeur de face, largeur / hauteur de face (0 : valeurs attendues).</summary>
    public double SpineRatio { get; set; }
    public double FrontAspect { get; set; }
}

/// <summary>Entrée d'une base de titres : titre, forme normalisée, identifiant (GameTDB) ou nom de fichier (libretro), région.</summary>
public class IndexEntry
{
    public string T { get; set; } = "";
    public string N { get; set; } = "";
    public string I { get; set; } = "";
    public string R { get; set; } = "";
}

public class TitleIndex
{
    public DateTime Date { get; set; }
    public List<IndexEntry> Entries { get; set; } = new();
}

/// <summary>
/// Jaquettes officielles des jeux d'émulateurs.
/// <list type="bullet">
/// <item>GameTDB (Switch, PS3, Wii, GameCube, Wii U, 3DS, DS) : la base des titres est téléchargée une fois par mois,
/// le jeu y est retrouvé par son identifiant officiel (lu dans l'image disque) ou par son titre, puis sa jaquette
/// scannée est téléchargée (art.gametdb.com).</item>
/// <item>libretro (consoles rétro, PS1, PS2, PSP…) : la liste des jaquettes du serveur de vignettes de RetroArch,
/// nommées d'après les bases No-Intro / Redump, est comparée au nom du jeu.</item>
/// </list>
/// Seules les bases publiques sont téléchargées : aucun nom de jeu ni aucune information personnelle n'est envoyé.
/// Les jaquettes sont gardées dans covers\roms ; un jeu sans jaquette trouvée est recherché de nouveau après 7 jours.
/// </summary>
public static class RomCovers
{
    public static string Folder => Path.Combine(AppPaths.Covers, "roms");
    private static string MapFile => Path.Combine(Folder, "jaquettes.json");

    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Downloads = new(4);
    private static readonly object Gate = new();
    private static Dictionary<string, CoverRecord>? _map;
    private static readonly Dictionary<string, Task<List<IndexEntry>?>> Indexes = new();
    private static bool _savePending;

    private static readonly Regex TagRx = new(@"\s*(\[[^\]]*\]|\([^)]*\))", RegexOptions.Compiled);
    private static readonly HashSet<string> Numerals = new() { "ii", "iii", "iv", "vi", "vii", "viii", "ix", "xi", "xii", "xiii" };

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(40) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"AstraHub/{App.VersionLabel} (Windows)");
        return client;
    }

    // ───────────── Cache ─────────────
    private static Dictionary<string, CoverRecord> Map
    {
        get
        {
            lock (Gate) return _map ??= Store.Load<Dictionary<string, CoverRecord>>(MapFile);
        }
    }

    /// <summary>Jaquette déjà connue (téléchargée ou choisie), sans réseau.</summary>
    public static string? Cached(string key)
    {
        lock (Gate)
            return Map.TryGetValue(key, out var r) && r.File.Length > 0 && File.Exists(r.File) ? r.File : null;
    }

    public static string SourceOf(string key)
    {
        lock (Gate) return Map.TryGetValue(key, out var r) ? r.Source : "";
    }

    /// <summary>Titre officiel trouvé avec la jaquette (« The Legend of Zelda: Tears of the Kingdom »), ou vide.</summary>
    public static string TitleOf(string key)
    {
        lock (Gate) return Map.TryGetValue(key, out var r) ? r.Title : "";
    }

    private static void Remember(string key, string file, string source, string? title = null)
    {
        lock (Gate)
        {
            Map.TryGetValue(key, out var old);
            title ??= old?.Title ?? "";
            Map[key] = new CoverRecord { File = file, Source = source, Title = title, Checked = DateTime.UtcNow, Policy = CurrentPolicy,
                Spine = old?.Spine ?? "", Back = old?.Back ?? "", CaseChecked = old?.CaseChecked ?? default,
                SpineRatio = old?.SpineRatio ?? 0, FrontAspect = old?.FrontAspect ?? 0 };
        }
        ScheduleSave();
    }

    /// <summary>Enregistre tout de suite ce qui attend (fermeture d'AstraHub).</summary>
    public static void Flush()
    {
        Dictionary<string, CoverRecord> copy;
        lock (Gate)
        {
            if (_map == null) return;
            _savePending = false;
            copy = new(_map);
        }
        Store.Save(MapFile, copy);
    }

    /// <summary>Enregistrement groupé (une bibliothèque de milliers de jeux ne réécrit pas le fichier à chaque jaquette).</summary>
    private static void ScheduleSave()
    {
        lock (Gate)
        {
            if (_savePending) return;
            _savePending = true;
        }
        _ = Task.Delay(1500).ContinueWith(_ =>
        {
            Dictionary<string, CoverRecord> copy;
            lock (Gate) { _savePending = false; copy = new(Map); }
            Store.Save(MapFile, copy);
        });
    }

    /// <summary>Jaquette choisie par l'utilisateur : copiée dans le cache, jamais remplacée automatiquement.</summary>
    public static string SetManual(CoverQuery q, string imagePath)
    {
        Directory.CreateDirectory(Folder);
        string target = Path.Combine(Folder, FileBase(q) + "-perso" + Path.GetExtension(imagePath).ToLowerInvariant());
        File.Copy(imagePath, target, true);
        Remember(q.Key, target, "manuel");
        return target;
    }

    /// <summary>Fichier où ranger un boîtier composé à partir des illustrations du jeu.</summary>
    public static string LocalArtFile(CoverQuery q) => Path.Combine(Folder, FileBase(q) + "-jeu.png");

    public const string LocalSource = "illustrations du jeu";
    /// <summary>Boîtiers composés avant la version 1.10 (sans base de boîtes officielles PS Vita) : à remplacer.</summary>
    private static readonly DateTime LocalRetryAfter = new(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Boîtier composé avec les illustrations officielles fournies par le jeu (PS4 / PS Vita) : dernier recours.</summary>
    public static void RememberLocal(CoverQuery q, string file) => Remember(q.Key, file, LocalSource);

    /// <summary>Règle de choix actuelle : 2 = version française d'abord, puis anglaise.</summary>
    private const int CurrentPolicy = 2;

    /// <summary>Jaquette téléchargée avant la préférence française : à vérifier une fois (jamais une jaquette choisie à la main).</summary>
    private static bool NeedsFrenchCheck(CoverRecord r) => r.Policy < CurrentPolicy && r.Source is "GameTDB" or "libretro";

    /// <summary>Jaquette définitive (boîte officielle ou choisie à la main) : rien à rechercher.</summary>
    public static bool IsFinal(string key)
    {
        lock (Gate)
            return Map.TryGetValue(key, out var r) && r.File.Length > 0 && File.Exists(r.File) && !NeedsFrenchCheck(r)
                   && !(r.Source == LocalSource && (r.Checked < LocalRetryAfter || DateTime.UtcNow - r.Checked > TimeSpan.FromDays(7)));
    }

    /// <summary>Oublie la jaquette (sauf fichier choisi à la main, qui reste sur le disque) pour la chercher de nouveau.</summary>
    public static void Forget(string key)
    {
        lock (Gate)
        {
            if (Map.Remove(key, out var r) && r.Source != "manuel" && r.File.Length > 0) { try { File.Delete(r.File); } catch { } }
        }
        ScheduleSave();
    }

    private static string FileBase(CoverQuery q) => q.Console.Id.Replace(':', '-') + "-" + Fmt.ShortHash(q.Key);

    // ───────────── Recherche ─────────────
    // Toute la recherche se fait hors du fil d'interface : comparer un titre aux 24 000 de la base Switch prenait 20 à 55 ms par
    // jeu, autant d'à-coups à l'ouverture de l'onglet.
    /// <summary>Chemin de la jaquette officielle (téléchargée si besoin), ou null si elle est introuvable.</summary>
    public static Task<string?> ResolveAsync(CoverQuery q, bool force = false) => Task.Run(() => Resolve(q, force));

    private static async Task<string?> Resolve(CoverQuery q, bool force)
    {
        lock (Gate)
        {
            if (Map.TryGetValue(q.Key, out var r))
            {
                // Boîtier composé avec les illustrations du jeu : provisoire, la boîte officielle est recherchée de nouveau.
                // Jaquette choisie avant la préférence française : vérifiée une fois (version française si elle existe).
                if (r.File.Length > 0 && File.Exists(r.File) && !(r.Source == LocalSource && (force || r.Checked < LocalRetryAfter || DateTime.UtcNow - r.Checked > TimeSpan.FromDays(7)))
                    && !NeedsFrenchCheck(r)) return r.File;
                if (!force && r.File.Length == 0 && DateTime.UtcNow - r.Checked < TimeSpan.FromDays(7)) return null;
            }
        }
        if (!App.Settings.DownloadCovers) return null;
        try
        {
            string? file = null, source = "", title = "";
            // 1) Boîte officielle d'après l'identifiant exact du jeu (PS2, PSP, PS Vita).
            if (q.Console.IdCovers != null && q.Id != null)
            {
                file = (await DownloadImageAsync(q.Console.IdCovers.Replace("{id}", Uri.EscapeDataString(q.Id)), q)).File;
                if (file != null) source = q.Console.IdCoversName ?? "base par identifiant";
            }
            if (file == null && q.Console.Tdb != null)
            {
                (file, title) = await FromGameTdbAsync(q);
                if (file != null) source = "GameTDB";
            }
            if (file == null && q.Console.Libretro != null)
            {
                file = await FromLibretroAsync(q);
                if (file != null) source = "libretro";
            }
            // Rien de mieux trouvé : on garde la jaquette déjà là (boîtier provisoire, ou jaquette vérifiée pour le français).
            if (file == null)
                lock (Gate)
                    if (Map.TryGetValue(q.Key, out var old) && old.File.Length > 0 && File.Exists(old.File))
                    {
                        old.Checked = DateTime.UtcNow;
                        old.Policy = CurrentPolicy;
                        ScheduleSave();
                        return old.File;
                    }
            Remember(q.Key, file ?? "", source, title ?? "");
            return file;
        }
        catch (Exception e)
        {
            Log.Error("Jaquette de " + q.Title, e);
            return null;   // erreur réseau : pas mémorisée, on réessaiera à la prochaine ouverture
        }
    }

    /// <summary>
    /// GameTDB : la fiche du jeu (par identifiant, sinon par titre), puis sa jaquette. Un jeu vendu seulement en
    /// téléchargement n'a qu'une carte « Nintendo eShop » générique : on prend alors la boîte physique qui le contient
    /// (par exemple « Super Mario Galaxy + Super Mario Galaxy 2 »). Retourne aussi le titre officiel du jeu.
    /// </summary>
    private static async Task<(string? File, string? Title)> FromGameTdbAsync(CoverQuery q)
    {
        string sys = q.Console.Tdb!;
        var index = await IndexAsync("tdb-" + sys, () => DownloadTdbAsync(sys));
        var candidates = new List<(string Id, string Region)>();
        string? title = null;
        if (q.Id != null)
        {
            candidates.Add((q.Id, DiscIds.RegionOf(q.Id)));
            title = index?.FirstOrDefault(e => e.I == q.Id)?.T;
        }
        else if (index != null && Match(index, q.Title, q.Region) is IndexEntry hit)
        {
            candidates.Add((hit.I, RegionFromTdb(hit.R, q.Region)));
            title = hit.T;
        }
        if (index != null)
            foreach (var bundle in Bundles(index, title ?? q.Title, q.Region).Take(2))
                candidates.Add((bundle.I, RegionFromTdb(bundle.R, q.Region)));

        var sizes = sys == "wii" ? new[] { ("cover", ".png") } : new[] { ("coverM", ".jpg"), ("cover", ".jpg") };
        foreach (var (id, region) in candidates)
        {
            string[] regions = PreferredRegions(region);
            bool generic = false;
            foreach (var (size, ext) in sizes)
            {
                foreach (string reg in regions)
                {
                    var (file, placeholder) = await DownloadImageAsync($"https://art.gametdb.com/{sys}/{size}/{reg}/{id}{ext}", q);
                    if (file != null) return (file, title);
                    if (placeholder) { generic = true; break; }   // même carte générique dans toutes les régions
                }
                if (generic) break;
            }
        }
        return (null, title);
    }

    // ───────────── Vue détaillée : jaquette haute définition, fiche du jeu ─────────────
    /// <summary>Identifiant GameTDB du jeu : celui lu dans le jeu, sinon retrouvé par le titre.</summary>
    private static async Task<string?> TdbIdAsync(CoverQuery q)
    {
        if (q.Console.Tdb == null) return null;
        if (q.Id != null) return q.Id;
        var index = await IndexAsync("tdb-" + q.Console.Tdb, () => DownloadTdbAsync(q.Console.Tdb));
        return index == null ? null : Match(index, q.Title, q.Region)?.I;
    }

    /// <summary>Jaquette en haute définition (GameTDB « coverHQ », environ 1 000 pixels de haut) pour la vue détaillée.</summary>
    public static Task<string?> ResolveHqAsync(CoverQuery q) => Task.Run(() => ResolveHq(q));

    private static async Task<string?> ResolveHq(CoverQuery q)
    {
        if (q.Console.Tdb == null || !App.Settings.DownloadCovers) return null;
        // Jaquette choisie à la main : c'est elle qu'on montre, jamais remplacée par celle de GameTDB.
        if (SourceOf(q.Key) == "manuel") return null;
        string target = Path.Combine(Folder, FileBase(q) + "-hq.jpg");
        bool switchCard = q.Console == ConsoleCatalog.Switch;
        if (File.Exists(target))
        {
            // Carte générique « Nintendo eShop » gardée par une version précédente : écartée.
            if (!switchCard || !IsGenericCard(await File.ReadAllBytesAsync(target))) return target;
            try { File.Delete(target); } catch { }
        }
        try
        {
            string? id = await TdbIdAsync(q);
            if (id == null) return null;
            string region = DiscIds.RegionOf(id) is { Length: > 0 } r ? r : q.Region;
            string[] regions = PreferredRegions(region);
            foreach (string reg in regions)
            {
                byte[]? data = await DownloadBytesAsync($"https://art.gametdb.com/{q.Console.Tdb}/coverHQ/{reg}/{id}.jpg");
                if (data == null || switchCard && IsGenericCard(data)) continue;
                Directory.CreateDirectory(Folder);
                await File.WriteAllBytesAsync(target, data);
                return target;
            }
        }
        catch (Exception e) { Log.Error("Jaquette HD de " + q.Title, e); }
        return null;
    }

    /// <summary>Fiche d'un jeu (GameTDB) : résumé, développeur, éditeur, date, genre, classification, joueurs.</summary>
    public record GameSheet(string Title, string Synopsis, string Developer, string Publisher, string Date, string Genre, string Rating, string Players);

    /// <summary>
    /// Fiche du jeu dans la base GameTDB en français (téléchargée une fois par mois, lue seulement quand on ouvre la vue
    /// détaillée) ; le résumé est pris en français s'il existe, sinon en anglais.
    /// </summary>
    public static Task<GameSheet?> SheetAsync(CoverQuery q) => Task.Run(() => Sheet(q));

    private static async Task<GameSheet?> Sheet(CoverQuery q)
    {
        if (q.Console.Tdb == null) return null;
        try
        {
            string? id = await TdbIdAsync(q);
            if (id == null) return null;
            string zip = Path.Combine(Folder, $"fiches-{q.Console.Tdb}-fr.zip");
            if (!File.Exists(zip) || DateTime.UtcNow - File.GetLastWriteTimeUtc(zip) > TimeSpan.FromDays(30))
            {
                if (!App.Settings.DownloadCovers && !File.Exists(zip)) return null;
                try
                {
                    byte[] data = await Http.GetByteArrayAsync($"https://www.gametdb.com/{q.Console.Tdb}tdb.zip?LANG=FR");
                    Directory.CreateDirectory(Folder);
                    await File.WriteAllBytesAsync(zip, data);
                }
                catch (Exception e) { Log.Error("Fiches GameTDB", e); if (!File.Exists(zip)) return null; }
            }
            return await Task.Run(() => ReadSheet(zip, id));
        }
        catch (Exception e) { Log.Error("Fiche de " + q.Title, e); return null; }
    }

    private static GameSheet? ReadSheet(string zip, string id)
    {
        using var archive = ZipFile.OpenRead(zip);
        var entry = archive.Entries.FirstOrDefault(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = true });
        while (reader.ReadToFollowing("game"))
        {
            var game = System.Xml.Linq.XElement.Load(reader.ReadSubtree());
            if (game.Element("id")?.Value.Trim() != id) continue;
            string Locale(string lang, string field) => game.Elements("locale").FirstOrDefault(l => (string?)l.Attribute("lang") == lang)?.Element(field)?.Value.Trim() ?? "";
            string title = Locale("FR", "title") is { Length: > 0 } fr ? fr : Locale("EN", "title");
            string synopsis = Locale("FR", "synopsis") is { Length: > 0 } frs ? frs : Locale("EN", "synopsis");
            var date = game.Element("date");
            string Date()
            {
                if (date == null || !int.TryParse((string?)date.Attribute("year"), out int y)) return "";
                return int.TryParse((string?)date.Attribute("month"), out int m) && m is >= 1 and <= 12
                    ? (int.TryParse((string?)date.Attribute("day"), out int d) && d >= 1 ? new DateTime(y, m, Math.Min(d, DateTime.DaysInMonth(y, m))).ToString("d MMMM yyyy") : new DateTime(y, m, 1).ToString("MMMM yyyy"))
                    : y.ToString();
            }
            var rating = game.Element("rating");
            string players = (string?)game.Element("input")?.Attribute("players") ?? "";
            return new GameSheet(title, synopsis, game.Element("developer")?.Value.Trim() ?? "", game.Element("publisher")?.Value.Trim() ?? "", Date(),
                (game.Element("genre")?.Value ?? "").Replace(",", ", "),
                rating == null ? "" : $"{(string?)rating.Attribute("type")} {(string?)rating.Attribute("value")}".Trim(),
                players is "" or "0" ? "" : players == "1" ? "1 joueur" : players + " joueurs");
        }
        return null;
    }

    // ───────────── Boîtier complet : tranche et dos officiels ─────────────
    /// <summary>Mesures du scan de ce jeu (tranche / face, largeur / hauteur de face) ; 0 : inconnues.</summary>
    public static (double SpineRatio, double FrontAspect) CaseRatios(string key)
    {
        lock (Gate) return Map.TryGetValue(key, out var r) ? (r.SpineRatio, r.FrontAspect) : (0, 0);
    }

    /// <summary>Retire la boîte 3D d'un jeu (tranche et dos supprimés) ; elle pourra être réinstallée.</summary>
    public static void ForgetCase(string key)
    {
        lock (Gate)
        {
            if (!Map.TryGetValue(key, out var r)) return;
            foreach (string f in new[] { r.Spine, r.Back }) if (f.Length > 0) { try { File.Delete(f); } catch { } }
            r.Spine = r.Back = "";
            r.SpineRatio = r.FrontAspect = 0;
            r.CaseChecked = default;
        }
        ScheduleSave();
    }

    /// <summary>Tranche et dos déjà découpés pour ce jeu (sans réseau).</summary>
    public static (string? Spine, string? Back) CachedCase(string key)
    {
        lock (Gate)
            return Map.TryGetValue(key, out var r) && r.Spine.Length > 0 && File.Exists(r.Spine)
                ? (r.Spine, r.Back.Length > 0 && File.Exists(r.Back) ? r.Back : null)
                : (null, null);
    }

    /// <summary>
    /// Scan complet de la jaquette (GameTDB « coverfull » : dos, tranche, face), découpé d'après les dimensions réelles du
    /// boîtier de la console. La face reste la jaquette déjà choisie ; seuls la tranche et le dos en sont tirés.
    /// Introuvable : recherché de nouveau après 30 jours.
    /// </summary>
    public static Task<(string? Spine, string? Back)> ResolveCaseAsync(CoverQuery q, bool force = false) => Task.Run(() => ResolveCase(q, force));

    private static async Task<(string? Spine, string? Back)> ResolveCase(CoverQuery q, bool force)
    {
        var model = q.Console.Case;
        if (model == null || q.Console.Tdb == null) return (null, null);
        lock (Gate)
        {
            if (Map.TryGetValue(q.Key, out var r))
            {
                if (r.Spine.Length > 0 && File.Exists(r.Spine)) return (r.Spine, r.Back.Length > 0 && File.Exists(r.Back) ? r.Back : null);
                if (!force && r.CaseChecked != default && DateTime.UtcNow - r.CaseChecked < TimeSpan.FromDays(30)) return (null, null);
            }
        }
        if (!App.Settings.DownloadCovers) return (null, null);
        double spineRatio = 0, frontAspect = 0;
        try
        {
            string sys = q.Console.Tdb;
            string? id = q.Id;
            if (id == null)
            {
                var index = await IndexAsync("tdb-" + sys, () => DownloadTdbAsync(sys));
                id = index == null ? null : Match(index, q.Title, q.Region)?.I;
            }
            (string? spine, string? back) = (null, null);
            if (id != null)
            {
                // Toutes les régions : la tranche est la même d'un pays à l'autre (seul le dos change de langue).
                string[] regions = { "FR", "EN", "US", "DE", "ES", "IT", "NL", "PT", "AU", "SE", "DK", "NO", "FI", "RU", "PL", "HU", "JA", "KO", "ZH" };
                foreach (string size in new[] { "coverfullHQ", "coverfull" })
                {
                    foreach (string reg in regions)
                    {
                        byte[]? scan = await DownloadBytesAsync($"https://art.gametdb.com/{sys}/{size}/{reg}/{id}.{(sys == "wii" ? "png" : "jpg")}");
                        if (scan == null) continue;
                        (spine, back, spineRatio, frontAspect) = await Task.Run(() =>
                        {
                            var (s, b) = CutCase(scan, model, q);
                            return (s, b, lastSpineRatio, lastFrontAspect);
                        });
                        if (spine != null) break;
                    }
                    if (spine != null) break;
                }
            }
            lock (Gate)
            {
                if (!Map.TryGetValue(q.Key, out var r)) Map[q.Key] = r = new CoverRecord();
                r.Spine = spine ?? "";
                r.Back = back ?? "";
                r.CaseChecked = DateTime.UtcNow;
                r.SpineRatio = spine != null ? spineRatio : 0;
                r.FrontAspect = spine != null ? frontAspect : 0;
            }
            ScheduleSave();
            return (spine, back);
        }
        catch (Exception e)
        {
            Log.Error("Boîtier complet de " + q.Title, e);
            return (null, null);
        }
    }

    private static async Task<byte[]?> DownloadBytesAsync(string url)
    {
        await Downloads.WaitAsync();
        try
        {
            using var response = await Http.GetAsync(url);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            if (!(response.Content.Headers.ContentType?.MediaType ?? "").StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
            byte[] data = await response.Content.ReadAsByteArrayAsync();
            return data.Length < 4096 ? null : data;
        }
        finally { Downloads.Release(); }
    }

    /// <summary>
    /// Découpe du scan complet : la tranche est au centre (sa largeur suit les dimensions réelles de la jaquette),
    /// le dos à gauche. Un scan aux proportions inattendues est refusé plutôt que mal découpé.
    /// </summary>
    public static (string? Spine, string? Back) CutCase(byte[] scan, CaseModel model, CoverQuery q, bool saveFront = false)
    {
        lastFront = null;
        try
        {
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(scan);
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.CreateOptions = System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            int w = image.PixelWidth, h = image.PixelHeight;
            double expected = model.ExpectedScanAspect;
            if (w < 400 || Math.Abs((double)w / h - expected) > expected * 0.18) return (null, null);
            var (spineX, spineW) = FindSpine(image, model);
            int backW = spineX, frontW = w - spineX - spineW;
            // Dos et face doivent avoir la même largeur (à quelques % près) : sinon le scan n'est pas un dos + tranche + face.
            if (frontW <= 0 || Math.Abs(backW - frontW) > frontW * 0.1) return (null, null);
            lastSpineRatio = (double)spineW / frontW;
            lastFrontAspect = (double)frontW / h;
            if (Math.Abs(lastFrontAspect - model.ExpectedFront) > model.ExpectedFront * 0.2) return (null, null);
            Directory.CreateDirectory(Folder);
            string Save(int x, int width, string suffix)
            {
                var crop = new System.Windows.Media.Imaging.CroppedBitmap(image, new System.Windows.Int32Rect(x, 0, width, h));
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));
                string target = Path.Combine(Folder, FileBase(q) + suffix);
                using (var fs = File.Create(target)) encoder.Save(fs);
                return target;
            }
            if (saveFront) lastFront = Save(spineX + spineW, frontW, "-perso-face.png");
            return (Save(spineX, spineW, "-tranche.png"), Save(0, backW, "-dos.png"));
        }
        catch (Exception e) { Log.Error("Découpe du boîtier de " + q.Title, e); return (null, null); }
    }

    [ThreadStatic] private static double lastSpineRatio, lastFrontAspect;
    [ThreadStatic] private static string? lastFront;

    /// <summary>
    /// Image choisie à la main qui est un scan complet (dos, tranche, face) aux proportions du boîtier de la console :
    /// découpée comme un scan GameTDB. La face devient la jaquette, la tranche et le dos font la boîte 3D.
    /// Retourne null si l'image n'est pas un scan complet (elle sert alors de jaquette simple).
    /// </summary>
    public static void UpgradeManualScan(CoverQuery q)
    {
        string file;
        lock (Gate)
        {
            if (!Map.TryGetValue(q.Key, out var r) || r.Source != "manuel" || r.Spine.Length > 0
                || !File.Exists(r.File) || r.File.EndsWith("-perso-face.png", StringComparison.OrdinalIgnoreCase)) return;
            file = r.File;
        }
        // Lecture rapide des dimensions : seul un fichier aux proportions d'un scan complet est découpé.
        try
        {
            using var fs = File.OpenRead(file);
            var frame = System.Windows.Media.Imaging.BitmapFrame.Create(fs, System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation, System.Windows.Media.Imaging.BitmapCacheOption.None);
            double ratio = (double)frame.PixelWidth / frame.PixelHeight, expected = q.Console.Case!.ExpectedScanAspect;
            if (Math.Abs(ratio - expected) > expected * 0.18) return;
        }
        catch { return; }
        SetManualCase(q, file);
    }

    /// <summary>La jaquette actuelle est la face découpée d'un scan complet choisi à la main.</summary>
    public static bool IsScanFace(string key)
    {
        lock (Gate) return Map.TryGetValue(key, out var r) && r.Source == "manuel" && r.File.EndsWith("-perso-face.png", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Découpe d'un scan complet choisi à la main (face → jaquette, tranche et dos → boîte 3D), sinon null.</summary>
    public static (string Front, string Spine, string? Back)? SetManualCase(CoverQuery q, string imagePath)
    {
        var model = q.Console.Case;
        if (model == null) return null;
        byte[] data;
        try { data = File.ReadAllBytes(imagePath); } catch { return null; }
        var (spine, back) = CutCase(data, model, q, saveFront: true);
        string? front = lastFront;
        if (spine == null || front == null) return null;
        double spineRatio = lastSpineRatio, frontAspect = lastFrontAspect;
        Remember(q.Key, front, "manuel");
        lock (Gate)
        {
            if (!Map.TryGetValue(q.Key, out var r)) Map[q.Key] = r = new CoverRecord();
            r.Spine = spine;
            r.Back = back ?? "";
            r.CaseChecked = DateTime.UtcNow;
            r.SpineRatio = spineRatio;
            r.FrontAspect = frontAspect;
        }
        ScheduleSave();
        return (front, spine, back);
    }

    /// <summary>
    /// Repère la tranche dans le scan : les deux bords verticaux les plus nets près du centre, à l'écart attendu (de 60 %
    /// à 160 % de la tranche prévue pour cette console). Bords trop faibles : la tranche prévue, centrée.
    /// </summary>
    private static (int X, int Width) FindSpine(System.Windows.Media.Imaging.BitmapSource image, CaseModel model)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        int expectedW = (int)Math.Round(w * model.ExpectedSpineShare);
        var fallback = ((w - expectedW) / 2, expectedW);
        try
        {
            var px = new System.Windows.Media.Imaging.FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var buffer = new byte[w * h * 4];
            px.CopyPixels(buffer, w * 4, 0);
            int lo = (int)(w * 0.36), hi = (int)(w * 0.64);
            // Couleur moyenne de chaque colonne (une ligne sur trois, sans les bords haut et bas du scan).
            var mean = new double[w, 3];
            int rows = 0;
            for (int y = (int)(h * 0.05); y < h * 0.95; y += 3, rows++)
                for (int x = lo; x < hi; x++)
                {
                    int i = (y * w + x) * 4;
                    mean[x, 0] += buffer[i]; mean[x, 1] += buffer[i + 1]; mean[x, 2] += buffer[i + 2];
                }
            var grad = new double[w];
            for (int x = lo + 2; x < hi - 2; x++)
                grad[x] = (Math.Abs(mean[x + 2, 0] - mean[x - 2, 0]) + Math.Abs(mean[x + 2, 1] - mean[x - 2, 1]) + Math.Abs(mean[x + 2, 2] - mean[x - 2, 2])) / Math.Max(1, rows);
            // Épaisseur proche de celle du boîtier de la console (±20 %) ; à netteté égale, la plus proche l'emporte.
            int minW = (int)(expectedW * 0.8), maxW = (int)(expectedW * 1.2);
            double best = 0; int bestA = 0, bestB = 0;
            for (int a = lo + 2; a < hi - 2; a++)
                for (int b = a + minW; b <= Math.Min(hi - 3, a + maxW); b++)
                {
                    if (Math.Abs((a + b) / 2.0 - w / 2.0) > w * 0.035) continue;
                    double score = (grad[a] + grad[b]) * (1 - 1.5 * Math.Abs(b - a - expectedW) / (double)expectedW);
                    if (score > best) { best = score; bestA = a; bestB = b; }
                }
            var sorted = grad.Skip(lo + 2).Take(hi - lo - 4).OrderBy(g => g).ToArray();
            double median = sorted.Length > 0 ? sorted[sorted.Length / 2] : 0;
            return best > 0 && best > 8 * Math.Max(median, 0.5) ? (bestA, bestB - bestA) : fallback;
        }
        catch { return fallback; }
    }

    /// <summary>Compilations qui contiennent le jeu : leur titre comprend tout le titre du jeu, suivi d'autre chose.</summary>
    private static IEnumerable<IndexEntry> Bundles(List<IndexEntry> index, string title, string region)
    {
        string n = Norm(title);
        if (n.Length == 0) return Enumerable.Empty<IndexEntry>();
        var pattern = new Regex(@"(^| )" + Regex.Escape(n) + @"( |$)");
        return index.Where(e => e.N != n && e.N.Length > n.Length && e.N.Contains(n, StringComparison.Ordinal) && pattern.IsMatch(e.N) && (e.T.Contains('+') || e.T.Contains(" & ") || Regex.IsMatch(e.T, @"\b(Collection|Trilogy|Bundle|Pack)\b", RegexOptions.IgnoreCase)))
            .OrderByDescending(e => RegionBonus(e.R, region)).ThenBy(e => e.N.Length);
    }

    private static async Task<string?> FromLibretroAsync(CoverQuery q)
    {
        string system = q.Console.Libretro!;
        string baseUrl = "https://thumbnails.libretro.com/" + Uri.EscapeDataString(system) + "/Named_Boxarts/";
        var index = await IndexAsync("libretro-" + system, () => DownloadLibretroAsync(baseUrl));
        var hit = index == null ? null : Match(index, q.Title, q.Region);
        return hit == null ? null : (await DownloadImageAsync(baseUrl + Uri.EscapeDataString(hit.I), q)).File;
    }

    /// <summary>
    /// Carte générique des jeux dématérialisés (GameTDB) : presque entièrement rouge Nintendo, contrairement aux vraies
    /// jaquettes Switch qui n'ont qu'un bandeau rouge en haut.
    /// </summary>
    public static bool IsGenericCard(byte[] data)
    {
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new MemoryStream(data);
            bmp.DecodePixelWidth = 40;
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.EndInit();
            var px = new System.Windows.Media.Imaging.FormatConvertedBitmap(bmp, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int w = px.PixelWidth, h = px.PixelHeight;
            var buffer = new byte[w * h * 4];
            px.CopyPixels(buffer, w * 4, 0);
            int red = 0;
            for (int i = 0; i < buffer.Length; i += 4)
                if (buffer[i + 2] > 170 && buffer[i + 1] < 70 && buffer[i] < 80) red++;
            return red > w * h * 0.5;
        }
        catch { return false; }
    }

    private static async Task<(string? File, bool Placeholder)> DownloadImageAsync(string url, CoverQuery q)
    {
        await Downloads.WaitAsync();
        try
        {
            using var response = await Http.GetAsync(url);
            if (response.StatusCode != HttpStatusCode.OK) return (null, false);
            string type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return (null, false);
            byte[] data = await response.Content.ReadAsByteArrayAsync();
            if (data.Length < 2048) return (null, false);
            if (q.Console == ConsoleCatalog.Switch && IsGenericCard(data)) return (null, true);
            Directory.CreateDirectory(Folder);
            string ext = type.Contains("png") ? ".png" : ".jpg";
            string target = Path.Combine(Folder, FileBase(q) + ext);
            // Nom temporaire unique : deux recherches simultanées du même jeu ne se gênent pas.
            string tmp = $"{target}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(tmp, data);
                File.Move(tmp, target, true);
            }
            finally { try { File.Delete(tmp); } catch { } }
            return (target, false);
        }
        finally { Downloads.Release(); }
    }

    // ───────────── Bases de titres ─────────────
    private static Task<List<IndexEntry>?> IndexAsync(string name, Func<Task<List<IndexEntry>>> download)
    {
        lock (Gate)
        {
            if (!Indexes.TryGetValue(name, out var task))
            {
                // Une base qui n'a pas pu être lue est retentée à la recherche suivante.
                task = LoadIndexAsync(name, download);
                Indexes[name] = task;
                _ = task.ContinueWith(t => { if (t.Result == null) lock (Gate) Indexes.Remove(name); });
            }
            return task;
        }
    }

    private static async Task<List<IndexEntry>?> LoadIndexAsync(string name, Func<Task<List<IndexEntry>>> download)
    {
        string file = Path.Combine(Folder, "base-" + Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-") + ".json");
        TitleIndex? cached = File.Exists(file) ? await Task.Run(() => Store.Load<TitleIndex>(file)) : null;
        if (cached != null && cached.Entries.Count > 0 && DateTime.UtcNow - cached.Date < TimeSpan.FromDays(30)) return cached.Entries;
        try
        {
            var entries = await download();
            if (entries.Count > 0)
            {
                Directory.CreateDirectory(Folder);
                await Task.Run(() => Store.Save(file, new TitleIndex { Date = DateTime.UtcNow, Entries = entries }));
                Log.Info($"Base de jaquettes {name} : {entries.Count} titres.");
                return entries;
            }
        }
        catch (Exception e) { Log.Error("Base de jaquettes " + name, e); }
        return cached?.Entries.Count > 0 ? cached.Entries : null;   // ancienne base plutôt que rien
    }

    /// <summary>Base GameTDB (XML zippé) : titre anglais, identifiant, région de chaque jeu.</summary>
    private static async Task<List<IndexEntry>> DownloadTdbAsync(string sys)
    {
        byte[] zip = await Http.GetByteArrayAsync($"https://www.gametdb.com/{sys}tdb.zip?LANG=EN");
        return await Task.Run(() =>
        {
            var list = new List<IndexEntry>();
            using var archive = new ZipArchive(new MemoryStream(zip));
            var entry = archive.Entries.FirstOrDefault(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
            if (entry == null) return list;
            using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = true });
            while (reader.ReadToFollowing("game"))
            {
                string name = reader.GetAttribute("name") ?? "";
                string id = "", region = "", title = "";
                using (var game = reader.ReadSubtree())
                {
                    game.Read();   // <game>
                    game.Read();
                    while (!game.EOF)
                    {
                        if (game.NodeType == XmlNodeType.Element && game.Name is "id" or "region")
                        {
                            bool isId = game.Name == "id";
                            string value = game.ReadElementContentAsString().Trim();   // avance déjà au nœud suivant
                            if (isId) id = value; else region = value;
                            continue;
                        }
                        if (game.NodeType == XmlNodeType.Element && game.Name == "locale" && game.GetAttribute("lang") == "EN" && title.Length == 0)
                        {
                            using (var locale = game.ReadSubtree())
                                if (locale.ReadToDescendant("title")) title = locale.ReadElementContentAsString().Trim();
                        }
                        else if (game.NodeType == XmlNodeType.Element && game.Depth == 1)
                        {
                            game.Skip();   // autres éléments du jeu : passés d'un bloc
                            continue;
                        }
                        game.Read();
                    }
                }
                if (id.Length == 0) continue;
                if (title.Length == 0) title = TagRx.Replace(name, "").Trim();
                list.Add(new IndexEntry { T = title, N = Norm(title), I = id, R = region });
            }
            return list;
        });
    }

    /// <summary>Liste du dossier Named_Boxarts du serveur de vignettes libretro.</summary>
    private static async Task<List<IndexEntry>> DownloadLibretroAsync(string url)
    {
        string html = await Http.GetStringAsync(url);
        return Regex.Matches(html, "href=\"([^\"/]+\\.png)\"").Select(m => Uri.UnescapeDataString(m.Groups[1].Value)).Distinct()
            .Select(f => new IndexEntry { T = f[..^4], N = Norm(f[..^4]), I = f, R = RegionFromTags(f) }).ToList();
    }

    // ───────────── Correspondance des titres ─────────────
    /// <summary>Titre comparable : sans étiquettes ( (Europe), [0100…] ), sans accents ni ponctuation, sans « the ».</summary>
    public static string Norm(string title)
    {
        string s = TagRx.Replace(title, " ").Replace("&", " and ").Replace("'", "").Replace("’", "").Replace("™", "").Replace("®", "").Replace("©", "");
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t != "the"));
    }

    /// <summary>Ressemblance de deux titres normalisés (0 à 1). Les numéros doivent être identiques (Galaxy ≠ Galaxy 2).</summary>
    public static double Similarity(string a, string b)
    {
        if (a == b) return 1;
        var ta = a.Split(' ');
        var tb = b.Split(' ');
        static bool IsNumber(string t) => t.All(char.IsDigit) || Numerals.Contains(t);
        if (!ta.Where(IsNumber).ToHashSet().SetEquals(tb.Where(IsNumber))) return 0;
        // Mots comptés avec leurs répétitions : « Galaxy 2 » ne ressemble pas à « Galaxy + Galaxy 2 ».
        var rest = tb.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
        int common = 0;
        foreach (string t in ta)
            if (rest.TryGetValue(t, out int n) && n > 0) { common++; rest[t] = n - 1; }
        return 2.0 * common / (ta.Length + tb.Length);
    }

    public static IndexEntry? Match(List<IndexEntry> index, string title, string region)
    {
        string n = Norm(title);
        if (n.Length == 0) return null;
        IndexEntry? best = null;
        double bestScore = 0;
        var words = n.Split(' ');
        foreach (var e in index)
        {
            // Trop peu de mots en commun pour atteindre 0,8 : écarté sans découper le titre. Un mot commun est toujours contenu
            // dans l'autre titre, donc ce compte n'est jamais inférieur au vrai : aucun bon résultat n'est perdu.
            int common = 0;
            foreach (string w in words) if (e.N.Contains(w, StringComparison.Ordinal)) common++;
            if (2.0 * common / (words.Length + 1 + e.N.AsSpan().Count(' ')) < 0.8) continue;
            double s = Similarity(n, e.N);
            if (s < 0.8) continue;
            s += RegionBonus(e.R, region);
            if (s > bestScore) { bestScore = s; best = e; }
        }
        return best;
    }

    /// <summary>Régions GameTDB à essayer : toujours le français d'abord, puis l'anglais, puis la région du jeu et les autres.</summary>
    private static string[] PreferredRegions(string region) => region switch
    {
        "us" => new[] { "FR", "EN", "US", "JA" },
        "jp" => new[] { "FR", "EN", "JA", "US" },
        _ => new[] { "FR", "EN", "US", "DE", "ES", "IT", "JA" },
    };

    /// <summary>Petit bonus de région : version française d'abord, puis celle du fichier, l'Europe, le monde, les États-Unis.</summary>
    private static double RegionBonus(string entryRegion, string wanted)
    {
        string r = entryRegion.ToLowerInvariant();
        if (r == "fr" || r.Contains("fra") || r.Contains("france")) return 0.05;
        // Régions GameTDB (PAL, USA, JPN…) ou codes courts tirés des noms de fichiers libretro (eu, us, jp).
        bool eu = r == "eu" || r.Contains("pal") || r.Contains("eur") || r.Contains("fra") || r.Contains("france");
        bool us = r == "us" || r.Contains("usa") || r.Contains("ntsc-u");
        bool jp = r == "jp" || r.Contains("jpn") || r.Contains("japan") || r.Contains("ntsc-j");
        bool world = r.Contains("all") || r.Contains("world");
        if (wanted == "eu" && eu || wanted == "us" && us || wanted == "jp" && jp) return 0.03;
        if (r.Contains("fra") || r.Contains("france")) return 0.025;
        if (eu) return 0.02;
        if (world) return 0.015;
        if (us) return 0.01;
        return jp ? 0 : 0.005;
    }

    private static string RegionFromTdb(string tdbRegion, string fallback)
    {
        string r = tdbRegion.ToLowerInvariant();
        if (r.Contains("pal") || r.Contains("eur")) return "eu";
        if (r.Contains("usa") || r.Contains("ntsc-u")) return "us";
        if (r.Contains("jpn") || r.Contains("ntsc-j")) return "jp";
        return fallback;
    }

    /// <summary>Région indiquée dans le nom d'un fichier : (Europe), (France), [US], (Japan)…</summary>
    public static string RegionFromTags(string fileName)
    {
        foreach (Match m in TagRx.Matches(fileName))
        {
            string t = m.Value.ToLowerInvariant();
            if (Regex.IsMatch(t, @"\b(france|fr)\b") && !t.Contains(',')) return "fr";   // « (France) » ; pas « (En,Fr,De) »
            if (Regex.IsMatch(t, @"\b(europe|france|eur?|pal|fr|germany|spain|italy|uk)\b")) return "eu";
            if (Regex.IsMatch(t, @"\b(usa|us|ntsc-u)\b")) return "us";
            if (Regex.IsMatch(t, @"\b(japan|jpn?|ntsc-j)\b")) return "jp";
        }
        return "";
    }
}
