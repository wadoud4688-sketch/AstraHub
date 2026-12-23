using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Où en est un composant : recherche en cours, à jour, nouvelle version, échec, ou à vérifier soi-même sur le site du fabricant.</summary>
public enum PartState { Checking, UpToDate, Newer, Failed, Manual }

/// <summary>Ce qu'une source officielle annonce pour un composant : phrase prête à afficher, date de sortie si elle est connue, page à ouvrir.</summary>
public sealed record PartUpdate(PartState State, string Text = "", string When = "", string Url = "", string Tip = "")
{
    /// <summary>La nouvelle version seule, pour ne l'annoncer qu'une fois.</summary>
    public string Version { get; init; } = "";
    /// <summary>Site indépendant qui a donné l'information ; vide : le fabricant lui-même.</summary>
    public string By { get; init; } = "";
}

/// <summary>
/// Nouvelles versions des composants, demandées aux sources officielles : site d'AMD (pilote graphique), Windows Update (Windows),
/// Samsung (micrologiciel des SSD) et ASUS (BIOS). AstraHub ne télécharge et n'installe rien ici : il prévient, et ouvre la page
/// officielle. Seul le modèle du composant est envoyé. MSI, Gigabyte et ASRock refusent les programmes sur leur site : leurs BIOS
/// sont suivis par un site indépendant, nommé à l'écran (<see cref="BiosWatch"/>). Carte absente de ce site : AstraHub propose la
/// page du fabricant au lieu d'annoncer une version qu'il n'a pas pu lire.
/// </summary>
public sealed class PartUpdates
{
    public const string Gpu = "pilote", Bios = "bios", Windows = "windows";
    public static string Disk(DiskInfo d) => $"disque {d.Index} {d.Firmware}";

    private const string SamsungPage = "https://semiconductor.samsung.com/consumer-storage/support/tools/";
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(6), Retry = TimeSpan.FromMinutes(10), Patience = TimeSpan.FromSeconds(40);
    private static readonly HttpClient Http = CreateClient();
    /// <summary>Contrôles automatiques : aucune demande n'est envoyée.</summary>
    internal static bool Offline;

    private readonly ConcurrentDictionary<string, PartUpdate> _parts = new();
    private readonly Dictionary<string, DateTime> _next = new();
    private Task<string>? _samsung;
    private DateTime _samsungAt;

    /// <summary>Un composant a une réponse. Hors du fil de l'interface.</summary>
    public event Action? Changed;
    public PartUpdate? Of(string key) => _parts.GetValueOrDefault(key);
    public bool Checking => _parts.Values.Any(p => p.State == PartState.Checking);
    public DateTime? CheckedAt { get; private set; }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = Patience };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AstraHub (Windows)");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.8");
        return client;
    }

    /// <summary>Lance les recherches qui manquent, au plus une fois toutes les 6 heures par composant. À appeler page affichée.</summary>
    public void Check(PcSheet sheet, IReadOnlyList<DiskInfo> disks)
    {
        if (Offline) return;
        if (sheet.Gpus.FirstOrDefault(g => !Checkup.IsIntegrated(g))?.Name.Trim() is { } card && AmdSite.ProductPage(card) is { } page)
            Start(Gpu, async ct => AmdSite.InstalledVersion(card) is { } have ? FromAmd(await AmdSite.ReleasesAsync(card, ct), have, page) : null);
        Start(Windows, async ct => FromWindows(await App.Drivers.WindowsOffersAsync().WaitAsync(TimeSpan.FromMinutes(3), ct)));
        _ = StartBios(sheet);
        foreach (var d in disks.Where(d => d.Firmware.Length > 0 && d.Model.Contains("Samsung", StringComparison.OrdinalIgnoreCase)))
            Start(Disk(d), async _ => FromSamsung(await SamsungAsync(), d.Firmware));
    }

    private Task _bios = Task.CompletedTask;
    private bool _biosRead;

    private Task StartBios(PcSheet sheet)
    {
        if (sheet.Bios.Length == 0) return Task.CompletedTask;
        lock (_next) return _bios = Start(Bios, ct => BiosAsync(sheet.Board, sheet.Bios, ct)) ?? _bios;
    }

    /// <summary>Réponse sur le BIOS, demandée si celle d'avant date de plus de 6 heures. Null : pas de réponse, ou aucune source.</summary>
    internal async Task<PartUpdate?> BiosNowAsync(PcSheet sheet)
    {
        await StartBios(sheet);
        return _biosRead ? Of(Bios) : null;
    }

    /// <summary>Null : la réponse d'avant est encore valable, ou en route.</summary>
    private Task? Start(string key, Func<CancellationToken, Task<PartUpdate?>> ask)
    {
        lock (_next)
        {
            if (_next.TryGetValue(key, out var next) && DateTime.UtcNow < next) return null;
            _next[key] = DateTime.UtcNow + Fresh;
        }
        _parts.TryAdd(key, new PartUpdate(PartState.Checking));
        return Task.Run(async () =>
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                if (await ask(limit.Token) is { } answer)
                {
                    _parts[key] = answer;
                    if (answer.State is PartState.Newer or PartState.UpToDate) CheckedAt = DateTime.Now;
                    if (answer.State == PartState.Newer) Log.Info($"Nouvelle version ({key}) : {answer.Text} {answer.When}".TrimEnd());
                }
                else _parts.TryRemove(key, out _);   // aucune source officielle pour ce modèle
            }
            catch (Exception e)
            {
                Log.Info($"Nouvelle version ({key}) : vérification impossible ({e.GetBaseException().Message})");
                _parts[key] = new PartUpdate(PartState.Failed, "Vérification impossible pour l'instant", Tip: "Pas de connexion, ou le site officiel n'a pas répondu comme prévu. AstraHub réessaiera plus tard.");
                lock (_next) _next[key] = DateTime.UtcNow + Retry;
            }
            Changed?.Invoke();
        });
    }

    private static string Day(DateTime? d) => d?.ToString("dd/MM/yyyy") ?? "";

    // ───────────── Carte graphique ─────────────
    internal static PartUpdate FromAmd(IReadOnlyList<AmdRelease> releases, Version have, string page)
    {
        if (releases.Count == 0) throw new InvalidDataException("aucune version sur la page d'AMD");
        // La version certifiée d'abord ; une version facultative n'est annoncée que si elle est plus récente encore.
        var best = releases.OrderByDescending(r => r.Version).ThenByDescending(r => r.Whql).First();
        if (best.Version <= have) return new PartUpdate(PartState.UpToDate, "Pilote à jour");
        return new PartUpdate(PartState.Newer, $"Adrenalin {best.Version} disponible" + (best.Whql ? "" : " (facultatif)"), Day(best.Date), page, "Ouvre la page officielle d'AMD. L'onglet Drivers d'AstraHub peut aussi l'installer.");
    }

    // ───────────── Windows ─────────────
    internal static PartUpdate FromWindows(IReadOnlyList<WindowsOffer> offers)
    {
        if (offers.Count == 0) return new PartUpdate(PartState.UpToDate, "Windows à jour");
        var first = offers.OrderBy(o => o.Optional).ThenByDescending(o => o.Date ?? DateTime.MinValue).First();
        string kb = Regex.Match(first.Title, @"\bKB\d{6,8}\b", RegexOptions.IgnoreCase).Value.ToUpperInvariant();
        string name = kb.Length > 0 ? "Mise à jour " + kb : first.Title.Length > 60 ? first.Title[..60].TrimEnd() + "…" : first.Title;
        string more = offers.Count > 1 ? $" (et {offers.Count - 1} autre{(offers.Count > 2 ? "s" : "")})" : first.Optional ? " (facultative)" : "";
        return new PartUpdate(PartState.Newer, $"{name} disponible{more}", Day(first.Date), "ms-settings:windowsupdate", string.Join("\n", offers.Select(o => o.Title)) + "\nOuvre Windows Update.");
    }

    // ───────────── SSD Samsung ─────────────
    private Task<string> SamsungAsync()
    {
        lock (_next)
        {
            // Une seule lecture de la page pour tous les SSD.
            if (_samsung == null || _samsung.IsFaulted || _samsung.IsCanceled || DateTime.UtcNow - _samsungAt > Fresh) { _samsung = Http.GetStringAsync(SamsungPage); _samsungAt = DateTime.UtcNow; }
            return _samsung;
        }
    }

    /// <summary>
    /// Même famille de micrologiciel, et numéro plus grand ? Chez Samsung, « 4B2QGXA7 » devient « 5B2QGXA7 » et « SVT03B6Q » devient
    /// « SVT04B6Q » : seul le numéro change, le reste désigne le modèle. Null : autre famille, donc autre disque.
    /// </summary>
    internal static int? CompareFirmware(string a, string b)
    {
        static (string Family, int Number)? Split(string f) =>
            Regex.Match(f, @"^(\d)([A-Z]\d[A-Z0-9]{5})$") is { Success: true } nvme ? (nvme.Groups[2].Value, int.Parse(nvme.Groups[1].Value))
            : Regex.Match(f, @"^([A-Z]{3})(\d\d)([A-Z0-9]{3})$") is { Success: true } sata ? (sata.Groups[1].Value + sata.Groups[3].Value, int.Parse(sata.Groups[2].Value)) : null;
        return Split(a.Trim().ToUpperInvariant()) is { } x && Split(b.Trim().ToUpperInvariant()) is { } y && x.Family == y.Family ? x.Number.CompareTo(y.Number) : null;
    }

    internal static PartUpdate? FromSamsung(string html, string have)
    {
        var listed = Regex.Matches(html, @"\bISO ([0-9A-Z]{8})\b");
        if (listed.Count == 0) throw new InvalidDataException("aucun micrologiciel sur la page de Samsung");
        var best = listed.Where(m => CompareFirmware(m.Groups[1].Value, have) != null).OrderByDescending(m => CompareFirmware(m.Groups[1].Value, have)).FirstOrDefault();
        if (best == null) return null;
        if (CompareFirmware(best.Groups[1].Value, have) <= 0) return new PartUpdate(PartState.UpToDate, "Micrologiciel à jour");
        // La date suit la version, avant le modèle suivant. Samsung n'écrit que le mois, et pas pour tous les modèles.
        int next = html.IndexOf("download-list-tit", best.Index, StringComparison.Ordinal);
        var date = Regex.Match(next < 0 ? html[best.Index..] : html[best.Index..next], @"\(Release\s*:\s*([A-Z][a-z]+ \d{4})\)");
        string when = date.Success && DateTime.TryParseExact(date.Groups[1].Value, "MMMM yyyy", CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out var month) ? month.ToString("MMMM yyyy") : "";
        return new PartUpdate(PartState.Newer, $"Micrologiciel {best.Groups[1].Value} disponible", when, SamsungPage, "Ouvre la page officielle de Samsung. Sauvegardez vos fichiers avant de mettre à jour un SSD.");
    }

    // ───────────── BIOS ─────────────
    private async Task<PartUpdate?> BiosAsync(string board, string bios, CancellationToken ct)
    {
        _biosRead = false;
        if (BiosPage(board) is not { } site) return null;
        if (site.Maker != "ASUS")
        {
            var byHand = new PartUpdate(PartState.Manual, $"Vérifier le BIOS sur le site de {site.Maker}", Url: site.Page,
                Tip: $"{site.Maker} ne laisse pas les programmes consulter son site. Comparez la version affichée là-bas avec la vôtre ({bios}) ; l'installation reste entre vos mains.");
            try
            {
                var o = App.Settings.Bios;
                // La page de la carte est retrouvée une fois pour toutes dans le plan du site ; ensuite, une seule page est lue.
                if (o.Board != board || o.Page.Length == 0)
                {
                    string? name = BiosWatch.PageName(await Http.GetStringAsync(BiosWatch.Site + "sitemap.xml", ct), site.Maker, site.Model);
                    if (name == null) { _biosRead = true; return byHand; }
                    (o.Board, o.Page) = (board, name);
                    App.SaveSettings();
                }
                using var answer = await Http.GetAsync(BiosWatch.Site + "mb/" + o.Page, ct);
                if (answer.StatusCode == System.Net.HttpStatusCode.NotFound) o.Page = "";   // page renommée : à retrouver au prochain passage
                var releases = BiosWatch.Releases(await answer.EnsureSuccessStatusCode().Content.ReadAsStringAsync(ct));
                _biosRead = true;
                return BiosWatch.Compare(site.Maker, board, bios, releases, site.Page) ?? byHand;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException)
            {
                // Sans réponse, le lien reste utile : la carte mère garde sa ligne, et la question sera reposée.
                Log.Info($"BIOS : {BiosWatch.Source} n'a pas pu être lu ({e.GetBaseException().Message})");
                lock (_next) _next[Bios] = DateTime.UtcNow + Retry;
                return byHand;
            }
        }
        string json = await Http.GetStringAsync("https://www.asus.com/support/api/product.asmx/GetPDBIOS?website=global&model=" + Uri.EscapeDataString(site.Model), ct);
        _biosRead = true;
        return FromAsus(json, bios, site.Page) ?? new PartUpdate(PartState.Manual, "Vérifier le BIOS sur le site d'ASUS", Url: site.Page, Tip: $"ASUS ne donne pas la liste des BIOS de ce modèle. Votre version : {bios}.");
    }

    /// <summary>Fabricant de la carte mère, modèle nu et page officielle du BIOS, d'après le nom affiché sur la fiche.</summary>
    internal static (string Maker, string Model, string Page)? BiosPage(string board)
    {
        string After(string maker) => Regex.Replace(board[maker.Length..], @"\s*\(MS-[0-9A-Z]+\)", "", RegexOptions.IgnoreCase).Trim();
        bool Is(string maker) => board.StartsWith(maker + " ", StringComparison.OrdinalIgnoreCase);
        if (Is("ASUSTeK")) return ("ASUS", After("ASUSTeK"), $"https://www.asus.com/supportonly/{Uri.EscapeDataString(After("ASUSTeK").ToLowerInvariant())}/helpdesk_bios/");
        if (Is("MSI"))
        {
            string model = After("MSI");   // un portable MSI ne donne que « MS-17K4 » : page d'assistance générale
            return ("MSI", model, model.StartsWith("MS-", StringComparison.OrdinalIgnoreCase) ? "https://www.msi.com/support" : $"https://www.msi.com/Motherboard/{Uri.EscapeDataString(Regex.Replace(model, @"\s+", "-"))}/support");
        }
        if (Is("Gigabyte")) return ("Gigabyte", After("Gigabyte"), "https://www.gigabyte.com/Support");
        if (Is("ASRock")) return ("ASRock", After("ASRock"), "https://www.asrock.com/support/index.asp");
        return null;
    }

    /// <summary>Réponse d'ASUS : versions stables seulement (IsRelease = 1), une bêta n'est jamais annoncée.</summary>
    internal static PartUpdate? FromAsus(string json, string have, string page)
    {
        using var doc = JsonDocument.Parse(json);
        if (!int.TryParse(Regex.Match(have, @"\d+$").Value, out int installed)) return null;
        if (!doc.RootElement.TryGetProperty("Result", out var result) || result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("Obj", out var groups) || groups.ValueKind != JsonValueKind.Array) return null;
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var best = groups.EnumerateArray().Where(g => Str(g, "Name") == "BIOS" && g.TryGetProperty("Files", out var f) && f.ValueKind == JsonValueKind.Array)
            .SelectMany(g => g.GetProperty("Files").EnumerateArray()).Where(f => Str(f, "IsRelease") == "1")
            .Select(f => (Version: int.TryParse(Str(f, "Version"), out int v) ? v : 0, Date: Str(f, "ReleaseDate"))).Where(f => f.Version > 0).OrderByDescending(f => f.Version).FirstOrDefault();
        if (best.Version == 0) return null;
        if (best.Version <= installed) return new PartUpdate(PartState.UpToDate, "BIOS à jour");
        return new PartUpdate(PartState.Newer, $"BIOS {best.Version} disponible", Day(DateTime.TryParseExact(best.Date, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null), page,
            "Ouvre la page officielle d'ASUS. AstraHub ne télécharge jamais de BIOS.") { Version = best.Version.ToString(CultureInfo.InvariantCulture) };
    }
}
