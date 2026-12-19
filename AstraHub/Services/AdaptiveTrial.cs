namespace AstraHub.Services;

internal enum BoostAction { None, Focus, Background, Plan }

// Une instance par processus de jeu. Aucun score n'est transféré entre deux lancements.
internal sealed class AdaptiveTrial
{
    internal readonly record struct Sample(double Fps, double Low, double Cpu, double Gpu)
    {
        internal bool Valid => Fps is >= 15 and < 5000 && Low > 0 && Low <= Fps * 1.1 &&
                               Cpu is >= 0 and <= 100 && Gpu is > 0 and <= 100;
    }

    private readonly Queue<BoostAction> _pending;
    private readonly List<Sample> _samples = new(6);
    private readonly List<Sample> _blocks = new(5);
    private Sample _accepted;
    private bool _ordered;
    private int _unstable;
    internal BoostAction Desired { get; private set; }
    internal bool Confirmed { get; private set; }
    internal bool Finished { get; private set; }
    internal bool RetryLater { get; private set; }
    internal string Status { get; private set; } = "Observation du jeu";
    internal string Diagnosis { get; private set; } = "";

    internal AdaptiveTrial(IEnumerable<BoostAction> options) => _pending = new(options);

    internal static string Name(BoostAction action) => action switch
    {
        BoostAction.Focus => "Alimentation du jeu",
        BoostAction.Background => "Applications en retrait",
        BoostAction.Plan => "Plan Super Boost",
        _ => "Référence"
    };

    private static double Ratio(double x, double y) => Math.Max(x, y) / Math.Min(x, y);
    private static bool Comparable(Sample x, Sample y) =>
        Ratio(x.Fps, y.Fps) <= 1.03 && Ratio(x.Low, y.Low) <= 1.08 &&
        Math.Abs(x.Gpu - y.Gpu) <= 8 && Math.Abs(x.Cpu - y.Cpu) <= 12;

    // Deux passages avec le même gain, chacun meilleur que ses deux témoins.
    // Une hausse du débit ne compense pas une baisse du 1 % low.
    private static (bool Fps, bool Low) Gain(Sample a, Sample b, Sample c)
    {
        double fps = b.Fps / Math.Max(a.Fps, c.Fps), low = b.Low / Math.Max(a.Low, c.Low);
        return (fps >= 1.03 && low >= .99, low >= 1.05 && fps >= .99);
    }

    internal void Reject(string why)
    {
        Confirmed = false;
        if (_pending.TryDequeue(out var tried)) why = Name(tried) + " · " + why;
        Desired = BoostAction.None;
        _samples.Clear();
        _blocks.Clear();
        Finished = _pending.Count == 0;
        Status = why + (Finished ? " · aucun réglage retenu" : " · nouvelle référence");
    }

    internal void Stop(string reason, bool retry = false)
    {
        RetryLater = retry;
        Desired = BoostAction.None;
        Finished = true;
        Confirmed = false;
        Status = reason;
    }

    internal void Observe(Sample s)
    {
        if (Finished) return;
        if (!s.Valid) { Stop("Mesure indisponible"); return; }
        if (Confirmed && (s.Fps < _accepted.Fps * .9 || s.Low < _accepted.Low * .8))
        { Stop("Baisse détectée · retour à la référence", retry: true); return; }
        if (Desired != BoostAction.None && !Confirmed && _blocks.Count > 0 &&
            (s.Fps < _blocks[^1].Fps * .9 || s.Low < _blocks[^1].Low * .8))
        { Reject("baisse détectée"); return; }
        _samples.Add(s);
        if (_samples.Count < 6) return;
        var m = new Sample(_samples.Average(x => x.Fps), _samples.Average(x => x.Low),
            _samples.Average(x => x.Cpu), _samples.Average(x => x.Gpu));
        bool stable = _samples.All(x => Ratio(x.Fps, m.Fps) <= 1.06 && Ratio(x.Low, m.Low) <= 1.18);
        int saturated = _samples.Count(x => x.Gpu >= 97);
        _samples.Clear();
        if (Confirmed)
        {
            if (!stable || !Comparable(m, _accepted)) Stop("Charge modifiée · retour à la référence", retry: true);
            return;
        }
        if (!stable)
        {
            if (_blocks.Count > 0) Reject("scène instable");
            else if (++_unstable >= 4) Stop("Scène trop variable · aucun réglage retenu", retry: true);
            else Status = "Recherche d’une scène stable";
            return;
        }
        if (_blocks.Count == 0)
        {
            Diagnosis = saturated >= 5 ? "GPU très chargé" : m.Cpu >= 90 && m.Gpu < 85
                ? "CPU très chargé, marge GPU" : "Limite incertaine";
            if (saturated >= 5) { Status = "Essais CPU suspendus"; return; }
            if (!_ordered && m.Cpu >= 90 && _pending.Contains(BoostAction.Background))
                while (_pending.Peek() != BoostAction.Background) _pending.Enqueue(_pending.Dequeue());
            _ordered = true;
        }
        if (!_pending.TryPeek(out var action)) { Stop("Aucune option éligible"); return; }
        _blocks.Add(m);
        if (_blocks.Count % 2 == 0)
        {
            Desired = BoostAction.None;
            Status = Name(action) + " · contrôle sans réglage";
            return;
        }
        if (_blocks.Count >= 3)
        {
            if (!Comparable(_blocks[0], m)) { Reject("témoins différents"); return; }
            var first = Gain(_blocks[0], _blocks[1], _blocks[2]);
            if (!first.Fps && !first.Low) { Reject("gain insuffisant"); return; }
            if (_blocks.Count == 5)
            {
                var second = Gain(_blocks[2], _blocks[3], m);
                bool fps = first.Fps && second.Fps;
                if (!Comparable(_blocks[2], m) || !Comparable(_blocks[1], _blocks[3]) ||
                    !(fps || first.Low && second.Low)) { Reject("gain non reproduit"); return; }
                _accepted = _blocks[3];
                Desired = action;
                Confirmed = true;
                Status = Name(action) + " · gain répété sur " + (fps ? "les FPS" : "le 1 % low");
                return;
            }
        }
        Desired = action;
        Status = Name(action) + (_blocks.Count == 1 ? " · essai 1/2" : " · essai 2/2");
    }
}
