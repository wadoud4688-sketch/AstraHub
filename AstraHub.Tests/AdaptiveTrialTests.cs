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

    static AdaptiveTrial Trial() => new([BoostAction.Focus]);
    static void Block(AdaptiveTrial trial, double fps = 100, double low = 70, double cpu = 65, double gpu = 77)
    {
        for (int i = 0; i < 6; i++) trial.Observe(new(fps, low, cpu, gpu));
    }

    [Theory]
    [InlineData(105, 70)]
    [InlineData(100, 75)]
    public void RequiresTwoWinsAndRestoresOnRegression(double fps, double low)
    {
        var t = Trial();
        for (int i = 0; i < 2; i++)
        {
            Block(t);
            Assert.Equal(BoostAction.Focus, t.Desired);
            Block(t, fps, low);
            Assert.False(t.Confirmed);
            Assert.Equal(BoostAction.None, t.Desired);
        }
        Block(t);
        Assert.True(t.Confirmed);
        Assert.Equal(BoostAction.Focus, t.Desired);
        t.Observe(new(70, 50, 50, 70));
        Assert.False(t.Confirmed);
        Assert.Equal(BoostAction.None, t.Desired);
        Assert.Equal(BoostAction.None, Trial().Desired);
    }

    [Theory]
    [InlineData(105, 63, 100, 105, 63)]
    [InlineData(101, 71, 100, 101, 71)]
    [InlineData(105, 70, 96, 105, 70)]
    [InlineData(105, 70, 100, 100, 70)]
    [InlineData(105, 70, 100, 100, 75)]
    public void RejectsNoiseTradeoffsAndDrift(double fps, double low, double reference, double second, double low2)
    {
        var t = Trial();
        Block(t); Block(t, fps, low); Block(t, reference); Block(t, second, low2); Block(t);
        Assert.True(t.Finished);
        Assert.False(t.Confirmed);
        Assert.Equal(BoostAction.None, t.Desired);
    }

    [Fact]
    public void MissingSensorCancelsAndGpuPressureDefers()
    {
        var t = Trial();
        Block(t, gpu: 99);
        Assert.Equal(BoostAction.None, t.Desired);
        Assert.Contains("GPU", t.Diagnosis);
        Block(t);
        Assert.Equal(BoostAction.Focus, t.Desired);
        t.Observe(new(100, 70, 50, double.NaN));
        Assert.Equal(BoostAction.None, t.Desired);
    }

    [Fact]
    public void CpuPressureReordersWithoutCombiningOptions()
    {
        var t = new AdaptiveTrial([BoostAction.Focus, BoostAction.Background, BoostAction.Plan]);
        Block(t, cpu: 95);
        Assert.Equal(BoostAction.Background, t.Desired);
        t.Reject("indisponible");
        Assert.Equal(BoostAction.None, t.Desired);
        Block(t);
        Assert.Equal(BoostAction.Plan, t.Desired);
    }

    [Theory]
    [InlineData(129.27,123.01,128.78,122.51,128.53,122.32)]
    [InlineData(128.53,122.32,128.25,122.43,128.44,122.25)]
    [InlineData(128.44,122.25,127.94,121.90,127.72,121.50)]
    public void CyberpunkReferencePairsDoNotJustifyBoost(double a, double al, double b, double bl, double c, double cl)
    {
        var t = Trial();
        Block(t,a,al); Block(t,b,bl); Block(t,c,cl);
        Assert.True(t.Finished);
        Assert.Equal(BoostAction.None, t.Desired);
    }
}
