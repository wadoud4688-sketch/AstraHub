using System.Collections.Concurrent;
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
/// version d'AstraHub, ou un changement de listes, la met à jour : l'extension se recharge d'elle-même dans la minute (fond.js).
/// </summary>
public static class AstraBlocker
{
    private static readonly string[] Files = { "manifest.json", "suffixes.js", "propre.js", "fond.js", "listes.js", "apprentissage.js", "memoire.js", "lecture.js", "masques.js", "garde.js", "relais.js", "chasseur.js", "picker.js", "cookies.js", "sponsors.js", "twitch.js", "bouclier.js", "imitations.js", "alertes.js", "acceleration.js", "avance.js", "calme.js", "sansav1.js", "reparations.js", "avancees.js", "pannes.js", "enquete.js", "arnaque.html", "arnaque.js", "cosmetique.css", "reglages-youtube.js", "page.js", "page.css",
        "rules.json", "traceurs.json", "liens.json", "panneau.html", "panneau.css", "panneau.js", "icon16.png", "icon32.png", "icon48.png", "icon128.png" };
    private const string ListsFile = "listes.json";

    // Dossier inchangé depuis « Pubs YouTube » : une extension déjà chargée continue de fonctionner sans rien refaire.
    public static string Folder => Path.Combine(AppPaths.Root, "extension-youtube");
    public static bool IsPrepared => File.Exists(Path.Combine(Folder, "manifest.json"));
    /// <summary>Dossier à montrer : celui d'AstraHub, ou la copie que l'utilisateur a déplacée et chargée ailleurs.</summary>
    public static string Home => IsPrepared ? Folder : Copies().FirstOrDefault() ?? Folder;
    /// <summary>Extension présente : dossier d'AstraHub prêt, ou copie déplacée chargée dans un navigateur.</summary>
    public static bool IsInstalled => IsPrepared || Copies().Count > 0;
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

    private static string ReadVersion(byte[] manifest) => ExtensionVersion.Read(manifest) ?? "?";

    /// <summary>Dossiers déjà signalés comme plus récents (une ligne de journal par dossier et par lancement).</summary>
    private static readonly ConcurrentDictionary<string, byte> Kept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Écrit (ou remet à jour) les fichiers de l'extension dans le dossier d'AstraHub, et dans chaque copie déplacée
    /// que les navigateurs chargent. Renvoie vrai si un fichier a changé.
    /// </summary>
    public static bool Sync() => SyncAll(prepare: true);

    private static bool SyncAll(bool prepare)
    {
        var dirs = new List<string>();
        if (prepare || IsPrepared) dirs.Add(Folder);
        dirs.AddRange(Copies());
        if (dirs.Count == 0) return false;
        byte[] lists;
        try { lists = ListsJson(App.AdBlock, App.Settings.Security); }
        catch (Exception ex) { Log.Error("AstraBlocker : listes", ex); lists = Resource(ListsFile); }
        bool changed = false;
        foreach (string dir in dirs)
        {
            try
            {
                if (dir == Folder) Directory.CreateDirectory(dir);
                bool here = false;
                // Jamais de retour en arrière : une version plus récente que celle d'AstraHub (installée à la main,
                // ou par un AstraHub plus récent) garde son code. Seules les listes de l'anti-pub y sont mises à jour.
                string? there = ExtensionVersion.ReadIn(dir);
                bool code = (there != null || !File.Exists(Path.Combine(dir, "manifest.json")))
                    && ExtensionVersion.MayReplace(there, Version);
                if (!code && Kept.TryAdd(dir, 0))
                    Log.Info($"AstraBlocker {there} gardé dans {dir} : plus récent que la {Version} d'AstraHub, seules les listes sont mises à jour.");
                // Le manifeste en dernier : l'extension se recharge d'elle-même quand il change (voir fond.js),
                // jamais sur des fichiers à moitié copiés.
                if (code) foreach (string name in Files) if (name != "manifest.json") here |= Write(dir, name, Resource(name));
                here |= Write(dir, ListsFile, lists);
                if (code) here |= Write(dir, "manifest.json", Resource("manifest.json"));
                if (here && dir != Folder) Log.Info($"AstraBlocker mis à jour dans le dossier déplacé {dir}.");
                changed |= here;
            }
            catch (Exception ex) when (dir != Folder) { Log.Error($"AstraBlocker : dossier déplacé {dir}", ex); }
        }
        return changed;
    }

    private static bool Write(string dir, string name, byte[] data)
    {
        string path = Path.Combine(dir, name);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) return false;
        File.WriteAllBytes(path, data);
        return true;
    }

    /// <summary>Au démarrage d'AstraHub ou après un changement de listes : met l'extension à jour là où elle est.</summary>
    public static void UpdateIfPrepared()
    {
        try { if (SyncAll(prepare: false)) Log.Info($"AstraBlocker mis à jour ({Version})."); }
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
    /// non empaquetée y est inscrite avec le chemin absolu de son dossier (celui d'AstraHub, ou une copie déplacée).
    /// </summary>
    public static State StateIn(Browser b)
    {
        var best = State.Absent;
        foreach (var x in Loaded(b))
        {
            if (!x.Ours) continue;
            if (!x.Off) return State.Active;
            best = State.Disabled;
        }
        return best;
    }

    /// <summary>Identifiants que le navigateur a donnés à AstraBlocker (dossier d'AstraHub ou copie déplacée, tous profils).</summary>
    public static List<string> IdsIn(Browser b) =>
        Loaded(b).Where(x => x.Ours && IdRx.IsMatch(x.Id)).Select(x => x.Id).Distinct().ToList();

    // L'utilisateur peut déplacer le dossier de l'extension (sur le Bureau, par exemple) et la recharger de là : le
    // navigateur retient alors ce nouveau dossier. Une telle copie, reconnue au nom inscrit dans son manifeste, est
    // tenue à jour comme le dossier d'AstraHub, et le pont l'accepte aussi.
    /// <summary>Dossiers d'AstraBlocker chargés par les navigateurs ailleurs que dans le dossier d'AstraHub.</summary>
    public static List<string> Copies()
    {
        var list = new List<string>();
        try
        {
            string folder = Normalize(Folder);
            foreach (var b in Browsers())
                foreach (var x in Loaded(b))
                    if (x.Ours && Normalize(x.Path) != folder && !list.Any(d => Normalize(d) == Normalize(x.Path))) list.Add(x.Path);
        }
        catch (Exception ex) { Log.Info("AstraBlocker : copies introuvables : " + ex.Message); }
        return list;
    }

    private sealed record Entry(string Id, string Path, bool Off, bool Ours);

    private static readonly Regex IdRx = new("^[a-p]{32}$", RegexOptions.Compiled);

    /// <summary>Extensions non empaquetées inscrites dans les préférences des profils du navigateur (lecture seule).</summary>
    private static List<Entry> Loaded(Browser b)
    {
        var list = new List<Entry>();
        if (!Directory.Exists(b.DataDir)) return list;
        string folder = Normalize(Folder);
        foreach (string profile in Directory.EnumerateDirectories(b.DataDir))
        {
            string n = System.IO.Path.GetFileName(profile);
            if (n != "Default" && !n.StartsWith("Profile ", StringComparison.Ordinal)) continue;
            foreach (string file in new[] { "Secure Preferences", "Preferences" }) Read(System.IO.Path.Combine(profile, file), folder, list);
        }
        return list;
    }

    private static void Read(string file, string folder, List<Entry> list)
    {
        try
        {
            if (!File.Exists(file)) return;
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("extensions", out var ext) || !ext.TryGetProperty("settings", out var settings)
                || settings.ValueKind != JsonValueKind.Object) return;
            foreach (var e in settings.EnumerateObject())
            {
                if (e.Value.ValueKind != JsonValueKind.Object || !e.Value.TryGetProperty("path", out var p) || p.ValueKind != JsonValueKind.String) continue;
                string? path = p.GetString();
                if (path == null || !System.IO.Path.IsPathRooted(path)) continue;
                bool ours = Normalize(path) == folder || IsAstraBlocker(path);
                bool off = e.Value.TryGetProperty("disable_reasons", out var r)
                           && ((r.ValueKind == JsonValueKind.Array && r.GetArrayLength() > 0) || (r.ValueKind == JsonValueKind.Number && r.GetInt32() != 0));
                if (e.Value.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.Number && st.GetInt32() == 0) off = true;
                list.Add(new Entry(e.Name, path, off, ours));
            }
        }
        catch (Exception ex) { Log.Info($"Préférences illisibles ({file}) : {ex.Message}"); }
    }

    /// <summary>Dossier d'extension dont le manifeste porte le nom « AstraBlocker ».</summary>
    private static bool IsAstraBlocker(string dir)
    {
        try
        {
            string m = System.IO.Path.Combine(dir, "manifest.json");
            if (!File.Exists(m)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(m));
            return doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() == "AstraBlocker";
        }
        catch { return false; }
    }

    private static string Normalize(string p) => Path.GetFullPath(p).TrimEnd('\\', '/').ToLowerInvariant();

    /// <summary>Ouvre la page des extensions du navigateur (chrome://extensions, edge://extensions…).</summary>
    /// Le navigateur est ouvert avec les droits normaux : jamais en administrateur, même depuis un AstraHub administrateur.
    public static void OpenExtensionsPage(Browser b) => Admin.OpenInBackground(b.Exe, b.Page, null);

    public static void OpenFolder() => Admin.OpenInBackground(Admin.Explorer, $"\"{Home}\"", null);
}
