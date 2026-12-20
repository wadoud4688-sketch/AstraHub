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
            foreach (var b in _shaped) b.ClearValue(Border.CornerRadiusProperty);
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
        foreach (var b in _shaped) b.CornerRadius = round;
    }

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
        var outline = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
        dc.PushClip(outline);

        // Épaisseur du verre : lueur claire le long du bord intérieur, qui s'efface vers le centre.
        if (GetValue(GlowProperty) is SolidColorBrush glow && glow.Color.A > 0)
        {
            int rings = (int)Math.Clamp(Math.Min(w, h) / 6, 3, 6);
            for (int i = 0; i < rings; i++)
            {
                double inset = 1.2 + i * 1.1, fade = 1 - i / (double)rings;
                var c = glow.Color;
                var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(c.A * fade * fade), c.R, c.G, c.B)), 1.2);
                pen.Freeze();
                double rr = Math.Max(0, r - inset);
                dc.DrawRoundedRectangle(null, pen, new Rect(inset, inset, Math.Max(0, w - 2 * inset), Math.Max(0, h - 2 * inset)), rr, rr);
            }
        }

        // Lumière du pointeur : halo dans le verre, plus fort au clic.
        double shine = (double)GetValue(ShineProperty);
        var light = (Brush)GetValue(LightProperty) as SolidColorBrush;
        if (shine > 0.01 && light != null)
        {
            var c = light.Color;
            double reach = Math.Max(w, h) * 0.75;
            var halo = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute, Center = _pointer, GradientOrigin = _pointer, RadiusX = reach, RadiusY = reach,
                GradientStops =
                {
                    new GradientStop(Color.FromArgb((byte)Math.Min(255, c.A * 0.55 * shine), c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1),
                },
            };
            halo.Freeze();
            dc.DrawRoundedRectangle(halo, null, new Rect(0, 0, w, h), r, r);
        }
        dc.Pop();

        // Liseré : fin et vif, plus clair en haut et en bas, comme le bord d'un verre éclairé.
        var rim = (Brush)GetValue(RimProperty);
        double rr0 = Math.Max(0, r - 0.6);
        var edge = new Rect(0.6, 0.6, w - 1.2, h - 1.2);
        dc.DrawRoundedRectangle(null, new Pen(rim, 1.2), edge, rr0, rr0);

        // Reflet irisé sur le bord bas, comme la lumière décomposée par la tranche du verre.
        if (w > 3 * r && w > 30)
        {
            var iris = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb(0x55, 0x7C, 0xE7, 0xFF), 0.35),
                    new GradientStop(Color.FromArgb(0x60, 0xFF, 0xF3, 0x9C), 0.55),
                    new GradientStop(Color.FromArgb(0x50, 0xFF, 0x8F, 0xD8), 0.75),
                    new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
                },
            };
            iris.Freeze();
            double y = h - 0.9;
            dc.DrawLine(new Pen(iris, 1.1), new Point(w * 0.45, y), new Point(w - r * 0.9, y));
        }

        // Bord éclairé par le pointeur : la portion du liseré la plus proche de la lumière brille.
        if (shine > 0.01 && light != null)
        {
            var c = light.Color;
            double reach = Math.Max(w, h) * 0.6;
            var spot = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute, Center = _pointer, GradientOrigin = _pointer, RadiusX = reach, RadiusY = reach,
                GradientStops =
                {
                    new GradientStop(Color.FromArgb((byte)Math.Min(255, 255 * 0.9 * shine), c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1),
                },
            };
            spot.Freeze();
            dc.DrawRoundedRectangle(null, new Pen(spot, 1.6), edge, rr0, rr0);
        }
    }
}
