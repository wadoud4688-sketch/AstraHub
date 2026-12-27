using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

/// <summary>Jauge circulaire animée (arc de 270°).</summary>
public class Gauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Gauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Gauge),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(Gauge),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x22, 0x28, 0x39)), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(Gauge),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    /// <summary>Piste aux couleurs du thème (claire en mode Clair).</summary>
    public Gauge() => SetResourceReference(TrackProperty, "Raise3");

    public void AnimateTo(double value)
    {
        var anim = new DoubleAnimation(Math.Clamp(value, 0, 100), TimeSpan.FromMilliseconds(700))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(anim, Motion.Calm);   // relancée à chaque mesure : inutile de la redessiner 280 fois par seconde
        BeginAnimation(ValueProperty, anim);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness) return;
        double r = (size - Thickness) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        DrawArc(dc, Track, center, r, 135, 270);
        DrawArc(dc, Stroke, center, r, 135, 270 * Math.Clamp(Value, 0, 100) / 100);
    }

    private void DrawArc(DrawingContext dc, Brush brush, Point c, double r, double startDeg, double sweepDeg)
    {
        if (sweepDeg < 0.5) return;
        sweepDeg = Math.Min(sweepDeg, 359.9);
        Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(At(startDeg), false, false);
            ctx.ArcTo(At(startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geo);
    }
}

/// <summary>Mini-courbe d'historique (60 dernières valeurs, de 0 à 100).</summary>
public class Sparkline : FrameworkElement
{
    private readonly Queue<double> _values = new();
    public Brush Stroke { get; set; } = Brushes.White;
    public int Capacity { get; set; } = 60;

    /// <summary>Remplace la courbe par des mesures déjà connues.</summary>
    public void Fill(IEnumerable<double> values) { _values.Clear(); foreach (double v in values) Push(v); }

    public void Push(double value)
    {
        _values.Enqueue(Math.Clamp(value, 0, 100));
        while (_values.Count > Capacity) _values.Dequeue();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_values.Count < 2 || ActualWidth < 4 || ActualHeight < 4) return;
        double w = ActualWidth, h = ActualHeight - 2, step = w / (Capacity - 1);
        double x0 = w - (_values.Count - 1) * step;
        var points = _values.Select((v, i) => new Point(x0 + i * step, 1 + h - v / 100 * h)).ToList();

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            ctx.PolyLineTo(points.Skip(1).ToList(), true, true);
        }
        var fill = new StreamGeometry();
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, ActualHeight), true, true);
            ctx.PolyLineTo(points, false, false);
            ctx.LineTo(new Point(points[^1].X, ActualHeight), false, false);
        }
        var fillBrush = Stroke.Clone();
        fillBrush.Opacity = 0.13;
        dc.DrawGeometry(fillBrush, null, fill);
        dc.DrawGeometry(null, new Pen(Stroke, 1.6) { LineJoin = PenLineJoin.Round }, line);
    }
}

/// <summary>Chemin de fichier → image décodée à taille réduite, sans verrouiller le fichier.</summary>
public class CoverConverter : IValueConverter
{
    // Cartes de 128 et 140 DIP : même décodage, avec une marge pour le survol.
    internal static int CardWidth(double scale) => scale <= 1.5 ? 240 : scale <= 2 ? 300 : 360;

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        int width = parameter is "small" ? 96 : 360;
        if (parameter is "card" && Application.Current?.MainWindow is { } window)
            width = CardWidth(VisualTreeHelper.GetDpi(window).DpiScaleX);
        return CoverArt.Thumbnail(value as string, width);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is true) != Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
