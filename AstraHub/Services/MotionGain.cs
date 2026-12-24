namespace AstraHub.Services;

/// <summary>Images gagnées ou perdues quand la vue bouge vite, par rapport aux moments immobiles voisins.</summary>
public sealed class MotionResult
{
    /// <summary>Mouvements comparés.</summary>
    public int Moves { get; set; }
    /// <summary>Images par seconde en plus pendant le mouvement (%), et marge de cette mesure.</summary>
    public double Percent { get; set; }
    public double Margin { get; set; }

    /// <summary>Deux mesures du même jeu dans le même état : la plus précise pèse le plus.</summary>
    internal static MotionResult? Merge(MotionResult? a, MotionResult? b)
    {
        if (a is not { Moves: > 0, Margin: > 0 }) return b is { Moves: > 0, Margin: > 0 } ? b : null;
        if (b is not { Moves: > 0, Margin: > 0 }) return a;
        double wa = 1 / (a.Margin * a.Margin), wb = 1 / (b.Margin * b.Margin);
        return new() { Moves = a.Moves + b.Moves, Percent = (a.Percent * wa + b.Percent * wb) / (wa + wb), Margin = Math.Sqrt(1 / (wa + wb)) };
    }
}

/// <summary>
/// Effet de Radeon Boost pendant une vraie partie, sans test à faire. Boost n'agit que quand la vue bouge vite : chaque
/// mouvement rapide est comparé aux moments immobiles des 3 secondes d'avant et d'après, donc dans la même scène. Sans
/// Boost, le même calcul sert de témoin. Un menu, une pause ou un changement de scène écarte le mouvement.
/// </summary>
internal sealed class MotionGain(long frequency)
{
    /// <summary>Mouvement de la souris pendant un court instant.</summary>
    /// <param name="Speed">Points de souris par seconde.</param>
    /// <param name="View">La souris tourne la vue (pas un pointeur dans un menu).</param>
    internal readonly record struct Slot(long From, long To, double Speed, bool View);

    /// <summary>Vue qui bouge vite et vue immobile (points de souris par seconde) ; entre les deux, rien n'est compté.</summary>
    internal const double Fast = 2000, Still = 60;
    /// <summary>Mouvements qu'il faut pour annoncer un résultat.</summary>
    internal const int Enough = 20;
    /// <summary>Écart le plus petit qui vaille la peine d'être annoncé (%).</summary>
    internal const double Worth = 2;
    // Secondes : voisinage, début du mouvement laissé de côté, retour au calme laissé de côté, durées minimales, coupure.
    private const double Around = 3, Ramp = 0.1, Settle = 0.15, LeastMove = 0.15, LeastStill = 0.3, LongestMove = 3, Pause = 0.1, Late = 2;

    private readonly List<(Slot At, bool Boost)> _slots = new();
    private readonly List<(double Gain, double Speed)> _on = new(), _off = new();
    private long _done;

    private long Ticks(double seconds) => (long)(seconds * frequency);
    private double Seconds(long ticks) => ticks / (double)frequency;

    /// <param name="boost">Radeon Boost actif dans le pilote ; null : état inconnu ou Chill actif, rien n'est compté.</param>
    public void Add(IReadOnlyList<Slot> slots, bool? boost)
    {
        if (boost is not bool on) { Forget(); return; }
        foreach (var s in slots) _slots.Add((s, on));
        if (_slots.Count > 0) { long keep = _slots[^1].At.To - Ticks(20); _slots.RemoveAll(s => s.At.To < keep); }
    }

    /// <summary>Boost vient de changer : les mouvements pas encore comparés sont oubliés.</summary>
    public void Forget() => _slots.Clear();

    private bool Follows(int i) => _slots[i].At.From - _slots[i - 1].At.To < frequency / 100;

    /// <summary>Compare les mouvements terminés depuis assez longtemps pour que leurs voisins et leurs images soient connus.</summary>
    /// <param name="images">Heures des images présentées entre deux instants, dans l'ordre.</param>
    public void Judge(Func<long, long, long[]> images)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i].At.Speed < Fast || _slots[i].At.From < _done) continue;
            int last = i;
            // Un creux d'un seul relevé (aller-retour de la souris) ne coupe pas le mouvement.
            for (int j = i + 1; j < _slots.Count && Follows(j) && j - last <= 2 && _slots[j].At.To - _slots[i].At.From <= Ticks(LongestMove); j++)
                if (_slots[j].At.Speed >= Fast) last = j;
            if (_slots[^1].At.To < _slots[last].At.To + Ticks(Around + Late)) return;   // trop tôt : au prochain passage
            _done = _slots[last].At.To;
            if (Compare(i, last, images) is double gain)
                (_slots[i].Boost ? _on : _off).Add((gain, Enumerable.Range(i, last - i + 1).Average(k => _slots[k].At.Speed)));
            i = last;
        }
    }

    private double? Compare(int first, int last, Func<long, long, long[]> images)
    {
        bool boost = _slots[first].Boost;
        long from = _slots[first].At.From, to = _slots[last].At.To;
        if (Seconds(to - from) < LeastMove + Ramp) return null;
        for (int k = first; k <= last; k++) if (!_slots[k].At.View || _slots[k].Boost != boost) return null;
        var times = images(from - Ticks(Around), to + Ticks(Around));
        if (Pace(times, from + Ticks(Ramp), to) is not { Count: >= 8 } moving) return null;

        var before = Calm(first - 1, -1, from - Ticks(Around), to + Ticks(Around), boost, times);
        var after = Calm(last + 1, 1, from - Ticks(Around), to + Ticks(Around), boost, times);
        double time = before.Time + after.Time;
        int count = before.Count + after.Count;
        if (time < LeastStill || count < 8) return null;
        // Avant et après trop différents : la scène a changé, le mouvement n'est pas seul en cause.
        if (before.Count >= 8 && after.Count >= 8 && Math.Abs(Math.Log(before.Time / before.Count / (after.Time / after.Count))) > Math.Log(1.3)) return null;
        return Math.Log(time / count / (moving.Time / moving.Count));
    }

    /// <summary>Images des moments immobiles d'un côté du mouvement, sans le retour au calme.</summary>
    private (int Count, double Time) Calm(int start, int step, long from, long to, bool boost, long[] times)
    {
        int count = 0;
        double time = 0;
        for (int i = start; i >= 0 && i < _slots.Count;)
        {
            bool Good(int k) => _slots[k].At is { Speed: < Still, View: true } s && _slots[k].Boost == boost && s.From >= from && s.To <= to;
            if (_slots[i].At.To < from || _slots[i].At.From > to) break;
            if (!Good(i)) { i += step; continue; }
            int end = i;
            while (end + step >= 0 && end + step < _slots.Count && Good(end + step) && Follows(Math.Max(end, end + step))) end += step;
            var (a, b) = (_slots[Math.Min(i, end)].At.From + Ticks(Settle), _slots[Math.Max(i, end)].At.To);
            if (Pace(times, a, b) is { } calm) { count += calm.Count; time += calm.Time; }
            i = end + step;
        }
        return (count, time);
    }

    /// <summary>Images entières entre deux instants et leur durée (s) ; null : pas d'image, ou une coupure (chargement, saccade).</summary>
    private (int Count, double Time)? Pace(long[] times, long from, long to)
    {
        int a = Array.BinarySearch(times, from), b;
        if (a < 0) a = ~a;
        for (b = a; b + 1 < times.Length && times[b + 1] <= to; b++) if (times[b + 1] - times[b] > Ticks(Pause)) return null;
        return b > a && a < times.Length && times[a] <= to ? (b - a, Seconds(times[b] - times[a])) : null;
    }

    public MotionResult? Result(bool boost) => Sum((boost ? _on : _off).Select(m => m.Gain).ToList());

    /// <summary>Valeur du milieu et marge à 95 % : quelques mouvements bizarres ne changent pas le résultat.</summary>
    internal static MotionResult? Sum(List<double> gains)
    {
        if (gains.Count < 3) return null;
        double Middle(IEnumerable<double> all) { var s = all.Order().ToList(); return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }
        double middle = Middle(gains), spread = 1.4826 * Middle(gains.Select(g => Math.Abs(g - middle)));
        double factor = Math.Exp(middle);
        return new() { Moves = gains.Count, Percent = Math.Round((factor - 1) * 100, 2), Margin = Math.Round(Math.Max(0.5, 100 * factor * 2 * 1.2533 * spread / Math.Sqrt(gains.Count)), 2) };
    }

    /// <summary>Pour le journal d'AstraHub : résultat par vitesse, pour vérifier que l'effet suit bien le mouvement.</summary>
    public string Describe(bool boost)
    {
        var all = boost ? _on : _off;
        string Part(string name, Func<double, bool> speed) => Sum(all.Where(m => speed(m.Speed)).Select(m => m.Gain).ToList()) is { } r ? $"{name} {r.Percent:+0.0;-0.0} % ± {r.Margin:0.0} ({r.Moves})" : "";
        return string.Join(", ", new[] { Part("tous", _ => true), Part("moyens", s => s < 5000), Part("très rapides", s => s >= 5000) }.Where(t => t.Length > 0));
    }

    /// <summary>Ce qu'il faut en retenir pour un jeu.</summary>
    /// <param name="Sure">1 : gain sûr ; -1 : perte sûre ; 0 : aucun écart sûr ; null : pas encore assez de mouvements.</param>
    internal sealed record Verdict(int? Sure, double Percent, double Margin, double Ms, string Head, string Advice);

    /// <param name="on">Mesure avec Radeon Boost.</param>
    /// <param name="off">Témoin sans Radeon Boost, s'il existe.</param>
    /// <param name="fullMs">Latence estimée du clic à l'écran dans ce jeu ; 0 : inconnue.</param>
    internal static Verdict Read(MotionResult on, MotionResult? off, double fullMs)
    {
        if (on.Moves < Enough)
            return new(null, 0, 0, 0, $"Pas encore assez de mouvements : {on.Moves} sur {Enough}", "Continuez à jouer normalement, le compte reprend à la prochaine partie.");
        bool pair = off is { Moves: >= Enough };
        // Tourner la vue change déjà les images par seconde sans Boost : le témoin est retiré.
        double gain = pair ? ((1 + on.Percent / 100) / (1 + off!.Percent / 100) - 1) * 100 : on.Percent;
        double margin = pair ? Math.Sqrt(on.Margin * on.Margin + off!.Margin * off.Margin) : on.Margin;
        string proof = $"± {margin:0} % sur {on.Moves} mouvements, " + (pair ? $"comparés à {off!.Moves} sans Radeon Boost." : "comparés à vos moments immobiles. Une partie sans Radeon Boost rendra ce chiffre plus sûr.");
        int sure = Math.Abs(gain) >= Worth && Math.Abs(gain) > margin ? Math.Sign(gain) : 0;
        // Sans témoin, un mouvement qui coûte des images peut cacher un vrai gain : on ne conclut pas contre Radeon Boost.
        if (!pair && sure != 1)
            return new(null, gain, margin, 0, "Aucun gain visible pour l'instant", $"{on.Moves} mouvements mesurés. Une partie sans Radeon Boost permettra de conclure.");
        double ms = sure != 0 && fullMs > 0 ? -fullMs * gain / (100 + gain) : 0;
        return sure switch
        {
            1 => new(sure, gain, margin, ms, $"+{gain:0} % d'images quand la vue bouge vite", proof),
            -1 => new(sure, gain, margin, ms, $"{Math.Abs(gain):0} % d'images en moins quand la vue bouge vite", proof + " Coupez Radeon Boost pour ce jeu."),
            _ => new(sure, gain, margin, 0, "Aucun gain sûr dans ce jeu", proof + " Coupez Radeon Boost : l'image restera nette en mouvement."),
        };
    }
}
