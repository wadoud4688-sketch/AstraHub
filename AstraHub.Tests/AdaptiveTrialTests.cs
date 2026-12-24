using AstraHub.Services;
using Xunit;

public class AdaptiveTrialTests
{
    [Fact]
    public void AdaptiveActivationNeverRunsManualSteps()
    {
        string path = Path.Combine(Path.GetTempPath(), $"adaptive-{Guid.NewGuid():N}.json");
        var service = new BoostService(path);
        App.Settings.Adaptive = true;
        try
        {
            service.Apply();
            Assert.True(service.IsActive);
            Assert.True(service.Adaptive);
            var state = AstraHub.Core.Store.ReadJournal<BoostState>(path);
            Assert.True(state.Adaptive);
            Assert.False(state.RestorePending);
            Assert.Empty(state.Registry);
            Assert.Empty(state.StoppedServices);
            Assert.Empty(state.ClosedApps);
            Assert.Empty(state.GpuPower);
            Assert.Null(state.CreatedPowerScheme);
            App.Settings.Adaptive = false;
            Assert.True(service.Adaptive);
        }
        finally { App.Settings.Adaptive = false; service.Restore(); }
        Assert.False(File.Exists(path));
        Assert.False(service.NeedsRestore);
    }

    /// <summary>Partie simulee : bruit de mesure realiste, gain reel de chaque reglage choisi par le test.</summary>
    sealed class Game(int seed, double gpu = 99, double cpu = 60)
    {
        readonly Random _random = new(seed);
        public double Gpu = gpu, Fps = 120, Low = 90;
        public Dictionary<BoostAction, (double Fps, double Low)> Gain = [];
        double Noise(double sigma) => 1 + sigma * Math.Sqrt(-2 * Math.Log(1 - _random.NextDouble())) * Math.Cos(2 * Math.PI * _random.NextDouble());
        public void Play(AdaptiveTrial trial, int seconds)
        {
            for (int i = 0; i < seconds && !trial.Finished; i++)
            {
                double fps = Fps * Noise(.012), low = Low * Noise(.03);
                foreach (var action in trial.Desired)
                    if (Gain.TryGetValue(action, out var g)) { fps *= 1 + g.Fps; low *= 1 + g.Low; }
                trial.Observe(new(fps, Math.Min(low, fps), cpu, Gpu));
            }
        }
    }

    [Fact]
    public void RealGainIsKeptAndStaysOnDuringTheNextTrial()
    {
        var trial = new AdaptiveTrial([BoostAction.Plan, BoostAction.GpuPower]);
        var game = new Game(1) { Gain = { [BoostAction.GpuPower] = (.04, .04) } };
        while (trial.Decided.Count == 0) game.Play(trial, 1);
        Assert.Equal(AdaptiveTrial.Answer.Kept, trial.Decided[0].Answer);
        Assert.InRange(trial.Decided[0].Gain, 2, 6);
        Assert.Contains(BoostAction.GpuPower, trial.Desired);
        game.Play(trial, 60);
        Assert.Equal(BoostAction.Plan, trial.Trying);
        Assert.Contains(BoostAction.GpuPower, trial.Desired);
    }

    [Fact]
    public void NoiseAloneIsAlmostNeverKept()
    {
        int kept = 0;
        for (int seed = 0; seed < 300; seed++)
        {
            var trial = new AdaptiveTrial([BoostAction.Plan]);
            new Game(seed).Play(trial, 900);
            if (trial.Decided.Any(e => e.Answer == AdaptiveTrial.Answer.Kept)) kept++;
        }
        Assert.InRange(kept, 0, 9);
    }

    /// <summary>Les vraies parties ont un 1 % low bien plus agite que les FPS, avec des chutes brutales (explosion, chargement).</summary>
    [Fact]
    public void RestlessLowIsAlmostNeverTakenForAGain()
    {
        int kept = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var trial = new AdaptiveTrial([BoostAction.Plan]);
            for (int block = 0; block < 140 && !trial.Finished; block++)
            {
                double low = 90 * (1 + .12 * (random.NextDouble() - .5)) * (random.Next(8) == 0 ? .75 : 1), fps = 120 * (1 + .03 * (random.NextDouble() - .5));
                for (int i = 0; i < AdaptiveTrial.Rest + AdaptiveTrial.Measure; i++) trial.Observe(new(fps, low, 60, 80));
            }
            if (trial.Decided.Any(e => e.Answer == AdaptiveTrial.Answer.Kept)) kept++;
        }
        Assert.InRange(kept, 0, 8);
    }

    [Theory]
    [InlineData(-.03, -.03)]
    [InlineData(.03, -.08)]
    [InlineData(-.03, .08)]
    public void LossOnEitherSideIsNeverKept(double fps, double low)
    {
        for (int seed = 0; seed < 40; seed++)
        {
            var trial = new AdaptiveTrial([BoostAction.Plan]);
            new Game(seed) { Gain = { [BoostAction.Plan] = (fps, low) } }.Play(trial, 900);
            Assert.DoesNotContain(BoostAction.Plan, trial.Desired);
            Assert.DoesNotContain(trial.Decided, e => e.Answer == AdaptiveTrial.Answer.Kept);
        }
    }

    [Fact]
    public void CardSettingsWaitForABusyCard()
    {
        var trial = new AdaptiveTrial([BoostAction.GpuPower]);
        var game = new Game(3, gpu: 70);
        game.Play(trial, 120);
        Assert.Equal(BoostAction.None, trial.Trying);
        Assert.Empty(trial.Desired);
        game.Gpu = 99;
        game.Play(trial, 120);
        Assert.Equal(BoostAction.GpuPower, trial.Trying);
        var both = new AdaptiveTrial([BoostAction.Plan, BoostAction.GpuPower]);
        new Game(3).Play(both, 20);
        Assert.Equal(BoostAction.GpuPower, both.Trying);
    }

    [Fact]
    public void SceneChangeIsNotCountedAndAPauseKeepsTheEvidence()
    {
        var trial = new AdaptiveTrial([BoostAction.Plan]);
        for (int block = 0; block < 30; block++)
            for (int i = 0; i < AdaptiveTrial.Rest + AdaptiveTrial.Measure; i++)
                trial.Observe(new(block % 4 < 2 ? 100 : 130, 80, 60, 99));
        Assert.All(trial.All, e => Assert.All(e.Fps, v => Assert.InRange(Math.Abs(v), 0, .3)));

        var steady = new AdaptiveTrial([BoostAction.Plan]);
        new Game(5).Play(steady, 70);
        int pairs = steady.All.Single().Fps.Count;
        Assert.InRange(pairs, 1, AdaptiveTrial.MinPairs);
        steady.Observe(new(double.NaN, 0, 0, 0));
        Assert.Empty(steady.Desired);
        Assert.Equal(pairs, steady.All.Single().Fps.Count);
        steady.Remove(BoostAction.Plan);
        Assert.True(steady.Finished);
        Assert.Empty(steady.All);
    }

    // Trois reprises du meme passage de Cyberpunk 2077 : aucun effet reel, rien ne doit etre garde.
    [Fact]
    public void CyberpunkReferencePairsDoNotJustifyBoost()
    {
        (double, double)[] runs = [(129.27, 123.01), (128.78, 122.51), (128.53, 122.32), (128.25, 122.43), (128.44, 122.25), (127.94, 121.90), (127.72, 121.50)];
        var trial = new AdaptiveTrial([BoostAction.Plan]);
        for (int i = 0; i < 2000 && !trial.Finished; i++)
        {
            var (fps, low) = runs[i / 8 % runs.Length];
            trial.Observe(new(fps, low, 65, 77));
        }
        Assert.DoesNotContain(trial.Decided, e => e.Answer == AdaptiveTrial.Answer.Kept);
    }
}
