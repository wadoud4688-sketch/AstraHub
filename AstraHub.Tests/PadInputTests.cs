using AstraHub.Core;
using Xunit;

public class PadInputTests
{
    private static uint Bits(params Pad[] pads) => pads.Aggregate(0u, (all, p) => all | PadInput.Bit(p));

    [Theory]
    [InlineData(280)]
    [InlineData(60)]
    public void HeldDirectionRepeatsAtASteadyPace(int hz)
    {
        var input = new PadInput();
        var at = new List<double>();
        for (double t = 0; t <= 2030; t += 1000.0 / hz) input.Step(Bits(Pad.Right), t, _ => at.Add(t));
        // Un appui, puis une répétition à 380 ms et toutes les 110 ms : 15 à 2030 ms, quelle que soit la fréquence de l'écran.
        Assert.Equal(1 + 15, at.Count);
        for (int i = 1; i < at.Count; i++) Assert.InRange(at[i] - (380 + (i - 1) * 110), -0.001, 1000.0 / hz + 0.001);
    }

    [Fact]
    public void ALongStopIsNotFollowedByABurst()
    {
        var input = new PadInput();
        int count = 0;
        input.Step(Bits(Pad.Down), 0, _ => count++);
        input.Step(Bits(Pad.Down), 2000, _ => count++);
        for (double t = 2003; t < 2100; t += 3.5) input.Step(Bits(Pad.Down), t, _ => count++);
        Assert.Equal(2, count);
    }

    [Fact]
    public void ButtonsDoNotRepeat()
    {
        var input = new PadInput();
        var seen = new List<Pad>();
        for (double t = 0; t < 3000; t += 10) input.Step(Bits(Pad.A), t, seen.Add);
        input.Step(0, 3000, seen.Add);
        input.Step(Bits(Pad.A, Pad.LB), 3010, seen.Add);
        Assert.Equal([Pad.A, Pad.A, Pad.LB], seen);
    }

    [Fact]
    public void AThumbTremblingOnTheLimitCountsOnce()
    {
        var input = new PadInput();
        int count = 0;
        double t = 0;
        foreach (double x in new[] { 0.3, 0.56, 0.53, 0.57, 0.5, 0.56, 0.48, 0.6, 0.2, 0 }) input.Step(input.Stick(x, 0), t += 4, _ => count++);
        Assert.Equal(1, count);
        t = 1000;
        foreach (int v in new[] { 0, 122, 118, 125, 110, 121, 90, 10 }) input.Step(input.Triggers(v, 0), t += 4, _ => count++);
        Assert.Equal(2, count);
    }

    [Fact]
    public void ASlantedStickKeepsItsDirection()
    {
        var input = new PadInput();
        Assert.Equal(Bits(Pad.Right), input.Stick(0.7, 0.6));
        Assert.Equal(Bits(Pad.Right), input.Stick(0.65, 0.7));   // un peu plus haut que droit : toujours à droite
        Assert.Equal(Bits(Pad.Up), input.Stick(0.5, 0.8));       // nettement vers le haut : la direction change
        Assert.Equal(Bits(Pad.Down), input.Stick(0.1, -0.9));    // demi-tour immédiat
        Assert.Equal(0u, input.Stick(0.1, -0.3));
    }

    [Fact]
    public void AfterALostControllerTheNextPressCounts()
    {
        var input = new PadInput();
        int count = 0;
        input.Step(Bits(Pad.A), 0, _ => count++);
        input.Clear();
        input.Step(Bits(Pad.A), 5, _ => count++);
        Assert.Equal(2, count);
    }
}
