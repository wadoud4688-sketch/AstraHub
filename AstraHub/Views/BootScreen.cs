using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;

namespace AstraHub.Views;

/// <summary>
/// Ouverture d'AstraHub (quatre secondes) : l'énergie converge, l'éclair se trace et s'allume, puis on traverse le logo pour
/// arriver sur l'accueil. Dessinée par son propre fil : la page se prépare dessous sans la faire saccader. Un clic ou une
/// touche la passe.
/// </summary>
internal sealed class BootScreen : FrameworkElement
{
    /// <summary>La carte graphique dessine les fenêtres (pas le mode logiciel de secours).</summary>
    internal static bool Drawable => !App.Settings.SoftwareRendering && RenderOptions.ProcessRenderMode != System.Windows.Interop.RenderMode.SoftwareOnly && RenderCapability.Tier >> 16 >= 2;

    /// <summary>Instants des images dessinées, pour les bancs de mesure.</summary>
    internal static List<double>? Trace;
    private static readonly Brush Night = Frozen(new SolidColorBrush(Color.FromRgb(0x05, 0x06, 0x0A)));
    private readonly HostVisual _host = new();
    private readonly Show _show;
    private readonly bool _sound;
    private bool _revealed, _done;

    /// <summary>Le voile se lève : l'accueil arrive.</summary>
    public event Action? Revealing;
    /// <summary>Terminé ou passé : l'écran peut être retiré.</summary>
    public event Action? Done;

    public BootScreen(bool sound)
    {
        _sound = sound;
        Cursor = Cursors.Arrow;
        System.Windows.Automation.AutomationProperties.SetName(this, "Ouverture d'AstraHub, un clic pour passer");
        AddVisualChild(_host);
        var accent = Application.Current.TryFindResource("AccentGradient") as LinearGradientBrush;
        Color first = accent?.GradientStops.FirstOrDefault()?.Color ?? Color.FromRgb(0x7C, 0x5C, 0xFF), last = accent?.GradientStops.LastOrDefault()?.Color ?? Color.FromRgb(0x22, 0xD3, 0xEE);
        _show = new Show(_host, first, last, sound, () => Dispatcher.BeginInvoke(DispatcherPriority.Send, () => Reveal(.65)), () => Dispatcher.BeginInvoke(Finish));
        SizeChanged += (_, e) => _show.Size = e.NewSize;
        Loaded += (_, _) => _show.Start();
        Unloaded += (_, _) => Finish();
    }

    protected override int VisualChildrenCount => _done ? 0 : 1;
    protected override Visual GetVisualChild(int index) => _host;
    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Night, null, new Rect(RenderSize));

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Skip();
    }

    /// <summary>L'utilisateur est pressé : l'accueil tout de suite, et le son s'éteint.</summary>
    public void Skip()
    {
        if (_done || _revealed) return;
        if (_sound) UiSounds.EndStart();
        Reveal(.25);
    }

    private void Reveal(double seconds)
    {
        if (_revealed || _done) return;
        _revealed = true;
        IsHitTestVisible = false;
        Revealing?.Invoke();
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(seconds));
        Timeline.SetDesiredFrameRate(fade, Math.Max(60, PageTransition.AnimationRate(this)));
        fade.Completed += (_, _) => Finish();
        BeginAnimation(OpacityProperty, fade);
    }

    private void Finish()
    {
        if (_done) return;
        _done = true;
        if (!_revealed) { _revealed = true; Revealing?.Invoke(); }
        // D'abord détacher l'image d'ici, ensuite seulement fermer son fil : dans l'autre ordre, WPF libère deux fois la même ressource.
        _show.Rest();
        RemoveVisualChild(_host);
        _show.Stop();
        Done?.Invoke();
    }

    private static T Frozen<T>(T item) where T : Freezable { item.Freeze(); return item; }

    // ───────────── Le dessin ─────────────

    /// <summary>L'image de l'instant <c>t</c>, en secondes. Vit sur le fil du dessin ; les tests l'appellent directement.</summary>
    internal sealed class Picture
    {
        private const double W = 1600, H = 960, Cx = 800, Cy = 430;
        private readonly record struct Spark(double Angle, double Radius, double Speed, int Width, int Color, double Delay);
        private readonly Spark[] _sparks = new Spark[260];
        private readonly Pen[,,] _pens = new Pen[2, 4, 13];
        private readonly Color _first, _last, _middle;
        private readonly Brush _tile;
        private readonly Geometry _bolt;
        private readonly double _boltLength;
        private readonly ImageSource _halo;
        private readonly Geometry[] _letters;
        private readonly double[] _advance;

        public Picture(Color first, Color last)
        {
            (_first, _last) = (first, last);
            // Entre les deux couleurs du logo, en plus vif.
            double r = (first.R + last.R) / 2.0, g = (first.G + last.G) / 2.0, b = (first.B + last.B) / 2.0, top = Math.Max(r, Math.Max(g, b));
            byte Vivid(double v) => (byte)Math.Max(0, top - (top - v) * 1.27);
            _middle = Color.FromRgb(Vivid(r), Vivid(g), Vivid(b));
            var random = new Random();
            double R(double a, double b) => a + random.NextDouble() * (b - a);
            for (int i = 0; i < _sparks.Length; i++) _sparks[i] = new(R(0, Math.Tau), R(520, 1150), R(.7, 1.6), random.Next(4), i % 2, R(0, .25));
            for (int c = 0; c < 2; c++)
                for (int w = 0; w < 4; w++)
                    for (int a = 0; a < 13; a++) _pens[c, w, a] = Frozen(new Pen(Paint(c == 0 ? last : first, .15 + .75 * a / 12), 1.1 + w * .65));
            _tile = Frozen(new LinearGradientBrush(first, last, new Point(0, 0), new Point(1, 1)));
            // Éclair du logo d'AstraHub, sur un carré de 100 agrandi deux fois.
            var bolt = Geometry.Parse("M58,14 L27,56 L47,56 L41,86 L73,43 L53,43 Z").Clone();
            bolt.Transform = new MatrixTransform(2, 0, 0, 2, 0, 0);
            _bolt = Frozen(PathGeometry.CreateFromGeometry(bolt.GetFlattenedPathGeometry()));
            var points = new[] { new Point(58, 14), new Point(27, 56), new Point(47, 56), new Point(41, 86), new Point(73, 43), new Point(53, 43), new Point(58, 14) };
            for (int i = 1; i < points.Length; i++) _boltLength += 2 * (points[i] - points[i - 1]).Length;
            _halo = Halo(first);
            var face = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var letters = "AstraHub".Select(c => new FormattedText(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 64, Brushes.White, 1)).ToArray();
            _letters = letters.Select(l => Frozen(l.BuildGeometry(new Point()))).ToArray();
            _advance = letters.Select(l => l.WidthIncludingTrailingWhitespace).ToArray();
        }

        private static double Clamp(double x) => Math.Clamp(x, 0, 1);
        private static double Part(double t, double from, double to) => Clamp((t - from) / (to - from));
        private static double Out(double x) => 1 - Math.Pow(1 - x, 3);
        private static double InOut(double x) => x < .5 ? 4 * x * x * x : 1 - Math.Pow(-2 * x + 2, 3) / 2;
        private static Color Alpha(Color c, double a) => Color.FromArgb((byte)(Clamp(a) * 255), c.R, c.G, c.B);
        private static Brush Paint(Color c, double a) => Frozen(new SolidColorBrush(Alpha(c, a)));

        /// <summary>Lueur floue derrière la tuile, calculée une fois.</summary>
        private static ImageSource Halo(Color color)
        {
            const int n = 160;
            var px = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    // Distance au bord d'un carré arrondi qui occupe la moitié de l'image.
                    double dx = Math.Max(0, Math.Abs(x + .5 - n / 2.0) - n * .17), dy = Math.Max(0, Math.Abs(y + .5 - n / 2.0) - n * .17);
                    double far = Math.Max(0, Math.Sqrt(dx * dx + dy * dy) - n * .06) / (n * .27), a = Math.Pow(Math.Max(0, 1 - far), 2.2) * .46;
                    int i = (y * n + x) * 4;
                    (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(color.B * a), (byte)(color.G * a), (byte)(color.R * a), (byte)(255 * a));
                }
            return Frozen(BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4));
        }

        public void Draw(DrawingContext dc, double t, Size area)
        {
            // Même cadrage que la maquette : 1600 × 960 agrandi pour tenir, centré.
            double k = Math.Min(area.Width / W, area.Height / H);
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, (area.Width - W * k) / 2, (area.Height - H * k) / 2));
            Sparks(dc, t);
            Light(dc, t);
            Logo(dc, t);
            Name(dc, t);
            dc.Pop();
            if (t >= 1.48 && .75 * Math.Exp(-(t - 1.48) * 7) is > .004 and double flash) dc.DrawRectangle(Paint(Color.FromRgb(0xDF, 0xF8, 0xFF), flash), null, new Rect(area));
        }

        private void Sparks(DrawingContext dc, double t)
        {
            if (t >= 1.45) return;
            foreach (var p in _sparks)
            {
                double k = Part(t, p.Delay, 1.45);
                if (k is <= 0 or >= 1) continue;
                double e = k * k * k, r = p.Radius * (1 - e) + 4, a = p.Angle + e * 2.6 * p.Speed;
                double far = r + 26 * p.Speed * (.3 + k * 2.2), before = a - .05 * (1 + k * 3);
                dc.DrawLine(_pens[p.Color, p.Width, (int)(k * 12)], new Point(Cx + Math.Cos(a) * r, Cy + Math.Sin(a) * r * .8), new Point(Cx + Math.Cos(before) * far, Cy + Math.Sin(before) * far * .8));
            }
        }

        private void Light(DrawingContext dc, double t)
        {
            double glow = Part(t, .5, 1.5) * (1 - Part(t, 3.3, 4)) * (1 + .35 * (1 - Part(t, 1.5, 2.3)) * (t > 1.5 ? 1 : 0));
            if (glow > 0)
            {
                var brush = new RadialGradientBrush { GradientStops = { new(Alpha(_first, .5 * glow), 0), new(Alpha(_middle, .16 * glow), .45), new(Alpha(_last, 0), 1) } };
                dc.DrawEllipse(Frozen(brush), null, new Point(Cx, Cy), 520, 520);
            }
            foreach (var (start, color, width) in new[] { (1.5, Color.FromRgb(190, 240, 255), 7.0), (1.62, _first, 14.0) })
            {
                double k = Part(t, start, start + 1.25);
                if (k is <= 0 or >= 1) continue;
                double r = 120 + Out(k) * 900;
                dc.DrawEllipse(null, Frozen(new Pen(Paint(color, (1 - k) * .8), width * (1 - k) + 1)), new Point(Cx, Cy), r, r);
            }
            double s = Part(t, 1.5, 2.4);
            if (s is > 0 and < 1)
            {
                double wide = 900 * Out(s), tall = 7 * (1 - s) + 1;
                var line = new LinearGradientBrush { EndPoint = new Point(1, 0), GradientStops = { new(Alpha(_last, 0), 0), new(Alpha(Color.FromRgb(230, 250, 255), 1 - s), .5), new(Alpha(_first, 0), 1) } };
                dc.DrawRectangle(Frozen(line), null, new Rect(Cx - wide, Cy - tall / 2, 2 * wide, tall));
            }
        }

        private void Logo(DrawingContext dc, double t)
        {
            double seen = 1 - Part(t, 3.75, 4.15), lit = Part(t, 1.46, 1.56);
            if (seen <= 0 || t < .75) return;
            double zoom = 1 + InOut(Part(t, 3.35, 4.25)) * 13, spring = t < 1.5 ? .86 : 1 + .16 * Math.Exp(-(t - 1.5) * 5) * Math.Cos((t - 1.5) * 13), scale = zoom * spring;
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, Cx - 100 * scale, Cy - 100 * scale));
            if (seen < 1) dc.PushOpacity(seen);
            if (lit > 0)
            {
                double reach = 95 + 45 * (1 - Part(t, 1.5, 2.3));
                if (lit < 1) dc.PushOpacity(lit);
                dc.DrawImage(_halo, new Rect(-reach, -reach, 200 + 2 * reach, 200 + 2 * reach));
                dc.DrawRoundedRectangle(_tile, null, new Rect(0, 0, 200, 200), 52, 52);
                if (lit < 1) dc.Pop();
            }
            double drawn = InOut(Part(t, .75, 1.5)), stroke = 1 - Part(t, 1.7, 2.1);
            if (stroke > 0 && drawn > 0)
                // Trait clair entouré de sa lueur : trois traits de plus en plus larges, sans effet de flou à recalculer.
                foreach (var (width, color, strength) in new[] { (30.0, _first, .10), (18.0, _first, .16), (10.0, _last, .30), (3.2, Color.FromRgb(0xBF, 0xF3, 0xFF), 1.0) })
                {
                    var pen = new Pen(Paint(color, strength * stroke), width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    if (drawn < 1) { pen.DashStyle = new DashStyle([_boltLength * drawn / width, _boltLength * 2 / width], 0); pen.DashCap = PenLineCap.Flat; }
                    dc.DrawGeometry(null, Frozen(pen), _bolt);
                }
            if (lit > 0) dc.DrawGeometry(Paint(Colors.White, lit), null, _bolt);
            if (seen < 1) dc.Pop();
            dc.Pop();
        }

        private void Name(DrawingContext dc, double t)
        {
            double n = Part(t, 1.85, 2.7), seen = Out(n) * (1 - Part(t, 3.25, 3.55));
            if (seen <= 0) return;
            double space = 34 * (1 - Out(n)) + 3, width = _advance.Sum() + space * (_advance.Length - 1), x = Cx - width / 2, y = 590 + (1 - Out(n)) * 22;
            var brush = Paint(Color.FromRgb(0xE9, 0xEC, 0xF5), seen);
            for (int i = 0; i < _letters.Length; i++)
            {
                dc.PushTransform(new TranslateTransform(x, y));
                dc.DrawGeometry(brush, null, _letters[i]);
                dc.Pop();
                x += _advance[i] + space;
            }
        }
    }

    /// <summary>Fil du dessin : il ne partage que sa taille et son arrêt avec le reste.</summary>
    private sealed class Show(HostVisual host, Color first, Color last, bool sound, Action reveal, Action finish)
    {
        private Dispatcher? _dispatcher;
        private volatile bool _stop, _rest;
        private long _size;

        public Size Size
        {
            set => Interlocked.Exchange(ref _size, (long)(value.Width * 8) << 32 | (uint)(value.Height * 8));
            private get { long s = Interlocked.Read(ref _size); return new((s >> 32) / 8.0, (uint)s / 8.0); }
        }

        public void Start()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "Ouverture d'AstraHub", Priority = ThreadPriority.AboveNormal };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        /// <summary>Ne dessine plus rien.</summary>
        public void Rest() => _rest = true;

        /// <summary>Ferme le fil. L'image doit déjà être détachée de la fenêtre.</summary>
        public void Stop()
        {
            _rest = _stop = true;
            _dispatcher?.BeginInvokeShutdown(DispatcherPriority.Normal);
        }

        private void Run()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            if (_stop) return;
            var target = new VisualTarget(host);
            try
            {
                var visual = new DrawingVisual();
                target.RootVisual = visual;
                var picture = new Picture(first, last);
                // Le son et l'image partent ensemble ; sans sortie audio prête en une demi-seconde, l'image n'attend plus.
                if (sound) UiSounds.PlayStart(TimeSpan.FromMilliseconds(600));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                bool revealed = false;
                EventHandler? draw = null;
                draw = (_, _) =>
                {
                    double t = clock.Elapsed.TotalSeconds;
                    if (_rest || t > 4.3) { CompositionTarget.Rendering -= draw; return; }
                    try
                    {
                        Trace?.Add(t);
                        if (!revealed && t >= 3.6) { revealed = true; reveal(); }
                        using var dc = visual.RenderOpen();
                        picture.Draw(dc, t, Size);
                    }
                    catch (Exception e)
                    {
                        CompositionTarget.Rendering -= draw;
                        Log.Error("Animation d'ouverture", e);
                        finish();
                    }
                };
                CompositionTarget.Rendering += draw;
            }
            catch (Exception e)
            {
                Log.Error("Animation d'ouverture", e);
                finish();
            }
            if (!_stop) Dispatcher.Run();
            target.Dispose();
        }
    }
}
