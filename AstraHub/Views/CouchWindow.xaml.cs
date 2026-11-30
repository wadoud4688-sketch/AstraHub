using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
/// Mode canapé : tous les jeux en plein écran, à la manette (ou clavier, souris). Les jeux se lancent par les mêmes
/// chemins que le reste d'AstraHub (Super Boost, meilleur émulateur, journal, sauvegardes).
/// </summary>
public partial class CouchWindow : Window
{
    /// <summary>Une jaquette du bandeau.</summary>
    private sealed class Item
    {
        public Game? Game;
        public EmuGame? Emu;
        public string Key => Game != null ? "pc:" + Game.Id : "emu:" + Emu!.Key;
        public string Name => Game?.Name ?? Emu!.Title;
        public DateTime Last;
        public SaveTarget Target => Game != null ? SaveTarget.Of(Game) : SaveTarget.Of(Emu!);
    }
    private sealed record Shelf(string Name, List<Item> Items);

    private const double Slot = 186, CoverHeight = 232, Left = 96;

    private readonly Gamepad _pad = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(5) };
    private List<Shelf> _shelves = new();
    private readonly Dictionary<string, int> _positions = new();   // dernier jeu regardé de chaque étagère
    private int _shelf;
    private int _index;
    private readonly Dictionary<int, FrameworkElement> _visuals = new();
    private List<EmuGame> _emu = new();
    private Item? Current => _shelf < _shelves.Count && _index < _shelves[_shelf].Items.Count ? _shelves[_shelf].Items[_index] : null;
    private bool _launching, _padUsed;
    private Point _mouse;
    private int _mouseIdle;

    public static CouchWindow? Instance { get; private set; }

    /// <summary>Ouvre le mode canapé sur l'écran de la fenêtre principale, ou le remet devant.</summary>
    public static void Open()
    {
        if (Instance == null) { Instance = new CouchWindow(); Instance.Show(); }
        Instance.Front();
    }

    public CouchWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => CoverScreen();
        Loaded += async (_, _) =>
        {
            CompositionTarget.Rendering += OnFrame;
            _clock.Tick += (_, _) => Tick();
            _clock.Start();
            Tick();
            BuildShelves();
            SpinnerTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever });
            await LoadEmuAsync();
        };
        Closed += (_, _) =>
        {
            CompositionTarget.Rendering -= OnFrame;
            _clock.Stop();
            App.Launcher.Status -= OnStatus;
            App.Launcher.GameStarted -= OnGameStarted;
            App.Launcher.Finished -= OnGameFinished;
            if (Instance == this) Instance = null;
            Mouse.OverrideCursor = null;
            App.UpdateMonitoring();
        };
        Activated += (_, _) => { App.UpdateMonitoring(); if (_launching && _started) EndLaunch(); };
        Deactivated += (_, _) => { App.UpdateMonitoring(); Mouse.OverrideCursor = null; };
        _pad.Pressed += p => { _padUsed = true; OnPad(p); };
        _pad.KindChanged += () => { PadIcon.Opacity = _pad.Kind.Length > 0 ? 0.95 : 0.35; ShowLegend(); };
        PadIcon.ToolTip = "Manette";
        App.Launcher.Status += OnStatus;
        App.Launcher.GameStarted += OnGameStarted;
        App.Launcher.Finished += OnGameFinished;
        PreviewKeyDown += OnKey;
        MouseWheel += (_, e) => { if (MenuLayer.Visibility != Visibility.Visible) Move(e.Delta < 0 ? 1 : -1); };
        MouseMove += (_, e) => { var p = e.GetPosition(this); if ((p - _mouse).Length > 4) { _mouse = p; _mouseIdle = 0; Mouse.OverrideCursor = null; } };
        ShowLegend();
    }

    // ───────────── Fenêtre ─────────────
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);

    /// <summary>Tout l'écran qui contient la fenêtre principale (pixels réels, quelle que soit l'échelle de chaque écran).</summary>
    private void CoverScreen()
    {
        var main = App.Shell;
        IntPtr reference = main != null ? new WindowInteropHelper(main).Handle : new WindowInteropHelper(this).Handle;
        var bounds = System.Windows.Forms.Screen.FromHandle(reference).Bounds;
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0004 | 0x0020);
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0004 | 0x0020);
    }

    private void Front()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void Tick()
    {
        Clock.Text = DateTime.Now.ToString("HH:mm");
        if (IsActive && ++_mouseIdle >= 1) Mouse.OverrideCursor = Cursors.None;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        _pad.Poll(IsActive);
        if (!IsActive || MenuLayer.Visibility == Visibility.Visible) return;
        if (_pad.RightX != 0) Box.SpinBy(_pad.RightX * 3.2);
        if (_pad.RightY != 0) Box.PitchBy(_pad.RightY * 1.6);
    }

    // ───────────── Jeux ─────────────
    private async Task LoadEmuAsync()
    {
        if (App.Settings.Emulators.Count == 0) return;
        try
        {
            var games = await EmuLibrary.ScanAsync(App.Settings.Emulators.ToList());
            foreach (var g in games) { g.Prepare(); await Dispatcher.Yield(DispatcherPriority.Background); if (Instance != this) return; }
            _emu = games;
            BuildShelves();
        }
        catch (Exception ex) { Log.Error("Mode canapé : jeux d'émulateurs", ex); }
    }

    private void BuildShelves()
    {
        string? keep = Current?.Key, name = _shelf < _shelves.Count ? _shelves[_shelf].Name : null;
        var emulators = App.Settings.Emulators.Select(x => x.ExePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pc = App.Library.Games.Where(g => !g.Hidden && !emulators.Contains(g.ExePath)).Select(g => new Item { Game = g, Last = App.Play.LastPlayed("pc:" + g.Id) ?? default })
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var shelves = new List<Shelf>();
        var consoles = EmuLibrary.Shelves(_emu).Select(s => new Shelf(s.Console.Name, s.Games.Select(g => new Item { Emu = g, Last = App.Play.LastPlayed("emu:" + g.Key) ?? default }).ToList())).ToList();
        var recent = pc.Concat(consoles.SelectMany(c => c.Items)).Where(i => i.Last != default).OrderByDescending(i => i.Last).Take(14).ToList();
        if (recent.Count > 0) shelves.Add(new Shelf("Reprendre", recent));
        if (pc.Count > 0) shelves.Add(new Shelf("PC", pc));
        shelves.AddRange(consoles);
        _shelves = shelves;
        Empty.Visibility = shelves.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = "Aucun jeu dans la bibliothèque pour l'instant.";
        int shelf = Math.Max(0, shelves.FindIndex(s => s.Name == name));
        int index = keep == null || shelves.Count == 0 ? 0 : Math.Max(0, shelves[shelf].Items.FindIndex(i => i.Key == keep));
        GoTo(shelf, index, true);
    }

    private void GoTo(int shelf, int index, bool rebuild)
    {
        if (_shelves.Count == 0) { Tabs.Children.Clear(); Info.Visibility = BoxHost.Visibility = Visibility.Collapsed; return; }
        Info.Visibility = BoxHost.Visibility = Visibility.Visible;
        _shelf = Math.Clamp(shelf, 0, _shelves.Count - 1);
        _index = Math.Clamp(index, 0, _shelves[_shelf].Items.Count - 1);
        _positions[_shelves[_shelf].Name] = _index;
        if (rebuild)
        {
            ShowTabs();
            foreach (var v in _visuals.Values) Strip.Children.Remove(v);
            _visuals.Clear();
            StripShift.BeginAnimation(TranslateTransform.XProperty, null);
            StripShift.X = TargetShift();
            Strip.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        }
        else StripShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(TargetShift(), TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        ShowStrip();
        ShowCurrent();
    }

    /// <summary>Le jeu choisi reste à la même place ; le bandeau défile dessous.</summary>
    private double TargetShift() => -Math.Max(0, _index - 2) * Slot;

    private void ShowTabs()
    {
        Tabs.Children.Clear();
        for (int i = 0; i < _shelves.Count; i++)
        {
            int target = i;
            bool on = i == _shelf;
            var text = new TextBlock { Text = _shelves[i].Name, FontSize = 23, FontWeight = on ? FontWeights.Bold : FontWeights.SemiBold, Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB6)) };
            var line = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 0), Opacity = on ? 1 : 0 };
            line.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
            var stack = new StackPanel { Margin = new Thickness(16, 8, 16, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            stack.Children.Add(text);
            stack.Children.Add(line);
            stack.MouseLeftButtonDown += (_, _) => SwitchShelf(target);
            Tabs.Children.Add(stack);
        }
    }

    private void SwitchShelf(int shelf)
    {
        if (_shelves.Count == 0) return;
        shelf = (shelf + _shelves.Count) % _shelves.Count;
        if (shelf == _shelf) return;
        GoTo(shelf, _positions.GetValueOrDefault(_shelves[shelf].Name), true);
    }

    private void Move(int delta)
    {
        if (_launching || _shelves.Count == 0) return;
        int target = Math.Clamp(_index + delta, 0, _shelves[_shelf].Items.Count - 1);
        if (target != _index) GoTo(_shelf, target, false);
    }

    // ───────────── Bandeau ─────────────
    /// <summary>Seules les jaquettes proches de l'écran existent : une étagère de plusieurs centaines de jeux reste fluide.</summary>
    private void ShowStrip()
    {
        var items = _shelves[_shelf].Items;
        int from = Math.Max(0, _index - 5), to = Math.Min(items.Count - 1, _index + 11);
        foreach (int i in _visuals.Keys.Where(i => i < from || i > to).ToList()) { Strip.Children.Remove(_visuals[i]); _visuals.Remove(i); }
        for (int i = from; i <= to; i++)
        {
            if (!_visuals.TryGetValue(i, out var v))
            {
                v = MakeCover(items[i], i);
                _visuals[i] = v;
                Strip.Children.Add(v);
            }
            bool on = i == _index;
            Panel.SetZIndex(v, on ? 2 : 1);
            var scale = (ScaleTransform)v.RenderTransform;
            var anim = new DoubleAnimation(on ? 1.13 : 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            v.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0.62, TimeSpan.FromMilliseconds(220)));
            ((Border)((Grid)v).Children[1]).Opacity = on ? 1 : 0;
        }
        Position.Text = $"{_index + 1} / {items.Count}";
    }

    private FrameworkElement MakeCover(Item item, int index)
    {
        ImageSource? source = item.Emu?.Cover ?? (ImageSource?)((System.Windows.Data.IValueConverter)Application.Current.FindResource("Cover")).Convert(item.Game?.CoverPath ?? "", typeof(ImageSource), null!, null!);
        bool icon = item.Game?.CoverIsIcon == true || source == null;
        double aspect = icon || source == null ? 2 / 3.0 : Math.Clamp(source.Width / source.Height, 0.5, 1.2);
        double width = Math.Min(Slot - 24, CoverHeight * aspect), height = icon ? CoverHeight : Math.Min(CoverHeight, width / aspect);
        var grid = new Grid { Width = width, Height = height, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1), Opacity = 0.62, Cursor = Cursors.Hand };
        var picture = new Border { CornerRadius = new CornerRadius(9) };
        if (icon)
        {
            picture.SetResourceReference(Border.BackgroundProperty, "CardAlt");
            picture.Child = source != null
                ? new Image { Source = source, Width = 76, Height = 76 }
                : new TextBlock { Text = item.Name, FontSize = 17, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
        }
        else picture.Background = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
        grid.Children.Add(picture);
        var ring = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(3), Margin = new Thickness(-6), Opacity = 0, IsHitTestVisible = false };
        ring.SetResourceReference(Border.BorderBrushProperty, "AccentGradient");
        grid.Children.Add(ring);
        grid.MouseLeftButtonDown += (_, e) =>
        {
            if (index == _index) { if (e.ClickCount >= 2) _ = PlayAsync(null); }
            else GoTo(_shelf, index, false);
        };
        Canvas.SetLeft(grid, Left + index * Slot + (Slot - 24 - width) / 2);
        Canvas.SetTop(grid, 34 + CoverHeight - height);
        return grid;
    }

    // ───────────── Jeu choisi ─────────────
    private int _shown;

    private void ShowCurrent()
    {
        if (Current is not { } item) return;
        int token = ++_shown;
        Where.Text = (item.Emu?.Console.Name ?? (item.Game!.Source == GameSource.Steam ? "Steam" : "PC")).ToUpper();
        Dot.Fill = item.Emu?.AccentBrush ?? (Brush)FindResource("Accent");
        GameTitle.Text = item.Name;
        GameTitle.FontSize = item.Name.Length > 34 ? 58 : 74;
        GameTitle.LineHeight = item.Name.Length > 34 ? 67 : 84;
        var copy = item.Emu?.PlayCopy();
        With.Text = copy == null ? "" : "avec " + copy.Emulator.Name;
        PlayButton.Content = item.Game?.IsRunning == true ? "En cours" : item.Last == default ? "Jouer" : "Reprendre";
        PlayButton.IsEnabled = item.Game != null || copy != null;
        Facts.Children.Clear();
        double total = App.Play.TotalMinutes(item.Key);
        if (total >= 1) AddFact("", PlayTracker.Duration(total));
        AddFact("", item.Last == default ? "Jamais lancé" : EmuGame.Ago(item.Last));
        ShowBox(item);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Info.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(300)));
        InfoShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease });
        BoxHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.1, 1, TimeSpan.FromMilliseconds(320)));
        // Fond et état des sauvegardes : après un court arrêt sur le jeu, pas pendant un défilement rapide.
        _ = Task.Delay(220).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (token != _shown || Current != item) return;
            ShowBackdrop(item);
            var target = item.Target;
            Task.Run(() => SaveBackup.Versions(target).FirstOrDefault()).ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (token == _shown && t.Status == TaskStatus.RanToCompletion && t.Result is { } v) AddFact("", "Sauvegardé " + SaveBackup.Ago(v.Created));
            }));
        }));
    }

    private void AddFact(string icon, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 19, Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Accent2") });
        row.Children.Add(new TextBlock { Text = text, FontSize = 21, Foreground = new SolidColorBrush(Color.FromRgb(0xDD, 0xE1, 0xEA)) });
        Facts.Children.Add(new Border { Child = row, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 9, 20, 10), Margin = new Thickness(0, 0, 14, 10), Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)) });
    }

    private void ShowBox(Item item)
    {
        bool icon = item.Game is { } g && (g.CoverIsIcon || g.CoverPath.Length == 0 || !File.Exists(g.CoverPath));
        IconBox.Visibility = icon ? Visibility.Visible : Visibility.Collapsed;
        Box.Visibility = icon ? Visibility.Collapsed : Visibility.Visible;
        Box.ResetView();
        if (icon)
        {
            BoxHost.Width = 374;
            IconImage.Source = item.Game!.CoverPath.Length > 0 ? CoverArt.Load(item.Game.CoverPath, 256) : null;
            return;
        }
        if (item.Emu is { } e)
        {
            BoxHost.Width = e.CaseWidth / EmuGame.ShelfHeight * BoxHost.Height;
            Box.EdgeBrush = e.SpineBrush;
            Box.Depth = e.CaseDepth;
            Box.SpineSource = e.SpineImage;
            Box.BackSource = e.BackImage;
            Box.PlasticBrush = e.PlasticBrush;
            Box.Shape = e.CaseShape;
            Box.RimColor = e.RimColor;
            // Jaquette relue en grand : celle de la bibliothèque est réduite à la taille des étagères.
            Box.Source = (e.HasArt && RomCovers.Cached(e.Key) is string art ? CoverArt.Load(art, 900) : null) ?? e.Cover;
            return;
        }
        var image = CoverArt.Load(item.Game!.CoverPath, 900);
        BoxHost.Width = image == null ? 374 : Math.Clamp(BoxHost.Height * image.PixelWidth / image.PixelHeight, 280, 660);
        Box.EdgeBrush = null;
        Box.Depth = 0;
        Box.SpineSource = null;
        Box.BackSource = null;
        Box.PlasticBrush = null;
        Box.Shape = null;
        Box.RimColor = null;
        Box.Source = image;
    }

    private bool _backFlip;
    private readonly Dictionary<string, BitmapSource> _blurred = new();

    private void ShowBackdrop(Item item)
    {
        if (!_blurred.TryGetValue(item.Key, out var back))
        {
            var source = item.Emu?.Cover ?? (item.Game!.CoverIsIcon ? null : CoverArt.Load(item.Game.CoverPath, 220));
            back = source == null ? null : Blur(source);
            if (back != null) { if (_blurred.Count > 60) _blurred.Clear(); _blurred[item.Key] = back; }
        }
        var (show, hide) = _backFlip ? (BackA, BackB) : (BackB, BackA);
        _backFlip = !_backFlip;
        show.Source = back;
        show.BeginAnimation(OpacityProperty, new DoubleAnimation(back == null ? 0 : 0.95, TimeSpan.FromMilliseconds(600)));
        hide.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(600)));
    }

    /// <summary>Jaquette recadrée en 16:9 et floutée une seule fois, en petit : aucun effet à recalculer en 4K.</summary>
    private static BitmapSource Blur(ImageSource source)
    {
        const int w = 320, h = 180;
        var fill = new System.Windows.Shapes.Rectangle { Width = w + 80, Height = h + 80, Fill = new ImageBrush(source) { Stretch = Stretch.UniformToFill }, Effect = new BlurEffect { Radius = 26, KernelType = KernelType.Gaussian } };
        var holder = new Canvas { Width = w, Height = h, ClipToBounds = true };
        Canvas.SetLeft(fill, -40);
        Canvas.SetTop(fill, -40);
        holder.Children.Add(fill);
        holder.Measure(new Size(w, h));
        holder.Arrange(new Rect(0, 0, w, h));
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(holder);
        bmp.Freeze();
        return bmp;
    }

    // ───────────── Commandes ─────────────
    private void OnPad(Pad p)
    {
        Mouse.OverrideCursor = Cursors.None;
        if (_launching) { if (p == Pad.B) EndLaunch(); return; }
        if (MenuLayer.Visibility == Visibility.Visible)
        {
            switch (p)
            {
                case Pad.Up: MenuMove(-1); break;
                case Pad.Down: MenuMove(1); break;
                case Pad.A: MenuRun(); break;
                case Pad.B or Pad.Y or Pad.Start: MenuBack(); break;
            }
            return;
        }
        switch (p)
        {
            case Pad.Left: Move(-1); break;
            case Pad.Right: Move(1); break;
            case Pad.Up or Pad.LB: SwitchShelf(_shelf - 1); break;
            case Pad.Down or Pad.RB: SwitchShelf(_shelf + 1); break;
            case Pad.A: _ = PlayAsync(null); break;
            case Pad.X: Flip(); break;
            case Pad.Y or Pad.Start: OpenGameMenu(); break;
            case Pad.B or Pad.Back: OpenExitMenu(); break;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        Pad? p = e.Key switch
        {
            Key.Left => Pad.Left, Key.Right => Pad.Right, Key.Up => Pad.Up, Key.Down => Pad.Down, Key.Enter or Key.Space => Pad.A,
            Key.Escape or Key.Back => Pad.B, Key.F11 => null, Key.M or Key.Apps => Pad.Y, Key.R => Pad.X, Key.PageUp => Pad.LB, Key.PageDown => Pad.RB, _ => null,
        };
        if (e.Key == Key.F11) { Close(); e.Handled = true; return; }
        if (p == null) return;
        e.Handled = true;
        OnPad(p.Value);
    }

    private void Flip()
    {
        if (Current?.Emu is { Modeled: true }) Box.SpinTo(Math.Abs(Box.Spin % 360) is > 90 and < 270 ? 0 : 180);
        else Box.Shine(0);
    }

    private void ShowLegend()
    {
        bool ps = _pad.Kind == "playstation", pad = _pad.Kind.Length > 0;
        Legend.Children.Clear();
        void Add(string xbox, string sony, string key, string text)
        {
            Legend.Children.Add(Glyph(pad ? ps ? sony : xbox : key));
            Legend.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0xCA, 0xD6)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 34, 0) });
        }
        Add("A", "✕", "Entrée", "Jouer");
        Add("Y", "△", "M", "Options");
        Add("X", "□", "R", "Retourner");
        Add("B", "○", "Échap", "Quitter");
        if (Legend.Children[^1] is FrameworkElement last) last.Margin = new Thickness(12, 0, 0, 0);
        GlyphLB.Child = Glyph(pad ? ps ? "L1" : "LB" : "▲");
        GlyphRB.Child = Glyph(pad ? ps ? "R1" : "RB" : "▼");
    }

    private static Border Glyph(string text) => new()
    {
        MinWidth = 36, Height = 36, CornerRadius = new CornerRadius(18), Padding = new Thickness(11, 0, 11, 1), BorderThickness = new Thickness(2),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
        Child = new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    // ───────────── Menu ─────────────
    private readonly List<(string Icon, string Text, Action Run)> _menu = new();
    private int _menuIndex;
    private Action? _menuBack;

    private void OpenMenu(string title, string text, Action? back, params (string, string, Action)[] items)
    {
        bool wasOpen = MenuLayer.Visibility == Visibility.Visible;
        _menu.Clear();
        _menu.AddRange(items);
        _menuBack = back;
        MenuTitle.Text = title;
        MenuText.Text = text;
        MenuText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MenuItems.Children.Clear();
        for (int i = 0; i < items.Length; i++)
        {
            int at = i;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = items[i].Item1, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 23, Width = 48, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = items[i].Item2, FontSize = 23, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
            var b = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 15, 22, 16), Margin = new Thickness(0, 0, 0, 8), Child = row, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            b.MouseEnter += (_, _) => { _menuIndex = at; PaintMenu(); };
            b.MouseLeftButtonDown += (_, e) => { e.Handled = true; _menuIndex = at; MenuRun(); };
            MenuItems.Children.Add(b);
        }
        _menuIndex = 0;
        PaintMenu();
        MenuLayer.Visibility = Visibility.Visible;
        if (!wasOpen)
        {
            MenuLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            MenuShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(80, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private void PaintMenu()
    {
        for (int i = 0; i < MenuItems.Children.Count; i++)
            if (MenuItems.Children[i] is Border b)
                if (i == _menuIndex) b.SetResourceReference(Border.BackgroundProperty, "AccentGradient"); else b.Background = Brushes.Transparent;
    }

    private void MenuMove(int delta) { if (_menu.Count == 0) return; _menuIndex = (_menuIndex + delta + _menu.Count) % _menu.Count; PaintMenu(); }
    private void MenuRun() { if (_menuIndex < _menu.Count) _menu[_menuIndex].Run(); }
    private void CloseMenu() => MenuLayer.Visibility = Visibility.Collapsed;
    private void MenuBack() { if (_menuBack != null) _menuBack(); else CloseMenu(); }
    private void MenuLayer_MouseDown(object sender, MouseButtonEventArgs e) { if (e.OriginalSource == MenuLayer) CloseMenu(); }

    private void OpenGameMenu()
    {
        if (Current is not { } item) return;
        var items = new List<(string, string, Action)> { ("", item.Last == default ? "Jouer" : "Reprendre", () => { CloseMenu(); _ = PlayAsync(null); }) };
        if (item.Emu is { } emu)
        {
            var copies = emu.Copies.Where(c => c.Emulator.Exists).GroupBy(c => c.Emulator.Id).Select(g => g.First()).ToList();
            if (copies.Count > 1) items.Add(("", "Jouer avec un autre émulateur", () => OpenMenu(item.Name, "Avec quel émulateur ?", OpenGameMenu,
                copies.Select(c => ("", c.Emulator.Name, (Action)(() => { CloseMenu(); _ = PlayAsync(c); }))).ToArray())));
        }
        items.Add(("", "Sauvegarder maintenant", () => { CloseMenu(); _ = BackupAsync(item); }));
        items.Add(("", "Remettre une sauvegarde", () => OpenVersions(item)));
        items.Add(("", "Fermer ce menu", CloseMenu));
        double total = App.Play.TotalMinutes(item.Key);
        OpenMenu(item.Name, total >= 1 ? $"{PlayTracker.Duration(total)} de jeu" : "", null, items.ToArray());
    }

    private async void OpenVersions(Item item)
    {
        var target = item.Target;
        var versions = await Task.Run(() => SaveBackup.Versions(target));
        if (versions.Count == 0) { Note("Aucune sauvegarde gardée pour ce jeu."); return; }
        bool shared = versions[0].Roots.Any(r => r.Path.EndsWith(".ps2", StringComparison.OrdinalIgnoreCase) || r.Path.EndsWith(".raw", StringComparison.OrdinalIgnoreCase));
        OpenMenu("Remettre une sauvegarde", item.Name, OpenGameMenu, versions.Take(7).Select(v => ("", $"{v.Created:ddd d MMM à HH:mm} · {v.ReasonText}", (Action)(() =>
            OpenMenu("Remettre en place ?", SavesView.RestoreWarning(target, v, shared), () => OpenVersions(item),
                ("", "Annuler", () => OpenVersions(item)),
                ("", "Remettre en place", async () =>
                {
                    CloseMenu();
                    var r = await Task.Run(() => SaveBackup.Restore(target, v));
                    Note(r.Message);
                }))))).ToArray());
    }

    private async Task BackupAsync(Item item)
    {
        var target = item.Target;
        if (item.Game != null) await SaveFinder.PrepareAsync(App.Library.Games.ToList(), App.Settings.Saves.UseList);
        var r = await Task.Run(() => SaveBackup.Backup(target, "manuel"));
        Note(r.Message);
        if (Current == item) ShowCurrent();
    }

    private void OpenExitMenu() => OpenMenu("Mode canapé", "", null,
        ("", "Revenir aux jeux", CloseMenu),
        ("", "Retour à AstraHub", () => { Close(); App.ShowMain(); }),
        ("", "Mettre le PC en veille", () => OpenMenu("Mettre le PC en veille ?", "Les jeux en cours restent ouverts.", OpenExitMenu,
            ("", "Annuler", OpenExitMenu),
            ("", "Mettre en veille", () => { CloseMenu(); System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); }))));

    // ───────────── Lancement ─────────────
    private bool _started;
    private string _playing = "";

    private async Task PlayAsync(GameCopy? copy)
    {
        if (_launching || Current is not { } item) return;
        _launching = true;
        _started = false;
        _playing = item.Name;
        LaunchText.Text = item.Name;
        LaunchSub.Text = "Lancement…";
        LaunchLayer.Visibility = Visibility.Visible;
        LaunchLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        bool ok;
        try
        {
            if (item.Game is { } game) ok = await App.Launcher.LaunchAsync(game);
            else
            {
                var emu = item.Emu!;
                copy ??= emu.PlayCopy();
                if (copy == null) ok = false;
                else
                {
                    var chosen = copy;
                    ok = await EmulatorsView.LaunchAsync(chosen.Emulator, chosen.Rom, emu.Title, (started, duration) =>
                        Dispatcher.BeginInvoke(() => { EmuLibrary.RecordResult(emu, chosen, started, duration); emu.RefreshPlayed(); }));
                    if (ok) EmuLibrary.RecordPlay(emu, chosen);
                }
            }
        }
        catch (Exception ex) { Log.Error("Mode canapé : lancement", ex); Note("Lancement impossible : " + ex.Message); ok = false; }
        if (!ok) { EndLaunch(); return; }
        item.Last = DateTime.Now;
        // Jeu sans suivi possible (raccourci) ou très lent : l'écran de lancement ne reste pas bloqué.
        await Task.Delay(TimeSpan.FromSeconds(60));
        if (_launching && !_started && IsActive) EndLaunch();
    }

    private void EndLaunch()
    {
        _launching = false;
        LaunchLayer.Visibility = Visibility.Collapsed;
        if (Current != null) ShowCurrent();
    }

    private void OnStatus(Game g, string message) => Dispatcher.BeginInvoke(() => { if (_launching) LaunchSub.Text = message; else if (IsActive) Note(message); });
    private void OnGameStarted(Game g) => Dispatcher.BeginInvoke(() => { _started = true; LaunchSub.Text = "En cours · B ou Échap pour revenir aux jeux"; });

    private void OnGameFinished(Game g, bool started, TimeSpan duration) => Dispatcher.BeginInvoke(() =>
    {
        EndLaunch();
        if (started) { BuildShelves(); Front(); }
        else Note($"{_playing} n'a pas démarré.");
    });

    private void Play_Click(object sender, RoutedEventArgs e) => _ = PlayAsync(null);

    private void Note(string message)
    {
        NoteText.Text = message;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(4800))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(5200))));
        NoteBox.BeginAnimation(OpacityProperty, fade);
    }
}
