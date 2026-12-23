using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Ligne de résultat du catalogue Microsoft Update.</summary>
public record CatalogRow(string Id, string Title, string Products, string Classification, DateTime? Date, Version? Version, long Size);

/// <summary>
/// Catalogue Microsoft Update (catalog.update.microsoft.com) : tous les pilotes que les fabricants ont publiés
/// chez Microsoft, y compris ceux que Windows Update ne propose pas encore à ce PC. Recherche par identifiant
/// matériel. Le site n'a pas d'interface de programmation : ses pages sont lues telles qu'un navigateur les reçoit.
/// </summary>
public static class MsCatalog
{
    private const string Site = "https://www.catalog.update.microsoft.com/";
    private static readonly HttpClient Http = CreateClient();

    internal static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(45) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.8");
        return client;
    }

    private static string Clean(string html) => WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")).Replace(' ', ' ').Trim();

    public static List<CatalogRow> ParseSearch(string html)
    {
        var rows = new List<CatalogRow>();
        foreach (Match row in Regex.Matches(html, @"<tr id=""([0-9a-f\-]{36})_R\d+"".*?</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var cells = Regex.Matches(row.Value, @"<td[^>]*>(.*?)</td>", RegexOptions.Singleline).Select(c => Regex.Replace(Clean(c.Groups[1].Value), @"\s+", " ")).ToList();
            if (cells.Count < 7) continue;
            DateTime? date = DateTime.TryParse(cells[4], CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out var d) ? d : null;
            Version? version = Version.TryParse(cells[5], out var v) ? v : null;
            long size = long.TryParse(cells[6].Split(' ').Last(), out long s) ? s : 0;
            rows.Add(new CatalogRow(row.Groups[1].Value, cells[1], cells[2], cells[3], date, version, size));
        }
        return rows;
    }

    public static async Task<List<CatalogRow>> SearchAsync(string query, CancellationToken ct = default) =>
        ParseSearch(await Http.GetStringAsync(Site + "Search.aspx?q=" + Uri.EscapeDataString(query), ct));

    /// <summary>Page de détail d'une mise à jour, en minuscules : identifiants matériels pris en charge, architecture.</summary>
    public static async Task<string> DetailsAsync(string id, CancellationToken ct = default) =>
        WebUtility.HtmlDecode(await Http.GetStringAsync(Site + "ScopedViewInline.aspx?updateid=" + id, ct)).ToLowerInvariant();

    /// <summary>Vrai si la page de détail liste l'un des identifiants du composant, pour un PC 64 bits.</summary>
    public static bool Supports(string detailsLower, IEnumerable<string> hardwareIds)
    {
        var arch = Regex.Match(detailsLower, @"id=""archdiv"".*?</div>", RegexOptions.Singleline).Value;
        if (arch.Contains("arm64") && !arch.Contains("amd64") && !arch.Contains("x64")) return false;
        return hardwareIds.Any(id => Regex.IsMatch(detailsLower, Regex.Escape(id.ToLowerInvariant()) + @"(?![\w&])"));
    }

    /// <summary>Adresse du fichier .cab sur les serveurs de Microsoft et son empreinte SHA-256.</summary>
    public static async Task<(string Url, string Sha256)?> DownloadInfoAsync(string id, CancellationToken ct = default)
    {
        string json = $"[{{\"size\":0,\"languages\":\"\",\"uidInfo\":\"{id}\",\"updateID\":\"{id}\"}}]";
        using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("updateIDs", json) });
        using var response = await Http.PostAsync(Site + "DownloadDialog.aspx", content, ct);
        string page = await response.Content.ReadAsStringAsync(ct);
        string url = Regex.Match(page, @"files\[0\]\.url\s*=\s*'([^']+)'").Groups[1].Value;
        string sha = Regex.Match(page, @"files\[0\]\.sha256\s*=\s*'([^']+)'").Groups[1].Value;
        return url.Length == 0 ? null : (url, sha);
    }

    private static readonly Dictionary<string, int> Windows11Builds = new(StringComparer.OrdinalIgnoreCase)
        { ["21H2"] = 22000, ["22H2"] = 22621, ["23H2"] = 22631, ["24H2"] = 26100, ["25H2"] = 26200 };

    /// <summary>
    /// La mise à jour vise-t-elle ce Windows ? Retourne la version minimale visée (plus elle est haute, plus la
    /// cible est précise), ou -1 si elle ne s'applique pas. « prerelease » : destinée aux versions Insider.
    /// </summary>
    public static int TargetBuild(string products, int osBuild, out bool prerelease)
    {
        prerelease = false;
        int best = -1;
        bool anyStable = false, anyInsider = false;
        foreach (string product in Regex.Split(products, @",\s*(?=Windows)"))
        {
            bool insider = Regex.IsMatch(product, @"insider|pre-?release", RegexOptions.IgnoreCase);
            int min;
            if (osBuild >= 22000)
            {
                if (!product.Contains("Windows 11", StringComparison.OrdinalIgnoreCase)) continue;
                var m = Regex.Match(product, @"version (\d\dH\d)", RegexOptions.IgnoreCase);
                min = !m.Success ? 22000 : Windows11Builds.TryGetValue(m.Groups[1].Value, out int b) ? b : int.MaxValue;
            }
            else
            {
                if (!product.Contains("Windows 10", StringComparison.OrdinalIgnoreCase)) continue;
                min = 10240;
            }
            if (min > osBuild) continue;
            if (insider) anyInsider = true; else anyStable = true;
            best = Math.Max(best, min);
        }
        prerelease = anyInsider && !anyStable;
        return best;
    }

    /// <summary>Terme de recherche tiré d'un identifiant matériel : fabricant et modèle, sans sous-système ni révision.</summary>
    public static string? QueryFor(string hardwareId)
    {
        var m = Regex.Match(hardwareId, @"^(PCI\\VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}|USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}|HDAUDIO\\FUNC_[0-9A-F]{2}&VEN_[0-9A-F]{4}&DEV_[0-9A-F]{4}|ACPI\\VEN_[0-9A-Z]{3,4}&DEV_[0-9A-F]{4})", RegexOptions.IgnoreCase);
        if (m.Success) return m.Value;
        return Regex.IsMatch(hardwareId, @"^ACPI\\[A-Z0-9]{7,8}$", RegexOptions.IgnoreCase) ? hardwareId : null;
    }
}

/// <summary>Pilote graphique annoncé sur la page officielle AMD du modèle de carte.</summary>
public record AmdRelease(Version Version, bool Whql, string Url)
{
    /// <summary>Date de sortie écrite sur la page, à côté du téléchargement.</summary>
    public DateTime? Date { get; init; }
}

/// <summary>Site officiel d'AMD : dernières versions d'AMD Software (Adrenalin) pour une carte Radeon RX.</summary>
public static class AmdSite
{
    private static readonly HttpClient Http = MsCatalog.CreateClient();

    /// <summary>Page d'assistance du modèle, par exemple …/radeon-rx-7000-series/amd-radeon-rx-7900-xt.html.</summary>
    public static string? ProductPage(string gpuName)
    {
        var m = Regex.Match(gpuName, @"Radeon\s+RX\s+(\d)(\d{3})\s*([A-Za-z0-9 ]*)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        string suffix = Regex.Replace(m.Groups[3].Value.Trim().ToLowerInvariant(), @"\s+", "-");
        string slug = "amd-radeon-rx-" + m.Groups[1].Value + m.Groups[2].Value + (suffix.Length > 0 ? "-" + suffix : "");
        return $"https://www.amd.com/en/support/downloads/drivers.html/graphics/radeon-rx/radeon-rx-{m.Groups[1].Value}000-series/{slug}.html";
    }

    public static List<AmdRelease> Parse(string html)
    {
        var list = new List<AmdRelease>();
        var dates = Regex.Matches(html, @"Release Date\s*</strong>\s*<p>\s*(\d{4}-\d{2}-\d{2})", RegexOptions.IgnoreCase);
        foreach (Match link in Regex.Matches(html, @"https://drivers\.amd\.com/drivers/[^""'<> ]+\.exe", RegexOptions.IgnoreCase))
        {
            var v = Regex.Match(link.Value, @"adrenalin-edition-(\d+\.\d+\.\d+)", RegexOptions.IgnoreCase);
            if (!v.Success || !Version.TryParse(v.Groups[1].Value, out var version)) continue;
            if (link.Value.Contains("minimalsetup", StringComparison.OrdinalIgnoreCase)) continue;   // on prend l'installateur complet, signé et autonome
            bool whql = Path.GetFileName(link.Value).StartsWith("whql-", StringComparison.OrdinalIgnoreCase);
            if (!list.Any(r => r.Version == version && r.Whql == whql)) list.Add(new AmdRelease(version, whql, link.Value) { Date = DateBefore(link.Index) });
        }
        return list.OrderByDescending(r => r.Version).ToList();

        // La date précède le bouton dans le même encadré : au-delà de quelques milliers de caractères, c'est celle d'un autre.
        DateTime? DateBefore(int at) => dates.LastOrDefault(d => d.Index < at) is { } near && at - near.Index < 3000
            && DateTime.TryParseExact(near.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    public static async Task<List<AmdRelease>> ReleasesAsync(string gpuName, CancellationToken ct = default)
    {
        string? page = ProductPage(gpuName);
        return page == null ? new List<AmdRelease>() : Parse(await Http.GetStringAsync(page, ct));
    }

    /// <summary>Version d'AMD Software installée (« 26.10.2 »), lue dans la clé du pilote graphique.</summary>
    public static Version? InstalledVersion(string? gpuName = null)
    {
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return null;
            Version? best = null;
            foreach (string sub in cls.GetSubKeyNames())
            {
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k?.GetValue("RadeonSoftwareVersion") is not string s || !Version.TryParse(s, out var v)) continue;
                    // La carte demandée d'abord : une puce intégrée peut avoir une autre version du logiciel.
                    if (gpuName != null && string.Equals(k.GetValue("DriverDesc") as string, gpuName, StringComparison.OrdinalIgnoreCase)) return v;
                    if (gpuName == null && (best == null || v > best)) best = v;
                }
                catch { }
            }
            return best;
        }
        catch { return null; }
    }
}

/// <summary>Téléchargement vérifié et installation des pilotes trouvés hors de Windows Update.</summary>
public static class DriverDownloads
{
    private static readonly HttpClient Http = CreateClient();
    /// <summary>
    /// Pilotes téléchargés. AstraHub administrateur : %ProgramData%\AstraHub\pilotes, réservé aux administrateurs, car ils sont
    /// ensuite installés (pnputil) ou lancés en administrateur ; dans %TEMP%, un autre programme aurait pu les remplacer
    /// entre la vérification de la signature et l'installation.
    /// </summary>
    public static string Folder => Shield.WorkDir("pilotes") ?? Path.Combine(Path.GetTempPath(), "AstraHub", "pilotes");

    private static HttpClient CreateClient()
    {
        var client = MsCatalog.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(40);
        return client;
    }

    public static bool IsMicrosoftHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
        && (u.Host.EndsWith(".windowsupdate.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase));

    public static async Task<string> DownloadAsync(string url, string fileName, string? referer, Action<string>? progress, CancellationToken ct = default)
    {
        string folder = Folder;
        Directory.CreateDirectory(folder);
        CleanOld(folder);
        string path = Path.Combine(folder, fileName);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (referer != null) request.Headers.Referrer = new Uri(referer);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0, done = 0;
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = File.Create(path);
        byte[] buffer = new byte[1 << 20];
        var last = Stopwatch.StartNew();
        int n;
        while ((n = await source.ReadAsync(buffer, ct)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, n), ct);
            done += n;
            if (last.ElapsedMilliseconds > 400) { last.Restart(); progress?.Invoke(total > 0 ? $"Téléchargement… {done * 100 / total} % ({Fmt.Bytes(done)} sur {Fmt.Bytes(total)})" : $"Téléchargement… {Fmt.Bytes(done)}"); }
        }
        return path;
    }

    /// <summary>
    /// Téléchargements de plus de 2 jours retirés (installateurs AMD de plusieurs centaines de Mo) : hors de %TEMP%, Windows
    /// ne les nettoierait plus. Un fichier encore ouvert (installateur en cours) est laissé.
    /// </summary>
    private static void CleanOld(string folder)
    {
        var limit = DateTime.UtcNow - TimeSpan.FromDays(2);
        foreach (var e in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            try
            {
                if (e.LastWriteTimeUtc > limit || e.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if (e is DirectoryInfo d) d.Delete(true); else e.Delete();
            }
            catch { }
        }
    }

    public static string Sha256Base64(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToBase64String(SHA256.HashData(stream));
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO { public uint cbStruct; [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice; public IntPtr pFile;
        public uint dwStateAction; public IntPtr hWVTStateData, pwszURLReference; public uint dwProvFlags, dwUIContext; public IntPtr pSignatureSettings;
    }

    [System.Runtime.InteropServices.DllImport("wintrust.dll")]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

    /// <summary>Signature Authenticode valide et chaînée à une autorité reconnue par Windows (WinVerifyTrust).</summary>
    private static bool VerifySignature(string path)
    {
        var file = new WINTRUST_FILE_INFO { cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
        IntPtr pFile = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            System.Runtime.InteropServices.Marshal.StructureToPtr(file, pFile, false);
            var data = new WINTRUST_DATA { cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WINTRUST_DATA>(), dwUIChoice = 2 /*aucune interface*/, dwUnionChoice = 1 /*fichier*/, pFile = pFile };
            Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");   // vérification Authenticode générique
            return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
            System.Runtime.InteropServices.Marshal.FreeHGlobal(pFile);
        }
    }

    /// <summary>Nom du signataire Authenticode d'un fichier, ou "" s'il n'est pas signé ou que la signature est invalide.</summary>
    public static string Signer(string path)
    {
        try
        {
            if (!VerifySignature(path)) return "";
#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return cert.GetNameInfo(X509NameType.SimpleName, false) ?? "";
        }
        catch { return ""; }
    }

    /// <summary>Décompresse un .cab de pilote et l'installe avec l'outil de Windows (pnputil). Droits administrateur requis.</summary>
    public static (bool ok, bool reboot, string message) InstallCab(string cabPath)
    {
        string dir = Path.Combine(Folder, Path.GetFileNameWithoutExtension(cabPath));
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            string system = Environment.SystemDirectory;
            var expand = Process.Start(new ProcessStartInfo(Path.Combine(system, "expand.exe"), $"\"{cabPath}\" -F:* \"{dir}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            expand.StandardOutput.ReadToEnd();
            expand.WaitForExit(120000);
            if (Directory.GetFiles(dir, "*.inf", SearchOption.AllDirectories).Length == 0) return (false, false, "le paquet ne contient aucun pilote (.inf)");

            var pnp = Process.Start(new ProcessStartInfo(Path.Combine(system, "pnputil.exe"), $"/add-driver \"{dir}\\*.inf\" /subdirs /install") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            string output = pnp.StandardOutput.ReadToEnd();
            pnp.WaitForExit(300000);
            Log.Info("pnputil : code " + pnp.ExitCode + " — " + Regex.Replace(output, @"\s+", " ").Trim());
            return pnp.ExitCode switch
            {
                0 => (true, false, "installé"),
                3010 => (true, true, "installé, redémarrage requis"),
                259 => (true, false, "ajouté au magasin de pilotes ; Windows a gardé le pilote actuel, qu'il juge au moins aussi adapté"),
                _ => (false, false, $"refusé par Windows (pnputil, code {pnp.ExitCode})")
            };
        }
        catch (Exception e) { Log.Error("Installation du paquet " + cabPath, e); return (false, false, e.Message); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
