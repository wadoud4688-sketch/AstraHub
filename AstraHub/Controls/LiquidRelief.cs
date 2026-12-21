using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

/// <summary>
/// Verre liquide des boutons, en mode Liquid Glass, à la manière d'iOS : surface plate et claire, liseré fin et lumineux
/// tout autour (plus vif en haut et en bas), lueur le long du bord intérieur qui donne l'épaisseur du verre, et un fin
/// reflet irisé sur le bord bas. Au survol, une lumière suit le pointeur dans le verre et fait briller le bord le plus
/// proche ; au clic, l'éclat s'intensifie. Les petits boutons prennent la forme d'une pilule.
/// Couche Under (posée sous le bouton) : ombre très douce. Couche Over (posée sur le fond du bouton) : tout le reste.
/// Les pinceaux viennent du thème (LiquidRim, LiquidGlow, LiquidLight, LiquidDrop) : transparents dans les autres modes,
/// où l'élément ne dessine rien et ne touche à aucune forme. Tout est dessiné dans OnRender, sans effet bitmap.
/// </summary>
public sealed class LiquidRelief : FrameworkElement
{
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(LiquidRelief),
        new FrameworkPropertyMetadata(new CornerRadius(10), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnderProperty = DependencyProperty.Register(
        nameof(Under), typeof(bool), typeof(LiquidRelief),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Faux : garder l'arrondi d'origine (icônes dont la forme allumée est dessinée à part).</summary>
    public static readonly DependencyProperty PillProperty = DependencyProperty.Register(
        nameof(Pill), typeof(bool), typeof(LiquidRelief),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((LiquidRelief)d).Shape()));

    private static readonly DependencyProperty RimProperty = Brush("Rim");
    private static readonly DependencyProperty GlowProperty = Brush("Glow");
    private static readonly DependencyProperty LightProperty = Brush("Light");
    private static readonly DependencyProperty DropProperty = Brush("Drop");

    /// <summary>Intensité de la lumière du pointeur : 0 au repos, 1 au survol, 1,6 au clic (animée).</summary>
    private static readonly DependencyProperty ShineProperty = DependencyProperty.Register(
        "Shine", typeof(double), typeof(LiquidRelief), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(LiquidRelief),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((LiquidRelief)d).Shape()));

    /// <summary>Pilule : boutons jusqu'à cette hauteur. Au-delà (cartes), l'arrondi d'origine est gardé.</summary>
    private const double PillMaxHeight = 48;

    private UIElement? _host;
    private Point _pointer;
    private readonly List<Border> _shaped = new();

    public LiquidRelief()
    {
        IsHitTestVisible = false;
        Focusable = false;
        SetResourceReference(RimProperty, "LiquidRim");
        SetResourceReference(GlowProperty, "LiquidGlow");
        SetResourceReference(LightProperty, "LiquidLight");
        SetResourceReference(DropProperty, "LiquidDrop");
        Loaded += (_, _) => { Hook(); Shape(); };
        Unloaded += (_, _) => Unhook();
        SizeChanged += (_, _) => Shape();
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public bool Under
    {
        get => (bool)GetValue(UnderProperty);
        set => SetValue(UnderProperty, value);
    }

    public bool Pill
    {
        get => (bool)GetValue(PillProperty);
        set => SetValue(PillProperty, value);
    }

    private static bool Visible(Brush? b) => b != null && !(b is SolidColorBrush s && s.Color.A == 0);
    private bool Active => Visible((Brush)GetValue(RimProperty));
    private bool IsPill => Active && Pill && ActualHeight > 0 && ActualHeight <= PillMaxHeight;

    private double Radius(double w, double h)
    {
        if (IsPill) return h / 2;
        var c = CornerRadius;
        return Math.Min(Math.Max(Math.Max(c.TopLeft, c.TopRight), Math.Max(c.BottomLeft, c.BottomRight)), Math.Min(w, h) / 2);
    }

    // ───── Survol : la lumière suit le pointeur ─────

    private void Hook()
    {
        if (Under || _host != null || TemplatedParent is not UIElement host) return;
        _host = host;
        host.MouseEnter += OnEnter;
        host.MouseMove += OnMove;
        host.MouseLeave += OnLeave;
        host.PreviewMouseLeftButtonDown += OnDown;
        host.PreviewMouseLeftButtonUp += OnUp;
    }

    private void Unhook()
    {
        if (_host == null) return;
        _host.MouseEnter -= OnEnter;
        _host.MouseMove -= OnMove;
        _host.MouseLeave -= OnLeave;
        _host.PreviewMouseLeftButtonDown -= OnDown;
        _host.PreviewMouseLeftButtonUp -= OnUp;
        _host = null;
    }

    private void Glide(double to, int ms)
    {
        if (!Active) { BeginAnimation(ShineProperty, null); return; }
        BeginAnimation(ShineProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void OnEnter(object sender, MouseEventArgs e) { _pointer = e.GetPosition(this); Glide(1, 180); }
    private void OnLeave(object sender, MouseEventArgs e) => Glide(0, 320);
    private void OnDown(object sender, MouseButtonEventArgs e) { _pointer = e.GetPosition(this); Glide(1.6, 90); }
    private void OnUp(object sender, MouseButtonEventArgs e) => Glide(_host?.IsMouseOver == true ? 1 : 0, 260);

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!Active) return;
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    // ───── Forme : pilule en Liquid Glass, arrondi d'origine sinon ─────

    /// <summary>
    /// Donne la forme de pilule aux fonds du bouton (bordures voisines, et celle qui contient l'élément) ; la valeur
    /// d'origine, venue du modèle, est rendue telle quelle en quittant le mode ou si le bouton grandit.
    /// </summary>
    private void Shape()
    {
        if (Under) return;
        bool pill = IsPill;
        if (!pill)
        {
            foreach (var b in _shaped) { b.ClearValue(Border.CornerRadiusProperty); b.ClearValue(Border.BorderBrushProperty); }
            _shaped.Clear();
            return;
        }
        if (_shaped.Count == 0)
        {
            if (VisualTreeHelper.GetParent(this) is Panel panel)
            {
                foreach (var child in panel.Children)
                    if (child is Border b) _shaped.Add(b);
                if (VisualTreeHelper.GetParent(panel) is Border holder) _shaped.Add(holder);
            }
        }
        var round = new CornerRadius(ActualHeight / 2);
        foreach (var b in _shaped)
        {
            b.CornerRadius = round;
            // Le contour du modèle doublerait le liseré du verre : seul le liseré éclairé en diagonale reste.
            if (b.BorderThickness != default) b.BorderBrush = Brushes.Transparent;
        }
    }

    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    private static Color White(double a) => Color.FromArgb((byte)Math.Clamp(a, 0, 255), 255, 255, 255);

    /// <summary>Lumière en diagonale : vive en haut à gauche et en bas à droite, faible sur les deux autres coins.</summary>
    private static Brush Diagonal(double scale) => Frozen(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(1, 1),
        GradientStops =
        {
            new GradientStop(White(255 * scale), 0), new GradientStop(White(120 * scale), 0.12),
            new GradientStop(White(18 * scale), 0.3), new GradientStop(White(14 * scale), 0.7),
            new GradientStop(White(130 * scale), 0.88), new GradientStop(White(240 * scale), 1),
        },
    });

    private static Brush Spot(Point center, double rx, double ry, double alpha) => Frozen(new RadialGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center, RadiusX = rx, RadiusY = ry,
        GradientStops = { new GradientStop(White(alpha), 0), new GradientStop(White(alpha * 0.35), 0.45), new GradientStop(White(0), 1) },
    });

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4 || !Active) return;
        double r = Radius(w, h);
        if (Under)
        {
            var drop = (Brush)GetValue(DropProperty);
            if (!Visible(drop)) return;
            dc.PushOpacity(0.5);
            dc.DrawRoundedRectangle(drop, null, new Rect(0.5, 2, w - 1, h), r, r);
            dc.Pop();
            return;
        }
        // Force du verre : alpha de LiquidGlow (0x2C par défaut) ramené à 1.
        double k = GetValue(GlowProperty) is SolidColorBrush g ? g.Color.A / 44.0 : 1;
        double shine = (double)GetValue(ShineProperty);
        var light = GetValue(LightProperty) as SolidColorBrush;
        var all = new Rect(0, 0, w, h);
        dc.PushClip(new RectangleGeometry(all, r, r));

        // Corps : verre givré très léger, un peu plus clair en haut.
        dc.DrawRoundedRectangle(Frozen(new LinearGradientBrush(White(30 * k), White(9 * k), 90)), null, all, r, r);

        // Épaisseur : bande lumineuse le long du bord (la tranche du verre accroche la lumière en diagonale),
        // puis un fin trait sombre là où la tranche rejoint la surface.
        double band = Math.Clamp(h * 0.12, 2.5, 6);
        double br = Math.Max(0, r - band / 2);
        dc.DrawRoundedRectangle(null, new Pen(Diagonal(0.5 * k), band),
            new Rect(band / 2, band / 2, Math.Max(0, w - band), Math.Max(0, h - band)), br, br);
        double ir = Math.Max(0, r - band);
        var inner = new Rect(band, band, Math.Max(0, w - 2 * band), Math.Max(0, h - 2 * band));
        dc.DrawRoundedRectangle(null, new Pen(Frozen(new SolidColorBrush(Color.FromArgb((byte)Math.Min(255, 46 * k), 0, 0, 0))), 1), inner, ir, ir);

        // Reflets : un éclat net en bas, à l'intérieur du bord, et un plus doux en haut à gauche.
        dc.DrawRectangle(Spot(new Point(w * 0.6, h - band * 0.55), Math.Max(10, w * 0.24), Math.Max(3, band * 1.6), 150 * k), null, all);
        dc.DrawRectangle(Spot(new Point(Math.Min(r * 0.75, w * 0.25), band * 0.7), Math.Max(8, Math.Min(r * 1.3, w * 0.3)), Math.Max(3, band * 1.8), 95 * k), null, all);

        // Lumière du pointeur : halo dans le verre, plus fort au clic.
        if (shine > 0.01 && light != null)
        {
            double reach = Math.Max(w, h) * 0.75;
            dc.DrawRectangle(Spot(_pointer, reach, reach, Math.Min(255, light.Color.A * 0.42 * shine)), null, all);
        }
        dc.Pop();

        // Liseré extérieur : trait fin et net, même lumière diagonale.
        var rim = (Brush)GetValue(RimProperty);
        double rr0 = Math.Max(0, r - 0.6);
        var edge = new Rect(0.6, 0.6, w - 1.2, h - 1.2);
        dc.DrawRoundedRectangle(null, new Pen(rim, 1.2), edge, rr0, rr0);

        // Bord éclairé par le pointeur : la portion du liseré la plus proche de la lumière brille.
        if (shine > 0.01 && light != null)
        {
            double reach = Math.Max(w, h) * 0.6;
            dc.DrawRoundedRectangle(null, new Pen(Spot(_pointer, reach, reach, Math.Min(255, 240 * shine)), 1.8), edge, rr0, rr0);
        }
    }
}
