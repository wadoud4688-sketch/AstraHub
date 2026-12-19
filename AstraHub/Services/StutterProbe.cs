using System.Runtime.InteropServices;
using System.IO;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>État de la machine pendant une seconde de jeu, pour expliquer une saccade.</summary>
public record SystemSecond(double? VramPercent, double RamAvailPercent, double CpuTotal, double? GpuUsage,
    double GameReadMBps, double GameHardFaults, string? TopDiskName, double TopDiskMBps, string? TopCpuName, double TopCpuPercent)
{
    /// <summary>Temps passé dans les pilotes (DPC et interruptions) sur le cœur le plus occupé, en % de la seconde ; DriverCore : ce cœur.</summary>
    public double DriverPercent { get; init; }
    public int DriverCore { get; init; } = -1;
    /// <summary>Temps pilote bien au-dessus de l'habitude de ce cœur pendant la partie.</summary>
    public bool DriverSpike { get; init; }
    /// <summary>Temps moyen d'accès au volume de l'exécutable, en ms.</summary>
    public double DiskLatencyMs { get; init; }
    public bool DiskMeasured { get; init; }
    /// <summary>Performance permise au processeur (compteur « % Performance Limit » de Windows : 100 = pas de bridage) ; CpuLimited : nettement sous l'habitude.</summary>
    public double PerfLimitPercent { get; init; }
    public bool CpuLimited { get; init; }
    /// <summary>Fichiers écrits dans les caches de shaders des pilotes pendant la seconde (compilation de shaders).</summary>
    public int ShaderWrites { get; init; }
    public double GameCpuPercent { get; init; }
    public double GameWriteMBps { get; init; }
    /// <summary>Processeur pris par tous les autres programmes (%), et leurs lectures / écritures (Mo/s).</summary>
    public double OtherCpuPercent { get; init; }
    public double OtherDiskMBps { get; init; }
    /// <summary>Programme lancé pendant cette seconde (hors programmes lancés par le jeu ou par AstraHub).</summary>
    public string? Started { get; init; }
    /// <summary>AstraHub (Super Boost) a vidé la mémoire en attente dans les 20 secondes précédentes.</summary>
    public bool AfterPurge { get; init; }
    /// <summary>Génération d'images externe en marche (« Lossless Scaling »), ou null.</summary>
    public string? ExternalFrameGen { get; init; }
    public double? CpuTemp { get; init; }
    public double? GpuTemp { get; init; }
    public double? GpuHotspot { get; init; }
}

/// <summary>
/// Relevés d'une seconde pendant la partie, lus avec les API de Windows : mémoire vidéo, temps des pilotes (DPC et
/// interruptions), latence des disques et bridage du processeur (compteurs de performance PDH), mémoire vive
/// (GlobalMemoryStatusEx), lectures disque, défauts de page et processeur de chaque programme (NtQuerySystemInformation),
/// et écritures dans les caches de shaders des pilotes. Lecture seule ; ne tourne que pendant une partie mesurée.
/// </summary>
public sealed class StutterProbe : IDisposable
{
    // ───────────── Programmes ─────────────
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

    private readonly record struct Proc(string Name, long Cpu, long Io, long Read, uint HardFaults, int Parent);
    private IntPtr _buf;
    private int _bufSize;
    // Deux générations suffisent pour comparer les compteurs d'une seconde à la suivante.
    private Dictionary<int, Proc> _prev = new(400), _next = new(400);
    private DateTime _prevAt;
    private readonly ShaderCacheWatch? _shaders;

    public StutterProbe(bool watchShaders = true)
    {
        if (watchShaders) try { _shaders = new ShaderCacheWatch(); } catch (Exception e) { Log.Error("Cache de shaders", e); }
    }

    /// <summary>Instantané des processus (SystemProcessInformation, disposition x64).</summary>
    internal static string ProcessName(ReadOnlySpan<char> name, string? previous) =>
        previous != null && name.SequenceEqual(previous) ? previous : name.ToString();

    private unsafe Dictionary<int, Proc> Snapshot()
    {
        var map = _next;
        map.Clear();
        if (_buf == IntPtr.Zero) { _bufSize = 1 << 20; _buf = Marshal.AllocHGlobal(_bufSize); }
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int status = NtQuerySystemInformation(5, _buf, _bufSize, out int needed);
            if (status == unchecked((int)0xC0000004))   // tampon trop petit
            {
                int size = checked(Math.Max(needed, _bufSize) + (256 << 10));
                var larger = Marshal.AllocHGlobal(size);
                Marshal.FreeHGlobal(_buf);
                _buf = larger;
                _bufSize = size;
                continue;
            }
            if (status != 0) return map;
            int offset = 0;
            while (true)
            {
                IntPtr p = _buf + offset;
                int pid = (int)Marshal.ReadIntPtr(p, 0x50);
                int parent = (int)Marshal.ReadIntPtr(p, 0x58);
                int len = Marshal.ReadInt16(p, 0x38);
                IntPtr namePtr = Marshal.ReadIntPtr(p, 0x40);
                string name = pid == 0 ? "Idle" : "System";
                long nameOffset = namePtr.ToInt64() - _buf.ToInt64();
                if (pid != 0 && len > 0 && nameOffset >= 0 && nameOffset <= _bufSize - len)
                {
                    _prev.TryGetValue(pid, out var previous);
                    name = ProcessName(new ReadOnlySpan<char>((void*)namePtr, len / 2), previous.Name);
                }
                long cpu = Marshal.ReadInt64(p, 0x28) + Marshal.ReadInt64(p, 0x30);
                long read = Marshal.ReadInt64(p, 0xE8), write = Marshal.ReadInt64(p, 0xF0);
                map[pid] = new Proc(name, cpu, read + write, read, (uint)Marshal.ReadInt32(p, 0x10), parent);
                int next = Marshal.ReadInt32(p, 0);
                if (next == 0) break;
                offset += next;
                if (offset >= _bufSize) break;
            }
            return map;
        }
        return map;
    }

    // ───────────── Compteurs de performance (PDH) ─────────────
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref int bufferSize, out int count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);

    private const uint FmtDouble = 0x200, FmtLarge = 0x400, FmtNoCap = 0x8000;
    private IntPtr _query, _vramCounter, _dpcCounter, _isrCounter, _diskCounter, _limitCounter;
    private bool _pdhTried;
    private IntPtr _processVram;
    private bool _multiple;
    private readonly Dictionary<string,long> _capacities = new(StringComparer.OrdinalIgnoreCase);
    private int _drivePid;
    private string? _drive;
    // Habitude de chaque cœur (temps pilote) et du bridage pendant la partie : moyennes glissantes, hors pics.
    private readonly Dictionary<string, double> _driverUsual = new();
    private double _limitUsual = -1;
    private int _samples;

    private void OpenCounters()
    {
        _pdhTried = true;
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return; }
            IntPtr Add(string path) => PdhAddEnglishCounterW(_query, path, IntPtr.Zero, out IntPtr c) == 0 ? c : IntPtr.Zero;
            _dpcCounter = Add(@"\Processor(*)\% DPC Time");
            _isrCounter = Add(@"\Processor(*)\% Interrupt Time");
            _diskCounter = Add(@"\LogicalDisk(*)\Avg. Disk sec/Transfer");
            _limitCounter = Add(@"\Processor Information(_Total)\% Performance Limit");
            try
            {
                var gpus = Checkup.Adapters().Where(g => g.Real).ToList();
                _multiple = gpus.Count > 1;
                foreach (var g in gpus.Where(g => !Checkup.IsIntegrated(g) && g.Vram > 0))
                    _capacities[$"luid_0x{g.LuidHigh:X8}_0x{g.LuidLow:X8}_phys_0"] = g.Vram;
                if (_capacities.Count > 0)
                {
                    if (_multiple) _processVram = Add(@"\GPU Process Memory(*)\Dedicated Usage");
                    _vramCounter = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
                }
            }
            catch (Exception e) { Log.Error("Mémoire vidéo (PDH)", e); }
            PdhCollectQueryData(_query);
        }
        catch (Exception e) { Log.Error("Compteurs de performance (PDH)", e); _query = IntPtr.Zero; }
    }

    /// <summary>Valeurs d'un compteur à instances (nom → valeur) ; vide si illisible.</summary>
    private static List<(string Name, double Value)> Read(IntPtr counter, bool large = false)
    {
        var list = new List<(string, double)>();
        if (counter == IntPtr.Zero) return list;
        uint format = (large ? FmtLarge : FmtDouble) | FmtNoCap;
        int size = 0;
        int r = PdhGetFormattedCounterArrayW(counter, format, ref size, out _, IntPtr.Zero);
        if (r != unchecked((int)0x800007D2) || size <= 0) return list;   // PDH_MORE_DATA
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, format, ref size, out int count, buf) != 0) return list;
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buf + i * 24;   // PDH_FMT_COUNTERVALUE_ITEM_W : nom, état, valeur
                if (Marshal.ReadInt32(item, 8) is not (0 or 1)) continue;
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item, 0)) ?? "";
                long raw = Marshal.ReadInt64(item, 16);
                list.Add((name, large ? raw : BitConverter.Int64BitsToDouble(raw)));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    private sealed record Counters(double? Vram, double Driver, int Core, bool DriverSpike, double DiskMs, double Limit, bool Limited);

    internal static double? VideoUsage(Dictionary<string,long> capacities, List<(string Name, double Value)> totals,
        List<(string Name, double Value)>? processes, int pid)
    {
        string? adapter = null;
        if (processes != null)
        {
            string prefix = $"pid_{pid}_";
            foreach (var (name, bytes) in processes)
            {
                if (pid <= 0 || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !(bytes > 0)) continue;
                string id = name[prefix.Length..];
                if (adapter != null && !adapter.Equals(id, StringComparison.OrdinalIgnoreCase)) return null;
                adapter = id;
            }
        }
        else if (capacities.Count == 1) adapter = capacities.Keys.First();
        if (adapter == null || !capacities.TryGetValue(adapter, out long total) || total <= 0) return null;
        foreach (var (name, bytes) in totals)
            if (name.Equals(adapter, StringComparison.OrdinalIgnoreCase) && bytes >= 0 && double.IsFinite(bytes))
                return Math.Min(100, bytes / total * 100);
        return null;
    }

    internal static double VolumeMs(IEnumerable<(string Name, double Value)> values, string? volume)
    {
        foreach (var (name, seconds) in values)
            if (name.Equals(volume, StringComparison.OrdinalIgnoreCase) && seconds is >= 0 and < 3600) return seconds * 1000;
        return -1;
    }

    private Counters ReadCounters(int pid)
    {
        if (!_pdhTried) OpenCounters();
        if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return new(null, 0, -1, false, -1, 0, false);
        _samples++;

        double? vram = VideoUsage(_capacities, Read(_vramCounter, true), _multiple ? Read(_processVram, true) : null, pid);

        // Temps pilote par cœur : DPC + interruptions ; pic = au moins 5 % de la seconde et 2,5 fois l'habitude du cœur.
        var isr = Read(_isrCounter).Where(x => x.Name != "_Total").ToDictionary(x => x.Name, x => x.Value);
        double driver = 0; int core = -1; bool spike = false;
        foreach (var (name, dpc) in Read(_dpcCounter))
        {
            if (name == "_Total") continue;
            double v = dpc + isr.GetValueOrDefault(name);
            bool known = _driverUsual.TryGetValue(name, out double usual);
            bool high = known && _samples > 20 && v >= 5 && v >= usual * 2.5;
            if (!high) _driverUsual[name] = known ? usual * 0.95 + v * 0.05 : v;
            if (v > driver) { driver = v; core = int.TryParse(name, out int c) ? c : -1; }
            spike |= high;
        }

        if (_drivePid != pid)
        {
            _drivePid = pid;
            _drive = pid > 0 ? Path.GetPathRoot(ProcessUtil.GetPath(pid))?.TrimEnd('\\') : null;
        }
        double diskMs = VolumeMs(Read(_diskCounter), _drive);

        // « % Performance Limit » : performance que le processeur peut garantir (100 = aucun bridage ; moins = chauffe, alimentation…).
        var limits = Read(_limitCounter);
        double limit = limits.Count > 0 ? limits.Max(x => x.Value) : 0;
        if (limit is not (> 0 and <= 100)) limit = 0;
        bool limited = _limitUsual >= 0 && _samples > 20 && limit > 0 && limit <= 85 && limit <= _limitUsual - 15;
        if (!limited && limit > 0) _limitUsual = _limitUsual < 0 ? limit : _limitUsual * 0.95 + limit * 0.05;

        return new(vram, driver, core, spike, diskMs, limit, limited);
    }

    // ───────────── Mémoire vive ─────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx { public int Length, Load; public long TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    private static double RamAvailable()
    {
        var m = new MemoryStatusEx { Length = Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref m) && m.TotalPhys > 0 ? m.AvailPhys * 100.0 / m.TotalPhys : -1;
    }

    // ───────────── Relevé d'une seconde ─────────────
    private static readonly HashSet<string> NotCulprits = new(StringComparer.OrdinalIgnoreCase)
        { "Idle", "System", "Registry", "Memory Compression", "Secure System", "AstraHub.exe", "dwm.exe", "audiodg.exe", "csrss.exe" };
    // Programmes lancés en permanence par Windows, sans effet sur une partie.
    private static readonly HashSet<string> QuietStarts = new(StringComparer.OrdinalIgnoreCase) { "conhost.exe", "backgroundTaskHost.exe", "RuntimeBroker.exe", "dllhost.exe", "smartscreen.exe" };

    /// <summary>
    /// Relevé de la seconde écoulée ; <paramref name="gamePids"/> : processus du jeu (exclus des coupables).
    /// Températures : celles des mesures en jeu (null si inconnues).
    /// </summary>
    public SystemSecond Sample(ICollection<int> gamePids, double cpuTotal, double? gpuUsage, double? cpuTemp = null, double? gpuTemp = null, double? gpuHotspot = null, int pidGame = 0)
    {
        var now = DateTime.UtcNow;
        var snap = Snapshot();
        double secs = _prevAt == default ? 0 : (now - _prevAt).TotalSeconds;
        double gameRead = 0, gameWrite = 0, gameFaults = 0, gameCpu = 0, topDisk = 0, topCpu = 0, otherCpu = 0, otherDisk = 0;
        string? topDiskName = null, topCpuName = null, started = null, external = null;
        int self = Environment.ProcessId;
        foreach (var p in snap.Values)
            if (p.Name.Equals("LosslessScaling.exe", StringComparison.OrdinalIgnoreCase)) { external = "Lossless Scaling"; break; }
        if (secs > 0.2 && secs < 10)
        {
            long cpuSpan = (long)(secs * 10_000_000 * Environment.ProcessorCount);
            foreach (var (pid, p) in snap)
            {
                if (!_prev.TryGetValue(pid, out var old) || old.Name != p.Name)
                {
                    // Nouveau programme : ni lancé par le jeu ou par AstraHub, ni une tâche courante de Windows.
                    if (started == null && _prev.Count > 0 && pid != 0 && !gamePids.Contains(pid) && !gamePids.Contains(p.Parent) && p.Parent != self
                        && !NotCulprits.Contains(p.Name) && !QuietStarts.Contains(p.Name)) started = p.Name;
                    continue;
                }
                double io = Math.Max(0, p.Io - old.Io) / secs / (1 << 20);
                double cpu = Math.Max(0, p.Cpu - old.Cpu) * 100.0 / cpuSpan;
                if (gamePids.Contains(pid))
                {
                    double read = Math.Max(0, p.Read - old.Read) / secs / (1 << 20);
                    gameRead += read;
                    gameWrite += Math.Max(0, io - read);
                    gameFaults += Math.Max(0, (long)p.HardFaults - old.HardFaults) / secs;
                    gameCpu += cpu;
                    continue;
                }
                if (pid == 0 || pid == self) continue;
                otherCpu += cpu;
                otherDisk += io;
                if (NotCulprits.Contains(p.Name)) continue;
                if (io > topDisk) { topDisk = io; topDiskName = p.Name; }
                if (cpu > topCpu) { topCpu = cpu; topCpuName = p.Name; }
            }
        }
        _next = _prev;
        _prev = snap;
        _prevAt = now;
        Counters c;
        try { c = ReadCounters(pidGame); } catch (Exception e) { Log.Error("Compteurs de performance", e); c = new(null, 0, -1, false, -1, 0, false); }
        return new SystemSecond(c.Vram, RamAvailable(), cpuTotal, gpuUsage, gameRead, gameFaults, topDiskName, topDisk, topCpuName, topCpu)
        {
            DriverPercent = c.Driver, DriverCore = c.Core, DriverSpike = c.DriverSpike, DiskLatencyMs = Math.Max(0, c.DiskMs), DiskMeasured = c.DiskMs >= 0,
            PerfLimitPercent = c.Limit, CpuLimited = c.Limited, ShaderWrites = _shaders?.Take() ?? 0,
            GameCpuPercent = gameCpu, GameWriteMBps = gameWrite, OtherCpuPercent = Math.Min(100, otherCpu), OtherDiskMBps = otherDisk,
            Started = started, ExternalFrameGen = external, CpuTemp = cpuTemp, GpuTemp = gpuTemp, GpuHotspot = gpuHotspot,
            AfterPurge = DateTime.UtcNow - GameBooster.LastPurgeUtc < TimeSpan.FromSeconds(20),
        };
    }

    /// <summary>Même programme, ou l'un a lancé l'autre (fenêtre du jeu tenue par un processus voisin de celui qui affiche).</summary>
    public bool Related(int a, int b)
    {
        if (a == b) return true;
        int pa = _prev.TryGetValue(a, out var x) ? x.Parent : 0, pb = _prev.TryGetValue(b, out var y) ? y.Parent : 0;
        return pa == b || pb == a;
    }


    // ───────────── Cause probable ─────────────
    /// <summary>
    /// Cause la plus probable d'une saccade d'après la seconde où elle a eu lieu : « vram », « ram », « shader » (compilation),
    /// « driver » (pilote, DPC), « disk:programme », « cpu:programme », « start:programme », « slowdisk », « save » (le jeu
    /// écrivait), « load » (le jeu chargeait), « heat » (bridage), « cpu », « gpu » ou « unknown ». « purge » : AstraHub
    /// venait de vider la mémoire en attente et le jeu relisait ses fichiers ; AstraHub se compte parmi les suspects.
    /// </summary>
    public static string Cause(SystemSecond s)
    {
        if (s.AfterPurge && (s.GameReadMBps >= 30 || s.GameHardFaults >= 50)) return "purge";
        if (ResourcePressure.LowRam(s) && s.GameHardFaults >= 50) return "ram";
        if (s.DriverSpike) return "driver";
        if (ResourcePressure.SlowVolume(s)) return "slowdisk";
        if (s.VramPercent is >= 95 and <= 100 && (s.GameReadMBps >= 1 || s.GpuUsage is >= 97 and <= 100)) return "vram";
        if (s.ShaderWrites > 0) return "shader";
        if (s.TopDiskName != null && s.TopDiskMBps >= 20 && s.DiskMeasured && s.DiskLatencyMs >= 20 && s.GameReadMBps >= 1) return "disk:" + s.TopDiskName;
        if (s.TopCpuName != null && s.TopCpuPercent >= 15) return "cpu:" + s.TopCpuName;
        if (s.Started != null) return "start:" + s.Started;
        if (s.GameWriteMBps >= 5) return "save";
        if (s.GameReadMBps >= 30) return "load";
        if (HardwareSignals.High(s)) return "temperature";
        if (s.CpuLimited) return "cpulimit";
        if (s.CpuTotal >= 90) return "cpu";
        if (s.GpuUsage >= 97) return "gpu";
        return "unknown";
    }

    /// <summary>Saccade normale, due au jeu lui-même : compilation de shaders, chargement ou sauvegarde. Non comptée.</summary>
    public static bool Normal(string cause) => cause is "shader" or "load" or "save";

    /// <summary>Texte d'une cause : « l'antivirus Microsoft Defender utilisait le disque ».</summary>
    public static string Describe(string cause)
    {
        int colon = cause.IndexOf(':');
        string kind = colon < 0 ? cause : cause[..colon], who = colon < 0 ? "" : Friendly(cause[(colon + 1)..]);
        return kind switch
        {
            "vram" => "occupation élevée de la mémoire vidéo",
            "ram" => "peu de RAM disponible et défauts de page matériels",
            "shader" => "le pilote graphique compilait des shaders",
            "driver" => "un pilote a bloqué le processeur (DPC / interruptions)",
            "disk" => $"{who} utilisait le disque",
            "cpu" when who.Length > 0 => $"{who} occupait le processeur",
            "cpu" => "charge CPU élevée",
            "start" => $"{who} venait de démarrer",
            "slowdisk" => "accès lents sur le volume du jeu",
            "save" => "le jeu écrivait sur le disque (sauvegarde ?)",
            "load" => "le jeu chargeait des données",
            "purge" => "AstraHub venait de vider la mémoire en attente : le jeu relisait ses fichiers",
            "heat" => "température élevée ou limite CPU",
            "temperature" => "température élevée",
            "cpulimit" => "limite de performance CPU détectée",
            "gpu" => "charge GPU élevée",
            _ => "cause non identifiée",
        };
    }

    /// <summary>Conseil pour la cause principale, ou null.</summary>
    public static string? Advice(string cause)
    {
        int colon = cause.IndexOf(':');
        string kind = colon < 0 ? cause : cause[..colon], exe = colon < 0 ? "" : cause[(colon + 1)..].ToLowerInvariant();
        return kind switch
        {
            "vram" => "Comparez la même scène avec des textures moins détaillées. La mémoire vidéo utilisée inclut les autres applications.",
            "ram" => "Comparez la même scène avec moins d’applications ouvertes. Les défauts de page peuvent aussi venir de fichiers chargés par le jeu.",
            "shader" => "Souvent normal la première fois qu'un effet s'affiche, ou après une mise à jour du pilote ou du jeu : le pilote garde ensuite ces shaders et la saccade ne revient pas. Si elles reviennent à chaque partie, évitez de vider le cache de shaders.",
            "driver" => "Conseil : un pilote a occupé le processeur trop longtemps. Causes fréquentes : Wi-Fi ou Bluetooth, carte son, pilote graphique ou de la carte mère. Mettez-les à jour (Entretien › Drivers) ; jouer en Ethernet règle souvent le problème.",
            "disk" when exe is "msmpeng.exe" or "mpdefendercoreservice.exe" => "Vérifiez si une analyse était en cours et comparez la même scène après sa fin.",
            "disk" when exe.StartsWith("steam") || exe.StartsWith("epic") => "Conseil : mettez en pause les téléchargements et mises à jour pendant que vous jouez.",
            "disk" => "Conseil : ce programme lisait ou écrivait beaucoup sur le disque pendant la partie ; fermez-le avant de jouer si possible.",
            "cpu" when exe.Length > 0 => "Conseil : ce programme occupait le processeur pendant la partie ; fermez-le avant de jouer si possible.",
            "cpu" => "Le CPU était très chargé. Vérifiez les tâches en arrière-plan, puis comparez la même scène avec une distance d’affichage réduite.",
            "start" => "Conseil : un programme s'est lancé en pleine partie ; s'il revient souvent (mise à jour, tâche planifiée), empêchez-le de démarrer pendant que vous jouez.",
            "slowdisk" => "Le volume de l’exécutable répondait lentement pendant des accès du jeu. Vérifiez où sont stockées ses données et comparez hors téléchargement.",
            "save" => "Le jeu écrivait sur le disque à ce moment-là (sauvegarde automatique, cache) : souvent normal et ponctuel.",
            "heat" => "Cet ancien relevé regroupe température et limite CPU. Rejouez avec les nouvelles mesures pour les distinguer.",
            "temperature" => "Comparez les températures et les fréquences sur la même scène. Une température élevée seule ne prouve pas une baisse de fréquence.",
            "cpulimit" => "Windows signale une baisse de la limite CPU. Vérifiez le mode d’alimentation et les températures sur la même scène.",
            "gpu" => "Le GPU était très chargé. Pour tester son influence, comparez les saccades sur la même scène en réduisant uniquement la résolution de rendu.",
            "load" => "Le jeu chargeait des données à ce moment-là (nouvelle zone) : souvent normal, et moins fréquent aux parties suivantes.",
            "purge" => "Conseil : cette saccade suit un vidage de la mémoire en attente fait par le Super Boost ; le jeu a dû relire des fichiers qui étaient encore en mémoire. Si elle revient à chaque partie, désactivez « Mémoire en attente vidée » dans Super Boost.",
            _ => null,
        };
    }

    /// <summary>Nom parlant des programmes souvent en cause.</summary>
    public static string Friendly(string exe) => exe.ToLowerInvariant() switch
    {
        "msmpeng.exe" or "mpdefendercoreservice.exe" => "l'antivirus Microsoft Defender",
        "steam.exe" or "steamwebhelper.exe" or "steamservice.exe" => "Steam (téléchargement ou mise à jour)",
        "epicgameslauncher.exe" or "epicwebhelper.exe" => "Epic Games Launcher",
        "searchindexer.exe" or "searchprotocolhost.exe" => "l'indexation de Windows",
        "tiworker.exe" or "trustedinstaller.exe" or "musnotification.exe" or "usocoreworker.exe" or "mousocoreworker.exe" => "Windows Update",
        "onedrive.exe" => "OneDrive",
        "chrome.exe" => "Google Chrome", "msedge.exe" => "Microsoft Edge", "firefox.exe" => "Firefox", "opera.exe" => "Opera",
        "discord.exe" => "Discord", "obs64.exe" => "OBS",
        "compattelrunner.exe" => "la télémétrie de Windows",
        "werfault.exe" => "le rapport d'erreurs de Windows",
        "wmiprvse.exe" => "WMI (souvent un logiciel de surveillance)",
        "icue.exe" => "Corsair iCUE", "lghub_agent.exe" or "lghub.exe" => "Logitech G HUB",
        "svchost.exe" => "un service de Windows",
        _ => exe,
    };

    public void Dispose()
    {
        _shaders?.Dispose();
        if (_buf != IntPtr.Zero) { Marshal.FreeHGlobal(_buf); _buf = IntPtr.Zero; }
        if (_query != IntPtr.Zero) { PdhCloseQuery(_query); _query = IntPtr.Zero; }
    }
}

/// <summary>
/// Écritures dans les caches de shaders des pilotes (AMD, NVIDIA, Intel), de Windows (D3DSCache) et de Steam : un
/// fichier écrit veut dire qu'un shader vient d'être compilé. Lecture des notifications du système de fichiers seulement.
/// </summary>
public sealed class ShaderCacheWatch : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private int _writes;

    /// <summary>Dossiers réellement surveillés.</summary>
    public IReadOnlyList<string> Folders { get; }

    public ShaderCacheWatch(IEnumerable<string>? folders = null)
    {
        var found = new List<string>();
        foreach (string dir in (folders ?? Default()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                var w = new FileSystemWatcher(dir) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, InternalBufferSize = 16384 };
                w.Created += Hit; w.Changed += Hit; w.Renamed += Hit;
                w.Error += (_, _) => Interlocked.Increment(ref _writes);   // trop d'écritures d'un coup : c'est qu'il en compile beaucoup
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
                found.Add(dir);
            }
            catch (Exception e) { Log.Error("Cache de shaders " + dir, e); }
        }
        Folders = found;
    }

    private void Hit(object? sender, FileSystemEventArgs e) => Interlocked.Increment(ref _writes);

    /// <summary>Écritures depuis le dernier appel.</summary>
    public int Take() => Interlocked.Exchange(ref _writes, 0);

    /// <summary>Caches de shaders connus (les mêmes que ceux que le Dyson sait vider), plus celui de Steam.</summary>
    public static IEnumerable<string> Default()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string low = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
        yield return Path.Combine(local, "D3DSCache");
        foreach (string c in new[] { "DxCache", "DxcCache", "Dx9Cache", "VkCache", "OglCache", "GLCache" }) yield return Path.Combine(local, "AMD", c);
        foreach (string c in new[] { "DXCache", "GLCache" }) yield return Path.Combine(local, "NVIDIA", c);
        yield return Path.Combine(low, "NVIDIA", "PerDriverVersion");
        yield return Path.Combine(local, "Intel", "ShaderCache");
        yield return Path.Combine(low, "Intel", "ShaderCache");
        string steam = "";
        try { steam = SteamScanner.FindSteamPath(App.Settings?.SteamPath ?? ""); } catch { }
        if (steam.Length > 0) yield return Path.Combine(steam.Replace('/', '\\'), "steamapps", "shadercache");
    }

    public void Dispose()
    {
        foreach (var w in _watchers) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
        _watchers.Clear();
    }
}
