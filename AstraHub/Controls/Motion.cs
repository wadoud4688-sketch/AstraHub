using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Core;

namespace AstraHub.Controls;

/// <summary>
/// Cadence et courbe communes. Les animations courtes suivent la fréquence de l'écran ; celles qui tournent sans fin restent à
/// 60 images par seconde (voir Endless), pour ne pas faire travailler le PC pour rien.
/// </summary>
internal static class Motion
{
    /// <summary>Cadence des animations sans fin et des jauges relancées à chaque seconde.</summary>
    internal const int Calm = 60;

    /// <summary>Départ franc, arrivée douce.</summary>
    internal static readonly IEasingFunction Soft = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>À appeler une fois, avant la première animation.</summary>
    /// <param name="hz">Fréquence de l'écran principal ; 60 sans carte graphique pour dessiner.</param>
    internal static void Start(int hz)
    {
        try { Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata { DefaultValue = Math.Clamp(hz, Calm, 280) }); }
        catch (Exception ex) { Log.Error("Cadence des animations", ex); }
    }

    internal static int ScreenRate(bool software) =>
        software || RenderCapability.Tier < 0x20000 || System.Windows.Forms.Screen.PrimaryScreen is not { } screen ? Calm : Screens.CurrentHz(screen.DeviceName);

    /// <summary>Fondu ou déplacement court vers une valeur.</summary>
    internal static DoubleAnimation To(double to, int ms) => new(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Soft };

    internal static DoubleAnimation To(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Soft };

    private static T Frozen<T>(T value) where T : Freezable { value.Freeze(); return value; }
}
