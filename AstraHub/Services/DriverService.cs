using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Pilote installé d'un composant présent dans le PC.</summary>
public record InstalledDriver(string Category, string Device, string Provider, string Version, DateTime? Date, string[] HardwareIds);

/// <summary>Mise à jour de pilote proposée par Windows Update pour ce PC.</summary>
public record DriverUpdate(string Id, string Title, string Description, bool IsBeta, bool Optional, string Class, string Provider,
    DateTime? Date, long Size, bool MayReboot, bool EulaAccepted, string EulaText)
{
    private static readonly Regex PreRelease = new(@"\b(beta|bêta|preview|pre-?release|préversion|insider|release candidate|rc\d*|alpha|experimental|expérimental)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public const string WindowsUpdate = "Windows Update", Catalog = "Catalogue Microsoft", Amd = "Site officiel AMD";
    /// <summary>D'où vient la mise à jour : Windows Update, catalogue Microsoft (recherche approfondie) ou site du fabricant.</summary>
    public string Source { get; init; } = WindowsUpdate;
    public string Device { get; init; } = "";
    public string CurrentVersion { get; init; } = "";
    public string NewVersion { get; init; } = "";
    /// <summary>Site du fabricant : adresse de l'installateur officiel.</summary>
    public string Url { get; init; } = "";

    /// <summary>Version non définitive : marquée « bêta » par l'éditeur, ou annoncée comme préversion dans son titre.</summary>
    public bool Unstable => IsBeta || PreRelease.IsMatch(Title) || PreRelease.IsMatch(Description);
    /// <summary>Installable sans question en mode automatique : stable, et sélectionnée d'office par Windows Update.</summary>
    public bool SafeForAuto => !Unstable && !Optional && Source == WindowsUpdate;
    public string Details => string.Join("  ·  ", new[] { Class, Provider, Date?.ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? "", Size > 0 ? Fmt.Bytes(Size) : "" }.Where(s => s.Length > 0));
}

/// <summary>Mise à jour de Windows proposée à ce PC.</summary>
public record WindowsOffer(string Title, DateTime? Date, bool Optional);

public record DriverInstallResult(bool Success, bool RebootRequired, List<string> Lines);

/// <summary>
/// Pilotes : inventaire des pilotes installés (registre de Windows), recherche et installation des mises à jour
/// par l'agent Windows Update (catalogue officiel de Microsoft, pilotes signés). Les pilotes que les fabricants
/// ne publient que sur leur site (cartes graphiques, notamment) ne passent pas par ce canal.
/// </summary>
public sealed class DriverService : IDisposable
{
    // L'agent Windows Update est un composant COM : tous les appels passent par un même fil dédié.
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _worker;
    private dynamic? _session;
    private readonly Dictionary<string, object> _found = new();

    public IReadOnlyList<DriverUpdate> LastUpdates { get; private set; } = new List<DriverUpdate>();
    public DateTime? LastSearch { get; private set; }
    public bool RebootPending { get; private set; }
    public bool Busy { get; private set; }
    public event Action? Changed;

    public DriverService()
    {
        _worker = new Thread(() => { foreach (var action in _queue.GetConsumingEnumerable()) action(); }) { IsBackground = true, Name = "WindowsUpdate" };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    private Task<T> OnWorker<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            Busy = true;
            try { tcs.SetResult(work()); }
            catch (Exception e) { tcs.SetException(e); }
            finally { Busy = false; }
        });
        return tcs.Task;
    }

    private static string Text(Func<object?> read) { try { return read()?.ToString() ?? ""; } catch { return ""; } }
    private static bool Flag(Func<object?> read) { try { return read() is true; } catch { return false; } }

    /// <summary>Interroge Windows Update (une quinzaine de secondes). Lecture seule, sans droits administrateur.</summary>
    public Task<List<DriverUpdate>> SearchAsync() => OnWorker(() =>
    {
        _session ??= Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session") ?? throw new InvalidOperationException("Agent Windows Update introuvable."));
        dynamic searcher = _session!.CreateUpdateSearcher();
        dynamic result;
        try { searcher.ServerSelection = 2; result = searcher.Search("IsInstalled=0 and Type='Driver'"); }   // 2 = Windows Update, même si un serveur d'entreprise est configuré
        catch (COMException) { searcher = _session.CreateUpdateSearcher(); result = searcher.Search("IsInstalled=0 and Type='Driver'"); }

        var list = new List<DriverUpdate>();
        _found.Clear();
        int count = result.Updates.Count;
        for (int i = 0; i < count; i++)
        {
            dynamic u = result.Updates.Item(i);
            string id = Text(() => u.Identity.UpdateID);
            if (id.Length == 0 || Flag(() => u.IsHidden)) continue;
            DateTime? date = null;
            try { DateTime d = u.DriverVerDate; if (d.Year > 1990) date = d; } catch { }
            long size = 0;
            try { size = (long)Convert.ToDecimal(u.MaxDownloadSize); } catch { }
            int reboot = 0;
            try { reboot = (int)u.InstallationBehavior.RebootBehavior; } catch { }
            list.Add(new DriverUpdate(id, Text(() => u.Title), Text(() => u.Description), Flag(() => u.IsBeta), !Flag(() => u.AutoSelectOnWebSites),
                Text(() => u.DriverClass), Text(() => u.DriverProviderName), date, size, reboot != 0, Flag(() => u.EulaAccepted), Text(() => u.EulaText)));
            _found[id] = u;
        }
        LastUpdates = list;
        LastSearch = DateTime.Now;
        Log.Info($"Pilotes : {list.Count} mise(s) à jour proposée(s) par Windows Update" + (list.Count > 0 ? " — " + string.Join(" | ", list.Select(u => u.Title + (u.Unstable ? " [préversion]" : "") + (u.Optional ? " [facultatif]" : ""))) : ""));
        Changed?.Invoke();
        return list;
    });

    // Signatures de Defender : plusieurs par jour, installées toutes seules, elles ne disent rien de l'état de Windows.
    private const string DefinitionUpdates = "e0789628-ce08-4437-be74-2495b842f43b";
    private static readonly Regex Routine = new(@"\bKB(890830|2267602|4052623|5007651)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Mises à jour de Windows proposées à ce PC et pas encore installées. Lecture seule, sans droits administrateur.</summary>
    public Task<List<WindowsOffer>> WindowsOffersAsync() => OnWorker(() =>
    {
        _session ??= Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session") ?? throw new InvalidOperationException("Agent Windows Update introuvable."));
        const string wanted = "IsInstalled=0 and IsHidden=0 and Type='Software'";
        dynamic searcher = _session!.CreateUpdateSearcher();
        dynamic result;
        try { searcher.ServerSelection = 2; result = searcher.Search(wanted); }
        catch (COMException) { searcher = _session.CreateUpdateSearcher(); result = searcher.Search(wanted); }
        var list = new List<WindowsOffer>();
        int count = result.Updates.Count;
        for (int i = 0; i < count; i++)
        {
            dynamic u = result.Updates.Item(i);
            string title = Text(() => u.Title);
            if (title.Length == 0 || Routine.IsMatch(title) || Flag(() => u.RebootRequired)) continue;   // déjà installée, redémarrage attendu
            bool signatures = false;
            try { int n = u.Categories.Count; for (int c = 0; c < n; c++) signatures |= Text(() => u.Categories.Item(c).CategoryID).Equals(DefinitionUpdates, StringComparison.OrdinalIgnoreCase); } catch { }
            if (signatures) continue;
            DateTime? date = null;
            try { DateTime d = u.LastDeploymentChangeTime; if (d.Year > 2000) date = d; } catch { }
            list.Add(new WindowsOffer(title, date, !Flag(() => u.AutoSelectOnWebSites)));
        }
        return list;
    });

    /// <summary>Télécharge puis installe les mises à jour indiquées (droits administrateur requis).</summary>
    public Task<DriverInstallResult> InstallAsync(IReadOnlyCollection<string> ids, Action<string>? progress = null) => OnWorker(() =>
    {
        var lines = new List<string>();
        if (!Admin.IsElevated) return new DriverInstallResult(false, false, new() { "✗ Droits administrateur requis pour installer un pilote." });
        if (_session == null) return new DriverInstallResult(false, false, new() { "✗ Lancez d'abord une recherche." });
        dynamic collection = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
        var titles = new List<string>();
        foreach (string id in ids)
        {
            if (!_found.TryGetValue(id, out object? found)) continue;
            dynamic u = found;
            try { if (!(bool)u.EulaAccepted) u.AcceptEula(); } catch { }   // l'utilisateur a validé le contrat affiché avant l'installation
            collection.Add(u);
            titles.Add(Text(() => u.Title));
        }
        if (titles.Count == 0) return new DriverInstallResult(false, false, new() { "✗ Ces mises à jour ne sont plus proposées : relancez une recherche." });

        progress?.Invoke("Téléchargement…");
        dynamic downloader = _session.CreateUpdateDownloader();
        downloader.Updates = collection;
        dynamic download = downloader.Download();
        if ((int)download.ResultCode is not (2 or 3))
            return new DriverInstallResult(false, false, new() { $"✗ Téléchargement refusé par Windows Update (code {(int)download.ResultCode}, 0x{(int)download.HResult:X8})." });

        progress?.Invoke("Installation…");
        dynamic installer = _session.CreateUpdateInstaller();
        installer.Updates = collection;
        dynamic install = installer.Install();
        bool all = true;
        for (int i = 0; i < titles.Count; i++)
        {
            int code = 4, hr = 0;
            try { dynamic r = install.GetUpdateResult(i); code = (int)r.ResultCode; hr = (int)r.HResult; } catch { }
            bool ok = code is 2 or 3;
            all &= ok;
            lines.Add(ok ? $"✓ {titles[i]} installé" : $"✗ {titles[i]} : échec (code {code}, 0x{hr:X8})");
        }
        bool reboot = false;
        try { reboot = (bool)install.RebootRequired; } catch { }
        RebootPending |= reboot;
        if (reboot) lines.Add("• Redémarrez Windows pour terminer l'installation.");
        Log.Info("Pilotes : " + string.Join(" | ", lines));
        foreach (string id in ids) _found.Remove(id);
        LastUpdates = LastUpdates.Where(u => !ids.Contains(u.Id) || !all).ToList();
        Changed?.Invoke();
        return new DriverInstallResult(all, reboot, lines);
    });

    /// <summary>
    /// Mode automatique (désactivé par défaut) : installe les mises à jour stables que Windows Update sélectionne
    /// d'office. Les préversions et les pilotes facultatifs ne sont jamais installés sans confirmation.
    /// </summary>
    public async Task<DriverInstallResult?> AutoInstallAsync()
    {
        if (!App.Settings.Drivers.AutoInstall || !Admin.IsElevated) return null;
        var updates = await SearchAsync();
        App.Settings.Drivers.LastAutoCheck = DateTime.Now;
        var safe = updates.Where(u => u.SafeForAuto && (u.EulaAccepted || u.EulaText.Length == 0)).Select(u => u.Id).ToList();
        return safe.Count == 0 ? null : await InstallAsync(safe);
    }

    // ───────────── Recherche approfondie : catalogue Microsoft et site du fabricant ─────────────
    private List<DriverUpdate> _extra = new();
    /// <summary>Toutes les mises à jour connues : Windows Update, puis catalogue Microsoft et site officiel.</summary>
    public IReadOnlyList<DriverUpdate> AllUpdates => LastUpdates.Concat(_extra).ToList();

    /// <summary>
    /// Pour chaque composant, cherche dans le catalogue Microsoft Update un pilote plus récent que celui installé,
    /// vérifie qu'il déclare bien ce composant et ce Windows, puis interroge le site officiel d'AMD pour la carte graphique.
    /// </summary>
    public async Task<List<DriverUpdate>> DeepSearchAsync(Action<string>? progress = null, CancellationToken ct = default)
    {
        var found = new List<DriverUpdate>();
        var installed = await Task.Run(Installed, ct);
        int build = Environment.OSVersion.Version.Build;

        // Un composant par requête : même fabricant + même modèle = même recherche.
        var targets = installed.Where(d => d.Category is not ("Carte graphique" or "Composants logiciels" or "Écran"))
            .Select(d => (driver: d, query: d.HardwareIds.Select(MsCatalog.QueryFor).FirstOrDefault(q => q != null)))
            .Where(x => x.query != null && Version.TryParse(x.driver.Version, out _))
            .GroupBy(x => x.query!, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        int done = 0;
        using var gate = new SemaphoreSlim(3);
        await Task.WhenAll(targets.Select(async target =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var current = Version.Parse(target.driver.Version);
                var rows = await MsCatalog.SearchAsync(target.query!, ct);
                var candidates = rows.Where(r => r.Classification.StartsWith("Drivers", StringComparison.OrdinalIgnoreCase) && r.Version != null && r.Version > current)
                    .Select(r => (row: r, target: MsCatalog.TargetBuild(r.Products, build, out bool pre), pre))
                    .Where(x => x.target >= 0)
                    .OrderBy(x => x.pre).ThenByDescending(x => x.row.Version).ThenByDescending(x => x.target).ToList();
                // Meilleure version stable, puis éventuelle préversion plus récente encore.
                foreach (bool wantPre in new[] { false, true })
                {
                    foreach (var c in candidates.Where(x => x.pre == wantPre).Take(4))
                    {
                        bool better;
                        lock (found) better = found.Any(f => f.Device == target.driver.Device && Version.Parse(f.NewVersion) >= c.row.Version);   // recherches en parallèle
                        if (better) break;
                        if (!MsCatalog.Supports(await MsCatalog.DetailsAsync(c.row.Id, ct), target.driver.HardwareIds)) continue;
                        lock (found) found.Add(new DriverUpdate(c.row.Id, c.row.Title, wantPre ? "Windows Insider pre-release" : "", wantPre, true, target.driver.Category, target.driver.Provider,
                            c.row.Date, c.row.Size, true, true, "")
                        { Source = DriverUpdate.Catalog, Device = target.driver.Device, CurrentVersion = target.driver.Version, NewVersion = c.row.Version!.ToString() });
                        break;
                    }
                }
            }
            catch (Exception e) { Log.Error("Catalogue Microsoft / " + target.driver.Device, e); }
            finally
            {
                gate.Release();
                progress?.Invoke($"Catalogue Microsoft : {Interlocked.Increment(ref done)} composant(s) sur {targets.Count}…");
            }
        }));

        // Carte graphique AMD : page officielle du modèle.
        try
        {
            var gpu = installed.FirstOrDefault(d => d.Category == "Carte graphique" && AmdSite.ProductPage(d.Device) != null);
            var have = gpu == null ? null : AmdSite.InstalledVersion(gpu.Device);
            if (gpu != null && have != null)
            {
                progress?.Invoke("Site officiel AMD…");
                var releases = await AmdSite.ReleasesAsync(gpu.Device, ct);
                foreach (var r in new[] { releases.FirstOrDefault(x => x.Whql), releases.FirstOrDefault(x => !x.Whql) })
                {
                    if (r == null || r.Version <= have || found.Any(f => f.Source == DriverUpdate.Amd && Version.Parse(f.NewVersion) >= r.Version)) continue;
                    found.Add(new DriverUpdate("amd_" + r.Version + (r.Whql ? "_whql" : "_optional"), $"AMD Software: Adrenalin Edition {r.Version} " + (r.Whql ? "WHQL (recommandée)" : "(Optional)"),
                        r.Whql ? "" : "AMD Optional release, not WHQL certified (preview)", !r.Whql, false, "Carte graphique", "Advanced Micro Devices, Inc.", null, 0, true, true, "")
                    { Source = DriverUpdate.Amd, Device = gpu.Device, CurrentVersion = have.ToString(), NewVersion = r.Version.ToString(), Url = r.Url });
                }
            }
        }
        catch (Exception e) { Log.Error("Site officiel AMD", e); }

        // Déjà proposé par Windows Update dans la même version : inutile de le lister deux fois.
        _extra = found.Where(f => !LastUpdates.Any(w => w.Title.Contains(f.NewVersion))).OrderBy(f => f.Source).ThenBy(f => f.Device).ToList();
        Log.Info($"Pilotes, recherche approfondie : {_extra.Count} trouvé(s)" + (_extra.Count > 0 ? " — " + string.Join(" | ", _extra.Select(u => $"{u.Device} {u.CurrentVersion} → {u.NewVersion} [{u.Source}]" + (u.Unstable ? " [préversion]" : ""))) : ""));
        Changed?.Invoke();
        return _extra;
    }

    /// <summary>Installe une mise à jour venue du catalogue Microsoft (paquet .cab vérifié) ou du site d'AMD (installateur officiel signé).</summary>
    public async Task<DriverInstallResult> InstallExternalAsync(DriverUpdate update, Action<string>? progress = null)
    {
        if (!Admin.IsElevated) return new DriverInstallResult(false, false, new() { "✗ Droits administrateur requis pour installer un pilote." });
        try
        {
            if (update.Source == DriverUpdate.Catalog)
            {
                progress?.Invoke("Recherche du paquet sur les serveurs de Microsoft…");
                var info = await MsCatalog.DownloadInfoAsync(update.Id);
                if (info == null || !DriverDownloads.IsMicrosoftHost(info.Value.Url)) return new DriverInstallResult(false, false, new() { $"✗ {update.Device} : le catalogue n'a pas fourni de lien Microsoft valide." });
                string cab = await DriverDownloads.DownloadAsync(info.Value.Url, update.Id + ".cab", null, progress);
                if (info.Value.Sha256.Length == 0 || DriverDownloads.Sha256Base64(cab) != info.Value.Sha256)
                {
                    try { File.Delete(cab); } catch { }
                    return new DriverInstallResult(false, false, new() { $"✗ {update.Device} : le fichier téléchargé ne correspond pas à l'empreinte annoncée par Microsoft, il n'a pas été installé." });
                }
                progress?.Invoke("Installation…");
                var (ok, reboot, message) = await Task.Run(() => DriverDownloads.InstallCab(cab));
                try { File.Delete(cab); } catch { }
                RebootPending |= reboot;
                if (ok) { _extra = _extra.Where(u => u.Id != update.Id).ToList(); Changed?.Invoke(); }
                var lines = new List<string> { (ok ? "✓ " : "✗ ") + $"{update.Device} {update.NewVersion} : {message}" };
                Log.Info("Pilotes : " + lines[0]);
                return new DriverInstallResult(ok, reboot, lines);
            }

            // Site officiel AMD : installateur complet, vérifié puis ouvert ; c'est lui qui installe.
            string exe = await DriverDownloads.DownloadAsync(update.Url, Path.GetFileName(new Uri(update.Url).LocalPath), "https://www.amd.com/", progress);
            string signer = DriverDownloads.Signer(exe);
            // Nom exact de la société (« Advanced Micro Devices, Inc. »), pas un nom qui le contiendrait seulement.
            if (!signer.StartsWith("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(exe); } catch { }
                return new DriverInstallResult(false, false, new() { $"✗ Le fichier téléchargé n'est pas signé par AMD ({(signer.Length == 0 ? "aucune signature valide" : signer)}) : il n'a pas été lancé." });
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
            Log.Info($"Pilotes : installateur AMD {update.NewVersion} lancé (signé par {signer})");
            return new DriverInstallResult(true, false, new() { $"✓ Installateur officiel AMD {update.NewVersion} ouvert (signature AMD vérifiée) : suivez ses étapes pour terminer." });
        }
        catch (Exception e)
        {
            Log.Error("Installation de " + update.Title, e);
            return new DriverInstallResult(false, false, new() { $"✗ {update.Device} : {e.Message}" });
        }
    }

    public void Dispose() => _queue.CompleteAdding();

    // ───────────── Pilotes installés ─────────────
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    private static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Display"] = "Carte graphique", ["MEDIA"] = "Audio", ["Net"] = "Réseau", ["Bluetooth"] = "Bluetooth", ["USB"] = "USB",
        ["SCSIAdapter"] = "Stockage", ["HDC"] = "Stockage", ["System"] = "Carte mère et chipset", ["Processor"] = "Processeur", ["Monitor"] = "Écran",
        ["HIDClass"] = "Périphériques d'entrée", ["Mouse"] = "Périphériques d'entrée", ["Keyboard"] = "Périphériques d'entrée",
        ["Camera"] = "Caméra", ["Image"] = "Caméra", ["SoftwareComponent"] = "Composants logiciels", ["Extension"] = "Composants logiciels",
        ["Firmware"] = "Micrologiciel", ["Printer"] = "Imprimante", ["Biometric"] = "Biométrie", ["SecurityDevices"] = "Sécurité",
    };

    private static string CleanName(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        int semicolon = raw.LastIndexOf(';');   // « @oem12.inf,%desc%;Nom lisible »
        return (semicolon >= 0 ? raw[(semicolon + 1)..] : raw).Trim();
    }

    /// <summary>Pilotes non fournis par Microsoft des composants actuellement présents, par catégorie.</summary>
    public static List<InstalledDriver> Installed()
    {
        var list = new List<InstalledDriver>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var classNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var enumRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum");
            using var classRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class");
            if (enumRoot == null || classRoot == null) return list;
            foreach (string bus in enumRoot.GetSubKeyNames())
            {
                using var busKey = Open(enumRoot, bus);
                if (busKey == null) continue;
                foreach (string device in busKey.GetSubKeyNames())
                {
                    using var deviceKey = Open(busKey, device);
                    if (deviceKey == null) continue;
                    foreach (string instance in deviceKey.GetSubKeyNames())
                    {
                        using var key = Open(deviceKey, instance);
                        if (key?.GetValue("Driver") is not string driverRef) continue;
                        // Le nom de la classe (« Display », « Net »…) est porté par la clé de la classe, pas toujours par le composant.
                        string classGuid = driverRef.Split('\\')[0];
                        if (!classNames.TryGetValue(classGuid, out string? cls))
                        {
                            using var classKey = Open(classRoot, classGuid);
                            classNames[classGuid] = cls = classKey?.GetValue("Class") as string ?? key.GetValue("Class") as string ?? "";
                        }
                        if (!Categories.TryGetValue(cls, out string? category)) continue;
                        if (CM_Locate_DevNodeW(out _, $@"{bus}\{device}\{instance}", 0) != 0) continue;   // composant absent (ancien matériel)
                        using var driverKey = Open(classRoot, driverRef);
                        if (driverKey == null) continue;
                        string provider = driverKey.GetValue("ProviderName") as string ?? "";
                        if (provider.Length == 0 || provider.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) || provider.StartsWith("(")) continue;
                        string name = CleanName(key.GetValue("FriendlyName") as string);
                        if (name.Length == 0) name = CleanName(key.GetValue("DeviceDesc") as string);
                        if (name.Length == 0) name = driverKey.GetValue("DriverDesc") as string ?? device;
                        string version = driverKey.GetValue("DriverVersion") as string ?? "";
                        DateTime? date = DateTime.TryParseExact(driverKey.GetValue("DriverDate") as string, new[] { "M-d-yyyy", "MM-dd-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
                        string[] hardwareIds = key.GetValue("HardwareID") as string[] ?? Array.Empty<string>();
                        if (seen.Add(category + "|" + name + "|" + version)) list.Add(new InstalledDriver(category, name, provider, version, date, hardwareIds));
                    }
                }
            }
        }
        catch (Exception e) { Log.Error("Inventaire des pilotes", e); }
        return list.OrderBy(d => Array.IndexOf(CategoryOrder, d.Category) is int i && i >= 0 ? i : 99).ThenBy(d => d.Device, StringComparer.CurrentCultureIgnoreCase).ToList();

        static RegistryKey? Open(RegistryKey parent, string name) { try { return parent.OpenSubKey(name); } catch { return null; } }
    }

    private static readonly string[] CategoryOrder =
        { "Carte graphique", "Processeur", "Carte mère et chipset", "Audio", "Réseau", "Bluetooth", "Stockage", "USB", "Écran", "Périphériques d'entrée" };

    /// <summary>Page officielle de téléchargement du fabricant de la carte graphique, d'après son nom.</summary>
    public static (string Vendor, string Url)? GpuVendorPage(string gpuName)
    {
        if (gpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) || gpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return ("AMD", "https://www.amd.com/fr/support/download/drivers.html");
        if (gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || gpuName.Contains("GeForce", StringComparison.OrdinalIgnoreCase)) return ("NVIDIA", "https://www.nvidia.com/fr-fr/drivers/");
        if (gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return ("Intel", "https://www.intel.fr/content/www/fr/fr/download-center/home.html");
        return null;
    }
}
