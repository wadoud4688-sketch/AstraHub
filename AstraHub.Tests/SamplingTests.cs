using AstraHub.Core;
using Xunit;

public sealed class SamplingTests
{
    [Fact]
    public void IdleTimerStopsUntilNextGame()
    {
        var requests = new List<bool>();
        var gate = new SamplingGate(requests.Add);
        gate.Wake();
        Assert.False(gate.ShouldSample(gate.Generation, true, false));
        gate.Wake();
        Assert.True(gate.ShouldSample(gate.Generation, true, true));
        Assert.False(gate.ShouldSample(gate.Generation, true, false));
        Assert.Equal(new[] { true, false, true, false }, requests);
    }

    [Fact]
    public void OverlayAndBenchmarkCanOverlap()
    {
        var requests = new List<bool>();
        var gate = new SamplingGate(requests.Add);
        gate.Wake(true);
        gate.Wake(true);
        gate.Release();
        Assert.True(gate.ShouldSample(gate.Generation, true, false));
        gate.Release();
        Assert.False(gate.ShouldSample(gate.Generation, true, false));
        Assert.Equal(new[] { true, false }, requests);
    }

    [Fact]
    public void NewGameDuringPollKeepsTimerAwake()
    {
        var requests = new List<bool>();
        var gate = new SamplingGate(requests.Add);
        gate.Wake();
        int old = gate.Generation;
        gate.Wake();
        Assert.False(gate.ShouldSample(old, true, false));
        Assert.True(gate.ShouldSample(gate.Generation, true, true));
        Assert.Equal(new[] { true }, requests);
    }

    [Fact]
    public void DisablingStatsStopsMeasurementAndPreservesOverlayRequest()
    {
        var gate = new SamplingGate(_ => { });
        gate.Wake(true);
        Assert.False(gate.ShouldSample(gate.Generation, false, true));
        gate.Wake();
        Assert.True(gate.ShouldSample(gate.Generation, true, false));
    }

    [Fact]
    public void DelayedScanKeepsFullRequestAndResetsAfterResume()
    {
        var scan = new DeferredScan();
        Assert.Null(scan.Request(false, true));
        Assert.Null(scan.Request(true, true));
        Assert.Null(scan.Request(false, true));
        Assert.True(scan.Request(false, false));
        Assert.False(scan.Request(false, false));
    }
}
