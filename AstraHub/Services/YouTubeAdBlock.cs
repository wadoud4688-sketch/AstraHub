using System.Diagnostics;
using System.Text.Json;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Pubs YouTube : une extension de navigateur maison (Chrome, Edge, Brave), embarquée dans AstraHub et écrite dans
/// le dossier de données. Le fichier hosts ne peut rien contre ces pubs, qui viennent des mêmes serveurs que les vidéos.
/// L'extension retire les pubs de la réponse du lecteur ; le navigateur la charge depuis ce dossier, donc une nouvelle
/// version d'AstraHub la met à jour d'elle-même au prochain démarrage du navigateur.
/// </summary>
public static class YouTubeAdBlock
{
    private static readonly string[] Files = { "manifest.json", "page.js", "page.css", "rules.json", "icon48.png", "icon128.png" };

    public static string Folder => Path.Combine(AppPaths.Root, "extension-youtube");
    public static bool IsPrepared => File.Exists(Path.Combine(Folder, "manifest.json"));
    public static string Version { get; } = ReadVersion(Resource("manifest.json"));

    public enum State { Absent, Active, Disabled }

    public sealed record Browser(string Name, string Exe, string Page, string DataDir);

    private static byte[] Resource(string name)
    {
        using var s = typeof(YouTubeAdBlock).Assembly.GetManifestResourceStream("AstraHub.youtube." + name)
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
        foreach (string name in Files)
        {
            byte[] data = Resource(name);
            string path = Path.Combine(Folder, name);
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(data)) continue;
            File.WriteAllBytes(path, data);
            changed = true;
        }
        return changed;
    }

    /// <summary>Au démarrage d'AstraHub : met l'extension à jour si l'utilisateur l'a déjà préparée.</summary>
    public static void UpdateIfPrepared()
    {
        try { if (IsPrepared && Sync()) Log.Info($"Extension Pubs YouTube mise à jour ({Version})."); }
        catch (Exception ex) { Log.Error("Extension Pubs YouTube", ex); }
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

    private static State Read(string file, string folder)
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
