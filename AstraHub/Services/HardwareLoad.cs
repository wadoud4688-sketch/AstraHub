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
    // Le rapport compte une seconde par intervalle de collecte au premier plan.
    // Les anciennes sessions fusionnées sans capteurs restent dans le dénominateur.
    internal bool Covers(double minutes)
    {
        double seconds = Math.Round(minutes * 60);
        return Samples >= 30 && Samples <= seconds && Samples * 2d >= seconds;
    }
    internal bool CpuPressure => Samples >= 30 && CpuBusyWithGpuHeadroom >= Samples * 0.5;
    internal bool GpuPressure => Samples >= 30 && GpuBusy >= Samples * 0.8;

    internal string? Summary(double minutes)
    {
        if (Samples == 0) return null;
        if (!Covers(minutes))
            return $"Diagnostic incomplet · {Samples} relevés CPU et GPU simultanés. Il faut au moins 30 relevés couvrant la moitié du temps mesuré.";
        return $"Charge système · {Samples} relevés sur {minutes * 60:0} s\n" +
            $"GPU ≥ 97 % sur {100d * GpuBusy / Samples:0.#} % des relevés\n" +
            $"CPU ≥ 90 % avec GPU < 85 % sur {100d * CpuBusyWithGpuHeadroom / Samples:0.#} % des relevés";
    }

    internal string? HitchComparison(double minutes)
    {
        if (!Covers(minutes) || HitchSamples <= 0) return null;
        int lighter = Samples - GpuBusy, otherHitches = HitchSamples - GpuBusyDuringHitch;
        if (GpuBusyDuringHitch < 0 || GpuBusyDuringHitch > GpuBusy ||
            otherHitches < 0 || otherHitches > lighter) return null;

        // Comparer les taux conditionnels. Un GPU constamment chargé coïncide avec toutes
        // les saccades sans qu'on puisse estimer ce qui se passerait à charge moindre.
        if (GpuBusy < 30 || lighter < 30)
            return $"GPU à 97 % ou plus lors de {GpuBusyDuringHitch} des {HitchSamples} relevés avec saccades. " +
                "Comparaison impossible avec moins de 30 relevés dans chaque plage de charge.";
        return $"Relevés avec saccades selon la charge du GPU\n" +
            $"À 97 % ou plus · {GpuBusyDuringHitch}/{GpuBusy} ({100d * GpuBusyDuringHitch / GpuBusy:0.#} %)\n" +
            $"Sous 97 % · {otherHitches}/{lighter} ({100d * otherHitches / lighter:0.#} %)\n" +
            "La charge inclut les autres applications. Ces mesures seules ne déterminent pas la cause.";
    }
}
