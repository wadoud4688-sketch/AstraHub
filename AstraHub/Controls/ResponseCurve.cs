using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AstraHub.Controls;

/// <summary>Courbe de réponse de l'égaliseur : 20 Hz à 20 kHz (échelle logarithmique), ±15 dB.</summary>
public class ResponseCurve : FrameworkElement
{
    private double[] _db = Array.Empty<double>();
    private const double Range = 15;

    public void SetCurve(double[] db)
    {
        _db = db;
        InvalidateVisual();
    }

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, left = 34, bottom = 16, plotW = Math.Max(1, w - left), plotH = Math.Max(1, h - bottom);
        var dim = Res("TextDim", Brushes.Gray);
        var grid = new Pen(Res("Stroke", Brushes.DimGray), 1);
        var zero = new Pen(Res("Raise5", Brushes.Gray), 1);
        var typeface = new Typeface("Segoe UI");
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double X(double f) => left + (Math.Log10(f) - Math.Log10(20)) / 3 * plotW;
        double Y(double db) => plotH / 2 - Math.Clamp(db, -Range, Range) / Range * (plotH / 2 - 4);
        void Text(string s, double x, double y, TextAlignment align)
        {
            var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, dim, dpi) { TextAlignment = align };
            dc.DrawText(ft, new Point(x, y));
        }

        foreach (double db in new[] { 12.0, 6, -6, -12 })
        {
            dc.DrawLine(grid, new Point(left, Y(db)), new Point(w, Y(db)));
            Text((db > 0 ? "+" : "") + db, left - 6, Y(db) - 7, TextAlignment.Right);
        }
        dc.DrawLine(zero, new Point(left, Y(0)), new Point(w, Y(0)));
        Text("0 dB", left - 6, Y(0) - 7, TextAlignment.Right);
        foreach (var (f, label) in new[] { (100.0, "100 Hz"), (1000.0, "1 kHz"), (10000.0, "10 kHz") })
        {
            dc.DrawLine(grid, new Point(X(f), 0), new Point(X(f), plotH));
            Text(label, X(f), plotH + 1, TextAlignment.Center);
        }
        if (_db.Length < 2) return;

        var line = new StreamGeometry();
        var fill = new StreamGeometry();
        using (var g = line.Open())
        using (var gf = fill.Open())
        {
            gf.BeginFigure(new Point(X(20), Y(0)), true, true);
            for (int i = 0; i < _db.Length; i++)
            {
                double f = 20 * Math.Pow(1000, i / (double)(_db.Length - 1));
                var p = new Point(X(f), Y(_db[i]));
                if (i == 0) g.BeginFigure(p, false, false); else g.LineTo(p, true, true);
                gf.LineTo(p, true, false);
            }
            gf.LineTo(new Point(X(20000), Y(0)), true, false);
        }
        var accent = Res("Accent2", Brushes.Cyan);
        var tint = accent.Clone();
        tint.Opacity = 0.14;
        dc.DrawGeometry(tint, null, fill);
        dc.DrawGeometry(null, new Pen(Res("AccentGradient", accent), 2.2) { LineJoin = PenLineJoin.Round }, line);
    }
}
