using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AstraHubMac.Services;

/// <summary>Nettoyage du Mac : caches, journaux, rapports de plantage, données de compilation, Corbeille.</summary>
public static class MacCleaner
{
    public record Category(string Id, string Name, string Description, bool Default, Func<IEnumerable<string>> Items);
    public record Measured(Category Category, long Bytes, int Files, bool Denied);

    private static string Home => Platform.Home;

    public static readonly Category[] Categories =
    {
        new("caches", "Caches des applications", "Fichiers temporaires refaits par les applications au besoin (plus de 2 jours).", true,
            () => Entries(Path.Combine(Home, "Library", "Caches"), TimeSpan.FromDays(2), skip: n => n.StartsWith("com.apple.", StringComparison.Ordinal) || n == "CloudKit")),
        new("logs", "Journaux", "Journaux des applications de plus de 7 jours.", true, () => Entries(Path.Combine(Home, "Library", "Logs"), TimeSpan.FromDays(7), skip: n => n == "DiagnosticReports")),
        new("crash", "Rapports de plantage", "Rapports d'erreur déjà envoyés ou inutiles.", true, () => Entries(Path.Combine(Home, "Library", "Logs", "DiagnosticReports"), TimeSpan.Zero)),
        new("xcode", "Données de compilation Xcode", "DerivedData : refait à la prochaine compilation.", false, () => Entries(Path.Combine(Home, "Library", "Developer", "Xcode", "DerivedData"), TimeSpan.Zero)),
        new("trash", "Corbeille", "Vide la Corbeille (définitif).", false, () => Entries(Path.Combine(Home, ".Trash"), TimeSpan.Zero)),
    };

    private static IEnumerable<string> Entries(string dir, TimeSpan age, Func<string, bool>? skip = null)
    {
        if (!Directory.Exists(dir)) yield break;
        IEnumerable<string> items;
        try { items = Directory.EnumerateFileSystemEntries(dir).ToList(); } catch (UnauthorizedAccessException) { throw; } catch { yield break; }
        foreach (string item in items)
        {
            if (skip?.Invoke(Path.GetFileName(item)) == true) continue;
            try { if (age > TimeSpan.Zero && DateTime.Now - Directory.GetLastWriteTime(item) < age && DateTime.Now - File.GetLastWriteTime(item) < age) continue; } catch { continue; }
            yield return item;
        }
    }

    private static (long Bytes, int Files) Size(string path)
    {
        try
        {
            if (File.Exists(path)) return (new FileInfo(path).Length, 1);
            long bytes = 0; int files = 0;
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            { bytes += f.Length; files++; }
            return (bytes, files);
        }
        catch { return (0, 0); }
    }

    public static Measured Measure(Category c)
    {
        try
        {
            long bytes = 0; int files = 0;
            foreach (string item in c.Items()) { var (b, f) = Size(item); bytes += b; files += f; }
            return new(c, bytes, files, false);
        }
        catch (UnauthorizedAccessException) { return new(c, 0, 0, true); }
    }

    public static (long Freed, int Failed) Clean(Category c)
    {
        long freed = 0; int failed = 0;
        foreach (string item in c.Items().ToList())
        {
            var (b, _) = Size(item);
            try
            {
                if (Directory.Exists(item)) Directory.Delete(item, true); else File.Delete(item);
                freed += b;
            }
            catch { failed++; }
        }
        Log.Info($"Nettoyage {c.Name} : {Fmt.Bytes(freed)} libérés, {failed} élément(s) en cours d'utilisation laissés.");
        return (freed, failed);
    }
}

/// <summary>Serveur DNS public et ses adresses.</summary>
public record DnsProvider(string Id, string Name, string Note, string[] V4, string[] V6);
public record DnsScore(DnsProvider Provider, double Median, double Fresh, int Failed, int Total)
{
    public double Score => Failed == Total ? double.MaxValue : (Median + Fresh) / 2 + 400.0 * Failed / Total;
}
public record PingResult(double Average, double Best, double Jitter, int Lost, int Sent)
{
    public double LossPercent => Sent == 0 ? 0 : 100.0 * Lost / Sent;
}
public record NetLink(string Service, string Device, bool Wifi, string Address, string Gateway, string[] Dns, bool DnsAutomatic);
public record WifiInfo(string Network, string Channel, string Standard, string Signal, string Rate);

/// <summary>
/// Réseau sur Mac : connexion utilisée, test de latence, DNS le plus rapide depuis chez soi (mesuré), changement des DNS du
/// service réseau (networksetup) et coupure d'AWDL (AirDrop) qui provoque des pics de latence Wi-Fi.
/// </summary>
public static class MacNetwork
{
    public static readonly DnsProvider[] Providers =
    {
        new("cloudflare", "Cloudflare", "Rapide partout, ne garde pas d'historique", new[] { "1.1.1.1", "1.0.0.1" }, new[] { "2606:4700:4700::1111", "2606:4700:4700::1001" }),
        new("google", "Google", "Très fiable, réseau mondial", new[] { "8.8.8.8", "8.8.4.4" }, new[] { "2001:4860:4860::8888", "2001:4860:4860::8844" }),
        new("quad9", "Quad9", "Bloque les sites malveillants connus", new[] { "9.9.9.9", "149.112.112.112" }, new[] { "2620:fe::fe", "2620:fe::9" }),
        new("adguard", "AdGuard", "Bloque aussi les publicités et pisteurs", new[] { "94.140.14.14", "94.140.15.15" }, new[] { "2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff" }),
        new("opendns", "OpenDNS", "Cisco, réseau mondial", new[] { "208.67.222.222", "208.67.220.220" }, new[] { "2620:119:35::35", "2620:119:53::53" }),
    };
    private static readonly string[] Domains = { "google.com", "youtube.com", "steampowered.com", "discord.com", "twitch.tv", "epicgames.com", "apple.com", "riotgames.com" };

    public static NetLink? Active()
    {
        if (!Platform.Mac) return null;
        var route = Shell.Exec("/sbin/route", "-n", "get", "default").Output;
        string device = Regex.Match(route, @"interface:\s*(\S+)").Groups[1].Value, gateway = Regex.Match(route, @"gateway:\s*(\S+)").Groups[1].Value;
        if (device.Length == 0) return null;
        var ports = Shell.Exec("/usr/sbin/networksetup", "-listallhardwareports").Output;
        var m = Regex.Match(ports, @"Hardware Port:\s*(.+)\r?\nDevice:\s*" + Regex.Escape(device) + @"\b");
        string service = m.Success ? m.Groups[1].Value.Trim() : device;
        string address = Shell.Exec("/usr/sbin/ipconfig", "getifaddr", device).Output.Trim();
        var dnsOut = Shell.Exec("/usr/sbin/networksetup", "-getdnsservers", service).Output;
        bool automatic = !Regex.IsMatch(dnsOut, @"^\d|^[0-9a-f:]+$", RegexOptions.Multiline);
        var dns = automatic ? Regex.Matches(Shell.Exec("/usr/sbin/scutil", "--dns").Output, @"nameserver\[\d+\]\s*:\s*(\S+)").Select(x => x.Groups[1].Value).Distinct().Take(4).ToArray()
                            : dnsOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool wifi = service.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) || service.Contains("AirPort", StringComparison.OrdinalIgnoreCase);
        return new NetLink(service, device, wifi, address, gateway, dns, automatic);
    }

    public static WifiInfo? Wifi()
    {
        var r = Shell.ExecTimeout(15000, "/usr/sbin/system_profiler", "SPAirPortDataType", "-json");
        if (!r.Ok) return null;
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            foreach (var item in doc.RootElement.GetProperty("SPAirPortDataType").EnumerateArray())
                foreach (var iface in item.GetProperty("spairport_airport_interfaces").EnumerateArray())
                    if (iface.TryGetProperty("spairport_current_network_information", out var c))
                    {
                        string S(string k) => c.TryGetProperty(k, out var v) ? v.ToString() : "";
                        string name = S("_name");
                        return new WifiInfo(name.Length == 0 || name.Contains("redacted") ? "réseau Wi-Fi" : name, S("spairport_network_channel"), S("spairport_network_phymode"), S("spairport_signal_noise"), S("spairport_network_rate"));
                    }
        }
        catch (Exception e) { Log.Error("Wi-Fi", e); }
        return null;
    }

    public static async Task<PingResult> PingAsync(string target, int count = 25)
    {
        var times = new List<double>();
        int lost = 0;
        using var ping = new Ping();
        for (int i = 0; i < count; i++)
        {
            try { var reply = await ping.SendPingAsync(target, 1000); if (reply.Status == IPStatus.Success) times.Add(Math.Max(0.5, reply.RoundtripTime)); else lost++; }
            catch { lost++; }
            await Task.Delay(60);
        }
        double jitter = times.Count < 2 ? 0 : times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average();
        return new(times.Count == 0 ? 0 : times.Average(), times.Count == 0 ? 0 : times.Min(), jitter, lost, times.Count + lost);
    }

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

    public static async Task<List<DnsScore>> BenchmarkAsync(IEnumerable<string> current, IProgress<double>? progress = null)
    {
        var mine = current.Where(a => IPAddress.TryParse(a, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork).Distinct().ToArray();
        var list = Providers.ToList();
        if (mine.Length > 0 && !Providers.Any(p => p.V4.Contains(mine[0])))
            list.Insert(0, new DnsProvider("actuel", "Actuels (box ou fournisseur d'accès)", "Ceux que vous utilisez maintenant", mine, Array.Empty<string>()));
        var scores = new List<DnsScore>();
        int done = 0;
        foreach (var provider in list)
        {
            await Task.WhenAll(Domains.Take(3).Select(d => QueryAsync(provider.V4[0], d)));
            var times = new List<double>(); var fresh = new List<double>();
            int failed = 0, sent = 0;
            for (int pass = 0; pass < 3; pass++)
                foreach (string domain in Domains) { sent++; if (await QueryAsync(provider.V4[0], domain) is double ms) times.Add(ms); else failed++; }
            foreach (string domain in Domains.Take(6)) { sent++; if (await QueryAsync(provider.V4[0], $"astra{Random.Shared.Next(100000, 999999)}.{domain}", 2000) is double ms) fresh.Add(ms); else failed++; }
            times.Sort(); fresh.Sort();
            scores.Add(new DnsScore(provider, times.Count == 0 ? 0 : times[times.Count / 2], fresh.Count == 0 ? 0 : fresh[fresh.Count / 2], failed, sent));
            progress?.Report(++done / (double)list.Count);
        }
        return scores.OrderBy(s => s.Score).ToList();
    }

    public class DnsBackup { public string Service { get; set; } = ""; public string[]? Servers { get; set; } }
    private static string BackupFile => Path.Combine(AppPaths.Root, "dns_origine.json");

    public static string SetDns(NetLink link, DnsProvider p)
    {
        if (!File.Exists(BackupFile)) Store.Save(BackupFile, new DnsBackup { Service = link.Service, Servers = link.DnsAutomatic ? null : link.Dns });
        string servers = string.Join(" ", p.V4.Concat(p.V6));
        var r = Shell.Admin($"/usr/sbin/networksetup -setdnsservers {Shell.Quote(link.Service)} {servers}; /usr/bin/dscacheutil -flushcache; /usr/bin/killall -HUP mDNSResponder", "changer les DNS");
        return r.Ok ? $"✓ DNS {p.Name} utilisés sur {link.Service}." : "✗ " + (r.Error.Contains("-128") ? "Annulé." : r.Error.Trim());
    }

    public static bool HasBackup => File.Exists(BackupFile);

    public static string RestoreDns()
    {
        if (!File.Exists(BackupFile)) return "• Rien à remettre.";
        var b = Store.Load<DnsBackup>(BackupFile);
        string servers = b.Servers == null || b.Servers.Length == 0 ? "Empty" : string.Join(" ", b.Servers);
        var r = Shell.Admin($"/usr/sbin/networksetup -setdnsservers {Shell.Quote(b.Service)} {servers}; /usr/bin/dscacheutil -flushcache; /usr/bin/killall -HUP mDNSResponder", "remettre vos DNS");
        if (!r.Ok) return "✗ " + (r.Error.Contains("-128") ? "Annulé." : r.Error.Trim());
        File.Delete(BackupFile);
        return "✓ DNS d'origine remis.";
    }

    public static string FlushDns()
    {
        var r = Shell.Admin("/usr/bin/dscacheutil -flushcache; /usr/bin/killall -HUP mDNSResponder", "vider le cache DNS");
        return r.Ok ? "✓ Cache DNS vidé." : "✗ " + (r.Error.Contains("-128") ? "Annulé." : r.Error.Trim());
    }
}
