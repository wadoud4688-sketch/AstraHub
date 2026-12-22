using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AstraHub.Controls;

/// <summary>Petit anneau de charge (0 à 100) avec son nom au centre : CPU, GPU, RAM sous le dock.</summary>
public class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(RingGauge),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Fond du disque : posé quand l'anneau est au-dessus d'une image de jeu, pour rester lisible.</summary>
    public static readonly DependencyProperty BaseProperty = DependencyProperty.Register(nameof(Base), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Base { get => (Brush?)GetValue(BaseProperty); set => SetValue(BaseProperty, value); }
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Text { get => (Brush)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public RingGauge()
    {
        Width = Height = 36;
        SetResourceReference(FillProperty, "Accent");
        SetResourceReference(TrackProperty, "Raise3");
        SetResourceReference(TextProperty, "TextDim");
    }

    protected override void OnRender(DrawingContext dc)
    {
        const double thickness = 4;
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= thickness * 2) return;
        double r = (size - thickness) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        if (Base != null) dc.DrawEllipse(Base, null, c, r, r);
        dc.DrawEllipse(null, new Pen(Track, thickness), c, r, r);
        double v = Math.Clamp(Value, 0, 100);
        if (v > 0.5)
        {
            double sweep = Math.Min(v, 99.9) / 100 * 360;
            double a0 = -90 * Math.PI / 180, a1 = (-90 + sweep) * Math.PI / 180;
            var start = new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0));
            var end = new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(start, false, false);
                ctx.ArcTo(end, new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, new Pen(Fill, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        if (Label.Length > 0)
        {
            var text = new FormattedText(Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 8.5, Text,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text, new Point(c.X - text.Width / 2, c.Y - text.Height / 2));
        }
    }
}
