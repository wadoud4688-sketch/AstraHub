using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Menu HOME de la Switch dans le mode canapé. Places et tailles relevées sur une capture 1920 x 1080 de la console : nom du jeu
/// au-dessus de la tuile choisie, grandes tuiles, boutons ronds, trait et aides en bas. Les dessins sont ceux d'AstraHub, et chaque
/// bouton rond ouvre une vraie fonction : ceux de la console qui n'ont pas d'équivalent ici (boutique, abonnement) n'y sont pas.
/// </summary>
public partial class CouchWindow
{
    /// <summary>Tuile, place d'une tuile, première tuile, haut des tuiles, et grossissement de la tuile choisie.</summary>
    private const double HomeTile = 366, HomeSlot = 393.5, HomeLeft = 187.5, HomeTileTop = 300, HomeRaise = 385 / 366.0;
    /// <summary>Tuiles entières visibles : la rangée ne défile que si le jeu choisi en sort.</summary>
    private const int HomeShown = 4;
    private const double HomeNameWidth = 704, HomeNameLeft = 127, RoundY = 820, RoundSize = 129, RoundSlot = 162;

    private bool Home => _theme?.Covers == CoverStyle.Square;
    private Canvas Rail => Home ? HomeStrip : Wide ? Reel : Strip;
    private TranslateTransform RailShift => Home ? HomeShift : Wide ? ReelShift : StripShift;
    /// <summary>Première tuile visible, et bouton rond choisi (-1 : une tuile est choisie).</summary>
    private int _homeFirst, _homeAt = -1;
    private readonly List<(string Name, Action Run, FrameworkElement Disc, UIElement Ring, UIElement Beat)> _rounds = new();
    private TextBlock? _homeLabel, _homePad;
    private StackPanel? _homeLights;
    private long _lastBump;

    private static SolidColorBrush Paint(uint rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    /// <summary>Affiche ou retire tout ce qui est propre à ce menu.</summary>
    private void HomeLayout()
    {
        bool on = Home && !_sheet;
        if (on && _rounds.Count == 0) BuildRounds();
        HomeTop.Visibility = HomeLow.Visibility = ConsoleLine.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Info.Visibility = Home || Wide || _sheet || _shelves.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Lead.Visibility = !Wide || _sheet || _shelves.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        BoxHost.Visibility = on || _shelves.Count == 0 || Wide && _boxOf == null ? Visibility.Collapsed : Visibility.Visible;
        Position.Visibility = Home || Wide ? Visibility.Collapsed : Visibility.Visible;
        LowLayer.Visibility = Wide && !_sheet ? Visibility.Hidden : Visibility.Visible;   // la rangée habituelle a sa propre fenêtre
        ConsoleHost.Margin = new Thickness(0, Home ? 106 : 118, 0, 0);   // un peu plus haut : la place du nom du jeu
        Legend.Margin = Home ? new Thickness(0, 0, 103, 35) : new Thickness(0, 0, 96, 30);
        if (!on) foreach (var r in _rounds) r.Beat.BeginAnimation(OpacityProperty, null);
    }

    private double HomeTarget()
    {
        _homeFirst = Math.Clamp(_homeFirst, Math.Max(0, _index - HomeShown + 1), _index);
        return -_homeFirst * HomeSlot;
    }

    // ───────────── Tuiles ─────────────

    private FrameworkElement MakeTile(Item item, int index)
    {
        var tile = new Grid { Width = HomeTile, Height = HomeTile, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1), Background = Paint(0x3A3A3A), Cursor = Cursors.Hand };
        string? path = item.Emu is { HasArt: true } emu ? RomCovers.Cached(emu.Key) : null;
        if (path == null && item.Emu?.Cover == null)
            tile.Children.Add(new TextBlock { Text = item.Name, FontSize = 28, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) });
        else
        {
            var image = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);
            tile.Children.Add(image);
            _tiles.Get(item.Key, path, item.Emu?.Cover as BitmapSource, (int)Math.Round(HomeTile * HomeRaise * _scale), art => Dispatcher.BeginInvoke(() =>
            {
                image.Source = art;
                image.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))));
            }), out var ready);
            image.Source = ready;
        }
        var flash = new Rectangle { Fill = Brushes.White, Opacity = 0, IsHitTestVisible = false };
        tile.Children.Add(flash);
        var mark = CoverMark.For(_theme, HomeTile, HomeTile);
        tile.Children.Add(mark.Front);
        tile.Tag = mark;
        tile.MouseLeftButtonDown += (_, _) =>
        {
            // Comme au doigt sur la console : une fois pour choisir, une fois de plus pour lancer.
            if (index == _index && _homeAt < 0) Play();
            else if (index == _index) FocusTiles();
            else { UiSounds.Play(UiSounds.Kind.Move); FocusTiles(quiet: true); GoTo(_shelf, index, false); }
        };
        Canvas.SetLeft(tile, HomeLeft + index * HomeSlot);
        Canvas.SetTop(tile, HomeTileTop);
        return tile;
    }

    /// <summary>Tuiles dessinées à l'avance hors du fil d'interface : une simple image à l'arrivée, sans flou ni ombre à calculer pendant le défilement.</summary>
    private readonly TileArt _tiles = new();

    private sealed class TileArt
    {
        private readonly BlockingCollection<(string Key, string? Path, BitmapSource? Cover, int Size, Action<BitmapSource> Done)> _todo = new();
        private readonly RecentCache<BitmapSource> _done = new(40);   // une quarantaine de tuiles, 1 Mo chacune en 1440p
        private Thread? _worker;

        public void Get(string key, string? path, BitmapSource? cover, int size, Action<BitmapSource> done, out BitmapSource? ready)
        {
            key += "|" + size;
            if (_done.TryGetValue(key, out ready) || _todo.IsAddingCompleted) return;
            if (cover is { IsFrozen: false }) cover = cover.CanFreeze ? (BitmapSource)cover.GetAsFrozen() : null;
            if (_worker == null)
            {
                _worker = new Thread(Run) { IsBackground = true, Name = "Tuiles du mode canapé", Priority = ThreadPriority.BelowNormal };
                _worker.SetApartmentState(ApartmentState.STA);
                _worker.Start();
            }
            _todo.Add((key, path, cover, size, done));
        }

        public void Close() => _todo.CompleteAdding();
        public void Forget() => _done.Clear();

        private void Run()
        {
            foreach (var (key, path, cover, size, done) in _todo.GetConsumingEnumerable())
                try
                {
                    if (!_done.TryGetValue(key, out var art))
                    {
                        if ((path == null ? null : CoverArt.Load(path, size)) is not { } source && (source = cover) == null) continue;
                        _done[key] = art = CoverMark.Tile(source, size);
                    }
                    done(art);
                }
                catch (Exception ex) { Log.Error("Mode canapé : tuile", ex); }
            System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    /// <summary>Nom du jeu au-dessus de sa tuile, centré sur elle ; trop long, il défile.</summary>
    private void ShowHomeName(string name)
    {
        HomeName.Text = name;
        HomeName.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = HomeName.DesiredSize.Width, shown = Math.Min(width, HomeNameWidth), centre = HomeLeft + HomeTile / 2 + (_index - _homeFirst) * HomeSlot;
        HomeNameClip.Width = shown;
        Canvas.SetLeft(HomeNameClip, Math.Clamp(centre - shown / 2, HomeNameLeft, 1920 - HomeNameLeft - shown));
        double over = width - shown;
        if (over < 1) HomeNameShift.BeginAnimation(TranslateTransform.XProperty, null);
        else
        {
            var slide = F(new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever });
            double travel = over / 90;
            foreach (var (at, x) in new[] { (0.0, 0.0), (1.6, 0.0), (1.6 + travel, -over), (3.0 + travel, -over), (3.01 + travel, 0.0) })
                slide.KeyFrames.Add(new LinearDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(at))));
            HomeNameShift.BeginAnimation(TranslateTransform.XProperty, slide);
        }
        HomeNameClip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110))));
    }

    /// <summary>Bout de la rangée : le contour bute dans le sens demandé, avec un son sourd.</summary>
    private void Bump(int dx, int dy, UIElement? ring)
    {
        long now = Environment.TickCount64;
        if (ring == null || now - _lastBump < 260) return;
        _lastBump = now;
        UiSounds.Play(UiSounds.Kind.Limit);
        if (ring.RenderTransform is not TranslateTransform { IsFrozen: false } shift) ring.RenderTransform = shift = new TranslateTransform();
        void Shake(DependencyProperty axis, int way)
        {
            if (way == 0) return;
            var keys = F(new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop });
            foreach (var (ms, x) in new[] { (0, 0.0), (45, 11.0), (110, -5.0), (170, 2.0), (220, 0.0) })
                keys.KeyFrames.Add(new EasingDoubleKeyFrame(x * way, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), new SineEase()));
            shift.BeginAnimation(axis, keys);
        }
        Shake(TranslateTransform.XProperty, dx);
        Shake(TranslateTransform.YProperty, dy);
    }

    /// <summary>Lancement : la tuile s'enfonce vers l'écran et s'éclaire, juste avant l'écran de lancement.</summary>
    private void PressTile()
    {
        if (!Home || _raised is not Grid tile) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            ScaleOf(tile).BeginAnimation(p, F(new DoubleAnimation(HomeRaise * 1.09, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease }));
        if (tile.Children.OfType<Rectangle>().FirstOrDefault() is { } flash)
            flash.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0.55, 0, TimeSpan.FromMilliseconds(260))));
    }

    // ───────────── Boutons ronds ─────────────

    private void BuildRounds()
    {
        const uint ink = 0xE6E6E6;
        var all = new (string Name, Action Run, UIElement Icon)[]
        {
            ("Album", OpenAlbum, Icon(0x2E86FF, "M4,9 H60 V55 H4 Z M12,46 L25,29 L34,40 L41,32 L52,46 M46,20 V20.1")),
            ("Manettes", () => _ = OpenPads(), new TextBlock { Text = "\uE7FC", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 66, Foreground = Paint(ink), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }),
            ("Paramètres", OpenQuickMenu, Icon(ink, "M32,18 A14,14 0 1 1 31.9,18 Z M32,4 V10 M32,54 V60 M4,32 H10 M54,32 H60 M12.2,12.2 L16.4,16.4 M47.6,47.6 L51.8,51.8 M51.8,12.2 L47.6,16.4 M16.4,47.6 L12.2,51.8")),
            ("Mode veille", () => ConfirmSleep(null), Icon(ink, "M32,4 V30 M18,12 A25,25 0 1 0 46,12")),
        };
        double left = 961 - (all.Length - 1) * RoundSlot / 2;
        for (int i = 0; i < all.Length; i++)
        {
            int at = i;
            var disc = new Grid { Width = RoundSize, Height = RoundSize, Cursor = Cursors.Hand, Children = { new Ellipse { Fill = Paint(0x505050) }, all[i].Icon } };
            Still(disc);
            static Ellipse Circle(double gap, double thickness, uint color) => new() { Stroke = Paint(color), StrokeThickness = thickness, Margin = new Thickness(-gap - thickness), IsHitTestVisible = false };
            var beat = Circle(2.5, 7.5, 0x89F1F2);
            var ring = new Grid { Opacity = 0, IsHitTestVisible = false, Children = { Circle(0, 2.5, 0x1F2227), Circle(2.5, 7.5, 0x198AC6), beat } };
            var cell = new Grid { Width = RoundSize, Height = RoundSize, Children = { disc, ring } };
            Canvas.SetLeft(cell, left + i * RoundSlot - RoundSize / 2);
            Canvas.SetTop(cell, RoundY - RoundSize / 2);
            cell.MouseLeftButtonDown += (_, _) => { FocusRound(at, quiet: true); all[at].Run(); };
            HomeLow.Children.Add(cell);
            _rounds.Add((all[i].Name, all[i].Run, cell, ring, beat));
        }
        _homeLabel = new TextBlock { FontSize = 38, Foreground = HomeName.Foreground, TextAlignment = TextAlignment.Center, Width = 600, Opacity = 0, IsHitTestVisible = false };
        Canvas.SetTop(_homeLabel, 893);
        HomeLow.Children.Add(_homeLabel);
        // En bas à gauche : la manette utilisée et ses voyants de joueur, comme sur la console (le clavier sans manette).
        _homeLights = new StackPanel();
        for (int i = 0; i < 4; i++) _homeLights.Children.Add(new Rectangle { Width = 10, Height = 10, Margin = new Thickness(0, 0, 0, 5) });
        Canvas.SetLeft(_homeLights, 80);
        Canvas.SetTop(_homeLights, 998);
        _homePad = new TextBlock { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 58, Foreground = Paint(ink) };
        Canvas.SetTop(_homePad, 996);
        HomeLow.Children.Add(_homeLights);
        HomeLow.Children.Add(_homePad);
        ShowHomePad();

        static UIElement Icon(uint color, string path) => new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(path), Stroke = Paint(color), StrokeThickness = 5.5, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
    }

    private void ShowHomePad()
    {
        if (_homePad == null || _homeLights == null) return;
        bool pad = _pad.Kind.Length > 0;
        _homePad.Text = pad ? "\uE7FC" : "\uE765";
        Canvas.SetLeft(_homePad, pad ? 102 : 80);
        _homeLights.Visibility = pad ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < _homeLights.Children.Count; i++) ((Rectangle)_homeLights.Children[i]).Fill = Paint(i == 0 ? 0x9BE100u : 0x6A6A6A);
    }

    /// <summary>Choisit un bouton rond : le contour quitte la tuile, le nom du bouton s'écrit dessous.</summary>
    private void FocusRound(int at, bool quiet = false)
    {
        if (at < 0 || at >= _rounds.Count || at == _homeAt) return;
        if (!quiet) UiSounds.Play(UiSounds.Kind.Move);
        bool fromTiles = _homeAt < 0;
        _homeAt = at;
        for (int i = 0; i < _rounds.Count; i++)
        {
            _rounds[i].Ring.Opacity = i == at ? 1 : 0;
            _rounds[i].Beat.BeginAnimation(OpacityProperty, i != at ? null : F(CoverMark.Pulse()));
        }
        _homeLabel!.Text = _rounds[at].Name;
        Canvas.SetLeft(_homeLabel, Canvas.GetLeft(_rounds[at].Disc) + RoundSize / 2 - _homeLabel.Width / 2);
        _homeLabel.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110))));
        if (!fromTiles) return;
        HomeNameClip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(90))));
        ShowStrip();
        ShowLegend();
    }

    private void FocusTiles(bool quiet = false)
    {
        if (_homeAt < 0) return;
        if (!quiet) UiSounds.Play(UiSounds.Kind.Move);
        _homeAt = -1;
        foreach (var r in _rounds) { r.Ring.Opacity = 0; r.Beat.BeginAnimation(OpacityProperty, null); }
        _homeLabel?.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(90))));
        HomeNameClip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(1, TimeSpan.FromMilliseconds(110))));
        ShowStrip();
        ShowLegend();
    }

    /// <summary>Commandes propres à ce menu. Faux : le bouton garde son rôle habituel.</summary>
    private bool HomePad(Pad p)
    {
        if (!Home) return false;
        if (_homeAt < 0)
        {
            if (p != Pad.Down) return false;
            double x = HomeLeft + HomeTile / 2 + (_index - _homeFirst) * HomeSlot;
            FocusRound(Enumerable.Range(0, _rounds.Count).MinBy(i => Math.Abs(Canvas.GetLeft(_rounds[i].Disc) + RoundSize / 2 - x)));
            return true;
        }
        switch (p)
        {
            case Pad.Up: FocusTiles(); return true;
            case Pad.Left or Pad.Right:
                int to = _homeAt + (p == Pad.Left ? -1 : 1);
                if (to < 0 || to >= _rounds.Count) Bump(to < 0 ? -1 : 1, 0, _rounds[_homeAt].Ring); else FocusRound(to);
                return true;
            case Pad.A: _rounds[_homeAt].Run(); return true;
            case Pad.X or Pad.Y: return true;   // ces deux-là parlent d'un jeu
            default: return false;   // bas : étagère suivante, comme partout
        }
    }

    /// <summary>Bouton de l'aide du bas : pastille blanche, lettre sombre.</summary>
    private static Border HomeGlyph(string text) => new()
    {
        MinWidth = 38, Height = 38, CornerRadius = new CornerRadius(19), Padding = new Thickness(text.Length > 1 ? 13 : 0, 0, text.Length > 1 ? 13 : 0, 2), Background = Paint(0xF2F2F2),
        Child = new TextBlock { Text = text, FontSize = text.Length > 1 ? 18 : 23, FontWeight = FontWeights.Bold, Foreground = Paint(0x2D2D2D), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    // ───────────── Manettes ─────────────

    private async Task OpenPads()
    {
        var pads = await Task.Run(Controllers.Connected);
        if (!Home || _launching) return;
        PadBattery.Refresh();
        var items = pads.Select((p, i) => ("\uE7FC", $"Joueur {i + 1} : {p.Name}", (Action)(() => Note(PadBattery.Current is { } power && pads.Count == 1 ? power.Describe() : p.Name + " connectée.")))).ToList();
        items.Add(("\uE702", "Associer une manette", () =>
        {
            CloseMenu();
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) { Log.Error("Réglages Bluetooth", ex); Note("Windows n'a pas pu ouvrir ses réglages Bluetooth."); }
        }));
        items.Add(("\uE72C", "Chercher à nouveau", () => _ = OpenPads()));
        items.Add(("\uE72B", "Retour", CloseMenu));
        OpenMenu("Manettes", pads.Count == 0 ? "Aucune manette connectée. Branchez-la en USB, ou associez-la en Bluetooth." : "Les émulateurs sont réglés tout seuls pour ces manettes au lancement d'un jeu.", null, items.ToArray());
    }

    // ───────────── Album ─────────────

    private Grid? _album;
    private Image? _albumImage;
    private TextBlock? _albumText;
    private List<(string Path, DateTime Taken)> _shots = new();
    private int _shot;

    /// <summary>Album : les captures d'écran prises dans les émulateurs Switch.</summary>
    private async void OpenAlbum()
    {
        var emulators = App.Settings.Emulators.ToList();
        try { _shots = await Task.Run(() => EmuAlbum.Shots(emulators)); }
        catch (Exception ex) { Log.Error("Album du mode canapé", ex); _shots = new(); }
        if (!Home || _album != null || _launching) return;
        if (_shots.Count == 0) { Note("Album vide. Les captures prises dans vos émulateurs Switch apparaîtront ici."); return; }
        UiSounds.Play(UiSounds.Kind.Select);
        _shot = 0;
        _albumImage = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 120) };
        _albumText = new TextBlock { FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 40) };
        _album = new Grid { Background = Paint(0x161616), Children = { new Viewbox { Child = new Grid { Width = 1920, Height = 1080, Children = { _albumImage, _albumText } } } } };
        // Souris : moitié gauche, capture d'avant ; moitié droite, suivante ; bande du bas, fermer.
        _album.MouseLeftButtonDown += (s, e) =>
        {
            e.Handled = true;
            var at = e.GetPosition((IInputElement)s);
            if (at.Y > _album!.ActualHeight * 0.89) CloseAlbum(); else ShowShot(at.X < _album.ActualWidth / 2 ? -1 : 1);
        };
        Ahead.Children.Add(_album);
        _album.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))));
        ShowShot(0);
    }

    private async void ShowShot(int delta)
    {
        int to = _shot + delta;
        if (_album is not { } album || to < 0 || to >= _shots.Count) { if (delta != 0) UiSounds.Play(UiSounds.Kind.Limit); return; }
        if (delta != 0) UiSounds.Play(UiSounds.Kind.Move);
        _shot = to;
        var (path, taken) = _shots[to];
        _albumText!.Text = $"{to + 1} / {_shots.Count}   ·   {taken:d MMMM yyyy, HH:mm}   ·   fermer : {(_pad.Kind == "playstation" ? "○" : _pad.Kind.Length > 0 ? "B" : "Échap")}";
        int height = (int)Math.Round(960 * _scale);
        BitmapSource? image = null;
        try { image = await Task.Run(() => Displayable(CoverArt.Load(path, height))); }
        catch (Exception ex) { Log.Error("Album du mode canapé", ex); }
        if (_album != album || _shot != to) return;
        _albumImage!.Source = image;
        if (image == null) _albumText.Text = "Image illisible   ·   " + _albumText.Text;
    }

    private void CloseAlbum()
    {
        if (_album is not { } album) return;
        UiSounds.Play(UiSounds.Kind.Back);
        Leave(album, () => Ahead.Children.Remove(album));
        _album = null;
        _albumImage = null;
    }

    private void AlbumPad(Pad p)
    {
        if (p is Pad.Left or Pad.LB) ShowShot(-1);
        else if (p is Pad.Right or Pad.RB) ShowShot(1);
        else if (p is Pad.B or Pad.Back or Pad.Start) CloseAlbum();
    }
}
