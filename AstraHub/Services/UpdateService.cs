using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Nouvelle version publiée : numéro, notes, setup à télécharger et son empreinte.</summary>
public record UpdateInfo(Version Version, string Label, string Notes, string Url, long Size, string? Sha256, string Page)
{
    /// <summary>Fichier de signature joint à la release ; vide s'il manque.</summary>
    public string SignatureUrl { get; init; } = "";
    /// <summary>Ce que l'auteur a signé, une fois vérifié. Null : cette version n'est ni proposée ni installée.</summary>
    public UpdateSignature.Signed? Signed { get; init; }
}

/// <summary>
/// Mises à jour d'AstraHub depuis les releases GitHub du projet. Seule la dernière release publique est lue (rien sur
/// l'utilisateur n'est envoyé). Une version n'est proposée que si l'auteur l'a signée (<see cref="UpdateSignature"/>) : avoir la
/// main sur la page GitHub ne suffit pas. Le setup téléchargé doit être exactement celui signé, puis il est lancé en mode
/// silencieux dans le dossier où AstraHub est installé ; AstraHub se ferme et le setup le rouvre.
/// </summary>
public sealed class UpdateService(IReadOnlyList<UpdateSignature.Key>? keys = null)
{
    public const string Repo = "wadoud4688-sketch/AstraHub";
    /// <summary>Essais : autre serveur que GitHub.</summary>
    public static string ApiBase { get; set; } = "https://api.github.com";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public UpdateInfo? Available { get; private set; }
    public DateTime? LastCheck { get; private set; }
    public string Status { get; private set; } = "";
    public bool Busy { get; private set; }
    public event Action? Changed;
    /// <summary>Une nouvelle version vient d'être trouvée (au démarrage, à l'heure, ou à la demande).</summary>
    public event Action<UpdateInfo>? Found;

    /// <summary>Vrai pendant l'installation : la fermeture d'AstraHub ne relance pas le gardien d'image (il bloquerait le fichier).</summary>
    public static bool Installing { get; private set; }

    private Timer? _timer;

    public static Version Current => Parse(App.VersionLabel) ?? new Version(0, 0);

    /// <summary>« v1.54 » ou « 1.54 » → 1.54 (la partie après le point est un nombre : 1.100 suit 1.99).</summary>
    public static Version? Parse(string tag)
    {
        var m = Regex.Match(tag.Trim(), @"^v?(\d+)\.(\d+)(?:\.(\d+))?");
        return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0) : null;
    }

    public void Start()
    {
        _timer = new Timer(_ => { if (App.Settings.Updates.Check) _ = CheckAsync(false); }, null, TimeSpan.FromSeconds(45), TimeSpan.FromHours(6));
        // Une minute après le démarrage : le setup qui vient de rouvrir AstraHub a eu le temps de se fermer.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(1));
            try
            {
                // Dossier actuel, et celui d'avant la 2.23 (%TEMP%\AstraHub-maj) : les anciens setups restent nettoyés partout.
                foreach (string dir in new[] { DownloadDir, LegacyDownloadDir }.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var (files, bytes) = CleanOldSetups(dir, Current);
                    if (files > 0) Log.Info($"Mise à jour : {files} ancien(s) setup(s) supprimé(s) ({Fmt.Bytes(bytes)} libérés).");
                }
            }
            catch (Exception e) { Log.Error("Nettoyage des anciens setups", e); }
        });
    }

    /// <summary>
    /// Dossier des setups téléchargés. AstraHub administrateur : %ProgramData%\AstraHub\maj, où seuls les administrateurs
    /// écrivent. Le setup y est vérifié puis lancé en administrateur quelques secondes plus tard ; dans %TEMP%, n'importe quel
    /// programme aurait pu le remplacer entre les deux. Sans droits : dossier temporaire (le setup demandera alors l'UAC).
    /// </summary>
    public static string DownloadDir => Shield.WorkDir("maj") ?? LegacyDownloadDir;
    private static string LegacyDownloadDir => Path.Combine(Path.GetTempPath(), "AstraHub-maj");

    /// <summary>
    /// Supprime les setups déjà installés (même version ou plus ancienne) et les téléchargements interrompus. Avant la 2.20,
    /// chaque mise à jour laissait son setup (33 setups, 2 Go le 12-12). Un setup plus récent, téléchargé mais pas encore
    /// installé, est gardé. Un setup encore ouvert sera supprimé au démarrage suivant.
    /// </summary>
    public static (int Files, long Bytes) CleanOldSetups(string dir, Version current)
    {
        int files = 0;
        long bytes = 0;
        if (!Directory.Exists(dir)) return (0, 0);
        foreach (string f in Directory.EnumerateFiles(dir))
        {
            var m = Regex.Match(Path.GetFileName(f), @"^AstraHub-Setup-(\d+\.\d+(?:\.\d+)?)\.exe(\.part)?$", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            if (!m.Groups[2].Success && Parse(m.Groups[1].Value) is { } v && v > current) continue;
            try
            {
                long size = new FileInfo(f).Length;
                File.Delete(f);
                files++;
                bytes += size;
            }
            catch { }
        }
        return (files, bytes);
    }

    /// <summary>Lit la dernière release. <paramref name="manual"/> : demandée par l'utilisateur (une version ignorée est quand même proposée).</summary>
    public async Task<UpdateInfo?> CheckAsync(bool manual)
    {
        if (Busy) return Available;
        // GitHub limite à 60 questions par heure les appels sans compte d'une même connexion : on attend la fin du blocage.
        if (DateTime.Now < _limitedUntil) { SetStatus(LimitText()); return Available; }
        Busy = true;
        SetStatus("Recherche…");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/repos/{Repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd("AstraHub/" + App.VersionLabel);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Http.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { SetStatus("Aucune version publiée pour l'instant."); return null; }
            if (RateLimited(response) is DateTime until)
            {
                _limitedUntil = until;
                Log.Info($"Recherche de mise à jour : quota de GitHub atteint, nouvel essai possible à {until:HH:mm}.");
                SetStatus(LimitText());
                return null;
            }
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var info = Read(doc.RootElement);
            LastCheck = DateTime.Now;
            App.Settings.Updates.LastCheck = DateTime.Now;
            if (info == null) { SetStatus("Dernière release illisible (pas de setup)."); return null; }
            if (info.Version <= Current) { Available = null; SetStatus($"AstraHub est à jour ({App.VersionLabel})."); return null; }
            info = await SignedAsync(info);
            if (info.Signed == null)
            {
                Available = null;
                Log.Info($"Mise à jour {info.Label} : aucune signature valable, elle n'est pas proposée.");
                SetStatus($"La version {info.Label} est en ligne sans signature valable de l'auteur : AstraHub ne l'installera pas.");
                return null;
            }
            Available = info;
            SetStatus($"Version {info.Label} disponible.");
            if (manual || App.Settings.Updates.Skipped != info.Label) Found?.Invoke(info);
            return info;
        }
        catch (Exception e)
        {
            Log.Error("Recherche de mise à jour", e);
            SetStatus("Recherche impossible : " + (e is HttpRequestException or TaskCanceledException ? "pas de connexion à GitHub." : e.Message));
            return null;
        }
        finally { Busy = false; Changed?.Invoke(); }
    }

    /// <summary>
    /// Vérifie la signature jointe. Elle doit porter sur cette version et cette taille : un ancien setup bien signé, remis en
    /// ligne sous un numéro plus haut, est refusé.
    /// </summary>
    private async Task<UpdateInfo> SignedAsync(UpdateInfo info)
    {
        if (info.SignatureUrl.Length == 0) return info;
        using var response = await Http.GetAsync(info.SignatureUrl, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return info;
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        var text = new char[UpdateSignature.MaxLength + 1];
        int length = await reader.ReadBlockAsync(text);
        var signed = UpdateSignature.Read(new string(text, 0, length), keys);
        return signed != null && Parse(signed.Version) == info.Version && signed.Size == info.Size && (info.Sha256 == null || info.Sha256.Equals(signed.Sha256, StringComparison.OrdinalIgnoreCase)) ? info with { Signed = signed } : info;
    }

    private static DateTime _limitedUntil;

    private static string LimitText() =>
        $"GitHub limite les vérifications à 60 par heure depuis une même connexion internet. Nouvel essai possible à {_limitedUntil:HH:mm}.";

    /// <summary>Fin du blocage si GitHub refuse pour cause de quota (403 avec quota à 0, ou 429), sinon null.</summary>
    internal static DateTime? RateLimited(HttpResponseMessage response)
    {
        bool limited = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
            || response.StatusCode == System.Net.HttpStatusCode.Forbidden
               && response.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.FirstOrDefault() == "0";
        if (!limited) return null;
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var reset) && long.TryParse(reset.FirstOrDefault(), out long epoch))
            return DateTimeOffset.FromUnixTimeSeconds(epoch).LocalDateTime.AddSeconds(5);
        if (response.Headers.RetryAfter?.Delta is TimeSpan wait) return DateTime.Now + wait;
        return DateTime.Now.AddMinutes(30);
    }

    public static UpdateInfo? Read(JsonElement release)
    {
        if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
        if (release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) return null;
        var version = Parse(release.GetProperty("tag_name").GetString() ?? "");
        if (version == null) return null;
        string label = $"{version.Major}.{version.Minor:00}";
        if (version.Build > 0) label += $".{version.Build}";
        string SignatureOf(string setup)
        {
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
                if (string.Equals(asset.GetProperty("name").GetString(), setup + UpdateSignature.Suffix, StringComparison.OrdinalIgnoreCase)) return asset.GetProperty("browser_download_url").GetString() ?? "";
            return "";
        }
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            string name = asset.GetProperty("name").GetString() ?? "";
            if (!Regex.IsMatch(name, @"^AstraHub-Setup-[\d.]+\.exe$", RegexOptions.IgnoreCase)) continue;
            string? digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString()!.StartsWith("sha256:") ? d.GetString()![7..] : null;
            return new UpdateInfo(version, label, release.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "",
                asset.GetProperty("browser_download_url").GetString() ?? "", asset.GetProperty("size").GetInt64(), digest,
                release.TryGetProperty("html_url", out var page) ? page.GetString() ?? "" : "") { SignatureUrl = SignatureOf(name) };
        }
        return null;
    }

    /// <summary>Télécharge le setup et vérifie que c'est celui que l'auteur a signé. Retourne son chemin, ou null (message dans <see cref="Status"/>).</summary>
    public async Task<string?> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken cancel)
    {
        if (info.Signed is not { } signed) { SetStatus("Téléchargement refusé : cette version n'est pas signée par l'auteur."); return null; }
        string dir;
        try { dir = DownloadDir; Directory.CreateDirectory(dir); }
        catch (Exception e)
        {
            Log.Error("Dossier des mises à jour", e);
            SetStatus("Téléchargement impossible : dossier protégé indisponible (" + e.Message + ").");
            return null;
        }
        string file = Path.Combine(dir, $"AstraHub-Setup-{info.Label}.exe"), part = file + ".part";
        try
        {
            using (var response = await Http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? info.Size;
                await using var source = await response.Content.ReadAsStreamAsync(cancel);
                await using var target = File.Create(part);
                var buffer = new byte[1 << 16];
                long done = 0;
                int n;
                while ((n = await source.ReadAsync(buffer, cancel)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, n), cancel);
                    done += n;
                    if (done > signed.Size) throw new InvalidDataException("fichier plus grand que celui signé par l'auteur");
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            await using (var check = File.OpenRead(part))
            {
                string hash = Convert.ToHexString(await SHA256.HashDataAsync(check, cancel)).ToLowerInvariant();
                if (check.Length != signed.Size || hash != signed.Sha256) throw new InvalidDataException("ce n'est pas le fichier signé par l'auteur");
            }
            File.Move(part, file, true);
            return file;
        }
        catch (OperationCanceledException) { SetStatus("Téléchargement annulé."); return null; }
        catch (Exception e)
        {
            Log.Error("Téléchargement de la mise à jour", e);
            SetStatus("Téléchargement impossible : " + e.Message);
            return null;
        }
        finally { try { if (File.Exists(part)) File.Delete(part); } catch { } }
    }

    /// <summary>Ligne de commande du setup : silencieux, dans le dossier d'installation d'AstraHub (voir <see cref="TargetDir"/>).</summary>
    public static string SetupArguments() =>
        $"/SILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR=\"{TargetDir(Path.GetDirectoryName(Environment.ProcessPath) ?? "", RegisteredDir(), TempDirs(),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), d => Shield.AdminOnly(d, out _))}\"";

    /// <summary>Clé de désinstallation écrite par le setup (AppId de installer\AstraHub.iss).</summary>
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F0B7C1E-5B7A-4E0E-9B1B-A57A4B0C2D11}_is1";

    /// <summary>Dossier où le setup a installé AstraHub, d'après sa clé de désinstallation ; null sans installation.</summary>
    public static string? RegisteredDir()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(UninstallKey);
                if (key?.GetValue("InstallLocation") is string dir && dir.Trim().Length > 0) return dir.Trim().TrimEnd('\\');
            }
            catch { }
        }
        return null;
    }

    /// <summary>Dossiers temporaires de l'utilisateur et de Windows.</summary>
    public static List<string> TempDirs() => new[]
    {
        Path.GetTempPath(), Environment.GetEnvironmentVariable("TEMP") ?? "", Environment.GetEnvironmentVariable("TMP") ?? "",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"),
    }.Where(d => d.Length > 3).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Dossier où installer la mise à jour. L'installation enregistrée est mise à jour même si cette copie tourne
    /// ailleurs (version d'essai lancée depuis son dossier de compilation) ; une copie portable, sans installation, se met
    /// à jour sur place. Jamais un dossier temporaire, effacé tôt ou tard avec la mise à jour : la 2.22 s'était installée
    /// dans le dossier temporaire d'une version d'essai. Ni un dossier d'installation que tout programme peut modifier
    /// (<paramref name="adminOnly"/> faux, comme C:\AstraHub qui hérite des droits de C:\) : AstraHub, administrateur, y
    /// chargerait une bibliothèque glissée par n'importe qui. Dans ces cas : Program Files\AstraHub, le dossier du setup.
    /// </summary>
    public static string TargetDir(string running, string? registered, IReadOnlyList<string> temps, string programFiles, Func<string, bool>? adminOnly = null)
    {
        bool Temp(string dir) => temps.Any(t => dir.Equals(t.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || ProcessUtil.IsUnder(dir, t));
        if (registered is { Length: > 0 } && !Temp(registered) && (adminOnly == null || adminOnly(registered))) return registered;
        if (registered == null && running.Length > 0 && !Temp(running)) return running;
        return Path.Combine(programFiles, "AstraHub");
    }

    /// <summary>
    /// Lance le setup quelques secondes après la fermeture d'AstraHub (le temps de libérer AstraHub.exe), puis ferme AstraHub.
    /// Le setup le rouvre à la fin. <paramref name="quit"/> : faux pour les essais.
    /// </summary>
    public static bool Install(string setup, bool quit = true)
    {
        try
        {
            string line = $"/c timeout /t 4 /nobreak >nul & start \"\" \"{setup}\" {SetupArguments()}";
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), line) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            Process.Start(psi)?.Dispose();
            Log.Info($"Mise à jour : {Path.GetFileName(setup)} lancé ({SetupArguments()}).");
            if (quit)
            {
                Installing = true;
                App.SaveSettings();
                App.Quit();
            }
            return true;
        }
        catch (Exception e) { Log.Error("Lancement de la mise à jour", e); return false; }
    }

    /// <summary>Une partie est en cours : une mise à jour automatique attend la fin.</summary>
    public static bool Playing => App.Launcher.RunningPids.Count > 0 || App.Play.Current.Length > 0;

    private void SetStatus(string text) { Status = text; Changed?.Invoke(); }
}
