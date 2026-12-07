using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Bandeau des pages Dolby Vision et Dolby Atmos : à gauche le profil ou le thème actif (nom, description, valeurs
/// en étiquettes, boutons), à droite un visuel (aperçu de l'image, courbe de l'égaliseur).
/// </summary>
internal sealed class MediaHero : Border
{
    public readonly StackPanel KickerRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
    public readonly TextBlock Title = new() { FontSize = 30, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    public readonly TextBlock Desc = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 36, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 2, 0, 10), MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };
    public readonly WrapPanel Meta = new() { Margin = new Thickness(0, 0, 0, 8) };
    public readonly StackPanel Buttons = new() { Orientation = Orientation.Horizontal };
    public readonly Border Right = new Filler();
    private readonly ColumnDefinition _rightColumn = new() { Width = new GridLength(46, GridUnitType.Star) };

    public MediaHero(string kicker)
    {
        MinHeight = 206;
        CornerRadius = new CornerRadius(18);
        BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "Card");
        SetResourceReference(BorderBrushProperty, "Stroke");
        var k = new TextBlock { Text = kicker.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        k.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        KickerRow.Children.Add(k);
        Title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Desc.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 18, 20, 18) };
        left.Children.Add(KickerRow);
        left.Children.Add(Title);
        left.Children.Add(Desc);
        left.Children.Add(Meta);
        left.Children.Add(Buttons);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(_rightColumn);
        grid.Children.Add(left);
        Grid.SetColumn(Right, 1);
        grid.Children.Add(Right);
        Child = grid;
        Loaded += (_, _) => GameView.ClipRounded(this, 18);
        SizeChanged += (_, _) => GameView.ClipRounded(this, 18);
    }

    /// <summary>Partie droite : remplit la hauteur du bandeau sans l'agrandir (une image garderait sinon sa propre hauteur).</summary>
    private sealed class Filler : Border
    {
        protected override Size MeasureOverride(Size available)
        {
            Child?.Measure(new Size(double.IsInfinity(available.Width) ? 0 : available.Width, RenderSize.Height > 0 ? RenderSize.Height : double.PositiveInfinity));
            return new Size(0, 0);
        }
    }

    /// <summary>Sans visuel (rien à montrer sur ce PC) : le texte prend toute la largeur.</summary>
    public void ShowRight(bool show) { Right.Visibility = show ? Visibility.Visible : Visibility.Collapsed; _rightColumn.Width = new GridLength(show ? 46 : 0, GridUnitType.Star); }

    /// <summary>Valeurs en petites étiquettes : « Gamma **1,08** ».</summary>
    public void SetMeta(IEnumerable<(string Label, string? Value, string? Tip)> items)
    {
        Meta.Children.Clear();
        foreach (var (label, value, tip) in items)
        {
            var t = new TextBlock { FontSize = 12 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            t.Inlines.Add(new Run(label));
            if (value != null)
            {
                var v = new Run(" " + value) { FontWeight = FontWeights.SemiBold };
                v.SetResourceReference(TextElement.ForegroundProperty, "Text");
                t.Inlines.Add(v);
            }
            var chip = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(0, 0, 6, 6), Child = t, ToolTip = tip };
            chip.SetResourceReference(BackgroundProperty, "Raise1");
            chip.SetResourceReference(BorderBrushProperty, "Stroke");
            Meta.Children.Add(chip);
        }
    }

    public static Button SmallButton(string glyph, string text, Action click, out TextBlock label)
    {
        var b = PerfParts.Button(glyph, text, "GhostButton", click, out label);
        b.Padding = new Thickness(12, 7, 14, 7);
        b.FontSize = 12.5;
        b.Margin = new Thickness(0, 0, 8, 0);
        return b;
    }
}

/// <summary>
/// Aperçu d'un profil d'image sur une vraie image de jeu : la même table de correction que celle envoyée à l'écran
/// (luminosité, contraste, gamma, zones sombres, température). Couleurs et nuance, appliquées par le pilote AMD, sont
/// approchées ; la luminosité du moniteur (matérielle) n'est pas représentée.
/// </summary>
internal static class PicturePreview
{
    public sealed record Pixels(int Width, int Height, byte[] Bgra);

    private static readonly Random Pick = new();
    private static string _last = "";

    /// <summary>
    /// Image large d'un jeu de la bibliothèque (cache local de Steam), tirée au hasard parmi ceux qui en ont une, et
    /// jamais deux fois de suite la même. Réduite à la largeur voulue. À appeler hors du fil d'interface.
    /// </summary>
    public static (Pixels? Pixels, string Name) Load(int width)
    {
        string steam = "";
        try { steam = SteamScanner.FindSteamPath(App.Settings.SteamPath) ?? ""; } catch { }
        if (steam.Length == 0) return (null, "");
        var games = App.Library.Games.Where(g => g.Source == GameSource.Steam && g.SteamAppId.Length > 0 && !g.Hidden)
            .Where(g => SteamScanner.FindLocalArt(steam, g.SteamAppId, "library_hero") != null).ToList();
        if (games.Count > 1) games.RemoveAll(g => g.SteamAppId == _last);
        int start;
        lock (Pick) start = games.Count == 0 ? 0 : Pick.Next(games.Count);
        for (int i = 0; i < games.Count; i++)
        {
            var g = games[(start + i) % games.Count];
            try
            {
                var (hero, _, blurred) = GameView.LoadArt(true, steam, g.SteamAppId, "");
                if (hero == null || blurred) continue;
                _last = g.SteamAppId;
                return (From(hero, width), g.Name);
            }
            catch { }
        }
        return (null, "");
    }

    public static Pixels From(BitmapSource source, int width)
    {
        double scale = Math.Min(1, width / (double)source.PixelWidth);
        BitmapSource b = scale < 1 ? new TransformedBitmap(source, new ScaleTransform(scale, scale)) : source;
        var conv = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        return new Pixels(w, h, px);
    }

    public static BitmapSource Render(Pixels src, PictureValues v)
    {
        var ramp = PictureService.BuildRamp(v, null);
        var lut = new byte[768];
        for (int i = 0; i < 768; i++) lut[i] = (byte)(ramp[i] >> 8);
        double sat = Math.Clamp(v.Saturation, 0, 200) / 100.0, hue = v.Hue * Math.PI / 180;
        bool color = Math.Abs(sat - 1) > 0.005 || v.Hue != 0;
        // Rotation de teinte (matrice classique autour de l'axe des gris), puis saturation autour de la luminance.
        double c = Math.Cos(hue), s = Math.Sin(hue);
        double[] m =
        {
            0.213 + c * 0.787 - s * 0.213, 0.715 - c * 0.715 - s * 0.715, 0.072 - c * 0.072 + s * 0.928,
            0.213 - c * 0.213 + s * 0.143, 0.715 + c * 0.285 + s * 0.140, 0.072 - c * 0.072 - s * 0.283,
            0.213 - c * 0.213 - s * 0.787, 0.715 - c * 0.715 + s * 0.715, 0.072 + c * 0.928 + s * 0.072,
        };
        var dst = new byte[src.Bgra.Length];
        var p = src.Bgra;
        for (int i = 0; i < p.Length; i += 4)
        {
            int b = p[i], g = p[i + 1], r = p[i + 2];
            if (color)
            {
                double r2 = m[0] * r + m[1] * g + m[2] * b, g2 = m[3] * r + m[4] * g + m[5] * b, b2 = m[6] * r + m[7] * g + m[8] * b;
                double y = 0.2126 * r2 + 0.7152 * g2 + 0.0722 * b2;
                r = Clamp(y + (r2 - y) * sat); g = Clamp(y + (g2 - y) * sat); b = Clamp(y + (b2 - y) * sat);
            }
            dst[i] = lut[512 + b]; dst[i + 1] = lut[256 + g]; dst[i + 2] = lut[r]; dst[i + 3] = 255;
        }
        var bmp = BitmapSource.Create(src.Width, src.Height, 96, 96, PixelFormats.Bgra32, null, dst, src.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    private static int Clamp(double x) => x < 0 ? 0 : x > 255 ? 255 : (int)(x + 0.5);
}

/// <summary>Petite courbe d'un thème sonore (sans axes), pour les cartes de choix.</summary>
internal sealed class MiniCurve : FrameworkElement
{
    private double[] _db = Array.Empty<double>();
    public void SetCurve(double[] db) { _db = db; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var zero = new Pen(Res<Brush>("Stroke"), 1) { DashStyle = new DashStyle(new double[] { 3, 4 }, 0) };
        dc.DrawLine(zero, new Point(0, h / 2), new Point(w, h / 2));
        if (_db.Length < 2) return;
        var g = new StreamGeometry();
        using (var c = g.Open())
            for (int i = 0; i < _db.Length; i++)
            {
                var p = new Point(i / (double)(_db.Length - 1) * w, h / 2 - Math.Clamp(_db[i], -12, 12) / 12 * (h / 2 - 1));
                if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
            }
        dc.DrawGeometry(null, new Pen(Res<Brush>("AccentGradient"), 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }
}
