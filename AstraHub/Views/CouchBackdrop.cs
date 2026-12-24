using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace AstraHub.Views;

/// <summary>Image de fond d'un jeu dans le mode canapé.</summary>
/// <param name="Focus">Place du sujet dans la largeur de l'image, de 0 à 1.</param>
/// <param name="Sharp">Grande image du jeu ; faux : sa jaquette floutée.</param>
internal sealed record CouchArt(BitmapSource Image, double Focus, bool Sharp);

/// <summary>
/// Fond du mode canapé : la grande image du jeu en haut, son sujet à droite, qui se perd dans le noir à gauche sous le titre et en
/// bas sous les jaquettes. Trois images superposées : la nouvelle arrive par-dessus, celles du dessous restent pleines jusque-là,
/// l'écran ne s'assombrit pas entre deux jeux. Le même fond est dessiné dans chaque fenêtre, à la taille de l'écran entier.
/// </summary>
public sealed class CouchBackdrop : Canvas
{
    internal const int Slots = 3;
    /// <summary>Part de la hauteur occupée par une image très large : agrandie davantage, elle serait floue et perdrait ses côtés.</summary>
    internal const double ArtHeight = .70;
    /// <summary>Place du sujet dans la largeur de l'écran, à droite du titre.</summary>
    private const double Subject = .70;
    private static readonly Color Night = Color.FromRgb(5, 6, 8);

    private readonly Image[] _images = new Image[Slots];
    private readonly CouchArt?[] _arts = new CouchArt?[Slots];
    private readonly Rectangle[] _shades;
    private int _top;

    public CouchBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Background = Paint(new SolidColorBrush(Night));
        for (int i = 0; i < Slots; i++)
        {
            _images[i] = new Image { Stretch = Stretch.Fill, Opacity = 0, RenderTransformOrigin = new Point(.5, .5) };
            RenderOptions.SetBitmapScalingMode(_images[i], BitmapScalingMode.Linear);
            Children.Add(_images[i]);
        }
        _shades =
        [
            Shade(new Point(1, 0), (0xF2, 0), (0xDC, .13), (0x9A, .28), (0x3C, .44), (0, .60)),
            Shade(new Point(0, 1), (0x78, 0), (0x28, .09), (0, .18)),
            Shade(new Point(0, 1), (0, .30), (0x2A, .42), (0x80, .52), (0xD6, .60), (0xF8, .66), (0xFF, ArtHeight), (0xFF, 1)),
        ];
        foreach (var shade in _shades) { SetZIndex(shade, int.MaxValue); Children.Add(shade); }
        SizeChanged += (_, _) => Lay();
    }

    private static Rectangle Shade(Point to, params (byte Alpha, double At)[] stops) => new()
    {
        IsHitTestVisible = false,
        Fill = Paint(new LinearGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(Color.FromArgb(s.Alpha, Night.R, Night.G, Night.B), s.At))), new Point(0, 0), to)),
    };

    private static T Paint<T>(T brush) where T : Brush { brush.Freeze(); return brush; }

    /// <summary>Place d'une image sur un écran : elle le remplit en largeur, sujet à droite ; floutée, elle le couvre en entier.</summary>
    internal static Rect Place(CouchArt art, double width, double height, double part = ArtHeight, double subject = Subject)
    {
        double ratio = (double)art.Image.PixelWidth / art.Image.PixelHeight;
        double h = Math.Max(height * (art.Sharp ? part : 1), width / ratio), w = h * ratio;
        return art.Sharp ? new Rect(-Math.Clamp(art.Focus * w - subject * width, 0, Math.Max(0, w - width)), Math.Min(0, (height - h) * .3), w, h)
            : new Rect((width - w) / 2, (height - h) / 2, w, h);
    }

    private void Lay()
    {
        foreach (var shade in _shades) (shade.Width, shade.Height) = (ActualWidth, ActualHeight);
        for (int i = 0; i < Slots; i++) Lay(i);
    }

    private void Lay(int slot)
    {
        if (_arts[slot] is not { } art || ActualWidth <= 0) return;
        var at = Place(art, ActualWidth, ActualHeight);
        var image = _images[slot];
        (image.Width, image.Height) = (at.Width, at.Height);
        SetLeft(image, at.X);
        SetTop(image, at.Y);
    }

    /// <summary>Met une image par-dessus les autres, encore invisible si <paramref name="enter"/> l'amène en fondu.</summary>
    internal void Show(int slot, CouchArt art, Transform move, DoubleAnimationBase enter)
    {
        var image = _images[slot];
        _arts[slot] = art;
        image.Source = art.Image;
        image.RenderTransform = move;
        Lay(slot);
        SetZIndex(image, ++_top);
        image.BeginAnimation(OpacityProperty, enter);
    }

    /// <summary>Retire les images des autres places, entièrement recouvertes ; sans place gardée, toutes s'effacent.</summary>
    internal void Keep(int slot, DoubleAnimationBase? leave = null)
    {
        for (int i = 0; i < Slots; i++)
        {
            if (i == slot) continue;
            if (leave != null) { _images[i].BeginAnimation(OpacityProperty, leave); continue; }
            _images[i].BeginAnimation(OpacityProperty, null);
            _images[i].Source = null;
            _arts[i] = null;
        }
    }
}
