using AstraHub.Services;
using Xunit;
using static AstraHub.Services.ClickLatency;

public sealed class ClickLatencyTests
{
    const long Frequency = 10_000_000;
    const int Cells = 1980;
    static long At(double ms) => (long)(ms * Frequency / 1000);

    /// <summary>
    /// Partie simulée : bruit de fond, enseignes qui clignotent au hasard, une première réaction faible sur peu de pavés
    /// (éclair du tir) et une seconde, forte et plus tardive (recul de l'arme).
    /// </summary>
    sealed record World(double Fps = 100, double Real = 50, double Delay = 20, int Flash = 6, int FlashLevel = 40, double FlashShare = 1,
        int Recoil = 300, double RecoilAfter = 65, int Signs = 150, int Clicks = Wanted, bool Turning = false, int Seed = 7);

    static Collector Play(World w, Action<Collector, long>? around = null)
    {
        var random = new Random(w.Seed);
        var series = new Collector(Frequency);
        var flashes = new List<double>();
        var recoils = new List<double>();
        double next = 1200, image = 0;
        int sent = 0;
        for (double t = 0; t < 1200 + w.Clicks * 1250 + 1500; t++)
        {
            if (sent < w.Clicks && t >= next)
            {
                double at = t + random.NextDouble();
                around?.Invoke(series, At(at));
                series.Clicked(At(at));
                // Le jeu lit le clic à sa prochaine vraie image, puis met Delay à l'afficher.
                double shown = Math.Ceiling(at / (1000 / w.Real)) * (1000 / w.Real) + w.Delay;
                if (random.NextDouble() < w.FlashShare) flashes.Add(shown);
                recoils.Add(shown + w.RecoilAfter);
                next += 1050 + 150 * random.NextDouble();
                sent++;
            }
            if (t >= image)
            {
                var cells = new byte[Cells];
                for (int i = 0; i < Cells; i++) cells[i] = (byte)random.Next(w.Turning ? 60 : 5);
                for (int i = 0; i < w.Signs; i++) if (random.NextDouble() < 0.04) cells[1000 + i] = (byte)random.Next(20, 255);
                if (flashes.RemoveAll(f => f <= t) > 0) for (int i = 0; i < w.Flash; i++) cells[i * 7] = (byte)(w.FlashLevel + random.Next(20));
                if (recoils.RemoveAll(f => f <= t) > 0) for (int i = 0; i < w.Recoil; i++) cells[200 + i] = (byte)(120 + random.Next(80));
                series.Seen(new(At(t), cells));
                image += 1000 / w.Fps;
            }
            series.Next(At(t));
        }
        return series;
    }

    static (Answer Answer, Series Sum) Solve(Collector series, double fps)
    {
        var answer = Resolve(series.Kept, 1000 / fps);
        return (answer, Sum(answer.Delays));
    }

    [Theory]
    [InlineData(100, 50, 20)]    // génération d'images
    [InlineData(280, 280, 5)]
    [InlineData(74, 74, 16)]
    [InlineData(60, 60, 45)]
    [InlineData(30, 30, 90)]
    public void TheFirstReactionIsFoundBeforeTheBiggerOne(double fps, double real, double delay)
    {
        for (int seed = 0; seed < 8; seed++)
        {
            var (answer, sum) = Solve(Play(new(fps, real, delay, Seed: seed)), fps);
            Assert.True(sum.Reliable, $"{sum} {answer.First} pavés");
            // En moyenne : une demi-image d'attente, puis le délai du jeu arrondi à la prochaine image affichée.
            double expected = 500 / real + Math.Ceiling(delay * fps / 1000) * 1000 / fps;
            // Vingt clics au hasard dans une vraie image : trois écarts types de leur moyenne, plus le pas de la simulation.
            double luck = 1.5 + 3 * 1000 / real / Math.Sqrt(12 * Wanted);
            Assert.InRange(sum.Ms, expected - luck, expected + luck);
        }
    }

    [Fact]
    public void AFlashSeenOnlySometimesGivesNoNumber()
    {
        // Cyberpunk 2077, 24/12 : première réaction vue pour 6 tirs sur 20, la suivante 65 ms plus tard pour les autres.
        for (int seed = 0; seed < 5; seed++)
        {
            var (answer, sum) = Solve(Play(new(FlashShare: 0.35, Seed: seed)), 100);
            Assert.False(sum.Reliable && sum.Ms > 60, $"{sum} annoncé alors qu'une réaction plus rapide existe");
        }
        double[] measured = [66, 57, 132, 66, 61, 53, 111, 120, 128, 62, 150, 131, 127, 152, 123, 117, 147, 110, 117, 142];
        Assert.False(Sum(measured).Reliable);
    }

    [Fact]
    public void ASceneThatIgnoresTheClickGivesNoNumber()
    {
        for (int seed = 0; seed < 10; seed++)
        {
            var (_, sum) = Solve(Play(new(Flash: 0, Recoil: 0, Signs: 400, Seed: seed)), 100);
            Assert.False(sum.Reliable, sum.ToString());
        }
    }

    [Fact]
    public void ATurningViewIsNeverCounted()
    {
        var shots = new List<Shot>();
        for (double t = 0; t < 2000; t += 10) shots.Add(new(At(t), Enumerable.Repeat((byte)(t > 850 ? 80 : 2), Cells).ToArray()));
        Assert.Equal(Fate.Moving, Judge(shots, At(1000), 0, Frequency, out _));
    }

    [Fact]
    public void NoReactionAndNoImageAreToldApart()
    {
        List<Shot> Still(double fps) => Enumerable.Range(0, (int)(2 * fps)).Select(i => new Shot(At(i * 1000 / fps), new byte[Cells])).ToList();
        Assert.Equal(Fate.Nothing, Judge(Still(120), At(1000), 0, Frequency, out _));
        Assert.Equal(Fate.Blind, Judge([], At(1000), 0, Frequency, out _));
        Assert.Equal(Fate.Blind, Judge(Still(8), At(1000), 0, Frequency, out _));
        Assert.Equal(Fate.Moving, Judge(Still(120), At(1000), At(900), Frequency, out _));   // clics trop rapprochés
    }

    [Fact]
    public void AMouseThatMovesBeforeTheClickIsDropped()
    {
        var turned = Play(new(Clicks: 6), (s, click) => { for (int i = 1; i < 6; i++) s.Moved(click - At(i * 10), 3); });
        Assert.Equal((0, 6), (turned.Kept.Count, turned.Shaken));
        var trembling = Play(new(Clicks: 6), (s, click) => s.Moved(click - At(5), 2));
        Assert.Equal((6, 0), (trembling.Kept.Count, trembling.Dropped));
    }

    [Fact]
    public void MarginCoversTheTrueDelay()
    {
        // 61 vraies images par seconde : un clic attend de 0 à 16 ms selon le moment où il tombe.
        int covered = 0;
        for (int seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var sum = Sum(Enumerable.Range(0, Wanted).Select(_ => 20 + 16.4 * random.NextDouble()));
            Assert.True(sum.Reliable);
            Assert.InRange(sum.Margin, 1, 4);
            if (Math.Abs(sum.Ms - 28.2) <= sum.Margin) covered++;
        }
        Assert.InRange(covered, 270, 300);
    }

    [Fact]
    public void OneWrongDetectionDoesNotMoveTheResult()
    {
        var sum = Sum(Enumerable.Range(0, 19).Select(i => 25 + i * 0.4).Append(240));
        Assert.InRange(sum.Ms, 27, 31);
        Assert.True(sum.Reliable);
    }

    [Fact]
    public void TooFewOrTooScatteredClicksAreNotReliable()
    {
        Assert.False(Sum([]).Reliable);
        Assert.False(Sum([20]).Reliable);
        Assert.False(Sum(Enumerable.Repeat(20.0, Enough - 1)).Reliable);
        Assert.False(Sum(Enumerable.Range(0, 12).Select(i => i % 2 == 0 ? 10.0 : 200)).Reliable);
    }

    [Fact]
    public void ADifferenceSmallerThanTheMarginsIsNotAnnounced()
    {
        Assert.Null(Gap(27, 2, 25, 2));
        Assert.Equal(-11, Gap(16, 1.5, 27, 2));
    }

    [Fact]
    public void ChangeIsCountedPerCellInQuartersOfALevel()
    {
        var before = new ushort[3 * 3];
        var now = new ushort[3 * 3];
        now[4] = 10 * 16;                 // 10 niveaux de vert sur le deuxième pavé
        now[8] = 200 * 16;
        var cells = new byte[3];
        Diff(now, before, 16, cells);
        Assert.Equal<byte>([0, 40, 255], cells);
        Diff(before, now, 16, cells);
        Assert.Equal<byte>([0, 40, 255], cells);
    }
}
