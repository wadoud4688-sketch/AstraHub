using System.Windows;
using System.Windows.Media;

namespace AstraHub.Controls;

/// <summary>Profil du verre au repos et à l’appui. Les brosses sont partagées, sans effet de flou.</summary>
public sealed class GlassDepth : FrameworkElement
{
    public static readonly DependencyProperty RadiusProperty = GlassSurface.RadiusProperty.AddOwner(
        typeof(GlassDepth), new FrameworkPropertyMetadata(new CornerRadius(10), FrameworkPropertyMetadataOptions.AffectsRender));
    public CornerRadius Radius { get => (CornerRadius)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public static readonly DependencyProperty DownProperty = DependencyProperty.Register(nameof(Down), typeof(bool),
        typeof(GlassDepth), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Down { get => (bool)GetValue(DownProperty); set => SetValue(DownProperty, value); }

    public GlassDepth() => IsHitTestVisible = false;

    private static LinearGradientBrush Profile(params (double position, int alpha)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(.5,0), EndPoint = new Point(.5,1) };
        foreach (var (position, alpha) in stops)
        {
            byte shade = alpha >= 0 ? (byte)255 : (byte)0;
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Abs(alpha), shade, shade, shade), position));
        }
        brush.Freeze();
        return brush;
    }

    private static readonly Brush Dome = Profile((0,27),(.25,12),(.59,0),(.60,-1),(1,-9));
    private static readonly Brush Inset = Profile((0,-34),(.55,-9),(.76,-1),(.77,0),(1,12));

    protected override void OnRender(DrawingContext dc)
    {
        if (SystemParameters.HighContrast || ActualWidth < 5 || ActualHeight < 5) return;
        double w = ActualWidth, h = ActualHeight;
        double r = Math.Min(Radius.TopLeft, Math.Min(w,h)/2);
        dc.DrawRoundedRectangle(Down ? Inset : Dome, null, new Rect(0,0,w,h), r,r);
    }
}
