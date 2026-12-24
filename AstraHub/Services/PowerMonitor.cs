using System.Diagnostics;
using System.Runtime.InteropServices;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Consommation du PC. Mesuré : processeur (compteurs d'énergie RAPL de Windows), carte graphique (pilote AMD ou NVIDIA),
/// batterie d'un portable débranché. Estimé, et affiché comme tel : le reste du PC (carte mère, RAM, disques,
/// ventilateurs) et la puissance à la prise (rendement de l'alimentation). Une alimentation ordinaire n'a aucun capteur
/// lisible : son total ne peut pas être mesuré par un logiciel.
/// </summary>
public sealed class PowerMonitor : IDisposable
{
    /// <param name="Cpu">Processeur (W), null si non mesurable.</param>
    /// <param name="Gpu">Cartes graphiques dédiées (W), null si non mesurable.</param>
    /// <param name="GpuBoard">La mesure couvre la carte entière (sinon : la puce seule).</param>
    /// <param name="HasGpu">Une carte graphique dédiée est présente.</param>
    /// <param name="Rest">Reste du PC (W), estimé.</param>
    /// <param name="Battery">Puissance totale mesurée sur la batterie (W), portable débranché.</param>
    public record Snapshot(double? Cpu, double? Gpu, bool GpuBoard, bool HasGpu, double Rest, double? Battery)
    {
        /// <summary>Le processeur et la carte graphique dédiée (s'il y en a une) sont mesurés.</summary>
        public bool Complete => Cpu != null && (!HasGpu || Gpu != null);
        /// <summary>Puissance fournie par l'alimentation au PC (W).</summary>
        public double Load => Battery ?? (Cpu ?? 0) + (Gpu ?? 0) + Rest;
        /// <summary>Au moins une vraie mesure : avant, il n'y a rien à montrer.</summary>
        public bool Known => Battery != null || Cpu != null || Gpu != null;
        /// <summary>Charge en watts ; « ≥ » quand un composant n'est pas mesuré.</summary>
        public string LoadText => !Known ? "—" : (Battery == null && !Complete ? "≥ " : "") + $"{Load:0}";
        /// <summary>Plus de 90 % de la puissance de l'alimentation (0 : inconnue).</summary>
        public bool TooHigh(int psu) => psu > 0 && Load > psu * 0.9;
    }

    public event Action<Snapshot>? Updated;
    public Snapshot Last { get; private set; } = new(null, null, false, false, 0, null);
    private readonly object _readGate = new();
    private long _sampledAt;
    private Snapshot? _sample;

    // Le journal interroge la puissance toutes les dix secondes. Réutiliser le relevé
    // d'écran uniquement s'il est récent et que sa charge totale est exploitable.
    internal static bool UsableForJournal(Snapshot sample, long ageMs) =>
        ageMs is >= 0 and <= 1000 && (sample.Complete || sample.Battery != null);

    internal Snapshot ReadForJournal() => ReadShared(journal: true);

    private Snapshot ReadShared(bool journal)
    {
        lock (_readGate)
        {
            long age = Environment.TickCount64 - _sampledAt;
            if (_sample != null && UsableForJournal(_sample, age) && (journal || age < 200))
                return _sample;
            _sample = ReadSensors();
            _sampledAt = Environment.TickCount64;
            return _sample;
        }
    }
    /// <summary>Plus forte charge vue depuis l'ouverture d'AstraHub (pendant l'affichage de l'accueil ou du Monitoring).</summary>
    public double Peak { get; private set; }

    private Timer? _timer;
    private int _busy, _interval, _waiting;
    private PdhQuery? _energy;
    private IntPtr _energyCounter, _timeCounter;
    private bool _noEnergy, _noNvidia;
    private Dictionary<string, (double Energy, double Time)> _previous = new();
    private static double? _rest;

    public void Start() => _timer ??= new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);

    /// <summary>Cadence des mesures (0 : arrêtées). Seuls l'accueil et le Monitoring les affichent.</summary>
    public void SetInterval(int ms)
    {
        if (_timer == null || ms == _interval) return;
        _interval = ms;
        if (ms <= 0) _timer.Change(Timeout.Infinite, Timeout.Infinite);
        else _timer.Change(0, ms);
    }

    private void Tick(object? _)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var s = Read();
            // Première lecture du compteur : pas encore de différence à calculer.
            if (s.Cpu == null && s.Battery == null && !_noEnergy && _waiting++ < 2) return;
            if (s.Cpu != null) _waiting = 0;
            Last = s;
            if (s.Cpu != null && s.Load > Peak) Peak = s.Load;
            Updated?.Invoke(s);
        }
        catch (Exception e) { Log.Error("Consommation", e); }
        finally { _busy = 0; }
    }

    public Snapshot Read() => ReadShared(journal: false);

    private Snapshot ReadSensors()
    {
        var (cpu, ram) = ReadCpu();
        var (amdWatts, amdBoard, amdCards) = Amd.ReadPower();
        var (nvWatts, nvCards) = ReadNvidia();
        double? gpu = amdWatts == null && nvWatts == null ? null : (amdWatts ?? 0) + (nvWatts ?? 0);
        // Carte dédiée présente mais non mesurée (Intel Arc, pilote absent) : la charge totale serait fausse, on le dit.
        bool has = amdCards + nvCards > 0 || gpu == null && DedicatedUnmeasured;
        return new(cpu, gpu, amdWatts == null || amdBoard, has, EstimateRest() + (ram ?? 0), ReadBattery());
    }

    // ───────────── Processeur ─────────────
    /// <summary>Processeur et, sur certains PC Intel, mémoire : énergie cumulée entre deux lectures, en watts.</summary>
    private (double? Cpu, double? Ram) ReadCpu()
    {
        if (_noEnergy) return (null, null);
        try
        {
            if (_energy == null)
            {
                _energy = new PdhQuery();
                _energyCounter = _energy.Add(@"\Energy Meter(*)\Energy");
                _timeCounter = _energy.Add(@"\Energy Meter(*)\Time");
                if (_energyCounter == IntPtr.Zero || _timeCounter == IntPtr.Zero) { _noEnergy = true; _energy.Dispose(); return (null, null); }
            }
            if (!_energy.Collect()) return (null, null);
            double? cpu = null, ram = null;
            var times = new Dictionary<string, double>();
            var now = new Dictionary<string, (double, double)>();
            _energy.Each(_timeCounter, (name, ms) => times[name.ToString()] = ms);
            _energy.Each(_energyCounter, (instance, value) =>
            {
                string name = instance.ToString();
                bool pkg = name.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase), dram = name.EndsWith("_DRAM", StringComparison.OrdinalIgnoreCase);
                if (!pkg && !dram || !times.TryGetValue(name, out double time)) return;
                now[name] = (value, time);
                if (!_previous.TryGetValue(name, out var old)) return;
                double ms = time - old.Time, energy = value - old.Energy;
                if (ms is <= 0 or > 15000 || energy < 0) return;   // reprise après une pause : la moyenne de la pause ne dit rien de l'instant
                double watts = energy * 3.6e-9 / (ms / 1000);   // picowattheures → joules → watts
                if (watts > 1000) return;
                if (pkg) cpu = (cpu ?? 0) + watts; else ram = (ram ?? 0) + watts;
            });
            _previous = now;
            if (now.Count == 0) _noEnergy = true;
            return (cpu, ram);
        }
        catch (Exception e)
        {
            Log.Error("Compteurs d'énergie", e);
            _noEnergy = true;
            return (null, null);
        }
    }

    // ───────────── NVIDIA (NVML, installée avec le pilote) ─────────────
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] private static extern int NvmlInit();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")] private static extern int NvmlCount(out uint count);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] private static extern int NvmlHandle(uint index, out IntPtr device);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] private static extern int NvmlPower(IntPtr device, out uint milliwatts);

    private IntPtr[]? _nvidia;

    private (double? Watts, int Cards) ReadNvidia()
    {
        if (_noNvidia) return (null, 0);
        try
        {
            if (_nvidia == null)
            {
                if (NvmlInit() != 0 || NvmlCount(out uint n) != 0 || n == 0) { _noNvidia = true; return (null, 0); }
                _nvidia = Enumerable.Range(0, (int)n).Select(i => NvmlHandle((uint)i, out IntPtr h) == 0 ? h : IntPtr.Zero).Where(h => h != IntPtr.Zero).ToArray();
            }
            double? watts = null;
            foreach (IntPtr device in _nvidia) if (NvmlPower(device, out uint mw) == 0) watts = (watts ?? 0) + mw / 1000.0;
            return (watts, _nvidia.Length);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { _noNvidia = true; return (null, 0); }
    }

    private static bool DedicatedUnmeasured => App.Sys.GpuName is string g && (g.Contains("Arc", StringComparison.Ordinal) && g.Contains("Intel", StringComparison.OrdinalIgnoreCase)
        || g.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || g.Contains("Radeon RX", StringComparison.OrdinalIgnoreCase));

    // ───────────── Batterie (portable débranché : total réel) ─────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct BatteryState
    {
        public byte AcOnLine, BatteryPresent, Charging, Discharging;
        public byte Spare1, Spare2, Spare3, Tag;
        public uint MaxCapacity, RemainingCapacity;
        public int Rate;
        public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
    }
    [DllImport("powrprof.dll")] private static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, out BatteryState output, uint outputLength);

    private static double? ReadBattery() =>
        CallNtPowerInformation(5, IntPtr.Zero, 0, out BatteryState b, (uint)Marshal.SizeOf<BatteryState>()) == 0 && b.BatteryPresent != 0 && b.Discharging != 0 && b.Rate < 0 && b.Rate != int.MinValue
            ? -b.Rate / 1000.0 : null;

    // ───────────── Reste du PC (estimation) ─────────────
    /// <summary>
    /// Carte mère et ses circuits, RAM, disques, ventilateurs et USB : moyennes usuelles d'un PC fixe, d'après ce qui est
    /// installé (24 W de carte mère, 6 W pour deux barrettes, 10 W de ventilation et USB, 4 W par SSD, 7 W par disque dur).
    /// </summary>
    private static double EstimateRest()
    {
        if (_rest is double known) return known;
        double watts = 24 + 10 + 2 * 3;
        try
        {
            var disks = App.Disk.Last.Disks;
            if (disks.Count == 0) return watts + 4;   // disques pas encore lus : estimation provisoire
            watts += disks.Sum(d => d.IsSsd ? 4 : 7);
            _rest = watts;
        }
        catch (Exception e) { Log.Error("Consommation / estimation", e); }
        return watts;
    }

    // ───────────── Alimentation ─────────────
    /// <summary>Rendement typique (230 V) selon la certification et le taux de charge.</summary>
    public static double Efficiency(string rating, double load)
    {
        // Seuils 80 PLUS à 20, 50 et 100 % de charge ; en dessous de 20 %, le rendement chute.
        var (at20, at50, at100) = rating switch
        {
            "titanium" => (0.94, 0.96, 0.91), "platinum" => (0.92, 0.94, 0.90), "gold" => (0.90, 0.92, 0.89), "silver" => (0.87, 0.90, 0.87),
            "bronze" => (0.85, 0.88, 0.85), _ => (0.82, 0.85, 0.82),
        };
        double Mix(double a, double b, double t) => a + (b - a) * Math.Clamp(t, 0, 1);
        return load < 0.2 ? Mix(at20 - 0.10, at20, load / 0.2) : load < 0.5 ? Mix(at20, at50, (load - 0.2) / 0.3) : Mix(at50, at100, (load - 0.5) / 0.5);
    }

    /// <summary>Puissance prise au mur (W), estimée. Puissance de l'alimentation inconnue : rendement à mi-charge.</summary>
    public static double Wall(double load, PowerOptions o) => load / Efficiency(o.Rating, o.PsuWatts > 0 ? load / o.PsuWatts : 0.35);

    public void Dispose() => _timer?.Dispose();
}
