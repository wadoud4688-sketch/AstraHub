using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Services;

namespace AstraHub.Controls;

/// <summary>Une courbe : ses mesures, son nom, sa couleur (« #22D3EE » ou clé du thème) et la façon d'écrire une valeur.</summary>
public sealed record ChartLine(History Data, string Name, string Tint, Func<double, string> Format, bool Fill = true)
{
    public Color Color => Tint.StartsWith('#') ? (Color)ColorConverter.ConvertFromString(Tint) : ((SolidColorBrush)Application.Current.FindResource(Tint)).Color;
}

/// <summary>
/// Courbes en direct sur la dernière minute (ou plus), placées d'après l'heure réelle des mesures : une pause laisse un trou,
/// elle n'est pas comblée. La souris montre les valeurs d'un instant. Le dessin n'est refait qu'à chaque mesure, avec un court
/// glissement : rien ne tourne entre deux.
/// </summary>
public sealed class LiveChart : FrameworkElement
{
    private readonly DrawingVisual _lines = new(), _hover = new();
    private readonly TranslateTransform _shift = new();
    private readonly List<(long At, double Value)> _points = new();
    private readonly Pen _grid = new(new SolidColorBrush(Color.FromArgb(0x1C, 0x8B, 0x94, 0xAD)), 1);
    private double _max = 100;
    private long _last;
    private double? _mouse;

    public IReadOnlyList<ChartLine> Lines { get; }
    /// <summary>Haut de l'échelle ; zéro : suit la plus forte valeur affichée.</summary>
    public double Maximum { get; init; } = 100;
    /// <summary>Plus petite échelle automatique (évite d'agrandir du bruit).</summary>
    public double Floor { get; init; } = 1;
    public Func<double, string> Axis { get; init; } = v => $"{v:0} %";
    public int Seconds { get; private set; } = 60;

    private const double Left = 0, Right = 0, Top = 8, Bottom = 20;

    public LiveChart(params ChartLine[] lines)
    {
        Lines = lines;
        ClipToBounds = true;
        _grid.Freeze();
        _lines.Transform = _shift;
        AddVisualChild(_lines);
        AddVisualChild(_hover);
        SizeChanged += (_, _) => Draw(false);
        IsVisibleChanged += (_, _) => { if (IsVisible) Draw(false); };
        MouseMove += (_, e) => { _mouse = e.GetPosition(this).X; Mark(); };
        MouseLeave += (_, _) => { _mouse = null; Mark(); };
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _lines : _hover;
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    public void Show(int seconds) { Seconds = seconds; Draw(false); }

    /// <summary>Une nouvelle mesure est arrivée.</summary>
    public void Refresh() { if (IsVisible) Draw(true); }

    /// <summary>Échelle lisible juste au-dessus de la valeur : 1, 2 ou 5 fois une puissance de dix.</summary>
    internal static double Nice(double value, double floor)
    {
        if (value <= floor) return floor;
        double unit = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (double step in new[] { 1, 2, 5, 10.0 }) if (value <= step * unit) return step * unit;
        return 10 * unit;
    }

    private double Y(double value) => Top + (ActualHeight - Top - Bottom) * (1 - Math.Clamp(value / _max, 0, 1));
    private double X(long at) => ActualWidth - Right - (_last - at) / (Seconds * 1000.0) * (ActualWidth - Left - Right);

    private void Draw(bool slide)
    {
        if (ActualWidth < 40 || ActualHeight < 40) return;
        long previous = _last;
        long now = Environment.TickCount64;
        // Au-delà, une marge à gauche : le trait entre dans le cadre au lieu d'y naître.
        long since = now - (Seconds + 6) * 1000L;
        var all = new List<List<(long At, double Value)>>();
        long newest = 0;
        double top = 0;
        foreach (var line in Lines)
        {
            line.Data.Copy(since, _points);
            all.Add(new(_points));
            if (_points.Count > 0) newest = Math.Max(newest, _points[^1].At);
            foreach (var p in _points) top = Math.Max(top, p.Value);
        }
        _last = newest == 0 ? now : newest;
        double scale = Maximum > 0 ? Maximum : Nice(top * 1.05, Floor);
        bool rescaled = scale != _max;
        _max = scale;
        if (rescaled || !slide) InvalidateVisual();

        using (var dc = _lines.RenderOpen())
            for (int i = 0; i < Lines.Count; i++) Curve(dc, Lines[i].Color, Lines[i].Fill, all[i]);

        double step = previous > 0 && slide && !rescaled ? (_last - previous) / (Seconds * 1000.0) * (ActualWidth - Left - Right) : 0;
        _shift.BeginAnimation(TranslateTransform.XProperty, null);
        if (step > .5 && step < ActualWidth / 4 && SystemParameters.ClientAreaAnimation)
        {
            var move = new DoubleAnimation(step, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            int rate = Views.PageTransition.AnimationRate(this);
            if (rate > 60) Timeline.SetDesiredFrameRate(move, rate);
            _shift.BeginAnimation(TranslateTransform.XProperty, move);
        }
        Mark();
    }

    /// <summary>Une mesure manque quand l'écart dépasse nettement la cadence habituelle (onglet quitté, PC en veille).</summary>
    internal static bool Gap(long before, long after) => after - before > 12_000;

    private void Curve(DrawingContext dc, Color color, bool fill, List<(long At, double Value)> points)
    {
        double bottom = ActualHeight - Bottom;
        int start = 0;
        while (start < points.Count)
        {
            int end = start + 1;
            while (end < points.Count && !Gap(points[end - 1].At, points[end].At)) end++;
            if (end - start > 1)
            {
                var path = points.GetRange(start, end - start).Select(p => new Point(X(p.At), Y(p.Value))).ToList();
                var stroke = new StreamGeometry();
                using (var g = stroke.Open()) { g.BeginFigure(path[0], false, false); g.PolyLineTo(path.GetRange(1, path.Count - 1), true, true); }
                stroke.Freeze();
                if (fill)
                {
                    var area = new StreamGeometry();
                    using (var g = area.Open()) { g.BeginFigure(new Point(path[0].X, bottom), true, true); g.PolyLineTo(path, false, false); g.LineTo(new Point(path[^1].X, bottom), false, false); }
                    area.Freeze();
                    // Repère absolu : l'intensité dépend de la hauteur dans le cadre, pas de la plus haute pointe.
                    var fade = new LinearGradientBrush(Color.FromArgb(0x5C, color.R, color.G, color.B), Color.FromArgb(0x06, color.R, color.G, color.B),
                        new Point(0, Top), new Point(0, bottom)) { MappingMode = BrushMappingMode.Absolute };
                    fade.Freeze();
                    dc.DrawGeometry(fade, null, area);
                }
                var pen = new Pen(new SolidColorBrush(color), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                pen.Freeze();
                dc.DrawGeometry(null, pen, stroke);
            }
            start = end;
        }
    }

    private FormattedText Write(string text, double size, Brush brush, FontWeight? weight = null) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Cadre : trois lignes et leurs valeurs, la durée en bas.</summary>
    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 40 || ActualHeight < 40) return;
        var dim = (Brush)FindResource("TextDim");
        foreach (double part in new[] { 1, .5, 0 })
        {
            double y = Math.Round(Y(_max * part)) + .5;
            dc.DrawLine(_grid, new Point(0, y), new Point(ActualWidth, y));
            if (part > 0) dc.DrawText(Write(Axis(_max * part), 10.5, dim), new Point(2, y + 2));
        }
        dc.DrawText(Write(Seconds < 120 ? $"il y a {Seconds} s" : $"il y a {Seconds / 60} min", 10.5, dim), new Point(2, ActualHeight - 16));
        var now = Write("maintenant", 10.5, dim);
        dc.DrawText(now, new Point(ActualWidth - now.Width - 2, ActualHeight - 16));
    }

    /// <summary>Repère sous la souris : l'instant, et la valeur de chaque courbe à cet instant.</summary>
    private void Mark()
    {
        using var dc = _hover.RenderOpen();
        if (_mouse is not double x || ActualWidth < 40) return;
        long at = _last - (long)((ActualWidth - Right - x) / (ActualWidth - Left - Right) * Seconds * 1000);
        var found = new List<(ChartLine Line, long At, double Value)>();
        foreach (var line in Lines)
        {
            line.Data.Copy(at - 6000, _points);
            var near = _points.Where(p => Math.Abs(p.At - at) < 6000 && p.At >= _last - Seconds * 1000L).OrderBy(p => Math.Abs(p.At - at)).Take(1).ToList();
            if (near.Count > 0) found.Add((line, near[0].At, near[0].Value));
        }
        if (found.Count == 0) return;
        double px = X(found[0].At);
        var text = (Brush)FindResource("Text");
        dc.DrawLine(new Pen((Brush)FindResource("TextDim"), 1) { DashStyle = DashStyles.Dash }, new Point(px, Top), new Point(px, ActualHeight - Bottom));
        foreach (var (line, when, value) in found) dc.DrawEllipse(new SolidColorBrush(line.Color), new Pen((Brush)FindResource("Card"), 2), new Point(X(when), Y(value)), 5, 5);

        long ago = (_last - found[0].At) / 1000;
        var rows = found.Select(f => (f.Line.Color, Name: Write(f.Line.Name, 11.5, text), Value: Write(f.Line.Format(f.Value), 11.5, text, FontWeights.SemiBold))).ToList();
        var head = Write(ago <= 1 ? "Maintenant" : ago < 60 ? $"Il y a {ago} s" : $"Il y a {ago / 60} min {ago % 60:00} s", 10.5, (Brush)FindResource("TextDim"));
        double width = Math.Max(head.Width, rows.Max(r => r.Name.Width + r.Value.Width + 34)) + 24, height = 30 + rows.Count * 18;
        double bx = px + 14 + width > ActualWidth ? px - 14 - width : px + 14;
        dc.DrawRoundedRectangle((Brush)FindResource("CardAlt"), new Pen((Brush)FindResource("Stroke"), 1), new Rect(Math.Max(0, bx), Top, width, height), 9, 9);
        bx = Math.Max(0, bx);
        dc.DrawText(head, new Point(bx + 12, Top + 6));
        for (int i = 0; i < rows.Count; i++)
        {
            double y = Top + 23 + i * 18;
            dc.DrawEllipse(new SolidColorBrush(rows[i].Color), null, new Point(bx + 16, y + 8), 4, 4);
            dc.DrawText(rows[i].Name, new Point(bx + 26, y));
            dc.DrawText(rows[i].Value, new Point(bx + width - 12 - rows[i].Value.Width, y));
        }
    }
}
