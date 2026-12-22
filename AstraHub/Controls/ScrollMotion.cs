using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

/// <summary>Défilement animé vers une position, à la fréquence de l'écran. Un tour de molette reprend la main.</summary>
internal static class ScrollMotion
{
    private static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached("Offset", typeof(double), typeof(ScrollMotion),
        new PropertyMetadata(double.NaN, (d, e) => { if (d is ScrollViewer s && e.NewValue is double v && !double.IsNaN(v)) s.ScrollToVerticalOffset(v); }));

    public static void To(ScrollViewer view, double offset)
    {
        offset = Math.Clamp(offset, 0, view.ScrollableHeight);
        view.BeginAnimation(OffsetProperty, null);
        if (!PopupMotion.Enabled || !view.IsVisible) { view.ScrollToVerticalOffset(offset); return; }
        var move = new DoubleAnimation(view.VerticalOffset, offset, TimeSpan.FromMilliseconds(360)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop };
        int rate = Views.PageTransition.AnimationRate(view);
        if (rate > 60) Timeline.SetDesiredFrameRate(move, rate);
        void Stop(object? sender, EventArgs e)
        {
            view.PreviewMouseWheel -= Stop;
            view.PreviewMouseDown -= Stop;
            view.BeginAnimation(OffsetProperty, null);
        }
        view.PreviewMouseWheel += Stop;
        view.PreviewMouseDown += Stop;
        move.Completed += (_, _) => { view.PreviewMouseWheel -= Stop; view.PreviewMouseDown -= Stop; };
        view.BeginAnimation(OffsetProperty, move);
    }

    /// <summary>Amène un élément en haut de la vue.</summary>
    public static void To(ScrollViewer view, FrameworkElement target)
    {
        if (target.IsDescendantOf(view)) To(view, view.VerticalOffset + target.TranslatePoint(new Point(0, 0), view).Y);
    }
}
