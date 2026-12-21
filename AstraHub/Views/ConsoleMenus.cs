using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using AstraHub.Core;

namespace AstraHub.Views;

/// <summary>Forme des jaquettes du bandeau dans le menu d'une console.</summary>
internal enum CoverStyle { Case, Square, Bubble }

/// <summary>
/// Menu d'une console dans le mode canapé : son fond, ses couleurs et la forme de ses jaquettes rappellent son propre menu
/// système. Tout est dessiné et composé par AstraHub : aucun BIOS, aucune image ni aucun son de console n'est utilisé.
/// </summary>
/// <param name="Shader">Fond animé (Assets/scenes, affiché par <see cref="SceneWindow"/>), ou null pour un fond uni.</param>
/// <param name="Top">Haut du dégradé de secours, affiché si la carte graphique ne gère pas le fond animé (ou fond uni).</param>
/// <param name="A">Première couleur d'accent ; <paramref name="B"/> la seconde.</param>
/// <param name="Dim">Opacité des jaquettes non choisies.</param>
internal sealed record ConsoleTheme(string Id, string? Shader, Color Top, Color Bottom, Color A, Color B, CoverStyle Covers, double Dim, FontWeight Title, bool Glass = false)
{
    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static readonly Dictionary<string, ConsoleTheme> All = new ConsoleTheme[]
    {
        new("ps2", "ps2", C(0x01030B), C(0x06184F), C(0x1D55E0), C(0x38A6FF), CoverStyle.Case, 0.62, FontWeights.SemiBold, Glass: true),
        new("ps3", "ps3", C(0x030C28), C(0x0E3D85), C(0x3F7FC4), C(0x8FD0FF), CoverStyle.Case, 0.62, FontWeight.FromOpenTypeWeight(350)),
        new("switch", null, C(0x2D2D2D), C(0x2D2D2D), C(0xE60012), C(0xFF4A3D), CoverStyle.Square, 1, FontWeights.Bold),
        new("vita", "vita", C(0x122975), C(0x1A80BD), C(0x1390D6), C(0x4FE0D0), CoverStyle.Bubble, 1, FontWeights.Bold),
    }.ToDictionary(t => t.Id);

    /// <summary>Menu de cette console, ou null si elle garde l'affichage habituel.</summary>
    public static ConsoleTheme? Of(string? console) => console != null && All.TryGetValue(console, out var theme) ? theme : null;

    public static IEnumerable<ConsoleTheme> Every => All.Values;

    /// <summary>Taille d'une jaquette carrée ou ronde, et place prise par chaque jaquette dans le bandeau.</summary>
    public const double Tile = 204;
    public double Slot => Covers == CoverStyle.Case ? 186 : Tile + 32;
}

/// <summary>Marque de la jaquette choisie dans le bandeau : le contour habituel, ou celui du menu de la console.</summary>
internal sealed class CoverMark
{
    /// <summary>Halo, derrière la jaquette.</summary>
    public UIElement? Behind { get; private init; }
    /// <summary>Contour, par-dessus.</summary>
    public required UIElement Front { get; init; }
    /// <summary>Partie qui bat, et ses deux opacités.</summary>
    private UIElement? _beats;
    private double _from, _to, _seconds;

    public void Show(bool on, Func<DoubleAnimation, DoubleAnimation> rate)
    {
        Front.Opacity = on ? 1 : 0;
        if (Behind != null) Behind.Opacity = on ? 1 : 0;
        _beats?.BeginAnimation(UIElement.OpacityProperty, !on ? null : rate(new DoubleAnimation(_from, _to, TimeSpan.FromSeconds(_seconds))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }));
    }

    private static Border Ring(double gap, double thickness, double radius, Brush brush) =>
        new() { CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(thickness), Margin = new Thickness(-gap - thickness), BorderBrush = brush, IsHitTestVisible = false };

    private static readonly Dictionary<(Color, double, double, int, int), ImageSource> Halos = new();

    /// <summary>Halo flou autour d'une jaquette : une image calculée une seule fois. Un effet vivant serait refait à chaque battement.</summary>
    private static Image Halo(Color color, double blur, double spread, double width, double height)
    {
        double edge = blur + spread;
        int w = (int)Math.Ceiling(width + edge * 2), h = (int)Math.Ceiling(height + edge * 2);
        if (!Halos.TryGetValue((color, blur, spread, w, h), out var image))
        {
            var card = new Border { Width = w, Height = h, Child = new Border { Margin = new Thickness(blur), CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(color) }, Effect = new BlurEffect { Radius = blur } };
            card.Measure(new Size(w, h));
            card.Arrange(new Rect(0, 0, w, h));
            var drawn = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            drawn.Render(card);
            drawn.Freeze();
            Halos[(color, blur, spread, w, h)] = image = drawn;
        }
        return new Image { Source = image, Stretch = Stretch.Fill, Margin = new Thickness(-edge), IsHitTestVisible = false };
    }

    public static CoverMark For(ConsoleTheme? theme, double width, double height)
    {
        static SolidColorBrush Paint(uint argb) => new(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        CoverMark mark;
        switch (theme)
        {
            case null:
                var ring = Ring(3, 3, 12, Brushes.Transparent);
                ring.SetResourceReference(Border.BorderBrushProperty, "AccentGradient");
                mark = new CoverMark { Front = ring };
                break;
            case { Covers: CoverStyle.Square }:
                // Contour cyan qui bat entre deux tons, décollé de la tuile.
                var light = Ring(0, 5, 6, Paint(0xFF5FF4FF));
                light.Margin = new Thickness(-5);
                mark = new CoverMark { Front = new Grid { IsHitTestVisible = false, Margin = new Thickness(-5), Children = { Ring(0, 5, 6, Paint(0xFF00B7D8)), light } }, _beats = light, _from = 0, _to = 1, _seconds = 0.55 };
                break;
            case { Covers: CoverStyle.Bubble }:
                mark = new CoverMark { Front = Ring(0, 5, ConsoleTheme.Tile / 2 + 5, Paint(0xF0FFFFFF)) };
                break;
            case { Glass: true }:
                mark = new CoverMark { Behind = Halo(theme.A, 34, 6, width, height), Front = Ring(0, 2, 5, Paint(0xFF9CC9FF)) };
                break;
            default:
                var halo = Halo(Colors.White, 26, 3, width, height);
                mark = new CoverMark { Behind = new Grid { IsHitTestVisible = false, Children = { halo } }, Front = Ring(0, 1.5, 5, Paint(0xB0FFFFFF)), _beats = halo, _from = 0.35, _to = 0.95, _seconds = 1 };
                break;
        }
        mark.Front.Opacity = 0;
        if (mark.Behind != null) mark.Behind.Opacity = 0;
        return mark;
    }

    /// <summary>
    /// Jaquette entière dans une tuile carrée ou ronde : jamais rognée, le titre du jeu reste lisible. Ses propres couleurs,
    /// floutées, remplissent le reste. Le tout est gardé en texture par la jaquette : le flou n'est calculé qu'une fois.
    /// </summary>
    public static UIElement Whole(ImageSource source, double size, bool round)
    {
        double aspect = source.Width / source.Height;
        // Carré : toute la hauteur (ou la largeur). Rond : le plus grand rectangle qui tient dans le cercle.
        double height = round ? size * 0.99 / Math.Sqrt(1 + aspect * aspect) : Math.Min(size, size / aspect);
        var cover = new Image { Source = source, Width = height * aspect, Height = height, Stretch = Stretch.Fill, Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 16, Opacity = 0.6 } };
        RenderOptions.SetBitmapScalingMode(cover, BitmapScalingMode.HighQuality);
        return new Grid
        {
            IsHitTestVisible = false,
            Clip = round ? new EllipseGeometry(new Rect(0, 0, size, size)) : new RectangleGeometry(new Rect(0, 0, size, size), 3, 3),
            Children =
            {
                new Rectangle { Margin = new Thickness(-30), Fill = new ImageBrush(source) { Stretch = Stretch.UniformToFill }, Effect = new BlurEffect { Radius = 26 } },
                new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x4D, 0, 0, 0)) },
                cover,
            },
        };
    }

    /// <summary>Reflets d'une bulle, posés sur sa jaquette ronde.</summary>
    public static UIElement Gloss()
    {
        static GradientStop Stop(byte alpha, double at) => new(Color.FromArgb(alpha, 255, 255, 255), at);
        return new Grid
        {
            IsHitTestVisible = false,
            Children =
            {
                new Ellipse { Fill = new RadialGradientBrush { Center = new Point(0.5, -0.08), GradientOrigin = new Point(0.5, -0.08), RadiusX = 0.85, RadiusY = 0.55, GradientStops = { Stop(0xB4, 0), Stop(0x24, 0.96), Stop(0, 1) } } },
                new Ellipse { Fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), GradientStops = { Stop(0, 0.72), Stop(0x40, 1) } } },
                new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), StrokeThickness = 3 },
            },
        };
    }
}
