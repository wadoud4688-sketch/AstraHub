using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Nouveau BIOS pour la carte mère : cherché une fois par jour, annoncé une fois par version, puis AstraHub ouvre la page du
/// fabricant. Il ne télécharge et n'installe jamais de BIOS. ASUS répond lui-même (<see cref="PartUpdates"/>) ; MSI, Gigabyte et
/// ASRock refusent les programmes, leurs sorties sont donc lues sur FlashMyBoard, un site indépendant qui les suit et accepte la
/// lecture de ses pages. L'écran dit toujours d'où vient l'information.
/// </summary>
public static class BiosWatch
{
    internal const string Site = "https://flashmyboard.com/", Source = "FlashMyBoard";
    internal sealed record Release(string Version, DateTime Date, bool Beta);

    private static Timer? _timer;
    private static int _busy;

    /// <summary>Un BIOS plus récent mérite d'être annoncé. Hors du fil de l'interface.</summary>
    public static event Action<PartUpdate, PcSheet>? Found;

    /// <summary>Premier regard deux minutes après l'ouverture, puis chaque heure : la question n'est posée qu'une fois par jour, jamais pendant une partie.</summary>
    public static void Start() => _timer ??= new Timer(_ => _ = LookAsync(), null, TimeSpan.FromMinutes(2), TimeSpan.FromHours(1));

    internal static bool Due(BiosOptions o, DateTime now) => o.Notify && (o.LastCheck > now || now - o.LastCheck >= TimeSpan.FromDays(1));

    /// <summary>Annoncer cette version ? Pas si elle a été ignorée, ni avant la date d'un « Plus tard ».</summary>
    internal static bool Wanted(BiosOptions o, string version, DateTime now) => o.Notify && version.Length > 0 && version != o.Skipped && (version != o.Told || now >= o.Remind);

    private static async Task LookAsync()
    {
        var o = App.Settings.Bios;
        if (PartUpdates.Offline || UpdateService.Playing || !Due(o, DateTime.Now) || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var sheet = await PcSheet.LoadAsync();
            if (await App.Parts.BiosNowAsync(sheet) is not { } answer) return;   // pas de réponse : nouvel essai dans une heure
            o.LastCheck = DateTime.Now;
            App.SaveSettings();
            if (answer.State == PartState.Newer && Wanted(o, answer.Version, DateTime.Now)) Found?.Invoke(answer, sheet);
        }
        catch (Exception e) { Log.Error("Recherche d'un nouveau BIOS", e); }
        finally { Volatile.Write(ref _busy, 0); }
    }

    // ───────────── Lecture de FlashMyBoard ─────────────
    /// <summary>Lettres et chiffres seulement : « B650 GAMING PLUS WIFI » et « B650_Gaming_Plus_WiFi » sont la même carte.</summary>
    private static string Key(string name) => new(name.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>Page de la carte mère, d'après le plan du site. Null : carte absente, ou plusieurs révisions que rien ne départage (leurs BIOS diffèrent).</summary>
    internal static string? PageName(string sitemap, string maker, string model)
    {
        string wanted = Key(maker + model);
        var pages = Regex.Matches(sitemap, @"<loc>https://flashmyboard\.com/mb/([^<\s""?#]+)</loc>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Distinct()
            .Where(p => Key(Regex.Replace(Uri.UnescapeDataString(p), @"_*\(rev\.[^)]*\)$", "", RegexOptions.IgnoreCase)) == wanted).Take(2).ToList();
        return pages.Count == 1 ? pages[0] : null;
    }

    /// <summary>Versions publiées, telles que la page les range : version, date, bêta ou non.</summary>
    internal static IReadOnlyList<Release> Releases(string html)
    {
        // La page porte ses données en morceaux de texte JSON, à recoller avant de les lire.
        var text = new StringBuilder();
        foreach (Match m in Regex.Matches(html, @"self\.__next_f\.push\((\[1,""(?:[^""\\]|\\.)*""\])\)", RegexOptions.Singleline))
            using (var part = JsonDocument.Parse(m.Groups[1].Value)) text.Append(part.RootElement[1].GetString());
        string all = text.ToString();
        const string name = "\"bios_versions\":";
        int at = all.IndexOf(name, StringComparison.Ordinal);
        if (at < 0) throw new InvalidDataException("liste des BIOS introuvable sur la page");
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(all[(at + name.Length)..]));
        using var list = JsonDocument.ParseValue(ref reader);
        static string Str(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        if (list.RootElement.ValueKind != JsonValueKind.Array) return [];
        return list.RootElement.EnumerateArray()
            .Select(e => (Version: Str(e, "version").Trim(), Date: DateTime.TryParseExact(Str(e, "release_date"), "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d) ? d : default))
            .Where(v => v.Version.Length is > 0 and < 40 && v.Date != default)
            .Select(v => new Release(v.Version, v.Date, v.Version.Contains("beta", StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>
    /// Même écriture pour la version du site et celle que donne la carte mère. MSI publie « 7E26v1O4 » et la carte dit « 1.O4 »
    /// (« 7E26v1N » devient « 1.N0 ») ; une carte ASRock peut dire « P4.70 » pour 4.70.
    /// </summary>
    internal static string Plain(string maker, string version)
    {
        string v = Regex.Replace(version, @"[\(\[].*$", "").Trim().ToUpperInvariant();
        if (maker == "ASRock") return Regex.Replace(v, @"^[PL](?=\d)", "");
        if (maker != "MSI") return v;
        v = Regex.Replace(v, @"^[0-9A-Z]{4}V", "").Replace(".", "");
        return v.Length == 2 ? v + "0" : v;
    }

    /// <summary>
    /// Compare la version installée à la liste. Une nouvelle version n'est annoncée que si celle du PC est dans la liste, et qu'une
    /// version stable y porte une date plus récente. Null : la liste ne correspond pas à cette carte.
    /// </summary>
    internal static PartUpdate? Compare(string maker, string board, string have, IReadOnlyList<Release> all, string page)
    {
        // Le code « MS-7E26 » de la carte est aussi le début de ses BIOS : une liste d'une autre carte est écartée.
        if (maker == "MSI" && Regex.Match(board, @"\(MS-([0-9A-Z]{4})", RegexOptions.IgnoreCase) is { Success: true } code)
            all = all.Where(r => r.Version.StartsWith(code.Groups[1].Value, StringComparison.OrdinalIgnoreCase)).ToList();
        if (all.Where(r => !r.Beta).OrderByDescending(r => r.Date).FirstOrDefault() is not { } newest) return null;
        string mine = Plain(maker, have), day = $"{newest.Date:dd/MM/yyyy}", open = $"Ouvre la page officielle de {maker}. AstraHub ne télécharge jamais de BIOS.";
        var installed = all.Where(r => Plain(maker, r.Version) == mine).ToList();
        if (installed.Count == 0)
            return new PartUpdate(PartState.Manual, $"Dernier BIOS connu : {newest.Version}", day, page, $"Votre version ({have}) n'est pas dans la liste de {Source}, un site indépendant : à comparer vous-même. {open}");
        return newest.Date > installed.Max(r => r.Date) && Plain(maker, newest.Version) != mine
            ? new PartUpdate(PartState.Newer, $"BIOS {newest.Version} disponible", day, page, $"Repéré par {Source}, un site indépendant qui suit les sorties de {maker}. {open}") { Version = newest.Version, By = Source }
            : new PartUpdate(PartState.UpToDate, "BIOS à jour", "d'après " + Source, page, $"{Source} est un site indépendant qui suit les sorties de {maker}. {open}");
    }
}
