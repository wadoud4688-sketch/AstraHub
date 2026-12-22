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
    /// <summary>Où se trouve le sujet de l'image dans sa largeur (0 à gauche, 1 à droite).</summary>
    public double Focus { get; init; } = .5;

    /// <summary>La partie gauche de l'image est claire : un logo sombre s'y lit sans halo.</summary>
    public bool BrightLeft { get; init; }

    /// <summary>Clarté moyenne de l'image, de 0 (noire) à 1 (blanche).</summary>
    public double Bright { get; init; }

    /// <summary>Le jeu a une image à lui (large, ou sa jaquette) : il peut occuper le fond.</summary>
    public bool HasImage => Image != null;

    /// <summary>Numéro Steam du jeu montré, pour choisir son ambiance.</summary>
    public string AppId { get; init; } = "";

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
    /// <summary>Place du sujet dans la largeur de la fenêtre ; null : image centrée.</summary>
    public double? Subject { get; init; }

    /// <summary>Ombre au bas de l'image : 1, elle se fond dans la nuit ; moins, elle continue jusqu'au bord.</summary>
    public double Bottom { get; init; } = 1;

    /// <summary>L'ambiance animée du jeu joue derrière cette page ; pas derrière une courbe ou une liste à lire.</summary>
    public bool Mood { get; init; }

    /// <summary>Couleur des ombres ; null : la nuit d'AstraHub, à peine teintée.</summary>
    public Color? Veil { get; init; }

    public static readonly BackdropShade Home = new(.86, .35, .45, .25, .15, .55, .656, .667) { Mood = true };
    public static readonly BackdropShade Game = new(.80, .20, .50, .10, .20, .45, .625, .667) { Mood = true };
    public static readonly BackdropShade Recap = new(.82, .30, .55, .25, .10, .60, .629, .729);
    public static readonly BackdropShade Session = new(.85, .25, .48, .15, 0, .5, .54, .833) { Subject = .615 };
    public static readonly BackdropShade Achievements = new(.80, .50, .60, .55, .10, .72, .434, .79);

    /// <summary>
    /// Mes performances : l'image reste entière jusqu'en bas. Une image claire est voilée d'une teinte profonde du jeu, juste
    /// assez pour lire les chiffres : du noir la salirait (un jaune deviendrait kaki).
    /// </summary>
    public static BackdropShade Performance(BackdropArt art)
    {
        double more = Math.Clamp((art.Bright - .25) * 1.5, 0, .55);
        return new(Math.Min(.86, .72 + more * .25), .10 + more * .3, .46, .30 + more * .1, 0, more * .3, .5, 1) { Bottom = more * .9, Subject = .57, Veil = more > 0 ? Backdrop.Deep(art.Tone, .30) : null };
    }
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
    private readonly Grid _decor = new();
    /// <summary>L'image et son fondu : gardés par la carte graphique, ils bougent sans être redessinés.</summary>
    private readonly Grid _scene = new() { RenderTransformOrigin = new Point(.5, .4) };
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly TranslateTransform _shift = new();
    private readonly MoodLayer _mood = new();
    private double _leanX, _leanY;
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private object? _owner;
    private BackdropArt? _art;
    private BackdropShade _shade = BackdropShade.Home;

    /// <summary>La page affichée peut avoir une ambiance animée derrière elle.</summary>
    public event Action<bool>? Moving;
    private bool _moving;

    private void Move(bool on)
    {
        if (_moving == on) return;
        _moving = on;
        Moving?.Invoke(on);
    }

    /// <summary>L'image du jeu occupe le fond (true), ou la fenêtre a repris son fond habituel.</summary>
    public event Action<bool>? Changed;
    public bool IsOn { get; private set; }

    public Backdrop()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        _scene.Children.Add(_last);
        _scene.Children.Add(_image);
        _scene.RenderTransform = new TransformGroup { Children = { _zoom, _shift } };
        // Sans accroche aux pixels : le décor glisse de moins d'un pixel à la fois.
        _scene.Loaded += (_, _) => _scene.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(_scene).DpiScaleX);
        _picture.ClipToBounds = true;
        _picture.Children.Add(_scene);
        _picture.Children.Add(_side);
        _picture.Children.Add(_down);
        Children.Add(_base);
        Children.Add(_picture);
        Children.Add(_mood);
        Children.Add(_veil);
        Children.Add(_decor);
        SizeChanged += (_, _) => { _shift.X = _shift.Y = 0; Fit(); };
        _mood.Frame += Lean;
        _leave.Tick += (_, _) => { _leave.Stop(); if (_owner == null) Hide(); };
    }

    private static Image NewImage()
    {
        var image = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Opacity = 0 };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private void Fit()
    {
        _picture.Height = Math.Max(640, ActualHeight * _shade.Height);
        Place(_image, _art, _shade.Subject, new Size(ActualWidth, _picture.Height));
    }

    /// <summary>Remplit la zone avec l'image ; <paramref name="subject"/> : place du sujet dans la largeur, sans jamais découvrir un bord.</summary>
    internal static void Place(Image image, BackdropArt? art, double? subject, Size area)
    {
        if (subject is not { } at || art?.Image is not { } source || area.Width <= 0 || area.Height <= 0)
        {
            image.Stretch = Stretch.UniformToFill;
            image.HorizontalAlignment = HorizontalAlignment.Center;
            image.Width = image.Height = double.NaN;
            image.Margin = new Thickness(0);
            return;
        }
        double scale = Math.Max(area.Width / source.PixelWidth, area.Height / source.PixelHeight), width = source.PixelWidth * scale;
        image.Stretch = Stretch.Fill;
        image.HorizontalAlignment = HorizontalAlignment.Left;
        image.Width = width;
        image.Height = source.PixelHeight * scale;
        double left = Math.Clamp(at * area.Width - art.Focus * width, area.Width - width, 0);
        image.Margin = new Thickness(left, 0, area.Width - width - left, area.Height - image.Height);
    }

    /// <summary>Affiche l'image d'un jeu. <paramref name="decor"/> : dessin posé sur toute la largeur de la fenêtre ; <paramref name="still"/> : sans fondu, pour une image enregistrée.</summary>
    public void Show(object owner, BackdropArt art, BackdropShade shade, bool still = false, FrameworkElement? decor = null)
    {
        _leave.Stop();
        if (_decor.Children.Count == 0 ? decor != null : !ReferenceEquals(_decor.Children[0], decor))
        {
            _decor.Children.Clear();
            if (decor != null) _decor.Children.Add(decor);
        }
        bool same = ReferenceEquals(_art, art) && IsOn && ReferenceEquals(_shade, shade);
        _owner = owner;
        if (same) return;
        SetMoodAsync(art, shade, still);
        bool animate = PopupMotion.Enabled && IsVisible && IsOn;
        _last.BeginAnimation(OpacityProperty, null);
        _last.Source = animate ? _image.Source : null;
        (_last.Stretch, _last.HorizontalAlignment, _last.Width, _last.Height, _last.Margin) = (_image.Stretch, _image.HorizontalAlignment, _image.Width, _image.Height, _image.Margin);
        _last.Opacity = animate ? 1 : 0;
        _art = art;
        _shade = shade;
        Color low = shade.Veil ?? Mix(Night, art.Tone, .10), edge = shade.Veil is { } veil ? Mix(veil, Night, .72) : Mix(Color.FromRgb(0x08, 0x08, 0x0C), art.Tone, .05);
        _base.Background = Gradient(new Point(0, 0), new Point(0, 1), (low, 0), (low, shade.Height), (Night, 1));
        _side.Background = Gradient(new Point(0, 0), new Point(1, 0), (Alpha(edge, shade.Left), 0), (Alpha(edge, shade.Middle), shade.MiddleAt), (Alpha(edge, shade.Right), 1));
        _down.Background = Gradient(new Point(0, 0), new Point(0, 1), (Alpha(Night, shade.Top), 0), (Alpha(low, shade.Half), shade.HalfAt), (Alpha(low, shade.Bottom), 1));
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
        if (!ReferenceEquals(_owner, owner)) return;
        _veil.Opacity = Math.Clamp(offset / 420, 0, 1) * .82;
        _mood.Want(offset < 420);
    }

    // ───────────── Ambiance ─────────────
    internal MoodLayer MoodPlaying => _mood;

    /// <summary>Choisit l'ambiance hors du fil d'interface : l'image du jeu n'attend jamais.</summary>
    private async void SetMoodAsync(BackdropArt art, BackdropShade shade, bool still)
    {
        _mood.Want(true);
        bool on = !still && shade.Mood && art.Image != null && MoodLayer.Allowed;
        Move(on);
        if (!on) { _mood.Play(Mood.None, default); return; }
        var mood = await Task.Run(() => GameMood.Of(art.AppId, art.Image!));
        if (!ReferenceEquals(_art, art) || !ReferenceEquals(_shade, shade) || !IsOn) return;   // un autre jeu a pris la place
        _mood.Play(mood, art.Tone);
    }

    /// <summary>Arrivée sur l'accueil : l'image est un peu plus près, puis recule à sa place avec l'ambiance.</summary>
    internal void Arrive()
    {
        if (_moving) _zoom.ScaleX = _zoom.ScaleY = 1.16;
    }

    /// <summary>L'écran de lancement cache tout : inutile d'animer dessous.</summary>
    internal void Covered(bool covered) => _mood.Cover(covered);

    /// <summary>Le réglage a changé.</summary>
    internal void RefreshMood()
    {
        if (_art is { } art && IsOn) SetMoodAsync(art, _shade, false);
    }

    /// <summary>Le décor suit doucement la souris et respire ; il avance avec l'ambiance, jamais seul.</summary>
    private void Lean(double time, double step)
    {
        var mouse = System.Windows.Input.Mouse.GetPosition(this);
        bool inside = mouse.X >= 0 && mouse.Y >= 0 && mouse.X <= ActualWidth && mouse.Y <= ActualHeight;
        double x = inside ? mouse.X / ActualWidth - .5 : 0, y = inside ? mouse.Y / ActualHeight - .5 : 0, k = Math.Min(1, step * 4);
        _leanX += (x - _leanX) * k;
        _leanY += (y - _leanY) * k;
        // 4 % de marge : l'image ne découvre jamais un bord.
        _zoom.ScaleX = _zoom.ScaleY += (1.045 + .01 * Math.Sin(time * .35) - _zoom.ScaleX) * Math.Min(1, step * 1.5);
        double room = (_zoom.ScaleX - 1) * .8;
        _shift.X = -_leanX * room * ActualWidth;
        _shift.Y = -_leanY * room * _picture.ActualHeight * .8;
        Leaned?.Invoke(_leanX, _leanY);
    }

    /// <summary>Penché du décor, de -0,5 à 0,5 : le logo de la page glisse un peu dans l'autre sens.</summary>
    public event Action<double, double>? Leaned;

    private void Hide()
    {
        Visibility = Visibility.Collapsed;
        _decor.Children.Clear();
        Move(false);
        _mood.Play(Mood.None, default);
        _image.BeginAnimation(OpacityProperty, null);
        _image.Source = _last.Source = null;
        _art = null;
        IsOn = false;
        Changed?.Invoke(false);
    }

    /// <summary>
    /// Dessiné une fois puis gardé par la carte graphique : une ombre ou un halo n'est plus recalculé à chaque image d'une
    /// animation ou d'un défilement. Sans effet hors d'une fenêtre (image à enregistrer), où le tracé reste net à toute taille.
    /// </summary>
    internal static T Still<T>(T element) where T : FrameworkElement
    {
        element.Loaded += (_, _) =>
        {
            double scale = VisualTreeHelper.GetDpi(element).DpiScaleX;
            if (element.CacheMode is not BitmapCache known || known.RenderAtScale != scale) element.CacheMode = new BitmapCache(scale) { SnapsToDevicePixels = true };
        };
        return element;
    }

    /// <summary>La teinte du jeu, profonde et saturée. Un jaune foncé glisse vers l'ambre, comme à l'œil, au lieu du kaki.</summary>
    internal static Color Deep(Color tone, double value)
    {
        double r = tone.R / 255.0, g = tone.G / 255.0, b = tone.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), span = max - min;
        double hue = span < 1e-6 ? 0 : max == r ? 60 * (((g - b) / span + 6) % 6) : max == g ? 60 * ((b - r) / span + 2) : 60 * ((r - g) / span + 4);
        double saturation = max < 1e-6 ? 0 : Math.Min(1, span / max * 1.1);
        if (hue is > 35 and < 80) hue = 35 + (hue - 35) * .2;
        double Part(double n) { double k = (n + hue / 60) % 6; return value * (1 - saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1)); }
        return Color.FromRgb((byte)(Part(5) * 255), (byte)(Part(3) * 255), (byte)(Part(1) * 255));
    }

    // ───────────── Image d'un jeu ─────────────
    /// <summary>Image large du jeu (décor choisi, cache de Steam), sinon sa jaquette floutée ; logo et teinte. À appeler hors du fil d'interface.</summary>
    internal static BackdropArt Load(bool isSteam, string appId, string cover, string? panorama, int width = 1920, int logoWidth = 760, bool tint = true)
    {
        string steam = "";
        if (isSteam) try { steam = SteamScanner.FindSteamPath(App.Settings.SteamPath) ?? ""; } catch { }
        var image = GameView.PanoramaImage(panorama);
        if (image == null && isSteam && SteamScanner.FindLocalArt(steam, appId, "library_hero") is string wide) image = GameView.Load(wide, width);
        var small = image == null && cover.Length > 0 && File.Exists(cover) ? GameView.Load(cover, tint ? 96 : width / 2) : null;
        if (small != null) image = tint ? Soft(small) : small;
        var (logo, dark) = isSteam && SteamScanner.FindLocalArt(steam, appId, "logo") is string file && GameView.Load(file, logoWidth) is { } raw ? Trim(raw) : (null, false);
        var hue = image == null || !tint || !App.Settings.Couch.GameColors ? null : CoverArt.TintOf(image) ?? CoverArt.TintOf(image, allowMuted: true);
        var (focus, left, light) = image == null ? (.5, false, 0) : Look(image);
        return new(image, logo, hue?.Main ?? Color.FromRgb(0x7C, 0x5C, 0xFF), dark) { Focus = small != null ? .5 : focus, BrightLeft = left, Bright = light };
    }

    /// <summary>
    /// Place du sujet dans une image large : la bande la plus détaillée (personnage, véhicule), un décor uni n'ayant presque
    /// pas de contours. Dit aussi si la gauche de l'image, où se pose le logo, est claire, et la clarté de l'ensemble.
    /// </summary>
    internal static (double Focus, bool BrightLeft, double Light) Look(BitmapSource image)
    {
        const int w = 96;
        double scale = (double)w / image.PixelWidth;
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(scale, scale)), PixelFormats.Bgra32, null, 0);
        int width = small.PixelWidth, h = small.PixelHeight, stride = width * 4;
        const int reach = 12;
        if (h < 4 || width < reach * 3) return (.5, false, 0);
        var px = new byte[stride * h];
        small.CopyPixels(px, stride, 0);
        int Step(int a, int b) => Math.Abs(px[a] - px[b]) + Math.Abs(px[a + 1] - px[b + 1]) + Math.Abs(px[a + 2] - px[b + 2]);
        var detail = new double[width];
        for (int x = 1; x < width - 1; x++)
            for (int y = 1; y < h - 1; y++)
            {
                int i = y * stride + x * 4;
                detail[x] += Step(i + 4, i - 4) + Step(i + stride, i - stride);
            }
        double Luma(int i) => .114 * px[i] + .587 * px[i + 1] + .299 * px[i + 2];
        double whole = 0;
        for (int i = 0; i < px.Length; i += 4) whole += Luma(i);
        whole /= 255.0 * width * h;
        double light = 0;
        int count = 0;
        for (int y = h / 4; y < h * 3 / 5; y++)
            for (int x = width / 10; x < width * 2 / 5; x++, count++)
                light += Luma(y * stride + x * 4);
        bool bright = count > 0 && light / count / 255 > .45;
        var band = new double[width];
        double most = 0, least = double.MaxValue;
        int peak = width / 2;
        for (int x = reach; x < width - reach; x++)
        {
            for (int k = -reach; k <= reach; k++) band[x] += detail[x + k];
            if (band[x] > most) { most = band[x]; peak = x; }
            least = Math.Min(least, band[x]);
        }
        if (most - least < most * .05) return (.5, bright, whole);   // image unie ou régulière : rien ne se détache
        double sum = 0, weight = 0;
        for (int x = Math.Max(reach, peak - 16); x <= Math.Min(width - reach - 1, peak + 16); x++)
        {
            double k = Math.Max(0, (band[x] - least) / (most - least) - .6);
            sum += x * k;
            weight += k;
        }
        return (weight > 0 ? sum / weight / (width - 1) : .5, bright, whole);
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
        return Task.Run(() => Load(steam, appId, cover, panorama) with { AppId = appId });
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
