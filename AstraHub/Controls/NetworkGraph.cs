using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AstraHub.Services;

namespace AstraHub.Controls;

internal sealed class NetworkGraph : FrameworkElement
{
    private IReadOnlyList<NetworkSession.Sample> _points = [];
    private const double Left = 58;
    private double WidthPlot => Math.Max(1, ActualWidth - Left - 12);
    private int _hover = -1;

    internal NetworkGraph()
    {
        Height = 162;
        Margin = new Thickness(0, 10, 0, 0);
        MouseLeave += (_, _) => { _hover = -1; InvalidateVisual(); };
    }

    internal void Update(IReadOnlyList<NetworkSession.Sample> samples)
    {
        _points = samples;
        Visibility = samples.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_hover >= samples.Count) _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_points.Count == 0) return;
        var index = (int)Math.Round(Math.Clamp((e.GetPosition(this).X - Left) / WidthPlot, 0, 1) * (_points.Count - 1));
        if (_hover == index) return;
        _hover = index;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_points.Count == 0 || ActualWidth < 300) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        Brush Color(string key) => (Brush)FindResource(key);
        var dim = Color("TextDim");
        var box = new Pen(Color("Accent2"), 2);
        var net = new Pen(Color("Warn"), 2);
        var missing = Color("Bad");
        var rule = new Pen(Color("Stroke"), 1);
        var font = new Typeface("Segoe UI");
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string text, Brush brush, double x, double y, bool right = false)
        {
            var line = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font, 12, brush, dpi);
            dc.DrawText(line, new Point(right ? x - line.Width : x, y));
        }
        double max = Math.Max(10, Math.Ceiling(_points.Max(p => Math.Max(p.Box ?? 0, p.Remote ?? 0)) / 10d) * 10);
        double X(int i) => Left + i * WidthPlot / Math.Max(1, _points.Count - 1);
        for (int j = 0; j <= 2; j++)
        {
            double y = 124 - 44 * j;
            Label($"{max * j / 2:0} ms", dim, Left - 10, y - 8, true);
            dc.DrawLine(rule, new Point(Left, y), new Point(Left + WidthPlot, y));
        }
        void Plot(bool local, Pen pen)
        {
            Point? last = null;
            for (int i = 0; i < _points.Count; i++)
            {
                var value = local ? _points[i].Box : _points[i].Remote;
                if (value == null)
                {
                    // Rouge : vraie coupure. Gris : la sonde est restée sans réponse mais la connexion passait.
                    dc.DrawEllipse(_points[i].Online ? dim : missing, null, new Point(X(i), local ? 130 : 136), 2, 2);
                    last = null;
                    continue;
                }
                var point = new Point(X(i), 124 - 88 * value.Value / max);
                if (last.HasValue) dc.DrawLine(pen, last.Value, point);
                if (last == null || i == _points.Count - 1 || i == _hover)
                    dc.DrawEllipse(pen.Brush, null, point, 3, 3);
                last = point;
            }
        }
        var change = new Pen(dim, 1) { DashStyle = DashStyles.Dash };
        for (int i = 0; i < _points.Count; i++)
            if (_points[i].Switched) dc.DrawLine(change, new Point(X(i), 25), new Point(X(i), 138));
        Plot(false, net);
        Plot(true, box);
        Label(_points[0].Time.ToString("HH:mm:ss"), dim, Left, 141);
        if (_points.Count > 1) Label(_points[^1].Time.ToString("HH:mm:ss"), dim, Left + WidthPlot, 141, true);
        if (_hover >= 0 && _hover < _points.Count)
        {
            var p = _points[_hover];
            dc.DrawLine(new Pen(dim, 1), new Point(X(_hover), 25), new Point(X(_hover), 138));
            Label($"{p.Time:HH:mm:ss}    Box {NetworkSession.Duration(p.Box)}    Internet {(p.Open ? "sonde ignorée, connexion OK" : NetworkSession.Duration(p.Remote))}{(p.Switched ? "    Réseau changé" : "")}", Color("Text"), 0, 0);
        }
        else
        {
            Label("●  Box", box.Brush, 0, 0);
            Label("●  Internet", net.Brush, 65, 0);
            Label("●  Coupure", missing, 158, 0);
            Label("●  Sonde ignorée", dim, 243, 0);
            if (_points.Any(p => p.Switched)) Label("┆  Changement de réseau", dim, 358, 0);
        }
    }
}
