namespace AstraHub.Services;

// Une observation par seconde mesurée. Les périodes sans capteur ne servent jamais de témoin.
public readonly record struct PressureSeries(int Samples, int High, int Hitches, int HighHitches, double? Peak)
{
    internal PressureSeries Add(double? value, bool high, bool hitch)
    {
        if (value is not double v || !double.IsFinite(v) || v < 0) return this;
        return new(Samples + 1, High + (high ? 1 : 0), Hitches + (hitch ? 1 : 0),
            HighHitches + (high && hitch ? 1 : 0), Math.Max(v, Peak ?? 0));
    }

    public static PressureSeries operator +(PressureSeries a, PressureSeries b) =>
        new(a.Samples + b.Samples, a.High + b.High, a.Hitches + b.Hitches, a.HighHitches + b.HighHitches,
            a.Peak > b.Peak ? a.Peak : b.Peak ?? a.Peak);

    internal bool Comparable => High >= 30 && Samples - High >= 30 && Hitches >= 5;
    internal bool Associated => Comparable && HighHitches >= 3 &&
        HighHitches / (double)High >= 2.0 * (Hitches - HighHitches) / (Samples - High) + .01;
    internal string Evidence => Comparable
        ? $"Secondes avec saccade sous pression {HighHitches}/{High}, hors pression {Hitches - HighHitches}/{Samples - High}. Une association ne prouve pas la cause."
        : $"Sous pression pendant {High} des {Samples} relevés. Comparaison insuffisante ou trop peu de saccades.";
}

public readonly record struct ResourcePressure(PressureSeries Video, PressureSeries Memory, PressureSeries Disk)
{
    public PressureSeries Cpu { get; init; }
    public PressureSeries Gpu { get; init; }

    internal IEnumerable<(string Code, PressureSeries Series)> Associations()
    {
        if (Cpu.Associated) yield return ("cpu", Cpu);
        if (Gpu.Associated) yield return ("gpu", Gpu);
        if (Video.Associated) yield return ("vram", Video);
        if (Memory.Associated) yield return ("ram", Memory);
        if (Disk.Associated) yield return ("slowdisk", Disk);
    }

    internal static bool LowRam(SystemSecond s) => s.RamAvailPercent is >= 0 and < 6;
    internal static bool SlowVolume(SystemSecond s) => s.DiskMeasured && s.DiskLatencyMs >= 80 &&
        (s.GameReadMBps >= 1 || s.GameWriteMBps >= 1 || s.GameHardFaults >= 50);
    internal ResourcePressure Observe(SystemSecond s, bool hitch) => new(
        Video.Add(s.VramPercent is >= 0 and <= 100 ? s.VramPercent : null, s.VramPercent >= 95, hitch),
        Memory.Add(s.RamAvailPercent is >= 0 and <= 100 ? 100 - s.RamAvailPercent : null, LowRam(s), hitch),
        Disk.Add(s.DiskMeasured ? s.DiskLatencyMs : null, SlowVolume(s), hitch))
    {
        Cpu = Cpu.Add(s.CpuTotal is >= 0 and <= 100 ? s.CpuTotal : null, s.CpuTotal >= 90, hitch),
        Gpu = Gpu.Add(s.GpuUsage is >= 0 and <= 100 ? s.GpuUsage : null, s.GpuUsage >= 97, hitch)
    };
    public static ResourcePressure operator +(ResourcePressure a, ResourcePressure b) =>
        new(a.Video + b.Video, a.Memory + b.Memory, a.Disk + b.Disk)
        { Cpu = a.Cpu + b.Cpu, Gpu = a.Gpu + b.Gpu };
}
