using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Affichage habituel du mode canapé (« Reprendre », « Jeux PC », consoles sans menu à elles) : la grande image du jeu sur tout l'écran,
/// son logo, le chapitre et le temps de jeu, un grand bouton de verre, et une rangée de jaquettes où la choisie est toujours à gauche.
/// Places et tailles relevées sur la maquette, ramenées à 1920 × 1080.
/// </summary>
public partial class CouchWindow
{
    private const double ReelLeft = 49, ReelWidth = 241, ReelHeight = 338, ReelGap = 16.4, ReelBottom = 964, ReelRaise = 1.14, ReelRound = 12;
    /// <summary>La jaquette choisie grossit vers la droite : les suivantes s'écartent d'autant.</summary>
    private const double ReelPush = 35;
    /// <summary>Elle monte plus qu'elle ne descend.</summary>
    private const double ReelStand = .76;
    /// <summary>Le jeu d'avant reste entier à gauche du jeu choisi, facile à attraper à la souris ; en fin de rangée, elle s'arrête au bord droit.</summary>
    private double ReelTarget()
    {
        PlaceReel();
        if (_reelAt.Length == 0) return 0;
        double end = _reelAt[^1] + _reelBox[^1].Width * ReelRaise;
        return Math.Max(Math.Min(0, 1920 - ReelLeft - end), ReelLeft - _reelAt[Math.Max(0, _index - 1)]);
    }

    /// <summary>Taille et bord gauche de chaque jaquette du rayon.</summary>
    private Size[] _reelBox = [];
    private double[] _reelAt = [];
    private List<Item>? _reelOf;

    /// <summary>Range les jaquettes : une boîte de Switch est plus étroite qu'une boîte de PS2, l'écart entre elles reste le même.</summary>
    private void PlaceReel()
    {
        var items = _shelves[_shelf].Items;
        if (ReferenceEquals(_reelOf, items) && _reelAt.Length == items.Count) return;
        _reelBox = items.Select(ReelBox).ToArray();
        _reelAt = ReelPlaces(_reelBox.Select(b => b.Width).ToArray());
        _reelOf = items;
    }

    internal static double[] ReelPlaces(double[] widths)
    {
        var at = new double[widths.Length];
        double x = ReelLeft;
        for (int i = 0; i < at.Length; i++) { at[i] = x; x += widths[i] + ReelGap; }
        return at;
    }

    /// <summary>
    /// Boîtes presque aux proportions de la rangée (PC, PS2…) et icônes : toutes de la même taille. Les autres (Switch, CD, image choisie
    /// par l'utilisateur) gardent leurs proportions.
    /// </summary>
    private static Size ReelBox(Item item)
    {
        double aspect = item.Emu is { } emu ? emu.Cover is { Height: > 0 } c ? c.Width / c.Height : 0
            : item.Game is { CustomCover: true, CoverIsIcon: false } g && SharpArt.SizeOf(g.CoverPath) is { Height: > 0 } s ? (double)s.Width / s.Height : 0;
        return ReelBox(aspect);
    }

    internal static Size ReelBox(double aspect)
    {
        if (aspect is <= 0 or > .62 and < .76) return new Size(ReelWidth, ReelHeight);
        aspect = Math.Clamp(aspect, .5, 1.4);
        double height = Math.Min(ReelHeight, ReelWidth / aspect);
        return new Size(Math.Min(ReelWidth, height * aspect), height);
    }

    private const double BoxTall = 530, BoxSmall = 396;

    /// <summary>Le rayon n'a pas le menu de sa console : affichage habituel.</summary>
    private bool Wide => _theme == null;

    /// <summary>Sens du dernier geste : ce qui arrive vient de ce côté.</summary>
    private int _way = 1;

    private static readonly IEasingFunction Settle = Frozen(new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 });
    private static readonly IEasingFunction Spring = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .32 });
    private static T Frozen<T>(T thing) where T : Freezable { thing.Freeze(); return thing; }

    private DoubleAnimation To(double value, int ms, IEasingFunction? ease = null, int wait = 0) =>
        F(new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease ?? Settle, BeginTime = TimeSpan.FromMilliseconds(wait) });
    /// <summary>De <paramref name="from"/> à <paramref name="to"/> ; pendant l'attente, la valeur de départ est déjà tenue.</summary>
    private DoubleAnimationBase From(double from, double to, int ms, IEasingFunction? ease = null, int wait = 0)
    {
        if (wait <= 0)
        {
            var a = To(to, ms, ease);
            a.From = from;
            return a;
        }
        var held = new DoubleAnimationUsingKeyFrames();
        held.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        held.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(wait))));
        held.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(wait + ms)), ease ?? Settle));
        return F(held);
    }

    // ───────────── La rangée et sa fenêtre ─────────────

    private bool _deckOn = true;
    private int _deckTurn;

    /// <summary>
    /// Montre la rangée de l'affichage habituel, ou la retire (menu d'une console, vue en grand, trophées). Elle est dessinée avant
    /// d'être montrée. Tant que le fond d'une console s'efface derrière, elle n'a pas de fond à elle.
    /// </summary>
    private void ShowDeck()
    {
        bool on = Wide && !_sheet && _page == null;
        if (on == _deckOn) return;
        _deckOn = on;
        int turn = ++_deckTurn;
        Breathe(on);
        if (!on)
        {
            if (_screen != null) _screen.DeckOn = false;
            Deck.Visibility = Visibility.Hidden;
            return;
        }
        Deck.Visibility = Visibility.Visible;
        if (_screen == null) return;
        BareDeck(300);
        int frames = 0;
        void Drawn(object? s, EventArgs e)
        {
            if (++frames < 3) return;
            CompositionTarget.Rendering -= Drawn;
            if (turn == _deckTurn && _screen != null) _screen.DeckOn = true;
        }
        CompositionTarget.Rendering += Drawn;
    }

    private int _bareTurn;

    /// <summary>Pendant un court instant, la rangée laisse voir les fenêtres de derrière au lieu de son propre fond, le même.</summary>
    private async void BareDeck(int ms)
    {
        if (_screen == null) return;
        int turn = ++_bareTurn;
        BackDeck.Visibility = Visibility.Hidden;
        await Task.Delay(ms);
        if (turn == _bareTurn) BackDeck.Visibility = Visibility.Visible;
    }

    /// <summary>Une jaquette de la rangée : elle grossit, s'écarte et glisse sans être redessinée ; sa lumière, à part, s'allume en douceur.</summary>
    private sealed class ReelCover : Grid
    {
        /// <summary>L'image de la jaquette ; null pour une simple icône.</summary>
        public ImageBrush? Art;
        /// <summary>Le fichier montré : une version plus fine peut arriver ensuite.</summary>
        public string File = "";
        public readonly ScaleTransform Zoom = new(1, 1);
        public readonly TranslateTransform Push = new(), Slide = new();
        public double PushTo;
        public bool On;
        /// <summary>Son verre allumé et ses éclats, posés la première fois qu'elle est choisie ou survolée.</summary>
        public Image? Glass, Sparks;
        /// <summary>Survol : son bord allumé, montré seulement près de la souris.</summary>
        public System.Windows.Shapes.Rectangle? Edge;
        public readonly TranslateTransform Near = new();
        public bool Hovered;
    }

    /// <summary>Jaquettes construites avant et après le jeu choisi.</summary>
    private const int ReelBefore = 8, ReelAfter = 9;

    private void ShowReel(bool all)
    {
        var items = _shelves[_shelf].Items;
        PlaceReel();
        if (_raised is not ReelCover { On: true } last || !Equals(last.Tag, items[_index].Key)) StopSweep();
        int from = Math.Max(0, _index - ReelBefore), to = Math.Min(items.Count - 1, _index + ReelAfter);
        foreach (int i in _visuals.Keys.Where(i => i < from || i > to).ToList()) { Reel.Children.Remove(_visuals[i]); _visuals.Remove(i); }
        for (int i = from; i <= to; i++)
        {
            bool made = !_visuals.TryGetValue(i, out var visual);
            if (made)
            {
                _visuals[i] = visual = MakeReelCover(items[i], i);
                Reel.Children.Add(visual);
            }
            var cover = (ReelCover)visual!;
            bool on = i == _index;
            double push = i > _index ? ReelPush : 0;
            if (made)
            {
                cover.PushTo = push;
                cover.Push.X = push;
            }
            else if (all || cover.PushTo != push)
            {
                cover.PushTo = push;
                cover.Push.BeginAnimation(TranslateTransform.XProperty, To(push, 420));
            }
            if (!all && !made && cover.On == on) continue;   // déjà dans cet état
            if (made && !on && !all) continue;
            cover.On = on;
            Panel.SetZIndex(cover, on ? 2 : 1);
            var raise = To(on ? ReelRaise : 1, on ? 460 : 300, on ? Spring : Settle);
            cover.Zoom.BeginAnimation(ScaleTransform.ScaleXProperty, raise);
            cover.Zoom.BeginAnimation(ScaleTransform.ScaleYProperty, raise);
            cover.BeginAnimation(OpacityProperty, To(on ? 1 : Dim, 240));
            Light(cover, on);
        }
        _raised = _visuals.GetValueOrDefault(_index);
        Count.Text = $"{_index + 1:00} / {items.Count:00}";
    }

    /// <summary>
    /// Allume une jaquette ou l'éteint : le trait et la lueur d'abord, puis les deux éclats, quand la lumière qui court autour d'elle
    /// les atteint. Ensuite ils respirent doucement.
    /// </summary>
    private void Light(ReelCover cover, bool on)
    {
        if (!on)
        {
            cover.Glass?.BeginAnimation(OpacityProperty, To(cover.Hovered ? HoverGlass : 0, 170));
            cover.Sparks?.BeginAnimation(OpacityProperty, To(0, 120));
            return;
        }
        Glaze(cover);
        int turn = ++_breath;
        cover.Glass!.BeginAnimation(OpacityProperty, To(1, 300, wait: _passing ? 0 : 50));
        if (_passing) { cover.Sparks!.BeginAnimation(OpacityProperty, To(.8, 200)); return; }
        var spark = F(new DoubleAnimationUsingKeyFrames());
        foreach (var (ms, value) in new[] { (420, 0.0), (900, 1.0), (1500, .86) }) spark.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), Glide));
        spark.Completed += (_, _) =>
        {
            if (turn != _breath || !cover.On || _raised != cover) return;
            var breath = new DoubleAnimation(.86, 1, TimeSpan.FromSeconds(2.4)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Glide };
            Timeline.SetDesiredFrameRate(breath, 60);   // si lent qu'une cadence plus haute ne se verrait pas
            cover.Sparks!.BeginAnimation(OpacityProperty, breath);
        };
        cover.Sparks!.BeginAnimation(OpacityProperty, spark);
    }

    private int _breath;

    /// <summary>Les éclats de la jaquette choisie respirent sans fin : à l'arrêt quand on ne la voit pas, sinon ils feraient redessiner l'écran pour rien.</summary>
    private void Breathe(bool on)
    {
        if (_raised is not ReelCover { On: true, Sparks: { } sparks } cover) return;
        if (on) { Light(cover, true); return; }
        _breath++;
        Hold(sparks, .86);
    }

    /// <summary>Une partie a pris l'écran : plus rien ne bouge derrière elle.</summary>
    private void Rest()
    {
        _resting = true;
        Breathe(false);
        SpinnerTurn.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    private bool _resting;

    /// <summary>De retour devant.</summary>
    private void WakeUp()
    {
        if (!_resting) return;
        _resting = false;
        StoryReader.Refresh();   // l'histoire a pu avancer pendant la partie
        if (Wide && _deckOn && !_launching) Breathe(true);
    }

    /// <summary>Pose le verre d'une jaquette, encore éteint.</summary>
    private static void Glaze(ReelCover cover)
    {
        if (cover.Glass != null) return;
        double w = cover.Width * ReelRaise, h = cover.Height * ReelRaise, r = ReelRound * ReelRaise;
        Image Layer(ImageSource source) => new() { Source = source, Stretch = Stretch.Fill, Margin = new Thickness(-GlassLight.Around / ReelRaise), Opacity = 0, IsHitTestVisible = false };
        cover.Children.Add(cover.Glass = Layer(GlassLight.Card(w, h, r)));
        cover.Children.Add(cover.Sparks = Layer(GlassLight.CardSparks(w, h, r)));
    }

    // ───────────── Survol à la souris ─────────────

    private const double HoverGlass = .55, HoverRaise = 1.035;
    private ReelCover? _hovered;
    private Point _hoverFrom = new(double.NaN, 0);

    /// <summary>
    /// La souris bouge sur une jaquette : son verre s'allume, et la lumière suit la souris le long du bord, arrondis compris. Une
    /// jaquette qui glisse sous une souris immobile ne s'allume pas.
    /// </summary>
    private void HoverCover(ReelCover cover, MouseEventArgs e)
    {
        var at = PointToScreen(e.GetPosition(this));
        if (at == _hoverFrom) return;
        bool known = !double.IsNaN(_hoverFrom.X);
        _hoverFrom = at;
        if (known) HoverAt(cover, e.GetPosition(cover));   // premier évènement : la souris était peut-être déjà là
    }

    private void HoverAt(ReelCover cover, Point near)
    {
        if (_hovered != cover)
        {
            LeaveCover();
            _hovered = cover;
            cover.Hovered = true;
            Glaze(cover);
            if (cover.Edge == null)
            {
                double m = GlassLight.Around / ReelRaise, w = cover.Width + 2 * m, h = cover.Height + 2 * m, reach = 150;
                // Le masque glisse avec la souris sans être recréé.
                var spot = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, RadiusX = reach, RadiusY = reach, Center = new Point(m, m), GradientOrigin = new Point(m, m), GradientStops = RunGlow, Transform = cover.Near };
                cover.Edge = new System.Windows.Shapes.Rectangle
                {
                    Width = w, Height = h, Margin = new Thickness(-m), Opacity = 0, IsHitTestVisible = false, OpacityMask = spot,
                    Fill = new ImageBrush(GlassLight.CardEdge(cover.Width * ReelRaise, cover.Height * ReelRaise, ReelRound * ReelRaise)) { Stretch = Stretch.Fill },
                };
                cover.Children.Add(cover.Edge);
            }
            (cover.Near.X, cover.Near.Y) = (near.X, near.Y);
            foreach (var axis in new[] { TranslateTransform.XProperty, TranslateTransform.YProperty }) cover.Near.BeginAnimation(axis, null);
            cover.Edge.BeginAnimation(OpacityProperty, To(1, 200));
            if (!cover.On)
            {
                Panel.SetZIndex(cover, 1);
                cover.Glass!.BeginAnimation(OpacityProperty, To(HoverGlass, 200));
                cover.BeginAnimation(OpacityProperty, To(1, 200));
                foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) cover.Zoom.BeginAnimation(p, To(HoverRaise, 320, Spring));
            }
            return;
        }
        // Un léger retard : la lumière glisse, elle ne saute pas.
        cover.Near.BeginAnimation(TranslateTransform.XProperty, To(near.X, 160));
        cover.Near.BeginAnimation(TranslateTransform.YProperty, To(near.Y, 160));
    }

    private void LeaveCover()
    {
        if (_hovered is not { } cover) return;
        _hovered = null;
        cover.Hovered = false;
        cover.Edge?.BeginAnimation(OpacityProperty, To(0, 260));
        if (cover.On) return;
        cover.Glass?.BeginAnimation(OpacityProperty, To(0, 260));
        cover.BeginAnimation(OpacityProperty, To(Dim, 240));
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) cover.Zoom.BeginAnimation(p, To(1, 280));
    }

    private ReelCover MakeReelCover(Item item, int index)
    {
        // Déjà lue d'avance à sa taille : rien à décoder ici.
        var (width, height) = (_reelBox[index].Width, _reelBox[index].Height);
        var wanted = ReelArtKey(item, width);
        _reelArt.TryGetValue(wanted.Key, out var ready);
        ImageSource? source = ready ?? item.Emu?.Cover ?? (ImageSource?)((System.Windows.Data.IValueConverter)Application.Current.FindResource("Cover")).Convert(item.Game?.CoverPath ?? "", typeof(ImageSource), null!, null!);
        bool icon = item.Game?.CoverIsIcon == true || source == null;
        var cover = new ReelCover { Width = width, Height = height, Opacity = Dim, Cursor = Cursors.Hand };
        cover.RenderTransform = new TransformGroup { Children = { cover.Zoom, cover.Push, cover.Slide } };
        cover.RenderTransformOrigin = new Point(0, ReelStand);   // le bord gauche ne bouge pas
        var picture = new Border { CornerRadius = new CornerRadius(ReelRound) };
        if (icon)
        {
            picture.Background = ReelBlank;
            var name = new TextBlock { Text = item.Name, FontSize = 21, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.WordEllipsis, MaxHeight = 116, Margin = new Thickness(18, 22, 18, 0) };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            if (source != null)
            {
                var image = new Image { Source = source, Width = 116, Height = 116 };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                words.Children.Add(image);
            }
            words.Children.Add(name);
            picture.Child = words;
        }
        else picture.Background = cover.Art = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
        // Image et tranche de verre gardées ensemble en une texture.
        var card = new Grid { Children = { picture, new Image { Source = GlassLight.Bevel(width, height, ReelRound), Stretch = Stretch.Fill, Margin = new Thickness(-GlassLight.Around), IsHitTestVisible = false } } };
        Still(card, ReelRaise);
        cover.Children.Add(card);
        cover.Tag = item.Key;
        cover.MouseMove += (_, e) => HoverCover(cover, e);
        cover.MouseLeave += (_, _) => { if (_hovered == cover) LeaveCover(); };
        cover.MouseLeftButtonDown += (_, e) =>
        {
            if (index == _index) { if (e.ClickCount >= 2) Play(); return; }
            _way = Math.Sign(index - _index);
            UiSounds.Play(_way < 0 ? UiSounds.Kind.Left : UiSounds.Kind.Move);
            GoTo(_shelf, index, false);
        };
        cover.File = ready != null ? wanted.Path : item.Game?.CoverPath ?? "";
        if (ready == null) _ = SharpenCover(item, cover);
        Canvas.SetLeft(cover, _reelAt[index]);
        Canvas.SetTop(cover, ReelBottom - height);
        return cover;
    }

    private static readonly Brush ReelBlank = Frozen(new LinearGradientBrush(Color.FromRgb(0x2B, 0x2E, 0x36), Color.FromRgb(0x14, 0x16, 0x1B), 90));

    /// <summary>Nouveau rayon : ses jaquettes arrivent une à une, du côté où l'on va.</summary>
    private void EnterReel()
    {
        foreach (var (i, visual) in _visuals)
        {
            if (visual is not ReelCover cover) continue;
            int wait = Math.Clamp(i - _index, 0, 8) * 34;
            cover.Slide.BeginAnimation(TranslateTransform.XProperty, From(150 * _way, 0, 560, null, wait));
            cover.BeginAnimation(OpacityProperty, From(0, i == _index ? 1 : Dim, 300, null, wait));
        }
    }

    /// <summary>
    /// Arrêté sur une jaquette : deux lumières partent de son coin bas droit et courent le long du bord, l'une par le bas, l'autre par
    /// la droite et le haut, jusqu'à la place des deux éclats ; un reflet traverse le verre.
    /// </summary>
    private void Sweep()
    {
        if (!Wide || _raised is not ReelCover cover) return;
        double w = cover.Width * ReelRaise, h = cover.Height * ReelRaise, r = ReelRound * ReelRaise, top = ReelBottom - cover.Height * (1 - ReelStand) - h * ReelStand;
        (Gleam.Width, Gleam.Height) = (w, h);
        double left = ReelTarget() + _reelAt[_index];
        Canvas.SetLeft(Gleam, left);
        Canvas.SetTop(Gleam, top);
        Gleam.Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
        GleamShift.BeginAnimation(TranslateTransform.XProperty, From(-400, w - 40, 980, Glide, 60));
        var show = F(new DoubleAnimationUsingKeyFrames());
        foreach (var (ms, value) in new[] { (0, 1.0), (900, 1.0), (1040, 0.0) }) show.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        Gleam.BeginAnimation(OpacityProperty, show);

        const double m = GlassLight.Around;
        var edge = GlassLight.CardEdge(w, h, r);
        Point P(double x, double y) => new(x + m, y + m);
        Run(RunLow, new PathFigure(P(w, h * .8), [new LineSegment(P(w, h - r), false), new ArcSegment(P(w - r, h), new Size(r, r), 0, false, SweepDirection.Clockwise, false), new LineSegment(P(GlassLight.CardBottom, h), false)], false), 620);
        Run(RunHigh, new PathFigure(P(w, h * .8), [new LineSegment(P(w, r), false), new ArcSegment(P(w - r, 0), new Size(r, r), 0, false, SweepDirection.Counterclockwise, false), new LineSegment(P(GlassLight.CardTop + 6, 0), false)], false), 860);

        void Run(System.Windows.Shapes.Rectangle light, PathFigure way, int ms)
        {
            (light.Width, light.Height) = (w + 2 * m, h + 2 * m);
            Canvas.SetLeft(light, left - m);
            Canvas.SetTop(light, top - m);
            light.Fill = new ImageBrush(edge) { Stretch = Stretch.Fill };
            var path = new PathGeometry([way]);
            path.Freeze();
            var spot = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, RadiusX = 92, RadiusY = 92, GradientStops = RunGlow };
            var travel = F(new PointAnimationUsingPath { PathGeometry = path, Duration = TimeSpan.FromMilliseconds(ms), AccelerationRatio = .35, DecelerationRatio = .5 });
            spot.BeginAnimation(RadialGradientBrush.CenterProperty, travel);
            spot.BeginAnimation(RadialGradientBrush.GradientOriginProperty, travel);
            light.OpacityMask = spot;
            var live = F(new DoubleAnimationUsingKeyFrames());
            foreach (var (at, value) in new[] { (0, 0.0), (110, 1.0), (ms - 60, 1.0), (ms + 320, 0.0) }) live.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(at))));
            int turn = ++_runTurn;
            live.Completed += (_, _) => { if (turn >= _runTurn - 1) (light.Fill, light.OpacityMask) = (null, null); };
            light.BeginAnimation(OpacityProperty, live);
        }
    }

    /// <summary>On quitte la jaquette : ses lumières en mouvement s'éteignent avec elle.</summary>
    private void StopSweep()
    {
        _runTurn += 2;
        foreach (var light in new UIElement[] { Gleam, RunLow, RunHigh }) Hold(light, 0);
        (RunLow.Fill, RunLow.OpacityMask, RunHigh.Fill, RunHigh.OpacityMask) = (null, null, null, null);
    }

    private int _runTurn;
    private static readonly GradientStopCollection RunGlow = Frozen(new GradientStopCollection { new(Colors.White, 0), new(Color.FromArgb(0xB0, 255, 255, 255), .35), new(Color.FromArgb(0x30, 255, 255, 255), .7), new(Color.FromArgb(0, 255, 255, 255), 1) });

    private static readonly IEasingFunction Glide = Frozen(new SineEase { EasingMode = EasingMode.EaseInOut });

    /// <summary>Bout de la rangée : elle rebondit.</summary>
    private void Rebound(int way)
    {
        long now = Environment.TickCount64;
        if (now - _lastBump < 340) return;
        _lastBump = now;
        UiSounds.Play(UiSounds.Kind.Limit);
        double at = TargetShift();
        var keys = F(new DoubleAnimationUsingKeyFrames());
        foreach (var (ms, x) in new[] { (80, -30.0 * way), (210, 9.0 * way), (330, 0.0) })
            keys.KeyFrames.Add(new EasingDoubleKeyFrame(at + x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        ReelShift.BeginAnimation(TranslateTransform.XProperty, keys);
    }

    // ───────────── Le jeu choisi ─────────────

    /// <summary>Logo d'un jeu, bords vides retirés ; sombre, il lui faut une lueur claire pour se détacher.</summary>
    private sealed record LeadMark(BitmapSource Image, bool Dark);
    private readonly RecentCache<LeadMark?> _marks = new(30);

    private async void ShowLead(Item item, int token)
    {
        var copy = item.Emu?.PlayCopy();
        LeadPlay.Content = item.Game?.IsRunning == true ? "En cours" : item.Last == default ? "Jouer" : "Reprendre";
        LeadPlay.IsEnabled = item.Game != null || copy != null;
        LeadMeta.Text = LeadLine(item);
        FollowStory(item.Game);
        ShowStory(item.Game?.Story);
        _details.Clear();
        if (item.Last != default) _details.Add(Capital(EmuGame.Ago(item.Last)));
        if (item.Game is { } pc && GameProfiles.Allowed(pc) && pc.Settings.Profile != LaunchProfile.None) _details.Add("Profil " + GameProfiles.Name(pc.Settings.Profile));
        if (copy != null) _details.Add("Avec " + copy.Emulator.Name);
        bool passing = _passing;
        if (!_marks.TryGetValue(item.Key, out var mark))
        {
            // Pendant un défilement rapide, le nom d'abord ; à l'arrêt, le logo arrive en quelques millisecondes et rien ne clignote.
            if (passing) SetLead(item, null); else Hold(LeadName, 0);
            mark = await MarkOf(item);
            if (token != _shown || Instance != this) return;
        }
        SetLead(item, mark);
        var parts = new FrameworkElement[] { LeadName, LeadMeta, LeadStory };
        for (int i = 0; i < parts.Length; i++)
        {
            var shift = (TranslateTransform)parts[i].RenderTransform;
            if (passing) { Hold(parts[i], 1); shift.BeginAnimation(TranslateTransform.XProperty, null); shift.X = 0; continue; }
            parts[i].BeginAnimation(OpacityProperty, From(0, 1, 340, null, i * 70));
            shift.BeginAnimation(TranslateTransform.XProperty, From(54 * _way, 0, 620, null, i * 70));
        }
        LeadBar.BeginAnimation(StoryBar.ShownProperty, passing ? null : From(0, 1, 900, null, 200));
    }

    /// <summary>La barre de l'histoire, sous la ligne du chapitre ; rien tant qu'aucune étape n'est finie.</summary>
    private void ShowStory(Story? story)
    {
        LeadBar.Story = story;
        LeadStory.Visibility = story is { Total: > 0, Done: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        LeadPercent.Text = story == null ? "" : $"{story.Percent}\u00A0%";
    }

    private Game? _storyOf;

    /// <summary>L'histoire a avancé pendant la partie, ou sa lecture vient de finir : la ligne et la barre suivent.</summary>
    private void FollowStory(Game? game)
    {
        if (_storyOf == game) return;
        if (_storyOf != null) _storyOf.PropertyChanged -= StoryMoved;
        _storyOf = game;
        if (game != null) game.PropertyChanged += StoryMoved;
    }

    private void StoryMoved(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Game.Story) || Current is not { } item || item.Game != sender) return;
        LeadMeta.Text = LeadLine(item);
        ShowStory(item.Game!.Story);
    }

    private static void Hold(UIElement element, double opacity)
    {
        element.BeginAnimation(OpacityProperty, null);
        element.Opacity = opacity;
    }

    private void SetLead(Item item, LeadMark? mark)
    {
        LeadLogo.Visibility = mark != null ? Visibility.Visible : Visibility.Collapsed;
        LeadTitle.Visibility = mark == null ? Visibility.Visible : Visibility.Collapsed;
        if (mark != null)
        {
            LeadLogo.Source = mark.Image;
            LeadLogo.Effect = mark.Dark ? DarkMark : LightMark;
            return;
        }
        LeadLogo.Source = null;
        // Rangée des consoles ouverte au-dessus : le nom reste plus petit.
        double size = InConsoles ? item.Name.Length > 30 ? 48 : 58 : item.Name.Length > 34 ? 54 : 70;
        LeadTitle.Text = item.Name;
        LeadTitle.FontSize = size;
        LeadTitle.LineHeight = size * 1.12;
        LeadTitle.MaxHeight = size * 1.12 * 2 + 2;
    }

    private static readonly Effect LightMark = Frozen(new DropShadowEffect { Color = Colors.Black, ShadowDepth = 3, Direction = 270, BlurRadius = 20, Opacity = .55 });
    private static readonly Effect DarkMark = Frozen(new DropShadowEffect { Color = Colors.White, ShadowDepth = 0, BlurRadius = 24, Opacity = .6 });

    /// <summary>
    /// La ligne sous le titre : le chapitre en cours quand le jeu le donne et le temps de jeu ; le pourcentage est dans la barre, dessous.
    /// Sans progression sûre, la dernière partie ; pour un jeu de console, sa console.
    /// </summary>
    private static string LeadLine(Item item)
    {
        var parts = new List<string>();
        if (item.Emu is { } emu) parts.Add(emu.Console.Name);
        double total = App.Play.TotalMinutes(item.Key);
        string story = item.Game?.Story is not { } s ? "" : s.Finished ? s.Text : s.Now;
        if (story.Length > 0) parts.Add(story);
        if (total >= 1) parts.Add(LongTime(total));
        if (item.Last == default && total < 1) parts.Add("Jamais lancé");
        else if (story.Length == 0 && item.Last != default) parts.Add(Capital(EmuGame.Ago(item.Last)));
        return string.Join("\u2003•\u2003", parts);
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    /// <summary>« 28 h 42 min ».</summary>
    internal static string LongTime(double minutes)
    {
        int m = (int)Math.Round(minutes);
        return m < 60 ? $"{m}\u00A0min" : m % 60 == 0 ? $"{m / 60}\u00A0h" : $"{m / 60}\u00A0h\u00A0{m % 60:00}\u00A0min";
    }

    /// <summary>Logo du jeu (cache de Steam), lu hors du fil d'interface et gardé.</summary>
    private async Task<LeadMark?> MarkOf(Item item)
    {
        if (_marks.TryGetValue(item.Key, out var known)) return known;
        LeadMark? mark = null;
        if (item.Game is { Source: GameSource.Steam, SteamAppId.Length: > 0 } steam)
        {
            string app = steam.SteamAppId;
            try
            {
                mark = await Task.Run(() =>
                {
                    if (SteamArt(app, "logo", 400) is not { } raw) return null;
                    var (logo, dark) = AstraHub.Views.Backdrop.Trim(raw);
                    var light = LogoInk.Lighten(logo);
                    return Displayable(light ?? logo) is { } ready ? new LeadMark(ready, dark && light == null) : null;
                });
            }
            catch (Exception ex) { Log.Error("Mode canapé : logo Steam", ex); }
        }
        _marks[item.Key] = mark;
        return mark;
    }

    /// <summary>Jeux voisins : logos et grandes images lus d'avance, ils sont là dès qu'on y passe.</summary>
    private async void ReadAhead(int token)
    {
        if (_shelves.Count == 0) return;
        var items = _shelves[_shelf].Items;
        foreach (int step in new[] { ReelAfter + 1, -ReelBefore - 1, ReelAfter + 2, -ReelBefore - 2, ReelAfter + 3 })   // les prochaines jaquettes à construire
        {
            if (token != _shown || Instance != this || !Wide) return;
            if (_index + step is var next && next >= 0 && next < items.Count) await ReelArt(items[next], _reelBox[next].Width);
        }
        foreach (int step in new[] { 1, -1, 2, 3, -2, 4 })
        {
            if (token != _shown || Instance != this || !Wide) return;
            int at = _index + step;
            if (at < 0 || at >= items.Count) continue;
            await MarkOf(items[at]);
            if (Math.Abs(step) == 1 && token == _shown) await ArtOf(items[at]);
        }
        await FetchSharp(items, token);
    }

    // ───────────── Images fines ─────────────

    /// <summary>Jaquettes de la rangée, décodées à la taille exacte de l'écran.</summary>
    private readonly RecentCache<BitmapSource> _reelArt = new(26);
    private readonly SemaphoreSlim _reelDecoders = new(2);

    /// <summary>Remplace l'image d'une jaquette par la même, plus fine. Lue hors du fil d'interface, au plus deux à la fois.</summary>
    private async Task SharpenCover(Item item, ReelCover cover)
    {
        var (_, path, width) = ReelArtKey(item, cover.Width);
        if (cover.Art == null || path.Length == 0 || path == cover.File && width <= 380) return;   // la même image, déjà à cette taille
        if (await ReelArt(item, cover.Width) is not { } art || Instance != this) return;
        cover.File = path;
        cover.Art.ImageSource = art;
    }

    private (string Key, string Path, int Width) ReelArtKey(Item item, double shown)
    {
        string? path = item.Emu is { } emu ? RomCovers.Cached(emu.Key) : item.Game is { CoverIsIcon: false } g ? g.CoverPath : null;
        if (string.IsNullOrEmpty(path)) return ("", "", 0);
        string best = SharpArt.Best(path);
        int width = (int)Math.Ceiling(shown * ReelRaise * Math.Max(1, _scale));
        return (best + "|" + width, best, width);
    }

    private async Task<BitmapSource?> ReelArt(Item item, double shown)
    {
        var (key, path, width) = ReelArtKey(item, shown);
        if (path.Length == 0) return null;
        if (_reelArt.TryGetValue(key, out var art)) return art;
        await _reelDecoders.WaitAsync();
        try { art = await Task.Run(() => Displayable(CoverArt.Thumbnail(path, width))); }
        catch (Exception ex) { Log.Error("Mode canapé : jaquette fine", ex); }
        finally { _reelDecoders.Release(); }
        if (art != null) _reelArt[key] = art;
        return art;
    }

    /// <summary>
    /// Arrêté sur un jeu : les images fines de Steam qui manquent sont téléchargées, d'abord les siennes, puis celles de ses voisins.
    /// Chacune prend la place de l'ancienne dès qu'elle arrive. Rien pendant une partie.
    /// </summary>
    private async Task FetchSharp(List<Item> items, int token)
    {
        int here = _index;
        bool Still() => token == _shown && Instance == this && Wide && !_resting && !_launching;
        // Jamais pendant qu'on défile : changer une image redessine sa jaquette. Celles arrivées entre-temps se posent maintenant.
        await Task.Delay(500);
        foreach (var (i, visual) in _visuals.OrderBy(v => Math.Abs(v.Key - here)).ToList())
        {
            if (!Still()) return;
            if (visual is not ReelCover shown || i >= items.Count || !Equals(items[i].Key, shown.Tag)) continue;
            await SharpenCover(items[i], shown);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        string steam = await Task.Run(() => SteamScanner.FindSteamPath(App.Settings.SteamPath) ?? "");
        foreach (var item in items.Select((it, i) => (it, Far: Math.Abs(i - here))).Where(x => x.Far <= 12).OrderBy(x => x.Far).Select(x => x.it))
        {
            if (!Still()) return;
            if (item.Game is not { } game) continue;
            string app = game.Source == GameSource.Steam ? game.SteamAppId : "", panorama = game.Panorama;
            var cover = !game.CoverIsIcon && !game.CustomCover ? SharpArt.FetchAsync(game.CoverPath, app.Length > 0 ? "" : game.Name) : Task.FromResult(false);
            var (hero, logo) = app.Length == 0 ? (null, null) : await Task.Run(() => (panorama.Length == 0 ? SteamScanner.FindLocalArt(steam, app, "library_hero") : null, SteamScanner.FindLocalArt(steam, app, "logo")));
            var wide = SharpArt.FetchAsync(hero ?? "");
            var mark = SharpArt.FetchAsync(logo ?? "");
            bool newCover = await cover, newHero = await wide, newMark = await mark;
            if (newHero) _heroes.Remove(item.Key);
            if (newMark) _marks.Remove(item.Key);
            if (!Still()) return;
            if (newCover && _visuals.Values.OfType<ReelCover>().FirstOrDefault(c => Equals(c.Tag, item.Key)) is { } card) await SharpenCover(item, card);
            if (Current != item) continue;
            if (newHero && await ArtOf(item) is { } art && Still()) ShowArt(art, quiet: true);
            if (newMark && await MarkOf(item) is { } better && Still() && LeadLogo.Visibility == Visibility.Visible) SetLead(item, better);
        }
    }

    // ───────────── Le fond ─────────────

    private CouchBackdrop[] Backs => [BackTop, BackLow, BackDeck];
    private CouchArt? _art;
    private int _artSlot, _artTurn;

    /// <summary>Le fond passe au jeu choisi : la nouvelle image arrive en fondu, un peu agrandie, et se pose lentement.</summary>
    /// <param name="quiet">La même image, plus fine : elle se fond sur l'ancienne sans bouger.</param>
    private void ShowArt(CouchArt? art, bool quiet = false)
    {
        if (ReferenceEquals(art?.Image, _art?.Image)) return;
        _art = art;
        int turn = ++_artTurn;
        if (art == null)
        {
            foreach (var back in Backs) back.Keep(-1, To(0, 500, Glide));
            return;
        }
        int slot = _artSlot = (_artSlot + 1) % CouchBackdrop.Slots;
        var zoom = new ScaleTransform(1, 1);
        var move = new TranslateTransform();
        var group = new TransformGroup { Children = { zoom, move } };
        const int settle = 2600;
        if (!quiet) foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) zoom.BeginAnimation(p, From(1.07, 1, settle));
        if (!quiet) move.BeginAnimation(TranslateTransform.XProperty, From(Root.ActualWidth * .02 * _way, 0, settle));   // moins que l'agrandissement ne déborde : jamais de bord visible
        var enter = From(0, 1, 460, Glide);
        enter.Completed += (_, _) => { if (turn == _artTurn) foreach (var back in Backs) back.Keep(slot); };
        foreach (var back in Backs) back.Show(slot, art, group, enter);
    }

    /// <summary>Jeu dont la boîte est montrée dans l'affichage habituel ; null : il n'y en a pas.</summary>
    private Item? _boxOf;

    /// <summary>Jeu sans grande image : sa boîte en relief, à droite, sur sa jaquette floutée.</summary>
    private void WideBox(Item item, bool show)
    {
        if (!show)
        {
            if (_boxOf == null) return;
            _boxOf = null;
            var leave = To(0, 160);
            leave.Completed += (_, _) => { if (_boxOf == null && Wide) BoxHost.Visibility = Visibility.Collapsed; };
            BoxHost.BeginAnimation(OpacityProperty, leave);
            return;
        }
        if (_boxOf == item) return;
        _boxOf = item;
        ShowBox(item);
        BoxHost.Visibility = Visibility.Visible;
        BoxHost.BeginAnimation(OpacityProperty, _passing ? To(1, 120) : From(0, 1, 420));
        if (_passing) return;
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) BoxZoom.BeginAnimation(p, From(.9, 1, 620, Spring));
    }

    /// <summary>La boîte en relief est plus petite au-dessus de la grande rangée que dans le menu d'une console.</summary>
    private void SizeBox()
    {
        BoxHost.Height = Wide ? BoxSmall : BoxTall;
        BoxHost.Margin = new Thickness(0, Wide ? 134 : 152, 250, 0);
        _boxOf = null;
        if (!Wide) Hold(BoxHost, 1);
    }

    // ───────────── En-tête ─────────────

    private string _tabNames = "";
    private List<(string Name, int Shelf)> _tabs = new();
    private double _pillAt = double.NaN;

    /// <summary>Onglets du haut : la pilule de verre glisse jusqu'à celui qui est choisi.</summary>
    private void ShowTabs()
    {
        if (InConsoles) _lastConsole = _shelves[_shelf].Name;
        _tabs = MainTabs();
        int current = MainIndex();
        string names = string.Join("|", _tabs.Select(t => t.Name));
        if (names != _tabNames)
        {
            _tabNames = names;
            _pillAt = double.NaN;
            Tabs.Children.Clear();
            for (int i = 0; i < _tabs.Count; i++)
            {
                int at = i;
                var cell = new Border
                {
                    Height = 58, Padding = new Thickness(38.5, 0, 38.5, 7), Cursor = Cursors.Hand, Background = Brushes.Transparent, Margin = new Thickness(i == 0 ? 0 : 5, 0, 0, 0),
                    Child = new TextBlock { Text = _tabs[i].Name, FontSize = 32, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") },
                };
                cell.MouseLeftButtonDown += (_, _) => { if (at < _tabs.Count) SwitchShelf(_tabs[at].Shelf); };
                // Survol de « Consoles » : la rangée s'ouvre ; survol d'un autre onglet : elle se referme aussitôt.
                bool consoles = _tabs[i].Name == ConsolesTab;
                cell.MouseEnter += (_, _) => { _consoleHover = consoles; ShowConsoleRow(); };
                Tabs.Children.Add(cell);
            }
        }
        BuildConsoleRow();
        Tabs.UpdateLayout();
        for (int i = 0; i < Tabs.Children.Count; i++) Tabs.Children[i].BeginAnimation(OpacityProperty, To(i == current ? 1 : .86, 200));
        if (current < 0 || current >= Tabs.Children.Count) { TabPill.Visibility = Visibility.Collapsed; return; }
        var chosen = (FrameworkElement)Tabs.Children[current];
        double x = Tabs.Children.OfType<FrameworkElement>().Take(current).Sum(c => c.ActualWidth + c.Margin.Left) + chosen.Margin.Left, width = chosen.ActualWidth;
        TabPill.Visibility = Visibility.Visible;
        if (x == _pillAt) return;
        bool first = double.IsNaN(_pillAt);
        _pillAt = x;
        TabPill.Fit(width);
        TabPill.BeginAnimation(Canvas.LeftProperty, first ? From(x, x, 1) : To(x, 440, Spring));
        TabPill.BeginAnimation(WidthProperty, first ? From(width, width, 1) : To(width, 340));
        if (!first) TabPill.Flash(.5, 620, _rate);
    }

    /// <summary>Le bouton pressé s'enfonce à l'écran.</summary>
    private void Tap(Border glyph)
    {
        if (glyph.RenderTransform is not ScaleTransform { IsFrozen: false } zoom) glyph.RenderTransform = zoom = new ScaleTransform(1, 1);
        var press = F(new DoubleAnimationUsingKeyFrames());
        foreach (var (ms, value) in new[] { (60, .84), (260, 1.0) }) press.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), Settle));
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, press);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, press);
    }

    // ───────────── Boutons dessinés ─────────────

    /// <summary>Gâchette haute dans l'en-tête : contour blanc, plus rond du côté extérieur, comme sur la manette.</summary>
    private static Border Shoulder(string text, bool left) => new()
    {
        MinWidth = 58, Height = 33, CornerRadius = left ? new CornerRadius(16, 6, 6, 12) : new CornerRadius(6, 16, 12, 6), BorderThickness = new Thickness(2.2), BorderBrush = Brushes.White, Padding = new Thickness(9, 0, 9, 1),
        Child = new TextBlock { Text = text, FontSize = 18, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>Bouton rond au trait blanc, en bas de l'écran ; une touche du clavier s'étire selon son nom.</summary>
    private static Border Ringed(string text) => new()
    {
        MinWidth = 40, Height = 40, CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(2), BorderBrush = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
        Padding = text.Length > 1 ? new Thickness(14, 0, 14, 1) : new Thickness(0),
        Child = "△○✕□".Contains(text[0]) ? SonyShape(text, Colors.White)
            : new TextBlock { Text = text, FontSize = text.Length > 1 ? 17 : 21, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) },
    };

    private void ShowKeys()
    {
        bool ps = _pad.Kind == "playstation", pad = _pad.Kind.Length > 0;
        Keys.Children.Clear();
        foreach (var (xbox, sony, key, text) in new[] { ("A", "✕", "Entrée", "Jouer"), ("Y", "△", "M", "Options"), ("B", "○", "Échap", "Retour") })
        {
            Keys.Children.Add(Ringed(pad ? ps ? sony : xbox : key));
            Keys.Children.Add(new TextBlock { Text = text, FontSize = 27, Foreground = LeadMeta.Foreground, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(23, 0, 60, 4) });
        }
    }

    // ───────────── Lancement ─────────────

    /// <summary>Hauteur du milieu du logo sur l'écran de lancement.</summary>
    private const double LaunchLogoAt = 640;

    /// <summary>
    /// Le logo du jeu s'envole de sa place vers le centre pendant que la nuit tombe sur le reste : la rangée descend, l'en-tête s'efface.
    /// Faux : ce jeu n'a pas de logo affiché, l'écran de lancement montre alors sa jaquette.
    /// </summary>
    private bool FlyLogo()
    {
        if (!Wide || LeadLogo.Visibility != Visibility.Visible || LeadLogo.Source is not BitmapSource logo || LeadLogo.ActualWidth <= 0) return false;
        var from = LeadLogo.TransformToVisual(Stage).TransformBounds(new Rect(LeadLogo.RenderSize));
        double k = Math.Min(LaunchLogo.MaxWidth / logo.PixelWidth, LaunchLogo.MaxHeight / logo.PixelHeight);
        double scale = from.Width / (logo.PixelWidth * k);
        LaunchLogo.Source = logo;
        LaunchLogo.Effect = LeadLogo.Effect;
        Hold(LaunchLogo, 1);
        var glide = new CubicEase { EasingMode = EasingMode.EaseInOut };
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) LaunchLogoZoom.BeginAnimation(p, From(scale, 1, 1050, glide, 60));
        LaunchLogoMove.BeginAnimation(TranslateTransform.XProperty, From(from.X + from.Width / 2 - 960, 0, 1050, glide, 60));
        LaunchLogoMove.BeginAnimation(TranslateTransform.YProperty, From(from.Y + from.Height / 2 - LaunchLogoAt, 0, 1050, glide, 60));
        return true;
    }

    /// <summary>Place l'image de lancement : une grande image remplit l'écran, son personnage au milieu, le logo du jeu sous son visage.</summary>
    private void FrameLaunch(CouchArt art)
    {
        var at = CouchBackdrop.Place(art, Root.ActualWidth, Root.ActualHeight, 1, .5);
        (LaunchBack.Width, LaunchBack.Height) = (at.Width, at.Height);
        LaunchBack.Margin = new Thickness(at.X, at.Y, Root.ActualWidth - at.Right, Root.ActualHeight - at.Bottom);
        LaunchBack.RenderTransformOrigin = new Point((Root.ActualWidth / 2 - at.X) / at.Width, .5);
    }

    /// <summary>L'affichage habituel laisse la place à l'écran de lancement.</summary>
    private void SinkAway()
    {
        Breathe(false);
        StopSweep();
        var fall = new CubicEase { EasingMode = EasingMode.EaseIn };
        ((TranslateTransform)DeckLayer.RenderTransform).BeginAnimation(TranslateTransform.YProperty, To(90, 420, fall));
        DeckLayer.BeginAnimation(OpacityProperty, To(0, 420, fall));
        foreach (var e in new UIElement[] { Header, Lead, ConsoleHost }) e.BeginAnimation(OpacityProperty, To(0, e == Lead ? 1 : 260));
    }

    /// <summary>Retour du lancement : tout reprend sa place.</summary>
    private void RiseBack()
    {
        Breathe(true);
        DeckLayer.RenderTransform.BeginAnimation(TranslateTransform.YProperty, To(0, 520));
        DeckLayer.BeginAnimation(OpacityProperty, To(1, 380));
        foreach (var e in new UIElement[] { Header, Lead, ConsoleHost }) e.BeginAnimation(OpacityProperty, To(1, 380));
    }
}
