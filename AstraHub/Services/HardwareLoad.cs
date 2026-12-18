namespace AstraHub.Services;

/// <summary>Relevés système simultanés pendant le jeu. Aucun appel supplémentaire aux capteurs.</summary>
public readonly record struct HardwareLoad(int Samples, int GpuBusy, int CpuBusyWithGpuHeadroom,
    int HitchSamples, int GpuBusyDuringHitch)
{
    public HardwareLoad Observe(double cpu, double? gpu, bool hitch)
    {
        if (cpu is not (>= 0 and <= 100) || gpu is not (>= 0 and <= 100)) return this;
        bool busy = gpu >= 97;
        return new(Samples + 1, GpuBusy + (busy ? 1 : 0),
            CpuBusyWithGpuHeadroom + (cpu >= 90 && gpu < 85 ? 1 : 0),
            HitchSamples + (hitch ? 1 : 0), GpuBusyDuringHitch + (busy && hitch ? 1 : 0));
    }

    public static HardwareLoad operator +(HardwareLoad a, HardwareLoad b) =>
        new(a.Samples + b.Samples, a.GpuBusy + b.GpuBusy,
            a.CpuBusyWithGpuHeadroom + b.CpuBusyWithGpuHeadroom,
            a.HitchSamples + b.HitchSamples, a.GpuBusyDuringHitch + b.GpuBusyDuringHitch);

    // Seuils de tri pour proposer un essai. La charge inclut les autres applications.
    internal bool CpuPressure => Samples >= 30 && CpuBusyWithGpuHeadroom >= Samples * 0.5;

    internal string? Summary()
    {
        if (Samples < 30) return null;
        string finding = CpuPressure
            ? "Vérifiez les tâches en arrière-plan avant de tester un réglage CPU."
            : GpuBusy >= Samples * 0.8
                ? "Comparez la même scène avec une résolution de rendu réduite."
                : "Aucune saturation durable identifiée. Vérifiez aussi la limite de FPS.";
        string hitches = HitchSamples > 0
            ? $" GPU à ≥ 97 % sur {GpuBusyDuringHitch}/{HitchSamples} relevés avec saccades." : "";
        return $"Charge système sur {Samples} relevés · GPU ≥ 97 % sur {100d * GpuBusy / Samples:0} % des relevés · " +
            $"CPU ≥ 90 % avec GPU < 85 % sur {100d * CpuBusyWithGpuHeadroom / Samples:0} %.{hitches} {finding}";
    }
}
