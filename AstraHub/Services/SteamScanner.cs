using System.Text;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Analyseur minimal du format texte KeyValues de Valve (.vdf / .acf).</summary>
public static class Vdf
{
    public static Dictionary<string, object> Parse(string text)
    {
        int pos = 0;
        return ParseObject(text, ref pos, true);
    }

    private static Dictionary<string, object> ParseObject(string s, ref int pos, bool root)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            string? key = NextToken(s, ref pos);
            if (key == null) break;
            if (key == "}") { if (root) continue; break; }
            if (key == "{") continue;
            string? value = NextToken(s, ref pos);
            if (value == null) break;
            result[key] = value == "{" ? ParseObject(s, ref pos, false) : value;
        }
        return result;
    }

    private static string? NextToken(string s, ref int pos)
    {
        while (pos < s.Length)
        {
            char c = s[pos];
            if (char.IsWhiteSpace(c)) { pos++; continue; }
            if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
            {
                while (pos < s.Length && s[pos] != '\n') pos++;
                continue;
            }
            break;
        }
        if (pos >= s.Length) return null;
        char ch = s[pos];
        if (ch == '{' || ch == '}') { pos++; return ch.ToString(); }
        var sb = new StringBuilder();
        if (ch == '"')
        {
            pos++;
            while (pos < s.Length && s[pos] != '"')
            {
                if (s[pos] == '\\' && pos + 1 < s.Length)
                {
                    pos++;
                    sb.Append(s[pos] switch { 'n' => '\n', 't' => '\t', _ => s[pos] });
                }
                else sb.Append(s[pos]);
                pos++;
            }
            pos++; // guillemet fermant
            return sb.ToString();
        }
        while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != '{' && s[pos] != '}' && s[pos] != '"')
            sb.Append(s[pos++]);
        return sb.ToString();
    }

    public static string Str(this Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v is string s ? s : "";
    public static Dictionary<string, object>? Obj(this Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
}

/// <summary>Détection des jeux Steam : registre → libraryfolders.vdf → appmanifest_*.acf.</summary>
public static class SteamScanner
{
    // Outils et runtimes qui ne sont pas des jeux.
    private static readonly HashSet<string> IgnoredAppIds = new() { "228980", "1070560", "1391110", "1628350", "1493710", "2180100", "250820", "1826330" };

    public static string FindSteamPath(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)) return configured;
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(@"SOFTWARE\Valve\Steam");
            if (hklm?.GetValue("InstallPath") is string p2 && Directory.Exists(p2)) return p2;
            using var hkcu = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (hkcu?.GetValue("SteamPath") is string p1 && Directory.Exists(p1)) return Path.GetFullPath(p1);
        }
        catch (Exception e) { Log.Error("Recherche de Steam", e); }
        string def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(def) ? def : "";
    }

    public static List<string> GetLibraries(string steamPath)
    {
        var libs = new List<string> { steamPath };
        try
        {
            string vdf = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                var root = Vdf.Parse(File.ReadAllText(vdf)).Obj("libraryfolders");
                if (root != null)
                    foreach (var entry in root.Values.OfType<Dictionary<string, object>>())
                    {
                        string path = entry.Str("path");
                        if (path.Length > 0 && Directory.Exists(path)) libs.Add(Path.GetFullPath(path));
                    }
            }
        }
        catch (Exception e) { Log.Error("libraryfolders.vdf", e); }
        return libs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Outil ou runtime de Steam, jamais compté comme un jeu.</summary>
    public static bool Ignored(string appId, string name) => IgnoredAppIds.Contains(appId)
        || name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Jeu Steam toujours installé : son manifeste et son dossier existent. Sert quand une analyse ne l'a pas trouvé
    /// (manifeste illisible le temps que Steam le réécrive) : il n'est retiré qu'une fois vraiment désinstallé.
    /// </summary>
    public static bool StillInstalled(Game g)
    {
        if (g.SteamAppId.Length == 0 || Ignored(g.SteamAppId, g.Name) || !Directory.Exists(g.InstallDir)) return false;
        string? apps = Path.GetDirectoryName(Path.GetDirectoryName(g.InstallDir.TrimEnd('\\')));
        return apps != null && Path.GetFileName(apps).Equals("steamapps", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(apps, "appmanifest_" + g.SteamAppId + ".acf"));
    }

    public static List<Game> Scan(string steamPath)
    {
        var games = new List<Game>();
        if (string.IsNullOrEmpty(steamPath)) return games;
        foreach (string lib in GetLibraries(steamPath))
        {
            string apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (string manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    var state = Vdf.Parse(File.ReadAllText(manifest)).Obj("AppState");
                    if (state == null) continue;
                    string id = state.Str("appid"), name = state.Str("name"), dir = state.Str("installdir");
                    if (id.Length == 0 || name.Length == 0 || Ignored(id, name)) continue;
                    // Premier téléchargement en cours : pas encore un jeu installé (4 = « entièrement installé »).
                    if (int.TryParse(state.Str("StateFlags"), out int flags) && (flags & 4) == 0) continue;
                    string installDir = Path.Combine(apps, "common", dir);
                    if (!Directory.Exists(installDir)) continue; // manifeste présent mais jeu non installé
                    var g = new Game
                    {
                        Id = "steam_" + id,
                        Name = name,
                        Source = GameSource.Steam,
                        SteamAppId = id,
                        InstallDir = installDir,
                    };
                    if (long.TryParse(state.Str("LastPlayed"), out long ts) && ts > 0)
                        g.LastPlayed = DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime;
                    games.Add(g);
                }
                catch (Exception e) { Log.Error(manifest, e); }
            }
        }
        return games.GroupBy(g => g.Id).Select(g => g.First()).ToList();
    }

    /// <summary>
    /// Image large (« library_hero ») ou logo (« logo ») d'un jeu, depuis le cache local de Steam seulement : rien n'est
    /// téléchargé. Null si Steam ne l'a pas en cache.
    /// </summary>
    public static string? FindLocalArt(string steamPath, string appId, string kind)
    {
        try
        {
            if (steamPath.Length == 0 || appId.Length == 0) return null;
            string cache = Path.Combine(steamPath, "appcache", "librarycache");
            string ext = kind == "logo" ? ".png" : ".jpg";
            string flat = Path.Combine(cache, $"{appId}_{kind}{ext}");
            if (File.Exists(flat)) return flat;
            string dir = Path.Combine(cache, appId);
            if (!Directory.Exists(dir)) return null;
            return Directory.EnumerateFiles(dir, kind + ext, SearchOption.AllDirectories).FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>Pochette verticale depuis le cache local de Steam (ancien et nouveau format de dossiers).</summary>
    public static string? FindLocalCover(string steamPath, string appId)
    {
        try
        {
            string cache = Path.Combine(steamPath, "appcache", "librarycache");
            string flat = Path.Combine(cache, appId + "_library_600x900.jpg");
            if (File.Exists(flat)) return flat;
            string dir = Path.Combine(cache, appId);
            if (!Directory.Exists(dir)) return null;
            foreach (string pattern in new[] { "library_600x900*.jpg", "library_capsule*.jpg", "library_600x900*.png" })
            {
                string? hit = Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories).FirstOrDefault();
                if (hit != null) return hit;
            }
        }
        catch { }
        return null;
    }
}
