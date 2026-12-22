using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Ambiance animée entre l'image du jeu et la page : braises, pluie, neige, étoiles… (<see cref="Mood"/>), aux couleurs du jeu.
/// Tout est dessiné avec quelques petites images préparées une fois. Rien ne tourne quand la fenêtre n'est pas au premier
/// plan, quand une partie est en cours ou quand la page a défilé.
/// </summary>
internal sealed class MoodLayer : FrameworkElement
{
    /// <summary>Un grain : place, vitesse, profondeur (0 loin, 1 près), phase et vie propres.</summary>
    private struct Grain { public double X, Y, Vx, Vy, Depth, Phase, Turn; public int Look; }

    private readonly DrawingVisual _visual = new();
    private readonly Random _random = new();
    private Grain[] _grains = [];
    private ImageSource[][] _looks = [];   // [aspect][opacité]
    private Mood _mood;
    private Color _tone;
    private bool _running, _wanted = true, _leaving;
    private (Mood Mood, Color Tone) _next;
    private double _time, _strength;
    private TimeSpan _last;
    private const int Steps = 10;

    /// <summary>Image suivante : temps écoulé en secondes. Sert aussi au léger mouvement du décor.</summary>
    public event Action<double, double>? Frame;

    public MoodLayer()
    {
        IsHitTestVisible = false;
        AddVisualChild(_visual);
        IsVisibleChanged += (_, _) => Update();
        Loaded += (_, _) => { if (Window.GetWindow(this) is { } w) { w.Activated += OnWindow; w.Deactivated += OnWindow; w.StateChanged += OnWindow; } App.Play.Changed += OnPlay; Update(); };
        Unloaded += (_, _) => { if (Window.GetWindow(this) is { } w) { w.Activated -= OnWindow; w.Deactivated -= OnWindow; w.StateChanged -= OnWindow; } App.Play.Changed -= OnPlay; Update(); };
        SizeChanged += (_, _) => { if (_mood != Mood.None) Fill(); };
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _visual;
    private void OnWindow(object? sender, EventArgs e) => Update();
    private void OnPlay() => Dispatcher.BeginInvoke(Update);

    public Mood Mood => _mood;
    internal bool Running => _running;

    /// <summary>Change d'ambiance ; <see cref="Mood.None"/> l'arrête.</summary>
    public void Play(Mood mood, Color tone)
    {
        if ((mood, tone) == (_leaving ? _next : (_mood, _tone))) return;
        if (_leaving && (mood, tone) == (_mood, _tone)) { _leaving = false; return; }   // revenu au même jeu avant la fin du fondu
        _next = (mood, tone);
        // L'ambiance d'avant s'efface en un quart de seconde, la nouvelle arrive en douceur.
        if (_running && _strength > .05 && mood != Mood.None) _leaving = true;
        else Swap();
    }

    private void Swap()
    {
        _leaving = false;
        (_mood, _tone) = _next;
        _strength = 0;
        _looks = Looks(_mood, _tone);
        Fill();
        if (_mood == Mood.None) using (_visual.RenderOpen()) { }
        Update();
    }

    /// <summary>La page a défilé loin du haut : l'image est voilée, l'ambiance s'arrête.</summary>
    public void Want(bool wanted)
    {
        if (_wanted == wanted) return;
        _wanted = wanted;
        Update();
    }

    private bool _covered;
    /// <summary>Quelque chose recouvre toute la fenêtre.</summary>
    public void Cover(bool covered)
    {
        if (_covered == covered) return;
        _covered = covered;
        Update();
    }

    /// <summary>La fenêtre est au premier plan. Remplacé par les bancs de mesure, dont la fenêtre reste derrière.</summary>
    internal static Func<Window, bool> Front = w => w.IsActive;

    internal static bool Allowed => App.Settings.GameMoods && PopupMotion.Enabled && Drawable;
    /// <summary>La carte graphique dessine les fenêtres (pas le mode logiciel de secours).</summary>
    internal static bool Drawable => !App.Settings.SoftwareRendering && RenderOptions.ProcessRenderMode != System.Windows.Interop.RenderMode.SoftwareOnly && RenderCapability.Tier >> 16 >= 2;

    private void Update()
    {
        bool run = _wanted && !_covered && _mood != Mood.None && IsLoaded && IsVisible && Allowed && App.Play.Current.Length == 0 && Window.GetWindow(this) is { WindowState: not WindowState.Minimized } w && Front(w);
        if (run == _running) return;
        _running = run;
        _last = default;
        CompositionTarget.Rendering -= Tick;
        if (!run) return;
        // Au rythme exact de l'écran : sauter des images donne des pas inégaux, bien visibles sur la pluie.
        CompositionTarget.Rendering += Tick;
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (!_running || now == _last) return;   // WPF peut annoncer deux fois la même image
        double step = _last == default ? 0 : Math.Min(.05, (now - _last).TotalSeconds);
        _last = now;
        Advance(step);
        Frame?.Invoke(_time, step);
    }

    /// <summary>Avance et redessine ; appelé aussi par les tests, pour une image fixe.</summary>
    internal void Advance(double step)
    {
        _time += step;
        _strength = _leaving ? _strength - step / .25 : Math.Min(1, _strength + step / .9);
        if (_strength < 0) Swap();
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1 || _looks.Length == 0) return;
        for (int i = 0; i < _grains.Length; i++) Move(ref _grains[i], step, w, h);
        using var dc = _visual.RenderOpen();
        for (int i = 0; i < _grains.Length; i++) Draw(dc, ref _grains[i], w, h);
    }

    // ───────────── Grains ─────────────
    private double Between(double a, double b) => a + _random.NextDouble() * (b - a);

    private static int Count(Mood mood) => mood switch
    {
        Mood.Embers => 150, Mood.Ash => 150, Mood.Snow => 190, Mood.Rain => 210, Mood.Fog => 14, Mood.Stars => 170,
        Mood.Fireflies => 70, Mood.Bubbles => 80, Mood.Speed => 46, Mood.Confetti => 100, Mood.Pixels => 90, Mood.Dust => 110, _ => 0,
    };

    private void Fill()
    {
        double w = ActualWidth, h = ActualHeight;
        double part = _mood == Mood.Fog ? 1 : Math.Clamp(w * h / (1600.0 * 960), .4, 1.7);
        _grains = w < 1 || h < 1 ? [] : new Grain[(int)(Count(_mood) * part)];
        for (int i = 0; i < _grains.Length; i++) Born(ref _grains[i], w, h, true);
    }

    /// <summary>Nouveau grain ; <paramref name="anywhere"/> : n'importe où, sinon il entre par un bord.</summary>
    private void Born(ref Grain g, double w, double h, bool anywhere)
    {
        g.Depth = Between(.35, 1);
        g.Phase = Between(0, Math.Tau);
        g.Turn = Between(.6, 1.6);
        g.Look = _looks.Length == 0 ? 0 : _random.Next(_looks.Length);
        g.X = Between(-60, w + 60);
        double z = g.Depth, y = Between(0, h);
        switch (_mood)
        {
            case Mood.Embers: g.Vx = Between(-14, 34); g.Vy = -Between(45, 150) * z; g.Y = anywhere ? y : h + Between(0, 40); break;
            case Mood.Pixels: g.Vx = 0; g.Vy = -Between(24, 80) * z; g.Y = anywhere ? y : h + Between(0, 40); break;
            case Mood.Bubbles: g.Vx = 0; g.Vy = -Between(30, 95) * z; g.Y = anywhere ? y : h + Between(0, 60); break;
            case Mood.Rain: g.Vx = -90 * z; g.Vy = Between(1000, 1500) * z; g.Y = anywhere ? y : -Between(20, 160); g.X = Between(-60, w + 160); break;
            case Mood.Snow: g.Vx = Between(-46, -8); g.Vy = Between(26, 80) * z; g.Y = anywhere ? y : -20; g.X = Between(-60, w + 200); break;
            case Mood.Ash: g.Vx = Between(10, 56); g.Vy = Between(12, 46) * z; g.Y = anywhere ? y : -20; g.X = Between(-200, w + 60); break;
            case Mood.Confetti: g.Vx = Between(-16, 16); g.Vy = Between(36, 92) * z; g.Y = anywhere ? y : -20; break;
            case Mood.Speed: g.Vx = -Between(900, 2100) * z; g.Vy = 0; g.Y = Between(h * .18, h); if (!anywhere) g.X = w + Between(0, 500); break;
            case Mood.Stars: g.Vx = -Between(2, 8) * z; g.Vy = 0; g.Y = y; if (!anywhere) g.X = w + 10; break;
            case Mood.Fog: g.Vx = Between(-20, 20); g.Vx += Math.Sign(g.Vx) * 6; g.Vy = 0; g.Y = Between(h * .38, h * 1.02); break;
            case Mood.Fireflies: g.Vx = Between(-14, 14); g.Vy = Between(-10, 10); g.Y = Between(h * .12, h); break;
            default: g.Vx = Between(-9, 14); g.Vy = Between(-12, 6); g.Y = y; break;
        }
    }

    private void Move(ref Grain g, double step, double w, double h)
    {
        double sway = _mood switch { Mood.Rain or Mood.Speed or Mood.Fog or Mood.Stars or Mood.Pixels => 0, Mood.Fireflies => 26, Mood.Bubbles => 16, Mood.Confetti => 30, _ => 18 };
        g.X += (g.Vx + Math.Sin(_time * 1.3 * g.Turn + g.Phase) * sway) * step;
        g.Y += (g.Vy + (_mood == Mood.Fireflies ? Math.Cos(_time * .9 * g.Turn + g.Phase * 2) * 20 : 0)) * step;
        double side = _mood == Mood.Fog ? 520 : _mood == Mood.Speed ? 420 : 210;
        if (_mood is Mood.Fog or Mood.Fireflies or Mood.Dust or Mood.Snow or Mood.Ash)
        {
            // Sorti d'un côté, il revient de l'autre : la densité reste la même.
            if (g.X < -side) g.X += w + 2 * side;
            else if (g.X > w + side) g.X -= w + 2 * side;
            if (_mood is Mood.Fireflies or Mood.Dust) { if (g.Y < -30) g.Y += h + 60; else if (g.Y > h + 30) g.Y -= h + 60; }
            else if (_mood != Mood.Fog && g.Y > h + 30) Born(ref g, w, h, false);
        }
        else if (g.Y < -190 || g.Y > h + 90 || g.X < -side || g.X > w + side + 520) Born(ref g, w, h, false);
    }

    private void Draw(DrawingContext dc, ref Grain g, double w, double h)
    {
        double z = g.Depth, size, tall, alpha, up = Math.Clamp(g.Y / (h * .44), 0, 1), down = Math.Clamp((h - g.Y) / (h * .3), .25, 1);
        double wave = .5 + .5 * Math.Sin(_time * 5 * g.Turn + g.Phase);
        switch (_mood)
        {
            case Mood.Embers: size = tall = 30 * z; alpha = (.3 + .7 * wave) * Math.Min(1, z * 1.25) * up; break;
            case Mood.Ash: size = 11 * z; tall = size * (.55 + .45 * Math.Abs(Math.Sin(_time * g.Turn + g.Phase))); alpha = .8 * z * down; break;
            case Mood.Snow: size = tall = 11 * z; alpha = Math.Min(1, z * 1.2) * down; break;
            case Mood.Rain: size = 13 * z; tall = 110 * z; alpha = .85 * z * down; break;
            case Mood.Fog: size = 1300 * z; tall = 460 * z; alpha = .72 + .24 * Math.Sin(_time * .25 * g.Turn + g.Phase); break;
            case Mood.Stars: size = tall = 5 + 15 * z * z; alpha = (.35 + .65 * (.5 + .5 * Math.Sin(_time * 1.4 * g.Turn + g.Phase))) * z; break;
            case Mood.Fireflies: size = tall = 38 * z; alpha = Math.Pow(.5 + .5 * Math.Sin(_time * 1.5 * g.Turn + g.Phase), 1.4) * Math.Min(1, z * 1.3); break;
            case Mood.Bubbles: size = tall = 8 + 26 * z * z * g.Turn * .8; alpha = Math.Min(1, z * 1.15) * up; break;
            case Mood.Speed: size = 560 * z; tall = 5 * z; alpha = .9 * z * Math.Clamp((h * .68 - g.Y) / (h * .2), .12, 1); break;   // discret derrière les listes à lire
            case Mood.Confetti: size = 10 * z; tall = 15 * z * Math.Max(.12, Math.Abs(Math.Cos(_time * 2.4 * g.Turn + g.Phase))); alpha = Math.Min(1, z * 1.2) * down; break;
            case Mood.Pixels: size = tall = Math.Round(4 + 9 * z); alpha = (.35 + .65 * (Math.Floor(wave * 3) / 2)) * z * up; break;
            default: size = tall = 8 * z + 3; alpha = (.35 + .6 * (.5 + .5 * Math.Sin(_time * .8 * g.Turn + g.Phase))) * z; break;
        }
        int level = (int)Math.Round(Math.Clamp(alpha * _strength, 0, 1) * Steps);
        if (level == 0) return;
        double x = g.X, y = g.Y;
        if (_mood == Mood.Pixels) { x = Math.Round(x / 4) * 4; y = Math.Round(y / 4) * 4; }
        dc.DrawImage(_looks[g.Look % _looks.Length][level - 1], new Rect(x - size / 2, y - tall / 2, size, tall));
    }

    // ───────────── Aspects ─────────────
    /// <summary>Couleur vive tirée du jeu, ou <paramref name="usual"/> quand son image est terne.</summary>
    private static Color Vivid(Color tone, Color usual)
    {
        double max = Math.Max(tone.R, Math.Max(tone.G, tone.B)), min = Math.Min(tone.R, Math.Min(tone.G, tone.B));
        if (max < 30 || (max - min) / max < .3) return usual;
        double k = 255 / max;
        return Mix(Color.FromRgb((byte)(tone.R * k), (byte)(tone.G * k), (byte)(tone.B * k)), Colors.White, .12);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    private static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);

    internal static ImageSource[][] Looks(Mood mood, Color tone)
    {
        // Lueur : cœur clair, halo coloré.
        static ImageSource[] Glow(Color heart, Color halo, double core) => Levels(32, 32, (x, y) =>
        {
            double d = Math.Sqrt(x * x + y * y);
            if (d >= 1) return (halo, 0);
            double c = Math.Clamp(1 - d / core, 0, 1), a = Math.Pow(1 - d, 2.2) * .75 + c;
            return (Mix(halo, heart, Math.Min(1, c * 1.6)), Math.Min(1, a));
        });
        static ImageSource[] Dot(Color color, double soft) => Levels(24, 24, (x, y) => (color, Math.Clamp((1 - Math.Sqrt(x * x + y * y)) / soft, 0, 1)));
        static ImageSource[] Square(Color color) => Levels(4, 4, (_, _) => (color, 1));

        var warm = Vivid(tone, Rgb(0xFF6028));
        bool hot = warm.R >= warm.G && warm.G >= warm.B;   // rouge, orange, jaune : de vraies braises ; sinon des étincelles de la couleur du jeu
        switch (mood)
        {
            case Mood.Embers: return [Glow(Rgb(0xFFF0C8), hot ? Mix(Rgb(0xFF5A1E), warm, .35) : Mix(warm, Rgb(0xFF5A1E), .35), .28), Glow(Rgb(0xFFD070), Rgb(0xFF7A28), .2)];
            case Mood.Ash: return [Dot(Mix(Rgb(0xB9B4AC), tone, .15), .5), Dot(Rgb(0x7E7A75), .5), Dot(Rgb(0xD8D2C8), .6)];
            case Mood.Snow: return [Dot(Rgb(0xF2F7FF), .7), Dot(Rgb(0xD7E8FF), 1)];
            case Mood.Rain:
                var drop = Mix(Rgb(0xD7F0FF), Vivid(tone, Rgb(0xD7F0FF)), .12);
                // Trait penché : la goutte file vers la gauche en tombant.
                return [Levels(16, 96, (x, y) => (drop, Math.Clamp(1 - Math.Abs(x + y * .72) * 5.5, 0, 1) * Math.Pow((y + 1) / 2, 1.4)))];
            case Mood.Fog:
                var mist = Mix(Rgb(0xC9D3E2), Vivid(tone, Rgb(0xC9D3E2)), .28);
                return [Levels(128, 64, (x, y) => { double d = Math.Min(1, x * x + y * y), s = 1 - d; return (mist, s * s * .62); })];
            case Mood.Stars: return [Glow(Colors.White, Rgb(0xBFD8FF), .34), Glow(Colors.White, Mix(Rgb(0xBFD8FF), Vivid(tone, Rgb(0xBFD8FF)), .5), .3)];
            case Mood.Fireflies: return [Glow(Rgb(0xFBFFD0), Rgb(0xC8F05A), .2), Glow(Rgb(0xFFF6C8), Rgb(0xFFD860), .2)];
            case Mood.Bubbles:
                return [Levels(48, 48, (x, y) =>
                {
                    double d = Math.Sqrt(x * x + y * y), rim = Math.Clamp(1 - Math.Abs(d - .86) / .11, 0, 1), shine = Math.Clamp(1 - Math.Sqrt((x + .36) * (x + .36) + (y + .4) * (y + .4)) / .2, 0, 1);
                    return (Rgb(0xDDF6FF), d > .98 ? 0 : Math.Min(1, rim * .85 + shine * .9 + .07));
                })];
            case Mood.Speed:
                Color First() => Mix(Vivid(tone, Rgb(0xFFFFFF)), Colors.White, .45);
                static ImageSource[] Streak(Color c) => Levels(128, 6, (x, y) => (c, Math.Pow(Math.Clamp((1 - x) / 2, 0, 1), 1.6) * Math.Clamp((1 + x) * 9, 0, 1) * (1 - Math.Abs(y))));
                return [Streak(Colors.White), Streak(First())];
            case Mood.Confetti: return [Square(Vivid(tone, Rgb(0x7C5CFF))), Square(Rgb(0xFFFFFF)), Square(Rgb(0x22D3EE)), Square(Rgb(0xFBBF24)), Square(Mix(Vivid(tone, Rgb(0x34D399)), Colors.White, .4))];
            case Mood.Pixels: return [Square(Vivid(tone, Rgb(0x7C5CFF))), Square(Mix(Vivid(tone, Rgb(0x22D3EE)), Colors.White, .5))];
            case Mood.Dust: return [Dot(Mix(Rgb(0xFFF1D8), Vivid(tone, Rgb(0xFFF1D8)), .2), 1), Dot(Colors.White, 1)];
            default: return [];
        }
    }

    /// <summary>
    /// Petite image en dix opacités. Une opacité appliquée au dessin ferait passer chaque grain par une surface à part :
    /// ces copies coûtent quelques kilo-octets et rien à l'affichage.
    /// </summary>
    private static ImageSource[] Levels(int width, int height, Func<double, double, (Color Color, double Alpha)> pixel)
    {
        var levels = new ImageSource[Steps];
        var shape = new (Color Color, double Alpha)[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                shape[y * width + x] = pixel((x + .5) / width * 2 - 1, (y + .5) / height * 2 - 1);
        for (int level = 0; level < Steps; level++)
        {
            var px = new byte[width * height * 4];
            double k = (level + 1.0) / Steps;
            for (int i = 0; i < shape.Length; i++)
            {
                var (c, a) = shape[i];
                a = Math.Clamp(a * k, 0, 1);
                px[i * 4] = (byte)(c.B * a); px[i * 4 + 1] = (byte)(c.G * a); px[i * 4 + 2] = (byte)(c.R * a); px[i * 4 + 3] = (byte)(255 * a);
            }
            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, px, width * 4);
            image.Freeze();
            levels[level] = image;
        }
        return levels;
    }
}
