namespace AstraHub.Core;

/// <summary>La minuterie reste arrêtée jusqu'à la première demande. Une demande survenue pendant
/// la lecture des parties ne doit jamais être annulée par un relevé déjà périmé.</summary>
internal sealed class SamplingGate(Action<bool> schedule)
{
    private readonly object _gate = new();
    private int _clients, _generation;
    private bool _running;

    public int Generation { get { lock (_gate) return _generation; } }

    public void Attach()
    {
        lock (_gate)
        {
            ++_generation;
            _running = true;
            schedule(true);
        }
    }

    public void Wake(bool client = false)
    {
        lock (_gate)
        {
            if (client) ++_clients;
            ++_generation;
            if (_running) return;
            _running = true;
            schedule(true);
        }
    }

    public void Release()
    {
        lock (_gate) { if (_clients > 0) --_clients; }
    }

    public bool ShouldSample(int generation, bool enabled, bool playing)
    {
        lock (_gate)
        {
            if (enabled && (_clients > 0 || playing)) return true;
            if (_running && generation == _generation)
            {
                _running = false;
                schedule(false);
            }
            return false;
        }
    }
}

/// <summary>Une seule demande à reprendre après la partie, même après plusieurs changements de ROM.</summary>
internal sealed class DeferredScan
{
    private bool _full;
    public bool? Request(bool full, bool playing)
    {
        _full |= full;
        if (playing) return null;
        bool runFull = _full;
        _full = false;
        return runFull;
    }
}
