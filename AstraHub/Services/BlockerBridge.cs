using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Pont AstraHub ↔ AstraBlocker, par la messagerie native de Chrome, Edge et Brave (rien ne passe par Internet).
/// De temps en temps, l'extension donne ses compteurs et les régies qu'elle a apprises partout : le navigateur lance
/// pour cela AstraHub.exe en « hôte » (sans fenêtre ni élévation, une fraction de seconde), qui range ces chiffres dans
/// le dossier de données et se ferme. AstraHub les affiche dans le hub Sécurité et peut ajouter les régies apprises à
/// son anti-pub (liste désactivée par défaut). Seule l'extension AstraBlocker chargée depuis le dossier d'AstraHub est
/// autorisée : le navigateur vérifie son identifiant avant de lancer l'hôte.
/// </summary>
public static class BlockerBridge
{
    public const string HostName = "com.astrahub.astrablocker";
    public const string LearnedListFile = "astrablocker.txt";
    public const string LearnedListName = "Régies apprises par AstraBlocker";
    private const int MaxMessage = 1 << 20;
    private const int MaxHosts = 3000;
    private static readonly string[] Names = { "Chrome", "Edge", "Brave", "Chromium" };

    public static string ManifestPath => Path.Combine(AppPaths.Root, "astrablocker-pont.json");
    /// <summary>Fichier des chiffres reçus (modifiable par un banc de test).</summary>
    public static string StatePath { get; set; } = Path.Combine(AppPaths.Root, "astrablocker-etat.json");

    public sealed class Report
    {
        public DateTime At { get; set; }
        public string Version { get; set; } = "";
        public long Pub { get; set; }
        public long Popup { get; set; }
        public long Lien { get; set; }
        public long Cookie { get; set; }
        public int Appris { get; set; }
        public int Coupes { get; set; }
        public List<string> Partout { get; set; } = new();
        /// <summary>Décompte par jour (« 2026-12-25 »), 70 jours au plus.</summary>
        public Dictionary<string, Day> Jours { get; set; } = new();
    }

    /// <summary>Une journée : pubs et traceurs, pop-ups, sites d'arnaque arrêtés, sponsors passés et secondes gagnées.</summary>
    public sealed class Day
    {
        public long Pub { get; set; }
        public long Popup { get; set; }
        public long Arnaque { get; set; }
        public long Sponsor { get; set; }
        public long Gagne { get; set; }
    }

    /// <summary>Somme des <paramref name="days"/> derniers jours se terminant à <paramref name="last"/> compris.</summary>
    public static Day Sum(Report r, DateOnly last, int days)
    {
        var t = new Day();
        for (int i = 0; i < days; i++)
            if (r.Jours.TryGetValue(last.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out var d))
            {
                t.Pub += d.Pub; t.Popup += d.Popup; t.Arnaque += d.Arnaque; t.Sponsor += d.Sponsor; t.Gagne += d.Gagne;
            }
        return t;
    }

    private const int MaxDays = 70;
    private const long MaxPerDay = 100_000_000;

    private static Dictionary<string, Day> Days(JsonNode? n)
    {
        var days = new Dictionary<string, Day>(StringComparer.Ordinal);
        if (n is not JsonObject o) return days;
        foreach (var (key, value) in o)
        {
            if (days.Count >= MaxDays) break;
            if (value is not JsonObject v || !DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
            long C(string k) => Math.Min(Count(v[k]), MaxPerDay);
            days[key] = new Day { Pub = C("pub"), Popup = C("popup"), Arnaque = C("arnaque"), Sponsor = C("sponsor"), Gagne = Math.Min(C("gagne"), 86_400 * 4) };
        }
        return days;
    }

    public sealed class Snapshot
    {
        public Dictionary<string, Report> Navigateurs { get; set; } = new();
    }

    // ───────── Côté navigateur : l'hôte ─────────
    /// <summary>Le navigateur lance l'hôte avec l'origine de l'extension en argument (« chrome-extension://id/ »).</summary>
    public static bool IsHostCall(string[] args) => args.Any(a => a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase));

    /// <summary>Un message lu sur l'entrée standard, une réponse écrite sur la sortie standard, puis fin.</summary>
    public static int RunHost(string[] args)
    {
        try
        {
            using var input = Console.OpenStandardInput();
            using var output = Console.OpenStandardOutput();
            return Serve(input, output) ? 0 : 1;
        }
        catch { return 1; }
    }

    public static bool Serve(Stream input, Stream output)
    {
        var msg = ReadMessage(input);
        JsonObject reply;
        bool ok = msg != null && Accept(msg);
        reply = ok ? new JsonObject { ["ok"] = true, ["astrahub"] = App.VersionLabel } : new JsonObject { ["ok"] = false };
        WriteMessage(output, reply);
        return ok;
    }

    /// <summary>Message du navigateur : longueur sur 4 octets (ordre de la machine), puis du JSON en UTF-8.</summary>
    public static JsonNode? ReadMessage(Stream s)
    {
        var head = new byte[4];
        if (!ReadExactly(s, head)) return null;
        int len = BitConverter.ToInt32(head, 0);
        if (len <= 0 || len > MaxMessage) return null;
        var body = new byte[len];
        if (!ReadExactly(s, body)) return null;
        try { return JsonNode.Parse(body); } catch { return null; }
    }

    private static bool ReadExactly(Stream s, byte[] buf)
    {
        int got = 0;
        while (got < buf.Length)
        {
            int n = s.Read(buf, got, buf.Length - got);
            if (n <= 0) return false;
            got += n;
        }
        return true;
    }

    public static void WriteMessage(Stream s, JsonNode reply)
    {
        byte[] body = Encoding.UTF8.GetBytes(reply.ToJsonString());
        s.Write(BitConverter.GetBytes(body.Length), 0, 4);
        s.Write(body, 0, body.Length);
        s.Flush();
    }

    /// <summary>Vérifie le message de l'extension et range ses chiffres (un bloc par navigateur).</summary>
    public static bool Accept(JsonNode msg)
    {
        if (msg is not JsonObject o || Int(o["v"]) != 1) return false;
        string name = Names.FirstOrDefault(n => n == Str(o["navigateur"])) ?? "";
        if (name.Length == 0) return false;
        var total = o["total"] as JsonObject;
        var report = new Report
        {
            At = DateTime.UtcNow,
            Version = Regex.IsMatch(Str(o["version"]), @"^\d{1,4}(\.\d{1,4}){0,3}$") ? Str(o["version"]) : "",
            Pub = Count(total?["pub"]), Popup = Count(total?["popup"]), Lien = Count(total?["lien"]), Cookie = Count(total?["cookie"]),
            Appris = (int)Math.Min(Count(o["appris"]), 1_000_000), Coupes = (int)Math.Min(Count(o["coupes"]), 1_000_000),
            Partout = (o["partout"] as JsonArray ?? new JsonArray()).Take(MaxHosts).Select(Str).Where(ValidHost).Distinct(StringComparer.Ordinal).ToList(),
            Jours = Days(o["jours"]),
        };
        var snap = Load();
        snap.Navigateurs[name] = report;
        return Store.Save(StatePath, snap);
    }

    private static string Str(JsonNode? n) { try { return n?.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : ""; } catch { return ""; } }
    private static long Int(JsonNode? n) { try { return n?.GetValueKind() == JsonValueKind.Number ? (long)n.GetValue<double>() : -1; } catch { return -1; } }
    private static long Count(JsonNode? n) => Math.Clamp(Int(n), 0, long.MaxValue / 4);

    // ───────── Côté AstraHub ─────────
    public static Snapshot Load() => File.Exists(StatePath) ? Store.Load<Snapshot>(StatePath) : new Snapshot();

    // Une régie apprise ne va jamais dans le fichier hosts si elle touche un service dont Windows, les jeux ou les
    // navigateurs ont besoin (l'extension écarte déjà les plus courants ; ceci est un second filet).
    private static readonly Regex HostRx = new(@"^(?=.{4,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{1,62}$", RegexOptions.Compiled);
    private static readonly HashSet<string> Protected = new(StringComparer.Ordinal)
    {
        "microsoft.com", "windows.com", "windowsupdate.com", "msftconnecttest.com", "live.com", "office.com", "office.net", "msn.com",
        "bing.com", "azure.com", "azureedge.net", "windows.net", "xboxlive.com", "xbox.com", "google.com", "googleapis.com", "gstatic.com",
        "youtube.com", "ytimg.com", "googlevideo.com", "apple.com", "icloud.com", "mozilla.org", "mozilla.net", "steampowered.com",
        "steamcommunity.com", "steamcontent.com", "steamstatic.com", "epicgames.com", "unrealengine.com", "ea.com", "origin.com", "ubisoft.com",
        "ubi.com", "battle.net", "blizzard.com", "riotgames.com", "gog.com", "nvidia.com", "amd.com", "intel.com", "discord.com", "discordapp.com",
        "discord.gg", "github.com", "githubusercontent.com", "cloudflare.com", "cloudflare.net", "akamai.net", "akamaihd.net", "akamaized.net",
        "fastly.net", "cloudfront.net", "amazonaws.com", "digicert.com", "letsencrypt.org", "sectigo.com", "globalsign.com", "verisign.com",
    };

    private static string SiteOf(string host)
    {
        var p = host.Split('.');
        if (p.Length <= 2) return host;
        int n = p[^2].Length <= 3 && p[^1].Length <= 2 ? 3 : 2;
        return string.Join('.', p[^n..]);
    }

    public static bool ValidHost(string h) => HostRx.IsMatch(h) && !Protected.Contains(SiteOf(h)) && !Protected.Contains(h);

    /// <summary>
    /// Met à jour la liste « Régies apprises par AstraBlocker » de l'anti-pub (créée désactivée). Renvoie vrai si son
    /// contenu a changé : l'appelant réapplique alors l'anti-pub s'il est actif et que la liste est cochée.
    /// </summary>
    public static bool SyncLearnedList(SecurityOptions o, AdBlockService ab, out BlockList? list)
    {
        list = o.Lists.FirstOrDefault(l => Path.GetFileName(l.File) == LearnedListFile);
        var hosts = Load().Navigateurs.Values.SelectMany(r => r.Partout).Where(ValidHost).Distinct(StringComparer.Ordinal).OrderBy(h => h, StringComparer.Ordinal).ToList();
        if (list == null)
        {
            if (hosts.Count == 0) return false;
            list = new BlockList { Name = LearnedListName, File = LearnedListFile, BuiltIn = true, Enabled = false };
            int custom = o.Lists.FindIndex(l => l.File == "custom.txt");
            o.Lists.Insert(custom < 0 ? o.Lists.Count : custom, list);
        }
        string text = "# Régies apprises partout par AstraBlocker, mises à jour automatiquement (ne pas modifier)\r\n" + string.Concat(hosts.Select(h => h + "\r\n"));
        string old = ab.ReadList(list);
        if (old == text) return false;
        ab.WriteList(list, text);
        return true;
    }

    // ───────── Inscription auprès des navigateurs ─────────
    /// <summary>
    /// Déclare l'hôte auprès de Chrome, Edge et Brave (registre de l'utilisateur, HKCU) pour les identifiants de
    /// l'extension chargée depuis le dossier d'AstraHub. Ne fait rien si l'extension n'est pas préparée.
    /// </summary>
    public static void RegisterIfPrepared()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe == null || !AstraBlocker.IsInstalled || !Path.GetFileName(exe).Equals("AstraHub.exe", StringComparison.OrdinalIgnoreCase)) return;
            var browsers = AstraBlocker.Browsers();
            var ids = new SortedSet<string>(StringComparer.Ordinal) { IdForPath(AstraBlocker.Folder) };
            foreach (var b in browsers) foreach (string id in AstraBlocker.IdsIn(b)) ids.Add(id);
            byte[] manifest = Manifest(exe, ids);
            bool changed = !File.Exists(ManifestPath) || !File.ReadAllBytes(ManifestPath).AsSpan().SequenceEqual(manifest);
            if (changed) File.WriteAllBytes(ManifestPath, manifest);
            foreach (var b in browsers)
                foreach (string root in KeysFor(b.Name))
                {
                    using var k = Registry.CurrentUser.CreateSubKey($@"{root}\{HostName}");
                    if (k.GetValue(null) as string != ManifestPath) { k.SetValue(null, ManifestPath); changed = true; }
                }
            if (changed) Log.Info($"Pont AstraBlocker déclaré ({string.Join(", ", browsers.Select(b => b.Name))}).");
        }
        catch (Exception ex) { Log.Error("Pont AstraBlocker", ex); }
    }

    private static IEnumerable<string> KeysFor(string browser) => browser switch
    {
        "Chrome" => new[] { @"Software\Google\Chrome\NativeMessagingHosts" },
        "Edge" => new[] { @"Software\Microsoft\Edge\NativeMessagingHosts" },
        "Brave" => new[] { @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts" },
        _ => Array.Empty<string>(),
    };

    public static byte[] Manifest(string exe, IEnumerable<string> ids)
    {
        var origins = new JsonArray();
        foreach (string id in ids) origins.Add($"chrome-extension://{id}/");
        var m = new JsonObject
        {
            ["name"] = HostName,
            ["description"] = "AstraHub : pont avec l'extension AstraBlocker",
            ["path"] = exe,
            ["type"] = "stdio",
            ["allowed_origins"] = origins,
        };
        return Encoding.UTF8.GetBytes(m.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Identifiant d'une extension non empaquetée, comme le calcule le navigateur : SHA-256 du chemin du dossier
    /// (UTF-16, lettre de lecteur en majuscule), 16 premiers octets écrits avec les lettres a à p.
    /// </summary>
    public static string IdForPath(string folder)
    {
        string p = Path.GetFullPath(folder).TrimEnd('\\', '/');
        if (p.Length >= 2 && p[1] == ':' && p[0] is >= 'a' and <= 'z') p = char.ToUpperInvariant(p[0]) + p[1..];
        byte[] hash = SHA256.HashData(Encoding.Unicode.GetBytes(p));
        var sb = new StringBuilder(32);
        for (int i = 0; i < 16; i++) { sb.Append((char)('a' + (hash[i] >> 4))); sb.Append((char)('a' + (hash[i] & 15))); }
        return sb.ToString();
    }
}
