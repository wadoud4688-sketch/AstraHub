using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>Image large, logo et couleur de fond d'un jeu. <see cref="Tone"/> : teinte sombre tirée de l'image.</summary>
internal sealed record BackdropArt(BitmapSource? Image, BitmapSource? Logo, Color Tone, bool DarkLogo = false)
{
    /// <summary>Le jeu a une image à lui (large, ou sa jaquette) : il peut occuper le fond.</summary>
    public bool HasImage => Image != null;

    /// <summary>Teinte très claire du jeu, pour les petits titres posés sur l'image.</summary>
    public Color Light => Color.FromRgb((byte)(255 + (Tone.R - 255) * .22), (byte)(255 + (Tone.G - 255) * .22), (byte)(255 + (Tone.B - 255) * .22));

    /// <summary>Ombre portée sous un logo clair ; halo clair autour d'un logo sombre, qui se perdrait sur l'image assombrie.</summary>
    public System.Windows.Media.Effects.Effect LogoEffect()
    {
        var e = DarkLogo
            ? new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.White, ShadowDepth = 0, BlurRadius = 22, Opacity = .45 }
            : new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, ShadowDepth = 4, Direction = 270, BlurRadius = 18, Opacity = .6 };
        e.Freeze();
        return e;
    }
}

/// <summary>Ombres posées sur l'image : à gauche, au milieu et à droite, puis en haut et à mi-hauteur ; part de la fenêtre occupée par l'image.</summary>
internal sealed record BackdropShade(double Left, double Middle, double MiddleAt, double Right, double Top, double Half, double HalfAt, double Height)
{
    public static readonly BackdropShade Home = new(.86, .35, .45, .25, .15, .55, .656, .667);
    public static readonly BackdropShade Game = new(.80, .20, .50, .10, .20, .45, .625, .667);
    public static readonly BackdropShade Recap = new(.82, .30, .55, .25, .10, .60, .629, .729);
}

/// <summary>
/// Fond de la fenêtre : l'image du jeu derrière toute la page, dock compris. Une page le demande quand elle s'affiche et
/// le rend quand elle disparaît ; sans page, la fenêtre garde ses lueurs habituelles.
/// </summary>
internal sealed class Backdrop : Grid
{
    private static readonly Color Night = Color.FromRgb(0x0A, 0x0C, 0x12);
    private readonly Image _image = NewImage(), _last = NewImage();
    private readonly Border _base = new(), _side = new(), _down = new(), _veil = new() { Background = new SolidColorBrush(Night), Opacity = 0 };
    private readonly Grid _picture = new() { VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private object? _owner;
    private BackdropArt? _art;
    private BackdropShade _shade = BackdropShade.Home;

    /// <summary>L'image du jeu occupe le fond (true), ou la fenêtre a repris son fond habituel.</summary>
    public event Action<bool>? Changed;
    public bool IsOn { get; private set; }

    public Backdrop()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        _picture.Children.Add(_last);
        _picture.Children.Add(_image);
        _picture.Children.Add(_side);
        _picture.Children.Add(_down);
        Children.Add(_base);
        Children.Add(_picture);
        Children.Add(_veil);
        SizeChanged += (_, _) => Fit();
        _leave.Tick += (_, _) => { _leave.Stop(); if (_owner == null) Hide(); };
    }

    private static Image NewImage()
    {
        var image = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Opacity = 0 };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private void Fit() => _picture.Height = Math.Max(640, ActualHeight * _shade.Height);

    /// <summary>Affiche l'image d'un jeu. <paramref name="still"/> : sans fondu, pour une image enregistrée.</summary>
    public void Show(object owner, BackdropArt art, BackdropShade shade, bool still = false)
    {
        _leave.Stop();
        bool same = ReferenceEquals(_art, art) && IsOn && ReferenceEquals(_shade, shade);
        _owner = owner;
        if (same) return;
        bool animate = PopupMotion.Enabled && IsVisible && IsOn;
        _last.BeginAnimation(OpacityProperty, null);
        _last.Source = animate ? _image.Source : null;
        _last.Opacity = animate ? 1 : 0;
        _art = art;
        _shade = shade;
        Color low = Mix(Night, art.Tone, .10), edge = Mix(Color.FromRgb(0x08, 0x08, 0x0C), art.Tone, .05);
        _base.Background = Gradient(new Point(0, 0), new Point(0, 1), (low, 0), (low, shade.Height), (Night, 1));
        _side.Background = Gradient(new Point(0, 0), new Point(1, 0), (Alpha(edge, shade.Left), 0), (Alpha(edge, shade.Middle), shade.MiddleAt), (Alpha(edge, shade.Right), 1));
        _down.Background = Gradient(new Point(0, 0), new Point(0, 1), (Alpha(Night, shade.Top), 0), (Alpha(low, shade.Half), shade.HalfAt), (low, 1));
        _image.Source = SystemParameters.HighContrast ? null : art.Image;
        _veil.Opacity = 0;
        Fit();
        Visibility = Visibility.Visible;
        _image.BeginAnimation(OpacityProperty, null);
        _image.Opacity = 1;
        if (PopupMotion.Enabled && !still)
        {
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.Stop };
            int rate = PageTransition.AnimationRate(this);
            if (rate > 60) Timeline.SetDesiredFrameRate(fade, rate);
            fade.Completed += (_, _) => { if (ReferenceEquals(_art, art)) { _last.Source = null; _last.Opacity = 0; } };
            _image.BeginAnimation(OpacityProperty, fade);
        }
        if (IsOn) return;
        IsOn = true;
        Changed?.Invoke(true);
    }

    /// <summary>La page disparaît. Court délai : la suivante reprend souvent le fond, sans éclair entre les deux.</summary>
    public void Leave(object owner)
    {
        if (!ReferenceEquals(_owner, owner)) return;
        _owner = null;
        _leave.Stop();
        _leave.Start();
    }

    /// <summary>Assombrit l'image à mesure que la page défile par-dessus, pour garder le texte lisible.</summary>
    public void Scroll(object owner, double offset)
    {
        if (ReferenceEquals(_owner, owner)) _veil.Opacity = Math.Clamp(offset / 420, 0, 1) * .82;
    }

    private void Hide()
    {
        Visibility = Visibility.Collapsed;
        _image.BeginAnimation(OpacityProperty, null);
        _image.Source = _last.Source = null;
        _art = null;
        IsOn = false;
        Changed?.Invoke(false);
    }

    // ───────────── Image d'un jeu ─────────────
    /// <summary>Image large du jeu (décor choisi, cache de Steam), sinon sa jaquette floutée ; logo et teinte. À appeler hors du fil d'interface.</summary>
    internal static BackdropArt Load(bool isSteam, string appId, string cover, string? panorama)
    {
        string steam = "";
        if (isSteam) try { steam = SteamScanner.FindSteamPath(App.Settings.SteamPath) ?? ""; } catch { }
        var image = GameView.PanoramaImage(panorama);
        if (image == null && isSteam && SteamScanner.FindLocalArt(steam, appId, "library_hero") is string wide) image = GameView.Load(wide, 1920);
        var small = image == null && cover.Length > 0 && File.Exists(cover) ? GameView.Load(cover, 96) : null;
        if (small != null) image = Soft(small);
        var (logo, dark) = isSteam && SteamScanner.FindLocalArt(steam, appId, "logo") is string file && GameView.Load(file, 760) is { } raw ? Trim(raw) : (null, false);
        var tint = image == null || !App.Settings.Couch.GameColors ? null : CoverArt.TintOf(image) ?? CoverArt.TintOf(image, allowMuted: true);
        return new(image, logo, tint?.Main ?? Color.FromRgb(0x7C, 0x5C, 0xFF), dark);
    }

    /// <summary>Retire les bords transparents d'un logo (très larges chez certains jeux) et dit s'il est sombre.</summary>
    internal static (BitmapSource Logo, bool Dark) Trim(BitmapSource logo)
    {
        double scale = Math.Min(1, 180.0 / Math.Max(logo.PixelWidth, logo.PixelHeight));
        var small = new FormatConvertedBitmap(scale < 1 ? new TransformedBitmap(logo, new ScaleTransform(scale, scale)) : logo, PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight, left = w, top = h, right = -1, bottom = -1;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        double light = 0, weight = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (px[i + 3] < 40) continue;
                left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                light += (.114 * px[i] + .587 * px[i + 1] + .299 * px[i + 2]) * px[i + 3];
                weight += px[i + 3] * 255.0;
            }
        if (right < left) return (logo, false);
        double kx = (double)logo.PixelWidth / w, ky = (double)logo.PixelHeight / h;
        int x0 = Math.Max(0, (int)((left - 1) * kx)), y0 = Math.Max(0, (int)((top - 1) * ky));
        var cut = new CroppedBitmap(logo, new Int32Rect(x0, y0, Math.Min(logo.PixelWidth, (int)Math.Ceiling((right + 2) * kx)) - x0, Math.Min(logo.PixelHeight, (int)Math.Ceiling((bottom + 2) * ky)) - y0));
        cut.Freeze();
        return (cut, light / weight < .20);
    }

    internal static Task<BackdropArt> LoadAsync(Game game)
    {
        bool steam = game.Source == GameSource.Steam;
        string appId = game.SteamAppId, cover = game.CoverIsIcon ? "" : game.CoverPath, panorama = game.Panorama;
        return Task.Run(() => Load(steam, appId, cover, panorama));
    }

    /// <summary>Petite image floutée une fois pour toutes : agrandie, elle ne coûte rien pendant le défilement.</summary>
    internal static BitmapSource Soft(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        byte[] a = new byte[stride * h], b = new byte[a.Length];
        bgra.CopyPixels(a, stride, 0);
        const int radius = 7;
        for (int pass = 0; pass < 3; pass++)
        {
            Blur(a, b, w, h, 4, stride, radius);
            Blur(b, a, h, w, stride, 4, radius);
        }
        var soft = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, a, stride);
        soft.Freeze();
        return soft;
    }

    /// <summary>Moyenne glissante le long d'une ligne (ou d'une colonne, selon les pas).</summary>
    private static void Blur(byte[] from, byte[] to, int length, int lines, int step, int next, int radius)
    {
        for (int line = 0; line < lines; line++)
            for (int c = 0; c < 4; c++)
            {
                int start = line * next + c, sum = 0;
                for (int i = -radius; i <= radius; i++) sum += from[start + Math.Clamp(i, 0, length - 1) * step];
                for (int i = 0; i < length; i++)
                {
                    to[start + i * step] = (byte)(sum / (2 * radius + 1));
                    sum += from[start + Math.Min(i + radius + 1, length - 1) * step] - from[start + Math.Max(i - radius, 0) * step];
                }
            }
    }

    private static Color Alpha(Color c, double a) => Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B);
    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static LinearGradientBrush Gradient(Point from, Point to, params (Color Color, double At)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (color, at) in stops) brush.GradientStops.Add(new GradientStop(color, at));
        brush.Freeze();
        return brush;
    }
}
