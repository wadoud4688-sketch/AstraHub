using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Suite de mesures datées (quinze minutes au plus à une par seconde), écrite par le moniteur et lue par les courbes.</summary>
public sealed class History
{
    public const int Capacity = 900;
    private readonly long[] _at = new long[Capacity];
    private readonly double[] _values = new double[Capacity];
    private int _next, _count;

    public void Push(long at, double value)
    {
        lock (_at)
        {
            _at[_next] = at;
            _values[_next] = value;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }
    }

    /// <summary>Mesures faites depuis <paramref name="since"/>, de la plus ancienne à la plus récente.</summary>
    public void Copy(long since, List<(long At, double Value)> into)
    {
        into.Clear();
        lock (_at)
            for (int i = _count; i > 0; i--)
            {
                int k = (_next - i + Capacity) % Capacity;
                if (_at[k] >= since) into.Add((_at[k], _values[k]));
            }
    }
}

/// <summary>
/// Mesures détaillées de l'onglet Monitoring : cœurs, carte graphique, mémoire, disques, réseau et programmes. Ne travaille
/// que pendant que l'onglet est à l'écran. Tout vient de Windows et du pilote graphique, en lecture seule ; une valeur que ce
/// PC ne donne pas reste null, jamais inventée.
/// </summary>
public sealed class PcMonitor : IDisposable
{
    public sealed record CoreUse(CpuCore Core, double[] Threads, double Mhz, double? Watts)
    {
        public double Percent => Threads.Length == 0 ? 0 : Threads.Average();
    }

    /// <param name="Kernel">Part du temps passée dans Windows et ses pilotes (%).</param>
    /// <param name="Drivers">Part du temps passée à répondre au matériel : interruptions et appels différés (%).</param>
    public sealed record CpuUse(double Percent, double Mhz, double? Temp, string TempStatus, double? Watts, double Kernel, double Drivers, double Switches,
        int Processes, int Threads, int Handles, IReadOnlyList<CoreUse> Cores);

    /// <param name="Engines">Charge de chaque moteur présent sur la carte (« 3D », « Calcul »…).</param>
    public sealed record GpuUse(GpuAdapter Adapter, GpuReading Reading, IReadOnlyList<(string Name, double Percent)> Engines, long Shared);

    public sealed record MemoryUse(long Total, long Used, long Modified, long Cached, long Free, long Compressed, long Committed, long CommitLimit,
        double? PageFile, long Paged, long Nonpaged, double DiskReads)
    {
        public long Available => Cached + Free;
        public double Percent => Total <= 0 ? 0 : (Total - Available) * 100.0 / Total;
    }

    public sealed record DiskUse(double Milliseconds, double Queue, double Operations);
    public sealed record NetworkUse(ActiveLink Link, double Down, double Up, long Received, long Sent);
    public sealed record ProgramUse(string Exe, string? Path, int Count, double Cpu, long Memory, double Gpu, long GpuMemory, double Disk);

    public sealed record Snapshot(CpuUse Cpu, IReadOnlyList<GpuUse> Gpus, MemoryUse Memory, IReadOnlyDictionary<int, DiskUse> Disks, NetworkUse? Network, IReadOnlyList<ProgramUse> Programs)
    {
        /// <summary>Carte des jeux : la dédiée qui a le plus de mémoire, sinon la première.</summary>
        public GpuUse? MainGpu => Gpus.FirstOrDefault(g => !g.Reading.Integrated) ?? Gpus.FirstOrDefault();
    }

    /// <summary>Fréquence annoncée du processeur, sans boost (MHz).</summary>
    public double NominalMhz { get; private set; }

    public event Action<Snapshot>? Updated;
    public Snapshot? Last { get; private set; }

    // Courbes : gardées d'une visite de l'onglet à l'autre.
    public History CpuLoad { get; } = new();
    public History CpuHeat { get; } = new();
    public History GpuLoad { get; } = new();
    public History GpuHeat { get; } = new();
    public History GpuHotspot { get; } = new();
    public History GpuMemory { get; } = new();
    public History MemoryLoad { get; } = new();
    public History Commit { get; } = new();
    public History Down { get; } = new();
    public History Up { get; } = new();
    private readonly Dictionary<int, (History Read, History Write)> _disks = new();
    public (History Read, History Write) Disk(int index) { lock (_disks) return _disks.TryGetValue(index, out var h) ? h : _disks[index] = (new(), new()); }

    private Timer? _timer;
    private int _interval, _busy, _tick;
    private long _previousAt;

    /// <summary>Cadence des mesures (0 : arrêtées). Seul l'onglet Monitoring les demande.</summary>
    public void SetInterval(int ms)
    {
        if (ms == _interval) return;
        bool toggled = ms > 0 != _interval > 0;
        _interval = ms;
        _timer ??= new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);
        _timer.Change(ms > 0 ? 0 : Timeout.Infinite, ms > 0 ? ms : Timeout.Infinite);
        // Module de température : démarrer et arrêter un petit programme prend du temps, jamais sur le fil de l'interface.
        if (toggled) Task.Run(() => { lock (_temperature) { if (_interval > 0) CpuTemp.Start("monitoring"); else CpuTemp.Stop("monitoring"); } });
    }
    private readonly object _temperature = new();

    // ───────────── Compteurs de Windows ─────────────
    private PdhQuery? _query;
    private IntPtr _coreClock, _coreBoost, _switches, _energy;
    private IntPtr _available, _committed, _commitLimit, _modified, _free, _pageReads, _paged, _nonpaged, _pageFile;
    private IntPtr _engines, _gpuDedicated, _gpuShared, _gpuPrograms, _diskTime, _diskQueue, _diskOperations;

    private void Open()
    {
        _query = new PdhQuery();
        _coreClock = _query.Add(@"\Processor Information(*)\Processor Frequency");
        _coreBoost = _query.Add(@"\Processor Information(*)\% Processor Performance");
        _switches = _query.Add(@"\System\Context Switches/sec");
        _energy = _query.Add(@"\Energy Meter(*)\Power");
        _available = _query.Add(@"\Memory\Available Bytes");
        _committed = _query.Add(@"\Memory\Committed Bytes");
        _commitLimit = _query.Add(@"\Memory\Commit Limit");
        _modified = _query.Add(@"\Memory\Modified Page List Bytes");
        _free = _query.Add(@"\Memory\Free & Zero Page List Bytes");
        _pageReads = _query.Add(@"\Memory\Pages Input/sec");
        _paged = _query.Add(@"\Memory\Pool Paged Bytes");
        _nonpaged = _query.Add(@"\Memory\Pool Nonpaged Bytes");
        _pageFile = _query.Add(@"\Paging File(_Total)\% Usage");
        _engines = _query.Add(@"\GPU Engine(*)\Utilization Percentage");
        _gpuDedicated = _query.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _gpuShared = _query.Add(@"\GPU Adapter Memory(*)\Shared Usage");
        _gpuPrograms = _query.Add(@"\GPU Process Memory(*)\Dedicated Usage");
        _diskTime = _query.Add(@"\PhysicalDisk(*)\Avg. Disk sec/Transfer");
        _diskQueue = _query.Add(@"\PhysicalDisk(*)\Current Disk Queue Length");
        _diskOperations = _query.Add(@"\PhysicalDisk(*)\Disk Transfers/sec");
        _query.Collect();
        _adapters = Checkup.Adapters().Where(a => a.Real).OrderBy(Checkup.IsIntegrated).ThenByDescending(a => a.Vram).ToList();
    }

    private void Tick(object? _)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            Updated?.Invoke(Read());
        }
        catch (Exception e) { Log.Error("Monitoring", e); }
        finally { _busy = 0; }
    }

    /// <summary>Un relevé complet (aussi appelé par les contrôles, sans minuterie). Un seul à la fois : les tampons sont partagés.</summary>
    internal Snapshot Read() { lock (_rows) return ReadAll(); }

    private Snapshot ReadAll()
    {
        if (_query == null || Stopwatch.GetElapsedTime(_previousAt).TotalSeconds > 12)
        {
            // Première lecture, ou retour sur l'onglet : un débit se calcule entre deux relevés proches, pas depuis la dernière visite.
            if (_query == null) Open(); else _query.Collect();
            _times.Read();
            _table.Read(_rows);
            Remember();
            Network(0);
            Thread.Sleep(250);
        }
        long now = Stopwatch.GetTimestamp();
        double seconds = Stopwatch.GetElapsedTime(_previousAt, now).TotalSeconds;
        _query!.Collect();
        _times.Read();
        _table.Read(_rows);
        if (_tick++ % 10 == 0) CpuTemp.Watch();
        var gpus = Gpus();
        var cpu = Cpu();
        var memory = Memory();
        var disks = Disks();
        var network = Network(seconds);
        var programs = Programs(seconds);
        Remember();
        long at = Environment.TickCount64;
        CpuLoad.Push(at, cpu.Percent);
        if (cpu.Temp is double t) CpuHeat.Push(at, t);
        MemoryLoad.Push(at, memory.Percent);
        if (memory.CommitLimit > 0) Commit.Push(at, memory.Committed * 100.0 / memory.CommitLimit);
        var s = new Snapshot(cpu, gpus, memory, disks, network, programs);
        if (s.MainGpu is { } g)
        {
            if (g.Reading.Usage is double u) GpuLoad.Push(at, u);
            if (g.Reading.Temp is double h) GpuHeat.Push(at, h);
            if (g.Reading.Hotspot is double hot) GpuHotspot.Push(at, hot);
            if (g.Reading is { MemoryUsed: long used, MemoryTotal: > 0 }) GpuMemory.Push(at, Math.Min(100, used * 100.0 / g.Reading.MemoryTotal));
        }
        foreach (var (index, a) in App.Disk.Last.Activity) { var d = Disk(index); d.Read.Push(at, a.ReadPerSec); d.Write.Push(at, a.WritePerSec); }
        if (network != null) { Down.Push(at, network.Down); Up.Push(at, network.Up); }
        return Last = s;
    }

    private void Remember()
    {
        _previousAt = Stopwatch.GetTimestamp();
        _previous.Clear();
        foreach (var r in _rows) _previous[r.Pid] = (r.Cpu, r.Transferred, r.Name);
    }

    // ───────────── Processeur ─────────────
    private readonly ProcessorTimes _times = new();
    private readonly Dictionary<int, double> _threadClock = new(), _threadBoost = new();
    private readonly SortedDictionary<int, double> _coreWatts = new();

    private CpuUse Cpu()
    {
        void Fill(Dictionary<int, double> into, IntPtr counter)
        {
            into.Clear();
            _query!.Each(counter, (name, v) => { int n = CpuTopology.Logical(name); if (n >= 0) into[n] = v; });
        }
        Fill(_threadClock, _coreClock);
        Fill(_threadBoost, _coreBoost);
        NominalMhz = _threadClock.Count == 0 ? 0 : _threadClock.Values.Max();
        // Compteurs d'énergie (milliwatts) : processeur entier « …_PKG », et chaque cœur « …_Core3_CORE » sur les Ryzen.
        double? package = null;
        _coreWatts.Clear();
        _query!.Each(_energy, (name, mw) =>
        {
            if (mw is < 0 or > 1_000_000) return;
            if (name.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase)) { package = (package ?? 0) + mw / 1000; return; }
            int c = name.LastIndexOf("_Core", StringComparison.Ordinal);
            if (c < 0 || !name.EndsWith("_CORE", StringComparison.Ordinal)) return;
            if (int.TryParse(name[(c + 5)..^5], out int core)) _coreWatts[core] = mw / 1000;
        });
        var cores = CpuTopology.Cores;
        double[]? watts = _coreWatts.Count == cores.Count ? _coreWatts.Values.ToArray() : null;
        var uses = new List<CoreUse>(cores.Count);
        foreach (var core in cores)
        {
            // Fréquence réelle : la nominale multipliée par la performance mesurée (au-dessus de 100 % en boost).
            double mhz = 0;
            foreach (int t in core.Threads) mhz = Math.Max(mhz, _threadClock.GetValueOrDefault(t) * _threadBoost.GetValueOrDefault(t, 100) / 100);
            uses.Add(new CoreUse(core, core.Threads.Select(t => _times.Load.GetValueOrDefault(t)).ToArray(), mhz, watts?[core.Index]));
        }
        int threads = 0, handles = 0;
        foreach (var r in _rows) { threads += r.Threads; handles += r.Handles; }
        return new CpuUse(_times.Total, uses.Count == 0 ? 0 : uses.Max(c => c.Mhz), CpuTemp.Value, CpuTemp.Status, package ?? App.Power.Last.Cpu,
            _times.Kernel, _times.Drivers, _query.One(_switches) ?? 0, _rows.Count(r => r.Pid != 0), threads, handles, uses);
    }

    // ───────────── Cartes graphiques ─────────────
    private List<GpuAdapter> _adapters = new();
    private readonly Dictionary<(int Adapter, int Engine), (string Kind, double Load)> _engineLoad = new();
    private readonly Dictionary<int, double> _programGpu = new();
    private readonly Dictionary<int, long> _programVram = new();
    private readonly Dictionary<(int Pid, int Adapter, int Engine), double> _programEngines = new();

    /// <summary>« 12 » dans « …pid_12_luid_… » ; −1 si absent.</summary>
    internal static int Number(ReadOnlySpan<char> instance, string after)
    {
        int i = instance.IndexOf(after);
        if (i < 0) return -1;
        var rest = instance[(i + after.Length)..];
        int end = 0;
        while (end < rest.Length && char.IsAsciiDigit(rest[end])) end++;
        return int.TryParse(rest[..end], out int n) ? n : -1;
    }

    /// <summary>Carte d'un compteur, d'après son identifiant « luid_0x00000000_0x00012277 » ; −1 si elle n'est pas suivie.</summary>
    internal static int AdapterOf(ReadOnlySpan<char> instance, IReadOnlyList<GpuAdapter> adapters)
    {
        int i = instance.IndexOf("luid_0x");
        if (i < 0 || instance.Length < i + 26) return -1;
        if (!uint.TryParse(instance.Slice(i + 7, 8), System.Globalization.NumberStyles.HexNumber, null, out uint high)
            || !uint.TryParse(instance.Slice(i + 18, 8), System.Globalization.NumberStyles.HexNumber, null, out uint low)) return -1;
        for (int k = 0; k < adapters.Count; k++) if (adapters[k].LuidLow == low && (uint)adapters[k].LuidHigh == high) return k;
        return -1;
    }

    /// <summary>Moteur d'une carte, en clair. Les noms viennent du pilote et changent d'une marque à l'autre.</summary>
    internal static string EngineKind(ReadOnlySpan<char> instance)
    {
        int i = instance.IndexOf("engtype_");
        var type = i < 0 ? default : instance[(i + 8)..];
        if (type.Contains("Decode", StringComparison.OrdinalIgnoreCase)) return "Décodage vidéo";
        if (type.Contains("Encode", StringComparison.OrdinalIgnoreCase)) return "Encodage vidéo";
        if (type.Contains("Codec", StringComparison.OrdinalIgnoreCase) || type.Contains("Video", StringComparison.OrdinalIgnoreCase)) return "Vidéo";
        if (type.Contains("Compute", StringComparison.OrdinalIgnoreCase) || type.Contains("Cuda", StringComparison.OrdinalIgnoreCase)) return "Calcul";
        if (type.Contains("Copy", StringComparison.OrdinalIgnoreCase)) return "Copie";
        return type.Contains("3D", StringComparison.OrdinalIgnoreCase) ? "3D" : "";
    }
    private static readonly string[] EngineOrder = ["3D", "Calcul", "Copie", "Décodage vidéo", "Encodage vidéo", "Vidéo"];

    private List<GpuUse> Gpus()
    {
        _engineLoad.Clear();
        _programEngines.Clear();
        _query!.Each(_engines, (name, value) =>
        {
            int adapter = AdapterOf(name, _adapters), engine = Number(name, "_eng_");
            if (adapter < 0 || engine < 0) return;
            if (!_engineLoad.TryGetValue((adapter, engine), out var e)) e = (EngineKind(name), 0);
            _engineLoad[(adapter, engine)] = (e.Kind, e.Load + Math.Max(0, value));
            if (value > 0) _programEngines[(Number(name, "pid_"), adapter, engine)] = _programEngines.GetValueOrDefault((Number(name, "pid_"), adapter, engine)) + value;
        });
        // Un programme : son moteur le plus occupé, comme le Gestionnaire des tâches.
        _programGpu.Clear();
        foreach (var (key, v) in _programEngines) _programGpu[key.Pid] = Math.Max(_programGpu.GetValueOrDefault(key.Pid), v);
        _programVram.Clear();
        _query.Each(_gpuPrograms, (name, v) => { int pid = Number(name, "pid_"); if (pid > 0) _programVram[pid] = _programVram.GetValueOrDefault(pid) + (long)v; });

        var dedicated = new long[_adapters.Count];
        var shared = new long[_adapters.Count];
        _query.Each(_gpuDedicated, (name, v) => { int k = AdapterOf(name, _adapters); if (k >= 0) dedicated[k] += (long)v; });
        _query.Each(_gpuShared, (name, v) => { int k = AdapterOf(name, _adapters); if (k >= 0) shared[k] += (long)v; });

        var readings = Amd.ReadCards();
        readings.AddRange(Nvml.ReadCards());
        var list = new List<GpuUse>();
        for (int k = 0; k < _adapters.Count; k++)
        {
            var a = _adapters[k];
            var engines = _engineLoad.Where(e => e.Key.Adapter == k && e.Value.Kind.Length > 0).GroupBy(e => e.Value.Kind)
                .Select(g => (Name: g.Key, Percent: Math.Min(100, g.Max(e => e.Value.Load)))).OrderBy(e => Array.IndexOf(EngineOrder, e.Name)).ToList();
            var r = readings.FirstOrDefault(x => x.Name.Trim().Equals(a.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (r != null) readings.Remove(r);   // deux cartes identiques : une mesure chacune
            r ??= new GpuReading(a.Name, Checkup.IsIntegrated(a), null, null, null, null, null, null, false, null, null, null, 0, "", null);
            // Charge : le moteur le plus occupé, d'après Windows, comme la jauge de l'accueil et le Gestionnaire des tâches. Le pilote
            // d'AMD ne compte pas la vidéo : il annoncerait 3 % ici et la jauge 22 %.
            list.Add(new GpuUse(a, r with
            {
                Usage = engines.Count > 0 ? engines.Max(e => e.Percent) : r.Usage,
                MemoryUsed = dedicated[k] > 0 ? dedicated[k] : r.MemoryUsed,
                MemoryTotal = a.Vram > 0 ? a.Vram : r.MemoryTotal,
            }, engines, shared[k]));
        }
        return list;
    }

    // ───────────── Mémoire ─────────────
    private MemoryUse Memory()
    {
        var (used, total) = SystemMonitor.ReadRam();
        long Bytes(IntPtr counter) => (long)(_query!.One(counter) ?? 0);
        long available = Bytes(_available), modified = Bytes(_modified), free = Bytes(_free);
        if (available <= 0) available = (long)(total - used);
        free = Math.Min(free, available);
        long compressed = _rows.Where(r => r.Name is "Memory Compression" or "MemCompression").Sum(r => r.PrivateBytes);
        return new MemoryUse((long)total, Math.Max(0, (long)total - available - modified), modified, available - free, free, compressed,
            Bytes(_committed), Bytes(_commitLimit), _query!.One(_pageFile), Bytes(_paged), Bytes(_nonpaged), _query.One(_pageReads) ?? 0);
    }

    // ───────────── Disques ─────────────
    private Dictionary<int, DiskUse> Disks()
    {
        var result = new Dictionary<int, DiskUse>();
        void Put(IntPtr counter, Func<DiskUse, double, DiskUse> set) => _query!.Each(counter, (name, v) =>
        {
            int space = name.IndexOf(' ');   // « 0 C: », « 1 D: E: » ; « _Total » est ignoré
            if (int.TryParse(space < 0 ? name : name[..space], out int index)) result[index] = set(result.GetValueOrDefault(index) ?? new DiskUse(0, 0, 0), v);
        });
        Put(_diskTime, (d, v) => d with { Milliseconds = v * 1000 });
        Put(_diskQueue, (d, v) => d with { Queue = v });
        Put(_diskOperations, (d, v) => d with { Operations = v });
        return result;
    }

    // ───────────── Réseau ─────────────
    private ActiveLink? _link;
    private NetworkInterface? _nic;
    private long _linkAt, _received, _sent;

    private NetworkUse? Network(double seconds)
    {
        try
        {
            // Quelle carte sort sur Internet : revu toutes les dix secondes (câble débranché, passage au Wi-Fi).
            if (_nic == null || Environment.TickCount64 - _linkAt > 10_000)
            {
                _linkAt = Environment.TickCount64;
                var link = NetworkService.Active();
                if (link?.Id != _link?.Id) seconds = 0;
                _link = link;
                _nic = link == null ? null : NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == link.Id);
            }
            if (_nic == null || _link == null) return null;
            var s = _nic.GetIPStatistics();
            double down = seconds > 0 ? Math.Max(0, s.BytesReceived - _received) / seconds : 0, up = seconds > 0 ? Math.Max(0, s.BytesSent - _sent) / seconds : 0;
            (_received, _sent) = (s.BytesReceived, s.BytesSent);
            return new NetworkUse(_link, down, up, s.BytesReceived, s.BytesSent);
        }
        catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { _nic = null; return null; }
    }

    // ───────────── Programmes ─────────────
    private readonly ProcessTable _table = new();
    private readonly List<ProcessRow> _rows = new();
    private readonly Dictionary<int, (long Cpu, long Transferred, string Name)> _previous = new();
    private readonly Dictionary<string, string?> _paths = new(StringComparer.OrdinalIgnoreCase);
    public const int Shown = 10;

    /// <summary>Les plus gourmands de chaque famille (processeur, mémoire, carte graphique, disque), regroupés par nom d'exécutable.</summary>
    private List<ProgramUse> Programs(double seconds)
    {
        var groups = new Dictionary<string, (int Count, double Cpu, long Memory, double Gpu, long Vram, double Disk, int Pid, long Heaviest)>(StringComparer.OrdinalIgnoreCase);
        double perSecond = seconds > 0 ? 100.0 / (seconds * 1e7 * Environment.ProcessorCount) : 0;
        foreach (var r in _rows)
        {
            if (r.Pid == 0) continue;
            double cpu = 0, disk = 0;
            if (seconds > 0 && _previous.TryGetValue(r.Pid, out var old) && old.Name == r.Name)
            {
                cpu = Math.Max(0, r.Cpu - old.Cpu) * perSecond;
                disk = Math.Max(0, r.Transferred - old.Transferred) / seconds;
            }
            var g = groups.GetValueOrDefault(r.Name);
            groups[r.Name] = (g.Count + 1, g.Cpu + cpu, g.Memory + r.PrivateBytes, g.Gpu + _programGpu.GetValueOrDefault(r.Pid), g.Vram + _programVram.GetValueOrDefault(r.Pid),
                g.Disk + disk, r.PrivateBytes >= g.Heaviest ? r.Pid : g.Pid, Math.Max(g.Heaviest, r.PrivateBytes));
        }
        var all = groups.ToList();
        var kept = all.OrderByDescending(g => g.Value.Cpu).Take(Shown)
            .Union(all.OrderByDescending(g => g.Value.Memory).Take(Shown))
            .Union(all.Where(g => g.Value.Gpu > 0 || g.Value.Vram > 0).OrderByDescending(g => g.Value.Gpu).ThenByDescending(g => g.Value.Vram).Take(Shown))
            .Union(all.Where(g => g.Value.Disk > 0).OrderByDescending(g => g.Value.Disk).Take(Shown));
        var list = new List<ProgramUse>();
        foreach (var (name, g) in kept)
        {
            if (!_paths.TryGetValue(name, out string? path)) _paths[name] = path = g.Pid > 4 ? ProcessUtil.GetPath(g.Pid) : null;
            list.Add(new ProgramUse(name, path, g.Count, Math.Min(100, g.Cpu), g.Memory, Math.Min(100, g.Gpu), g.Vram, g.Disk));
        }
        return list;
    }

    public void Dispose()
    {
        _interval = 0;
        _timer?.Dispose();
        CpuTemp.Stop("monitoring");
    }
}
