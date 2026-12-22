using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Models;

namespace AstraHub.Views;

/// <summary>Image large d'un jeu dans une carte arrondie, cadrée sur son sujet. Sans découpe ni effet : le défilement reste fluide.</summary>
internal sealed class GameStrip : Border
{
    private readonly ImageBrush _brush = new() { Stretch = Stretch.Fill };
    private BackdropArt? _art;

    /// <summary>Place du sujet dans la largeur de la carte.</summary>
    public double Subject { get; init; } = .5;

    public GameStrip()
    {
        RenderOptions.SetBitmapScalingMode(_brush, BitmapScalingMode.HighQuality);
        SetResourceReference(BackgroundProperty, "Raise3");
        SizeChanged += (_, _) => Fit();
    }

    public void Show(BackdropArt? art)
    {
        _art = art;
        _brush.ImageSource = art?.Image;
        if (art?.Image == null) { SetResourceReference(BackgroundProperty, "Raise3"); return; }
        Background = _brush;
        Fit();
    }

    private void Fit()
    {
        if (_art?.Image is not { } image || ActualWidth <= 0 || ActualHeight <= 0) return;
        double shape = ActualWidth / ActualHeight / ((double)image.PixelWidth / image.PixelHeight);
        _brush.Viewbox = shape <= 1
            ? new Rect(Math.Clamp(_art.Focus - Subject * shape, 0, 1 - shape), 0, shape, 1)
            : new Rect(0, (1 - 1 / shape) * .3, 1, 1 / shape);   // image plus haute que la carte (jaquette) : plutôt le haut
    }

    /// <summary>Image d'un jeu à la taille d'une carte. À appeler hors du fil d'interface.</summary>
    public static BackdropArt Read(Game? game, string appId, string cover, int width, int logo) =>
        Backdrop.Load(appId.Length > 0, appId, cover, game?.Panorama ?? "", width, logo, tint: false);
}
