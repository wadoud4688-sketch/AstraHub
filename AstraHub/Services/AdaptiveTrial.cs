namespace AstraHub.Services;

/// <summary>
/// Réglages essayés pendant la partie. L'alimentation du jeu et le retrait des applications de fond n'en font pas partie : ils
/// ne coûtent rien et servent au moment où le processeur sature, ce qu'un essai fait à un autre moment ne verrait pas.
/// </summary>
internal enum BoostAction { None, Plan, GpuPower }

/// <summary>
/// Essais du Super Boost adaptatif pendant une partie. Un réglage à la fois est coupé et remis par petits blocs (2 s de repos,
/// 6 s de mesure) ; chaque bloc « avec » est comparé à ses deux voisins « sans », ce qui efface les changements de scène. Les
/// écarts s'accumulent jusqu'à ce que la réponse soit nette : gardé, écarté, ou encore indécis à la fin de la partie (les
/// écarts déjà mesurés resservent alors à la partie suivante). Un réglage gardé reste en place pendant l'essai des suivants.
/// </summary>
internal sealed class AdaptiveTrial
{
    internal readonly record struct Sample(double Fps, double Low, double Cpu, double Gpu)
    {
        internal bool Valid => Fps is >= 15 and < 5000 && Low > 0 && Low <= Fps * 1.1 &&
                               Cpu is >= 0 and <= 100 && Gpu is > 0 and <= 100;
    }

    internal enum Answer { Open, Kept, Dropped }

    /// <summary>Ce qu'on sait d'un réglage : écarts mesurés (logarithmes) sur les FPS et le 1 % low.</summary>
    internal sealed class Evidence(BoostAction action)
    {
        internal BoostAction Action { get; } = action;
        internal List<double> Fps { get; init; } = new();
        internal List<double> Low { get; init; } = new();
        internal Answer Answer { get; set; }
        /// <summary>Gain retenu, en pour cent, et ce qu'il concerne.</summary>
        internal double Gain => 100 * (Math.Exp(Mean(OnLow ? Low : Fps)) - 1);
        internal bool OnLow { get; set; }
    }

    internal const int Rest = 2, Measure = 6, MinPairs = 6, MaxPairs = 40;
    /// <summary>Le pilote met plus de temps à prendre un réglage de la carte : moins d'allers-retours, mesures plus longues.</summary>
    internal const int MeasureCard = 10;
    /// <summary>
    /// Certitude demandée (erreurs types) pour garder un réglage, et gain minimal qui vaut la peine. Le 1 % low bouge beaucoup
    /// d'un bloc à l'autre : il faut plus de comparaisons et plus de certitude (réglé sur 29 vraies parties, voir PERFORMANCE.md).
    /// </summary>
    private const double Sure = 3.0, SureLow = 4.0, MinFps = .004, MinLow = .01;
    private const int MinPairsLow = 12;

    /// <summary>Charge de la carte sous laquelle un réglage de la carte ne peut rien changer (menu, limite d'images, processeur).</summary>
    private const double Busy = 95;

    private readonly List<Evidence> _queue;
    private readonly List<Evidence> _done = new();
    private readonly List<Sample> _block = new(Measure);
    private int _rest = Rest;
    private bool _on;
    private (double Fps, double Low, double Gpu)? _before, _with;
    private int _saturated, _cpuBound, _seen;

    internal AdaptiveTrial(IEnumerable<BoostAction> options) : this(options.Select(o => new Evidence(o))) { }

    /// <summary>Réglages à essayer, avec ce que les parties précédentes ont déjà mesuré.</summary>
    internal AdaptiveTrial(IEnumerable<Evidence> options)
    {
        var all = options.ToList();
        _done.AddRange(all.Where(e => e.Answer != Answer.Open));
        _queue = all.Where(e => e.Answer == Answer.Open).ToList();
    }

    internal static bool Card(BoostAction action) => action == BoostAction.GpuPower;

    /// <summary>Premier réglage essayable maintenant : ceux de la carte attendent une scène où elle est au maximum.</summary>
    private Evidence? Current => _started ? _queue.FirstOrDefault(e => !Card(e.Action) || GpuBound) : null;
    private Evidence? _trying;
    private bool _started;
    /// <summary>Réglage en cours d'essai (None : rien à essayer pour l'instant).</summary>
    internal BoostAction Trying => _trying?.Action ?? BoostAction.None;
    internal bool Finished => _queue.Count == 0;
    /// <summary>Réglages à appliquer maintenant : ceux qui sont gardés, plus celui qu'on essaie pendant ses blocs « avec ».</summary>
    internal IEnumerable<BoostAction> Desired => _done.Where(e => e.Answer == Answer.Kept).Select(e => e.Action).Concat(_on && _trying != null ? [_trying.Action] : []);
    internal IReadOnlyList<Evidence> Decided => _done;
    internal IEnumerable<Evidence> All => _done.Concat(_queue);

    /// <summary>Ce qui limite le jeu, d'après les relevés de la partie.</summary>
    internal bool GpuBound => _seen >= 8 && _saturated * 10 >= _seen * 6;
    internal bool CpuBound => _seen >= 8 && _cpuBound * 10 >= _seen * 6;
    internal string Diagnosis => _seen < 8 ? "" : GpuBound ? "carte graphique au maximum" : CpuBound ? "processeur au maximum" : "ni carte ni processeur au maximum";

    internal string Status
    {
        get
        {
            var kept = _done.Where(e => e.Answer == Answer.Kept).ToList();
            string have = kept.Count == 0 ? "" : string.Join(", ", kept.Select(e => $"{Name(e.Action)} {Percent(e)}"));
            if (Finished) return have.Length > 0 ? have : "aucun réglage n’apporte de gain ici";
            string now = !_started ? "observation du jeu" : _trying == null ? "en attente d’une scène plus lourde pour la carte"
                : $"essai · {Name(_trying.Action)} ({(_trying.Fps.Count < MinPairs ? $"{_trying.Fps.Count}/{MinPairs}" : "vérification")})";
            return have.Length > 0 ? have + " · " + now : now;
        }
    }

    internal static string Percent(Evidence e) => $"{(e.Gain >= 0 ? "+" : "−")}{Math.Abs(e.Gain):0.0} %" + (e.OnLow ? " de 1 % low" : "");

    internal static string Name(BoostAction action) => action switch
    {
        BoostAction.Plan => "Plan Super Boost",
        BoostAction.GpuPower => "Puissance de la carte",
        _ => "Référence"
    };

    private static double Mean(List<double> values)
    {
        if (values.Count == 0) return 0;
        // Extrêmes retirés des deux côtés : une explosion ou un chargement ne décide pas à la place du reste.
        int cut = values.Count / 8;
        return values.Order().Skip(cut).Take(values.Count - 2 * cut).Average();
    }

    private static double Error(List<double> values)
    {
        if (values.Count < 2) return double.PositiveInfinity;
        double mean = values.Average();
        return Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1) / values.Count);
    }

    /// <summary>
    /// Réponse d'après les écarts mesurés. Un gain de FPS ne rachète pas une baisse du 1 % low, et l'inverse non plus.
    /// </summary>
    internal static Answer Judge(Evidence e)
    {
        if (e.Fps.Count < MinPairs) return Answer.Open;
        double fps = Mean(e.Fps), fpsError = Error(e.Fps), low = Mean(e.Low), lowError = Error(e.Low);
        // Peu de comparaisons : leur dispersion est elle-même mal connue, il en faut plus pour être aussi sûr.
        double few = 1.0 / (e.Fps.Count - 1);
        if (fps - Sure * (1 + 2 * few) * fpsError >= MinFps && low > -MinLow) { e.OnLow = false; return Answer.Kept; }
        if (e.Low.Count >= MinPairsLow && low - SureLow * (1 + 4 * few) * lowError >= MinLow && fps > -MinFps) { e.OnLow = true; return Answer.Kept; }
        bool noFps = fps + 2 * fpsError < .01, noLow = low + 2 * lowError < .03;
        return noFps && noLow || e.Fps.Count >= MaxPairs ? Answer.Dropped : Answer.Open;
    }

    /// <summary>Réglage impossible pour cette partie (refusé par Windows ou le pilote, carte trop chaude) : retiré, sans verdict.</summary>
    internal void Remove(BoostAction action)
    {
        _queue.RemoveAll(e => e.Action == action);
        _done.RemoveAll(e => e.Action == action);
        Restart();
    }

    /// <summary>Pause (menu Windows, autre réglage en mouvement) : la chaîne de blocs repart, les écarts acquis restent.</summary>
    internal void Restart()
    {
        _block.Clear();
        _before = _with = null;
        _trying = null;
        _on = false;
        _rest = Rest;
    }

    /// <summary>Un relevé par seconde.</summary>
    internal void Observe(Sample s)
    {
        if (!s.Valid) { Restart(); return; }
        // Mémoire courte : ce qui limite le jeu maintenant, pas il y a dix minutes.
        if (_seen >= 60) { _seen /= 2; _saturated /= 2; _cpuBound /= 2; }
        _seen++;
        if (s.Gpu >= 97) _saturated++;
        else if (s.Cpu >= 90 && s.Gpu < 85) _cpuBound++;
        if (Finished) return;
        if (!_started)
        {
            if (_seen < 8) return;
            _started = true;
            Order();
        }
        if (_trying == null)
        {
            _trying = Current;
            if (_trying == null) return;
        }
        if (_rest > 0) { _rest--; return; }
        _block.Add(s);
        if (_block.Count < (Card(_trying.Action) ? MeasureCard : Measure)) return;
        (double Fps, double Low, double Gpu) m = (Math.Log(_block.Average(x => x.Fps)), Math.Log(_block.Average(x => x.Low)), _block.Average(x => x.Gpu));
        _block.Clear();
        _rest = Rest;
        if (_on) { _with = m; _on = false; return; }
        if (_before is { } a && _with is { } b)
        {
            // Témoins trop différents : la scène a changé. Carte pas au maximum : son réglage ne pouvait rien donner.
            bool idle = Card(_trying.Action) && Math.Min(b.Gpu, Math.Min(a.Gpu, m.Gpu)) < Busy;
            if (idle && !GpuBound) { Restart(); return; }
            if (!idle && Math.Abs(a.Fps - m.Fps) <= .06)
            {
                var e = _trying;
                e.Fps.Add(b.Fps - (a.Fps + m.Fps) / 2);
                e.Low.Add(b.Low - (a.Low + m.Low) / 2);
                e.Answer = Judge(e);
                if (e.Answer != Answer.Open)
                {
                    _queue.Remove(e);
                    _done.Add(e);
                    Order();
                    Restart();   // le suivant part d'une référence neuve, avec le réglage gardé en place
                    return;
                }
            }
        }
        _before = m;
        _with = null;
        _on = true;
    }

    /// <summary>Ce qui a le plus de chances d'agir passe d'abord : la carte quand elle est au maximum, le processeur sinon.</summary>
    private void Order()
    {
        var sorted = _queue.OrderBy(e => Card(e.Action) == GpuBound ? 0 : 1).ThenByDescending(e => e.Fps.Count).ToList();
        _queue.Clear();
        _queue.AddRange(sorted);
    }
}
