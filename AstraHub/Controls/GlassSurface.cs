using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

/// <summary>Couche optique non interactive, derrière le contenu. Aucun flou de la fenêtre.</summary>
public sealed class GlassSurface : FrameworkElement
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(CornerRadius), typeof(GlassSurface),
        new FrameworkPropertyMetadata(new CornerRadius(10), FrameworkPropertyMetadataOptions.AffectsRender));
    public CornerRadius Radius { get => (CornerRadius)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    private RadialGradientBrush? _light, _edge, _reflection;
    private Pen? _highlight;
    private bool _over;
    private Point _point;
    private bool _motion;
    private static readonly Duration EnterTime = new(TimeSpan.FromMilliseconds(115));
    private static readonly Duration LeaveTime = new(TimeSpan.FromMilliseconds(170));
    private static bool Animated => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
    internal bool Tracking => _over && _motion;

    // Utiliser la cadence du compositeur pour les mouvements courts, sans minuterie globale.
    private static DoubleAnimation Motion(double from, double to, Duration time)
    {
        var animation = new DoubleAnimation(from, to, time)
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        if (!App.Settings.SoftwareRendering && RenderCapability.Tier >= 0x20000)
            Timeline.SetDesiredFrameRate(animation, null);
        return animation;
    }

    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(GlassSurface), new PropertyMetadata(false, (d, e) =>
        {
            if (d is not FrameworkElement el || el.RenderTransform is not ScaleTransform scale) return;
            if (scale.IsFrozen) el.RenderTransform = scale = scale.Clone();
            bool down = (bool)e.NewValue;
            double from = scale.ScaleX;
            // Une animation en cours masque la nouvelle valeur de base à la lecture.
            double target = down && Animated ? .98 : 1;
            scale.ScaleX = scale.ScaleY = target;
            var pulse = Animated && el.IsVisible ? Motion(from, target, TimeSpan.FromMilliseconds(down ? 68 : 165)) : null;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }));
    public static bool GetPressed(DependencyObject d) => (bool)d.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject d, bool value) => d.SetValue(PressedProperty, value);

    public static readonly DependencyProperty SlideProperty = DependencyProperty.RegisterAttached(
        "Slide", typeof(double), typeof(GlassSurface), new PropertyMetadata(0d, (d, e) =>
        {
            if (d is not FrameworkElement el) return;
            var shift = el.RenderTransform as TranslateTransform;
            if (shift == null || shift.IsFrozen) el.RenderTransform = shift = new TranslateTransform();
            double from = shift.X;
            double target = (double)e.NewValue;
            shift.X = target;
            shift.BeginAnimation(TranslateTransform.XProperty, Animated && el.IsVisible
                ? Motion(from, target, TimeSpan.FromMilliseconds(195)) : null);
        }));
    public static double GetSlide(DependencyObject d) => (double)d.GetValue(SlideProperty);
    public static void SetSlide(DependencyObject d, double value) => d.SetValue(SlideProperty, value);

    public GlassSurface()
    {
        IsHitTestVisible = false;
        Focusable = false;
        Opacity = 0;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) Reset();
            else if (IsEnabled && VisualParent is UIElement { IsMouseOver: true }) Show(Mouse.GetPosition(this), Animated);
        };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) Reset(); };
    }

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        if (oldParent is UIElement old)
        {
            old.MouseEnter -= Enter;
            old.MouseLeave -= Leave;
            old.MouseMove -= Move;
            Reset();
        }
        base.OnVisualParentChanged(oldParent);
        if (VisualParent is UIElement host)
        {
            host.MouseEnter += Enter;
            host.MouseLeave += Leave;
            host.MouseMove += Move;
        }
    }

    private void Enter(object sender, MouseEventArgs e)
    {
        if (IsVisible && IsEnabled) Show(e.GetPosition(this), Animated);
    }
    private void Move(object sender, MouseEventArgs e)
    {
        if (Tracking) Follow(e.GetPosition(this));
    }
    private void Leave(object sender, MouseEventArgs e) => Hide();

    internal void Show(Point point, bool motion)
    {
        _over = true;
        _motion = motion && Animated;
        _point = _motion ? point : new Point(ActualWidth * .5, ActualHeight * .5);
        InvalidateVisual();
        Fade(1);
    }

    internal void Follow(Point point)
    {
        if (!Tracking || Math.Abs(point.X - _point.X) + Math.Abs(point.Y - _point.Y) < .75) return;
        _point = point;
        MoveLight();
    }

    private void MoveLight()
    {
        if (_light == null || _edge == null) return;
        double x = Math.Clamp(_point.X, 0, ActualWidth);
        double y = Math.Clamp(_point.Y, 0, ActualHeight);
        // Le reflet direct suit le pointeur. Le reflet opposé s’efface près du centre.
        var cursor = new Point(x, y);
        var light = _motion ? cursor : new Point(x, 0);
        _light.Center = _light.GradientOrigin = light;
        _edge.Center = _edge.GradientOrigin = cursor;
        if (_reflection == null) return;
        double dx = 2 * x / Math.Max(1, ActualWidth) - 1;
        double dy = 2 * light.Y / Math.Max(1, ActualHeight) - 1;
        _reflection.Opacity = 1 - (1 - .55 * dx * dx) * (1 - dy * dy);
        _reflection.Center = _reflection.GradientOrigin =
            new Point(ActualWidth - x - 2 * dx, ActualHeight - light.Y - 2 * dy);
    }

    internal void Hide()
    {
        if (!_over) return;
        _over = false;
        Fade(0);
    }

    private void Fade(double target)
    {
        double from = Opacity;
        Opacity = target;
        if (!_motion || !IsVisible || Math.Abs(from - target) < .001)
        {
            BeginAnimation(OpacityProperty, null);
            if (!_over) Clear();
            return;
        }
        var fade = Motion(from, target, target == 1 ? EnterTime : LeaveTime);
        fade.Completed += (_, _) =>
        {
            if (Opacity != target || _over != (target == 1)) return;
            BeginAnimation(OpacityProperty, null);
            if (!_over) Clear();
        };
        BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void Reset()
    {
        if (!_over && _light == null && !HasAnimatedProperties && Opacity == 0) return;
        _over = false;
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
        Clear();
    }

    private void Clear()
    {
        _light = _edge = _reflection = null;
        _highlight = null;
        InvalidateVisual();
    }

    private static Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    protected override void OnRender(DrawingContext dc)
    {
        if ((!_over && _light == null) || ActualWidth < 3 || ActualHeight < 3) return;
        double w = ActualWidth, h = ActualHeight;
        var bounds = new Rect(.75,.75,w-1.5,h-1.5);
        double r = Math.Max(0, Math.Min(Radius.TopLeft, Math.Min(w,h)/2) - .75);
        if (SystemParameters.HighContrast)
        {
            dc.DrawRoundedRectangle(null, new Pen(SystemColors.HighlightBrush, 1.5), bounds, r, r);
            return;
        }
        if (_light == null)
        {
            _light = new RadialGradientBrush(new GradientStopCollection {
                new(Alpha(Colors.White, 48), 0), new(Alpha(Colors.White, 14), .42), new(Alpha(Colors.White, 0), 1)
            }) { MappingMode = BrushMappingMode.Absolute };
            _edge = new RadialGradientBrush(new GradientStopCollection {
                new(Alpha(Colors.White, 84), 0), new(Alpha(Colors.White, 32), .48), new(Alpha(Colors.White, 0), 1)
            }) { MappingMode = BrushMappingMode.Absolute };
            _highlight = new Pen(_edge, .85);
            _reflection = new RadialGradientBrush(new GradientStopCollection {
                new(Alpha(Colors.White, 40), 0), new(Alpha(Colors.White, 16), .36), new(Alpha(Colors.White, 0), 1)
            }) { MappingMode = BrushMappingMode.Absolute };
        }
        _light!.RadiusX = Math.Clamp(w * .34, 28, 72);
        _light.RadiusY = Math.Clamp(h * .45, 10, 48);
        _edge!.RadiusX = Math.Clamp(w * .36, 28, 76);
        _edge.RadiusY = Math.Clamp(h * .72, 16, 64);
        _reflection!.RadiusX = Math.Clamp(w * .42, 28, 94);
        _reflection.RadiusY = Math.Clamp(h * .60, 12, 42);
        MoveLight();
        dc.DrawRoundedRectangle(_light, _highlight, bounds, r, r);
        dc.DrawRoundedRectangle(_reflection, null, bounds, r, r);
    }
}
