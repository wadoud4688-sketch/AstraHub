using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Suivi des disques : activité chaque seconde (compteurs que Windows tient pour chaque disque), espace et santé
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
    private readonly Dictionary<int, Disks.DiskTimes> _previous = new();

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
            Last = new Snapshot(_disks, ReadActivity(_disks.Select(d => d.Index)));
            Updated?.Invoke(Last);
        }
        catch (Exception e) { Log.Error("Moniteur de disques", e); }
        finally { _busy = 0; }
    }

    /// <summary>Activité par numéro de disque depuis le relevé précédent ; rien au premier.</summary>
    internal Dictionary<int, Activity> ReadActivity(IEnumerable<int> disks)
    {
        var result = new Dictionary<int, Activity>();
        foreach (int index in disks)
        {
            if (Disks.Times("PhysicalDrive" + index) is not { } now) { _previous.Remove(index); continue; }
            if (_previous.TryGetValue(index, out var before) && now.Since(before) is { } s) result[index] = new Activity(s.Active, s.Read, s.Written);
            _previous[index] = now;
        }
        return result;
    }

    public void Dispose() => _timer?.Dispose();
}
