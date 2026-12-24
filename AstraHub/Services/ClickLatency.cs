namespace AstraHub.Services;

/// <summary>
/// Du clic à l'écran : calcul. L'image est suivie par petits pavés. Pour chaque clic, on note quand chaque pavé change nettement
/// plus que ce qu'il faisait déjà avant. Puis les clics sont rapprochés : seuls comptent les pavés qui réagissent presque à
/// chaque clic et toujours au même moment (arme, éclair du tir, compteur de munitions) ; une enseigne qui clignote ou un
/// passant réagissent n'importe quand et sont ignorés. La première réaction régulière donne le délai.
/// </summary>
internal static class ClickLatency
{
    /// <summary>Image vue à l'écran : son heure, le changement de chaque pavé (en quarts de niveau, 0 à 255), images regroupées par Windows.</summary>
    internal readonly record struct Shot(long Time, byte[] Cells, int Merged = 1);

    internal enum Fate { Counted, Moving, Nothing, Blind }

    /// <summary>Millisecondes regardées avant le clic (scène calme ?) puis après (réponse du jeu).</summary>
    internal const double Before = 600, Late = 250, After = 300;
    /// <summary>Changement en dessous duquel un pavé n'a pas bougé : 2,5 niveaux sur 255.</summary>
    internal const int Floor = 10;
    /// <summary>Part des pavés qui bougent avant le clic à partir de laquelle la vue tourne.</summary>
    private const double Turning = 0.25;
    internal const int Wanted = 20, Enough = 10, Least = 3;

    /// <summary>Changement de chaque pavé entre deux images (la couleur qui bouge le plus).</summary>
    internal static void Diff(ReadOnlySpan<ushort> now, ReadOnlySpan<ushort> before, int perCell, Span<byte> cells)
    {
        for (int i = 0, at = 0; i < cells.Length; i++, at += 3)
        {
            int d = Math.Max(Math.Abs(now[at] - before[at]), Math.Max(Math.Abs(now[at + 1] - before[at + 1]), Math.Abs(now[at + 2] - before[at + 2])));
            cells[i] = (byte)Math.Min(255, (d * 4 + perCell / 2) / perCell);
        }
    }

    /// <summary>Sort d'un clic. <paramref name="reactions"/> : délai de chaque pavé jusqu'à son premier changement net (NaN : aucun).</summary>
    /// <param name="calmFrom">Heure avant laquelle l'image bougeait encore du clic précédent.</param>
    internal static Fate Judge(IReadOnlyList<Shot> shots, long click, long calmFrom, long frequency, out float[] reactions)
    {
        reactions = [];
        long Ticks(double t) => (long)(t * frequency / 1000);
        long from = Math.Max(click - Ticks(Before), calmFrom), split = click - Ticks(Late), until = click + Ticks(After);
        if (split <= from) return Fate.Moving;   // clics trop rapprochés
        byte[]? quiet = null, late = null;
        int nQuiet = 0, nLate = 0;
        foreach (var s in shots)
        {
            if (s.Time < from || s.Time > click) continue;
            if (s.Time < split) { Highest(ref quiet, s.Cells); nQuiet++; }
            else { Highest(ref late, s.Cells); nLate++; }
        }
        // Moins d'une quinzaine d'images par seconde vues : écran protégé, jeu en pause ou capture qui ne reçoit rien.
        if (quiet == null || late == null || nQuiet < 4 || nLate < 4) return Fate.Blind;
        int moved = 0;
        for (int i = 0; i < quiet.Length; i++) if (late[i] > Limit(quiet[i])) moved++;
        if (moved > quiet.Length * Turning) return Fate.Moving;

        for (int i = 0; i < quiet.Length; i++) quiet[i] = Math.Max(quiet[i], late[i]);
        var first = new float[quiet.Length];
        Array.Fill(first, float.NaN);
        int reacted = 0;
        foreach (var s in shots)
        {
            if (s.Time <= click) continue;
            if (s.Time > until) break;
            float ms = (float)((s.Time - click) * 1000.0 / frequency);
            for (int i = 0; i < first.Length; i++)
                if (float.IsNaN(first[i]) && s.Cells[i] > Limit(quiet[i])) { first[i] = ms; reacted++; }
        }
        if (reacted < Least) return Fate.Nothing;
        reactions = first;
        return Fate.Counted;
    }

    private static int Limit(int calm) => Math.Max(Floor, calm + calm / 2);

    private static void Highest(ref byte[]? kept, byte[] cells)
    {
        if (kept == null) { kept = (byte[])cells.Clone(); return; }
        for (int i = 0; i < kept.Length; i++) if (cells[i] > kept[i]) kept[i] = cells[i];
    }

    /// <summary>
    /// Réponse du jeu tirée d'une série : délai de chaque clic et nombre de pavés de la première réaction.
    /// <paramref name="Partial"/> : une réaction plus rapide n'a été vue que pour une partie des clics, aucun délai n'est sûr.
    /// <paramref name="Trace"/> : groupes de pavés réguliers trouvés, pour le journal.
    /// </summary>
    internal sealed record Answer(List<double> Delays, int First, double Median, bool Partial, string Trace = "");

    /// <summary>Rapproche les clics. <paramref name="interval"/> : temps entre deux images affichées (ms).</summary>
    internal static Answer Resolve(IReadOnlyList<float[]> clicks, double interval)
    {
        var none = new Answer([], 0, 0, false);
        if (clicks.Count < Enough) return none;
        double spread = 25 + interval, step = Math.Max(8, interval);
        var steady = new List<(int Cell, double Median, int Seen)>();
        var times = new List<double>();
        for (int cell = 0; cell < clicks[0].Length; cell++)
        {
            times.Clear();
            foreach (var c in clicks) if (!float.IsNaN(c[cell])) times.Add(c[cell]);
            if (times.Count < Math.Max(4, clicks.Count * 0.25)) continue;
            times.Sort();
            // Vu à peu de clics, un pavé doit être parfaitement régulier : le hasard y arrive trop facilement sinon.
            bool often = times.Count >= clicks.Count * 0.5;
            double range = often ? Quantile(times, 0.75) - Quantile(times, 0.25) : times[^1] - times[0];
            if (range <= spread) steady.Add((cell, Quantile(times, 0.5), times.Count));
        }
        steady.Sort((a, b) => a.Median.CompareTo(b.Median));
        int start = 0;
        while (start + Least <= steady.Count && steady[start + Least - 1].Median - steady[start].Median > step) start++;
        if (start + Least > steady.Count) return none;
        var groups = new List<string>();
        for (int i = start; i < steady.Count && groups.Count < 5;)
        {
            var group = steady.Skip(i).TakeWhile(r => r.Median <= steady[i].Median + step).ToList();
            if (group.Count >= Least) groups.Add($"{group[0].Median:0} ms : {group.Count} pavés, {group.Average(r => r.Seen):0} clics");
            i += group.Count;
        }
        string trace = string.Join(" | ", groups);
        double first = steady[start].Median;
        var early = steady.Where(r => r.Seen >= clicks.Count * 0.5 && r.Median >= first && r.Median <= first + step).Select(r => r.Cell).ToList();
        if (early.Count < Least) return new([], early.Count, first, true, trace);
        var delays = new List<double>();
        foreach (var c in clicks)
        {
            times.Clear();
            foreach (int cell in early) if (!float.IsNaN(c[cell])) times.Add(c[cell]);
            if (times.Count < Math.Max(2, early.Count / 3)) continue;
            times.Sort();
            delays.Add(times[Math.Max(1, times.Count / 4)]);   // pas le tout premier : un pavé isolé peut bouger par hasard
        }
        return new(delays, early.Count, first, false, trace);
    }

    /// <summary>Valeur à cette place dans une liste déjà triée.</summary>
    private static double Quantile(IReadOnlyList<double> sorted, double place)
    {
        double at = place * (sorted.Count - 1);
        int low = (int)at;
        return low + 1 < sorted.Count ? sorted[low] + (sorted[low + 1] - sorted[low]) * (at - low) : sorted[low];
    }

    /// <summary>Résultat d'une série : moyenne sans les 10 % extrêmes de chaque côté, sa marge (95 %) et l'écart entre les quarts.</summary>
    internal readonly record struct Series(double Ms, double Margin, int Count, double Spread)
    {
        /// <summary>
        /// Assez de clics et une seule réponse. Des délais étalés sur plus d'une image ou deux mélangent deux réactions du jeu :
        /// leur moyenne ne voudrait rien dire (Cyberpunk 2077 : 60 ms pour certains tirs, 125 pour d'autres).
        /// </summary>
        public bool Reliable => Count >= Enough && Margin <= Math.Max(4, Ms * 0.12) && Spread <= 30;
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
        return new(mean, v.Length > 1 ? 2.1 * Math.Sqrt(variance / v.Length) * v.Length / kept.Length : double.PositiveInfinity, v.Length,
            Quantile(v, 0.75) - Quantile(v, 0.25));
    }

    /// <summary>
    /// Série de clics en cours : reçoit images, clics et mouvements de souris depuis leurs fils d'écoute, et juge chaque clic une
    /// fois toutes les images de sa fenêtre arrivées.
    /// </summary>
    internal sealed class Collector(long frequency)
    {
        /// <summary>Points de souris tolérés juste avant le clic : au-delà, l'image réagit au mouvement et pas au clic.</summary>
        internal const int Steady = 4;
        private const double SteadyMs = 120, Slack = 60, Settle = 350;

        private readonly object _gate = new();
        private readonly List<Shot> _shots = new();
        private readonly Queue<long> _clicks = new();
        private readonly Queue<(long Time, int Distance)> _moves = new();
        private long _previous = long.MinValue / 2;

        /// <summary>Réactions de chaque clic gardé, pavé par pavé.</summary>
        public List<float[]> Kept { get; } = new();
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
                if (_shots.Count > 1024) _shots.RemoveAll(s => s.Time < shot.Time - Ticks(1500));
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
            long calm = _previous + Ticks(Settle);
            _previous = click;
            if (shake > Steady) { Shaken++; return true; }
            switch (Judge(images, click, calm, frequency, out var reactions))
            {
                case Fate.Counted: Kept.Add(reactions); break;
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
