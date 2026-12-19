namespace AstraHub.Services;

// Un couple par seconde, issu du même instantané ADLX. Uniquement la carte entière.
public readonly record struct GpuWindow(int Count, double Watts, long MHz, double Peak)
{
    internal GpuWindow Add(double watts, int clock) => new(Count + 1, Watts + watts, MHz + clock, Math.Max(watts, Peak));
    public static GpuWindow operator +(GpuWindow a, GpuWindow b) =>
        new(a.Count + b.Count, a.Watts + b.Watts, a.MHz + b.MHz, Math.Max(a.Peak, b.Peak));
    internal string Mean => Count == 0 ? "indisponible" : $"{Watts / Count:0.#} W · {(double)MHz / Count:0} MHz";
}

public readonly record struct GpuPowerReport(int? Adapter, bool Mixed, GpuWindow All, GpuWindow Smooth,
    GpuWindow Hitch, int? EndOffset)
{
    internal GpuPowerReport Observe(int? id, double? watts, int? clock, double? usage, bool hitch)
    {
        if (Mixed || id is not int gpu) return this;
        if (Adapter != null && Adapter != gpu) return new(null, true, default, default, default, null);
        if (watts is not double w || w is not (> 0 and < 2000) || clock is not int c || c is not (> 0 and < 10000)) return this;
        bool busy = usage is >= 97 and <= 100;
        return this with { Adapter = gpu, All = All.Add(w,c),
            Smooth = busy && !hitch ? Smooth.Add(w,c) : Smooth,
            Hitch = busy && hitch ? Hitch.Add(w,c) : Hitch };
    }

    internal GpuPowerReport Merge(GpuPowerReport other)
    {
        if (Mixed || other.Mixed || Adapter != null && other.Adapter != null && Adapter != other.Adapter)
            return new(null, true, default, default, default, null);
        if (Adapter == null) return other;
        if (other.Adapter == null) return this;
        return new(Adapter, false, All + other.All, Smooth + other.Smooth, Hitch + other.Hitch,
            EndOffset == other.EndOffset ? EndOffset : null);
    }

    internal string? Summary()
    {
        if (Mixed) return "Plusieurs cartes graphiques détectées. Mesures de puissance séparées indisponibles.";
        if (All.Count == 0) return null;
        string text = $"Carte entière · {All.Mean} en moyenne sur {All.Count} relevés. Pic mesuré de {All.Peak:0.#} W.";
        if (EndOffset is int offset)
            text += $" Limite AMD en fin de suivi · {offset:+0;-0;0} % par rapport au réglage d’usine. Ce réglage ne prouve pas que la limite a été atteinte.";
        if (Hitch.Count >= 5 && Smooth.Count >= 30)
            text += $"\nÀ partir de 97 % de charge GPU\nAvec saccades ({Hitch.Count}) · {Hitch.Mean}\nSans saccade ({Smooth.Count}) · {Smooth.Mean}";
        return text;
    }
}
