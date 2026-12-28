using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

internal static class PopupMotion
{
    internal static bool Enabled => Forced ?? SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    /// <summary>Contrôles : rejoue le réglage « effets d'animation » de Windows, sans y toucher.</summary>
    internal static bool? Forced;

    internal static void Attach(Window window)
    {
        window.Loaded += (_, _) => Enter((FrameworkElement)window.Content);
    }

    private static DoubleAnimation Fade(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms))
    {
        FillBehavior = FillBehavior.Stop,
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
    };

    internal static void Enter(FrameworkElement panel, bool? animate = null)
    {
        bool move = animate ?? Enabled;
        panel.Opacity = 1;
        panel.BeginAnimation(UIElement.OpacityProperty, move ? Fade(0, 1, 150) : null);
        if (panel.RenderTransform == Transform.Identity) panel.RenderTransform = new TranslateTransform();
        if (panel.RenderTransform is TranslateTransform shift && !shift.IsFrozen)
            shift.BeginAnimation(TranslateTransform.YProperty, move ? Fade(8, 0, 180) : null);
    }

    internal static void Exit(FrameworkElement panel, Action done, bool? animate = null)
    {
        double from = panel.Opacity;
        panel.Opacity = 0;
        if (!(animate ?? Enabled) || !panel.IsVisible)
        {
            panel.BeginAnimation(UIElement.OpacityProperty, null);
            done();
            return;
        }
        var fade = Fade(from, 0, 140);
        fade.Completed += (_, _) => done();
        panel.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
