using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Part de la carte graphique : quand une application de fond (navigateur, vidéo, lanceur) et le jeu demandent la carte en
/// même temps, Windows sert d'abord la classe la plus haute. L'application passe un cran sous la normale pendant la partie,
/// le jeu n'est pas touché. Une application qui a choisi sa propre classe est laissée telle quelle.
/// </summary>
internal static class GpuShare
{
    // D3DKMT_SCHEDULINGPRIORITYCLASS (d3dkmthk.h) : IDLE 0, BELOW_NORMAL 1, NORMAL 2, ABOVE_NORMAL 3, HIGH 4, REALTIME 5.
    private const int BelowNormal = 1, Normal = 2;

    [DllImport("gdi32.dll")] private static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr process, out int priority);
    [DllImport("gdi32.dll")] private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr process, int priority);

    /// <summary>Classe actuelle, null si le processus n'utilise pas la carte ou refuse la lecture.</summary>
    internal static int? Read(Process p) => D3DKMTGetProcessSchedulingPriorityClass(p.Handle, out int c) == 0 ? c : null;

    /// <summary>Un cran sous la normale. true si c'est fait et vérifié : c'est alors à <see cref="Reset"/> de la rendre.</summary>
    internal static bool Lower(Process p)
    {
        if (Read(p) != Normal || D3DKMTSetProcessSchedulingPriorityClass(p.Handle, BelowNormal) != 0) return false;
        return Read(p) == BelowNormal;
    }

    /// <summary>Classe normale rendue, sauf si l'application en a choisi une autre entre-temps.</summary>
    internal static bool Reset(Process p) =>
        Read(p) != BelowNormal || D3DKMTSetProcessSchedulingPriorityClass(p.Handle, Normal) == 0 && Read(p) == Normal;
}
