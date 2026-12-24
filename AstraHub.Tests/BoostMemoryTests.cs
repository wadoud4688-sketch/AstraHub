using AstraHub.Core;
using AstraHub.Services;
using Xunit;

public sealed class BoostMemoryTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("astra-memory-").FullName;
    string FilePath => Path.Combine(root, "boost_memoire.json");
    static readonly DateTime Now = new(2026, 12, 23, 22, 0, 0);
    const string Card = "Carte de test · Pilote 1";

    public void Dispose() => Directory.Delete(root, true);

    static AdaptiveTrial.Evidence Known(BoostAction action, double gain, AdaptiveTrial.Answer answer) =>
        new(action) { Fps = [.. Enumerable.Repeat(gain, 8)], Low = [.. Enumerable.Repeat(gain, 8)], Answer = answer };

    void Learn(params AdaptiveTrial.Evidence[] evidence) =>
        new BoostMemory(FilePath).Learn("jeu", "Jeu", Card, new AdaptiveTrial(evidence), Now);

    [Fact]
    public void ProvenSettingIsAppliedFromTheFirstSecondOfTheNextGame()
    {
        Learn(Known(BoostAction.Plan, .03, AdaptiveTrial.Answer.Kept));
        var trial = new AdaptiveTrial(new BoostMemory(FilePath).Recall("jeu", Card, [BoostAction.Plan], Now.AddDays(1)));
        Assert.Equal([BoostAction.Plan], trial.Desired);
        Assert.True(trial.Finished);
        Assert.InRange(trial.Decided[0].Gain, 2.9, 3.2);
    }

    [Fact]
    public void AnUnfinishedTrialContinuesInTheNextGame()
    {
        Learn(Known(BoostAction.Plan, .01, AdaptiveTrial.Answer.Open));
        var again = new BoostMemory(FilePath).Recall("jeu", Card, [BoostAction.Plan], Now.AddDays(2)).Single();
        Assert.Equal(AdaptiveTrial.Answer.Open, again.Answer);
        Assert.Equal(8, again.Fps.Count);
    }

    [Theory]
    [InlineData("Carte de test · Pilote 2", 1, true)]
    [InlineData(Card, 31, true)]
    [InlineData(Card, 15, false)]
    [InlineData(Card, -1, true)]
    public void NewDriverOrOldResultStartsAgain(string card, int days, bool kept)
    {
        Learn(kept ? Known(BoostAction.Plan, .03, AdaptiveTrial.Answer.Kept) : Known(BoostAction.Plan, 0, AdaptiveTrial.Answer.Dropped));
        var again = new BoostMemory(FilePath).Recall("jeu", card, [BoostAction.Plan], Now.AddDays(days)).Single();
        Assert.Equal(AdaptiveTrial.Answer.Open, again.Answer);
        Assert.Empty(again.Fps);
    }

    [Fact]
    public void AKnownAnswerKeepsItsDateSoItIsCheckedAgainOneDay()
    {
        Learn(Known(BoostAction.Plan, .03, AdaptiveTrial.Answer.Kept));
        var memory = new BoostMemory(FilePath);
        for (int day = 5; day <= 30; day += 5)
            memory.Learn("jeu", "Jeu", Card, new AdaptiveTrial(memory.Recall("jeu", Card, [BoostAction.Plan], Now.AddDays(day))), Now.AddDays(day));
        Assert.Equal(AdaptiveTrial.Answer.Open, memory.Recall("jeu", Card, [BoostAction.Plan], Now.AddDays(31)).Single().Answer);
    }

    /// <summary>Réglage retiré depuis (puissance de la carte) : sa ligne est ignorée, le reste du fichier sert encore.</summary>
    [Fact]
    public void ASettingThatNoLongerExistsIsIgnored()
    {
        Learn(Known(BoostAction.Plan, .03, AdaptiveTrial.Answer.Kept));
        var data = Store.Load<BoostMemory.Data>(FilePath);
        var old = new BoostMemory.Line { Action = "GpuPower", Answer = "Kept", At = Now, Fps = [.03], Low = [.03] };
        data.Games["jeu"].Lines.Insert(0, old);
        Store.Save(FilePath, data);
        Assert.Null(BoostMemory.Evidence(old));
        var trial = new AdaptiveTrial(new BoostMemory(FilePath).Recall("jeu", Card, [BoostAction.Plan], Now.AddDays(1)));
        Assert.Equal([BoostAction.Plan], trial.Desired);
    }

    [Fact]
    public void NothingIsWrittenBeforeAMeasure()
    {
        new BoostMemory(FilePath).Learn("jeu", "Jeu", Card, new AdaptiveTrial([BoostAction.Plan]), Now);
        Assert.False(File.Exists(FilePath));
    }
}

public class LatencyAdviceTests
{
    [Theory]
    [InlineData(8.6, 122, "Bascule immédiate", false, LatencyAdvice.Case.Clear)]     // Cyberpunk 2077
    [InlineData(12.7, 109, "Bascule immédiate", true, LatencyAdvice.Case.Clear)]     // Path of Exile 2
    [InlineData(4.4, 338, "Bascule immédiate", true, LatencyAdvice.Case.Clear)]      // Counter-Strike 2
    [InlineData(9.7, 278, "VSync", false, LatencyAdvice.Case.VSync)]                 // 60 Seconds!
    [InlineData(11.6, 142, "VSync", false, LatencyAdvice.Case.VSync)]                // FC 27
    [InlineData(20, 120, "Bascule immédiate", true, LatencyAdvice.Case.Queue)]
    [InlineData(20, 120, "Composée par Windows", true, LatencyAdvice.Case.Composed)]
    [InlineData(0, 120, "VSync", true, LatencyAdvice.Case.Unknown)]
    public void MeasuredGamesGetTheRightCause(double ms, double fps, string mode, bool on, object cause)
    {
        var expected = (LatencyAdvice.Case)cause;
        var result = LatencyAdvice.For(ms, fps, mode, on);
        Assert.Equal(expected, result.Case);
        Assert.NotEmpty(result.Advice);
        if (expected == LatencyAdvice.Case.Clear) Assert.Equal(0, result.Saving);
        if (expected == LatencyAdvice.Case.VSync) Assert.InRange(result.Saving, 1, ms);
    }

    [Fact]
    public void OnlyTheLastLongEnoughGameIsShown()
    {
        PlaySession Played(string key, int day, double minutes, double ms) => new() { Key = key, Name = key, Start = new(2026, 12, day), Perf = new() { Minutes = minutes, Fps = 100, LatencyMs = ms } };
        var rows = LatencyAdvice.Games([Played("a", 1, 10, 30), Played("a", 5, 10, 11), Played("a", 6, 1, 50), Played("b", 7, 20, 12), new() { Key = "c" }], 5);
        Assert.Equal(["b", "a"], rows.Select(r => r.Name));
        Assert.Equal(11, rows[1].Perf.LatencyMs);
    }
}
