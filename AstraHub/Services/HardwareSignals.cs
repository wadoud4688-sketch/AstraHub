namespace AstraHub.Services;

// Les sondes sont indépendantes. Une limite de performance Windows ne donne pas sa cause.
public readonly record struct SensorCount(int Samples, int Alerts)
{
    internal SensorCount Observe(bool available, bool alert) =>
        available ? new(Samples + 1, Alerts + (alert ? 1 : 0)) : this;
    public static SensorCount operator +(SensorCount a, SensorCount b) =>
        new(a.Samples + b.Samples, a.Alerts + b.Alerts);
    internal bool Sustained(double minutes) => Alerts >= 30 && Alerts * 10d >= Math.Round(minutes * 60);
    internal string Status => Samples == 0 ? "indisponible" : $"{Alerts} / {Samples} relevés";
}

public readonly record struct ClockSamples(long SumMHz, int Count)
{
    internal ClockSamples Add(int mhz) => new(SumMHz + mhz, Count + 1);
    internal double Average => Count > 0 ? (double)SumMHz / Count : 0;
    public static ClockSamples operator +(ClockSamples a, ClockSamples b) => new(a.SumMHz + b.SumMHz, a.Count + b.Count);
}

public readonly record struct HardwareSignals(SensorCount Cpu, SensorCount Gpu, SensorCount Hotspot, SensorCount Limit,
    ClockSamples Warm = default, ClockSamples Cooler = default, double? PeakHotspot = null)
{
    internal static bool Valid(double? t) => t is > 0 and <= 150;
    internal static bool High(SystemSecond s) => Valid(s.CpuTemp) && s.CpuTemp >= 95 ||
        Valid(s.GpuTemp) && s.GpuTemp >= 90 || Valid(s.GpuHotspot) && s.GpuHotspot >= 105;
    internal HardwareSignals Observe(SystemSecond s, int? clock = null)
    {
        bool comparable = s.GpuUsage is >= 97 and <= 100 && Valid(s.GpuHotspot) && clock is > 0 and < 10000;
        return new(
        Cpu.Observe(Valid(s.CpuTemp), s.CpuTemp >= 95),
        Gpu.Observe(Valid(s.GpuTemp), s.GpuTemp >= 90),
        Hotspot.Observe(Valid(s.GpuHotspot), s.GpuHotspot >= 105),
        Limit.Observe(s.PerfLimitPercent is > 0 and <= 100, s.CpuLimited),
        comparable && s.GpuHotspot >= 105 ? Warm.Add(clock.GetValueOrDefault()) : Warm,
        comparable && s.GpuHotspot < 105 ? Cooler.Add(clock.GetValueOrDefault()) : Cooler,
        Max(PeakHotspot, Valid(s.GpuHotspot) ? s.GpuHotspot : null));
    }
    private static double? Max(double? a, double? b) => a > b ? a : b ?? a;
    internal string? ClockSummary() => Warm.Count >= 30 && Cooler.Count >= 30
        ? $"GPU chargé à 97 % ou plus · fréquence moyenne de {Cooler.Average:0} MHz sous 105 °C au point chaud et de {Warm.Average:0} MHz à partir de 105 °C. La scène et la puissance consommée peuvent aussi varier."
        : null;
    public static HardwareSignals operator +(HardwareSignals a, HardwareSignals b) =>
        new(a.Cpu + b.Cpu, a.Gpu + b.Gpu, a.Hotspot + b.Hotspot, a.Limit + b.Limit,
            a.Warm + b.Warm, a.Cooler + b.Cooler, Max(a.PeakHotspot, b.PeakHotspot));
    internal bool HeatSustained(double minutes) =>
        Cpu.Sustained(minutes) || Gpu.Sustained(minutes) || Hotspot.Sustained(minutes);
}
