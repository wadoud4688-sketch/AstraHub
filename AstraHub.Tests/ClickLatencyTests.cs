using AstraHub.Services;
using Xunit;
using static AstraHub.Services.ClickLatency;

public sealed class ClickLatencyTests
{
    const long Frequency = 10_000_000;
    static long At(double ms) => (long)(ms * Frequency / 1000);

    // Jeu simulé : images régulières, léger mouvement de fond, et une réponse au clic à l'heure voulue.
    static List<Shot> Game(double fps, double click, double answer, double strength = 40, double noise = 1, int seed = 1)
    {
        var random = new Random(seed);
        var shots = new List<Shot>();
        bool answered = false;
        for (double t = 0; t < 2000; t += 1000 / fps)
        {
            bool now = !answered && t >= click + answer;
            answered |= now;
            shots.Add(new(At(t), noise * (0.7 + 0.6 * random.NextDouble()) + (now ? strength : 0)));
        }
        return shots;
    }

    [Theory]
    [InlineData(280, 6)]
    [InlineData(122, 27)]
    [InlineData(60, 48)]
    [InlineData(30, 110)]
    public void FirstReactingImageGivesTheDelay(double fps, double answer)
    {
        Assert.Equal(Fate.Counted, Judge(Game(fps, 1000, answer), At(1000), Frequency, out double ms));
        Assert.InRange(ms, answer, answer + 1000 / fps + 0.1);
    }

    [Fact]
    public void AMovingSceneIsNeverCounted()
    {
        var camera = Game(120, 1000, 30).ConvertAll(s => s with { Change = s.Change + (s.Time > At(850) ? 20 : 0) });
        Assert.Equal(Fate.Moving, Judge(camera, At(1000), Frequency, out _));
        Assert.Equal(Fate.Moving, Judge(Game(120, 1000, 30, noise: 15), At(1000), Frequency, out _));
    }

    [Fact]
    public void NoReactionAndNoImageAreToldApart()
    {
        Assert.Equal(Fate.Nothing, Judge(Game(120, 1000, 900), At(1000), Frequency, out _));
        Assert.Equal(Fate.Nothing, Judge(Game(120, 1000, 30, strength: 0.5), At(1000), Frequency, out _));
        Assert.Equal(Fate.Blind, Judge([], At(1000), Frequency, out _));
        Assert.Equal(Fate.Blind, Judge(Game(8, 1000, 30), At(1000), Frequency, out _));
    }

    [Fact]
    public void AQuietSceneRarelyAnswersAClickThatNeverHappened()
    {
        int wrong = 0;
        for (int seed = 0; seed < 400; seed++)
            if (Judge(Game(280, 1000, 900, noise: 2.5, seed: seed), At(1000), Frequency, out _) == Fate.Counted) wrong++;
        Assert.InRange(wrong, 0, 4);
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

    // Série entière, à l'heure simulée : 61 vraies images par seconde, délai de 20 ms plus l'attente de la prochaine image.
    static Collector Series(int clicks, Action<Collector, long>? around = null)
    {
        var random = new Random(7);
        var series = new Collector(Frequency);
        var pending = new List<double>();
        double next = 1000, image = 0;
        int sent = 0;
        for (double t = 0; t < 1000 + clicks * 1200 + 1500; t += 1)
        {
            if (sent < clicks && t >= next)
            {
                double at = t + random.NextDouble();
                around?.Invoke(series, At(at));
                series.Clicked(At(at));
                pending.Add(at + 20);
                next += 1000 + 150 * random.NextDouble();   // un humain ne clique pas en cadence avec les images
                sent++;
            }
            if (t >= image)
            {
                bool answers = pending.Count > 0 && pending[0] <= t;
                if (answers) pending.RemoveAt(0);
                series.Seen(new(At(t), random.NextDouble() + (answers ? 40 : 0)));
                image += 1000 / 61.0;
            }
            series.Next(At(t));
        }
        return series;
    }

    [Fact]
    public void AWholeSeriesGivesTheTrueDelay()
    {
        var series = Series(Wanted);
        var sum = Sum(series.Delays);
        Assert.Equal((Wanted, Wanted, 0), (series.Received, sum.Count, series.Dropped));
        Assert.True(sum.Reliable);
        Assert.InRange(sum.Ms, 25, 32);
    }

    [Fact]
    public void AMouseThatMovesBeforeTheClickIsDropped()
    {
        var turned = Series(6, (s, click) => { for (int i = 1; i < 6; i++) s.Moved(click - At(i * 10), 3); });
        Assert.Equal((0, 6), (turned.Delays.Count, turned.Shaken));
        var trembling = Series(6, (s, click) => s.Moved(click - At(5), 2));
        Assert.Equal((6, 0), (trembling.Delays.Count, trembling.Dropped));
    }

    [Fact]
    public void TwoClicksTooCloseCountOnce()
    {
        var series = Series(6, (s, click) => s.Clicked(click - At(400)));
        Assert.Equal(12, series.Received);
        Assert.Equal(12, series.Delays.Count + series.Dropped);
        Assert.InRange(series.Delays.Count, 6, 8);
    }

    [Fact]
    public void ADifferenceSmallerThanTheMarginsIsNotAnnounced()
    {
        Assert.Null(Gap(27, 2, 25, 2));
        Assert.Equal(-11, Gap(16, 1.5, 27, 2));
    }

    [Fact]
    public void ASmallFlashCountsAsMuchAsItsBrightness()
    {
        var before = new ushort[880 * 3];
        var now = new ushort[880 * 3];
        for (int cell = 400; cell < 412; cell++) now[cell * 3 + 2] = 60 * 16;
        Span<int> top = stackalloc int[12];
        Assert.Equal(60, Change(now, before, 16, top), 3);
        Assert.Equal(0, Change(before, before, 16, top), 3);
    }
}
