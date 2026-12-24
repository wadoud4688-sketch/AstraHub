using AstraHub.Services;
using Xunit;
using static AstraHub.Services.MotionGain;

public sealed class MotionGainTests
{
    const long Frequency = 10_000_000;
    static long At(double seconds) => (long)(seconds * Frequency);

    /// <summary>Partie simulée : la vue tourne environ une seconde sur quatre, avec un nombre d'images qui dépend de la scène.</summary>
    sealed record World(double Boost = 1, double Turning = 1, int Moves = 40, double Fps = 120, double Noise = 0.03, bool Menu = false, bool Generated = false, double Scene = 1, int Seed = 5);

    static MotionGain Play(World w, bool? boost = true, MotionGain? into = null)
    {
        var random = new Random(w.Seed);
        var gain = into ?? new MotionGain(Frequency);
        double start = into == null ? 0 : 100_000, length = w.Moves * 4 + 8;
        bool Fast(double t) => t > 3 && t < length - 6 && t % 4 < 0.9;
        var images = new List<long>();
        double now = 0, scene = 1;
        for (int i = 0; now < length; i++)
        {
            images.Add(At(start + now));
            if (i % 400 == 0) scene = 1 + 0.2 * random.NextDouble();   // la scène change lentement
            double fps = w.Fps * scene * (now % 8 < 4 ? 1 : w.Scene) * (Fast(now) ? w.Boost * w.Turning : 1);
            double pace = w.Generated ? i % 2 == 0 ? 0.6 : 1.4 : 1;   // images générées : écarts irréguliers
            now += pace / fps * (1 + w.Noise * (random.NextDouble() * 2 - 1));
        }
        var times = images.ToArray();
        long[] Between(long from, long to) => times.Where(t => t >= from && t <= to).ToArray();
        var second = new List<Slot>();
        for (double t = 0; t + 0.05 <= length; t += 0.05)
        {
            second.Add(new(At(start + t), At(start + t + 0.05), Fast(t) ? 6000 * (0.6 + random.NextDouble()) : random.NextDouble() < 0.02 ? 300 : 0, !w.Menu));
            if (second.Count < 20) continue;
            gain.Add(second, boost);
            gain.Judge(Between);
            second.Clear();
        }
        return gain;
    }

    [Theory]
    [InlineData(1.25)]
    [InlineData(1.08)]
    [InlineData(1.0)]
    [InlineData(0.9)]
    public void Finds_the_real_effect(double boost)
    {
        var r = Play(new(Boost: boost)).Result(true)!;
        Assert.True(r.Moves >= 30, $"{r.Moves} mouvements");
        Assert.InRange(r.Percent, (boost - 1) * 100 - 1.5, (boost - 1) * 100 + 1.5);
        Assert.True(r.Margin < 3);
    }

    [Fact]
    public void Generated_images_do_not_change_the_result() => Assert.InRange(Play(new(Boost: 1.15, Generated: true)).Result(true)!.Percent, 13, 17);

    [Fact]
    public void Menus_pauses_and_unknown_states_are_left_out()
    {
        Assert.Null(Play(new(Boost: 1.3, Menu: true)).Result(true));
        Assert.Null(Play(new(Boost: 1.3), boost: null).Result(true));
        Assert.Null(Play(new(Boost: 1.3), boost: false).Result(true));
        Assert.Null(Play(new(Fps: 9)).Result(true));       // trop peu d'images pour comparer
        Assert.Null(Play(new(Scene: 2)).Result(true));     // la scène change pendant chaque mouvement
    }

    [Fact]
    public void Without_boost_the_same_game_is_the_witness()
    {
        // Tourner la vue coûte 6 % dans ce jeu ; Boost en rend 20.
        var game = Play(new(Turning: 0.94, Boost: 1.2));
        Play(new(Turning: 0.94, Seed: 9), boost: false, into: game);
        var (on, off) = (game.Result(true)!, game.Result(false)!);
        Assert.InRange(off.Percent, -8, -4);
        var v = Read(on, off, 50);
        Assert.Equal(1, v.Sure);
        Assert.InRange(v.Percent, 17, 23);
        Assert.InRange(v.Ms, -9.5, -7);
        Assert.InRange(Read(on, null, 50).Percent, 11, 15);
    }

    [Fact]
    public void Announces_only_what_is_sure()
    {
        MotionResult Of(double percent, double margin, int moves = 40) => new() { Percent = percent, Margin = margin, Moves = moves };
        Assert.Null(Read(Of(30, 1, Enough - 1), null, 50).Sure);
        var none = Of(0, 1);
        Assert.Equal(0, Read(Of(4, 5), none, 50).Sure);
        Assert.Equal(0, Read(Of(1.5, 0.5), none, 50).Sure);
        Assert.Equal(0, Read(Of(6, 1), Of(5, 1), 50).Sure);      // le témoin gagne autant : Boost n'y est pour rien
        Assert.Equal(-1, Read(Of(-8, 2), none, 50).Sure);
        Assert.True(Read(Of(-8, 2), none, 50).Ms > 0);
        // Sans témoin, tourner la vue peut coûter ce que Boost rend : seul un gain est annoncé.
        Assert.Equal(1, Read(Of(8, 2), null, 50).Sure);
        Assert.Null(Read(Of(-8, 2), null, 50).Sure);
        Assert.Null(Read(Of(0, 1), null, 50).Sure);
        Assert.Null(Read(Of(0, 1), Of(-6, 1, Enough - 1), 50).Sure);
        Assert.Equal(0, Read(Of(25, 2), null, 0).Ms);            // latence inconnue : aucun chiffre en ms
        Assert.Contains("Coupez Radeon Boost", Read(Of(0, 1), none, 50).Advice);
    }

    [Fact]
    public void Sessions_add_up()
    {
        var (a, b) = (new MotionResult { Percent = 10, Margin = 1, Moves = 60 }, new MotionResult { Percent = 20, Margin = 3, Moves = 10 });
        var both = MotionResult.Merge(a, b)!;
        Assert.Equal(70, both.Moves);
        Assert.InRange(both.Percent, 10.9, 11.1);
        Assert.True(both.Margin < 1);
        Assert.Same(a, MotionResult.Merge(a, null));
        Assert.Same(b, MotionResult.Merge(new(), b));
        Assert.Null(MotionResult.Merge(null, new()));
    }

    [Fact]
    public void A_change_of_state_drops_what_is_pending()
    {
        var gain = new MotionGain(Frequency);
        var slots = Enumerable.Range(0, 100).Select(i => new Slot(At(i * 0.05), At(i * 0.05 + 0.05), i is > 40 and < 60 ? 5000 : 0, true)).ToList();
        long[] images = Enumerable.Range(0, 1000).Select(i => At(i * 0.01)).ToArray();
        gain.Add(slots, true);
        gain.Forget();
        gain.Add([new(At(20), At(20.05), 0, true)], true);
        gain.Judge((_, _) => images);
        Assert.Empty(gain.Describe(true));
    }

    [Fact]
    public void A_few_strange_moves_do_not_change_the_result()
    {
        var gains = Enumerable.Range(0, 40).Select(i => Math.Log(1.1) + (i % 5 - 2) * 0.004).ToList();
        for (int i = 0; i < 5; i++) gains.Add(Math.Log(4));
        Assert.InRange(Sum(gains)!.Percent, 9, 11.5);
        Assert.Null(Sum([0.1, 0.1]));
    }
}
