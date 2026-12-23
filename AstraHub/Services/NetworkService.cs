using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Serveur DNS public proposé (adresses IPv4 et IPv6), et ce qui le distingue.</summary>
public record DnsProvider(string Id, string Name, string Note, string[] V4, string[] V6);

/// <summary>Résultat d'un test : médiane (ms), réponses manquées.</summary>
/// <param name="Median">Noms courants (déjà en mémoire chez le serveur).</param>
/// <param name="Fresh">Noms jamais demandés : le serveur doit aller chercher la réponse, le vrai travail d'un DNS.</param>
public record DnsScore(DnsProvider Provider, double Median, double Fresh, int Failed, int Total)
{
    public double Score => Failed == Total ? double.MaxValue : (Median + Fresh) / 2 + 400.0 * Failed / Total;
}

public record PingResult(string Target, double Average, double Best, double Jitter, int Lost, int Sent)
{
    public double LossPercent => Sent == 0 ? 0 : 100.0 * Lost / Sent;
}

/// <summary>Connexion utilisée pour aller sur Internet (celle qui porte la route par défaut).</summary>
public record ActiveLink(string Name, string Description, string Id, int Index, bool Wifi, long Speed, string Address, string Gateway, string[] Dns);

/// <summary>Wi-Fi connecté : réseau, signal, bande, canal, norme, débits.</summary>
public record WifiInfo(string Ssid, int Signal, int Rssi, string Band, int Channel, string Standard, double RxMbps, double TxMbps);

/// <summary>
/// Réseau : état de la connexion, test de latence (box et Internet), comparatif des DNS publics depuis ce PC (le plus rapide
/// dépend de l'endroit où l'on est : c'est mesuré, pas supposé), et optimisations réversibles de Windows et de la carte
/// réseau. Les réglages d'origine sont enregistrés avant tout changement (network_state.json).
/// </summary>
public static class NetworkService
{
    public static readonly DnsProvider[] Providers =
    {
        new("cloudflare", "Cloudflare", "Rapide partout, ne garde pas d'historique", new[] { "1.1.1.1", "1.0.0.1" }, new[] { "2606:4700:4700::1111", "2606:4700:4700::1001" }),
        new("google", "Google", "Très fiable, réseau mondial", new[] { "8.8.8.8", "8.8.4.4" }, new[] { "2001:4860:4860::8888", "2001:4860:4860::8844" }),
        new("quad9", "Quad9", "Bloque les sites malveillants connus", new[] { "9.9.9.9", "149.112.112.112" }, new[] { "2620:fe::fe", "2620:fe::9" }),
        new("adguard", "AdGuard", "Bloque aussi les publicités et pisteurs", new[] { "94.140.14.14", "94.140.15.15" }, new[] { "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff" }),
        new("opendns", "OpenDNS", "Cisco, réseau mondial", new[] { "208.67.222.222", "208.67.220.220" }, new[] { "2620:119:35::35", "2620:119:53::53" }),
    };

    private static readonly string[] Domains = { "google.com", "youtube.com", "steampowered.com", "discord.com", "twitch.tv", "epicgames.com", "microsoft.com", "riotgames.com" };

    // ───────────── Connexion ─────────────
    public static ActiveLink? Active()
    {
        try
        {
            var best = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .Select(n => (Nic: n, Props: n.GetIPProperties()))
                .Where(x => x.Props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .OrderBy(x => x.Props.GetIPv4Properties()?.Index ?? 99).ToList();
            if (best.Count == 0) return null;
            // La carte que Windows choisit vraiment pour sortir sur Internet.
            int route = GetBestInterface(BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes(), 0), out uint bestIndex) == 0 ? (int)bestIndex : -1;
            var chosen = best.FirstOrDefault(x => x.Props.GetIPv4Properties()?.Index == route);
            if (chosen.Nic == null) chosen = best[0];
            var (nic, props) = chosen;
            string address = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
            string gateway = props.GatewayAddresses.First(g => g.Address.AddressFamily == AddressFamily.InterNetwork).Address.ToString();
            return new ActiveLink(nic.Name, nic.Description, nic.Id, props.GetIPv4Properties()?.Index ?? 0, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                nic.Speed, address, gateway, props.DnsAddresses.Select(d => d.ToString()).ToArray());
        }
        catch (Exception e) { Log.Error("Réseau / connexion", e); return null; }
    }

    [DllImport("iphlpapi.dll")] private static extern int GetBestInterface(uint destination, out uint index);

    public static string SpeedText(long bitsPerSecond) => bitsPerSecond >= 1_000_000_000 ? $"{bitsPerSecond / 1e9:0.#} Gb/s" : $"{bitsPerSecond / 1e6:0} Mb/s";

    // ───────────── Wi-Fi (API Native Wi-Fi de Windows) ─────────────
    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
    [DllImport("wlanapi.dll")] private static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid iface, IntPtr ssid, int bssType, bool secure, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);

    public static WifiInfo? Wifi()
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out IntPtr handle) != 0) return null;
            try
            {
                if (WlanEnumInterfaces(handle, IntPtr.Zero, out IntPtr list) != 0) return null;
                try
                {
                    int count = Marshal.ReadInt32(list);
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr item = list + 8 + i * 532;   // WLAN_INTERFACE_INFO : GUID (16) + nom (512) + état (4)
                        var guid = Marshal.PtrToStructure<Guid>(item);
                        if (Marshal.ReadInt32(item + 528) != 1 /*connecté*/) continue;
                        if (WlanQueryInterface(handle, ref guid, 7 /*current_connection*/, IntPtr.Zero, out _, out IntPtr c, IntPtr.Zero) != 0) continue;
                        try
                        {
                            // WLAN_CONNECTION_ATTRIBUTES : état, mode, profil (512 o), puis WLAN_ASSOCIATION_ATTRIBUTES à 520.
                            int ssidLength = Math.Min(32, Marshal.ReadInt32(c + 520));
                            var ssidBytes = new byte[ssidLength];
                            Marshal.Copy(c + 524, ssidBytes, 0, ssidLength);
                            var bssid = new byte[6];
                            Marshal.Copy(c + 560, bssid, 0, 6);
                            int phy = Marshal.ReadInt32(c + 568), signal = Marshal.ReadInt32(c + 576);
                            double rx = (uint)Marshal.ReadInt32(c + 580) / 1000.0, tx = (uint)Marshal.ReadInt32(c + 584) / 1000.0;
                            int channel = 0;
                            if (WlanQueryInterface(handle, ref guid, 8 /*channel_number*/, IntPtr.Zero, out _, out IntPtr ch, IntPtr.Zero) == 0) { channel = Marshal.ReadInt32(ch); WlanFreeMemory(ch); }
                            var (mhz, rssi) = Frequency(handle, guid, bssid);
                            string band = mhz >= 5925 ? "6 GHz" : mhz >= 4900 ? "5 GHz" : mhz > 0 ? "2,4 GHz" : channel > 14 ? "5 GHz" : "2,4 GHz";
                            string standard = phy switch { 11 => "Wi-Fi 7", 10 => "Wi-Fi 6", 8 => "Wi-Fi 5", 7 => "Wi-Fi 4", 6 => "Wi-Fi 3 (802.11g)", _ => "802.11" };
                            if (phy == 10 && band == "6 GHz") standard = "Wi-Fi 6E";
                            return new WifiInfo(Encoding.UTF8.GetString(ssidBytes), signal, rssi, band, channel, standard, rx, tx);
                        }
                        finally { WlanFreeMemory(c); }
                    }
                    return null;
                }
                finally { WlanFreeMemory(list); }
            }
            finally { WlanCloseHandle(handle, IntPtr.Zero); }
        }
        catch (DllNotFoundException) { return null; }
        catch (Exception e) { Log.Error("Réseau / Wi-Fi", e); return null; }
    }

    /// <summary>Fréquence (MHz) et puissance reçue (dBm) du point d'accès connecté.</summary>
    private static (int Mhz, int Rssi) Frequency(IntPtr handle, Guid guid, byte[] bssid)
    {
        if (WlanGetNetworkBssList(handle, ref guid, IntPtr.Zero, 1, false, IntPtr.Zero, out IntPtr list) != 0) return (0, 0);
        try
        {
            int count = Marshal.ReadInt32(list + 4);
            for (int i = 0; i < count; i++)
            {
                IntPtr entry = list + 8 + i * 360;   // WLAN_BSS_ENTRY
                var mac = new byte[6];
                Marshal.Copy(entry + 40, mac, 0, 6);
                if (!mac.SequenceEqual(bssid)) continue;
                return (Marshal.ReadInt32(entry + 92) / 1000, Marshal.ReadInt32(entry + 56));
            }
            return (0, 0);
        }
        finally { WlanFreeMemory(list); }
    }

    // ───────────── Tests ─────────────
    public static async Task<PingResult> PingAsync(string target, int count = 25, CancellationToken cancel = default)
    {
        var times = new List<double>();
        int lost = 0;
        using var ping = new Ping();
        for (int i = 0; i < count && !cancel.IsCancellationRequested; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(target, 1000);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime == 0 ? 0.5 : reply.RoundtripTime); else lost++;
            }
            catch { lost++; }
            await Task.Delay(60, cancel);
        }
        double jitter = times.Count < 2 ? 0 : times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average();
        return new PingResult(target, times.Count == 0 ? 0 : times.Average(), times.Count == 0 ? 0 : times.Min(), jitter, lost, times.Count + lost);
    }

    /// <summary>Requête DNS minimale (type A) envoyée au serveur ; temps de réponse en ms, ou null.</summary>
    public static async Task<double?> QueryAsync(string server, string domain, int timeoutMs = 1200)
    {
        try
        {
            var packet = new List<byte> { 0, 0, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
            ushort id = (ushort)Random.Shared.Next(1, 65535);
            packet[0] = (byte)(id >> 8); packet[1] = (byte)id;
            foreach (string label in domain.Split('.')) { packet.Add((byte)label.Length); packet.AddRange(Encoding.ASCII.GetBytes(label)); }
            packet.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            var address = IPAddress.Parse(server);
            using var udp = new UdpClient(address.AddressFamily);
            udp.Connect(address, 53);
            var watch = Stopwatch.StartNew();
            await udp.SendAsync(packet.ToArray());
            using var cts = new CancellationTokenSource(timeoutMs);
            while (true)
            {
                var result = await udp.ReceiveAsync(cts.Token);
                if (result.Buffer.Length >= 4 && result.Buffer[0] == packet[0] && result.Buffer[1] == packet[1]) return watch.Elapsed.TotalMilliseconds;
            }
        }
        catch { return null; }
    }

    /// <summary>
    /// Compare les DNS publics et ceux de la connexion actuelle, depuis ce PC : trois passes sur des domaines courants
    /// (jeux, voix, vidéo). Le plus rapide ici est mesuré, il dépend de l'emplacement et du fournisseur d'accès.
    /// </summary>
    public static async Task<List<DnsScore>> BenchmarkAsync(IEnumerable<string> current, IProgress<double>? progress = null)
    {
        var mine = current.Where(a => IPAddress.TryParse(a, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork).Distinct().ToArray();
        var list = Providers.ToList();
        bool isPublic = mine.Length > 0 && Providers.Any(p => p.V4.Contains(mine[0]));
        if (mine.Length > 0 && !isPublic) list.Insert(0, new DnsProvider("actuel", "Actuels (box ou fournisseur d'accès)", "Ceux que vous utilisez maintenant", mine, Array.Empty<string>()));
        var scores = new List<DnsScore>();
        int done = 0, total = list.Count;
        foreach (var provider in list)
        {
            // Première passe pour « réveiller » le chemin réseau, puis trois passes mesurées.
            await Task.WhenAll(Domains.Take(3).Select(d => QueryAsync(provider.V4[0], d)));
            var times = new List<double>();
            var fresh = new List<double>();
            int failed = 0, sent = 0;
            for (int pass = 0; pass < 3; pass++)
                foreach (string domain in Domains)
                {
                    sent++;
                    if (await QueryAsync(provider.V4[0], domain) is double ms) times.Add(ms); else failed++;
                }
            // Noms inédits (sous-domaine au hasard) : aucune mémoire ne peut répondre à la place du serveur.
            foreach (string domain in Domains.Take(6))
            {
                sent++;
                if (await QueryAsync(provider.V4[0], $"astra{Random.Shared.Next(100000, 999999)}.{domain}", 2000) is double ms) fresh.Add(ms); else failed++;
            }
            times.Sort();
            fresh.Sort();
            scores.Add(new DnsScore(provider, times.Count == 0 ? 0 : times[times.Count / 2], fresh.Count == 0 ? 0 : fresh[fresh.Count / 2], failed, sent));
            progress?.Report(++done / (double)total);
        }
        return scores.OrderBy(s => s.Score).ToList();
    }

    // ───────────── État d'origine ─────────────
    public class AdapterValue { public string Adapter { get; set; } = ""; public string Keyword { get; set; } = ""; public string Value { get; set; } = ""; }
    public class State
    {
        /// <summary>DNS d'origine par carte (GUID) : null = automatiques (DHCP).</summary>
        public Dictionary<string, string[]?> DnsV4 { get; set; } = new();
        public Dictionary<string, string[]?> DnsV6 { get; set; } = new();
        public Dictionary<string, int> DnsIndex { get; set; } = new();
        public string DnsProvider { get; set; } = "";
        public List<AdapterValue> Adapter { get; set; } = new();
        public int? WifiPowerAc { get; set; }
        public string? TcpTuning { get; set; }
        public bool DeliveryChanged { get; set; }
        public int? DeliveryBefore { get; set; }
    }

    public static string? FileOverride { get; set; }
    private static string StateFile => FileOverride ?? Path.Combine(AppPaths.Root, "network_state.json");
    public static State Load() => Store.Load<State>(StateFile);
    private static void Save(State s) => Store.SaveJournal(StateFile, s);

    /// <summary>Ligne de commande cachée, sortie lue (PowerShell, netsh, powercfg).</summary>
    public static (int Code, string Output) Run(string file, string args, int timeoutMs = 30000)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return (-1, "délai dépassé"); }
            return (p.ExitCode, output.Result + error.Result);
        }
        catch (Exception e) { return (-1, e.Message); }
    }

    private static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    private static (int, string) Ps(string script) => Run(PowerShell, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; " + script.Replace("\"", "\\\"") + "\"");
    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    // ───────────── DNS ─────────────
    /// <summary>DNS fixés à la main dans Windows (registre), ou null s'ils viennent automatiquement de la box (DHCP).</summary>
    public static string[]? StaticDns(string adapterId, bool v6)
    {
        string key = $@"SYSTEM\CurrentControlSet\Services\{(v6 ? "Tcpip6" : "Tcpip")}\Parameters\Interfaces\{adapterId}";
        using var k = Registry.LocalMachine.OpenSubKey(key);
        string value = k?.GetValue("NameServer") as string ?? "";
        var list = value.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        return list.Length == 0 ? null : list;
    }

    public static string DnsCommand(int index, string[] addresses) =>
        $"Set-DnsClientServerAddress -InterfaceIndex {index} -ServerAddresses @({string.Join(",", addresses.Select(Quote))})";

    /// <summary>Applique un fournisseur DNS (IPv4 et IPv6) à la connexion active. Les DNS d'origine sont gardés la première fois.</summary>
    public static string SetDns(ActiveLink link, DnsProvider provider)
    {
        if (!Admin.IsElevated) return "✗ Droits administrateur nécessaires.";
        var state = Load();
        if (!state.DnsIndex.ContainsKey(link.Id))
        {
            state.DnsV4[link.Id] = StaticDns(link.Id, false);
            state.DnsV6[link.Id] = StaticDns(link.Id, true);
            state.DnsIndex[link.Id] = link.Index;
            Save(state);
        }
        var (code, output) = Ps(DnsCommand(link.Index, provider.V4.Concat(provider.V6).ToArray()));
        if (code != 0) return "✗ Windows a refusé : " + output.Trim();
        state.DnsProvider = provider.Id;
        Save(state);
        FlushDns();
        Log.Info($"Réseau : DNS {provider.Name} sur {link.Name}.");
        return $"✓ DNS {provider.Name} utilisés sur {link.Name}.";
    }

    /// <summary>Remet les DNS d'origine (automatiques ou fixés à la main).</summary>
    public static string RestoreDns()
    {
        var state = Load();
        if (state.DnsIndex.Count == 0) return "• Rien à remettre.";
        var errors = new List<string>();
        foreach (var (id, saved) in state.DnsIndex)
        {
            // Le numéro de la carte peut changer (redémarrage, pilote réinstallé) : on le retrouve par son identifiant.
            if (CurrentIndex(id) is not int index) continue;   // carte retirée : ses réglages sont partis avec elle
            var v4 = state.DnsV4.GetValueOrDefault(id);
            var v6 = state.DnsV6.GetValueOrDefault(id);
            var script = v4 == null && v6 == null ? $"Set-DnsClientServerAddress -InterfaceIndex {index} -ResetServerAddresses"
                : DnsCommand(index, (v4 ?? Array.Empty<string>()).Concat(v6 ?? Array.Empty<string>()).ToArray());
            var (code, output) = Ps(script);
            if (code != 0) errors.Add(output.Trim());
        }
        if (errors.Count > 0) return "✗ " + errors[0];
        state.DnsIndex.Clear(); state.DnsV4.Clear(); state.DnsV6.Clear(); state.DnsProvider = "";
        Save(state);
        FlushDns();
        return "✓ DNS d'origine remis.";
    }

    /// <summary>Numéro actuel d'une carte réseau d'après son identifiant (GUID), ou null si elle n'existe plus.</summary>
    private static int? CurrentIndex(string id)
    {
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (nic == null) return null;
            var props = nic.GetIPProperties();
            return props.GetIPv4Properties()?.Index ?? props.GetIPv6Properties()?.Index;
        }
        catch (NetworkInformationException) { return null; }
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")] private static extern bool DnsFlushResolverCache();
    public static bool FlushDns() { try { return DnsFlushResolverCache(); } catch { return false; } }

    // ───────────── Économies d'énergie de la carte réseau ─────────────
    /// <summary>Réglages du pilote qui mettent la carte en veille ou réduisent sa vitesse au repos (valeur 0 : désactivé).</summary>
    public static readonly (string Keyword, string Label)[] PowerKeywords =
    {
        ("*EEE", "Ethernet à économie d'énergie"), ("AdvancedEEE", "EEE avancé"), ("EnableGreenEthernet", "Ethernet vert"),
        ("PowerSavingMode", "Mode économie d'énergie"), ("GigaLite", "Giga Lite"), ("SipsEnabled", "Économie au repos (Intel)"),
        ("ULPMode", "Très basse consommation (Intel)"), ("ReduceSpeedOnPowerDown", "Vitesse réduite à l'arrêt"), ("*SelectiveSuspend", "Mise en veille sélective"),
    };

    public record AdapterSetting(string Keyword, string Label, string Display, string Value);

    /// <summary>Réglages d'économie d'énergie encore actifs sur la carte (lecture seule).</summary>
    public static List<AdapterSetting> PowerSettings(ActiveLink link)
    {
        var (code, output) = Ps($"Get-NetAdapterAdvancedProperty -Name {Quote(link.Name)} -ErrorAction SilentlyContinue | Select-Object RegistryKeyword,@{{n='V';e={{[string]$_.RegistryValue}}}},DisplayValue | ConvertTo-Json -Compress");
        var list = new List<AdapterSetting>();
        if (code != 0 || output.Trim().Length == 0) return list;
        try
        {
            using var doc = JsonDocument.Parse(output.Trim());
            var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : new List<JsonElement> { doc.RootElement };
            foreach (var item in items)
            {
                string keyword = item.GetProperty("RegistryKeyword").GetString() ?? "", value = item.GetProperty("V").GetString() ?? "";
                var known = PowerKeywords.FirstOrDefault(k => k.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase));
                if (known.Keyword != null && value != "0") list.Add(new AdapterSetting(keyword, known.Label, item.GetProperty("DisplayValue").GetString() ?? "", value));
            }
        }
        catch (Exception e) { Log.Error("Réseau / réglages de la carte", e); }
        return list;
    }

    /// <summary>Désactive les économies d'énergie de la carte. La carte redémarre : la connexion se coupe quelques secondes.</summary>
    public static string DisablePowerSaving(ActiveLink link)
    {
        if (!Admin.IsElevated) return "✗ Droits administrateur nécessaires.";
        var settings = PowerSettings(link);
        if (settings.Count == 0) return "• Déjà désactivées.";
        var state = Load();
        foreach (var s in settings.Where(s => !state.Adapter.Any(a => a.Adapter == link.Name && a.Keyword == s.Keyword)))
            state.Adapter.Add(new AdapterValue { Adapter = link.Name, Keyword = s.Keyword, Value = s.Value });
        Save(state);
        string script = string.Join("; ", settings.Select(s => $"Set-NetAdapterAdvancedProperty -Name {Quote(link.Name)} -RegistryKeyword {Quote(s.Keyword)} -RegistryValue '0' -NoRestart"))
            + $"; Restart-NetAdapter -Name {Quote(link.Name)} -Confirm:$false";
        var (code, output) = Ps(script);
        Log.Info($"Réseau : économies d'énergie de {link.Name} désactivées ({string.Join(", ", settings.Select(s => s.Label))}) → code {code}.");
        return code == 0 ? Fmt.Agree(settings.Count, $"✓ {settings.Count} économie(s) d'énergie désactivée(s)") + $" : {string.Join(", ", settings.Select(s => s.Label))}." : "✗ " + output.Trim();
    }

    public static string RestorePowerSaving()
    {
        var state = Load();
        if (state.Adapter.Count == 0) return "• Rien à remettre.";
        string script = string.Join("; ", state.Adapter.Select(a => $"Set-NetAdapterAdvancedProperty -Name {Quote(a.Adapter)} -RegistryKeyword {Quote(a.Keyword)} -RegistryValue {Quote(a.Value)} -NoRestart"))
            + "; " + string.Join("; ", state.Adapter.Select(a => a.Adapter).Distinct().Select(n => $"Restart-NetAdapter -Name {Quote(n)} -Confirm:$false"));
        var (code, output) = Ps(script);
        if (code != 0) return "✗ " + output.Trim();
        state.Adapter.Clear();
        Save(state);
        return "✓ Réglages d'origine de la carte remis.";
    }

    // ───────────── Wi-Fi à pleine puissance (plan d'alimentation) ─────────────
    private const string WifiGroup = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", WifiSetting = "12bbebe6-58d6-4636-95bb-3217ef867c1a";

    public static int? WifiPowerAc()
    {
        var (code, output) = Run(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), $"/query SCHEME_CURRENT {WifiGroup} {WifiSetting}");
        if (code != 0) return null;
        var values = System.Text.RegularExpressions.Regex.Matches(output, @":\s*0x([0-9a-fA-F]{8})\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
        return values.Count >= 2 ? Convert.ToInt32(values[^2].Groups[1].Value, 16) : null;   // avant-dernier : sur secteur
    }

    public static string WifiFullPower(bool on)
    {
        if (!Admin.IsElevated) return "✗ Droits administrateur nécessaires.";
        var state = Load();
        string powercfg = Path.Combine(Environment.SystemDirectory, "powercfg.exe");
        if (on)
        {
            // Valeur d'origine illisible : on ne change rien, sinon elle ne pourrait jamais être remise.
            if ((state.WifiPowerAc ??= WifiPowerAc()) == null) return "✗ Réglage Wi-Fi illisible dans le plan d'alimentation : rien n'a été changé.";
            Save(state);
            if (Run(powercfg, $"/setacvalueindex SCHEME_CURRENT {WifiGroup} {WifiSetting} 0").Code != 0) return "✗ Windows a refusé le changement.";
        }
        else
        {
            if (state.WifiPowerAc is not int before) return "• Rien à remettre.";
            var (code, output) = Run(powercfg, $"/setacvalueindex SCHEME_CURRENT {WifiGroup} {WifiSetting} {before}");
            if (code != 0) return "✗ " + output.Trim();   // valeur d'origine gardée : nouvel essai possible
            state.WifiPowerAc = null;
            Save(state);
        }
        Run(powercfg, "/setactive SCHEME_CURRENT");
        return on ? "✓ Wi-Fi à pleine puissance sur secteur." : "✓ Économie d'énergie du Wi-Fi remise.";
    }

    // ───────────── Fenêtre de réception TCP ─────────────
    public static string? TcpTuning()
    {
        var (code, output) = Ps("(Get-NetTCPSetting -SettingName Internet -ErrorAction SilentlyContinue).AutoTuningLevelLocal");
        string value = output.Trim();
        return code == 0 && value.Length > 0 ? value : null;
    }

    private static string NetshLevel(string level) => level.ToLowerInvariant() switch { "highlyrestricted" => "highlyrestricted", "restricted" => "restricted", "experimental" => "experimental", "disabled" => "disabled", _ => "normal" };

    public static string TcpNormal(bool on)
    {
        if (!Admin.IsElevated) return "✗ Droits administrateur nécessaires.";
        var state = Load();
        string netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
        if (on)
        {
            state.TcpTuning ??= TcpTuning();
            Save(state);
            var (code, output) = Run(netsh, "int tcp set global autotuninglevel=normal");
            return code == 0 ? "✓ Réception TCP automatique remise sur « normal » : débit complet en téléchargement." : "✗ " + output.Trim();
        }
        if (state.TcpTuning is not string before) return "• Rien à remettre.";
        var (restoreCode, restoreOutput) = Run(netsh, $"int tcp set global autotuninglevel={NetshLevel(before)}");
        if (restoreCode != 0) return "✗ " + restoreOutput.Trim();   // valeur d'origine gardée : nouvel essai possible
        state.TcpTuning = null;
        Save(state);
        return "✓ Réglage d'origine remis.";
    }

    // ───────────── Partage des mises à jour Windows (optimisation de la distribution) ─────────────
    private const string DeliveryKey = @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization";

    // ───────────── Priorité réseau du jeu ─────────────
    // Pendant une partie (jeux PC seulement), une règle de qualité de service de Windows marque les paquets du jeu
    // « temps réel » (DSCP 46, comme la voix sur IP). Les règles vont dans le magasin actif de Windows : rien n'est
    // écrit sur le disque, elles sont retirées à la fin de la partie, et Windows les efface de toute façon au redémarrage.
    private const string QosPrefix = "AstraHub-Jeu";
    private static string[]? _qos;
    private static Timer? _qosTimer;
    private static int _qosBusy;

    /// <summary>Jeux marqués en ce moment (noms d'exécutables).</summary>
    public static IReadOnlyList<string> PrioritizedGames => _qos ?? Array.Empty<string>();

    public static string GamePriority(bool on)
    {
        if (!Admin.IsElevated) return "✗ Droits administrateur nécessaires.";
        App.Settings.NetGamePriority = on;
        App.SaveSettings();
        if (on) { StartGamePriority(); return "✓ Priorité réseau active : le jeu en cours, puis chaque partie, passera devant le reste."; }
        StopGamePriority();
        return "✓ Priorité réseau coupée : plus aucun paquet marqué.";
    }

    /// <summary>Au démarrage d'AstraHub (si l'option est cochée) : suit les parties toutes les 5 secondes.</summary>
    public static void StartGamePriority()
    {
        if (!App.Settings.NetGamePriority || !Admin.IsElevated) return;
        _qosTimer ??= new Timer(_ => QosTick(), null, 1000, 5000);
    }

    /// <summary>Option coupée ou AstraHub fermé : règles retirées tout de suite.</summary>
    public static void StopGamePriority()
    {
        var t = Interlocked.Exchange(ref _qosTimer, null);
        if (t == null && _qos == null) return;
        t?.Dispose();
        while (Interlocked.Exchange(ref _qosBusy, 1) == 1) Thread.Sleep(50);
        try { SetQos(Array.Empty<string>(), force: true); } finally { _qosBusy = 0; }
        _qos = null;
    }

    private static void QosTick()
    {
        if (Interlocked.Exchange(ref _qosBusy, 1) == 1) return;
        try
        {
            if (_qosTimer == null) return;
            // Parties en cours (journal), et jeux lancés depuis AstraHub : jeux PC seulement, jamais l'émulation.
            var pids = App.Play.Running().Where(r => r.Key.StartsWith("pc:", StringComparison.Ordinal)).SelectMany(r => r.Pids)
                .Concat(App.Launcher.RunningPids.Where(kv => !kv.Value.StartsWith("emu_", StringComparison.Ordinal)).Select(kv => kv.Key));
            var exes = pids.Distinct().Select(ExeName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
            SetQos(exes, force: false);
        }
        catch (Exception e) { Log.Error("Priorité réseau du jeu", e); }
        finally { _qosBusy = 0; }
    }

    private static string? ExeName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.SessionId == 0 ? null : p.ProcessName + ".exe"; }
        catch { return null; }
    }

    /// <summary>Script PowerShell qui remplace les règles d'AstraHub par une règle par jeu (vide : les retire).</summary>
    public static string QosScript(IReadOnlyList<string> exes)
    {
        var sb = new StringBuilder($"Get-NetQosPolicy -PolicyStore ActiveStore -ErrorAction SilentlyContinue | Where-Object {{ $_.Name -like '{QosPrefix}*' }} | ForEach-Object {{ Remove-NetQosPolicy -Name $_.Name -PolicyStore ActiveStore -Confirm:$false -ErrorAction SilentlyContinue }}; ");
        for (int i = 0; i < exes.Count; i++)
            sb.Append($"New-NetQosPolicy -Name '{QosPrefix}-{i + 1}' -AppPathNameMatchCondition {Quote(exes[i])} -DSCPAction 46 -NetworkProfile All -PolicyStore ActiveStore -ErrorAction Stop | Out-Null; ");
        return sb.ToString();
    }

    private static void SetQos(string[] exes, bool force)
    {
        if (!force && _qos != null && exes.SequenceEqual(_qos, StringComparer.OrdinalIgnoreCase)) return;
        var (code, output) = Ps(QosScript(exes));
        _qos = exes;   // même en cas d'échec : pas de nouvel essai toutes les 5 secondes
        if (code != 0) { Log.Info("Priorité réseau du jeu refusée par Windows : " + output.Trim()); return; }
        Log.Info(exes.Length > 0 ? $"Priorité réseau : {string.Join(", ", exes)} marqué(s) prioritaire(s) (DSCP 46)." : "Priorité réseau : règles retirées.");
    }

    /// <summary>Règles d'AstraHub réellement actives dans Windows (lecture).</summary>
    public static List<string> ActiveQos()
    {
        var (code, output) = Ps($"Get-NetQosPolicy -PolicyStore ActiveStore -ErrorAction SilentlyContinue | Where-Object {{ $_.Name -like '{QosPrefix}*' }} | ForEach-Object {{ $_.AppPathName }}");
        return code != 0 ? new() : output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    public static bool DeliveryOff()
    {
        using var k = Registry.LocalMachine.OpenSubKey(DeliveryKey);
        return k?.GetValue("DODownloadMode") is int v && (v == 0 || v == 99 || v == 100);
    }

    public static string DeliveryP2P(bool off)
    {
        if (!Admin.IsElevated) return "✗ Droits administrateur nécessaires.";
        var state = Load();
        try
        {
            using var k = Registry.LocalMachine.CreateSubKey(DeliveryKey, true);
            if (off)
            {
                if (!state.DeliveryChanged) { state.DeliveryBefore = k.GetValue("DODownloadMode") as int?; state.DeliveryChanged = true; Save(state); }
                k.SetValue("DODownloadMode", 0, RegistryValueKind.DWord);
                return "✓ Windows n'envoie plus de morceaux de mises à jour à d'autres PC par votre connexion.";
            }
            if (!state.DeliveryChanged) return "• Rien à remettre.";
            if (state.DeliveryBefore is int before) k.SetValue("DODownloadMode", before, RegistryValueKind.DWord); else k.DeleteValue("DODownloadMode", false);
            state.DeliveryChanged = false;
            state.DeliveryBefore = null;
            Save(state);
            return "✓ Réglage d'origine remis.";
        }
        catch (Exception e) { return "✗ " + e.Message; }
    }
}
