// Radeon Boost en mouvement, à l'épreuve : des milliers de parties simulées où le vrai effet est connu d'avance.
//   --parties <nombre> [graine]
// Chaque partie a sa cadence, ses scènes, ses combats, ses limites d'images, son joueur ; la vraie classe MotionGain la juge.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstraHub.Services;

internal static class MotionBench
{
    const long Frequency = 10_000_000;

    /// <summary>Un jeu et son joueur. Effect : images gagnées en mouvement par Radeon Boost ; Turning : ce que coûte tourner la vue.</summary>
    sealed record World(double Fps, double Effect, double Turning, double Noise, double Scene, double Cap, double Sync, bool Generated, double Fights, double Pace, bool Pointer, double Lag, int Seed);

    static World Draw(Random r, int seed)
    {
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        double kind = r.NextDouble();
        double effect = kind < .4 ? 0 : kind < .9 ? U(.03, .4) : -U(.03, .12);
        double fps = Math.Exp(U(Math.Log(35), Math.Log(400)));
        return new(fps, effect, 1 - (r.NextDouble() < .75 ? U(0, .22) : -U(0, .1)), U(.01, .25), U(.02, .35),
            r.NextDouble() < .2 ? fps * U(.8, 1.3) : 0, r.NextDouble() < .1 ? new[] { 60.0, 144, 280 }[r.Next(3)] : 0,
            r.NextDouble() < .3, r.NextDouble() < .5 ? U(0, .3) : 0, U(1.5, 9), r.NextDouble() < .1, U(0, .12), seed);
    }

    /// <summary>Une partie de 12 minutes. Rend l'effet réel de Boost dans cette partie (%), limites d'images comprises.</summary>
    static double Play(World w, bool boost, MotionGain into, double start, int seed)
    {
        const double length = 720;
        var r = new Random(seed);
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        // Le joueur : repos, visée lente, mouvements rapides.
        var plan = new List<(double Until, double Speed)>();
        for (double t = 0; t < length + 5;)
        {
            t += Math.Min(40, -Math.Log(1 - r.NextDouble()) * w.Pace); plan.Add((t, r.NextDouble() < .6 ? 0 : U(80, 1500)));
            t += r.NextDouble() < .5 ? U(.08, .5) : U(.3, 2.5); plan.Add((t, U(2100, 15000)));
        }
        var images = new List<long>((int)(length * w.Fps * 1.2));
        double now = 0, scene = 1, target = 1, nextScene = 0, fight = 1, nextFight = 0, turnedAt = -1, with = 0, without = 0;
        int p = 0;
        for (int i = 0; now < length; i++)
        {
            images.Add((long)((start + now) * Frequency));
            while (plan[p].Until < now) p++;
            bool fast = plan[p].Speed >= MotionGain.Fast;
            if (!fast) turnedAt = -1; else if (turnedAt < 0) turnedAt = now;
            if (now >= nextScene) { target = 1 + w.Scene * U(-1, 1); nextScene = now + U(2, 25); }
            scene += (target - scene) * Math.Min(1, 1.5 / w.Fps);
            if (now >= nextFight) { fight = w.Fights > 0 && r.NextDouble() < .35 ? 1 - w.Fights : 1; nextFight = now + U(4, 25); }
            double fps = w.Fps * scene * fight * (fast ? w.Turning : 1), noise = 1 + w.Noise * U(-1, 1);
            if (r.NextDouble() < .001) noise *= U(2, 6);   // saccade
            double Time(double gain)
            {
                double t = noise / (fps * gain);
                if (w.Cap > 0) t = Math.Max(t, 1 / w.Cap);
                return w.Sync > 0 ? Math.Ceiling(t * w.Sync - .001) / w.Sync : t;
            }
            bool acts = fast && now - turnedAt >= w.Lag;
            double real = Time(boost && acts ? 1 + w.Effect : 1);
            if (fast && now - turnedAt > .1) { with += Time(acts ? 1 + w.Effect : 1); without += Time(1); }
            now += real * (w.Generated ? i % 2 == 0 ? .6 : 1.4 : 1);
        }
        var times = images.ToArray();
        long[] Between(long a, long b)
        {
            int i = Array.BinarySearch(times, a), j = Array.BinarySearch(times, b);
            if (i < 0) i = ~i;
            j = j < 0 ? ~j : j + 1;
            return times[i..Math.Max(i, j)];
        }
        var batch = new List<MotionGain.Slot>();
        p = 0;
        for (double t = 0; t < length;)
        {
            double end = t + U(.05, .064), sum = 0;
            // Vitesse moyenne du relevé : un mouvement peut commencer au milieu.
            for (double at = t; at < end;)
            {
                while (plan[p].Until <= at) p++;
                double to = Math.Min(end, plan[p].Until);
                sum += plan[p].Speed * U(.7, 1.3) * (to - at);
                at = to;
            }
            batch.Add(new((long)((start + t) * Frequency), (long)((start + end) * Frequency), sum / (end - t), !w.Pointer));
            t = end;
            if (batch.Count < 17) continue;
            into.Add(batch, boost);
            into.Judge(Between);
            batch.Clear();
        }
        return without > 0 ? (without / with - 1) * 100 : 0;
    }

    internal static int Run(int count, int first)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        using (var me = Process.GetCurrentProcess()) me.PriorityClass = ProcessPriorityClass.BelowNormal;
        var clock = Stopwatch.StartNew();
        var all = new (World W, double Truth, MotionResult? On, MotionResult? Off)[count];
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 4) }, i =>
        {
            int seed = first + i * 7;
            var w = Draw(new Random(seed), seed);
            var gain = new MotionGain(Frequency);
            Play(w, false, gain, 0, seed + 1);
            double truth = Play(w, true, gain, 100_000, seed + 2);
            all[i] = (w, truth, gain.Result(true), gain.Result(false));
        });
        Console.WriteLine($"{count} jeux inventés, {count * 2 * 12 / 60} heures de jeu rejouées en {clock.Elapsed.TotalSeconds:0} s.");
        Console.WriteLine($"Pointeur visible (menus, vue du dessus) : {all.Count(a => a.W.Pointer)} jeux, {all.Count(a => a.W.Pointer && (a.On != null || a.Off != null))} mesurés à tort.");
        var seen = all.Where(a => !a.W.Pointer).ToList();
        Report(seen);
        Console.WriteLine($"Sans partie pour comparer : {seen.Count(a => a.On != null && MotionGain.Read(a.On, null, 50).Sure != null)} conclusions.");
        var errors = seen.Where(a => a.On is { Moves: >= MotionGain.Enough } && a.Off is { Moves: >= MotionGain.Enough })
            .Select(a => { var v = MotionGain.Read(a.On!, a.Off, 0); return (Off: Math.Abs(((1 + a.On!.Percent / 100) / (1 + a.Off!.Percent / 100) - 1) * 100 - a.Truth), v.Margin); }).ToList();
        if (errors.Count > 0)
            Console.WriteLine($"Écart avec la vérité : {errors.Select(e => e.Off).Order().ElementAt(errors.Count / 2):0.0} points en général, {errors.Select(e => e.Off).Order().ElementAt(errors.Count * 95 / 100):0.0} dans 95 % des cas ; dans la marge annoncée {100.0 * errors.Count(e => e.Off <= Math.Max(1, e.Margin)) / errors.Count:0} % du temps.");
        return 0;
    }

    static void Report(List<(World W, double Truth, MotionResult? On, MotionResult? Off)> games)
    {
        var verdicts = games.Where(a => a.On != null).Select(a => (a.Truth, V: MotionGain.Read(a.On!, a.Off, 50))).ToList();
        Console.WriteLine($"── Avec une partie sans Boost pour comparer : {verdicts.Count} jeux");
        foreach (var (name, pick) in new (string, Func<double, bool>)[] { ("aucun effet (moins de 1 %)", t => Math.Abs(t) < 1), ("petit gain (1 à 5 %)", t => t is >= 1 and < 5), ("vrai gain (5 % et plus)", t => t >= 5), ("vraie perte (3 % et plus)", t => t <= -3) })
        {
            var g = verdicts.Where(v => pick(v.Truth)).ToList();
            if (g.Count == 0) continue;
            string Part(int? sure) => $"{100.0 * g.Count(v => v.V.Sure == sure) / g.Count:0.0} %";
            Console.WriteLine($"{name,-28} {g.Count,5} jeux : gain annoncé {Part(1),7} · perte {Part(-1),7} · aucun écart {Part(0),7} · pas de conclusion {Part(null),7}");
        }
    }
}
