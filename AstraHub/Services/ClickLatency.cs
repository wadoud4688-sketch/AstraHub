namespace AstraHub.Services;

/// <summary>
/// Du clic à l'écran : calcul. Chaque image affichée est comparée à la précédente ; la première qui change nettement plus que
/// ce que la scène faisait déjà avant le clic est la réponse du jeu. Un clic donné pendant que l'image bougeait est écarté :
/// on ne pourrait pas dire ce qui vient du clic.
/// </summary>
internal static class ClickLatency
{
    /// <summary>Image vue à l'écran : son heure, ce qui a changé depuis la précédente (0 à 255), images regroupées par Windows.</summary>
    internal readonly record struct Shot(long Time, double Change, int Merged = 1);

    internal enum Fate { Counted, Moving, Nothing, Blind }

    /// <summary>Millisecondes regardées avant le clic (scène calme ?) puis après (réponse du jeu).</summary>
    internal const double Before = 750, Late = 250, After = 300;
    /// <summary>Changement en dessous duquel rien n'est retenu, et mouvement continu au-dessus duquel la scène n'est pas calme.</summary>
    internal const double Floor = 3, Restless = 8;
    internal const int Wanted = 20, Enough = 10;

    /// <summary>Part de l'image comparée : le petit nombre de zones qui changent le plus (un tir n'éclaire qu'un coin de l'image).</summary>
    internal static double Change(ReadOnlySpan<ushort> now, ReadOnlySpan<ushort> before, int perCell, Span<int> top)
    {
        top.Clear();
        int cells = Math.Min(now.Length, before.Length) / 3;
        for (int i = 0; i < cells; i++)
        {
            int at = i * 3, d = Math.Max(Math.Abs(now[at] - before[at]), Math.Max(Math.Abs(now[at + 1] - before[at + 1]), Math.Abs(now[at + 2] - before[at + 2])));
            if (d <= top[0]) continue;
            int k = 0;
            while (k + 1 < top.Length && top[k + 1] < d) { top[k] = top[k + 1]; k++; }
            top[k] = d;
        }
        double sum = 0;
        foreach (int d in top) sum += d;
        return sum / top.Length / perCell;
    }

    /// <summary>Sort d'un clic. <paramref name="ms"/> : délai jusqu'à la première image qui réagit.</summary>
    internal static Fate Judge(IReadOnlyList<Shot> shots, long click, long frequency, out double ms)
    {
        ms = 0;
        long Ticks(double t) => (long)(t * frequency / 1000);
        var quiet = new List<double>();
        var late = new List<double>();
        foreach (var s in shots)
        {
            if (s.Time > click || s.Time < click - Ticks(Before)) continue;
            (s.Time < click - Ticks(Late) ? quiet : late).Add(s.Change);
        }
        // Moins de 16 images par seconde vues : écran protégé, jeu en pause ou capture qui ne reçoit rien.
        if (quiet.Count < 8 || late.Count < 4) return Fate.Blind;
        if (late.Max() > Limit(quiet)) return Fate.Moving;
        quiet.AddRange(late);
        if (Median(quiet) > Restless) return Fate.Moving;
        double limit = Limit(quiet);
        foreach (var s in shots)
        {
            if (s.Time <= click || s.Change <= limit) continue;
            double t = (s.Time - click) * 1000.0 / frequency;
            if (t > After) break;
            ms = t;
            return Fate.Counted;
        }
        return Fate.Nothing;
    }

    private static double Limit(List<double> calm)
    {
        double median = Median(calm), spread = Median(calm.ConvertAll(v => Math.Abs(v - median)));
        return Math.Max(Floor, Math.Max(median + 10 * spread, calm.Max() * 1.5));
    }

    private static double Median(List<double> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        int n = sorted.Length;
        return n == 0 ? 0 : n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
    }

    /// <summary>Résultat d'une série : moyenne sans les 10 % extrêmes de chaque côté, et sa marge (95 %).</summary>
    internal readonly record struct Series(double Ms, double Margin, int Count)
    {
        /// <summary>Assez de clics, et une marge qui laisse encore dire quelque chose.</summary>
        public bool Reliable => Count >= Enough && Margin <= Math.Max(4, Ms * 0.25);
    }

    internal static Series Sum(IEnumerable<double> delays)
    {
        double[] v = delays.Order().ToArray();
        if (v.Length == 0) return default;
        int cut = v.Length / 10;
        double[] kept = v[cut..(v.Length - cut)];
        double mean = kept.Average();
        // Écart type calculé en ramenant les extrêmes aux bornes gardées : une seule mauvaise détection ne le fait pas exploser.
        double[] held = Array.ConvertAll(v, x => Math.Clamp(x, kept[0], kept[^1]));
        double center = held.Average(), variance = v.Length > 1 ? held.Sum(x => (x - center) * (x - center)) / (v.Length - 1) : 0;
        return new(mean, v.Length > 1 ? 2.1 * Math.Sqrt(variance / v.Length) * v.Length / kept.Length : double.PositiveInfinity, v.Length);
    }

    /// <summary>
    /// Série de clics en cours : reçoit images, clics et mouvements de souris depuis leurs fils d'écoute, et juge chaque clic une
    /// fois toutes les images de sa fenêtre arrivées.
    /// </summary>
    internal sealed class Collector(long frequency)
    {
        /// <summary>Points de souris tolérés juste avant le clic : au-delà, l'image réagit au mouvement et pas au clic.</summary>
        internal const int Steady = 4;
        private const double SteadyMs = 120, Slack = 60;

        private readonly object _gate = new();
        private readonly List<Shot> _shots = new();
        private readonly Queue<long> _clicks = new();
        private readonly Queue<(long Time, int Distance)> _moves = new();

        public List<double> Delays { get; } = new();
        public int Received { get; private set; }
        public int Shaken { get; private set; }
        public int Moving { get; private set; }
        public int Nothing { get; private set; }
        public int Blind { get; private set; }
        public int Dropped => Shaken + Moving + Nothing + Blind;
        public long Images { get; private set; }
        public long Grouped { get; private set; }

        private long Ticks(double ms) => (long)(ms * frequency / 1000);

        public void Seen(Shot shot)
        {
            lock (_gate)
            {
                _shots.Add(shot);
                Images++;
                if (shot.Merged > 1) Grouped++;
                if (_shots.Count > 2048) _shots.RemoveAll(s => s.Time < shot.Time - Ticks(2000));
            }
        }

        public void Moved(long time, int distance)
        {
            lock (_gate)
            {
                _moves.Enqueue((time, distance));
                while (_moves.Peek().Time < time - Ticks(1000)) _moves.Dequeue();
            }
        }

        public void Clicked(long time) { lock (_gate) { Received++; _clicks.Enqueue(time); } }

        /// <returns>Vrai si un clic vient d'être jugé.</returns>
        public bool Next(long now)
        {
            long click;
            Shot[] images;
            int shake = 0;
            lock (_gate)
            {
                if (_clicks.Count == 0 || now - _clicks.Peek() < Ticks(After + Slack)) return false;
                click = _clicks.Dequeue();
                images = _shots.ToArray();
                foreach (var (time, distance) in _moves) if (time <= click && time > click - Ticks(SteadyMs)) shake += distance;
            }
            if (shake > Steady) { Shaken++; return true; }
            switch (Judge(images, click, frequency, out double ms))
            {
                case Fate.Counted: Delays.Add(ms); break;
                case Fate.Moving: Moving++; break;
                case Fate.Nothing: Nothing++; break;
                default: Blind++; break;
            }
            return true;
        }
    }

    /// <summary>Écart entre deux tests, en ms, ou null si leurs marges ne permettent pas de trancher.</summary>
    internal static double? Gap(double ms, double margin, double otherMs, double otherMargin)
    {
        double d = ms - otherMs;
        return Math.Abs(d) > Math.Sqrt(margin * margin + otherMargin * otherMargin) ? d : null;
    }
}
