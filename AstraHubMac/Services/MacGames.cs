using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AstraHubMac.Services;

/// <summary>Bibliothèque du Mac : jeux Steam et applications classées « Jeux » par leur éditeur (Info.plist).</summary>
public static class MacLibrary
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static List<Game> Scan(AppSettings settings)
    {
        var games = SteamScanner.Scan(SteamScanner.FindSteamPath(settings.SteamPath));
        if (Platform.Mac)
            foreach (string folder in new[] { "/Applications", Path.Combine(Platform.Home, "Applications"), "/Applications/Games" })
            {
                if (!Directory.Exists(folder)) continue;
                foreach (string app in Directory.EnumerateDirectories(folder, "*.app"))
                    if (AppGame(app) is Game g && !games.Any(x => x.Name.Equals(g.Name, StringComparison.OrdinalIgnoreCase))) games.Add(g);
            }
        games.AddRange(settings.ManualGames.Where(m => !games.Any(g => g.Id == m.Id)));
        return games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Lit Info.plist (texte ou binaire, via plutil) : jeu si sa catégorie est un genre de jeu.</summary>
    public static Game? AppGame(string app)
    {
        string plist = Path.Combine(app, "Contents", "Info.plist");
        if (!File.Exists(plist)) return null;
        var r = Shell.Exec("/usr/bin/plutil", "-convert", "json", "-o", "-", plist);
        if (!r.Ok) return null;
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var root = doc.RootElement;
            string category = root.TryGetProperty("LSApplicationCategoryType", out var c) ? c.GetString() ?? "" : "";
            if (!category.Contains("games", StringComparison.OrdinalIgnoreCase)) return null;
            string name = root.TryGetProperty("CFBundleDisplayName", out var d) ? d.GetString() ?? "" : "";
            if (name.Length == 0) name = root.TryGetProperty("CFBundleName", out var n) ? n.GetString() ?? "" : Path.GetFileNameWithoutExtension(app);
            string icon = root.TryGetProperty("CFBundleIconFile", out var i) ? i.GetString() ?? "" : "";
            return new Game { Id = "app_" + Fmt.ShortHash(app), Name = name, InstallDir = app, LaunchPath = app, CoverPath = IconPng(app, icon) ?? "" };
        }
        catch { return null; }
    }

    /// <summary>Icône de l'application convertie en PNG (sips), gardée dans le dossier d'AstraHub.</summary>
    private static string? IconPng(string app, string icon)
    {
        if (icon.Length == 0) return null;
        if (!icon.EndsWith(".icns")) icon += ".icns";
        string source = Path.Combine(app, "Contents", "Resources", icon), target = Path.Combine(AppPaths.Icons, Fmt.ShortHash(app) + ".png");
        if (File.Exists(target)) return target;
        if (!File.Exists(source)) return null;
        Directory.CreateDirectory(AppPaths.Icons);
        return Shell.Exec("/usr/bin/sips", "-s", "format", "png", "--resampleHeightWidthMax", "256", source, "--out", target).Ok && File.Exists(target) ? target : null;
    }

    /// <summary>Jaquette verticale d'un jeu Steam : cache de Steam, sinon CDN public de Steam (seul l'identifiant du jeu part).</summary>
    public static async Task<string?> SteamCoverAsync(Game g)
    {
        if (!g.IsSteam || (g.CoverPath.Length > 0 && File.Exists(g.CoverPath))) return null;
        string target = Path.Combine(AppPaths.Icons, $"steam_{g.SteamAppId}.jpg");
        if (File.Exists(target)) return target;
        try
        {
            var bytes = await Http.GetByteArrayAsync($"https://cdn.cloudflare.steamstatic.com/steam/apps/{g.SteamAppId}/library_600x900.jpg");
            Directory.CreateDirectory(AppPaths.Icons);
            await File.WriteAllBytesAsync(target, bytes);
            return target;
        }
        catch { return null; }
    }

    public static bool Launch(Game g)
    {
        g.LastPlayed = DateTime.Now;
        return Launcher.Start(g.IsSteam ? Launcher.SteamGame(g.SteamAppId) : Launcher.Open(g.LaunchPath));
    }
}

/// <summary>Une partie du journal.</summary>
public class PlaySession
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime Start { get; set; }
    public double Minutes { get; set; }
}

/// <summary>Journal de jeu : un jeu de la bibliothèque qui tourne est noté (dossier du jeu ou paquet .app), mise en veille exclue.</summary>
public sealed class MacJournal : IDisposable
{
    public List<PlaySession> Sessions { get; private set; } = new();
    private static string File => Path.Combine(AppPaths.Root, "journal.json");
    private readonly Dictionary<string, PlaySession> _active = new();
    private Timer? _timer;
    private DateTime _last = DateTime.UtcNow;
    public Func<List<Game>>? Games { get; set; }
    public event Action? Changed;
    public string Current { get { lock (_active) return _active.Values.FirstOrDefault()?.Name ?? ""; } }

    public void Start()
    {
        Sessions = Store.Load<List<PlaySession>>(File);
        _timer = new Timer(_ => Tick(), null, 5000, 10000);
    }

    private void Tick()
    {
        try
        {
            var games = Games?.Invoke() ?? new();
            var now = DateTime.UtcNow;
            double minutes = Math.Min((now - _last).TotalMinutes, 0.5);
            _last = now;
            var paths = Process.GetProcesses().Select(p => { try { using (p) return p.MainModule?.FileName; } catch { return null; } }).Where(p => p != null).ToList();
            var running = games.Where(g => g.InstallDir.Length > 3 && paths.Any(p => p!.StartsWith(g.InstallDir.TrimEnd('/') + "/", StringComparison.Ordinal))).ToList();
            bool changed = false;
            lock (_active)
            {
                foreach (var g in running)
                {
                    if (!_active.TryGetValue(g.Id, out var s)) { _active[g.Id] = s = new PlaySession { Key = g.Id, Name = g.Name, Start = DateTime.Now }; }
                    s.Minutes += minutes;
                    if (s.Minutes >= 1 && !Sessions.Contains(s)) { Sessions.Add(s); changed = true; }
                }
                foreach (var gone in _active.Keys.Where(k => !running.Any(g => g.Id == k)).ToList()) { _active.Remove(gone); changed = true; }
            }
            if (changed || running.Count > 0) Store.Save(File, Sessions);
            if (changed) Changed?.Invoke();
        }
        catch (Exception e) { Log.Error("Journal", e); }
    }

    public double Total(string key) => Sessions.Where(s => s.Key == key).Sum(s => s.Minutes);
    public static string Duration(double minutes) { int m = (int)Math.Round(minutes); return m < 60 ? $"{m} min" : $"{m / 60} h {m % 60:00}"; }
    public void Dispose() { _timer?.Dispose(); Store.Save(File, Sessions); }
}

/// <summary>Mises à jour : dernière release GitHub, image disque Mac (Apple Silicon ou Intel), installée à la place de l'app.</summary>
public static class MacUpdate
{
    public const string Repo = "wadoud4688-sketch/AstraHub";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public record Info(Version Version, string Label, string Notes, string Url, long Size, string? Sha256);

    public static Version Current => Parse(Platform.Version) ?? new Version(0, 0);

    public static Version? Parse(string tag)
    {
        var m = Regex.Match(tag.Trim(), @"(\d+)\.(\d+)");
        return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : null;
    }

    public static string Arch => System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "AppleSilicon" : "Intel";

    /// <summary>
    /// La version Mac a ses propres numéros : ses images disque (« AstraHub-Mac-AppleSilicon-1.0.dmg ») sont ajoutées à la
    /// release Windows du moment. Toutes les releases récentes sont lues et la plus haute version Mac est retenue.
    /// </summary>
    public static async Task<Info?> CheckAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases?per_page=30");
        request.Headers.UserAgent.ParseAdd("AstraHub-Mac/" + Platform.Version);
        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Info? best = null;
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                string name = asset.GetProperty("name").GetString() ?? "";
                var m = Regex.Match(name, $@"^AstraHub-Mac-{Arch}-(\d+\.\d+)\.dmg$", RegexOptions.IgnoreCase);
                if (!m.Success || Parse(m.Groups[1].Value) is not { } version || version <= Current || (best != null && version <= best.Version)) continue;
                string? digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString()!.StartsWith("sha256:") ? d.GetString()![7..] : null;
                best = new Info(version, m.Groups[1].Value, "", asset.GetProperty("browser_download_url").GetString() ?? "", asset.GetProperty("size").GetInt64(), digest);
            }
        }
        return best;
    }

    public static async Task<string?> DownloadAsync(Info info, IProgress<double>? progress)
    {
        string file = Path.Combine(Path.GetTempPath(), $"AstraHub-{info.Label}.dmg");
        using (var response = await Http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = System.IO.File.Create(file);
            var buffer = new byte[1 << 16]; long done = 0; int n;
            while ((n = await source.ReadAsync(buffer)) > 0) { await target.WriteAsync(buffer.AsMemory(0, n)); done += n; progress?.Report(info.Size > 0 ? (double)done / info.Size : 0); }
        }
        if (info.Sha256 != null)
        {
            await using var check = System.IO.File.OpenRead(file);
            if (Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(check)).ToLowerInvariant() != info.Sha256.ToLowerInvariant()) { System.IO.File.Delete(file); return null; }
        }
        return file;
    }

    /// <summary>Paquet .app en cours (…/AstraHub.app/Contents/MacOS/ → …/AstraHub.app).</summary>
    public static string? Bundle()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('/'));
        return dir.Parent?.Parent is { } app && app.Name.EndsWith(".app") ? app.FullName : null;
    }

    /// <summary>Remplace l'app par celle de l'image disque après la fermeture d'AstraHub, puis la rouvre.</summary>
    public static bool Install(string dmg)
    {
        string? bundle = Bundle();
        if (bundle == null) return false;
        string script = $"sleep 2; m=$(/usr/bin/hdiutil attach -nobrowse -noautoopen {Shell.Quote(dmg)} | /usr/bin/tail -1 | /usr/bin/awk -F'\\t' '{{print $NF}}'); " +
                        $"/usr/bin/ditto \"$m/AstraHub.app\" {Shell.Quote(bundle)}.new && /bin/rm -rf {Shell.Quote(bundle)} && /bin/mv {Shell.Quote(bundle)}.new {Shell.Quote(bundle)}; " +
                        $"/usr/bin/hdiutil detach \"$m\" -quiet; /usr/bin/xattr -dr com.apple.quarantine {Shell.Quote(bundle)}; /usr/bin/open {Shell.Quote(bundle)}";
        try
        {
            var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add($"nohup /bin/sh -c {Shell.Quote(script)} >/dev/null 2>&1 &");
            Process.Start(psi)?.WaitForExit(3000);
            return true;
        }
        catch (Exception e) { Log.Error("Mise à jour Mac", e); return false; }
    }
}
