using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Views;

namespace AstraHub.Controls;

/// <summary>Mouvements courts sur le contenu. La surface de clic garde ses dimensions.</summary>
public static class InteractionMotion
{
    private static readonly CubicEase Ease = CreateEase();
    private static CubicEase CreateEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private static DoubleAnimation? Tween(FrameworkElement owner, double from, double to, int ms)
    {
        if (!PopupMotion.Enabled || !owner.IsVisible || Math.Abs(to - from) < .00001) return null;
        var motion = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };
        int hz = PageTransition.AnimationRate(owner);
        if (hz > 60) Timeline.SetDesiredFrameRate(motion, hz);
        return motion;
    }

    public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached(
        "Lift", typeof(double), typeof(InteractionMotion), new PropertyMetadata(0d, (d,e) =>
        {
            if (d is not FrameworkElement item) return;
            if (item.RenderTransform == Transform.Identity) item.RenderTransform = new TranslateTransform();
            if (item.RenderTransform is not TranslateTransform shift || shift.IsFrozen) return;
            double from = shift.Y;
            shift.Y = PopupMotion.Enabled ? (double)e.NewValue : 0;
            shift.BeginAnimation(TranslateTransform.YProperty, Tween(item, from, shift.Y, shift.Y == 0 ? 205 : 155));
        }));
    public static double GetLift(DependencyObject item) => (double)item.GetValue(LiftProperty);
    public static void SetLift(DependencyObject item, double value) => item.SetValue(LiftProperty, value);

    public static readonly DependencyProperty RevealProperty = DependencyProperty.RegisterAttached(
        "Reveal", typeof(bool), typeof(InteractionMotion), new PropertyMetadata(false, (d,e) =>
        {
            if (d is not FrameworkElement item) return;
            double from = item.Opacity;
            bool show = (bool)e.NewValue;
            item.Opacity = show ? 1 : 0;
            item.BeginAnimation(UIElement.OpacityProperty, Tween(item, from, show ? 1 : 0, show ? 145 : 180));
        }));
    public static bool GetReveal(DependencyObject item) => (bool)item.GetValue(RevealProperty);
    public static void SetReveal(DependencyObject item, bool value) => item.SetValue(RevealProperty, value);

    public static readonly DependencyProperty OverProperty = DependencyProperty.RegisterAttached(
        "Over", typeof(bool), typeof(InteractionMotion), new PropertyMetadata(false, (d,e) =>
        {
            if (d is FrameworkElement root) Button(root);
        }));
    public static bool GetOver(DependencyObject item) => (bool)item.GetValue(OverProperty);
    public static void SetOver(DependencyObject item, bool value) => item.SetValue(OverProperty, value);

    internal static void Button(FrameworkElement root)
    {
        if (root.RenderTransform is not ScaleTransform scale) return;
        if (scale.IsFrozen) root.RenderTransform = scale = scale.Clone();
        bool down = GlassSurface.GetPressed(root);
        bool over = GetOver(root);
        double width = Math.Max(1, root.ActualWidth);
        // Une grande commande ne doit pas se contracter de plusieurs pixels à chaque extrémité.
        double target = !root.IsVisible || !PopupMotion.Enabled ? 1 :
            down ? 1 - Math.Min(.045, 3 / width) : over ? 1 + Math.Min(.022, 1.8 / width) : 1;
        double from = scale.ScaleX;
        scale.ScaleX = scale.ScaleY = target;
        var animation = Tween(root, from, target, down ? 66 : over ? 155 : 180);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }
}
