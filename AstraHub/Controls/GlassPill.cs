using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

/// <summary>
/// Pilule de verre du mode canapé : un corps translucide, un liseré blanc et deux éclats de lumière, en haut à gauche et en bas à
/// droite. Sert à l'onglet choisi, au grand bouton et à la ligne choisie d'un menu.
/// </summary>
public sealed class GlassPill : Grid
{
    /// <summary>Fond sombre sous le verre : le texte blanc reste lisible sur une image claire.</summary>
    private static readonly Brush Night = Frozen(new SolidColorBrush(Color.FromArgb(0x5C, 0x0A, 0x0B, 0x0D)));

    private readonly Border _night = new() { Background = Night }, _flash = new() { Background = Brushes.White, Opacity = 0 };
    private readonly Image _glass = Layer(), _sparks = Layer();
    private double _fit;

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(nameof(Radius), typeof(double), typeof(GlassPill), new PropertyMetadata(20.0, (d, _) => ((GlassPill)d).Shape()));
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    public GlassPill()
    {
        IsHitTestVisible = false;
        foreach (var layer in new UIElement[] { _night, _glass, _flash, _sparks }) Children.Add(layer);
        SizeChanged += (_, _) => Shape();
    }

    private static Image Layer() => new() { Stretch = Stretch.Fill, Margin = new Thickness(-GlassLight.Around) };

    /// <summary>Largeur que la pilule va prendre : son verre est dessiné une fois à cette taille, puis suit le mouvement.</summary>
    public void Fit(double width)
    {
        _fit = width;
        Shape();
    }

    private void Shape()
    {
        _night.CornerRadius = _flash.CornerRadius = new CornerRadius(Radius);
        double width = _fit > 0 ? _fit : ActualWidth, height = ActualHeight > 0 ? ActualHeight : Height;
        if (!(width > 0 && height > 0)) return;
        double radius = Math.Min(Radius, Math.Min(width, height) / 2);
        _glass.Source = GlassLight.Pill(width, height, radius);
        _sparks.Source = GlassLight.PillSparks(width, height, radius);
    }

    /// <summary>Le verre s'éclaire puis reprend sa teinte.</summary>
    public void Flash(double strength, int ms, int rate)
    {
        var glow = new DoubleAnimation(strength, 0, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(glow, rate);
        _flash.BeginAnimation(OpacityProperty, glow);
    }

    private static T Frozen<T>(T thing) where T : Freezable { thing.Freeze(); return thing; }
}
