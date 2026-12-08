using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// AstraBlocker : l'extension de navigateur maison (Chrome, Edge, Brave), embarquée dans AstraHub et écrite dans le
/// dossier de données. Pubs YouTube (retirées du lecteur), pubs de tous les sites (listes de l'anti-pub, y compris les
/// sous-domaines), anti pop-up et demandes de notifications. Le navigateur la charge depuis ce dossier : une nouvelle
/// version d'AstraHub, ou un changement de listes, la met à jour au prochain démarrage du navigateur.
/// </summary>
public static class AstraBlocker
{
    private static readonly string[] Files = { "manifest.json", "fond.js", "garde.js", "relais.js", "chasseur.js", "picker.js", "cookies.js", "cosmetique.css", "page.js", "page.css",
        "rules.json", "liens.json", "panneau.html", "panneau.css", "panneau.js", "icon48.png", "icon128.png" };
    private const string ListsFile = "listes.json";

    // Dossier inchangé depuis « Pubs YouTube » : une extension déjà chargée continue de fonctionner sans rien refaire.
    public static string Folder => Path.Combine(AppPaths.Root, "extension-youtube");
    public static bool IsPrepared => File.Exists(Path.Combine(Folder, "manifest.json"));
    public static string Version { get; } = ReadVersion(Resource("manifest.json"));

    public enum State { Absent, Active, Disabled }

    public sealed record Browser(string Name, string Exe, string Page, string DataDir);

    private static byte[] Resource(string name)
    {
        using var s = typeof(AstraBlocker).Assembly.GetManifestResourceStream("AstraHub.astrablocker." + name)
                      ?? throw new FileNotFoundException("Ressource manquante : " + name);
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static string ReadVersion(byte[] manifest)
    {
        try { return JsonDocument.Parse(manifest).RootElement.GetProperty("version").GetString() ?? "?"; }
        catch { return "?"; }
    }

    /// <summary>Écrit (ou remet à jour) les fichiers de l'extension. Renvoie vrai si un fichier a changé.</summary>
    public static bool Sync()
    {
        Directory.CreateDirectory(Folder);
        bool changed = false;
        foreach (string name in Files) changed |= Write(name, Resource(name));
        byte[] lists;
        try { lists = ListsJson(App.AdBlock, App.Settings.Security); }
        catch (Exception ex) { Log.Error("AstraBlocker : listes", ex); lists = Resource(ListsFile); }
        changed |= Write(ListsFile, lists);
        return changed;
    }

    private static bool Write(string name, byte[] data)
    {
        string path = Path.Combine(Folder, name);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) return false;
        File.WriteAllBytes(path, data);
        return true;
    }

    /// <summary>Au démarrage d'AstraHub ou après un changement de listes : met l'extension à jour si elle est préparée.</summary>
    public static void UpdateIfPrepared()
    {
        try { if (IsPrepared && Sync()) Log.Info($"AstraBlocker mis à jour ({Version})."); }
        catch (Exception ex) { Log.Error("AstraBlocker", ex); }
    }

    // ───────── Listes de l'anti-pub, en règles réseau du navigateur ─────────
    // Le navigateur refuse toute l'extension si un seul nom est mal formé : seuls les noms ASCII simples passent.
    private static readonly Regex DnrDomain = new(@"^(?=.{1,253}$)(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z](?:[a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.Compiled);
    // Une règle couvre aussi les sous-domaines : ces hébergeurs partagés ne sont jamais bloqués en entier.
    private static readonly HashSet<string> Shared = new(StringComparer.Ordinal)
    {
        "amazonaws.com", "cloudfront.net", "googleapis.com", "gstatic.com", "google.com", "googlevideo.com", "youtube.com", "ytimg.com",
        "github.io", "githubusercontent.com", "blogspot.com", "azureedge.net", "windows.net", "akamaihd.net", "akamaized.net",
        "fastly.net", "cloudflare.com", "wordpress.com", "facebook.com", "fbcdn.net", "twitter.com", "x.com", "microsoft.com",
        "apple.com", "live.com", "office.com", "twitch.tv", "jsdelivr.net", "unpkg.com", "herokuapp.com", "netlify.app", "vercel.app",
    };
    private const int PerRule = 2000;

    /// <summary>Règles « listes » de l'extension : domaines des listes actives, moins la liste blanche (hors page principale).</summary>
    public static byte[] ListsJson(AdBlockService ab, SecurityOptions o)
    {
        var domains = ab.BuildDomains(o).Where(d => DnrDomain.IsMatch(d) && !Shared.Contains(d)).ToList();
        var white = AdBlockService.ParseDomains(ab.ReadWhitelist()).Where(d => DnrDomain.IsMatch(d)).Distinct().ToList();
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            for (int i = 0, id = 1; i < domains.Count; i += PerRule, id++)
            {
                w.WriteStartObject();
                w.WriteNumber("id", id);
                w.WriteNumber("priority", 1);
                w.WriteStartObject("action"); w.WriteString("type", "block"); w.WriteEndObject();
                w.WriteStartObject("condition");
                w.WriteStartArray("requestDomains");
                foreach (string d in domains.Skip(i).Take(PerRule)) w.WriteStringValue(d);
                w.WriteEndArray();
                if (white.Count > 0)
                {
                    w.WriteStartArray("excludedRequestDomains");
                    foreach (string d in white) w.WriteStringValue(d);
                    w.WriteEndArray();
                }
                w.WriteStartArray("excludedResourceTypes"); w.WriteStringValue("main_frame"); w.WriteEndArray();
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        return ms.ToArray();
    }

    /// <summary>Navigateurs compatibles installés (Firefox n'accepte pas les extensions non signées).</summary>
    public static List<Browser> Browsers()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var list = new List<Browser>();
        foreach (var (name, exe, page, data) in new[]
        {
            ("Chrome", "chrome.exe", "chrome://extensions/", @"Google\Chrome\User Data"),
            ("Edge", "msedge.exe", "edge://extensions/", @"Microsoft\Edge\User Data"),
            ("Brave", "brave.exe", "brave://extensions/", @"BraveSoftware\Brave-Browser\User Data"),
        })
        {
            string? path = AppPath(exe);
            if (path != null) list.Add(new Browser(name, path, page, Path.Combine(local, data)));
        }
        return list;
    }

    private static string? AppPath(string exe)
    {
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
            if (key?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
        }
        return null;
    }

    /// <summary>
    /// L'extension est-elle chargée dans ce navigateur ? Lecture seule des préférences de chaque profil : une extension
    /// non empaquetée y est inscrite avec le chemin absolu de son dossier.
    /// </summary>
    public static State StateIn(Browser b)
    {
        var best = State.Absent;
        if (!Directory.Exists(b.DataDir)) return best;
        string folder = Normalize(Folder);
        foreach (string profile in Directory.EnumerateDirectories(b.DataDir))
        {
            string n = Path.GetFileName(profile);
            if (n != "Default" && !n.StartsWith("Profile ", StringComparison.Ordinal)) continue;
            foreach (string file in new[] { "Secure Preferences", "Preferences" })
            {
                var s = Read(Path.Combine(profile, file), folder);
                if (s == State.Active) return State.Active;
                if (s == State.Disabled) best = State.Disabled;
            }
        }
        return best;
    }

    /// <summary>Identifiants que le navigateur a donnés à l'extension chargée depuis le dossier d'AstraHub (tous profils).</summary>
    public static List<string> IdsIn(Browser b)
    {
        var ids = new List<string>();
        if (!Directory.Exists(b.DataDir)) return ids;
        string folder = Normalize(Folder);
        foreach (string profile in Directory.EnumerateDirectories(b.DataDir))
        {
            string n = Path.GetFileName(profile);
            if (n != "Default" && !n.StartsWith("Profile ", StringComparison.Ordinal)) continue;
            foreach (string file in new[] { "Secure Preferences", "Preferences" }) Read(Path.Combine(profile, file), folder, ids);
        }
        return ids.Distinct().ToList();
    }

    private static readonly Regex IdRx = new("^[a-p]{32}$", RegexOptions.Compiled);

    private static State Read(string file, string folder, List<string>? ids = null)
    {
        try
        {
            if (!File.Exists(file)) return State.Absent;
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("extensions", out var ext) || !ext.TryGetProperty("settings", out var settings)
                || settings.ValueKind != JsonValueKind.Object) return State.Absent;
            foreach (var e in settings.EnumerateObject())
            {
                if (e.Value.ValueKind != JsonValueKind.Object || !e.Value.TryGetProperty("path", out var p) || p.ValueKind != JsonValueKind.String) continue;
                string? path = p.GetString();
                if (path == null || !Path.IsPathRooted(path) || Normalize(path) != folder) continue;
                if (ids != null && IdRx.IsMatch(e.Name)) ids.Add(e.Name);
                bool off = e.Value.TryGetProperty("disable_reasons", out var r)
                           && ((r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0) || (r.ValueKind == JsonValueKind.Number && r.GetInt32() != 0));
                if (e.Value.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.Number && st.GetInt32() == 0) off = true;
                return off ? State.Disabled : State.Active;
            }
        }
        catch (Exception ex) { Log.Info($"Préférences illisibles ({file}) : {ex.Message}"); }
        return State.Absent;
    }

    private static string Normalize(string p) => Path.GetFullPath(p).TrimEnd('\\', '/').ToLowerInvariant();

    /// <summary>Ouvre la page des extensions du navigateur (chrome://extensions, edge://extensions…).</summary>
    public static void OpenExtensionsPage(Browser b) =>
        Process.Start(new ProcessStartInfo(b.Exe, b.Page) { UseShellExecute = false });

    public static void OpenFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Folder}\"") { UseShellExecute = true });
}
