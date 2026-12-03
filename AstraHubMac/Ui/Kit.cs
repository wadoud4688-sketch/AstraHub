using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace AstraHubMac.Ui;

/// <summary>Couleurs et briques d'interface d'AstraHub (mêmes teintes que la version Windows, thème Nébuleuse).</summary>
public static class Kit
{
    public static Color Bg0 = Color.Parse("#0A0C12"), Card = Color.Parse("#151925"), CardAlt = Color.Parse("#1B2030"), Stroke = Color.Parse("#242A3C"),
        Text = Color.Parse("#E9ECF5"), Muted = Color.Parse("#8B94AD"), Accent = Color.Parse("#7C5CFF"), Accent2 = Color.Parse("#22D3EE"), Good = Color.Parse("#34D399"),
        Warn = Color.Parse("#FBBF24"), Bad = Color.Parse("#F87171"), Raise0 = Color.Parse("#12151F"), Raise2 = Color.Parse("#232A3D"),
        Sidebar = Color.Parse("#E60E1119"), TileBg = Color.Parse("#141826"), NavOn = Color.Parse("#1F7C5CFF"), ToastBg = Color.Parse("#F01B2030");

    /// <summary>Thèmes de la version Windows : quatre couleurs de base, les autres nuances en sont dérivées.</summary>
    public record ThemeDef(string Id, string Name, string Bg, string Card, string Accent, string Accent2);
    public static readonly ThemeDef[] Themes =
    {
        new("nebuleuse", "Nébuleuse", "#0A0C12", "#151925", "#7C5CFF", "#22D3EE"),
        new("ocean", "Océan", "#070C16", "#101A2B", "#3B82F6", "#38BDF8"),
        new("emeraude", "Émeraude", "#07100D", "#101C18", "#10B981", "#A3E635"),
        new("braise", "Braise", "#120A0B", "#1F1416", "#FF4D5E", "#FF9F43"),
        new("sakura", "Sakura", "#120A11", "#1F1420", "#F472B6", "#C084FC"),
        new("or", "Or noir", "#0D0B07", "#1A1610", "#F59E0B", "#FDE047"),
        new("graphite", "Graphite", "#0A0A0B", "#171718", "#A1A1AA", "#F4F4F5"),
    };
    public static string CurrentTheme { get; private set; } = "nebuleuse";

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
    private static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    public static void ApplyTheme(string id)
    {
        var t = Themes.FirstOrDefault(x => x.Id == id) ?? Themes[0];
        CurrentTheme = t.Id;
        Bg0 = Color.Parse(t.Bg); Card = Color.Parse(t.Card); Accent = Color.Parse(t.Accent); Accent2 = Color.Parse(t.Accent2);
        if (t.Id == "nebuleuse")
        {
            CardAlt = Color.Parse("#1B2030"); Stroke = Color.Parse("#242A3C"); Raise0 = Color.Parse("#12151F"); Raise2 = Color.Parse("#232A3D");
            Sidebar = Color.Parse("#E60E1119"); TileBg = Color.Parse("#141826"); NavOn = Color.Parse("#1F7C5CFF"); ToastBg = Color.Parse("#F01B2030");
            return;
        }
        var white = Colors.White;
        CardAlt = Mix(Card, white, 0.035); Stroke = Mix(Card, white, 0.08); Raise0 = Mix(Bg0, Card, 0.55); Raise2 = Mix(Card, white, 0.07);
        Sidebar = Alpha(Mix(Bg0, Card, 0.3), 0xE6); TileBg = Mix(Bg0, Card, 0.7); NavOn = Alpha(Accent, 0x1F); ToastBg = Alpha(CardAlt, 0xF0);
    }

    /// <summary>Logo d'AstraHub (même dessin que sur Windows) aux couleurs du thème, pour l'icône du Dock.</summary>
    public const string LogoPath = "F0 M24,0 H76 A24,24 0 0 1 100,24 V76 A24,24 0 0 1 76,100 H24 A24,24 0 0 1 0,76 V24 A24,24 0 0 1 24,0 Z M58,14 L27,56 L47,56 L41,86 L73,43 L53,43 Z";
    public static Avalonia.Media.Imaging.RenderTargetBitmap Logo(int size)
    {
        var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var ctx = bmp.CreateDrawingContext())
        {
            double scale = size * 0.82 / 100, offset = size * 0.09;   // marge des icônes de macOS
            using (ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset, offset)))
                ctx.DrawGeometry(AccentGradient, null, StreamGeometry.Parse(LogoPath));
        }
        return bmp;
    }

    public static IBrush B(Color c) => new SolidColorBrush(c);
    public static IBrush Gradient(Color a, Color b) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(a, 0), new GradientStop(b, 1) },
    };
    public static IBrush AccentGradient => Gradient(Accent, Accent2);

    // Icônes (dessins vectoriels, 24 × 24)
    public const string Home = "M3,11 L12,3 L21,11 V21 H14.5 V15 H9.5 V21 H3 Z";
    public const string Pad = "M7,6 H17 C20.5,6 22,11.5 22,15 C22,18.5 19,18.5 17.5,16.2 L16.2,14.4 H7.8 L6.5,16.2 C5,18.5 2,18.5 2,15 C2,11.5 3.5,6 7,6 Z M7,8.6 V10.1 H5.5 V11.6 H7 V13.1 H8.5 V11.6 H10 V10.1 H8.5 V8.6 Z M15.5,10 A1,1 0 1 0 15.5,10.01 Z M17.8,12 A1,1 0 1 0 17.8,12.01 Z";
    public const string Bolt = "M13.5,2 L5,13.5 H11 L9.5,22 L19,9.5 H13 Z";
    public const string Screen = "M2,4 H22 V17 H2 Z M4,6 V15 H20 V6 Z M8,20 H16 V21.5 H8 Z M11,17 H13 V20 H11 Z";
    public const string Broom = "M19.4,2.6 L20.8,4 L13.6,11.2 L12.2,9.8 Z M11,10.6 L13.4,13 L12,14.4 C11,17 8,20.5 3,21 C4,17 6.5,13 9.6,12 Z";
    public const string Gear = "M10.3,2 H13.7 L14.2,4.7 L16.1,5.5 L18.4,3.9 L20.1,5.6 L18.5,7.9 L19.3,9.8 L22,10.3 V13.7 L19.3,14.2 L18.5,16.1 L20.1,18.4 L18.4,20.1 L16.1,18.5 L14.2,19.3 L13.7,22 H10.3 L9.8,19.3 L7.9,18.5 L5.6,20.1 L3.9,18.4 L5.5,16.1 L4.7,14.2 L2,13.7 V10.3 L4.7,9.8 L5.5,7.9 L3.9,5.6 L5.6,3.9 L7.9,5.5 L9.8,4.7 Z M12,8.5 A3.5,3.5 0 1 0 12,15.5 A3.5,3.5 0 1 0 12,8.5 Z";
    public const string Target = "M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 Z M12,5 A7,7 0 1 1 12,19 A7,7 0 1 1 12,5 Z M12,9.5 A2.5,2.5 0 1 0 12,14.5 A2.5,2.5 0 1 0 12,9.5 Z";
    public const string Wifi = "M12,18 A1.8,1.8 0 1 0 12,21.6 A1.8,1.8 0 1 0 12,18 Z M5.6,12.6 C9.2,9.2 14.8,9.2 18.4,12.6 L16.8,14.2 C14.1,11.7 9.9,11.7 7.2,14.2 Z M2,9 C7.6,3.7 16.4,3.7 22,9 L20.4,10.6 C15.7,6.2 8.3,6.2 3.6,10.6 Z";
    public const string Download = "M11,3 H13 V13.2 L16.6,9.6 L18,11 L12,17 L6,11 L7.4,9.6 L11,13.2 Z M4,19 H20 V21 H4 Z";
    public const string Clock = "M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 Z M12,4.2 A7.8,7.8 0 1 1 12,19.8 A7.8,7.8 0 1 1 12,4.2 Z M11,6.5 H13 V11.6 L16.2,14.8 L14.8,16.2 L11,12.4 Z";
    public const string Palette = "M12,2 C6.5,2 2,6.2 2,11.5 C2,16.5 6,20 10.5,20 C11.9,20 12.6,19.2 12.6,18.2 C12.6,17.2 11.8,16.8 11.8,15.8 C11.8,14.8 12.6,14 13.8,14 H16 C19.4,14 22,11.6 22,8.8 C22,5 17.6,2 12,2 Z M6.5,12.6 A1.6,1.6 0 1 1 6.5,9.4 A1.6,1.6 0 1 1 6.5,12.6 Z M9,8 A1.6,1.6 0 1 1 9,4.8 A1.6,1.6 0 1 1 9,8 Z M15,8 A1.6,1.6 0 1 1 15,4.8 A1.6,1.6 0 1 1 15,8 Z";
    public const string Speaker = "M3,9 H7 L12,4.5 V19.5 L7,15 H3 Z M15,8.5 C16.5,9.6 17.3,10.8 17.3,12 C17.3,13.2 16.5,14.4 15,15.5 L14,14.2 C15,13.4 15.5,12.7 15.5,12 C15.5,11.3 15,10.6 14,9.8 Z M17.4,5.6 C19.7,7.3 21,9.6 21,12 C21,14.4 19.7,16.7 17.4,18.4 L16.4,17 C18.2,15.6 19.2,13.9 19.2,12 C19.2,10.1 18.2,8.4 16.4,7 Z";
    public const string Puzzle = "M9,3 A2,2 0 0 1 13,3 V5 H18 V10 H20 A2,2 0 0 1 20,14 H18 V20 H13 V18 A2,2 0 0 0 9,18 V20 H4 V14 H6 A2,2 0 0 0 6,10 H4 V5 H9 Z";
    public const string GridIcon = "M3,3 H10.5 V10.5 H3 Z M13.5,3 H21 V10.5 H13.5 Z M3,13.5 H10.5 V21 H3 Z M13.5,13.5 H21 V21 H13.5 Z";

    public static Control Icon(string data, double size = 18, IBrush? brush = null) =>
        new PathIcon { Data = StreamGeometry.Parse(data), Width = size, Height = size, Foreground = brush ?? B(Text) };

    public static TextBlock H1(string text) => new() { Text = text, FontSize = 28, FontWeight = FontWeight.Bold, Foreground = B(Text) };
    public static TextBlock H2(string text) => new() { Text = text, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = B(Text) };
    public static TextBlock Dim(string text, double size = 13) => new() { Text = text, FontSize = size, Foreground = B(Muted), TextWrapping = TextWrapping.Wrap };
    public static TextBlock Label(string text) => new() { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.Bold, Foreground = B(Muted), LetterSpacing = 0.6 };
    public static TextBlock T(string text, double size = 13, FontWeight? weight = null, IBrush? brush = null) =>
        new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeight.Normal, Foreground = brush ?? B(Text), TextWrapping = TextWrapping.Wrap };

    public static Border CardBox(Control child, double padding = 22) => new()
    {
        Background = B(Card), BorderBrush = B(Stroke), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(padding), Child = child,
    };

    /// <summary>Zone cliquable (survol plus clair, curseur main).</summary>
    public static Border Clickable(Control content, Action onClick, IBrush? background = null, double radius = 12, Thickness? padding = null)
    {
        var b = new Border { Child = content, Background = background ?? Brushes.Transparent, CornerRadius = new CornerRadius(radius), Padding = padding ?? new Thickness(0), Cursor = new Cursor(StandardCursorType.Hand) };
        b.PointerEntered += (_, _) => b.Opacity = 0.86;
        b.PointerExited += (_, _) => b.Opacity = 1;
        b.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) onClick(); };
        return b;
    }

    public static Border Primary(string text, Action onClick, string? icon = null) => Button(text, onClick, icon, AccentGradient, Brushes.White);
    public static Border Ghost(string text, Action onClick, string? icon = null) => Button(text, onClick, icon, B(CardAlt), B(Text), true);

    private static Border Button(string text, Action onClick, string? icon, IBrush bg, IBrush fg, bool outline = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (icon != null) row.Children.Add(Icon(icon, 14, fg));
        row.Children.Add(new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = fg, VerticalAlignment = VerticalAlignment.Center });
        var b = Clickable(row, onClick, bg, 11, new Thickness(16, 9));
        if (outline) { b.BorderBrush = B(Stroke); b.BorderThickness = new Thickness(1); }
        return b;
    }

    public static ToggleSwitch Switch(bool on, Action<bool> changed)
    {
        var t = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null, VerticalAlignment = VerticalAlignment.Center };
        t.IsCheckedChanged += (_, _) => changed(t.IsChecked == true);
        return t;
    }

    /// <summary>Sélecteur de pages (même style que les familles de la version Windows).</summary>
    public static Control Segments(IReadOnlyList<(string Key, string Icon, string Text)> items, string selected, Action<string> pick)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        foreach (var (key, icon, text) in items)
        {
            bool on = key == selected;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(Icon(icon, 13, on ? Brushes.White : B(Muted)));
            row.Children.Add(new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = on ? Brushes.White : B(Muted) });
            bar.Children.Add(Clickable(row, () => pick(key), on ? AccentGradient : Brushes.Transparent, 9, new Thickness(14, 7)));
        }
        return new Border { Background = B(Raise0), BorderBrush = B(Stroke), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13), Padding = new Thickness(4), Child = bar, HorizontalAlignment = HorizontalAlignment.Left };
    }

    public static Control Fact(string icon, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(Icon(icon, 12, B(Accent2)));
        row.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = B(Text) });
        return new Border { Background = B(CardAlt), CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 5, 12, 6), Margin = new Thickness(0, 0, 8, 6), Child = row };
    }

    public static Control Tile(string icon, double size = 44) => new Border
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.3), Background = AccentGradient,
        Child = new PathIcon { Data = StreamGeometry.Parse(icon), Width = size * 0.45, Height = size * 0.45, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    public static Control Bar(double value, double width = double.NaN, IBrush? fill = null)
    {
        var grid = new Grid { Height = 6, Width = width };
        grid.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = B(Raise2) });
        var bar = new Border { CornerRadius = new CornerRadius(3), Background = fill ?? AccentGradient, HorizontalAlignment = HorizontalAlignment.Left };
        grid.SizeChanged += (_, e) => bar.Width = Math.Max(0, e.NewSize.Width * Math.Clamp(value, 0, 1));
        grid.Children.Add(bar);
        return grid;
    }
}

/// <summary>Jauge en arc (270°), comme celles du Tableau de bord Windows.</summary>
public class Gauge : Control
{
    private double _value;
    public IBrush Stroke { get; set; } = Kit.AccentGradient;
    public double Value { get => _value; set { _value = Math.Clamp(value, 0, 100); InvalidateVisual(); } }

    public override void Render(DrawingContext context)
    {
        double size = Math.Min(Bounds.Width, Bounds.Height), thickness = 11, r = size / 2 - thickness;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        Point At(double degrees) { double a = (degrees - 90) * Math.PI / 180; return new Point(center.X + r * Math.Cos(a), center.Y + r * Math.Sin(a)); }
        void Arc(double from, double to, IBrush brush)
        {
            if (to - from < 0.5) return;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(At(from), false);
                c.ArcTo(At(to), new Size(r, r), 0, to - from > 180, SweepDirection.Clockwise);
                c.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(brush, thickness, lineCap: PenLineCap.Round), g);
        }
        Arc(-135, 135, Kit.B(Kit.Raise2));
        Arc(-135, -135 + 270 * _value / 100, Stroke);
    }
}

/// <summary>Courbe des 60 dernières valeurs.</summary>
public class Spark : Control
{
    private readonly List<double> _values = new();
    public IBrush Stroke { get; set; } = Kit.B(Kit.Accent2);
    public void Push(double v) { _values.Add(Math.Clamp(v, 0, 100)); if (_values.Count > 60) _values.RemoveAt(0); InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        if (_values.Count < 2) return;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            for (int i = 0; i < _values.Count; i++)
            {
                var p = new Point(Bounds.Width * i / 59, Bounds.Height * (1 - _values[i] / 100));
                if (i == 0) c.BeginFigure(p, false); else c.LineTo(p);
            }
            c.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(Stroke, 2, lineJoin: PenLineJoin.Round), g);
    }
}
