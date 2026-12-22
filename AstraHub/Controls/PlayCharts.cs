using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AstraHub.Controls;

/// <summary>Base des graphiques du journal : textes du thème, bulle au survol.</summary>
public abstract class PlayChart : FrameworkElement
{
    private readonly ToolTip _tip = new();
    private int _hover = -1;
    protected int Hover => _hover;

    protected PlayChart()
    {
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 0);
        ToolTipService.SetBetweenShowDelay(this, 0);
        ToolTipService.SetShowDuration(this, 60000);
        _tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse;
        _tip.VerticalOffset = 18;
        MouseMove += (_, e) => SetHover(Hit(e.GetPosition(this)));
        MouseLeave += (_, _) => SetHover(-1);
    }

    private void SetHover(int index)
    {
        if (index == _hover) return;
        _hover = index;
        _tip.Content = index < 0 ? null : TipText(index);
        _tip.Visibility = index < 0 ? Visibility.Collapsed : Visibility.Visible;
        InvalidateVisual();
    }

    protected abstract int Hit(Point p);
    protected abstract string TipText(int index);

    protected Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
    protected Color AccentColor => (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.MediumPurple;

    protected FormattedText Text(string s, double size, Brush brush, FontWeight? weight = null) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Barre arrondie à son extrémité seulement, posée sur la ligne de base.</summary>
    protected static Geometry Bar(Rect r)
    {
        double k = Math.Min(4, Math.Min(r.Width / 2, r.Height));
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(r.BottomLeft, true, true);
            c.LineTo(new Point(r.Left, r.Top + k), false, false);
            c.ArcTo(new Point(r.Left + k, r.Top), new Size(k, k), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(r.Right - k, r.Top), false, false);
            c.ArcTo(new Point(r.Right, r.Top + k), new Size(k, k), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(r.BottomRight, false, false);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>Temps de jeu par jour (barres).</summary>
public sealed class DayBars : PlayChart
{
    private List<(DateTime Day, double Minutes)> _days = new();
    private const double Left = 44, Bottom = 22, Top = 8;

    public void Show(List<(DateTime, double)> days) { _days = days; InvalidateVisual(); }

    private double Slot => Math.Max(1, (ActualWidth - Left) / Math.Max(1, _days.Count));
    protected override int Hit(Point p) { int i = (int)((p.X - Left) / Slot); return p.X < Left || i < 0 || i >= _days.Count ? -1 : i; }
    protected override string TipText(int i) => $"{_days[i].Day:dddd d MMMM}\n" + (_days[i].Minutes < 1 ? "Aucune partie" : Services.PlayTracker.Duration(_days[i].Minutes));

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_days.Count == 0) return;
        double max = _days.Max(d => d.Minutes) / 60, step = max <= 1 ? 0.5 : max <= 2 ? 1 : max <= 4 ? 2 : max <= 8 ? 4 : max <= 12 ? 6 : 12;
        double top = Math.Max(step, Math.Ceiling(max / step) * step), height = ActualHeight - Bottom - Top;
        var grid = new Pen(Res("Stroke"), 1);
        for (double h = 0; h <= top + 0.01; h += step)
        {
            double y = Math.Round(Top + height * (1 - h / top)) + 0.5;
            dc.DrawLine(grid, new Point(Left, y), new Point(ActualWidth, y));
            var label = Text(h == 0 ? "0" : h < 1 ? $"{h * 60:0} min" : $"{h:0.#} h", 10.5, Res("TextDim"));
            dc.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
        }
        double w = Math.Min(24, Slot - Math.Max(2, Slot * 0.35));
        var accent = AccentColor;
        for (int i = 0; i < _days.Count; i++)
        {
            double x = Left + Slot * i + (Slot - w) / 2, value = _days[i].Minutes / 60 / top * height;
            if (value > 0.5)
            {
                var fill = new SolidColorBrush(accent) { Opacity = Hover < 0 || Hover == i ? 1 : 0.45 };
                dc.DrawGeometry(fill, null, Bar(new Rect(x, Top + height - Math.Max(3, value), w, Math.Max(3, value))));
            }
            bool show = (_days.Count - 1 - i) % (_days.Count > 14 ? 5 : Slot < 46 ? 2 : 1) == 0;
            if (!show) continue;
            var day = Text(_days.Count <= 14 ? _days[i].Day.ToString("ddd")[..Math.Min(3, _days[i].Day.ToString("ddd").Length)] + " " + _days[i].Day.Day : _days[i].Day.ToString("d/MM"), 10.5,
                _days[i].Day == DateTime.Today ? Res("Text") : Res("TextDim"));
            dc.DrawText(day, new Point(Left + Slot * i + (Slot - day.Width) / 2, ActualHeight - Bottom + 7));
        }
    }
}

/// <summary>Calendrier d'activité : une case par jour, une colonne par semaine, plus claire quand on a plus joué.</summary>
public sealed class ActivityCalendar : PlayChart
{
    private Dictionary<DateTime, double> _minutes = new();
    private DateTime _start = DateTime.Today;
    private int _weeks;
    private const double Left = 30, Top = 18, Gap = 3;

    private static readonly double[] Steps = { 0.28, 0.5, 0.74, 1 };   // moins de 30 min, de 2 h, de 4 h, plus
    public static int Level(double minutes) => minutes < 1 ? 0 : minutes < 30 ? 1 : minutes < 120 ? 2 : minutes < 240 ? 3 : 4;

    public void Show(Dictionary<DateTime, double> minutes) { _minutes = minutes; InvalidateVisual(); }

    private double Cell => Math.Max(6, Math.Min(15, (ActualHeight - Top - 24) / 7 - Gap));

    protected override int Hit(Point p)
    {
        double s = Cell + Gap;
        int col = (int)Math.Floor((p.X - Left) / s), row = (int)Math.Floor((p.Y - Top) / s);
        if (col < 0 || col >= _weeks || row < 0 || row > 6) return -1;
        int index = col * 7 + row;
        return _start.AddDays(index) > DateTime.Today ? -1 : index;
    }

    protected override string TipText(int i)
    {
        var day = _start.AddDays(i);
        return $"{day:dddd d MMMM yyyy}\n" + (_minutes.TryGetValue(day, out double m) && m >= 1 ? Services.PlayTracker.Duration(m) : "Aucune partie");
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double s = Cell + Gap;
        _weeks = Math.Clamp((int)((ActualWidth - Left) / s), 4, 53);
        var monday = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
        _start = monday.AddDays(-7 * (_weeks - 1));
        var accent = AccentColor;
        var empty = Res("CardAlt");
        var ring = new Pen(Res("Text"), 1.2);
        foreach (var (row, name) in new[] { (0, "lun"), (2, "mer"), (4, "ven") })
            dc.DrawText(Text(name, 10, Res("TextDim")), new Point(0, Top + row * s + Cell / 2 - 7));
        int month = -1;
        double lastLabel = -100;
        for (int i = 0; i < _weeks * 7; i++)
        {
            var day = _start.AddDays(i);
            if (day > DateTime.Today) break;
            double x = Left + i / 7 * s, y = Top + i % 7 * s;
            if (i % 7 == 0 && day.Month != month)
            {
                month = day.Month;
                if (x - lastLabel > 30) { dc.DrawText(Text(day.ToString("MMM").TrimEnd('.'), 10, Res("TextDim")), new Point(x, 0)); lastLabel = x; }
            }
            int level = Level(_minutes.GetValueOrDefault(day));
            Brush fill = level == 0 ? empty : new SolidColorBrush(accent) { Opacity = Steps[level - 1] };
            dc.DrawRoundedRectangle(fill, i == Hover ? ring : null, new Rect(x, y, Cell, Cell), 3, 3);
        }
        // Légende : du moins au plus.
        double lx = Left, ly = Top + 7 * s + 6;
        var less = Text("moins", 10, Res("TextDim"));
        dc.DrawText(less, new Point(lx, ly - 1));
        lx += less.Width + 6;
        for (int l = 0; l <= 4; l++, lx += 14)
            dc.DrawRoundedRectangle(l == 0 ? empty : new SolidColorBrush(accent) { Opacity = Steps[l - 1] }, null, new Rect(lx, ly + 1, 11, 11), 3, 3);
        dc.DrawText(Text("plus de 4 h", 10, Res("TextDim")), new Point(lx + 3, ly - 1));
    }
}

/// <summary>Temps de jeu de chaque jour d'un mois : le plus gros jour ressort dans la couleur du jeu du mois.</summary>
public sealed class MonthBars : PlayChart
{
    private List<(DateTime Day, double Minutes)> _days = new();
    private Brush _best = Brushes.Transparent;
    private const double Bottom = 24;

    public void Show(List<(DateTime, double)> days, Color? tone)
    {
        _days = days;
        Color c = tone ?? AccentColor;
        byte Lift(byte v) => (byte)(v + (255 - v) * .35);
        _best = new LinearGradientBrush(Color.FromRgb(Lift(c.R), Lift(c.G), Lift(c.B)), c, 90);
        _best.Freeze();
        InvalidateVisual();
    }

    private double Slot => (ActualWidth + Gap) / Math.Max(1, _days.Count);
    private double Gap => ActualWidth < 560 ? 4 : 9;
    protected override int Hit(Point p) { int i = (int)(p.X / Math.Max(1, Slot)); return p.X < 0 || i >= _days.Count ? -1 : i; }
    protected override string TipText(int i) => $"{_days[i].Day:dddd d MMMM}\n" + (_days[i].Minutes < 1 ? "Aucune partie" : Views.GameView.Duration(_days[i].Minutes));

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_days.Count == 0) return;
        double max = Math.Max(1, _days.Max(d => d.Minutes)), height = ActualHeight - Bottom, width = Math.Max(1, Slot - Gap);
        int best = _days.FindIndex(d => d.Minutes == max), every = Slot < 20 ? 5 : 1;
        for (int i = 0; i < _days.Count; i++)
        {
            double minutes = _days[i].Minutes, tall = minutes < 1 ? 3 : Math.Max(3, minutes / max * height), x = Slot * i;
            Brush fill = i == best ? _best : new SolidColorBrush(((SolidColorBrush)Res("Text")).Color) { Opacity = minutes < 1 ? .1 : Hover == i ? .55 : .34 };
            double k = Math.Min(5, Math.Min(width, tall) / 2);
            dc.DrawRoundedRectangle(fill, null, new Rect(x, height - tall, width, tall), k, k);
            if (_days[i].Day.Day != 1 && _days[i].Day.Day % every != 0) continue;
            var label = Text(_days[i].Day.Day.ToString(), 10.5, Res(Hover == i ? "Text" : "TextDim"));
            dc.DrawText(label, new Point(x + (width - label.Width) / 2, height + 7));
        }
    }
}
