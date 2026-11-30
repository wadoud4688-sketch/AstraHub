using System.Diagnostics;
using System.Text;

namespace AstraHubMac.Services;

/// <summary>Analyseur minimal du format texte KeyValues de Valve (.vdf / .acf). Identique à la version Windows.</summary>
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
            pos++;
            return sb.ToString();
        }
        while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != '{' && s[pos] != '}' && s[pos] != '"')
            sb.Append(s[pos++]);
        return sb.ToString();
    }

    public static string Str(this Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) && v is string s ? s : "";
    public static Dictionary<string, object>? Obj(this Dictionary<string, object> d, string key) => d.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
}

/// <summary>Jeux Steam installés : libraryfolders.vdf → appmanifest_*.acf.</summary>
public static class SteamScanner
{
    // Outils et environnements d'exécution qui ne sont pas des jeux.
    private static readonly HashSet<string> IgnoredAppIds = new() { "228980", "1070560", "1391110", "1628350", "1493710", "2180100", "250820", "1826330" };

    /// <summary>Dossier de données de Steam : ~/Library/Application Support/Steam sur Mac.</summary>
    public static string FindSteamPath(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured)) return configured;
        string path = Platform.Mac
            ? Path.Combine(Platform.Home, "Library", "Application Support", "Steam")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(path) ? path : "";
    }

    public static List<string> GetLibraries(string steamPath)
    {
        var libs = new List<string> { steamPath };
        foreach (string vdf in new[] { Path.Combine(steamPath, "steamapps", "libraryfolders.vdf"), Path.Combine(steamPath, "config", "libraryfolders.vdf") })
        {
            try
            {
                if (!File.Exists(vdf)) continue;
                var root = Vdf.Parse(File.ReadAllText(vdf)).Obj("libraryfolders");
                if (root == null) continue;
                foreach (var entry in root.Values.OfType<Dictionary<string, object>>())
                {
                    string path = entry.Str("path");
                    if (path.Length > 0 && Directory.Exists(path)) libs.Add(Path.GetFullPath(path));
                }
            }
            catch (Exception e) { Log.Error("libraryfolders.vdf", e); }
        }
        return libs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
                    if (id.Length == 0 || name.Length == 0 || IgnoredAppIds.Contains(id)) continue;
                    if (name.StartsWith("Proton ", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase)) continue;
                    string installDir = Path.Combine(apps, "common", dir);
                    if (!Directory.Exists(installDir)) continue;   // manifeste présent mais jeu non installé
                    var g = new Game { Id = "steam_" + id, Name = name, SteamAppId = id, InstallDir = installDir, CoverPath = FindLocalCover(steamPath, id) ?? "" };
                    if (long.TryParse(state.Str("LastPlayed"), out long ts) && ts > 0)
                        g.LastPlayed = DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime;
                    games.Add(g);
                }
                catch (Exception e) { Log.Error(manifest, e); }
            }
        }
        return games.GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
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

/// <summary>Commande à exécuter : programme et arguments séparés (aucun problème de guillemets ou d'espaces).</summary>
public record Command(string File, List<string> Args)
{
    public override string ToString() => File + " " + string.Join(" ", Args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
}

/// <summary>Lancement des jeux et des applications. Sur Mac, tout passe par la commande « open » du système.</summary>
public static class Launcher
{
    public static Command SteamGame(string appId) =>
        Platform.Mac ? new Command("/usr/bin/open", new() { "steam://rungameid/" + appId }) : new Command("steam://rungameid/" + appId, new());

    /// <summary>Ouvre une application, un fichier ou un dossier avec le programme par défaut.</summary>
    public static Command Open(string path) =>
        Platform.Mac ? new Command("/usr/bin/open", new() { path }) : new Command(path, new());

    public static Command RevealFolder(string folder) =>
        Platform.Mac ? new Command("/usr/bin/open", new() { folder }) : new Command("explorer.exe", new() { folder });

    public static bool Start(Command command)
    {
        try
        {
            var psi = new ProcessStartInfo(command.File) { UseShellExecute = !Platform.Mac && command.Args.Count == 0 };
            foreach (string a in command.Args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            Log.Info("Lancement : " + command);
            return true;
        }
        catch (Exception e)
        {
            Log.Error("Lancement de " + command, e);
            return false;
        }
    }

    /// <summary>Exécute une commande système et renvoie sa sortie (null en cas d'échec).</summary>
    public static string? Run(string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return null;
            string output = p.StandardOutput.ReadToEnd();
            return p.WaitForExit(8000) && p.ExitCode == 0 ? output : null;
        }
        catch { return null; }
    }
}
