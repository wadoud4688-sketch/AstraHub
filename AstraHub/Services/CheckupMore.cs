using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Contrôle technique, suite : ce qui compte pour qu'un PC fonctionne bien quel que soit l'usage (jeu, travail, création) :
/// températures, programmes gourmands, mémoire réservée, place récupérable, accès à Internet, heure, mises à jour, services
/// indispensables, son, antivirus, pare-feu, sauvegardes, réparation de Windows, blocages imposés par le registre et plantages
/// de programmes. Lecture seule ; une correction passe par une sauvegarde des valeurs d'origine (annulable) ou ouvre le bon
/// réglage de Windows.
/// </summary>
public static partial class Checkup
{
    // ───────────── Journaux : derniers événements ─────────────
    /// <summary>Derniers événements d'un journal (du plus récent au plus ancien) ; null si le journal est illisible (droits).</summary>
    public static List<EventRecordLite>? LastEvents(string log, string xpath, int max)
    {
        var list = new List<EventRecordLite>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true });
            for (int n = 0; n < max; n++)
            {
                using var r = reader.ReadEvent();
                if (r == null) break;
                var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var props = new List<string>();
                try
                {
                    XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
                    foreach (var d in XDocument.Parse(r.ToXml()).Descendants(ns + "Data"))
                    {
                        props.Add(d.Value);
                        if (d.Attribute("Name")?.Value is { Length: > 0 } name) data[name] = d.Value;
                    }
                }
                catch { }
                list.Add(new EventRecordLite(r.ProviderName ?? "", r.Id, r.TimeCreated ?? DateTime.MinValue, data, props));
            }
        }
        catch (UnauthorizedAccessException) { return null; }
        catch (EventLogException e) when (e is EventLogNotFoundException) { return list; }
        catch (EventLogException) { return null; }
        return list;
    }

    public record EventRecordLite(string Provider, int Id, DateTime Time, Dictionary<string, string> Data, List<string> Props);

    private static string Plural(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    /// <summary>« a, b, c » ou « a, b, c et 4 autres ».</summary>
    private static string Join(IEnumerable<string> items, int max)
    {
        var all = items.ToList();
        return string.Join(", ", all.Take(max)) + (all.Count > max ? $" et {all.Count - max} autres" : "");
    }

    /// <summary>Nom lisible d'un programme, avec une majuscule (« L'indexation de Windows », « Google Chrome », « Code »).</summary>
    private static string Prog(string exe)
    {
        string name = StutterProbe.Friendly(exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : exe + ".exe");
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Length > 0 ? char.ToUpper(name[0]) + name[1..] : name;
    }

    // ═════════════ Affichage : définition native ═════════════
    public static CheckResult Resolution(List<GpuAdapter> gpus, List<HdrDisplay> screens, Dictionary<string, (int Width, int Height)> native)
    {
        const string id = "native", glyph = "\uE7F4", title = "Définition de l'écran";
        var real = screens.Where(s => AdapterOf(s, gpus) is not { Real: false }).ToList();
        var list = real.Select(s => (Screen: s, Mode: Screens.GetMode(s.Device), Native: native.TryGetValue(s.Device, out var n) ? n : ((int, int)?)null))
            .Where(x => x.Mode != null && x.Native is { Item1: > 0 }).Select(x => (x.Screen, Mode: x.Mode!, Native: x.Native!.Value)).ToList();
        if (list.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné la définition native des écrans.");
        var low = list.Where(x => (long)x.Mode.Width * x.Mode.Height < (long)x.Native.Item1 * x.Native.Item2).ToList();
        string Line((HdrDisplay Screen, DisplayMode Mode, (int, int) Native) x) => $"{Name(x.Screen)} : {x.Mode.Width} × {x.Mode.Height}"
            + ((long)x.Mode.Width * x.Mode.Height < (long)x.Native.Item1 * x.Native.Item2 ? $" (définition native : {x.Native.Item1} × {x.Native.Item2})" : " (native)");
        if (low.Count == 0)
            return new CheckResult(id, glyph, title, 0, list.Count == 1 ? $"{list[0].Mode.Width} × {list[0].Mode.Height}" : "Native partout",
                string.Join("\n", list.Select(Line)) + "\nChaque écran affiche sa définition native : texte et image nets, sans agrandissement flou.");
        return new CheckResult(id, glyph, title, 1, low.Count == 1 ? $"{low[0].Mode.Width} × {low[0].Mode.Height}" : $"{low.Count} écrans",
            string.Join("\n", list.Select(Line)) + "\nUn écran réglé sous sa définition native rend tout flou : Windows agrandit l'image pour remplir la dalle. "
            + "Choisissez la définition marquée « (recommandé) » dans Paramètres > Système > Affichage. Un jeu peut tourner plus bas tout en laissant Windows en natif.",
            "Ouvrir les réglages d'affichage", Open("ms-settings:display", "Réglages d'affichage ouverts."));
    }

    // ═════════════ Températures et charge ═════════════
    /// <summary>Températures de la carte graphique dédiée (AMD ou NVIDIA), lues maintenant.</summary>
    public static (double? Temp, double? Hotspot)? GpuTemps()
    {
        try { if (Amd.ReadGpuSensors() is { } a && (a.Temp != null || a.Hotspot != null)) return (a.Temp, a.Hotspot); } catch { }
        try { if (Nvml.Read() is { Temp: not null } n) return (n.Temp, null); } catch { }
        return null;
    }

    public static CheckResult Temperatures(double? cpu, string cpuStatus, (double? Temp, double? Hotspot)? gpu, List<DiskInfo> disks, bool gameRunning)
    {
        const string id = "temps", glyph = "\uE706", title = "Températures";
        var lines = new List<string>();
        var parts = new List<string>();
        int level = 0;
        void Rate(int l) => level = Math.Max(level, l);
        if (cpu is double c)
        {
            Rate(gameRunning ? (c >= 95 ? 2 : c >= 90 ? 1 : 0) : (c >= 85 ? 2 : c >= 70 ? 1 : 0));
            lines.Add($"Processeur : {c:0} °C");
            parts.Add($"CPU {c:0} °C");
        }
        else lines.Add("Processeur : non lu" + (cpuStatus.Length > 0 ? $" ({cpuStatus})" : ""));
        if (gpu is { } g && (g.Temp ?? g.Hotspot) is double)
        {
            if (g.Temp is double t) Rate(gameRunning ? (t >= 90 ? 2 : t >= 85 ? 1 : 0) : (t >= 85 ? 2 : t >= 70 ? 1 : 0));
            if (g.Hotspot is double h) Rate(gameRunning ? (h >= 108 ? 2 : h >= 100 ? 1 : 0) : (h >= 95 ? 2 : h >= 85 ? 1 : 0));
            lines.Add("Carte graphique : " + string.Join(", ", new[] { g.Temp is double t2 ? $"{t2:0} °C" : "", g.Hotspot is double h2 ? $"point le plus chaud {h2:0} °C" : "" }.Where(s => s.Length > 0)));
            parts.Add($"GPU {(g.Temp ?? g.Hotspot):0} °C");
        }
        foreach (var d in disks.Where(d => d.Health.TemperatureC is int))
        {
            int t = d.Health.TemperatureC!.Value;
            Rate(t >= 80 ? 2 : t >= 70 ? 1 : 0);
            lines.Add($"{d.Model} : {t} °C");
        }
        if (parts.Count == 0 && lines.Count <= 1) return new CheckResult(id, glyph, title, -1, "—", string.Join("\n", lines) + "\nAucune température n'a pu être lue sur ce PC.");
        string when = gameRunning ? "Un jeu tourne : ce sont des températures en charge." : "Mesurées maintenant, PC peu chargé.";
        string text = string.Join("\n", lines) + "\n" + when;
        if (level == 0) return new CheckResult(id, glyph, title, 0, parts.Count > 0 ? string.Join(" · ", parts) : "Normales", text + " Rien ne chauffe anormalement.");
        return new CheckResult(id, glyph, title, level, parts.Count > 0 ? string.Join(" · ", parts) : "Trop chaud", text
            + "\nTrop chaud pour ce moment : le matériel baisse sa fréquence (ralentissements) et s'use plus vite. Dépoussiérez ventilateurs et filtres, vérifiez que "
            + "chaque ventilateur tourne et que le boîtier respire ; au-delà de 4 ou 5 ans, la pâte thermique du processeur peut être à refaire.");
    }

    public record ProcLoad(string Name, double CpuPercent, long Memory);

    /// <summary>Charge de chaque programme sur un court instant (temps processeur entre deux relevés, mémoire privée).</summary>
    public static List<ProcLoad> SampleLoad(int ms = 1500)
    {
        var first = new Dictionary<int, (string Name, TimeSpan Cpu)>();
        foreach (var p in Process.GetProcesses())
            using (p) { try { first[p.Id] = (p.ProcessName, p.TotalProcessorTime); } catch { } }
        var sw = Stopwatch.StartNew();
        Thread.Sleep(ms);
        double span = sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount;
        var list = new List<ProcLoad>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                string name;
                long mem = 0;
                try { name = p.ProcessName; } catch { continue; }
                try { mem = p.PrivateMemorySize64; } catch { }
                double cpu = 0;
                try { if (first.TryGetValue(p.Id, out var f) && f.Name == name) cpu = (p.TotalProcessorTime - f.Cpu).TotalMilliseconds / span * 100; } catch { }
                list.Add(new ProcLoad(name, Math.Max(0, cpu), mem));
            }
        return list.Where(x => x.Name is not ("Idle" or "System Idle Process"))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(g => new ProcLoad(g.Key, g.Sum(x => x.CpuPercent), g.Sum(x => x.Memory))).ToList();
    }

    public static CheckResult Hogs(List<ProcLoad> load, IEnumerable<string> gameExes, long totalRam)
    {
        const string id = "hogs", glyph = "\uE9D2", title = "Programmes gourmands en ce moment";
        if (load.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "La liste des programmes n'a pas pu être lue.");
        var games = new HashSet<string>(gameExes.Select(e => Path.GetFileNameWithoutExtension(e)), StringComparer.OrdinalIgnoreCase);
        string self = Process.GetCurrentProcess().ProcessName;
        var others = load.Where(x => !games.Contains(x.Name) && !x.Name.Equals(self, StringComparison.OrdinalIgnoreCase)).ToList();
        var busy = others.Where(x => x.CpuPercent >= 10).OrderByDescending(x => x.CpuPercent).Take(4).ToList();
        var heavy = others.Where(x => totalRam > 0 && x.Memory >= totalRam / 5).OrderByDescending(x => x.Memory).Take(3).ToList();
        var topMem = others.OrderByDescending(x => x.Memory).Take(3).ToList();
        string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} Go" : $"{b / (double)(1L << 20):0} Mo";
        var lines = new List<string>();
        foreach (var x in busy) lines.Add($"• {Prog(x.Name)} : {x.CpuPercent:0} % du processeur, {Bytes(x.Memory)}");
        lines.Add("Plus grosse mémoire : " + string.Join(", ", topMem.Select(x => $"{Prog(x.Name)} ({Bytes(x.Memory)})")) + ".");
        double total = load.Sum(x => x.CpuPercent);
        int level = busy.Any(x => x.CpuPercent >= 25) || heavy.Any(x => totalRam > 0 && x.Memory >= totalRam * 2 / 5) ? 1 : 0;
        string head = $"Mesure de 1,5 seconde : processeur occupé à {Math.Min(100, total):0} % au total{(games.Count > 0 && load.Any(x => games.Contains(x.Name)) ? " (jeu compris)" : "")}.";
        if (level == 0)
            return new CheckResult(id, glyph, title, 0, busy.Count == 0 ? "Calme" : Plural(busy.Count, "actif", "actifs"), head + "\n" + string.Join("\n", lines)
                + "\nAucun programme n'accapare le processeur ou la mémoire.");
        return new CheckResult(id, glyph, title, 1, Plural(busy.Count(x => x.CpuPercent >= 25) + heavy.Count, "gourmand", "gourmands"), head + "\n" + string.Join("\n", lines)
            + "\nUn programme qui occupe autant le processeur ou la mémoire ralentit tout le reste. S'il le fait sans que vous l'utilisiez (mise à jour, analyse, "
            + "indexation), attendez qu'il finisse ; s'il le fait tout le temps, retirez-le du démarrage ou désinstallez-le.");
    }

    public static CheckResult Commit()
    {
        const string id = "commit", glyph = "\uE964", title = "Mémoire réservée par les programmes";
        var m = Mem();
        if (m.TotalPage <= 0) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné la mémoire réservée.");
        long used = m.TotalPage - m.AvailPage;
        double pct = used * 100.0 / m.TotalPage;
        string text = $"Les programmes ont réservé {Size(used)} sur {Size(m.TotalPage)} possibles (mémoire + fichier d'échange), soit {pct:0} %.";
        if (pct < 80) return new CheckResult(id, glyph, title, 0, $"{pct:0} %", text + " Il reste de la marge.");
        return new CheckResult(id, glyph, title, pct >= 90 ? 2 : 1, $"{pct:0} %", text
            + "\nPrès de la limite, Windows refuse de la mémoire : les programmes plantent ou affichent « mémoire insuffisante ». Fermez ce qui ne sert pas, "
            + "laissez Windows gérer la taille du fichier d'échange, ou ajoutez de la mémoire.");
    }

    // ═════════════ Mémoire : test de Windows ═════════════
    public static EventRecordLite? LastMemoryTest() =>
        LastEvents("System", "*[System[Provider[@Name='Microsoft-Windows-MemoryDiagnostics-Results'] and (EventID=1101 or EventID=1102)]]", 1)?.FirstOrDefault();

    public static CheckResult MemoryTest(EventRecordLite? last, bool unstable)
    {
        const string id = "memtest", glyph = "\uE9D9", title = "Test de la mémoire";
        var run = Open("mdsched.exe", "L'outil de Windows propose de redémarrer pour tester la mémoire (environ 15 minutes).");
        if (last == null)
            return new CheckResult(id, glyph, title, unstable ? 1 : 0, "Jamais fait",
                "L'outil de diagnostic de la mémoire de Windows n'a jamais été lancé sur ce PC." + (unstable
                    ? " Avec des écrans bleus ou des plantages, c'est le premier test à faire : une barrette défaillante ou un EXPO / XMP instable en est souvent la cause."
                    : " Inutile tant que le PC est stable."), "Lancer le test de la mémoire", run);
        if (last.Id == 1102)
            return new CheckResult(id, glyph, title, 2, "Erreurs trouvées", $"Le test du {Date(last.Time)} a trouvé des erreurs de mémoire : désactivez EXPO / XMP "
                + "et tout overclocking dans le BIOS, puis refaites le test ; si les erreurs restent, testez les barrettes une par une pour trouver la fautive.", "Refaire le test", run);
        return new CheckResult(id, glyph, title, 0, "Aucune erreur", $"Le dernier test de Windows, le {Date(last.Time)}, n'a trouvé aucune erreur de mémoire.");
    }

    // ═════════════ Batterie : usure ═════════════
    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
    [DllImport("setupapi.dll", SetLastError = true)] private static extern IntPtr SetupDiGetClassDevsW(ref Guid cls, IntPtr enumerator, IntPtr parent, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid cls, int index, ref SpDeviceInterfaceData data);
    [DllImport("setupapi.dll", SetLastError = true)] private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SpDeviceInterfaceData data, IntPtr detail, int size, out int required, IntPtr devInfo);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inSize, byte[]? output, int outSize, out int returned, IntPtr overlapped);

    /// <summary>Capacité d'origine et capacité actuelle (mWh) de chaque batterie, plus le nombre de cycles.</summary>
    public static List<(uint Design, uint Full, uint Cycles)> BatteryCapacities()
    {
        var list = new List<(uint, uint, uint)>();
        var cls = new Guid("72631e54-78a4-11d0-bcf7-00aa00b7b32a");   // GUID_DEVICE_BATTERY
        IntPtr set = SetupDiGetClassDevsW(ref cls, IntPtr.Zero, IntPtr.Zero, 0x12 /*PRESENT | DEVICEINTERFACE*/);
        if (set == new IntPtr(-1)) return list;
        try
        {
            for (int i = 0; i < 8; i++)
            {
                var data = new SpDeviceInterfaceData { Size = Marshal.SizeOf<SpDeviceInterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref cls, i, ref data)) break;
                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out int need, IntPtr.Zero);
                if (need <= 0) continue;
                IntPtr detail = Marshal.AllocHGlobal(need);
                string path;
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, need, out _, IntPtr.Zero)) continue;
                    path = Marshal.PtrToStringUni(detail + 4) ?? "";
                }
                finally { Marshal.FreeHGlobal(detail); }
                using var h = CreateFileW(path, 0x80000000 /*GENERIC_READ*/, 3, IntPtr.Zero, 3 /*OPEN_EXISTING*/, 0x80, IntPtr.Zero);
                if (h.IsInvalid) continue;
                byte[] tag = new byte[4];
                if (!DeviceIoControl(h, 0x294040 /*IOCTL_BATTERY_QUERY_TAG*/, new byte[4], 4, tag, 4, out _, IntPtr.Zero) || BitConverter.ToUInt32(tag, 0) == 0) continue;
                byte[] query = new byte[12];
                tag.CopyTo(query, 0);   // BatteryTag ; InformationLevel 0 = BatteryInformation
                byte[] info = new byte[36];
                if (!DeviceIoControl(h, 0x294044 /*IOCTL_BATTERY_QUERY_INFORMATION*/, query, 12, info, 36, out _, IntPtr.Zero)) continue;
                if ((BitConverter.ToUInt32(info, 0) & 0x40000000) != 0) continue;   // capacités relatives (%) : usure illisible
                list.Add((BitConverter.ToUInt32(info, 12), BitConverter.ToUInt32(info, 16), BitConverter.ToUInt32(info, 32)));
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    public static CheckResult BatteryHealth(List<(uint Design, uint Full, uint Cycles)> batteries)
    {
        const string id = "batteryhealth", glyph = "\uE83F", title = "Usure de la batterie";
        var b = batteries.Where(x => x.Design > 0 && x.Full > 0).ToList();
        if (b.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "La batterie ne donne pas sa capacité d'origine.");
        double health = Math.Min(100, b.Sum(x => (double)x.Full) * 100 / b.Sum(x => (double)x.Design));
        uint cycles = b.Max(x => x.Cycles);
        string text = $"La batterie garde {health:0} % de sa capacité d'origine ({b.Sum(x => x.Full) / 1000.0:0.#} Wh sur {b.Sum(x => x.Design) / 1000.0:0.#} Wh)"
            + (cycles > 0 ? $", après {cycles} cycles de charge." : ".");
        if (health >= 80) return new CheckResult(id, glyph, title, 0, $"{health:0} %", text + " C'est une batterie en bonne santé.");
        return new CheckResult(id, glyph, title, health < 60 ? 2 : 1, $"{health:0} %", text + " L'autonomie a nettement baissé"
            + (health < 60 ? " : la batterie est à remplacer (chez le fabricant ou un réparateur)." : ". Éviter de la laisser à 100 % en permanence ralentit l'usure (option de charge limitée du fabricant)."));
    }

    // ═════════════ Disques : place récupérable, système de fichiers, optimisation ═════════════
    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleInfo { public int Size; public long Bytes; public long Items; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBinW(string? root, ref RecycleInfo info);

    /// <summary>Taille d'un dossier, en s'arrêtant au bout de <paramref name="budget"/> (alors « au moins »).</summary>
    public static long FolderSize(string dir, TimeSpan budget, out bool partial)
    {
        partial = false;
        long total = 0;
        if (!Directory.Exists(dir)) return 0;
        var sw = Stopwatch.StartNew();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        int n = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", options))
            {
                try { total += f.Length; } catch { }
                if (++n % 500 == 0 && sw.Elapsed > budget) { partial = true; break; }
            }
        }
        catch { partial = true; }
        return total;
    }

    public record Reclaimable(string What, long Bytes, bool Partial);

    public static List<Reclaimable> ReclaimableSpace()
    {
        var list = new List<Reclaimable>();
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var budget = TimeSpan.FromSeconds(3);
        void Folder(string what, params string[] dirs)
        {
            long sum = 0;
            bool partial = false;
            foreach (var d in dirs) { sum += FolderSize(d, budget, out bool p); partial |= p; }
            if (sum > 0) list.Add(new Reclaimable(what, sum, partial));
        }
        Folder("Fichiers temporaires", Path.GetTempPath());
        Folder("Fichiers temporaires de Windows", Path.Combine(win, "Temp"));
        Folder("Téléchargements de Windows Update", Path.Combine(win, "SoftwareDistribution", "Download"));
        Folder("Rapports de plantage", Path.Combine(win, "Minidump"), Path.Combine(win, "LiveKernelReports"), Path.Combine(local, "CrashDumps"));
        try { var dump = new FileInfo(Path.Combine(win, "MEMORY.DMP")); if (dump.Exists) list.Add(new Reclaimable("Vidage mémoire du dernier écran bleu", dump.Length, false)); } catch { }
        string old = Path.Combine(Path.GetPathRoot(win) ?? "C:\\", "Windows.old");
        if (Directory.Exists(old)) Folder("Ancienne installation de Windows (Windows.old)", old);
        var bin = new RecycleInfo { Size = Marshal.SizeOf<RecycleInfo>() };
        try { if (SHQueryRecycleBinW(null, ref bin) == 0 && bin.Bytes > 0) list.Add(new Reclaimable($"Corbeille ({Plural((int)bin.Items, "élément", "éléments")})", bin.Bytes, false)); } catch { }
        return list;
    }

    public static CheckResult Reclaim(List<Reclaimable> items, List<DiskInfo> disks)
    {
        const string id = "reclaim", glyph = "\uE74D", title = "Place récupérable";
        long total = items.Sum(i => i.Bytes);
        string Mb(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.#} Go" : $"{b / (double)(1L << 20):0} Mo";
        var sys = DiskOf(disks, Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:");
        var vol = sys?.Volumes.FirstOrDefault(v => v.Letter.TrimEnd('\\').Equals((Path.GetPathRoot(Environment.SystemDirectory) ?? "C:").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        bool tight = vol != null && (vol.Free < 20L << 30 || vol.Free < vol.Total / 10);
        string lines = items.Count == 0 ? "" : string.Join("\n", items.OrderByDescending(i => i.Bytes).Select(i => $"• {i.What} : {(i.Partial ? "au moins " : "")}{Mb(i.Bytes)}")) + "\n";
        var dyson = new Func<string>(() =>
        {
            try
            {
                System.Windows.Application.Current?.Dispatcher.Invoke(() => (System.Windows.Application.Current.MainWindow as MainWindow)?.Navigate("dyson"));
                return "Dyson ouvert : il nettoie ces fichiers sans toucher à vos documents.";
            }
            catch (Exception e) { return e.Message; }
        });
        if (total < 1L << 30 && !tight)
            return new CheckResult(id, glyph, title, 0, Mb(total), lines + "Peu de fichiers inutiles à récupérer.");
        int level = total >= 20L << 30 || (tight && total >= 2L << 30) ? 1 : 0;
        return new CheckResult(id, glyph, title, level, Mb(total), lines + (tight && vol != null ? $"Le disque de Windows n'a plus que {Size(vol.Free)} libres. " : "")
            + "Ces fichiers se suppriment sans risque : Windows et les programmes les recréent au besoin. L'onglet Dyson d'AstraHub s'en charge.", "Ouvrir Dyson", dyson);
    }

    /// <summary>Volumes dont le système de fichiers est marqué « à vérifier » par Windows (FSCTL_IS_VOLUME_DIRTY).</summary>
    public static (List<string> Dirty, int Checked) DirtyVolumes()
    {
        var dirty = new List<string>();
        int checkedCount = 0;
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                string letter = d.Name.TrimEnd('\\');
                using var h = CreateFileW(@"\\.\" + letter, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h.IsInvalid) continue;
                byte[] flags = new byte[4];
                if (!DeviceIoControl(h, 0x00090078 /*FSCTL_IS_VOLUME_DIRTY*/, null, 0, flags, 4, out _, IntPtr.Zero)) continue;
                checkedCount++;
                if ((BitConverter.ToUInt32(flags, 0) & 1) != 0) dirty.Add(letter);
            }
            catch { }
        }
        return (dirty, checkedCount);
    }

    public static CheckResult FileSystem((List<string> Dirty, int Checked) state)
    {
        const string id = "fsdirty", glyph = "\uEDA2", title = "Système de fichiers";
        if (state.Checked == 0)
            return Admin.IsElevated ? new CheckResult(id, glyph, title, -1, "—", "L'état des volumes n'a pas pu être lu.")
                : new CheckResult(id, glyph, title, -1, "Admin requis", "Windows ne laisse lire l'état des volumes qu'à un programme ouvert en administrateur : relancez AstraHub en administrateur pour ce point.");
        if (state.Dirty.Count == 0) return new CheckResult(id, glyph, title, 0, "Sain", $"Aucun des {state.Checked} volumes n'est marqué « à réparer » par Windows.");
        return new CheckResult(id, glyph, title, 2, string.Join(", ", state.Dirty) + " à réparer",
            $"Windows a trouvé une incohérence sur {string.Join(", ", state.Dirty)} (coupure de courant, arrêt brutal, câble ou disque fatigué) : des fichiers peuvent être abîmés. "
            + "La réparation (chkdsk) se lance au prochain démarrage ; sinon : clic droit sur le lecteur > Propriétés > Outils > Vérifier. Sauvegardez d'abord vos fichiers importants.");
    }

    public static CheckResult DiskOptimization()
    {
        const string id = "defrag", glyph = "\uE8B7", title = "Optimisation planifiée des disques";
        dynamic? service = null;
        try
        {
            service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
            service.Connect();
            dynamic task = service.GetFolder(@"\Microsoft\Windows\Defrag").GetTask("ScheduledDefrag");
            bool enabled = task.Enabled;
            DateTime last = task.LastRunTime;
            string when = last.Year > 2000 ? $" Dernière optimisation : le {Date(last)}." : "";
            if (enabled)
                return new CheckResult(id, glyph, title, 0, "Planifiée", "Windows optimise régulièrement les disques (TRIM pour les SSD, défragmentation pour les disques durs)." + when);
            return new CheckResult(id, glyph, title, 1, "Désactivée", "L'optimisation automatique des disques est coupée : les SSD ne reçoivent plus de TRIM complet et les disques durs se fragmentent." + when
                + " Réactivez-la dans « Optimiser les lecteurs » > Modifier les paramètres > Exécution planifiée.", "Ouvrir l'optimisation des lecteurs", Open("dfrgui.exe", "Optimisation des lecteurs ouverte."));
        }
        catch (Exception e) { Log.Info("Contrôle / optimisation des disques : " + e.Message); return new CheckResult(id, glyph, title, -1, "—", "La tâche d'optimisation de Windows n'a pas pu être lue."); }
        finally { if (service != null) try { Marshal.FinalReleaseComObject(service); } catch { } }
    }

    // ═════════════ Réseau : Internet, proxy, hosts, Wi-Fi ═════════════
    public record NetProbe(bool DnsOk, double DnsMs, bool HttpOk, double HttpMs, string? Error, List<long> Pings, int Lost);

    /// <summary>Test d'accès à Internet, comme le fait Windows : nom résolu, page de test de Microsoft, puis 10 pings vers 1.1.1.1.</summary>
    public static NetProbe ProbeInternet()
    {
        bool dnsOk = false, httpOk = false;
        double dnsMs = 0, httpMs = 0;
        string? error = null;
        var sw = Stopwatch.StartNew();
        try { dnsOk = Dns.GetHostAddresses("www.msftconnecttest.com").Length > 0; } catch (Exception e) { error = e.Message; }
        dnsMs = sw.Elapsed.TotalMilliseconds;
        if (dnsOk)
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                sw.Restart();
                string text = http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt").GetAwaiter().GetResult();
                httpMs = sw.Elapsed.TotalMilliseconds;
                httpOk = text.StartsWith("Microsoft Connect Test", StringComparison.Ordinal);
                if (!httpOk) error = "page de test détournée";
            }
            catch (Exception e) { error = e.Message; }
        }
        var pings = new List<long>();
        int lost = 0;
        try
        {
            using var ping = new Ping();
            for (int i = 0; i < 10; i++)
            {
                var r = ping.Send(IPAddress.Parse("1.1.1.1"), 1000);
                if (r.Status == IPStatus.Success) pings.Add(r.RoundtripTime); else lost++;
            }
        }
        catch { lost = 10; }
        return new NetProbe(dnsOk, dnsMs, httpOk, httpMs, error, pings, lost);
    }

    public static CheckResult Internet(NetProbe p)
    {
        const string id = "internet", glyph = "\uE774", title = "Accès à Internet";
        if (!p.DnsOk)
            return new CheckResult(id, glyph, title, 2, "Pas de DNS", "Les noms de sites ne se traduisent plus en adresses (DNS) : rien ne s'ouvre. Redémarrez la box ; "
                + "si cela continue, choisissez un autre serveur DNS dans Paramètres > Réseau et Internet > Ethernet ou Wi-Fi > Attribution du serveur DNS.", "Ouvrir les réglages réseau", Open("ms-settings:network", "Réglages réseau ouverts."));
        if (!p.HttpOk)
            return new CheckResult(id, glyph, title, 2, "Hors ligne", "La page de test de Microsoft (celle que Windows utilise pour afficher « Connecté ») ne répond pas correctement"
                + (p.Error != null ? $" ({p.Error})" : "") + " : connexion coupée, portail d'hôtel ou de gare à valider, proxy ou pare-feu qui bloque.");
        var lines = new List<string> { $"DNS : {(p.DnsMs < 1 ? "moins de 1" : p.DnsMs.ToString("0"))} ms · page de test de Microsoft : {p.HttpMs:0} ms." };
        int level = p.DnsMs > 300 ? 1 : 0;
        string value = "Connecté";
        if (p.Pings.Count > 0)
        {
            double avg = p.Pings.Average();
            double jitter = p.Pings.Count > 1 ? p.Pings.Zip(p.Pings.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
            lines.Add($"10 pings vers 1.1.1.1 : moyenne {avg:0} ms, pire {p.Pings.Max()} ms, variation {jitter:0} ms, {Plural(p.Lost, "perdu", "perdus")}.");
            value = $"{avg:0} ms";
            if (p.Lost >= 2 || jitter > 20) level = Math.Max(level, 1);
            if (avg > 80) level = Math.Max(level, 1);
        }
        else lines.Add("Les pings vers Internet sont bloqués sur ce réseau : la latence n'a pas pu être mesurée.");
        if (level == 0) return new CheckResult(id, glyph, title, 0, value, string.Join("\n", lines) + "\nInternet répond vite et sans pertes.");
        return new CheckResult(id, glyph, title, 1, value, string.Join("\n", lines) + "\n"
            + (p.DnsMs > 300 ? "Le DNS est lent : chaque nouveau site met du temps à s'ouvrir ; un autre serveur DNS (celui de la box, 1.1.1.1 ou 9.9.9.9) peut aider. " : "")
            + "Pertes, latence élevée ou variable : un téléchargement en cours sur le réseau, le Wi-Fi, ou la connexion elle-même. Testez au câble, puis redémarrez la box.");
    }

    public static CheckResult Proxy()
    {
        const string id = "proxy", glyph = "\uE774", title = "Proxy de Windows";
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        bool on = RegInt("HKCU", key, "ProxyEnable") == 1;
        string server = Reg("HKCU", key, "ProxyServer") as string ?? "";
        string script = Reg("HKCU", key, "AutoConfigURL") as string ?? "";
        if (!on && script.Length == 0)
            return Undoable(new CheckResult(id, glyph, title, 0, "Aucun", "Les programmes vont directement sur Internet, sans passer par un proxy."), id);
        var values = new List<RegValue>();
        if (on) values.Add(new RegValue("HKCU", key, "ProxyEnable", 0));
        if (script.Length > 0) values.Add(new RegValue("HKCU", key, "AutoConfigURL", RegDelete.Value));
        string what = string.Join(" et ", new[] { on ? $"le proxy « {server} »" : "", script.Length > 0 ? $"le script « {script} »" : "" }.Where(s => s.Length > 0));
        return Undoable(new CheckResult(id, glyph, title, 1, on ? "Proxy actif" : "Script de proxy",
            $"Le trafic Internet passe par {what}. Voulu en entreprise ou avec certains outils, c'est aussi ce que posent les logiciels publicitaires pour espionner "
            + "ou ralentir la navigation. Si vous ne l'avez pas mis, retirez-le (les programmes déjà ouverts le prennent en compte à leur prochain lancement).",
            "Couper le proxy", RegFix(id, values, "Proxy coupé ; « Annuler la correction » le remet.")), id);
    }

    private const string HostsBegin = "# >>> AstraHub AdBlock DEBUT", HostsEnd = "# <<< AstraHub AdBlock FIN";
    private static readonly Regex Important = new(@"(^|\.)(microsoft\.com|windowsupdate\.com|windows\.com|live\.com|msftconnecttest\.com|xboxlive\.com|xbox\.com|"
        + @"steampowered\.com|steamcommunity\.com|steamstatic\.com|steamcontent\.com|epicgames\.com|unrealengine\.com|riotgames\.com|leagueoflegends\.com|ea\.com|origin\.com|"
        + @"battle\.net|blizzard\.com|ubisoft\.com|ubi\.com|rockstargames\.com|nvidia\.com|amd\.com|google\.com|googleapis\.com|discord\.com|discord\.gg|playstation\.com|"
        + @"nintendo\.net|minecraft\.net|mojang\.com|battleye\.com|easyanticheat\.net|github\.com)$", RegexOptions.IgnoreCase);

    public static CheckResult Hosts(string? text)
    {
        const string id = "hosts", glyph = "\uE943", title = "Fichier hosts";
        if (text == null) return new CheckResult(id, glyph, title, -1, "—", "Le fichier hosts n'a pas pu être lu.");
        var entries = new List<(string Ip, string Host)>();
        int astra = 0;
        bool inside = false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith(HostsBegin, StringComparison.Ordinal)) { inside = true; continue; }
            if (line.StartsWith(HostsEnd, StringComparison.Ordinal)) { inside = false; continue; }
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            foreach (var host in parts.Skip(1))
            {
                if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Equals("localhost.localdomain", StringComparison.OrdinalIgnoreCase)) continue;
                if (inside) astra++; else entries.Add((parts[0], host));
            }
        }
        string mine = astra > 0 ? $" Le bloc anti-pub d'AstraHub ({Plural(astra, "hôte", "hôtes")}) n'est pas compté." : "";
        var bad = entries.Where(e => Important.IsMatch(e.Host.TrimEnd('.'))).ToList();
        if (bad.Count > 0)
            return new CheckResult(id, glyph, title, 1, Plural(bad.Count, "site important détourné", "sites importants détournés"),
                "Ces adresses sont redirigées par le fichier hosts : " + Join(bad.Select(e => $"{e.Host} → {e.Ip}"), 8) + ".\n"
                + "Mises à jour, connexion aux jeux ou activation peuvent échouer. C'est souvent le fait d'un logiciel piraté, d'un « bloqueur de télémétrie » ou d'un logiciel malveillant. "
                + "Pour les retirer : Bloc-notes ouvert en administrateur > C:\\Windows\\System32\\drivers\\etc\\hosts, supprimez ces lignes et enregistrez." + mine);
        if (entries.Count == 0) return new CheckResult(id, glyph, title, 0, "D'origine", "Le fichier hosts ne redirige aucun site." + mine);
        return new CheckResult(id, glyph, title, 0, Plural(entries.Count, "entrée ajoutée", "entrées ajoutées"),
            "Entrées ajoutées : " + Join(entries.Select(e => e.Host), 6) + ". Aucun site indispensable n'est détourné." + mine);
    }

    // Wi-Fi (wlanapi) : qualité du signal de la connexion en cours.
    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(int clientVersion, IntPtr reserved, out int negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr valueType);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);

    public record WifiLink(string Ssid, int Quality, int Channel, int Phy, uint RxKbps);

    public static WifiLink? Wifi()
    {
        if (WlanOpenHandle(2, IntPtr.Zero, out _, out IntPtr h) != 0) return null;
        try
        {
            if (WlanEnumInterfaces(h, IntPtr.Zero, out IntPtr list) != 0) return null;
            try
            {
                int count = Marshal.ReadInt32(list);
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = list + 8 + i * 532;
                    var guid = Marshal.PtrToStructure<Guid>(item);
                    if (Marshal.ReadInt32(item + 528) != 1) continue;   // wlan_interface_state_connected
                    if (WlanQueryInterface(h, ref guid, 7 /*current_connection*/, IntPtr.Zero, out _, out IntPtr c, IntPtr.Zero) != 0) continue;
                    try
                    {
                        int len = Math.Clamp(Marshal.ReadInt32(c + 520), 0, 32);
                        byte[] ssid = new byte[len];
                        Marshal.Copy(c + 524, ssid, 0, len);
                        int phy = Marshal.ReadInt32(c + 568), quality = Marshal.ReadInt32(c + 576);
                        uint rx = (uint)Marshal.ReadInt32(c + 580);
                        int channel = 0;
                        if (WlanQueryInterface(h, ref guid, 8 /*channel_number*/, IntPtr.Zero, out _, out IntPtr ch, IntPtr.Zero) == 0)
                        {
                            channel = Marshal.ReadInt32(ch);
                            WlanFreeMemory(ch);
                        }
                        return new WifiLink(System.Text.Encoding.UTF8.GetString(ssid), quality, channel, phy, rx);
                    }
                    finally { WlanFreeMemory(c); }
                }
            }
            finally { WlanFreeMemory(list); }
        }
        finally { WlanCloseHandle(h, IntPtr.Zero); }
        return null;
    }

    public static CheckResult WifiSignal(WifiLink? w)
    {
        const string id = "wifi", glyph = "\uE701", title = "Signal Wi-Fi";
        if (w == null) return new CheckResult(id, glyph, title, -1, "—", "La connexion Wi-Fi n'a pas pu être lue.");
        string norm = w.Phy switch { 7 => "Wi-Fi 4", 8 => "Wi-Fi 5", 10 => "Wi-Fi 6", 11 => "Wi-Fi 7", _ => "Wi-Fi" };
        string band = w.Channel > 14 ? "5 GHz" : w.Channel > 0 && w.Phy < 10 ? "2,4 GHz" : "";
        string text = $"« {w.Ssid} » : signal {w.Quality} %, {norm}{(band.Length > 0 ? $" en {band}" : "")}{(w.Channel > 0 ? $" (canal {w.Channel})" : "")}, {w.RxKbps / 1000} Mb/s.";
        string advice = " Le Wi-Fi ajoute toujours un peu de latence et des pertes ; pour jouer en ligne, un câble Ethernet (ou un boîtier CPL) reste le plus stable.";
        if (w.Quality >= 60 && band != "2,4 GHz") return new CheckResult(id, glyph, title, 0, $"{w.Quality} %", text + " Le signal est bon." + advice);
        if (w.Quality >= 60) return new CheckResult(id, glyph, title, 1, "2,4 GHz", text + " La bande 2,4 GHz est lente et encombrée par les voisins : connectez-vous au réseau 5 GHz de la box s'il existe." + advice);
        return new CheckResult(id, glyph, title, w.Quality < 40 ? 2 : 1, $"{w.Quality} %", text + " Signal faible : rapprochez le PC de la box ou ajoutez un répéteur." + advice);
    }

    // ═════════════ Windows : activation, mises à jour, services, heure, son, démarrage ═════════════
    [DllImport("slwga.dll")] private static extern int SLIsGenuineLocal(ref Guid appId, out int state, IntPtr ui);

    public static CheckResult Activation()
    {
        const string id = "activation", glyph = "\uE8D7", title = "Activation de Windows";
        var app = new Guid("55c92734-d682-4d71-983e-d6ec3f16059f");
        if (SLIsGenuineLocal(ref app, out int state, IntPtr.Zero) != 0) return new CheckResult(id, glyph, title, -1, "—", "L'état de la licence n'a pas pu être lu.");
        var fix = Open("ms-settings:activation", "Page d'activation ouverte.");
        return state switch
        {
            0 => new CheckResult(id, glyph, title, 0, "Activé", "Windows est activé avec une licence valide."),
            2 => new CheckResult(id, glyph, title, 2, "Licence modifiée", "La licence de Windows a été trafiquée (activateur non officiel) : ces outils modifient des fichiers système et sont souvent porteurs de logiciels malveillants.", "Ouvrir l'activation", fix),
            _ => new CheckResult(id, glyph, title, 1, "Non activé", "Windows n'est pas activé : filigrane à l'écran et personnalisation bloquée. Une clé achetée ou la licence numérique liée à la carte mère s'entrent dans Paramètres > Système > Activation.", "Ouvrir l'activation", fix),
        };
    }

    public record UpdateEntry(DateTime Date, int Result, int HResult, string Title);

    /// <summary>Historique local de Windows Update (installations), sans rien rechercher sur Internet.</summary>
    public static List<UpdateEntry> UpdateHistory(int max = 400)
    {
        var list = new List<UpdateEntry>();
        dynamic? session = null;
        try
        {
            session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")!)!;
            dynamic searcher = session.CreateUpdateSearcher();
            int total = searcher.GetTotalHistoryCount();
            if (total <= 0) return list;
            dynamic history = searcher.QueryHistory(0, Math.Min(total, max));
            int count = history.Count;
            for (int i = 0; i < count; i++)
            {
                dynamic e = history.Item(i);
                if ((int)e.Operation != 1) continue;   // 1 = installation
                DateTime date = e.Date;
                list.Add(new UpdateEntry(DateTime.SpecifyKind(date, DateTimeKind.Utc).ToLocalTime(), (int)e.ResultCode, (int)e.HResult, (string)(e.Title ?? "")));
            }
        }
        catch (Exception e) { Log.Info("Contrôle / historique Windows Update : " + e.Message); }
        finally { if (session != null) try { Marshal.FinalReleaseComObject(session); } catch { } }
        return list;
    }

    /// <summary>Mise à jour mensuelle de Windows : « 2026-12 … (KB5135566) (26300.10248) » (numéro de build entre parenthèses).</summary>
    private static readonly Regex WindowsQuality = new(@"\(KB\d+\)\s*\(\d{5}\.\d+\)", RegexOptions.IgnoreCase);
    private static readonly Regex Kb = new(@"KB\d+", RegexOptions.IgnoreCase);

    public static CheckResult WindowsUpdates(List<UpdateEntry> history, DateTime now, DateTime? pausedUntil)
    {
        const string id = "updates", glyph = "\uE895", title = "Mises à jour de Windows";
        var fix = Open("ms-settings:windowsupdate", "Windows Update ouvert.");
        if (history.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "L'historique de Windows Update n'a pas pu être lu.", "Ouvrir Windows Update", fix);
        var windows = history.Where(h => WindowsQuality.IsMatch(h.Title)).ToList();
        var ok = windows.Where(h => h.Result is 2 or 3).MaxBy(h => h.Date)
            ?? history.Where(h => h.Result is 2 or 3 && !h.Title.Contains("2267602") && Kb.IsMatch(h.Title) && !h.Title.Contains(".NET")).MaxBy(h => h.Date);
        var lines = new List<string>();
        int level = 0;
        string value;
        if (ok == null) { level = 1; value = "Aucune trouvée"; lines.Add("Aucune mise à jour de Windows réussie dans l'historique récent."); }
        else
        {
            int days = (int)(now.Date - ok.Date.Date).TotalDays;
            value = days <= 0 ? "Aujourd'hui" : $"Il y a {days} j";
            lines.Add($"Dernière mise à jour de Windows installée le {Date(ok.Date)} : {ok.Title}.");
            if (days > 90) level = 2; else if (days > 45) level = 1;
            if (days > 45) lines.Add("Windows ne s'est pas mis à jour depuis longtemps : correctifs de sécurité et de pilotes manquants.");
        }
        // Échecs des 30 derniers jours qui n'ont pas réussi depuis.
        var failed = history.Where(h => h.Result is 4 or 5 && h.Date > now.AddDays(-30) && Kb.IsMatch(h.Title) && !h.Title.Contains("2267602")).GroupBy(h => Kb.Match(h.Title) is { Success: true } m ? m.Value.ToUpperInvariant() : h.Title)
            .Where(g => !history.Any(h => h.Result is 2 or 3 && h.Date > g.Max(x => x.Date) && (Kb.Match(h.Title) is { Success: true } m2 ? m2.Value.ToUpperInvariant() : h.Title) == g.Key))
            .ToList();
        if (failed.Count > 0)
        {
            level = Math.Max(level, 1);
            lines.Add("Échouent sans avoir réussi depuis : " + string.Join(" ; ", failed.Take(4).Select(g => $"{g.First().Title} ({g.Count()} fois, code 0x{g.First().HResult:X8})")) + ".");
            lines.Add("Si une mise à jour échoue en boucle : redémarrez, puis Paramètres > Système > Résolution des problèmes > Autres utilitaires > Windows Update.");
        }
        var pending = history.Where(h => h.Result == 1 && h.Date > now.AddDays(-7)).Select(h => h.Title).Distinct().ToList();
        if (pending.Count > 0) lines.Add("En cours (se termine au redémarrage) : " + string.Join(" ; ", pending.Take(3)) + ".");
        if (pausedUntil is DateTime p && p > now) lines.Add($"Les mises à jour sont en pause jusqu'au {Date(p)}.");
        if (level == 0) lines.Add("Windows est à jour.");
        return new CheckResult(id, glyph, title, level, value, string.Join("\n", lines), level > 0 ? "Ouvrir Windows Update" : null, level > 0 ? fix : null);
    }

    public static DateTime? UpdatesPausedUntil() =>
        Reg("HKLM", @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", "PauseUpdatesExpiryTime") is string s && DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;

    private record Essential(string Name, int Default, int Level, string What);
    private static readonly Essential[] EssentialServices =
    {
        new("wuauserv", 3, 2, "Windows Update"), new("UsoSvc", 2, 2, "orchestrateur des mises à jour"), new("BITS", 3, 2, "transfert en arrière-plan (mises à jour, Store)"),
        new("WaaSMedicSvc", 3, 1, "réparation de Windows Update"), new("CryptSvc", 2, 2, "services de chiffrement (signatures, mises à jour)"),
        new("TrustedInstaller", 3, 2, "installation des modules Windows"), new("msiserver", 3, 2, "Windows Installer (installations .msi)"),
        new("Audiosrv", 2, 2, "son de Windows"), new("AudioEndpointBuilder", 2, 2, "périphériques audio"),
        new("Dhcp", 2, 2, "adresse réseau automatique (DHCP)"), new("Dnscache", 2, 2, "client DNS"), new("NlaSvc", 2, 1, "détection du réseau et d'Internet"),
        new("EventLog", 2, 2, "journaux de Windows"), new("Schedule", 2, 2, "planificateur de tâches"), new("Winmgmt", 2, 2, "WMI (informations système)"),
        new("AppXSvc", 3, 2, "applications du Microsoft Store"), new("ClipSVC", 3, 2, "licences du Microsoft Store"), new("InstallService", 3, 1, "installations du Microsoft Store"),
        new("DoSvc", 2, 1, "téléchargements du Store et des mises à jour"), new("W32Time", 3, 1, "synchronisation de l'heure"), new("WSearch", 2, 1, "recherche de Windows"),
        new("Spooler", 2, 1, "impression"), new("XblAuthManager", 3, 1, "connexion Xbox (Game Pass, jeux Microsoft)"), new("XblGameSave", 3, 1, "sauvegardes Xbox en ligne"),
        new("XboxGipSvc", 3, 1, "accessoires Xbox (manettes)"), new("XboxNetApiSvc", 3, 1, "réseau Xbox (multijoueur, chat)"), new("GamingServices", 2, 1, "Gaming Services (Game Pass)"),
        new("WlanSvc", 2, 2, "Wi-Fi"),
    };

    public static CheckResult Services(bool hasWifi)
    {
        const string id = "services", glyph = "\uE713", title = "Services indispensables de Windows";
        var off = new List<Essential>();
        int seen = 0;
        foreach (var s in EssentialServices)
        {
            if (s.Name == "WlanSvc" && !hasWifi) continue;
            string key = $@"SYSTEM\CurrentControlSet\Services\{s.Name}";
            if (RegInt("HKLM", key, "Start") is not int start) continue;   // absent de ce PC
            seen++;
            if (start == 4) off.Add(s);
        }
        string sysMain = RegInt("HKLM", @"SYSTEM\CurrentControlSet\Services\SysMain", "Start") == 4
            ? " SysMain (préchargement) est coupé : sans effet notable avec un SSD, ce n'est pas un problème." : "";
        if (seen == 0) return new CheckResult(id, glyph, title, -1, "—", "La configuration des services n'a pas pu être lue.");
        if (off.Count == 0)
            return Undoable(new CheckResult(id, glyph, title, 0, "Aucun coupé", $"Les {seen} services indispensables (mises à jour, son, réseau, Microsoft Store, Xbox…) ne sont pas désactivés." + sysMain), id, admin: true);
        var values = off.Select(s => new RegValue("HKLM", $@"SYSTEM\CurrentControlSet\Services\{s.Name}", "Start", s.Default)).ToList();
        return Undoable(new CheckResult(id, glyph, title, off.Max(s => s.Level), Plural(off.Count, "coupé", "coupés"),
            "Désactivés (souvent par un outil d'« optimisation ») : " + string.Join(" ; ", off.Select(s => $"{s.Name}, {s.What}")) + ".\n"
            + "Couper ces services ne rend pas le PC plus rapide de façon mesurable, mais casse les mises à jour, le son, le réseau ou le Store selon le cas. "
            + "La correction remet leur démarrage d'origine (redémarrage du PC conseillé)." + sysMain,
            "Remettre ces services", RegFix(id, values, "Démarrage d'origine remis ; redémarrez le PC pour qu'ils repartent.", admin: true)), id, admin: true);
    }

    /// <summary>Écart (secondes) entre l'horloge du PC et le serveur de temps de Microsoft (SNTP).</summary>
    public static double? ClockOffset(string server = "time.windows.com")
    {
        try
        {
            using var udp = new UdpClient();
            udp.Client.ReceiveTimeout = 2000;
            udp.Connect(server, 123);
            byte[] request = new byte[48];
            request[0] = 0x1B;   // client, version 3
            var t0 = DateTime.UtcNow;
            udp.Send(request, request.Length);
            IPEndPoint? from = null;
            byte[] reply = udp.Receive(ref from);
            var t1 = DateTime.UtcNow;
            if (reply.Length < 48) return null;
            ulong seconds = (ulong)reply[40] << 24 | (ulong)reply[41] << 16 | (ulong)reply[42] << 8 | reply[43];
            ulong fraction = (ulong)reply[44] << 24 | (ulong)reply[45] << 16 | (ulong)reply[46] << 8 | reply[47];
            if (seconds == 0) return null;
            var serverTime = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds + fraction / 4294967296.0);
            return (serverTime - (t0 + (t1 - t0) / 2)).TotalSeconds;
        }
        catch { return null; }
    }

    public static CheckResult Clock(double? offset)
    {
        const string id = "clock", glyph = "\uE823", title = "Heure de Windows";
        var fix = Open("ms-settings:dateandtime", "Réglages de l'heure ouverts : « Synchroniser maintenant ».");
        string zone = TimeZoneInfo.Local.DisplayName;
        if (offset is not double o) return new CheckResult(id, glyph, title, -1, "—", $"Le serveur de temps de Microsoft n'a pas répondu (réseau ou pare-feu). Fuseau : {zone}.");
        double a = Math.Abs(o);
        string gap = a < 1 ? "moins d'une seconde" : a < 120 ? $"{a:0} s" : a < 7200 ? $"{a / 60:0} min" : $"{a / 3600:0.#} h";
        string text = $"L'horloge du PC {(o > 0 ? "retarde" : "avance")} de {gap} sur le serveur de temps de Microsoft. Fuseau : {zone}.";
        if (a < 5) return new CheckResult(id, glyph, title, 0, "À l'heure", $"L'horloge du PC est à l'heure (écart : {gap}). Fuseau : {zone}.");
        return new CheckResult(id, glyph, title, a >= 60 ? 2 : 1, gap, text + " Une horloge fausse fait échouer les connexions sécurisées (sites, Steam, "
            + "anti-triches, Windows Update). Paramètres > Heure et langue > Date et heure : activez « Régler l'heure automatiquement » puis « Synchroniser maintenant ».", "Régler l'heure", fix);
    }

    public static CheckResult Sound()
    {
        const string id = "sound", glyph = "\uE767", title = "Son";
        var outputs = Audio.Outputs();
        if (outputs.Count == 0)
            return new CheckResult(id, glyph, title, 2, "Aucune sortie", "Aucune sortie audio active : branchez un casque ou des enceintes, ou réactivez la sortie dans Paramètres > Système > Son. "
                + "Si rien n'apparaît, réinstallez le pilote audio (carte mère ou carte graphique pour le son par HDMI).", "Ouvrir les réglages du son", Open("ms-settings:sound", "Réglages du son ouverts."));
        var def = outputs.FirstOrDefault(o => o.IsDefault) ?? outputs[0];
        var vol = Audio.GetVolume();
        string list = outputs.Count > 1 ? $" {outputs.Count} sorties actives : {string.Join(", ", outputs.Select(o => o.Name))}." : "";
        if (vol is { } v && (v.Muted || v.Volume == 0))
            return new CheckResult(id, glyph, title, 1, "Son coupé", $"La sortie par défaut, {def.Name}, est {(v.Muted ? "en sourdine" : "à 0 %")}.{list}", "Remettre le son", () =>
            {
                bool done = Audio.SetMute(false);
                if (v.Volume == 0) done &= Audio.SetVolume(30);
                return done ? "Son remis." : "Windows a refusé le changement.";
            });
        return new CheckResult(id, glyph, title, 0, vol is { } v2 ? $"{v2.Volume} %" : "En ordre", $"Sortie par défaut : {def.Name}{(vol is { } v3 ? $", volume {v3.Volume} %" : "")}.{list}");
    }

    /// <summary>Durées des derniers démarrages (journal Diagnostics-Performance, lisible en administrateur) et programmes qui le ralentissent.</summary>
    public static (List<(DateTime Time, int TotalMs, int MainMs)> Boots, List<string> Slow)? BootTimes()
    {
        var boots = LastEvents("Microsoft-Windows-Diagnostics-Performance/Operational", "*[System[(EventID=100)]]", 8);
        if (boots == null) return null;
        var list = new List<(DateTime, int, int)>();
        foreach (var b in boots)
            if (int.TryParse(b.Data.GetValueOrDefault("BootTime"), out int total) && total > 0)
                list.Add((b.Time, total, int.TryParse(b.Data.GetValueOrDefault("MainPathBootTime"), out int main) ? main : 0));
        var slow = new List<string>();
        var culprits = LastEvents("Microsoft-Windows-Diagnostics-Performance/Operational",
            $"*[System[(EventID>=101 and EventID<=110) and TimeCreated[timediff(@SystemTime) <= {30L * 24 * 3600 * 1000}]]]", 200) ?? new();
        foreach (var c in culprits)
        {
            string name = c.Data.GetValueOrDefault("FriendlyName") is { Length: > 0 } f ? f : c.Data.GetValueOrDefault("Name") ?? "";
            if (name.Length > 0) slow.Add(name);
        }
        return (list, slow);
    }

    public static CheckResult BootDuration((List<(DateTime Time, int TotalMs, int MainMs)> Boots, List<string> Slow)? data)
    {
        const string id = "boot", glyph = "\uE7E8", title = "Durée du démarrage";
        if (data == null) return new CheckResult(id, glyph, title, -1, "Admin requis", "Windows ne laisse lire la durée des démarrages qu'à un programme ouvert en administrateur : relancez AstraHub en administrateur pour ce point.");
        var boots = data.Value.Boots;
        if (boots.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas encore mesuré de démarrage.");
        var recent = boots.Take(5).Select(b => b.TotalMs).OrderBy(x => x).ToList();
        int median = recent[recent.Count / 2];
        var mains = boots.Take(5).Select(b => b.MainMs).Where(x => x > 0).OrderBy(x => x).ToList();
        string main = mains.Count > 0 ? $" (bureau affiché après {mains[mains.Count / 2] / 1000.0:0} s)" : "";
        var slow = data.Value.Slow.GroupBy(s => s, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(5).Select(g => $"{g.Key} ({g.Count()} fois)").ToList();
        string text = $"Démarrage complet en {median / 1000.0:0} s en général{main}, sur les {recent.Count} derniers démarrages.";
        string culprits = slow.Count > 0 ? "\nWindows signale comme ralentissant le démarrage : " + string.Join(", ", slow) + "." : "";
        int level = median > 240_000 ? 2 : median > 120_000 ? 1 : 0;
        if (level == 0) return new CheckResult(id, glyph, title, 0, $"{median / 1000.0:0} s", text + culprits);
        return new CheckResult(id, glyph, title, level, $"{median / 1000.0:0} s", text + culprits
            + "\nC'est long : trop de programmes au démarrage, un disque dur à la place d'un SSD, ou un pilote qui attend. Allégez les programmes au démarrage (plus haut).");
    }

    // ═════════════ Sauvegarde et réparation ═════════════
    public static DateTime? LastRestorePoint() =>
        LastEvents("Application", "*[System[Provider[@Name='System Restore' or @Name='Microsoft-Windows-SystemRestore'] and (EventID=8194)]]", 1)?.FirstOrDefault()?.Time;

    public static CheckResult RestorePoints(DateTime? last, DateTime now)
    {
        const string id = "restore", glyph = "\uE7A7", title = "Points de restauration";
        var fix = Open("SystemPropertiesProtection.exe", "Protection du système ouverte : sélectionnez C: > Configurer > Activer.");
        bool policy = RegInt("HKLM", @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", "DisableSR") == 1;
        const string what = "Un point de restauration permet de revenir en arrière après un pilote ou une mise à jour qui pose problème, sans toucher à vos fichiers.";
        if (policy) return new CheckResult(id, glyph, title, 1, "Bloqués", what + " La restauration du système est coupée par une stratégie (voir « Blocages imposés par le registre »).");
        if (last is DateTime d && (now - d).TotalDays <= 60)
            return new CheckResult(id, glyph, title, 0, d.Date == now.Date ? "Aujourd'hui" : $"Le {d:dd/MM}", what + $" Le dernier a été créé le {Date(d)} : la protection est active.");
        return new CheckResult(id, glyph, title, 1, last == null ? "Aucun trouvé" : "Ancien",
            what + (last is DateTime d2 ? $" Le dernier date du {Date(d2)}." : " Aucun point de restauration n'a été trouvé.")
            + " Windows en crée avant chaque mise à jour quand la protection du disque C: est activée : vérifiez-la.", "Ouvrir la protection du système", fix);
    }

    public record InstalledProgram(string Name, string Uninstall, string Hive, string Key, string Publisher);

    /// <summary>Programmes installés (Applications de Windows), 64 et 32 bits, ordinateur et utilisateur.</summary>
    public static List<InstalledProgram> InstalledPrograms()
    {
        var list = new List<InstalledProgram>();
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Registry64) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (key == null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    try
                    {
                        using var k = key.OpenSubKey(sub);
                        if (k?.GetValue("DisplayName") is not string name || name.Length == 0) continue;
                        if (k.GetValue("SystemComponent") is int sc && sc == 1) continue;
                        list.Add(new InstalledProgram(name, k.GetValue("UninstallString") as string ?? "", hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU",
                            sub, k.GetValue("Publisher") as string ?? ""));
                    }
                    catch { }
                }
            }
            catch { }
        }
        return list;
    }

    private static readonly Regex BackupApps = new(@"macrium|acronis|veeam|easeus todo|aomei backupper|paragon backup|google drive|dropbox|icloud|megasync|mega desktop|pcloud|"
        + @"syncthing|backblaze|carbonite|idrive|duplicati|cobian|synology drive|nextcloud|tresorit|sync\.com|kdrive", RegexOptions.IgnoreCase);

    public static CheckResult Backup(List<InstalledProgram> programs)
    {
        const string id = "backup", glyph = "\uE753", title = "Sauvegarde de vos fichiers";
        var found = new List<string>();
        string oneDrive = Environment.GetEnvironmentVariable("OneDrive") ?? "";
        if (oneDrive.Length > 0)
        {
            var synced = new[] { ("Documents", Environment.SpecialFolder.MyDocuments), ("Bureau", Environment.SpecialFolder.Desktop), ("Images", Environment.SpecialFolder.MyPictures) }
                .Where(f => Environment.GetFolderPath(f.Item2).StartsWith(oneDrive, StringComparison.OrdinalIgnoreCase)).Select(f => f.Item1).ToList();
            if (synced.Count > 0) found.Add($"OneDrive ({string.Join(", ", synced)})");
        }
        string fh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\FileHistory\Configuration\Config1.xml");
        if (File.Exists(fh)) found.Add("Historique des fichiers");
        found.AddRange(programs.Where(p => BackupApps.IsMatch(p.Name)).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(4));
        if (found.Count > 0) return new CheckResult(id, glyph, title, 0, found[0].Split(' ')[0], "Sauvegarde trouvée : " + string.Join(", ", found) + ".");
        return new CheckResult(id, glyph, title, 1, "Aucune trouvée",
            "Aucune sauvegarde de vos fichiers n'a été trouvée (OneDrive, Historique des fichiers ou logiciel connu). Un SSD peut lâcher sans prévenir : photos, documents "
            + "et sauvegardes de jeux hors cloud seraient perdus. Une copie sur un disque externe ou dans un cloud suffit. AstraHub ne reconnaît pas tous les logiciels : "
            + "si vous en utilisez un autre, ignorez ce point.", "Ouvrir la sauvegarde de Windows", Open("ms-settings:backup", "Sauvegarde de Windows ouverte."));
    }

    public static CheckResult Recovery()
    {
        const string id = "winre", glyph = "\uE90F", title = "Environnement de récupération";
        string file = Path.Combine(Environment.SystemDirectory, "Recovery", "ReAgent.xml");
        string xml;
        try { xml = File.ReadAllText(file); }
        catch { return new CheckResult(id, glyph, title, -1, "—", "L'état de l'environnement de récupération n'a pas pu être lu."); }
        var m = Regex.Match(xml, @"<InstallState\s+state=""(\d)""");
        const string what = "C'est lui qui répare un Windows qui ne démarre plus (réparation du démarrage, restauration, désinstallation d'une mise à jour, réinitialisation).";
        if (!m.Success) return new CheckResult(id, glyph, title, -1, "—", what + " Son état n'est pas indiqué.");
        if (m.Groups[1].Value == "1") return new CheckResult(id, glyph, title, 0, "Activé", what + " Il est en place.");
        return new CheckResult(id, glyph, title, 1, "Désactivé", what + " Il est désactivé : en cas de panne, il faudrait une clé USB d'installation. "
            + "Pour le réactiver : clic droit sur Démarrer > Terminal (administrateur), tapez « reagentc /enable ».");
    }

    // ═════════════ Registre : blocages, PATH, restes de désinstallation ═════════════
    private record Block(string Hive, string Key, string Name, Func<object?, bool> Bad, string Text, int Level);

    private static readonly Block[] Blocks =
    {
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate", v => v is int i && i == 1, "mises à jour automatiques de Windows coupées", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DisableWindowsUpdateAccess", v => v is int i && i == 1, "accès à Windows Update bloqué", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "SetDisableUXWUAccess", v => v is int i && i == 1, "page Windows Update verrouillée", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DoNotConnectToWindowsUpdateInternetLocations", v => v is int i && i == 1, "serveurs de Windows Update interdits", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "UseWUServer", v => v is int i && i == 1, "mises à jour détournées vers un serveur d'entreprise (WSUS)", 1),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "TargetReleaseVersion", v => v is int i && i == 1, "Windows bloqué sur une version", 1),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware", v => v is int i && i == 1, "Microsoft Defender coupé", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring", v => v is int i && i == 1, "protection en temps réel de Defender coupée", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\WindowsStore", "RemoveWindowsStore", v => v is int i && i == 1, "Microsoft Store bloqué (Game Pass, applications)", 1),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\WindowsStore", "DisableStoreApps", v => v is int i && i == 1, "applications du Store bloquées", 1),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", "DisableSR", v => v is int i && i == 1, "restauration du système coupée", 1),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", v => v is int i && i == 0, "SmartScreen coupé (filtre des programmes dangereux)", 1),
        new("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableTaskMgr", v => v is int i && i == 1, "Gestionnaire des tâches bloqué", 2),
        new("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "DisableTaskMgr", v => v is int i && i == 1, "Gestionnaire des tâches bloqué pour tous", 2),
        new("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "DisableRegistryTools", v => v is int i && i >= 1, "Éditeur du Registre bloqué", 2),
        new("HKCU", @"Software\Policies\Microsoft\Windows\System", "DisableCMD", v => v is int i && i >= 1, "invite de commandes bloquée", 1),
        new("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoControlPanel", v => v is int i && i == 1, "Panneau de configuration et Paramètres bloqués", 1),
    };

    public static CheckResult Policies()
    {
        const string id = "policies", glyph = "\uE72E", title = "Blocages imposés par le registre";
        var bad = Blocks.Where(b => b.Bad(Reg(b.Hive, b.Key, b.Name))).ToList();
        bool admin = bad.Any(b => b.Hive == "HKLM");
        if (bad.Count == 0)
            return Undoable(new CheckResult(id, glyph, title, 0, "Aucun", $"Aucune des {Blocks.Length} stratégies qui bloquent Windows Update, Defender, le Store ou les outils de Windows n'est posée."), id, admin: true);
        string version = Reg("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "TargetReleaseVersionInfo") as string ?? "";
        var lines = bad.Select(b => $"• {b.Text}{(b.Name == "TargetReleaseVersion" && version.Length > 0 ? $" ({version})" : "")} ({b.Hive}\\…\\{b.Name})");
        var values = bad.Select(b => new RegValue(b.Hive, b.Key, b.Name, RegDelete.Value)).ToList();
        return Undoable(new CheckResult(id, glyph, title, bad.Max(b => b.Level), Plural(bad.Count, "blocage", "blocages"),
            string.Join("\n", lines) + "\nCes stratégies sont posées par des outils de « débloatage », des logiciels malveillants (Gestionnaire des tâches ou Registre bloqués) "
            + "ou l'administrateur d'un PC d'entreprise. Sur un PC personnel, les retirer rend à Windows son fonctionnement normal (redémarrage conseillé).",
            "Retirer ces blocages", RegFix(id, values, "Blocages retirés ; redémarrez le PC. « Annuler la correction » les remet.", admin)), id, admin);
    }

    public static CheckResult EnvPath()
    {
        const string id = "path", glyph = "\uE943", title = "Variable PATH";
        string sys = Reg("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "Path") as string ?? "";
        string user = Reg("HKCU", "Environment", "Path") as string ?? "";
        var entries = (sys + ";" + user).Split(';').Select(e => e.Trim()).Where(e => e.Length > 0).ToList();
        if (entries.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "La variable PATH n'a pas pu être lue.");
        var expanded = entries.Select(e => (Raw: e, Full: Environment.ExpandEnvironmentVariables(e).Trim('"').TrimEnd('\\'))).ToList();
        var missing = expanded.Where(e => !e.Full.Contains('%') && !Directory.Exists(e.Full)).Select(e => e.Raw).ToList();
        var quoted = entries.Where(e => e.Contains('"')).ToList();
        int length = string.Join(";", expanded.Select(e => e.Full)).Length;
        var issues = new List<string>();
        if (length > 8000) issues.Add($"Elle fait {length} caractères : au-delà de 8191, l'invite de commandes et certains outils la coupent et ne trouvent plus des programmes.");
        if (quoted.Count > 0) issues.Add("Des guillemets s'y trouvent (" + string.Join(", ", quoted.Take(3)) + ") : plusieurs programmes ne la lisent plus correctement.");
        string gone = missing.Count > 0 ? $" {Plural(missing.Count, "dossier n'existe", "dossiers n'existent")} plus (restes de désinstallations, sans gravité) : {Join(missing, 4)}." : "";
        string what = "Liste des dossiers où Windows cherche les programmes lancés par leur nom (outils de développement, émulateurs, scripts).";
        if (issues.Count == 0) return new CheckResult(id, glyph, title, 0, missing.Count > 0 ? Plural(missing.Count, "reste", "restes") : "En ordre", what + $" {entries.Count} dossiers.{gone}");
        return new CheckResult(id, glyph, title, 1, length > 8000 ? "Trop longue" : "Guillemets", what + " " + string.Join(" ", issues) + gone
            + " À corriger dans Paramètres > Système > Informations système > Paramètres avancés > Variables d'environnement.");
    }

    public static CheckResult Leftovers(List<InstalledProgram> programs)
    {
        const string id = "leftovers", glyph = "\uE74D", title = "Programmes à moitié désinstallés";
        var broken = programs.Where(p => p.Uninstall.Length > 0 && !p.Uninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase)
                && Target(p.Uninstall) is string t && Path.IsPathFullyQualified(t) && !File.Exists(t))
            .Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (broken.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucun", $"Les {programs.Count} programmes de la liste des applications ont tous leur désinstalleur.");
        return new CheckResult(id, glyph, title, 0, Plural(broken.Count, "reste", "restes"),
            "Toujours listés dans Paramètres > Applications alors que leur désinstalleur a disparu : " + Join(broken, 8) + ". "
            + "Sans effet sur la vitesse du PC (le « nettoyage du registre » n'accélère rien) ; réinstaller puis désinstaller le programme retire l'entrée proprement.");
    }

    // ═════════════ Sécurité : antivirus, pare-feu, contrôle de compte ═════════════
    [DllImport("wscapi.dll")] private static extern int WscGetSecurityProviderHealth(int providers, out int health);

    /// <summary>État d'un produit du Centre de sécurité : (actif, à jour).</summary>
    public static (bool On, bool UpToDate) ProductState(int state) => ((state >> 8 & 0x10) != 0, (state & 0x10) == 0);

    public static List<(string Name, bool On, bool UpToDate)> AntivirusProducts()
    {
        var list = new List<(string, bool, bool)>();
        try
        {
            using var root = Root("HKLM");
            using var av = root.OpenSubKey(@"SOFTWARE\Microsoft\Security Center\Provider\Av");
            if (av == null) return list;
            foreach (var sub in av.GetSubKeyNames())
            {
                using var k = av.OpenSubKey(sub);
                if (k?.GetValue("DISPLAYNAME") is string name && k.GetValue("STATE") is int state)
                {
                    var s = ProductState(state);
                    list.Add((name, s.On, s.UpToDate));
                }
            }
        }
        catch { }
        return list;
    }

    private static int? Health(int provider) => WscGetSecurityProviderHealth(provider, out int h) == 0 ? h : null;

    public static CheckResult Antivirus(List<(string Name, bool On, bool UpToDate)> products, int? health)
    {
        const string id = "antivirus", glyph = "\uEA18", title = "Antivirus";
        var fix = Open("windowsdefender://threat", "Sécurité Windows ouverte.");
        var on = products.Where(p => p.On).ToList();
        string others = products.Count > on.Count ? " Installé mais en veille : " + string.Join(", ", products.Where(p => !p.On).Select(p => p.Name)) + "." : "";
        if (health == 2 || (health == null && on.Count == 0 && products.Count > 0))
            return new CheckResult(id, glyph, title, 2, on.Count == 0 ? "Aucun actif" : "Pas à jour", (on.Count == 0 ? "Aucun antivirus ne protège le PC en ce moment." :
                $"{string.Join(", ", on.Select(p => p.Name))} n'est pas à jour.") + others + " Réactivez la protection en temps réel dans Sécurité Windows (ou votre antivirus).", "Ouvrir Sécurité Windows", fix);
        if (health == 3)
            return new CheckResult(id, glyph, title, 1, "En pause", "La protection antivirus est en pause ou à renouveler." + others, "Ouvrir Sécurité Windows", fix);
        if (on.Count == 0) return new CheckResult(id, glyph, title, health == 0 ? 0 : -1, health == 0 ? "Actif" : "—", health == 0 ? "Windows indique qu'un antivirus actif et à jour protège le PC." : "L'état de l'antivirus n'a pas pu être lu.");
        var stale = on.Where(p => !p.UpToDate).ToList();
        if (stale.Count > 0)
            return new CheckResult(id, glyph, title, 1, "Pas à jour", $"{string.Join(", ", stale.Select(p => p.Name))} n'a pas ses dernières définitions." + others, "Ouvrir Sécurité Windows", fix);
        return new CheckResult(id, glyph, title, 0, on[0].Name.Replace("Antivirus ", ""), $"Protection active et à jour : {string.Join(", ", on.Select(p => p.Name))}.{others}"
            + (on.Count > 1 ? " Deux antivirus actifs en même temps se gênent et ralentissent le PC : n'en gardez qu'un." : ""));
    }

    public static CheckResult Firewall(int? health)
    {
        const string id = "firewall", glyph = "\uE72E", title = "Pare-feu";
        var profiles = new[] { ("privé", "StandardProfile"), ("public", "PublicProfile"), ("domaine", "DomainProfile") }
            .Where(p => RegInt("HKLM", $@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{p.Item2}", "EnableFirewall") == 0).Select(p => p.Item1).ToList();
        var fix = Open("windowsdefender://network", "Pare-feu et protection du réseau ouverts.");
        if (health == 2 || profiles.Contains("public") || profiles.Contains("privé"))
            return new CheckResult(id, glyph, title, 2, "Coupé", "Le pare-feu est coupé" + (profiles.Count > 0 ? $" (réseaux {string.Join(", ", profiles)})" : "")
                + " : le PC accepte les connexions entrantes de n'importe quel appareil du réseau. Les jeux en ligne fonctionnent très bien avec le pare-feu actif.", "Ouvrir le pare-feu", fix);
        if (health == 0) return new CheckResult(id, glyph, title, 0, "Actif", "Le pare-feu protège le PC des connexions entrantes non voulues.");
        return new CheckResult(id, glyph, title, health == 3 ? 1 : -1, health == 3 ? "En pause" : "—", health == 3 ? "Le pare-feu est en pause." : "L'état du pare-feu n'a pas pu être lu.");
    }

    public static CheckResult Uac()
    {
        const string id = "uac", glyph = "\uE7EF", title = "Contrôle de compte d'utilisateur";
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
        int? lua = RegInt("HKLM", key, "EnableLUA"), consent = RegInt("HKLM", key, "ConsentPromptBehaviorAdmin");
        if (lua == null) return new CheckResult(id, glyph, title, -1, "—", "Le réglage n'a pas pu être lu.");
        if (lua == 0)
            return Undoable(new CheckResult(id, glyph, title, 2, "Désactivé", "Le contrôle de compte est entièrement coupé : chaque programme tourne avec tous les droits, "
                + "et les applications du Microsoft Store (Xbox, Game Pass) refusent de s'ouvrir. Il se réactive en un clic (redémarrage obligatoire).",
                "Réactiver le contrôle de compte", RegFix(id, new() { new RegValue("HKLM", key, "EnableLUA", 1) }, "Contrôle de compte réactivé : redémarrez le PC.", admin: true)), id, admin: true);
        if (consent == 0)
            return Undoable(new CheckResult(id, glyph, title, 1, "Sans demande", "Les programmes obtiennent les droits d'administrateur sans rien vous demander : un logiciel malveillant aussi.",
                "Remettre la demande", RegFix(id, new() { new RegValue("HKLM", key, "ConsentPromptBehaviorAdmin", 5) }, "La demande d'autorisation est remise.", admin: true)), id, admin: true);
        return Undoable(new CheckResult(id, glyph, title, 0, "Actif", "Windows demande votre accord avant qu'un programme prenne les droits d'administrateur."), id, admin: true);
    }

    // ═════════════ Stabilité : programmes, services, mémoire épuisée ═════════════
    public static CheckResult AppCrashes(List<SysEvent> events, IReadOnlyList<Game> games)
    {
        const string id = "appcrash", glyph = "\uE7BA", title = "Plantages de programmes";
        var found = new Dictionary<string, (int Crashes, int Hangs, Dictionary<string, int> Modules)>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in events.Where(e => e.Provider is "Application Error" or "Application Hang" && e.Id is 1000 or 1002))
        {
            string name = e.Props.ElementAtOrDefault(0) ?? "";
            if (name.EndsWith("_unknown", StringComparison.OrdinalIgnoreCase)) name = name[..^8];   // « Setup.exe_unknown » : nom incomplet dans le rapport
            if (name.Length == 0) continue;
            string path = e.Id == 1000 ? e.Props.ElementAtOrDefault(10) ?? "" : e.Props.ElementAtOrDefault(5) ?? "";
            if (games.Any(g => CrashDiag.Matches(path, name, new List<string> { g.InstallDir.Length > 0 ? g.InstallDir : Path.GetDirectoryName(g.ExePath) ?? "" },
                    new List<string> { Path.GetFileName(g.ExePath) }))) continue;
            var cur = found.TryGetValue(name, out var known) ? known : (Crashes: 0, Hangs: 0, Modules: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
            if (e.Id == 1000)
            {
                cur.Crashes++;
                string module = e.Props.ElementAtOrDefault(3) ?? "";
                if (module.Length > 0 && !module.Equals("unknown", StringComparison.OrdinalIgnoreCase)) cur.Modules[module] = cur.Modules.GetValueOrDefault(module) + 1;
            }
            else cur.Hangs++;
            found[name] = cur;
        }
        if (found.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucun", "Aucun programme n'a planté ni cessé de répondre ces 30 derniers jours.");
        var top = found.OrderByDescending(f => f.Value.Crashes + f.Value.Hangs).Take(6).ToList();
        var lines = top.Select(f =>
        {
            var parts = new List<string>();
            if (f.Value.Crashes > 0) parts.Add(Plural(f.Value.Crashes, "plantage", "plantages") + (f.Value.Modules.Count > 0 ? $" (le plus souvent dans {f.Value.Modules.MaxBy(m => m.Value).Key})" : ""));
            if (f.Value.Hangs > 0) parts.Add($"{f.Value.Hangs} fois figé");
            return $"• {Prog(f.Key)} : {string.Join(", ", parts)}";
        }).ToList();
        bool explorer = found.TryGetValue("explorer.exe", out var ex) && ex.Crashes + ex.Hangs >= 2;
        int total = found.Sum(f => f.Value.Crashes + f.Value.Hangs);
        int level = explorer || found.Any(f => f.Value.Crashes + f.Value.Hangs >= 3) ? 1 : 0;
        return new CheckResult(id, glyph, title, level, $"{total} en 30 jours", string.Join("\n", lines) + (found.Count > 6 ? $"\n… et {found.Count - 6} autres." : "") + "\n"
            + (explorer ? "L'Explorateur (bureau, barre des tâches) plante : le module en cause est souvent une extension du clic droit ajoutée par un logiciel ; mettez à jour ou désinstallez ce logiciel. " : "")
            + "Un programme qui plante souvent : mettez-le à jour ou réinstallez-le ; si le module en cause appartient à un autre logiciel (antivirus, incrustation, pilote), c'est lui à mettre à jour.");
    }

    public static CheckResult ServiceCrashes(List<SysEvent> events)
    {
        const string id = "svccrash", glyph = "\uE713", title = "Services qui s'arrêtent brutalement";
        var crashes = events.Where(e => e.Provider == "Service Control Manager" && e.Id is 7031 or 7034)
            .GroupBy(e => e.Props.ElementAtOrDefault(0) ?? "?").OrderByDescending(g => g.Count()).ToList();
        if (crashes.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucun", "Aucun service de Windows ou d'un logiciel ne s'est arrêté brutalement ces 30 derniers jours.");
        int level = crashes.Any(g => g.Count() >= 3) ? 1 : 0;
        return new CheckResult(id, glyph, title, level, $"{crashes.Sum(g => g.Count())} en 30 jours",
            string.Join("\n", crashes.Take(6).Select(g => $"• {g.Key} : {g.Count()} fois (dernier le {g.Max(e => e.Time):dd/MM})")) + "\n"
            + "Un service qui tombe souvent vient presque toujours d'un logiciel (carte mère, éclairage RGB, VPN, antivirus…) : mettez à jour ou désinstallez le logiciel qui l'a installé.");
    }

    public static CheckResult MemoryExhaustion(List<SysEvent> events)
    {
        const string id = "ramfull", glyph = "\uE964", title = "Mémoire épuisée";
        var lows = events.Where(e => e.Provider == "Microsoft-Windows-Resource-Exhaustion-Detector" && e.Id == 2004).ToList();
        if (lows.Count == 0) return new CheckResult(id, glyph, title, 0, "Jamais", "Windows n'a jamais manqué de mémoire ces 30 derniers jours.");
        var incidents = Incidents(lows.Select(e => e.Time), TimeSpan.FromMinutes(10));
        var culprits = lows.SelectMany(e => e.Props).Select(p => Regex.Match(p, @"([\w .\-]+\.exe)", RegexOptions.IgnoreCase)).Where(m => m.Success)
            .GroupBy(m => m.Groups[1].Value.Trim(), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(3).Select(g => Prog(g.Key)).ToList();
        return new CheckResult(id, glyph, title, incidents.Count >= 3 ? 2 : 1, Plural(incidents.Count, "fois", "fois"),
            $"Windows a manqué de mémoire {Plural(incidents.Count, "fois", "fois")} ces 30 derniers jours (dernière le {incidents.Max():dd/MM à HH:mm}) : des programmes ont pu planter ou se fermer."
            + (culprits.Count > 0 ? $" Les plus gourmands à ce moment-là : {string.Join(", ", culprits)}." : "")
            + " Fermez les programmes inutiles pendant les jeux, laissez Windows gérer le fichier d'échange, ou ajoutez de la mémoire.");
    }
}
