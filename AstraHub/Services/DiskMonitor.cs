using System.Diagnostics;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Suivi des disques : activité chaque seconde (compteurs « PhysicalDisk » de Windows), espace et santé
/// toutes les cinq secondes (journal SMART du disque, lecture seule).
/// </summary>
public sealed class DiskMonitor : IDisposable
{
    public record Activity(double ActivePercent, double ReadPerSec, double WritePerSec);
    public record Snapshot(IReadOnlyList<DiskInfo> Disks, IReadOnlyDictionary<int, Activity> Activity);

    public event Action<Snapshot>? Updated;
    public Snapshot Last { get; private set; } = new(new List<DiskInfo>(), new Dictionary<int, Activity>());

    private Timer? _timer;
    private int _busy, _tick;
    private List<DiskInfo> _disks = new();
    private PerformanceCounterCategory? _category;
    private Dictionary<string, CounterSample> _previous = new();
    private bool _countersUnavailable;

    public void Start() => _timer ??= new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);

    private int _interval;
    private DateTime _lastHealth;

    /// <summary>Cadence des mesures (0 : arrêtées). Seuls l'accueil et le Monitoring affichent les disques.</summary>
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
            // Espace et santé (journal SMART interrogé sur chaque disque) : toutes les 30 secondes suffisent.
            if (_tick++ == 0 || DateTime.UtcNow - _lastHealth > TimeSpan.FromSeconds(30)) { _disks = Disks.Read(); _lastHealth = DateTime.UtcNow; }
            Last = new Snapshot(_disks, ReadActivity());
            Updated?.Invoke(Last);
        }
        catch (Exception e) { Log.Error("Moniteur de disques", e); }
        finally { _busy = 0; }
    }

    /// <summary>Activité par numéro de disque. Les instances se nomment « 0 C: », « 1 D: E: »…</summary>
    private Dictionary<int, Activity> ReadActivity()
    {
        var result = new Dictionary<int, Activity>();
        if (_countersUnavailable) return result;
        try
        {
            if (_category == null)
            {
                if (!PerformanceCounterCategory.Exists("PhysicalDisk")) { _countersUnavailable = true; return result; }
                _category = new PerformanceCounterCategory("PhysicalDisk");
            }
            var data = _category.ReadCategory();
            var now = new Dictionary<string, CounterSample>();
            double Value(string counter, string instance)
            {
                if (!data.Contains(counter) || data[counter]![instance] is not InstanceData item) return 0;
                string key = counter + "|" + instance;
                now[key] = item.Sample;
                if (!_previous.TryGetValue(key, out var old)) return double.NaN;
                double v = CounterSample.Calculate(old, item.Sample);
                return double.IsNaN(v) || double.IsInfinity(v) ? 0 : v;
            }
            if (!data.Contains("% Idle Time")) { _countersUnavailable = true; return result; }
            foreach (InstanceData inst in data["% Idle Time"]!.Values)
            {
                string name = inst.InstanceName;
                int space = name.IndexOf(' ');
                if (!int.TryParse(space < 0 ? name : name[..space], out int index)) continue;   // ignore « _Total »
                double idle = Value("% Idle Time", name), read = Value("Disk Read Bytes/sec", name), write = Value("Disk Write Bytes/sec", name);
                if (double.IsNaN(idle)) continue;   // première mesure : pas encore de référence
                result[index] = new Activity(Math.Clamp(100 - idle, 0, 100), Math.Max(0, double.IsNaN(read) ? 0 : read), Math.Max(0, double.IsNaN(write) ? 0 : write));
            }
            _previous = now;
        }
        catch (Exception e)
        {
            Log.Error("Compteurs de disque", e);
            _countersUnavailable = true;
        }
        return result;
    }

    public void Dispose() => _timer?.Dispose();
}
