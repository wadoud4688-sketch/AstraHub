namespace AstraHub.Services;

// Un couple par seconde, issu du même instantané ADLX. Uniquement la carte entière.
public readonly record struct GpuWindow(int Count, double Watts, long MHz, double Peak)
{
    internal GpuWindow Add(double watts, int clock) => new(Count + 1, Watts + watts, MHz + clock, Math.Max(watts, Peak));
    public static GpuWindow operator +(GpuWindow a, GpuWindow b) =>
        new(a.Count + b.Count, a.Watts + b.Watts, a.MHz + b.MHz, Math.Max(a.Peak, b.Peak));
    internal string Mean => Count == 0 ? "indisponible" : $"{Watts / Count:0.#} W · {(double)MHz / Count:0} MHz";
}

public readonly record struct GpuRange(int Count, double Sum, double Min, double Max)
{
    internal GpuRange Add(double value) => Count == 0 ? new(1, value, value, value) :
        new(Count + 1, Sum + value, Math.Min(Min, value), Math.Max(Max, value));
    public static GpuRange operator +(GpuRange a, GpuRange b) => a.Count == 0 ? b : b.Count == 0 ? a :
        new(a.Count + b.Count, a.Sum + b.Sum, Math.Min(a.Min, b.Min), Math.Max(a.Max, b.Max));
}

public readonly record struct GpuPowerReport(int? Adapter, bool Mixed, GpuWindow All, GpuWindow Smooth,
    GpuWindow Hitch, int? EndOffset, int? StartOffset = null, GpuRange BusyClock = default,
    GpuRange Board = default, bool DifferentLimits = false, int? MergedOffset = null)
{
    internal bool Changed => DifferentLimits || StartOffset.HasValue && EndOffset.HasValue && StartOffset != EndOffset;
    // Conserver une valeur connue pour les comparaisons ultérieures, sans l'afficher
    // comme un relevé de début ou de fin si une session ne la renseignait pas.
    private int? KnownOffset => EndOffset ?? StartOffset ?? MergedOffset;
    internal bool Conflicts(GpuPowerReport other) => KnownOffset is int a && other.KnownOffset is int b && a != b;
    internal bool OtherCard(GpuPowerReport other) =>
        Mixed || other.Mixed || Adapter is int a && other.Adapter is int b && a != b;

    internal static int? Offset(IEnumerable<Core.AmdPower> limits, int gpu)
    {
        string key = $"gpu:{gpu}";
        foreach (var limit in limits)
            if (limit.Key == key && limit.Value >= limit.Min && limit.Value <= limit.Max) return limit.Value;
        return null;
    }

    internal GpuPowerReport Observe(int? id, double? watts, int? clock, double? usage, bool hitch)
    {
        if (Mixed || id is not int gpu) return this;
        if (Adapter != null && Adapter != gpu) return new(null, true, default, default, default, null);
        bool busy = usage is >= 97 and <= 100;
        bool validW = watts is > 0 and < 2000, validC = clock is > 0 and < 10000;
        if (!validW && !validC) return this;
        double w = watts.GetValueOrDefault();
        int c = clock.GetValueOrDefault();
        bool paired = validW && validC;
        return this with { Adapter = gpu,
            Board = validW ? Board.Add(w) : Board,
            BusyClock = busy && validC ? BusyClock.Add(c) : BusyClock,
            All = paired ? All.Add(w,c) : All,
            Smooth = paired && busy && !hitch ? Smooth.Add(w,c) : Smooth,
            Hitch = paired && busy && hitch ? Hitch.Add(w,c) : Hitch };
    }

    internal GpuPowerReport Merge(GpuPowerReport other)
    {
        if (OtherCard(other))
            return new(null, true, default, default, default, null);
        if (Adapter == null) return other;
        if (other.Adapter == null) return this;
        return new(Adapter, false, All + other.All, Smooth + other.Smooth, Hitch + other.Hitch,
            EndOffset == other.EndOffset ? EndOffset : null,
            StartOffset == other.StartOffset ? StartOffset : null,
            BusyClock + other.BusyClock, Board + other.Board, Changed || other.Changed || Conflicts(other),
            KnownOffset ?? other.KnownOffset);
    }

    internal string? Summary()
    {
        if (Mixed) return "Plusieurs cartes graphiques détectées. Mesures de puissance séparées indisponibles.";
        var lines = new List<string>();
        if (All.Count > 0 && (Board.Count == 0 || Board.Count == All.Count && Board.Sum == All.Watts))
            lines.Add($"Carte entière · {All.Mean} en moyenne sur {All.Count} relevés simultanés. Pic mesuré de {All.Peak:0.#} W.");
        else
        {
            if (Board.Count > 0)
                lines.Add($"Carte entière · {Board.Sum / Board.Count:0.#} W en moyenne, pic mesuré de {Board.Max:0.#} W ({Board.Count} relevés).");
            if (All.Count > 0)
                lines.Add($"Puissance et fréquence simultanées · {All.Mean} en moyenne ({All.Count} relevés).");
        }
        if (BusyClock.Count > 0)
            lines.Add($"GPU chargé à 97 % ou plus · {BusyClock.Min:0} à {BusyClock.Max:0} MHz, moyenne {BusyClock.Sum / BusyClock.Count:0} MHz ({BusyClock.Count} relevés).");
        if (StartOffset.HasValue || EndOffset.HasValue)
        {
            static string Format(int? offset) => offset is int value ? $"{value:+0;-0;0} %" : "indisponible";
            lines.Add($"Décalage de limite AMD · début {Format(StartOffset)}, fin {Format(EndOffset)}. Ce réglage ne prouve pas que la limite a été atteinte.");
        }
        if (Changed) lines.Add("Réglages de puissance différents. Mesures exclues des comparaisons du Labo.");
        if (!Changed && Hitch.Count >= 5 && Smooth.Count >= 30)
        {
            double watts = Hitch.Watts / Hitch.Count - Smooth.Watts / Smooth.Count;
            double mhz = (double)Hitch.MHz / Hitch.Count - (double)Smooth.MHz / Smooth.Count;
            lines.Add($"À partir de 97 % de charge GPU\nAvec saccades ({Hitch.Count}) · {Hitch.Mean}\nSans saccade ({Smooth.Count}) · {Smooth.Mean}");
            lines.Add($"Écart moyen avec saccades · {watts:+0.#;-0.#;0} W · {mhz:+0;-0;0} MHz. La cause reste à vérifier.");
        }
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }
}
