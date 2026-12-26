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
    private sealed record Shelf(string Name, List<Item> Items, ConsoleDef? Console = null);
    /// <summary>Les trois onglets du haut. « Consoles » regroupe une étagère par console, choisie dans sa rangée de pastilles.</summary>
    private const string Resume = "Reprendre", PcGames = "Jeux PC", ConsolesTab = "Consoles";

    private const double CoverHeight = 232, RowLeft = 96;
    /// <summary>Place d'une jaquette dans le bandeau d'une console (plus large pour les menus à tuiles carrées ou rondes).</summary>
    private double Slot => _theme?.Slot ?? 186;

    private readonly Gamepad _pad = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(5) };
    /// <summary>Lecture de la manette à 60 Hz, sans forcer WPF à tout redessiner à chaque image de l'écran.</summary>
    /// <summary>Manette lue lentement quand le mode canapé n'est pas devant (une partie est en cours) : seulement pour suivre les boutons tenus.</summary>
    private readonly DispatcherTimer _input = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(100) };
    /// <summary>Images par seconde des animations du mode canapé, réglées sur l'écran (l'application en reste à 60 ailleurs).</summary>
    private int _rate = 60;
    private bool _fast;
    private long _lastFrame;
    /// <summary>Horloge invisible (dans la fenêtre : hors de l'arbre visuel, WPF n'en tient pas compte) : tant que le mode canapé
    /// est devant, l'image est redessinée à la fréquence de l'écran, y compris le balancement de la boîte au repos.</summary>
    private readonly System.Windows.Shapes.Rectangle _beat = new() { Width = 1, Height = 1, Fill = Brushes.Transparent, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private List<Shelf> _shelves = new();
    private readonly Dictionary<string, int> _positions = new();   // dernier jeu regardé de chaque étagère
    private int _shelf;
    private int _index;
    private readonly Dictionary<int, FrameworkElement> _visuals = new();
    private List<EmuGame> _emu = new();
    /// <summary>Détails du jeu choisi (sauvegarde, mise à jour, émulateur choisi…), montrés dans son menu (Y) plutôt qu'à l'écran.</summary>
    private readonly List<string> _details = new();
    /// <summary>Couleurs d'accent du mode canapé : celles du thème, ou celles de la jaquette du jeu choisi.</summary>
    private (Color, Color) _accent;
    private LinearGradientBrush? _accentBrush;
    private readonly Dictionary<string, (Color, Color)?> _tints = new();
    /// <summary>Dernière action (manette, clavier, souris), pour l'écran de veille.</summary>
    private long _lastInput = Environment.TickCount64;
    private bool _emuLoaded, _sheet;
    private Item? Current => _shelf < _shelves.Count && _index < _shelves[_shelf].Items.Count ? _shelves[_shelf].Items[_index] : null;
    private bool _launching;
    private Point _mouse;
    private int _mouseIdle;

    public static CouchWindow? Instance { get; private set; }

    /// <summary>Ouvre le mode canapé sur l'écran de la fenêtre principale, ou le remet devant.</summary>
    public static void Open()
    {
        AstraHub.MainWindow.WakeEngine();   // avant sa création : ses surfaces ne doivent jamais être recréées ensuite
        if (Instance == null) { Instance = new CouchWindow(); Instance.Show(); }
        Instance.Front();
    }

    public CouchWindow()
    {
        InitializeComponent();
        SizeBox();
        _scene = new SceneWindow(() => Dispatcher.BeginInvoke(Reveal), () => Dispatcher.BeginInvoke(() => { EndBoot(false); ShowScene(); }), () => Dispatcher.BeginInvoke(() => EndBoot(true)));
        new WindowInteropHelper(this).Owner = _scene.Handle;   // toujours juste devant son fond animé
        SetAccent(ThemeAccent(), false);
        Root.PreviewMouseDown += SkipBoot;
        Band.PreviewMouseDown += SkipBoot;
        Root.Children.Add(_beat);   // hors du calque reflété : son battement le ferait redessiner à chaque image
        _aheadCount = Ahead.Children.Count;
        SourceInitialized += (_, _) => { CouchScreen.Clear(this); CoverScreen(); };
        Loaded += async (_, _) =>
        {
            StoryReader.Refresh();
            _input.Tick += (_, _) => _pad.Poll(IsActive);
            Fast(IsActive);
            if (!_fast) _input.Start();
            _clock.Tick += (_, _) => Tick();
            _clock.Start();
            Tick();
            BuildShelves();
            PlayIntro();
            UiSounds.Warm();
            if (App.Settings.Couch is { ConsoleMenus: true, ConsoleBoot: true }) _ = Task.Run(() => { Ps2Opening.Load(); Ps3Opening.Load(); });   // prêt d'avance, pas à l'arrivée sur la console
            if (App.Settings.Couch.PauseMedia) _ = PauseMedia();
            await LoadEmuAsync();
        };
        Closed += (_, _) =>
        {
            Fast(false);
            _ = MediaPause.ResumeAsync();
            FullscreenApps.Restore();
            _input.Stop();
            _clock.Stop();
            App.Launcher.Status -= OnStatus;
            PadBattery.Changed -= ShowPadPower;
            PadBattery.WentLow -= OnPadLow;
            App.Launcher.GameStarted -= OnGameStarted;
            App.Launcher.Finished -= OnGameFinished;
            if (Instance == this) Instance = null;
            FollowStory(null);
            Ambience.Set(null);
            UiSounds.Done();
            _tiles.Close();
            Spare();
            _scene.Stop();
            Dispatcher.BeginInvoke(_scene.Dispose);   // une fois cette fenêtre détruite
            Mouse.OverrideCursor = null;
            App.UpdateMonitoring();
            if (!UpdateService.Playing) App.Shell?.Aside.Return();
            App.Shell?.AfterCouch();
        };
        Activated += (_, _) => { if (IsLoaded) Fast(true); App.UpdateMonitoring(); if (_launching && _started) EndLaunch(); WakeUp(); UpdateAmbience(); };
        StateChanged += (_, _) => _scene.Show(WindowState != WindowState.Minimized);
        IsVisibleChanged += (_, _) => _scene.Show(IsVisible);
        Deactivated += (_, _) => { StopSaver(); if (IsLoaded) Fast(false); App.UpdateMonitoring(); Mouse.OverrideCursor = null; UpdateAmbience(); _scene.Paused = true; };
        _pad.Pressed += OnPad;
        // Manette toujours affichée : estompée quand aucune n'est connectée.
        GlyphLB.MouseLeftButtonDown += (_, _) => SwitchMain(-1);
        GlyphRB.MouseLeftButtonDown += (_, _) => SwitchMain(1);
        _pad.KindChanged += () => { PadIcon.Opacity = _pad.Kind.Length > 0 ? 1 : 0.35; ShowLegend(); ShowHomePad(); TrophyLegend(); };
        PadIcon.ToolTip = "Manette";
        PadBattery.Changed += ShowPadPower;
        PadBattery.WentLow += OnPadLow;
        ShowPadPower();
        App.Launcher.Status += OnStatus;
        App.Launcher.GameStarted += OnGameStarted;
        App.Launcher.Finished += OnGameFinished;
        PreviewKeyDown += OnKey;
        Listen(this);
        Header.MouseLeave += (_, _) => LeaveConsoleRow();
        ConsoleRow.MouseLeave += (_, _) => LeaveConsoleRow();
        ShowLegend();
    }

    // ───────────── Fenêtre ─────────────
    /// <summary>Molette, pointeur et réveil de l'écran de veille, dans les deux fenêtres du mode canapé.</summary>
    private void Listen(Window window)
    {
        window.MouseWheel += (_, e) => { if (Woke()) return; if (MenuOpen) return; if (_trophies != null) TrophyMove(e.Delta < 0 ? 1 : -1); else Move(e.Delta < 0 ? 1 : -1); };
        window.MouseMove += (_, e) => { var p = e.GetPosition(Root); if ((p - _mouse).Length > 4) { _mouse = p; _mouseIdle = 0; Mouse.OverrideCursor = null; Woke(); } };
        window.PreviewMouseDown += (_, e) => { if (Woke()) e.Handled = true; };
    }

    private CouchScreen? _screen;
    private System.Drawing.Rectangle _bounds;
    private double _scale = 1;

    /// <summary>
    /// Élément gardé en texture, à la résolution de l'écran : ses textes, contours et dégradés ne sont plus recalculés à chaque
    /// image tant que lui-même ne change pas, même s'il glisse, grossit ou s'estompe.
    /// </summary>
    private void Still(UIElement element, double zoom = 1) => element.CacheMode = new BitmapCache(_scale * zoom);

    private int _aheadCount;

    /// <summary>Ce qui passe par-dessus le bandeau (menu, lancement, intro, veille, fiche) est reflété en bas, sinon rien ne l'est.</summary>
    private void Reflect()
    {
        if (_screen != null) _screen.Covered = _sheet || MenuLayer.IsVisible || LaunchLayer.IsVisible || Ahead.Children.Count > _aheadCount;
    }

    /// <summary>Sans CouchScreen (contenu affiché dans une autre fenêtre) : Root suit simplement la place disponible.</summary>
    private void Host_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_screen != null) return;
        Root.Width = Host.ActualWidth;
        Root.Height = Host.ActualHeight;
    }

    /// <summary>Là où les fenêtres du mode canapé ne dessinent rien, on voit celle de derrière (fond animé des consoles).</summary>
    private bool SeeThrough(bool on)
    {
        if (on == _clear) return true;
        if (_screen == null) return false;
        foreach (var window in new[] { this, _screen.Low })
        {
            if (!SceneWindow.SeeThrough(new WindowInteropHelper(window).Handle, on) && on) return false;
        }
        _clear = on;
        return true;
    }

    /// <summary>Tout l'écran qui contient la fenêtre principale (pixels réels, quelle que soit l'échelle de chaque écran).</summary>
    private void CoverScreen()
    {
        var main = App.Shell;
        IntPtr reference = main != null ? new WindowInteropHelper(main).Handle : new WindowInteropHelper(this).Handle;
        var screen = System.Windows.Forms.Screen.FromHandle(reference);
        var bounds = screen.Bounds;
        _rate = Rate(Screens.CurrentHz(screen.DeviceName));
        Box.MaxRate = _rate;
        if (_screen == null)
        {
            _screen = new CouchScreen(this, Root, Band, Deck, Ahead) { DeckOn = _deckOn };
            BandBack.Visibility = BackDeck.Visibility = Visibility.Visible;
            Listen(_screen.Low);
            Listen(_screen.Deck);
        }
        _screen.Place(bounds);
        _bounds = bounds;
        _scene.Place(bounds, CouchScreen.CutOf(bounds), _rate);
        _scale = Math.Min(Root.Width / 1920, Root.Height / 1080) * VisualTreeHelper.GetDpi(this).DpiScaleX;
        GlassLight.Density = _scale;
        _ = Task.Run(() => GlassLight.Prepare(ReelWidth * ReelRaise, ReelHeight * ReelRaise, ReelRound * ReelRaise));
        foreach (var still in new UIElement[] { Info, LeadName, LeadMeta, LeadPlay, Tabs, ConsoleTabs, Legend, Keys, Count, Sheet, HomeName }) Still(still);
    }

    /// <summary>Fréquence des animations : celle de l'écran (mesuré sur 280 Hz : une image toutes les 3,6 ms, sans à-coup ; la moitié, 140, donne une cadence irrégulière).</summary>
    public static int Rate(int hz) => hz < 50 ? 60 : Math.Min(hz, 500);

    private void Front()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        _screen?.Order();
        if (!IsActive && !Native.ToFront(new WindowInteropHelper(this).Handle)) Log.Info("Mode canapé : Windows a gardé une autre application devant.");
        Focus();
    }

    // ───────────── Surveillance des à-coups ─────────────
    // Tant que le mode canapé est devant : une image en retard (plus de 25 ms et plus de 4 rafraîchissements) est comptée,
    // avec ce qui occupait le fil d'interface (opérations de plus de 12 ms) et les nettoyages mémoire de .NET. Un résumé
    // va dans le journal toutes les 5 s, seulement s'il y a eu un à-coup : de quoi trouver la cause exacte chez l'utilisateur.
    private static readonly System.Reflection.FieldInfo? OpMethod = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    private static readonly System.Reflection.FieldInfo? OpArgs = typeof(DispatcherOperation).GetField("_args", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    private readonly Dictionary<DispatcherOperation, long> _ops = new();
    private readonly Dictionary<string, (int Count, double Worst)> _slowOps = new();
    private int _hitches, _reports, _gc2;
    private double _worstGap;
    private TimeSpan _gcPause;
    private bool _watching;

    private void Watch(bool on)
    {
        if (on == _watching) return;
        _watching = on;
        var hooks = Dispatcher.Hooks;
        if (on)
        {
            hooks.OperationStarted += OpStarted;
            hooks.OperationCompleted += OpEnded;
            hooks.OperationAborted += OpEnded;
            Reset();
        }
        else
        {
            hooks.OperationStarted -= OpStarted;
            hooks.OperationCompleted -= OpEnded;
            hooks.OperationAborted -= OpEnded;
            Report();
            _ops.Clear();
        }
    }

    private void OpStarted(object? sender, DispatcherHookEventArgs e) => _ops[e.Operation] = System.Diagnostics.Stopwatch.GetTimestamp();

    private void OpEnded(object? sender, DispatcherHookEventArgs e)
    {
        if (!_ops.Remove(e.Operation, out long start)) return;
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ms < 12) return;
        string what = OpName(e.Operation);
        _slowOps[what] = _slowOps.TryGetValue(what, out var seen) ? (seen.Count + 1, Math.Max(seen.Worst, ms)) : (1, ms);
    }

    /// <summary>Nom lisible d'une opération : la méthode du code d'AstraHub (« ShowCurrent », « LoadEmuAsync »…) ou le rendu de WPF.</summary>
    private static string OpName(DispatcherOperation op)
    {
        try
        {
            if (OpMethod?.GetValue(op) is not Delegate d) return op.Priority.ToString();
            // Suite d'un « await » reprise sur l'interface : le vrai code est la suite transportée par l'opération.
            if (d.Method.DeclaringType?.Namespace == "System.Threading.Tasks" && OpArgs?.GetValue(op) is Delegate next) d = next;
            string name = d.Method.Name;
            // Tâche asynchrone : le nom est celui de la méthode async (type de sa machine à états).
            if (d.Target != null && d.Target.GetType().IsGenericType && d.Target.GetType().GetGenericArguments().LastOrDefault() is { } machine) name = machine.Name;
            else if (d.Method.DeclaringType != null && !d.Method.DeclaringType.Name.StartsWith("<")) name = d.Method.DeclaringType.Name + "." + name;
            var inner = System.Text.RegularExpressions.Regex.Match(name, @"<(\w+)>");
            return inner.Success ? inner.Groups[1].Value : name;
        }
        catch { return op.Priority.ToString(); }
    }

    private void Gap(double ms)
    {
        if (ms < 25 || ms < 4000.0 / _rate) return;
        _hitches++;
        _worstGap = Math.Max(_worstGap, ms);
    }

    private void Reset()
    {
        _hitches = 0;
        _worstGap = 0;
        _slowOps.Clear();
        _gc2 = GC.CollectionCount(2);
        _gcPause = GC.GetTotalPauseDuration();
    }

    private void Report()
    {
        if (!_watching && _hitches == 0) return;
        if (_hitches > 0 && _reports < 40)
        {
            _reports++;
            int gc = GC.CollectionCount(2) - _gc2;
            double pause = (GC.GetTotalPauseDuration() - _gcPause).TotalMilliseconds;
            string ops = _slowOps.Count == 0 ? "aucune opération longue sur le fil d'interface"
                : "fil d'interface occupé par " + string.Join(", ", _slowOps.OrderByDescending(x => x.Value.Worst).Take(5).Select(x => $"{x.Key} ({x.Value.Count}×, jusqu'à {x.Value.Worst:0} ms)"));
            Log.Info($"Mode canapé, à-coups : {_hitches} image(s) en retard (pire {_worstGap:0} ms, écran {_rate} Hz) ; {ops} ; nettoyage mémoire : {gc} complet(s), {pause:0} ms de pause au total.");
        }
        Reset();
    }

    private void Tick()
    {
        Clock.Text = DateTime.Now.ToString("HH:mm");
        if (_saverClock != null) _saverClock.Text = Clock.Text;
        Report();
        int idle = App.Settings.Couch.SaverMinutes;
        if (idle > 0 && _saver == null && IsActive && !_launching && _intro == null && _boot == null && !_sheet && _album == null && _trophies == null && !MenuOpen
            && Environment.TickCount64 - _lastInput > idle * 60_000L) StartSaver();
        if (IsActive && ++_mouseIdle >= 1) Mouse.OverrideCursor = Cursors.None;
    }

    /// <summary>
    /// Devant : manette lue à chaque image affichée (un minuteur de 16 ms en met 26 en moyenne et jusqu'à 43 sous Windows),
    /// et horloge des animations à la fréquence de l'écran. Derrière (partie en cours) : rien n'est redessiné, lecture lente.
    /// </summary>
    private void Fast(bool on)
    {
        if (on == _fast) return;
        _fast = on;
        if (on)
        {
            _input.Stop();
            _lastFrame = 0;
            CompositionTarget.Rendering += OnFrame;
            Watch(true);
            if (App.Settings.Couch.Priority) CouchBoost.Set(true);
            _beat.Loop(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever }));
        }
        else
        {
            CompositionTarget.Rendering -= OnFrame;
            Watch(false);
            CouchBoost.Set(false);
            _beat.Loop(OpacityProperty, null);
            if (IsLoaded) _input.Start();
        }
    }

    private T F<T>(T timeline) where T : Timeline
    {
        Timeline.SetDesiredFrameRate(timeline, _rate);
        return timeline;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt = _lastFrame == 0 ? 1 / 60.0 : (now - _lastFrame) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (dt < 0.5 / _rate) return;   // même image annoncée deux fois
        if (_lastFrame != 0) Gap(dt * 1000);
        _lastFrame = now;
        Reflect();
        _pad.Poll(IsActive);
        _scene.Paused = !IsActive || _saver != null || LaunchLayer.Visibility == Visibility.Visible;
        if (!IsActive || MenuOpen) return;
        // Vitesse réglée sur le temps écoulé : la boîte tourne aussi vite à 60 qu'à 280 images par seconde.
        double f = Math.Min(dt * 60, 4);
        if (_pad.RightX != 0) Box.SpinBy(_pad.RightX * 3.2 * f);
        if (_pad.RightY != 0) Box.PitchBy(_pad.RightY * 1.6 * f);
    }

    // ───────────── Jeux ─────────────
    private async Task LoadEmuAsync()
    {
        if (App.Settings.Emulators.Count == 0) { _emuLoaded = true; return; }
        try
        {
            var games = await EmuLibrary.ScanAsync(App.Settings.Emulators.ToList());
            await Task.Run(() => { foreach (var g in games) g.Warm(); });   // jaquettes décodées hors du fil d'interface
            if (Instance != this) return;
            foreach (var g in games) { g.Prepare(); await Dispatcher.Yield(DispatcherPriority.Background); if (Instance != this) return; }
            _emu = games;
            _emuLoaded = true;
            BuildShelves();
            foreach (var g in games.Where(g => !g.HasArt).ToList()) { if (Instance != this) return; await g.ResolveAsync(); }
        }
        catch (Exception ex) { Log.Error("Mode canapé : jeux d'émulateurs", ex); _emuLoaded = true; }
    }

    private void BuildShelves()
    {
        string? keep = Current?.Key, name = _shelf < _shelves.Count ? _shelves[_shelf].Name : null;
        var emulators = App.Settings.Emulators.Select(x => x.ExePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pc = App.Library.Games.Where(g => !g.Hidden && !emulators.Contains(g.ExePath)).Select(g => new Item { Game = g, Last = App.Play.LastPlayed("pc:" + g.Id) ?? default })
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var shelves = new List<Shelf>();
        var consoles = EmuLibrary.Shelves(_emu).Select(s => new Shelf(s.Console.Name, s.Games.Select(g => new Item { Emu = g, Last = App.Play.LastPlayed("emu:" + g.Key) ?? default }).ToList(), s.Console)).ToList();
        var emuItems = consoles.SelectMany(c => c.Items).ToList();
        List<Item> Recent(IEnumerable<Item> items) => items.Where(i => i.Last != default).OrderByDescending(i => i.Last).Take(14).ToList();
        // Trois onglets (LB / RB) : les reprises, les jeux PC (Steam compris), puis « Consoles » avec une étagère par console.
        // Haut / bas parcourent tout dans l'ordre, consoles comprises.
        var recent = Recent(pc.Concat(emuItems));
        if (recent.Count > 0) shelves.Add(new Shelf(Resume, recent));
        if (pc.Count > 0) shelves.Add(new Shelf(PcGames, pc));
        shelves.AddRange(consoles);
        _shelves = shelves;
        Empty.Visibility = shelves.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = !_emuLoaded ? "Lecture de vos jeux…"
            : "Aucun jeu pour l'instant.\nOuvrez le menu rapide (Start, ou Tab au clavier) pour chercher vos émulateurs sur ce PC.";
        int shelf = Math.Max(0, shelves.FindIndex(s => s.Name == name));
        int index = keep == null || shelves.Count == 0 ? 0 : Math.Max(0, shelves[shelf].Items.FindIndex(i => i.Key == keep));
        GoTo(shelf, index, true);
    }

    private void GoTo(int shelf, int index, bool rebuild)
    {
        if (_shelves.Count == 0)
        {
            Tabs.Children.Clear();
            ClearCovers();
            Position.Text = "";
            Count.Text = "";
            TabRow.Visibility = Visibility.Collapsed;
            _tabNames = "";
            ApplyTheme();
            HomeLayout();
            ShowDeck();
            ShowArt(null);
            return;
        }
        TabRow.Visibility = Visibility.Visible;
        _shelf = Math.Clamp(shelf, 0, _shelves.Count - 1);
        _index = Math.Clamp(index, 0, _shelves[_shelf].Items.Count - 1);
        _positions[_shelves[_shelf].Name] = _index;
        if (rebuild)
        {
            ApplyTheme();
            if (_shelves[_shelf].Console == null) _consoleHover = false;   // un autre onglet : la rangée des consoles se ferme tout de suite
            ShowTabs();
            ClearCovers();
            FocusTiles(quiet: true);
            HomeLayout();
            _homeFirst = 0;
            ShowDeck();
            RailShift.BeginAnimation(TranslateTransform.XProperty, null);
            RailShift.X = TargetShift();
            if (!Wide) Rail.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))));
        }
        else if (Wide) RailShift.BeginAnimation(TranslateTransform.XProperty, To(TargetShift(), 460));
        else RailShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(TargetShift(), TimeSpan.FromMilliseconds(Home ? 180 : 260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));
        ShowStrip();
        if (rebuild && Wide && _arriving) EnterReel();
        ShowCurrent();
    }

    private void ClearCovers()
    {
        foreach (var v in _visuals.Values) (v.Parent as Panel)?.Children.Remove(v);
        _visuals.Clear();
        _reelOf = null;
        _raised = null;
        _hovered = null;
    }

    /// <summary>Le jeu choisi reste à la même place, le précédent entier à sa gauche ; le bandeau défile dessous (sur la Switch, c'est le contour qui avance).</summary>
    private double TargetShift() => Home ? HomeTarget() : Wide ? ReelTarget() : -Math.Max(0, _index - 2) * Slot;

    private bool InConsoles => _shelf < _shelves.Count && _shelves[_shelf].Console != null;
    private string? _lastConsole;
    private bool _consoleHover;

    /// <summary>Onglets du haut : nom et étagère visée (pour « Consoles », la dernière console regardée).</summary>
    private List<(string Name, int Shelf)> MainTabs()
    {
        var tabs = new List<(string, int)>();
        int resume = _shelves.FindIndex(s => s.Name == Resume && s.Console == null), pc = _shelves.FindIndex(s => s.Name == PcGames && s.Console == null);
        int first = _shelves.FindIndex(s => s.Console != null);
        if (resume >= 0) tabs.Add((Resume, resume));
        if (pc >= 0) tabs.Add((PcGames, pc));
        if (first >= 0)
        {
            int last = _lastConsole == null ? -1 : _shelves.FindIndex(s => s.Console != null && s.Name == _lastConsole);
            tabs.Add((ConsolesTab, last >= 0 ? last : first));
        }
        return tabs;
    }

    private int MainIndex() { var tabs = MainTabs(); return InConsoles ? tabs.Count - 1 : Math.Max(0, tabs.FindIndex(t => t.Shelf == _shelf)); }

    /// <summary>LB / RB : onglet du haut précédent ou suivant.</summary>
    private void SwitchMain(int delta)
    {
        var tabs = MainTabs();
        if (tabs.Count == 0) return;
        Tap(delta < 0 ? GlyphLB : GlyphRB);
        SwitchShelf(tabs[(MainIndex() + delta + tabs.Count) % tabs.Count].Shelf, delta);
    }

    /// <summary>LT / RT dans « Consoles » : console précédente ou suivante.</summary>
    private void SwitchConsole(int delta)
    {
        if (!InConsoles) return;
        var all = Enumerable.Range(0, _shelves.Count).Where(i => _shelves[i].Console != null).ToList();
        int k = all.IndexOf(_shelf);
        SwitchShelf(all[(k + delta + all.Count) % all.Count], delta);
    }

    // ───────────── Ouverture ─────────────
    private Grid? _intro;
    private readonly List<(UIElement Element, DependencyProperty Property)> _revealed = new();
    private const double RevealAt = 1.8;

    /// <summary>
    /// Ouverture : un orage. Deux lueurs lointaines, puis la foudre (tracé brisé et ramifié, différent à chaque ouverture) frappe
    /// la pointe de l'éclair du logo, qui s'allume chauffé à blanc puis refroidit ; ensuite l'écran se dévoile (en-tête, jeu choisi,
    /// boîte, jaquettes une à une). Un bouton, une touche ou un clic passe directement à la fin.
    /// </summary>
    private void PlayIntro()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation Anim(double from, double to, double at, double length, IEasingFunction? e = null) =>
            F(new DoubleAnimation(from, to, TimeSpan.FromSeconds(length)) { BeginTime = TimeSpan.FromSeconds(at), EasingFunction = e ?? ease, FillBehavior = FillBehavior.HoldEnd });
        // Suite de valeurs (temps en secondes depuis le début de l'intro, valeur) : flashs et scintillements de l'orage.
        DoubleAnimationUsingKeyFrames Keys(params (double At, double Value)[] keys)
        {
            var k = F(new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd });
            foreach (var (t, v) in keys) k.KeyFrames.Add(new EasingDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t)), ease));
            return k;
        }
        var accent = ((SolidColorBrush)FindResource("Accent")).Color;
        var accent2 = ((SolidColorBrush)FindResource("Accent2")).Color;

        var stage = new Grid { Width = 1920, Height = 1080 };
        System.Windows.Shapes.Ellipse Round(double size, Brush? fill, Brush? stroke, double thickness)
        {
            var e = new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = fill, Stroke = stroke, StrokeThickness = thickness, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.2, 0.2), Opacity = 0, IsHitTestVisible = false };
            stage.Children.Add(e);
            return e;
        }

        // ── Le ciel : lueurs lointaines puis éclair de l'impact, venues d'en haut ──
        var skyBrush = new RadialGradientBrush { Center = new Point(0.5, 0.0), GradientOrigin = new Point(0.5, 0.0), RadiusX = 0.85, RadiusY = 1.1 };
        skyBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 0xE8, 0xEC, 0xFF), 0));
        skyBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, accent.R, accent.G, accent.B), 0.45));
        skyBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent2.R, accent2.G, accent2.B), 1));
        var sky = new System.Windows.Shapes.Rectangle { Fill = skyBrush, Opacity = 0, IsHitTestVisible = false };
        stage.Children.Add(sky);

        var glow = new RadialGradientBrush();
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0xC0, accent.R, accent.G, accent.B), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x50, accent2.R, accent2.G, accent2.B), 0.45));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent2.R, accent2.G, accent2.B), 1));
        var burst = Round(560, glow, null, 0);
        var ring = Round(300, null, (Brush)FindResource("AccentGradient"), 3);
        var ring2 = Round(300, null, new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), 1.5);

        // ── Le logo : le carré, et son éclair dessiné à part pour pouvoir le chauffer à blanc ──
        const double logoSize = 156;
        var logoArt = new Canvas { Width = 100, Height = 100 };
        logoArt.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("F0 M24,0 H76 A24,24 0 0 1 100,24 V76 A24,24 0 0 1 76,100 H24 A24,24 0 0 1 0,76 V24 A24,24 0 0 1 24,0 Z M58,14 L27,56 L47,56 L41,86 L73,43 L53,43 Z"),
            Fill = (Brush)FindResource("AccentGradient"),
        });
        var hotBolt = new System.Windows.Shapes.Path { Data = Geometry.Parse("M58,14 L27,56 L47,56 L41,86 L73,43 L53,43 Z"), Fill = Brushes.White, Opacity = 0 };
        logoArt.Children.Add(hotBolt);
        var logo = new Viewbox
        {
            Width = logoSize, Height = logoSize, Stretch = Stretch.Fill, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), Child = logoArt,
            Effect = new DropShadowEffect { Color = accent, BlurRadius = 60, ShadowDepth = 0, Opacity = 0.9 },
        };
        var logoScale = new ScaleTransform(1.1, 1.1);
        logo.RenderTransform = logoScale;
        stage.Children.Add(logo);

        // ── La foudre : un tracé brisé du haut de l'écran jusqu'à la pointe de l'éclair du logo, différent à chaque ouverture ──
        var rnd = new Random();
        var strike = new Point(960 - logoSize / 2 + 0.58 * logoSize, 540 - logoSize / 2 + 0.14 * logoSize);
        var from = new Point(strike.X + rnd.Next(-260, 260), -30);
        List<Point> Jag(Point a, Point b, double spread, int depth)
        {
            var points = new List<Point> { a, b };
            for (int level = 0; level < depth; level++, spread *= 0.52)
            {
                var next = new List<Point> { points[0] };
                for (int i = 1; i < points.Count; i++)
                {
                    var (p, q) = (points[i - 1], points[i]);
                    double dx = q.X - p.X, dy = q.Y - p.Y, len = Math.Sqrt(dx * dx + dy * dy);
                    double off = (rnd.NextDouble() * 2 - 1) * spread;   // décalage de travers : l'éclair zigzague sans remonter
                    next.Add(new Point((p.X + q.X) / 2 - dy / len * off, (p.Y + q.Y) / 2 + dx / len * off));
                    next.Add(q);
                }
                points = next;
            }
            return points;
        }
        PathFigure Line(List<Point> points) => new(points[0], points.Skip(1).Select(p => (PathSegment)new LineSegment(p, true)), false);
        var main = Jag(from, strike, 120, 6);
        var trunk = new PathGeometry { Figures = { Line(main) } };
        var twigs = new PathGeometry();
        foreach (double where in new[] { 0.15 + rnd.NextDouble() * 0.15, 0.4 + rnd.NextDouble() * 0.12 })
        {
            // Les branches s'arrêtent avant le logo : seule la foudre principale le touche.
            var start = main[(int)(where * (main.Count - 1))];
            double side = rnd.Next(2) == 0 ? -1 : 1, reach = 90 + rnd.Next(110);
            double down = Math.Min(reach * (0.9 + rnd.NextDouble() * 0.6), strike.Y - 90 - start.Y);
            if (down < 30) continue;
            twigs.Figures.Add(Line(Jag(start, new Point(start.X + side * reach, start.Y + down), 38, 4)));
        }
        trunk.Freeze();
        twigs.Freeze();
        System.Windows.Shapes.Path Stroke(Geometry g, Brush brush, double thickness, double blur = 0) => new()
        {
            Data = g, Stroke = brush, StrokeThickness = thickness, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Effect = blur > 0 ? new BlurEffect { Radius = blur } : null,
        };
        var halo = new SolidColorBrush(Color.FromArgb(0xB0, accent.R, accent.G, accent.B));
        var bolt = new Canvas { Width = 1920, Height = 1080, IsHitTestVisible = false, Opacity = 0 };
        bolt.Children.Add(Stroke(twigs, halo, 7, 10));
        bolt.Children.Add(Stroke(twigs, new SolidColorBrush(Color.FromArgb(0xC8, 0xF4, 0xF6, 0xFF)), 1.3));
        bolt.Children.Add(Stroke(trunk, halo, 16, 16));
        bolt.Children.Add(Stroke(trunk, new SolidColorBrush(Color.FromArgb(0xF0, 0xE6, 0xEA, 0xFF)), 4.5, 3));
        bolt.Children.Add(Stroke(trunk, Brushes.White, 2.2));
        // La foudre descend en un éclair (80 ms) : elle se dévoile de haut en bas.
        var reveal = new RectangleGeometry(new Rect(0, 0, 1920, 0));
        bolt.Clip = reveal;
        stage.Children.Add(bolt);

        // Éclat blanc de l'impact, plein écran, très bref.
        var flash = new System.Windows.Shapes.Rectangle { Fill = new SolidColorBrush(Color.FromRgb(0xDD, 0xE4, 0xFF)), Opacity = 0, IsHitTestVisible = false };
        stage.Children.Add(flash);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 300, 0, 0), Opacity = 0, RenderTransform = new TranslateTransform(0, 24) };
        words.Children.Add(new TextBlock { Text = "AstraHub", FontSize = 66, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.White });
        var tagline = new TextBlock { Text = "M O D E   C A N A P É", FontSize = 20, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), Opacity = 0, Foreground = new SolidColorBrush(Color.FromRgb(0xB6, 0xBD, 0xCC)) };
        words.Children.Add(tagline);
        stage.Children.Add(words);

        _intro = new Grid { Background = new SolidColorBrush(Color.FromRgb(6, 8, 13)), Children = { new Viewbox { Stretch = Stretch.Uniform, Child = stage } } };
        _intro.MouseLeftButtonDown += (_, _) => SkipIntro();
        Ahead.Children.Add(_intro);

        // 1) L'orage approche : deux lueurs lointaines dans le ciel.
        const double hit = 0.5;
        sky.BeginAnimation(OpacityProperty, Keys((0, 0), (0.12, 0), (0.15, 0.22), (0.21, 0.04), (0.25, 0.3), (0.34, 0), (hit - 0.06, 0), (hit, 0.85), (hit + 0.12, 0.3), (hit + 0.2, 0.6), (hit + 0.9, 0)));
        // 2) La foudre tombe, frappe, scintille, revient une fois (comme un vrai éclair), puis s'éteint.
        reveal.BeginAnimation(RectangleGeometry.RectProperty, F(new RectAnimation(new Rect(0, 0, 1920, 0), new Rect(0, 0, 1920, 1080), TimeSpan.FromSeconds(0.08)) { BeginTime = TimeSpan.FromSeconds(hit - 0.08), FillBehavior = FillBehavior.HoldEnd }));
        bolt.BeginAnimation(OpacityProperty, Keys((0, 0), (hit - 0.081, 0), (hit - 0.08, 1), (hit + 0.07, 1), (hit + 0.1, 0.15), (hit + 0.16, 0.95), (hit + 0.21, 0.3), (hit + 0.5, 0)));
        flash.BeginAnimation(OpacityProperty, Keys((0, 0), (hit - 0.001, 0), (hit, 0.22), (hit + 0.1, 0.03), (hit + 0.16, 0.1), (hit + 0.45, 0)));
        // 3) L'éclair du logo s'allume : chauffé à blanc à l'impact, il refroidit en laissant le logo net.
        logo.BeginAnimation(OpacityProperty, Keys((0, 0), (hit - 0.001, 0), (hit, 1)));
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            logoScale.BeginAnimation(p, Anim(1.1, 1, hit, 0.6, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 }));
        hotBolt.BeginAnimation(OpacityProperty, Keys((0, 0), (hit - 0.001, 0), (hit, 1), (hit + 0.12, 1), (hit + 0.16, 0.6), (hit + 0.2, 1), (hit + 0.95, 0)));
        foreach (var (e, at, to, length) in new[] { (burst, hit, 2.8, 1.0), (ring, hit + 0.04, 2.4, 0.85), (ring2, hit + 0.18, 3.2, 1.0) })
        {
            var scale = (ScaleTransform)e.RenderTransform;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(0.2, to, at, length));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(0.2, to, at, length));
            e.BeginAnimation(OpacityProperty, Keys((0, 0), (at - 0.001, 0), (at + 0.06, 1), (at + length, 0)));
        }
        words.BeginAnimation(OpacityProperty, Anim(0, 1, hit + 0.4, 0.45));
        ((TranslateTransform)words.RenderTransform).BeginAnimation(TranslateTransform.YProperty, Anim(24, 0, hit + 0.4, 0.55));
        tagline.BeginAnimation(OpacityProperty, Anim(0, 1, hit + 0.65, 0.45));
        var out_ = Anim(1, 0, RevealAt - 0.05, 0.45);
        out_.Completed += (_, _) => EndIntro();
        _intro.BeginAnimation(OpacityProperty, out_);

        // 4) L'écran se dévoile. Préparé juste avant : les jaquettes arrivées pendant l'éclair montent aussi.
        var cue = Anim(1, 1, 0, RevealAt - 0.12);
        cue.Completed += (_, _) => { if (_intro != null) Reveal(0.07); };
        stage.BeginAnimation(OpacityProperty, cue);
    }

    private void Reveal(double at)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        // Tenu à sa valeur de départ pendant l'attente : rien ne se montre, puis disparaît, avant d'arriver.
        DoubleAnimationBase Later(double from, double to, double delay, double length, IEasingFunction? curve = null) => From(from, to, (int)(length * 1000), curve ?? ease, (int)((at + delay) * 1000));
        void Slide(UIElement e, DependencyProperty property, double from, double to, double delay, double length)
        {
            e.BeginAnimation(property, Later(from, to, delay, length));
            _revealed.Add((e, property));
        }
        void Enter(FrameworkElement e, double dx, double dy, double delay, double length = 0.55)
        {
            // Décalage : celui de l'élément s'il en a un (le jeu choisi glisse déjà ainsi), sinon un nouveau.
            TranslateTransform? shift = e.RenderTransform as TranslateTransform;
            if (shift == null && (e.RenderTransform == null || e.RenderTransform.Value.IsIdentity && e.RenderTransform is not TransformGroup)) e.RenderTransform = shift = new TranslateTransform();
            if (shift != null && shift.IsFrozen) e.RenderTransform = shift = new TranslateTransform();
            Slide(e, OpacityProperty, 0, 1, delay, length * 0.8);
            if (shift != null) { shift.BeginAnimation(TranslateTransform.XProperty, Later(dx, 0, delay, length)); shift.BeginAnimation(TranslateTransform.YProperty, Later(dy, 0, delay, length)); }
        }
        Enter(Header, 0, -36, 0);
        Enter(Info, -70, 0, 0.16, 0.7);
        Enter(Lead, -70, 0, 0.16, 0.7);
        Enter(Keys, 0, 30, 0.5);
        Enter(Count, 0, 30, 0.5);
        Enter(Legend, 0, 30, 0.5);
        Enter(Position, 0, 30, 0.5);
        Enter(HomeLow, 0, 30, 0.5);
        if (!Wide || Current?.Emu != null) Enter(BoxHost, 0, 0, 0.22, 0.7);
        var pop = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            BoxZoom.BeginAnimation(p, Later(0.78, 1, 0.22, 0.75, pop));
        _ = Task.Delay(TimeSpan.FromSeconds(at + 0.6)).ContinueWith(_ => Dispatcher.BeginInvoke(() => Box.Shine(0)));
        _ = Task.Delay(TimeSpan.FromSeconds(at + 1)).ContinueWith(_ => Dispatcher.BeginInvoke(Sweep));
        // Les jaquettes montent une à une.
        foreach (var (index, v) in _visuals.OrderBy(x => x.Key))
        {
            double delay = 0.3 + Math.Max(0, index - _index + 1) * 0.05;
            double y0 = Canvas.GetTop(v);
            v.BeginAnimation(Canvas.TopProperty, Later(y0 + (Home ? 14 : 120), y0, delay, 0.6));
            v.BeginAnimation(OpacityProperty, Later(0, index == _index ? 1 : Dim, delay, 0.45));
        }
    }

    /// <summary>Passe directement à l'écran des jeux.</summary>
    private void SkipIntro()
    {
        if (_intro == null) return;
        foreach (var (e, p) in _revealed) e.BeginAnimation(p, null);
        foreach (var e in new UIElement[] { Header, Info, Lead, Keys, Count, Legend, Position, HomeLow }) if (e is FrameworkElement f && f.RenderTransform is TranslateTransform t) { t.BeginAnimation(TranslateTransform.XProperty, null); t.BeginAnimation(TranslateTransform.YProperty, null); }
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) BoxZoom.BeginAnimation(p, null);
        foreach (var v in _visuals.Values) v.BeginAnimation(Canvas.TopProperty, null);
        ShowStrip(true);
        var intro = _intro;
        intro.IsHitTestVisible = false;
        intro.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(180))));
        EndIntro();
    }

    private void EndIntro()
    {
        if (_intro == null) return;
        var intro = _intro;
        _intro = null;
        _revealed.Clear();
        _ = Task.Delay(250).ContinueWith(_ => Dispatcher.BeginInvoke(() => Ahead.Children.Remove(intro)));
    }

    // ───────────── Vue en grand ─────────────
    /// <summary>Agrandissement de la boîte : elle s'arrête juste au-dessus de la fenêtre du bas (la refléter coûte la moitié des images).</summary>
    private const double SheetZoom = 1.18;

    /// <summary>Boîte en grand, à tourner au stick droit, avec la fiche du jeu quand elle existe.</summary>
    private async void OpenSheet(Item item)
    {
        if (item.Emu is not { } emu) return;
        UiSounds.Play(UiSounds.Kind.Select);
        _sheet = true;
        double zoom = SheetZoom, left = -150, up = -62;
        if (Wide)
        {
            // Même taille et même place que depuis le menu d'une console ; la rangée s'estompe, puis laisse la place.
            double shape = BoxHost.Width / BoxHost.Height;
            (zoom, left, up) = (SheetZoom * BoxTall / BoxSmall, -150 - (BoxTall - BoxSmall) * shape / 2, 27);
            BareDeck(1000);
            var fade = To(0, 200);
            fade.Completed += (_, _) => { if (_sheet) ShowDeck(); };
            DeckLayer.BeginAnimation(OpacityProperty, fade);
        }
        HomeLayout();
        if (Home) { ShowBox(item); BoxHost.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)))); }
        foreach (var e in new UIElement[] { TabRow, ConsoleHost, Position }) Ease(e, 0);
        Strip.Opacity = 0;
        Strip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(200))));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BoxZoom.BeginAnimation(ScaleTransform.ScaleXProperty, F(new DoubleAnimation(zoom, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease }));
        BoxZoom.BeginAnimation(ScaleTransform.ScaleYProperty, F(new DoubleAnimation(zoom, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease }));
        BoxMove.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(up, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease }));
        BoxMove.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(left, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease }));   // à gauche de l'heure
        SheetWhere.Text = emu.Console.Name.ToUpper();
        SheetTitle.Text = emu.Title;
        SheetText.Text = "Recherche de la fiche du jeu…";
        SheetFacts.Text = "";
        Sheet.Visibility = Visibility.Visible;
        Sheet.IsHitTestVisible = true;
        Sheet.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))));
        ShowLegend();
        try
        {
            var hq = RomCovers.ResolveHqAsync(emu.Query);
            var found = RomCovers.SheetAsync(emu.Query);
            // Grande jaquette (1400 px) décodée hors du fil d'interface : 25 à 80 ms, en plein zoom de la boîte sinon.
            if (await hq is string file && _sheet && Current == item && await Task.Run(() => CoverArt.Load(file, 1400, keep: false)) is { } image && _sheet && Current == item)
                Box.Source = image;
            var sheet = await found;
            if (!_sheet || Current != item) return;
            SheetText.Text = sheet == null ? "Pas de fiche disponible pour ce jeu." : sheet.Synopsis.Length > 0 ? sheet.Synopsis : "Pas de résumé : retournez la boîte pour lire celui de la jaquette.";
            if (sheet != null)
                SheetFacts.Text = string.Join("\n", new[] { ("Développeur", sheet.Developer), ("Éditeur", sheet.Publisher), ("Sortie", sheet.Date), ("Genre", sheet.Genre), ("Joueurs", sheet.Players) }
                    .Where(x => x.Item2.Length > 0).Select(x => x.Item1 + " : " + x.Item2));
        }
        catch (Exception ex) { Log.Error("Mode canapé : fiche", ex); if (_sheet) SheetText.Text = "Fiche indisponible."; }
    }

    private void CloseSheet()
    {
        if (!_sheet) return;
        UiSounds.Play(UiSounds.Kind.Back);
        _sheet = false;
        Leave(Sheet, () => Sheet.Visibility = Visibility.Collapsed);
        HomeLayout();
        // Le titre revient à la place de la fiche : il attend qu'elle soit presque partie.
        var back = F(new DoubleAnimationUsingKeyFrames());
        foreach (var (ms, value) in new[] { (0, 0.0), (90, 0.0), (330, 1.0) }) back.KeyFrames.Add(new LinearDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        Info.BeginAnimation(OpacityProperty, back);
        Lead.BeginAnimation(OpacityProperty, back);
        if (Wide)
        {
            ShowDeck();
            BareDeck(320);
            DeckLayer.BeginAnimation(OpacityProperty, To(1, 260));
        }
        foreach (var e in new UIElement[] { TabRow, ConsoleHost, Position }) Ease(e, 1);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Strip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(1, TimeSpan.FromMilliseconds(240))));
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) BoxZoom.BeginAnimation(p, F(new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease }));
        BoxMove.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease }));
        BoxMove.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease }));
        Box.ResetView();
        ShowLegend();
    }

    /// <summary>Rangée des consoles : le logo officiel de chaque console sur une pastille sombre, son nom dessous ; la console choisie est soulignée.</summary>
    private void BuildConsoleRow()
    {
        ConsoleTabs.Children.Clear();
        FrameworkElement? chosen = null;
        for (int i = 0; i < _shelves.Count; i++)
        {
            if (_shelves[i].Console is not { } c) continue;
            int target = i;
            bool on = i == _shelf;
            Color accent = (Color)ColorConverter.ConvertFromString(c.Accent);
            static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
            var glass = Color.FromRgb(0x14, 0x18, 0x22);
            UIElement mark = ConsoleLogo(c) is { } logo
                ? new Image { Source = logo, Stretch = Stretch.Uniform, Margin = new Thickness(13, 11, 13, 11), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : new TextBlock { Text = Monogram(c), FontSize = 19, FontWeight = FontWeights.Black, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
            RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);
            var badge = new Border
            {
                Width = 120, Height = 64, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(on ? 3 : 1.5),
                Background = new LinearGradientBrush(Mix(glass, accent, on ? 0.22 : 0.12), Mix(glass, Colors.Black, 0.35), 90),
                BorderBrush = new SolidColorBrush(on ? Colors.White : Color.FromArgb(0x70, accent.R, accent.G, accent.B)),
                Child = mark,
            };
            var name = new TextBlock { Text = c.Name, FontSize = 15, FontWeight = on ? FontWeights.Bold : FontWeights.SemiBold, Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xB6)), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 7, 0, 0) };
            var line = new Border { Height = 3, Width = 34, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 5, 0, 0), Opacity = on && ThemeOf(_shelf)?.Covers != CoverStyle.Square ? 1 : 0 };   // sur la Switch, le nom du jeu est juste dessous
            line.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
            var cell = new StackPanel { Width = 136, Cursor = Cursors.Hand, Background = Brushes.Transparent, Opacity = on ? 1 : 0.72, ToolTip = _shelves[i].Items.Count == 1 ? "1 jeu" : $"{_shelves[i].Items.Count} jeux", Children = { badge, name, line } };
            cell.MouseLeftButtonDown += (_, _) => SwitchShelf(target);
            ConsoleTabs.Children.Add(cell);
            if (on) chosen = cell;
        }
        ShowConsoleRow();
        // Beaucoup de consoles : la rangée glisse pour garder la console choisie visible.
        ConsoleTabs.UpdateLayout();
        double width = ConsoleTabs.Children.Count * 136, shift = 0;
        if (chosen != null && width > ConsoleClip.MaxWidth)
        {
            double right = chosen.TranslatePoint(new Point(chosen.ActualWidth, 0), ConsoleTabs).X;
            shift = -Math.Max(0, Math.Min(width - ConsoleClip.MaxWidth, right - ConsoleClip.MaxWidth * 0.6));
        }
        ConsoleShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(shift, TimeSpan.FromMilliseconds(240))));
    }

    private static readonly Dictionary<string, BitmapImage?> ConsoleLogos = new();

    /// <summary>
    /// Logo officiel de la console, rangé dans l'application (Assets/consoles, issu de Wikimedia Commons) : rien n'est
    /// téléchargé pendant l'utilisation. Null pour une console sans logo (Arcade, consoles ajoutées à la main).
    /// </summary>
    private static BitmapImage? ConsoleLogo(ConsoleDef c)
    {
        if (ConsoleLogos.TryGetValue(c.Id, out var cached)) return cached;
        BitmapImage? image = null;
        if (!c.Id.Contains(':'))
            try
            {
                var uri = new Uri($"pack://application:,,,/AstraHub;component/Assets/consoles/{c.Id}.png");
                if (Application.GetResourceStream(uri) is { } res)
                {
                    using var stream = res.Stream;
                    image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                }
            }
            catch (IOException) { image = null; }
        return ConsoleLogos[c.Id] = image;
    }

    /// <summary>Sigle de la console quand elle n'a pas de logo.</summary>
    private static string Monogram(ConsoleDef c) => c.Id switch
    {
        "switch" => "SWITCH", "ps1" => "PS1", "ps2" => "PS2", "ps3" => "PS3", "ps4" => "PS4", "ps5" => "PS5", "psp" => "PSP", "vita" => "VITA",
        "wii" => "Wii", "gc" => "GC", "wiiu" => "Wii U", "3ds" => "3DS", "ds" => "DS", "n64" => "64", "snes" => "SNES", "nes" => "NES",
        "gb" => "GB", "gbc" => "GBC", "gba" => "GBA", "md" => "MD", "sms" => "SMS", "gg" => "GG", "dc" => "DC", "saturn" => "SAT",
        "pce" => "PCE", "xbox" => "XBOX", "x360" => "360", "arcade" => "ARC",
        _ => new string(c.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpper(w[0])).Take(3).ToArray()),
    };

    /// <summary>La rangée des consoles s'ouvre dans « Consoles », ou au survol de l'onglet à la souris ; le jeu choisi descend pour lui laisser la place.</summary>
    private void ShowConsoleRow()
    {
        bool want = ConsoleTabs.Children.Count > 0 && (InConsoles || _consoleHover);
        bool shown = ConsoleRow.Visibility == Visibility.Visible && ConsoleRow.Tag is true;
        if (want == shown) return;
        ConsoleRow.Tag = want;
        var time = TimeSpan.FromMilliseconds(want ? 220 : 140);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (want) ConsoleRow.Visibility = Visibility.Visible;
        var fade = F(new DoubleAnimation(want ? 1 : 0, time));
        if (!want) fade.Completed += (_, _) => { if (ConsoleRow.Tag is false) ConsoleRow.Visibility = Visibility.Collapsed; };
        ConsoleRow.BeginAnimation(OpacityProperty, fade);
        ConsoleRowShift.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(want ? 0 : -12, time) { EasingFunction = ease }));
        InfoShift.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(want ? 66 : 0, time) { EasingFunction = ease }));
        // Ouverte à la souris au-dessus d'un jeu PC : son logo s'efface derrière elle.
        if (Wide && !_sheet) Lead.BeginAnimation(OpacityProperty, F(new DoubleAnimation(want && !InConsoles ? 0.2 : 1, time)));
    }

    /// <summary>La souris quitte l'en-tête et la rangée : la rangée se referme (si on n'est pas dans « Consoles »).</summary>
    private async void LeaveConsoleRow()
    {
        await Task.Delay(280);
        if (Header.IsMouseOver || ConsoleRow.IsMouseOver) return;
        _consoleHover = false;
        ShowConsoleRow();
    }

    /// <param name="way">Côté d'où arrive le nouveau rayon ; 0 : d'après sa place.</param>
    private void SwitchShelf(int shelf, int way = 0)
    {
        if (_shelves.Count == 0) return;
        int wanted = shelf;
        shelf = (shelf + _shelves.Count) % _shelves.Count;
        if (shelf == _shelf) return;
        _way = Math.Sign(way != 0 ? way : wanted - _shelf);
        UiSounds.Console = ThemeOf(shelf)?.Id;
        UiSounds.Play(UiSounds.Kind.Shelf);
        _arriving = true;
        GoTo(shelf, _positions.GetValueOrDefault(_shelves[shelf].Name), true);
        _arriving = false;
    }

    private void Move(int delta)
    {
        if (_launching || _sheet || _shelves.Count == 0) return;
        int target = Math.Clamp(_index + delta, 0, _shelves[_shelf].Items.Count - 1);
        if (_homeAt >= 0) FocusTiles(quiet: true);
        if (target != _index) { _way = Math.Sign(target - _index); UiSounds.Play(_way < 0 ? UiSounds.Kind.Left : UiSounds.Kind.Move); GoTo(_shelf, target, false); }
        else if (Wide) Rebound(delta);
        else if (Home) Bump(delta, 0, (_raised?.Tag as CoverMark)?.Front);
    }

    // ───────────── Bandeau ─────────────
    /// <summary>Seules les jaquettes proches de l'écran existent : une étagère de plusieurs centaines de jeux reste fluide.</summary>
    /// <param name="all">Remettre toutes les jaquettes en place (fin d'intro) ; sinon seules l'ancienne et la nouvelle choisies s'animent.</param>
    private void ShowStrip(bool all = false)
    {
        if (_shelves.Count == 0) return;   // aucun jeu : intro passée d'un bouton
        if (Wide) { ShowReel(all); return; }
        var items = _shelves[_shelf].Items;
        int from = Math.Max(0, Home ? _homeFirst - 3 : _index - 5), to = Math.Min(items.Count - 1, Home ? _homeFirst + HomeShown + 3 : _index + 11);
        foreach (int i in _visuals.Keys.Where(i => i < from || i > to).ToList()) { Rail.Children.Remove(_visuals[i]); _visuals.Remove(i); }
        for (int i = from; i <= to; i++)
        {
            if (!_visuals.TryGetValue(i, out var v))
            {
                v = MakeCover(items[i], i);
                _visuals[i] = v;
                Rail.Children.Add(v);
            }
            bool on = i == _index && _homeAt < 0;
            if (!all && on == ReferenceEquals(v, _raised)) continue;   // déjà dans cet état
            Panel.SetZIndex(v, on ? 2 : 1);
            var scale = ScaleOf(v);
            var anim = F(new DoubleAnimation(!on ? 1 : Home ? HomeRaise : 1.13, TimeSpan.FromMilliseconds(Home ? 110 : 220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            v.BeginAnimation(OpacityProperty, F(new DoubleAnimation(on ? 1 : Dim, TimeSpan.FromMilliseconds(220))));
            (v.Tag as CoverMark)?.Show(on, F);
        }
        _raised = _homeAt < 0 ? _visuals.GetValueOrDefault(_index) : null;
        Position.Text = $"{_index + 1} / {items.Count}";
    }

    private FrameworkElement? _raised;

    private FrameworkElement MakeCover(Item item, int index)
    {
        if (Home) return MakeTile(item, index);
        ImageSource? source = item.Emu?.Cover ?? (ImageSource?)((System.Windows.Data.IValueConverter)Application.Current.FindResource("Cover")).Convert(item.Game?.CoverPath ?? "", typeof(ImageSource), null!, null!);
        bool icon = item.Game?.CoverIsIcon == true || source == null;
        double aspect = icon || source == null ? 2 / 3.0 : Math.Clamp(source.Width / source.Height, 0.5, 1.2);
        double width = Math.Min(Slot - 24, CoverHeight * aspect), height = icon ? CoverHeight : Math.Min(CoverHeight, width / aspect);
        bool tile = _theme is { Covers: not CoverStyle.Case };
        if (tile) width = height = ConsoleTheme.Tile;
        // La jaquette choisie grossit vers le bas : son halo reste sous la jointure des deux fenêtres.
        var grid = new Grid { Width = width, Height = height, RenderTransformOrigin = new Point(0.5, tile ? 0.5 : 0.1), RenderTransform = new ScaleTransform(1, 1), Opacity = Dim, Cursor = Cursors.Hand };
        var picture = new Border { CornerRadius = new CornerRadius(_theme?.Covers == CoverStyle.Bubble ? width / 2 : 4) };
        if (icon)
        {
            picture.SetResourceReference(Border.BackgroundProperty, "CardAlt");
            picture.Child = source != null
                ? new Image { Source = source, Width = 76, Height = 76 }
                : new TextBlock { Text = item.Name, FontSize = 17, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
        }
        // Bulle : remplie par le haut du visuel, là où se trouve le titre du jeu.
        else if (tile && aspect < 1) picture.Background = new ImageBrush(source) { Stretch = Stretch.Fill, Viewbox = new Rect(0, (1 - aspect) * 0.38, 1, aspect) };
        else picture.Background = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
        if (_theme?.Covers == CoverStyle.Bubble) picture.Child = CoverMark.Gloss();
        var mark = CoverMark.For(_theme, width, height);
        if (mark.Behind != null) grid.Children.Add(mark.Behind);
        grid.Children.Add(picture);
        grid.Children.Add(mark.Front);
        grid.Tag = mark;
        grid.MouseLeftButtonDown += (_, e) =>
        {
            if (index == _index) { if (e.ClickCount >= 2) Play(); }
            else { UiSounds.Play(UiSounds.Kind.Move); GoTo(_shelf, index, false); }
        };
        Still(picture, 1.13);   // taille de la jaquette choisie ; le contour, lui, bat ou flotte : gardé à part
        if (_theme is { Covers: CoverStyle.Bubble } or { Glass: true }) grid.RenderTransform = new TransformGroup { Children = { grid.RenderTransform, _float[index % _float.Length] } };
        Canvas.SetLeft(grid, RowLeft + index * Slot + (Slot - 24 - width) / 2);
        Canvas.SetTop(grid, tile ? 34 + (CoverHeight - height) / 2 : 34 + CoverHeight - height);
        return grid;
    }

    // ───────────── Jeu choisi ─────────────
    private int _shown;
    private long _shownAt;
    /// <summary>Défilement rapide : le jeu précédent n'avait pas fini d'apparaître.</summary>
    private bool _passing;

    private void ShowCurrent()
    {
        if (Current is not { } item) return;
        int token = ++_shown;
        long now = Environment.TickCount64;
        _passing = now - _shownAt < 340;
        _shownAt = now;
        if (Wide)
        {
            ShowLegend();
            ShowLead(item, token);
            if (item.Emu != null) WideBox(item, true);
            // À l'arrêt, le fond suit tout de suite ; pendant un défilement rapide, il attend le jeu où l'on s'arrête.
            if (!_passing) ShowBackdrop(item, token);
            AfterStop(item, token);
            return;
        }
        Where.Text = (item.Emu?.Console.Name ?? item.Game!.StoreName).ToUpper();
        Dot.Fill = item.Emu?.AccentBrush;
        GameTitle.Text = item.Name;
        GameTitle.FontSize = item.Name.Length > 34 ? 58 : 74;
        GameTitle.LineHeight = item.Name.Length > 34 ? 67 : 84;
        var copy = item.Emu?.PlayCopy();
        PlayButton.Content = item.Game?.IsRunning == true ? "En cours" : item.Last == default ? "Jouer" : "Reprendre";
        PlayButton.IsEnabled = item.Game != null || copy != null;
        // Une seule ligne sous le titre : temps de jeu, dernière partie, profil ou émulateur. Le reste va dans le menu du jeu (Y).
        var meta = new List<string>();
        _details.Clear();
        double total = App.Play.TotalMinutes(item.Key);
        if (total >= 1) meta.Add(PlayTracker.Duration(total));
        meta.Add(item.Last == default ? "jamais lancé" : EmuGame.Ago(item.Last));
        if (item.Game is { } pc && GameProfiles.Allowed(pc) && pc.Settings.Profile != LaunchProfile.None) meta.Add("profil " + GameProfiles.Name(pc.Settings.Profile));
        if (copy != null) meta.Add("avec " + copy.Emulator.Name);
        if (item.Emu != null && App.Settings.Emu.AutoBest && item.Emu.Copies.Where(c => c.Emulator.Exists).Select(c => c.Emulator.Id).Distinct().Count() > 1) _details.Add(item.Emu.Best().Reason);
        Meta.Text = string.Join("  ·  ", meta);
        ShowLegend();
        if (Home) ShowHomeName(item.Name);
        else
        {
            ShowBox(item);
            // Relancée à chaque jeu d'un défilement rapide, l'apparition n'avançait jamais : le titre restait presque invisible.
            if (!_passing)
            {
                Info.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(300))));
                InfoShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));
                BoxHost.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0.1, 1, TimeSpan.FromMilliseconds(320))));
            }
        }
        AfterStop(item, token);
    }

    /// <summary>Fond, couleurs et état des sauvegardes : après un court arrêt sur le jeu, pas pendant un défilement rapide.</summary>
    private void AfterStop(Item item, int token)
    {
        _ = Task.Delay(220).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (token != _shown || Current != item) return;
            ShowBackdrop(item, token);
            ShowColors(item, token);
            if (Wide) { Sweep(); ReadAhead(token); }
            var target = item.Target;
            Task.Run(() => SaveBackup.Versions(target).FirstOrDefault()).ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (token == _shown && t.Status == TaskStatus.RanToCompletion && t.Result is { } v) AddDetail("Sauvegardé " + SaveBackup.Ago(v.Created));
            }));
            if (item.Game is { HasNews: true } steam) ShowLastPatch(steam, token);
        }));
    }

    /// <summary>Dernière mise à jour annoncée sur Steam (après un arrêt de 0,6 s sur le jeu ; gardée 30 min).</summary>
    private async void ShowLastPatch(Game game, int token)
    {
        try
        {
            var news = SteamNews.Cached(game.SteamAppId);
            if (news == null)
            {
                await Task.Delay(400);
                if (token != _shown) return;
                news = await SteamNews.GetAsync(game.SteamAppId);
            }
            if (token == _shown && news.FirstOrDefault(n => n.Patch) is { } patch && (DateTime.Now - patch.Date).TotalDays < 60)
                AddDetail("Mis à jour " + patch.When);
        }
        catch { }   // hors ligne : rien d'affiché
    }

    /// <summary>Actualités d'un jeu Steam dans le menu : la liste, puis une annonce en entier.</summary>
    private async Task OpenNews(Item item, Game game)
    {
        void Back() => OpenGameMenu();
        OpenMenu("Actualités", "Lecture des annonces sur Steam…", Back, ("\uE72B", "Retour", Back));
        List<NewsItem> news;
        try { news = await SteamNews.GetAsync(game.SteamAppId, 6); }
        catch (Exception ex)
        {
            Log.Error("Actualités Steam : " + game.Name, ex);
            if (MenuTitle.Text == "Actualités") OpenMenu("Actualités", "Steam ne répond pas pour l'instant (connexion ?).", Back, ("\uE72B", "Retour", Back));
            return;
        }
        if (!MenuOpen || MenuTitle.Text != "Actualités" || Current != item) return;
        void List() => OpenMenu("Actualités", news.Count == 0 ? "Aucune annonce officielle des développeurs sur Steam." : game.Name + " — annonces officielles sur Steam", Back,
            news.Take(6).Select(n => (n.Patch ? "\uE895" : "\uE8A5", $"{n.Title}\n{(n.Patch ? "Mise à jour · " : "")}{n.When}", (Action)(() => Detail(n))))
                .Append(("\uE72B", "Retour", (Action)Back)).ToArray());
        void Detail(NewsItem n) => OpenMenu(n.Title, (n.Patch ? "Mise à jour · " : "") + n.When + (n.Text.Length > 0 ? "\n\n" + (n.Text.Length > 520 ? n.Text[..520].TrimEnd() + "…" : n.Text) : ""), List,
            ("\uE8A7", "Lire en entier dans Steam", () => { CloseMenu(); OpenInSteam(n.Url); }),
            ("\uE72B", "Retour aux actualités", List));
        List();
    }

    /// <summary>Ouvre une page dans le navigateur de Steam (utilisable à la manette, Big Picture compris).</summary>
    private void OpenInSteam(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("steam://openurl/" + url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Ouverture d'une actualité dans Steam", ex); Note("Steam n'a pas pu ouvrir la page."); }
    }

    // ───────────── Menus de console ─────────────
    private ConsoleTheme? _theme;
    /// <summary>Fond à montrer : celui de la page ouverte par-dessus les jeux, sinon celui du rayon.</summary>
    private ConsoleTheme? Scenery => _page ?? _theme;
    private readonly SceneWindow _scene;
    /// <summary>Fenêtres transparentes : un fond placé derrière elles est visible.</summary>
    private bool _clear;
    /// <summary>Flottement des jaquettes : trois mouvements décalés, partagés par toutes.</summary>
    private readonly TranslateTransform[] _float = { new(), new(), new() };

    /// <summary>Opacité des jaquettes non choisies.</summary>
    private double Dim => _theme?.Dim ?? 0.9;
    private static ScaleTransform ScaleOf(FrameworkElement cover) => cover.RenderTransform as ScaleTransform ?? (ScaleTransform)((TransformGroup)cover.RenderTransform).Children[0];
    private ConsoleTheme? ThemeOf(int shelf) => App.Settings.Couch.ConsoleMenus && shelf < _shelves.Count ? ConsoleTheme.Of(_shelves[shelf].Console?.Id) : null;

    /// <summary>Entre dans le menu de la console choisie, ou revient à l'affichage habituel.</summary>
    private void ApplyTheme()
    {
        var theme = ThemeOf(_shelf);
        UiSounds.Console = theme?.Id;
        if (theme == _theme) return;
        EndBoot(false);   // parti pendant l'allumage
        _theme = theme;
        SizeBox();
        if (!StartBoot()) ShowScene();
        if (theme != null) SetAccent((theme.A, theme.B), true);   // tout de suite : le bouton ne garde pas la couleur du jeu précédent
        GameTitle.FontWeight = theme?.Title ?? FontWeights.Bold;
        GameTitle.Effect = theme?.Glass == true ? new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 34, Color = theme.B, Opacity = 0.75 } : null;
        bool floats = theme != null && (theme.Glass || theme.Covers == CoverStyle.Bubble);
        for (int i = 0; i < _float.Length; i++)
            _float[i].Loop(TranslateTransform.YProperty, !floats ? null : F(new DoubleAnimation(-3.5, 3.5, TimeSpan.FromSeconds(1.9 + i * 0.23))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }));
        UpdateAmbience();
    }

    // ───────────── Allumage de la PS2 et de la PS3 ─────────────
    /// <summary>Console qui s'allume en ce moment.</summary>
    private ConsoleTheme? _boot;
    /// <summary>On arrive dans le rayon par un geste de l'utilisateur : c'est là que son allumage se joue.</summary>
    private bool _arriving;
    /// <summary>Consoles déjà allumées depuis l'ouverture du mode canapé (<see cref="UiSounds"/> tient le même compte pour leur son).</summary>
    private readonly HashSet<string> _booted = new();

    /// <summary>Première arrivée sur une console : elle s'allume, avec l'animation et le son lus dans le BIOS ou le firmware de l'utilisateur. Sans eux, rien.</summary>
    private bool StartBoot()
    {
        if (!_arriving || _screen == null || _theme is not { Boot: { } scene } theme || !App.Settings.Couch.ConsoleBoot || !_booted.Add(theme.Id)) return false;
        if (theme.Id == "ps2")
        {
            if (Ps2Opening.Load() == null) return false;
            Ps2BootStage.History = Ps2History.Slots(Ps2History.Known(App.Settings, App.Play.Sessions));
        }
        else if (Ps3Opening.Load() == null) return false;
        if (!_scene.Play(scene)) return false;
        _boot = theme;
        foreach (var layer in new[] { BoxLayer, LowLayer, TopLayer }) Fade(layer, 0);
        return true;
    }

    /// <summary>L'allumage est fini, passé ou abandonné : les jeux reviennent.</summary>
    /// <param name="menu">Montrer le menu de la console.</param>
    private void EndBoot(bool menu)
    {
        if (_boot == null) return;
        _boot = null;
        if (menu) ShowScene();
        foreach (var layer in new[] { BoxLayer, LowLayer, TopLayer }) layer.BeginAnimation(OpacityProperty, F(new DoubleAnimation(1, TimeSpan.FromMilliseconds(600)) { FillBehavior = FillBehavior.Stop }));
        UpdateAmbience();
    }

    /// <summary>N'importe quel bouton, touche ou clic passe l'allumage.</summary>
    private bool SkipBoot()
    {
        if (_boot == null) return false;
        UiSounds.EndBoot();
        EndBoot(true);
        return true;
    }

    private void SkipBoot(object sender, MouseButtonEventArgs e) => e.Handled = SkipBoot() || e.Handled;

    /// <summary>
    /// Fond de la console : animé (derrière la fenêtre, découvert dès sa première image), sinon uni ou en dégradé, sinon le fond
    /// habituel. Rappelé si la carte graphique ne peut pas dessiner le fond animé. Un fond entièrement caché n'est plus dessiné.
    /// </summary>
    private void ShowScene()
    {
        if (Scenery?.Shader is { } shader && _screen != null && _scene.Play(shader)) return;   // la suite dans Reveal
        if (Scenery is { } theme)
        {
            FlatTop.Fill = FlatLow.Fill = new LinearGradientBrush(theme.Top, theme.Bottom, 90);
            FlatTop.Visibility = Visibility.Visible;
            if (_screen != null) FlatLow.Visibility = Visibility.Visible;
            Fade(FlatLow, 1);
            Fade(FlatTop, 1, () =>
            {
                if (Scenery != theme) return;
                Usual(0);
                EndScene();
            });
            return;
        }
        // Retour au fond habituel : sous le fond uni il réapparaît d'un coup, devant le fond animé il revient en douceur.
        if (FlatTop.Opacity >= 0.99) Usual(1);
        else { Fade(BandBack, 1); Fade(Behind, 1); }
        Fade(FlatLow, 0);
        Fade(FlatTop, 0, () => { if (Scenery == null) { HideFlat(); EndScene(); } });
    }

    /// <summary>Première image du fond animé prête : les autres fonds s'effacent.</summary>
    private void Reveal()
    {
        if (Scenery?.Shader == null || !SeeThrough(true)) return;   // on a changé de rayon entre-temps
        Fade(BandBack, 0);
        Fade(Behind, 0);
        Fade(FlatLow, 0);
        Fade(FlatTop, 0, () => { if (Scenery?.Shader != null) HideFlat(); });
    }

    /// <summary>Plus rien à voir derrière : fenêtres opaques, scène arrêtée.</summary>
    private void EndScene()
    {
        SeeThrough(false);
        _scene.Stop();
    }

    private void HideFlat() => FlatTop.Visibility = FlatLow.Visibility = Visibility.Collapsed;

    private void Usual(double opacity)
    {
        foreach (var back in new[] { Behind, BandBack })
        {
            back.BeginAnimation(OpacityProperty, null);
            back.Opacity = opacity;
        }
    }

    private static readonly TimeSpan LeaveTime = TimeSpan.FromMilliseconds(180);

    /// <summary>
    /// Menu, fiche, album, trophées, lancement : ce qui est apparu en fondu s'en va de même. Le calque n'écoute plus dès le début ;
    /// rouvert entre-temps (de nouveau à l'écoute), il n'est pas retiré.
    /// </summary>
    private void Leave(UIElement layer, Action gone)
    {
        layer.IsHitTestVisible = false;
        var fade = F(new DoubleAnimation(0, LeaveTime));
        fade.Completed += (_, _) => { if (!layer.IsHitTestVisible) gone(); };
        layer.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Change l'opacité en douceur, en rendant ensuite la main à la valeur posée.</summary>
    private void Ease(UIElement element, double to)
    {
        var fade = F(new DoubleAnimation(element.Opacity, to, LeaveTime) { FillBehavior = FillBehavior.Stop });
        element.Opacity = to;
        element.BeginAnimation(OpacityProperty, fade);
    }

    private void Fade(UIElement element, double to, Action? then = null)
    {
        var fade = F(new DoubleAnimation(to, TimeSpan.FromMilliseconds(240)));
        if (then != null) fade.Completed += (_, _) => then();
        element.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>L'ambiance ne joue que devant le menu qui en a une : jamais pendant une partie, ni en veille.</summary>
    private void UpdateAmbience() =>
        Ambience.Set(IsActive && !_launching && _saver == null && _boot == null && App.Settings.Couch is { Sounds: true, ConsoleAmbience: true } ? _theme?.Id : null);

    // ───────────── Couleurs du jeu ─────────────

    /// <summary>Les deux couleurs d'accent du thème choisi dans AstraHub.</summary>
    private static (Color A, Color B) ThemeAccent()
    {
        if (Application.Current?.TryFindResource("AccentGradient") is GradientBrush { GradientStops.Count: >= 2 } g)
            return (g.GradientStops[0].Color, g.GradientStops[g.GradientStops.Count - 1].Color);
        return (Color.FromRgb(0x7C, 0x5C, 0xFF), Color.FromRgb(0x22, 0xD3, 0xEE));
    }

    /// <summary>L'accent du mode canapé prend les couleurs de la jaquette du jeu choisi (calculées hors du fil d'interface),
    /// sinon celles du thème.</summary>
    private async void ShowColors(Item item, int token)
    {
        if (_theme is { } theme) { SetAccent((theme.A, theme.B), true); return; }
        (Color, Color)? tint = null;
        if (App.Settings.Couch.GameColors)
        {
            if (!_tints.TryGetValue(item.Key, out tint))
            {
                var emu = item.Emu?.Cover as BitmapSource;
                if (emu is { IsFrozen: false }) emu = emu.CanFreeze ? (BitmapSource)emu.GetAsFrozen() : null;
                string? path = item.Emu == null && item.Game is { CoverIsIcon: false } g ? g.CoverPath : null;
                try { tint = await Task.Run(() => emu != null ? CoverArt.TintOf(emu) : CoverArt.TintOf(path)); }
                catch (Exception ex) { Log.Error("Mode canapé : couleurs du jeu", ex); tint = null; }
                if (_tints.Count > 300) _tints.Clear();
                _tints[item.Key] = tint;
            }
            if (token != _shown || Instance != this) return;
        }
        SetAccent(tint ?? ThemeAccent(), true);
    }

    /// <summary>
    /// Accent de la fenêtre (boutons, soulignement, sélection du menu) : ses deux couleurs glissent vers celles du jeu.
    /// WPF fige un pinceau de ressource dès qu'il est dessiné (on ne peut plus l'animer) ; un pinceau dont les couleurs
    /// sont tenues par une animation ne peut pas être figé : chaque couleur est donc toujours posée par une animation.
    /// </summary>
    private void SetAccent((Color A, Color B) c, bool animate)
    {
        if (_accent == c && _accentBrush is { IsFrozen: false }) return;
        _accent = c;
        if (_accentBrush is not { IsFrozen: false })
        {
            var from = _accentBrush?.GradientStops is { Count: >= 2 } s ? (s[0].Color, s[1].Color) : (c.A, c.B);
            _accentBrush = new LinearGradientBrush(from.Item1, from.Item2, new Point(0, 0), new Point(1, 1));
            Resources["AccentGradient"] = _accentBrush;
        }
        var stops = _accentBrush.GradientStops;
        var glide = animate ? TimeSpan.FromMilliseconds(650) : TimeSpan.FromMilliseconds(1);
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        stops[0].BeginAnimation(GradientStop.ColorProperty, F(new ColorAnimation(c.A, glide) { EasingFunction = ease }));
        stops[1].BeginAnimation(GradientStop.ColorProperty, F(new ColorAnimation(c.B, glide) { EasingFunction = ease }));
    }

    // ───────────── Lancement ─────────────

    private int _launchArt;

    /// <summary>Jaquette nette d'un jeu (hors du fil d'interface), ou null.</summary>
    private static async Task<BitmapSource?> CoverOf(Item item)
    {
        var emu = item.Emu?.Cover as BitmapSource;
        if (emu != null) return emu.IsFrozen ? emu : emu.CanFreeze ? (BitmapSource)emu.GetAsFrozen() : null;
        if (item.Game is not { CoverIsIcon: false } g || g.CoverPath.Length == 0) return null;
        string path = SharpArt.Best(g.CoverPath);
        try { return await Task.Run(() => CoverArt.Load(path, 900, keep: false)); }
        catch (Exception ex) { Log.Error("Mode canapé : jaquette", ex); return null; }
    }

    private static async Task<BitmapSource?> LogoOf(Item item)
    {
        if (item.Game is not { Source: GameSource.Steam, SteamAppId.Length: > 0 } steam) return null;
        string app = steam.SteamAppId;
        try { return await Task.Run(() => SteamArt(app, "logo", 400)); }
        catch (Exception ex) { Log.Error("Mode canapé : logo Steam", ex); return null; }
    }

    /// <summary>Écran de lancement : la grande image du jeu qui se resserre lentement, son logo (ou sa jaquette) qui apparaît.</summary>
    private async void ShowLaunchArt(Item item)
    {
        int token = ++_launchArt;
        LaunchBack.Source = LaunchCover.Source = LaunchLogo.Source = null;
        foreach (var image in new[] { LaunchBack, LaunchCover, LaunchLogo }) Hold(image, 0);
        LaunchLogo.Effect = null;
        LaunchLogoMove.BeginAnimation(TranslateTransform.XProperty, null);
        LaunchLogoMove.BeginAnimation(TranslateTransform.YProperty, null);
        bool flies = FlyLogo();
        LaunchText.Visibility = flies ? Visibility.Collapsed : Visibility.Visible;
        var art = await ArtOf(item);
        var (back, sharp) = (art?.Image, art is { Sharp: true });
        var logo = flies ? null : await LogoOf(item);
        var cover = !flies && !sharp && logo == null ? await CoverOf(item) : null;
        if (token != _launchArt || !_launching) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (back != null)
        {
            LaunchBack.Source = back;
            FrameLaunch(art!);
            LaunchBack.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, sharp ? 0.85 : 0.9, TimeSpan.FromMilliseconds(900))));
            var zoom = F(new DoubleAnimation(1.14, 1, TimeSpan.FromSeconds(2.4)) { EasingFunction = ease });
            LaunchZoom.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            LaunchZoom.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        }
        var (show, scale) = logo != null ? (LaunchLogo, LaunchLogoZoom) : cover != null ? (LaunchCover, LaunchCoverZoom) : (null, null);
        if (show == null || scale == null) return;
        show.Source = logo ?? cover;
        if (logo != null) LaunchText.Visibility = Visibility.Collapsed;   // le logo dit déjà le nom du jeu
        show.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(650)) { BeginTime = TimeSpan.FromMilliseconds(180) }));
        var pop = F(new DoubleAnimation(0.86, 1, TimeSpan.FromMilliseconds(950)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }, BeginTime = TimeSpan.FromMilliseconds(180) });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    // ───────────── Écran de veille ─────────────

    private Grid? _saver;
    private Image[] _saverImages = Array.Empty<Image>();
    private Image? _saverCover;
    private TextBlock? _saverName, _saverSub, _saverClock;
    private StackPanel? _saverText;
    private readonly List<Item> _slides = new();
    private int _slide, _saverFlip;
    private readonly DispatcherTimer _saverTimer = new() { Interval = TimeSpan.FromSeconds(9) };

    /// <summary>Une action de l'utilisateur : retient l'heure, et ferme l'écran de veille s'il était ouvert (l'action ne sert alors qu'à revenir).</summary>
    private bool Woke()
    {
        _lastInput = Environment.TickCount64;
        if (_saver == null) return false;
        StopSaver();
        return true;
    }

    /// <summary>Écran de veille : après quelques minutes sans rien toucher, les images des jeux défilent lentement avec l'heure.</summary>
    private void StartSaver()
    {
        _slides.Clear();
        _slides.AddRange(_shelves.SelectMany(s => s.Items).GroupBy(i => i.Key).Select(g => g.First())
            .OrderByDescending(i => i.Last).Take(16));
        if (Current is { } now && _slides.Remove(now)) _slides.Insert(0, now);
        _slide = -1;

        Image Layer() => new() { Stretch = Stretch.UniformToFill, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(), IsHitTestVisible = false };
        _saverImages = new[] { Layer(), Layer() };
        var shade = new System.Windows.Shapes.Rectangle
        {
            IsHitTestVisible = false,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Color.FromArgb(0x80, 6, 8, 13), 0), new GradientStop(Color.FromArgb(0x10, 6, 8, 13), 0.35),
                new GradientStop(Color.FromArgb(0x30, 6, 8, 13), 0.6), new GradientStop(Color.FromArgb(0xE6, 6, 8, 13), 1),
            }, new Point(0, 0), new Point(0, 1)),
        };
        _saverClock = new TextBlock { Text = DateTime.Now.ToString("HH:mm"), FontSize = 120, FontWeight = FontWeights.Light, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 60, 96, 0), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
        var date = new TextBlock { Text = DateTime.Now.ToString("dddd d MMMM"), FontSize = 28, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xCF, 0xDB)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 214, 100, 0) };
        _saverName = new TextBlock { FontSize = 64, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 1200, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
        _saverSub = new TextBlock { FontSize = 26, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xCF, 0xDB)), Margin = new Thickness(0, 10, 0, 0) };
        _saverText = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(96, 0, 0, 110), Children = { _saverName, _saverSub } };
        var hint = new TextBlock { Text = "Appuyez sur un bouton pour revenir", FontSize = 20, Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 100, 60) };
        _saverCover = new Image { Height = 560, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 40, 220, 0), Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform() };
        RenderOptions.SetBitmapScalingMode(_saverCover, BitmapScalingMode.HighQuality);
        var stage = new Grid { Width = 1920, Height = 1080, Children = { _saverCover, _saverClock, date, _saverText, hint } };
        // Voile sombre derrière l'heure : lisible même sur une image claire.
        var corner = new System.Windows.Shapes.Rectangle { IsHitTestVisible = false, Fill = new RadialGradientBrush(Color.FromArgb(0xA0, 6, 8, 13), Color.FromArgb(0, 6, 8, 13)) { Center = new Point(0.9, 0.1), GradientOrigin = new Point(0.9, 0.1), RadiusX = 0.32, RadiusY = 0.42 } };
        _saver = new Grid { Background = new SolidColorBrush(Color.FromRgb(6, 8, 13)), Opacity = 0, Children = { _saverImages[0], _saverImages[1], shade, corner, new Viewbox { Stretch = Stretch.Uniform, Child = stage } } };
        UpdateAmbience();
        Ahead.Children.Add(_saver);
        _saver.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.2))));
        Mouse.OverrideCursor = Cursors.None;
        Log.Info($"Mode canapé : écran de veille ({_slides.Count} jeu(x)).");
        _saverTimer.Tick -= SaverTick;
        _saverTimer.Tick += SaverTick;
        _saverTimer.Start();
        NextSlide();
    }

    private void SaverTick(object? sender, EventArgs e) => NextSlide();

    private async void NextSlide()
    {
        if (_saver == null || _slides.Count == 0 || _saverName == null || _saverSub == null || _saverCover == null || _saverText == null) return;
        var saver = _saver;
        _slide = (_slide + 1) % _slides.Count;
        var item = _slides[_slide];
        var art = await ArtOf(item);
        var (back, sharp) = (art?.Image, art is { Sharp: true });
        var cover = sharp ? null : await CoverOf(item);
        if (_saver != saver) return;
        var show = _saverImages[_saverFlip];
        var hide = _saverImages[1 - _saverFlip];
        _saverFlip = 1 - _saverFlip;
        var fade = TimeSpan.FromSeconds(1.6);
        show.Source = back;
        show.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, back == null ? 0 : sharp ? 0.92 : 0.8, fade)));
        hide.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, fade)));
        // Lent zoom avant (effet « Ken Burns ») pendant toute la durée de l'image.
        var drift = F(new DoubleAnimation(1, 1.09, TimeSpan.FromSeconds(11)));
        var scale = (ScaleTransform)show.RenderTransform;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, drift);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, drift);
        // Sans grande image : la jaquette nette, à droite, sur le fond flouté.
        _saverCover.BeginAnimation(OpacityProperty, null);
        _saverCover.Source = cover;
        _saverCover.Opacity = 0;
        if (cover != null)
        {
            _saverCover.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, fade)));
            var lift = F(new DoubleAnimation(0.96, 1.02, TimeSpan.FromSeconds(10)));
            ((ScaleTransform)_saverCover.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, lift);
            ((ScaleTransform)_saverCover.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, lift);
        }
        _saverName.Text = item.Name;
        var where = item.Emu?.Console.Name ?? item.Game!.StoreName;
        _saverSub.Text = where + "  ·  " + (item.Last == default ? "jamais lancé" : EmuGame.Ago(item.Last));
        _saverText.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, fade)));
    }

    private void StopSaver()
    {
        if (_saver == null) return;
        _saverTimer.Stop();
        var saver = _saver;
        _saver = null;
        UpdateAmbience();
        _saverClock = _saverName = _saverSub = null;
        _saverCover = null;
        _saverText = null;
        _saverImages = Array.Empty<Image>();
        _lastInput = Environment.TickCount64;
        var out_ = F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(280)));
        out_.Completed += (_, _) => { Ahead.Children.Remove(saver); foreach (var i in saver.Children.OfType<Image>()) i.Source = null; };
        saver.IsHitTestVisible = false;
        saver.BeginAnimation(OpacityProperty, out_);
    }

    private void SetProfile(Item item, LaunchProfile p)
    {
        if (item.Game is not { } game || !GameProfiles.Allowed(game)) return;
        GameProfiles.Select(game, p);
        if (Current == item) ShowCurrent();
        Note($"{GameProfiles.Name(p)} : {GameProfiles.Hint(p)}");
    }

    /// <summary>Détail du jeu choisi, lu en arrière-plan : affiché dans son menu (Y).</summary>
    private void AddDetail(string text) { if (!_details.Contains(text)) _details.Add(text); }

    private void ShowBox(Item item)
    {
        bool icon = item.Game is { } g && (g.CoverIsIcon || g.CoverPath.Length == 0 || !File.Exists(g.CoverPath));
        IconBox.Visibility = icon ? Visibility.Visible : Visibility.Collapsed;
        Box.Visibility = icon ? Visibility.Collapsed : Visibility.Visible;
        Box.ResetView();
        if (icon)
        {
            BoxHost.Width = 374 * BoxHost.Height / BoxTall;
            string path = item.Game?.CoverPath ?? "";
            IconImage.Source = path.Length > 0 ? (ImageSource?)((System.Windows.Data.IValueConverter)Application.Current.FindResource("Cover")).Convert(path, typeof(ImageSource), null!, null!) : null;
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
            Box.Source = e.Cover;
            if (e.HasArt && RomCovers.Cached(e.Key) is string art) Sharpen(item, art);
            return;
        }
        var image = (BitmapSource?)((System.Windows.Data.IValueConverter)Application.Current.FindResource("Cover")).Convert(item.Game!.CoverPath, typeof(ImageSource), null!, null!);
        double k = BoxHost.Height / BoxTall;
        BoxHost.Width = image == null ? 374 * k : Math.Clamp(BoxHost.Height * image.PixelWidth / image.PixelHeight, 280 * k, 660 * k);
        Box.EdgeBrush = null;
        Box.Depth = 0;
        Box.SpineSource = null;
        Box.BackSource = null;
        Box.PlasticBrush = null;
        Box.Shape = null;
        Box.RimColor = null;
        Box.Source = image;
        Sharpen(item, SharpArt.Best(item.Game.CoverPath));
    }

    private readonly RecentCache<BitmapSource> _sharp = new(12);   // une trentaine de Mo au plus

    /// <summary>
    /// Jaquette en grande taille, lue hors du fil d'interface : le défilement ne s'arrête jamais pour décoder une image.
    /// Elle est aussi mise d'avance au format d'affichage de WPF : sinon le fil de rendu la convertissait en arrivant,
    /// et sur un écran 280 Hz cela pouvait faire sauter quelques images juste après le changement de jeu.
    /// </summary>
    private async void Sharpen(Item item, string path)
    {
        if (!_sharp.TryGetValue(path, out var big))
        {
            // Jeu seulement traversé pendant un défilement rapide : sa grande jaquette n'est pas lue pour rien.
            if (_passing) { await Task.Delay(120); if (Current != item || Instance != this) return; }
            try { big = await Task.Run(() => Displayable(CoverArt.Load(path, 900, keep: false))); }
            catch (Exception ex) { Log.Error("Mode canapé : jaquette en grand", ex); return; }
            if (big == null) return;
            _sharp[path] = big;
        }
        if (Current == item && !_sheet) Box.Source = big;
    }

    /// <summary>
    /// Image décodée une fois pour toutes au format natif du rendu (Pbgra32), figée : prête à afficher sans travail sur le fil
    /// de rendu. Les pixels restent hors de la mémoire de .NET : un tableau de plusieurs Mo par image déclenchait un nettoyage complet.
    /// </summary>
    private static BitmapSource? Displayable(BitmapSource? source) =>
        source == null || source.Format == PixelFormats.Pbgra32 ? source : CoverArt.Detach(source);

    /// <summary>
    /// Rend les grandes images gardées d'avance (jeux voisins, fond précédent) quand une partie a pris l'écran ou que le mode canapé
    /// se ferme. Ce qui est affiché reste ; le reste se relit au besoin.
    /// </summary>
    internal void Spare()
    {
        Rest();
        _sharp.Clear();
        _heroes.Clear();
        _blurred.Clear();
        _marks.Clear();
        _reelArt.Clear();
        _tiles.Forget();
        _blurDesk = null;
        if (_art != null) foreach (var back in Backs) back.Keep(_artSlot);
    }

    /// <summary>Grandes images déjà lues (les 6 dernières ; null : le jeu n'en a pas).</summary>
    private readonly RecentCache<CouchArt?> _heroes = new(6);

    /// <summary>
    /// Grande image du jeu : le décor choisi par l'utilisateur, sinon celle que Steam affiche en haut de sa page dans la bibliothèque
    /// (library_hero), lue dans le cache local de Steam : rien n'est téléchargé. Avec la place de son sujet. À appeler hors du fil d'interface.
    /// </summary>
    private static CouchArt? Hero(string panorama, string appId, int height)
    {
        var image = GameView.PanoramaImage(panorama) is { } chosen ? Displayable(chosen) : appId.Length > 0 ? SteamArt(appId, "library_hero", height) : null;
        return image == null ? null : new CouchArt(image, AstraHub.Views.Backdrop.Look(image).Focus, true);
    }

    /// <summary>Une image de la bibliothèque Steam (« library_hero », « logo ») lue dans son cache local (ou sa version fine, si elle est là), ou null. Jamais agrandie.</summary>
    private static BitmapSource? SteamArt(string appId, string kind, int height)
    {
        if (SteamScanner.FindLocalArt(SteamScanner.FindSteamPath(App.Settings.SteamPath), appId, kind) is not { } local) return null;
        string file = SharpArt.Best(local);
        var uri = new Uri(file);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (BitmapDecoder.Create(uri, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelHeight > height) bmp.DecodePixelHeight = height;
        bmp.UriSource = uri;
        bmp.EndInit();
        bmp.Freeze();
        // Converti au format d'affichage en mémoire native (pas de grand tableau .NET : pas de grand nettoyage mémoire qui figerait l'image).
        return Displayable(kind == "library_hero" ? AstraHub.Views.Backdrop.Unframe(bmp) : bmp);
    }
    private readonly RecentCache<BitmapSource> _blurred = new(60);

    /// <summary>Fond flouté du jeu choisi. Il est préparé hors du fil d'interface : le fabriquer ici coûtait 9 à 14 ms, soit
    /// 3 à 5 images perdues en plein défilement sur un écran 280 Hz.</summary>
    private async void ShowBackdrop(Item item, int token)
    {
        if (_theme != null) return;   // le menu de la console tient lieu de fond
        var art = await ArtOf(item);
        if (token != _shown || Instance != this || _theme != null) return;
        ShowArt(art);
        if (item.Emu == null) WideBox(item, art is not { Sharp: true });
    }

    /// <summary>Image de fond d'un jeu : sa grande image si elle existe, sinon sa jaquette floutée, ou null.</summary>
    private async Task<CouchArt?> ArtOf(Item item)
    {
        CouchArt? hero = null;
        if (item.Game is { } game && !_heroes.TryGetValue(item.Key, out hero))
        {
            string app = game.Source == GameSource.Steam ? game.SteamAppId : "", panorama = game.Panorama;
            int height = (int)Math.Ceiling(1080 * CouchBackdrop.ArtHeight * Math.Max(1, _scale) * .9);   // l'œil ne voit pas les 10 % qui manquent, la carte graphique si
            try { hero = await Task.Run(() => Hero(panorama, app, height)); }
            catch (Exception ex) { Log.Error("Mode canapé : grande image", ex); }
            _heroes[item.Key] = hero;
        }
        if (hero != null) return hero;
        if (!_blurred.TryGetValue(item.Key, out var back))
        {
            var emu = item.Emu?.Cover as BitmapSource;
            if (emu is { IsFrozen: false }) emu = emu.CanFreeze ? (BitmapSource)emu.GetAsFrozen() : null;
            string? path = item.Emu == null && item.Game is { CoverIsIcon: false } g ? g.CoverPath : null;
            try { back = await Task.Run(() => (emu ?? CoverArt.Load(path, 220, keep: false)) is { } source ? Blur(source) : null); }
            catch (Exception ex) { Log.Error("Mode canapé : fond flouté", ex); back = null; }
            if (back != null) _blurred[item.Key] = back;
        }
        return back == null ? null : new CouchArt(back, .5, false);
    }

    /// <summary>
    /// Jaquette recadrée en 16:9 et floutée une seule fois, en petit (320×180) : aucun effet à recalculer en grand.
    /// Calcul direct sur les pixels (trois passes de flou en boîte, proches d'un flou gaussien), possible hors du fil d'interface.
    /// </summary>
    private static BitmapSource Blur(BitmapSource source)
    {
        const int w = 320, h = 180, margin = 40, r = 8;   // trois passes de rayon 8 : l'image finale ne dépend que des 24 pixels autour d'elle
        BitmapSource bgra = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);   // format natif du rendu WPF : rien à convertir à l'affichage
        // Remplissage d'une zone un peu plus grande que l'image finale (les bords flous restent pleins), puis recadrage au centre.
        double scale = Math.Max((w + 2.0 * margin) / bgra.PixelWidth, (h + 2.0 * margin) / bgra.PixelHeight);
        var scaled = new TransformedBitmap(bgra, new ScaleTransform(scale, scale));
        int sw = Math.Min(scaled.PixelWidth, w + 2 * margin), sh = Math.Min(scaled.PixelHeight, h + 2 * margin), size = sw * sh * 4;
        int ox = (scaled.PixelWidth - w) / 2, oy = (scaled.PixelHeight - h) / 2, left = (scaled.PixelWidth - sw) / 2, top = (scaled.PixelHeight - sh) / 2;
        // Tampons gardés d'un jeu à l'autre : pas de mémoire neuve à chaque jeu, donc pas de grand nettoyage de .NET qui figerait
        // l'image de temps en temps. Une seule série pour tous les fils (un flou à la fois), rendue avec Spare.
        lock (BlurDesk)
        {
            if (_blurDesk is not { } desk || desk.Pixels.Length < size)
                _blurDesk = desk = (new byte[size], new float[size], new float[size], new byte[w * h * 4]);
            var (px, a, b, output) = desk;
            scaled.CopyPixels(new Int32Rect(left, top, sw, sh), px, sw * 4, 0);
            for (int i = 0; i < size; i++) a[i] = px[i];
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlur(a, b, sw, sh, r, true);
                BoxBlur(b, a, sw, sh, r, false);
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w * 4; x++)
                    output[y * w * 4 + x] = (byte)Math.Clamp(a[((y + oy - top) * sw + ox - left) * 4 + x] + 0.5f, 0, 255);
            var bmp = BitmapSource.Create(w, h, 96, 96, bgra.Format, null, output, w * 4);   // recopie les pixels
            bmp.Freeze();
            return bmp;
        }
    }

    private static readonly object BlurDesk = new();
    private static (byte[] Pixels, float[] A, float[] B, byte[] Output)? _blurDesk;

    /// <summary>Moyenne glissante sur 2r+1 pixels, dans un sens (bords prolongés).</summary>
    private static void BoxBlur(float[] from, float[] to, int width, int height, int r, bool horizontal)
    {
        int lines = horizontal ? height : width, length = horizontal ? width : height;
        float k = 1f / (2 * r + 1);
        for (int line = 0; line < lines; line++)
            for (int c = 0; c < 4; c++)
            {
                int At(int i) => (horizontal ? line * width + Math.Clamp(i, 0, length - 1) : Math.Clamp(i, 0, length - 1) * width + line) * 4 + c;
                float sum = 0;
                for (int i = -r; i <= r; i++) sum += from[At(i)];
                for (int i = 0; i < length; i++)
                {
                    to[At(i)] = sum * k;
                    sum += from[At(i + r + 1)] - from[At(i - r)];
                }
            }
    }

    // ───────────── Commandes ─────────────
    private void OnPad(Pad p)
    {
        if (Woke()) return;
        if (_intro != null) { SkipIntro(); return; }
        if (SkipBoot()) return;
        Mouse.OverrideCursor = Cursors.None;
        if (_launching) { if (p == Pad.B) EndLaunch(); return; }
        if (MenuOpen)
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
        if (_album != null) { AlbumPad(p); return; }
        if (_trophies != null) { TrophyPad(p); return; }
        if (_sheet)
        {
            switch (p)
            {
                case Pad.B or Pad.Back: CloseSheet(); break;
                case Pad.X: Flip(); break;
                case Pad.A: CloseSheet(); Play(); break;
                case Pad.Left: Box.SpinTo(Box.Spin - 90); break;
                case Pad.Right: Box.SpinTo(Box.Spin + 90); break;
            }
            return;
        }
        if (HomePad(p)) return;
        switch (p)
        {
            case Pad.Start: OpenQuickMenu(); break;
            case Pad.X when Current?.Game is { } pc: if (GameProfiles.Allowed(pc)) SetProfile(Current, GameProfiles.Next(pc.Settings.Profile)); break;
            case Pad.X when Current?.Emu != null: OpenSheet(Current); break;
            case Pad.X: break;
            case Pad.Left: Move(-1); break;
            case Pad.Right: Move(1); break;
            case Pad.Up: SwitchShelf(_shelf - 1); break;
            case Pad.Down: SwitchShelf(_shelf + 1); break;
            case Pad.LB: SwitchMain(-1); break;
            case Pad.RB: SwitchMain(1); break;
            case Pad.LT: SwitchConsole(-1); break;
            case Pad.RT: SwitchConsole(1); break;
            case Pad.A: Play(); break;
            case Pad.Y: OpenGameMenu(); break;
            case Pad.B or Pad.Back: OpenExitMenu(); break;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Woke()) { e.Handled = true; return; }
        if (_intro != null) { SkipIntro(); e.Handled = true; return; }
        if (SkipBoot()) { e.Handled = true; return; }
        Pad? p = e.Key switch
        {
            Key.Left => Pad.Left, Key.Right => Pad.Right, Key.Up => Pad.Up, Key.Down => Pad.Down, Key.Enter or Key.Space => Pad.A,
            Key.Escape or Key.Back => Pad.B, Key.F11 => null, Key.M or Key.Apps => Pad.Y, Key.R or Key.P => Pad.X, Key.PageUp => Pad.LB, Key.PageDown => Pad.RB, Key.Tab => Pad.Start, Key.F1 => Pad.LT, Key.F2 => Pad.RT, _ => null,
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

    private (string, bool, bool, bool)? _legend;

    private void ShowLegend()
    {
        // Mêmes boutons que la dernière fois : rien à refaire (elle est gardée en texture).
        var state = (_pad.Kind, _sheet, Home, _homeAt < 0);
        if (_legend == state) return;
        if (_legend?.Item1 != state.Kind) ShowKeys();
        _legend = state;
        bool ps = _pad.Kind == "playstation", pad = _pad.Kind.Length > 0;
        Legend.Children.Clear();
        void Add(string xbox, string sony, string key, string text)
        {
            string label = pad ? ps ? sony : xbox : key;
            Legend.Children.Add(Home && !_sheet ? HomeGlyph(label) : Glyph(label, pad ? FaceColor(label) : null));
            Legend.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0xCA, 0xD6)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 34, 0) });
        }
        if (_sheet) { Add("X", "□", "R", "Retourner"); Add("A", "✕", "Entrée", "Jouer"); Add("B", "○", "Échap", "Revenir"); }
        else if (Home)
        {
            // Même ordre que sur la console : l'action principale tout à droite.
            if (_homeAt < 0) Add("Y", "△", "M", "Options");
            Add("B", "○", "Échap", "Quitter");
            Add("A", "✕", "Entrée", _homeAt < 0 ? "Jouer" : "OK");
        }
        else
        {
            // Trois aides seulement ; X (profil, boîte) et Start (menu rapide) marchent toujours, et sont rappelés dans le menu.
            Add("A", "✕", "Entrée", "Jouer");
            Add("Y", "△", "M", "Options");
            Add("B", "○", "Échap", "Quitter");
        }
        if (Legend.Children[^1] is FrameworkElement last) last.Margin = new Thickness(12, 0, 0, 0);
        GlyphLB.Child = Shoulder(pad ? ps ? "L1" : "LB" : "▲", true);
        GlyphRB.Child = Shoulder(pad ? ps ? "R1" : "RB" : "▼", false);
        GlyphLT.Child = Glyph(pad ? ps ? "L2" : "LT" : "F1");
        GlyphRT.Child = Glyph(pad ? ps ? "R2" : "RT" : "F2");
    }

    /// <summary>
    /// Bouton à l'écran. Les boutons de façade d'une manette sont dessinés comme les vrais : bouton noir mat, symbole
    /// dans sa couleur officielle (lettres Xbox, formes PlayStation tracées au trait) ; gâchettes, bandeaux et touches
    /// du clavier restent neutres.
    /// </summary>
    private static Border Glyph(string text, Color? color = null) => color is { } c
        ? new()
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1E, 0x23)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x3E, 0x46)),
            Child = char.IsLetter(text[0])
                ? new TextBlock { Text = text, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(c), FontFamily = new FontFamily("Segoe UI"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) }
                : SonyShape(text, c),
        }
        : new()
        {
            MinWidth = 36, Height = 36, CornerRadius = new CornerRadius(18), Padding = new Thickness(11, 0, 11, 1), BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), Background = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),
            Child = new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };

    /// <summary>Forme PlayStation (triangle, rond, croix, carré) tracée au trait, comme sur la manette.</summary>
    private static UIElement SonyShape(string symbol, Color c)
    {
        var geometry = symbol switch
        {
            "△" => Geometry.Parse("M 8,1.2 L 15.2,14 L 0.8,14 Z"),
            "○" => new EllipseGeometry(new Point(8, 8), 6.6, 6.6),
            "✕" => Geometry.Parse("M 1.8,1.8 L 14.2,14.2 M 14.2,1.8 L 1.8,14.2"),
            _ => new RectangleGeometry(new Rect(1.8, 1.8, 12.4, 12.4)),
        };
        return new System.Windows.Shapes.Path
        {
            Data = geometry, Stroke = new SolidColorBrush(c), StrokeThickness = 2.2, StrokeLineJoin = PenLineJoin.Miter,
            Width = 16, Height = 16, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, symbol == "△" ? -1 : 0, 0, 0),
        };
    }

    /// <summary>
    /// Couleurs officielles des boutons de façade.
    /// Xbox : A vert, B rouge, X bleu, Y jaune. PlayStation : triangle vert, rond rouge, croix bleue, carré rose.
    /// </summary>
    private static Color? FaceColor(string button) => button switch
    {
        "A" => Color.FromRgb(0x5D, 0xC2, 0x1E), "B" => Color.FromRgb(0xF0, 0x4A, 0x3E), "X" => Color.FromRgb(0x3A, 0x8D, 0xFF), "Y" => Color.FromRgb(0xFF, 0xC4, 0x14),
        "△" => Color.FromRgb(0x3D, 0xD6, 0xB5), "○" => Color.FromRgb(0xFF, 0x5A, 0x6E), "✕" => Color.FromRgb(0x7A, 0xA7, 0xFF), "□" => Color.FromRgb(0xF0, 0x8B, 0xD3),
        _ => null,
    };

    // ───────────── Menu ─────────────
    private readonly List<(string Icon, string Text, Action Run)> _menu = new();
    private int _menuIndex;
    private Action? _menuBack;

    private void OpenMenu(string title, string text, Action? back, params (string, string, Action)[] items)
    {
        bool wasOpen = MenuOpen;
        UiSounds.Play(UiSounds.Kind.Select);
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
            // La ligne choisie prend le verre des onglets ; dans le menu d'une console, ses couleurs.
            var glass = new GlassPill { Radius = 16, Margin = new Thickness(-22, -15, -22, -16), Visibility = Visibility.Hidden };
            var b = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(22, 15, 22, 16), Margin = new Thickness(0, 0, 0, 8), Child = new Grid { Children = { glass, row } }, Tag = glass, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            b.MouseEnter += (_, _) => { _menuIndex = at; PaintMenu(); };
            b.MouseLeftButtonDown += (_, e) => { e.Handled = true; _menuIndex = at; MenuRun(); };
            MenuItems.Children.Add(b);
        }
        _menuIndex = 0;
        PaintMenu();
        double from = MenuLayer.Visibility == Visibility.Visible ? MenuLayer.Opacity : 0;   // rouvert pendant qu'il s'en allait : il reprend d'où il en est
        MenuLayer.Visibility = Visibility.Visible;
        MenuLayer.IsHitTestVisible = true;
        if (!wasOpen)
        {
            MenuLayer.BeginAnimation(OpacityProperty, F(new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(160))));
            MenuShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(80 * (1 - from), 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));
        }
    }

    private void PaintMenu()
    {
        for (int i = 0; i < MenuItems.Children.Count; i++)
            if (MenuItems.Children[i] is Border b)
            {
                if (i == _menuIndex && !Wide) b.SetResourceReference(Border.BackgroundProperty, "AccentGradient"); else b.Background = Brushes.Transparent;
                if (b.Tag is GlassPill glass) glass.Visibility = i == _menuIndex && Wide ? Visibility.Visible : Visibility.Hidden;
            }
    }

    private void MenuMove(int delta) { if (_menu.Count == 0) return; UiSounds.Play(UiSounds.Kind.Move); _menuIndex = (_menuIndex + delta + _menu.Count) % _menu.Count; PaintMenu(); }
    private void MenuRun() { if (_menuIndex < _menu.Count) _menu[_menuIndex].Run(); }
    /// <summary>Menu à l'écran et à l'écoute : dès qu'on le ferme, les boutons reviennent aux jeux, même s'il finit de s'estomper.</summary>
    private bool MenuOpen => MenuLayer.Visibility == Visibility.Visible && MenuLayer.IsHitTestVisible;
    private void CloseMenu() { if (MenuOpen) UiSounds.Play(UiSounds.Kind.Back); HideMenu(); }

    private void HideMenu()
    {
        if (!MenuOpen) return;
        Leave(MenuLayer, () => MenuLayer.Visibility = Visibility.Collapsed);
        MenuShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(40, LeaveTime) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } }));
    }
    private void MenuBack() { if (_menuBack != null) _menuBack(); else CloseMenu(); }
    private void MenuLayer_MouseDown(object sender, MouseButtonEventArgs e) { if (e.OriginalSource == MenuLayer) CloseMenu(); }

    private void OpenGameMenu()
    {
        if (Current is not { } item) return;
        var items = new List<(string, string, Action)> { ("\uE768", item.Last == default ? "Jouer" : "Reprendre", () => { CloseMenu(); Play(); }) };
        if (item.Emu is { } emu)
        {
            var copies = emu.Copies.Where(c => c.Emulator.Exists).GroupBy(c => c.Emulator.Id).Select(g => g.First()).ToList();
            if (copies.Count > 1) items.Add(("\uE7FC", "Jouer avec un autre émulateur", () => OpenMenu(item.Name, "Avec quel émulateur ?", OpenGameMenu,
                copies.Select(c => ("\uE768", c.Emulator.Name, (Action)(() => { CloseMenu(); _ = PlayAsync(c); }))).ToArray())));
        }
        if (item.Emu is { } boxed)
        {
            items.Add(("\uE7AD", "Voir la boîte en grand", () => { CloseMenu(); OpenSheet(item); }));
            if (!boxed.Modeled && boxed.Console.Case != null && boxed.Console.Tdb != null && App.Settings.DownloadCovers)
                items.Add(("\uE896", "Installer la boîte 3D", async () =>
                {
                    CloseMenu();
                    Note("Recherche du scan officiel complet…");
                    bool ok = await boxed.InstallCaseAsync();
                    if (Current == item) ShowCurrent();
                    Note(ok ? "Boîte 3D installée." : "Pas de scan officiel complet pour ce jeu : rien n'est inventé.");
                }));
            if (App.Settings.DownloadCovers) items.Add(("\uE72C", "Chercher la jaquette à nouveau", async () =>
            {
                CloseMenu();
                await boxed.ResolveAsync(force: true);
                if (Current == item) GoTo(_shelf, _index, true);
                Note(boxed.HasArt ? "Jaquette trouvée." : "Aucune jaquette officielle trouvée.");
            }));
        }
        if (item.Emu?.Console.Id == "ps3") items.Add(("\uE734", "Trophées", () => OpenTrophies(item)));
        if (item.Game is { } pcGame && GameProfiles.Allowed(pcGame)) items.Add((GameProfiles.Icon(pcGame.Settings.Profile), "Profil : " + GameProfiles.Name(pcGame.Settings.Profile), () => OpenProfileMenu(item, pcGame)));
        if (item.Game is { HasNews: true } news) items.Add(("\uE8A5", "Actualités du jeu", () => _ = OpenNews(item, news)));
        items.Add(("\uE74E", "Sauvegarder maintenant", () => { CloseMenu(); _ = BackupAsync(item); }));
        items.Add(("\uE81C", "Remettre une sauvegarde", () => OpenVersions(item)));
        items.Add(("\uE713", "Menu rapide", OpenQuickMenu));
        items.Add(("\uE8BB", "Fermer ce menu", CloseMenu));
        double total = App.Play.TotalMinutes(item.Key);
        var text = new List<string>();
        if (total >= 1) text.Add($"{PlayTracker.Duration(total)} de jeu");
        text.AddRange(_details);
        OpenMenu(item.Name, string.Join("\n", text), null, items.ToArray());
    }

    private void OpenProfileMenu(Item item, Game game) =>
        OpenMenu("Profil de lancement", GameProfiles.Summary(game), OpenGameMenu, GameProfiles.All.Select(p => (GameProfiles.Icon(p), GameProfiles.Name(p) + (game.Settings.Profile == p ? "  ✓" : ""), (Action)(() =>
        {
            if (p == LaunchProfile.None) { SetProfile(item, p); CloseMenu(); return; }
            var lines = GameProfiles.Preview(game, p).Select(x => x.Label + " : " + x.Value).ToList();
            if (Amd.Available) lines.Add("AMD : " + string.Join(", ", AmdProfile.Values(p).Where(v => v.Label.Length > 0).Select(v => v.Label)));
            OpenMenu(GameProfiles.Name(p), string.Join("\n", lines.Take(16)), () => OpenProfileMenu(item, game),
                ("\uE73E", "Choisir ce profil", () => { CloseMenu(); SetProfile(item, p); }), ("\uE72B", "Retour", () => OpenProfileMenu(item, game)));
        }))).ToArray());

    // ───────────── Menu rapide ─────────────
    private void OpenQuickMenu()
    {
        string watts = App.Power.Last is { Complete: true } w ? $"Processeur {w.Cpu:0} W · carte graphique {w.Gpu:0} W" : "";
        var rows = new List<(string, string, Action)>
        {
            ("\uE945", "Super Boost • " + App.Boost.Label, () => _ = Toggle("Super Boost", App.Boost.NeedsRestore, () => App.Boost.Apply(), () => App.Boost.Restore())),
            ("\uEC4A", App.Latency.IsActive ? "Latency : actif" : "Latency : inactif", () => _ = Toggle("Latency", App.Latency.IsActive, () => App.Latency.Apply(), () => App.Latency.Restore())),
            ("\uE7F4", "Image : " + PictureService.Profile(App.Settings.Picture.Active).Name, () => OpenMenu("Image", "Profil appliqué tout de suite.", OpenQuickMenu,
                PictureService.Profiles.Select(p => ("\uE7F4", p.Name + (p.Id == App.Settings.Picture.Active ? "  ✓" : ""), (Action)(() => _ = Run("Image " + p.Name, () => App.Picture.Apply(p.Id))))).ToArray())),
            ("\uE767", "Son : " + AudioService.Theme(App.Settings.Audio.Active).Name, () => OpenMenu("Son", "Thème appliqué tout de suite.", OpenQuickMenu,
                AudioService.Themes.Select(t => ("\uE767", t.Name + (t.Id == App.Settings.Audio.Active ? "  ✓" : ""), (Action)(() => _ = Run("Son " + t.Name, () => App.Audio.Apply(t.Id))))).ToArray())),
            ("\uE9D9", "Libérer la mémoire", () => _ = Run("Mémoire libérée", () => { App.CleanRam(); return new List<string>(); })),
            ("\uE990", "Réglages des émulateurs", OpenEmuSettings),
            ("\uE714", "Réglages du mode canapé", OpenCouchSettings),
            ("\uE7E8", "Quitter ou mettre en veille", OpenExitMenu),
        };
        if (HasTrophies()) rows.Insert(rows.Count - 3, ("\uE734", "Trophées PlayStation 3", () => OpenTrophies(null)));
        OpenMenu("Menu rapide", watts, null, rows.ToArray());
    }

    private async Task Toggle(string name, bool active, Func<List<string>> apply, Func<List<string>> restore) =>
        await Run(active ? name + " désactivé" : name + " activé", active ? restore : apply);

    private async Task Run(string done, Func<List<string>> work)
    {
        CloseMenu();
        Note("Un instant…");
        try
        {
            var report = await Task.Run(work);
            App.SaveSettings();
            Note(report.FirstOrDefault(l => l.StartsWith("✗")) is string bad ? bad[2..] : done + ".");
        }
        catch (Exception ex) { Log.Error("Mode canapé : " + done, ex); Note(ex.Message); }
    }

    private void OpenCouchSettings()
    {
        var o = App.Settings.Couch;
        string saver = o.SaverMinutes > 0 ? $"après {o.SaverMinutes} min" : "jamais";
        OpenMenu("Réglages du mode canapé", "Écran de veille : les images de vos jeux défilent quand personne ne touche à rien. Un bouton pour revenir.", OpenQuickMenu,
            ("\uE708", "Écran de veille : " + saver, () => { o.SaverMinutes = o.SaverMinutes switch { 3 => 5, 5 => 10, 10 => 0, _ => 3 }; App.SaveSettings(); OpenCouchSettings(); }),
            ("\uE767", "Sons de l'interface : " + (o.Sounds ? "oui" : "non"), () => { o.Sounds = !o.Sounds; App.SaveSettings(); UiSounds.Warm(); UpdateAmbience(); OpenCouchSettings(); }),
            ("\uE7FC", "Menus façon console : " + (o.ConsoleMenus ? "oui" : "non"), () => { o.ConsoleMenus = !o.ConsoleMenus; App.SaveSettings(); GoTo(_shelf, _index, true); OpenCouchSettings(); }),
            ("\uE7E8", "Allumage de la PS2 et de la PS3 : " + (o.ConsoleBoot ? "oui" : "non"), () => { o.ConsoleBoot = !o.ConsoleBoot; App.SaveSettings(); OpenCouchSettings(); }),
            ("\uE8D6", "Ambiance sonore des consoles : " + (o.ConsoleAmbience ? "oui" : "non"), () => { o.ConsoleAmbience = !o.ConsoleAmbience; App.SaveSettings(); UpdateAmbience(); OpenCouchSettings(); }),
            ("\uE790", "Couleurs du jeu : " + (o.GameColors ? "oui" : "non"), () => { o.GameColors = !o.GameColors; App.SaveSettings(); if (Current is { } c) ShowColors(c, _shown); OpenCouchSettings(); }),
            ("\uE714", "Vidéos en pause et réduites à l'ouverture : " + (o.PauseMedia ? "oui" : "non"), () => { o.PauseMedia = !o.PauseMedia; App.SaveSettings(); OpenCouchSettings(); }),
            ("\uE7FC", "Bouton PS / Xbox ouvre le mode canapé : " + (o.PadButton ? "oui" : "non"), () => { o.PadButton = !o.PadButton; App.SaveSettings(); App.ApplyPadButton(); OpenCouchSettings(); }),
            ("\uE945", "Priorité au mode canapé : " + (o.Priority ? "oui" : "non"), () => { o.Priority = !o.Priority; App.SaveSettings(); CouchBoost.Set(o.Priority && IsActive); OpenCouchSettings(); }),
            ("\uE72B", "Retour", OpenQuickMenu));
    }

    /// <summary>Met en pause ce qui joue (vidéo, musique) : relancé à la fermeture du mode canapé.</summary>
    private async Task PauseMedia()
    {
        try
        {
            var aside = FullscreenApps.StepAside(_bounds);
            var names = await MediaPause.PauseAsync();
            var notes = new List<string>();
            if (names.Count > 0) notes.Add("Lecture en pause : " + string.Join(", ", names) + ".");
            if (aside.Count > 0) notes.Add("Plein écran réduit : " + string.Join(", ", aside) + ".");
            if (notes.Count > 0) Note(string.Join(" ", notes) + " Tout revient en quittant le mode canapé.");
        }
        catch (Exception ex) { Log.Error("Mode canapé : pause des vidéos", ex); }
    }

    private void OpenEmuSettings()
    {
        var o = App.Settings.Emu;
        OpenMenu("Émulateurs", "Meilleur émulateur : choisi d'après vos parties. Réglages optimisés : écrits pour ce PC avant chaque lancement.", OpenQuickMenu,
            ("\uE735", "Meilleur émulateur automatique : " + (o.AutoBest ? "oui" : "non"), () => { o.AutoBest = !o.AutoBest; App.SaveSettings(); OpenEmuSettings(); if (Current != null) ShowCurrent(); }),
            ("\uE9F5", "Réglages optimisés : " + (o.Optimize ? "oui" : "non"), () =>
            {
                o.Optimize = !o.Optimize;
                App.SaveSettings();
                if (!o.Optimize) _ = Run("Réglages d'origine des émulateurs remis", () => { EmuTuning.RestoreAll(); return new List<string>(); });
                else OpenEmuSettings();
            }),
            ("\uE767", "Son des trophées PS3 : " + (o.TrophySound ? "oui" : "non"), () => { o.TrophySound = !o.TrophySound; App.SaveSettings(); if (o.TrophySound) UiSounds.Trophy(); OpenEmuSettings(); }),
            ("\uE72C", "Relire mes jeux", async () => { CloseMenu(); Note("Lecture des dossiers de jeux…"); await LoadEmuAsync(); Note("Jeux à jour."); }),
            ("\uE721", "Chercher des émulateurs et des jeux sur ce PC", () => _ = DetectEmulators()),
            ("\uE72B", "Retour", OpenQuickMenu));
    }

    private async Task DetectEmulators()
    {
        CloseMenu();
        Note("Recherche des émulateurs et des jeux…");
        try
        {
            var found = await Task.Run(() => EmulatorService.Detect(App.Settings.Emulators.ToList()));
            foreach (var emu in found) { await EmulatorService.EnsureIconAsync(emu); App.Settings.Emulators.Add(emu); }
            App.Settings.EmulatorsScanned = true;
            App.SaveSettings();
            // Les jeux aussi, où qu'ils soient sur le PC.
            int revision = App.EmuWatch.Revision;
            string games = App.Settings.Emulators.Count == 0 ? "" : await App.EmuWatch.SearchNowAsync();
            if (found.Count > 0 || revision != App.EmuWatch.Revision)
            {
                await LoadEmuAsync();
                int console = _shelves.FindIndex(x => x.Items.Any(i => i.Emu != null));
                if (found.Count > 0 && console >= 0) GoTo(console, 0, true);
            }
            Note(found.Count == 0 ? games.Length > 0 ? games : "Aucun émulateur trouvé." : $"{found.Count} émulateur{(found.Count > 1 ? "s" : "")} : {string.Join(", ", found.Select(f => f.Name))}. {games}");
        }
        catch (Exception ex) { Log.Error("Mode canapé : émulateurs", ex); Note(ex.Message); }
    }

    private async void OpenVersions(Item item)
    {
        var target = item.Target;
        var versions = await Task.Run(() => SaveBackup.Versions(target));
        if (versions.Count == 0) { Note("Aucune sauvegarde gardée pour ce jeu."); return; }
        bool shared = versions[0].Roots.Any(r => r.Path.EndsWith(".ps2", StringComparison.OrdinalIgnoreCase) || r.Path.EndsWith(".raw", StringComparison.OrdinalIgnoreCase));
        OpenMenu("Remettre une sauvegarde", item.Name, OpenGameMenu, versions.Take(7).Select(v => ("\uE81C", $"{v.Created:ddd d MMM à HH:mm} · {v.ReasonText}", (Action)(() =>
            OpenMenu("Remettre en place ?", SavesView.RestoreWarning(target, v, shared), () => OpenVersions(item),
                ("\uE711", "Annuler", () => OpenVersions(item)),
                ("\uE73E", "Remettre en place", async () =>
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
        ("\uE72B", "Revenir aux jeux", CloseMenu),
        ("\uE8A7", "Retour à AstraHub", () => { Close(); App.ShowMain(false); }),
        ("\uE708", "Mettre le PC en veille", () => ConfirmSleep(OpenExitMenu)));

    /// <param name="back">Menu d'où l'on vient, ou null.</param>
    private void ConfirmSleep(Action? back) => OpenMenu("Mettre le PC en veille ?", "Les jeux en cours restent ouverts.", back,
        ("\uE711", "Annuler", back ?? CloseMenu),
        ("\uE708", "Mettre en veille", () => { CloseMenu(); System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); }));

    // ───────────── Lancement ─────────────
    private bool _started;
    private string _playing = "";

    /// <summary>Lance le jeu choisi. Jeu PS2 laissé en cours : on demande d'abord s'il faut le reprendre.</summary>
    private void Play()
    {
        if (_launching || Current is not { } item) return;
        if (LeftAt(item) is not var (copy, state)) { _ = PlayAsync(null); return; }
        // Partie relancée depuis, sans l'enregistrer : la carte mémoire du jeu est peut-être plus avancée.
        bool older = item.Last > state.When;
        var resume = ("\uE81C", $"Reprendre la partie laissée {Ps2Resume.When(state.When)}", (Action)(() => { CloseMenu(); _ = PlayAsync(copy, state.Path); }));
        var normal = ("\uE768", "Démarrer normalement", (Action)(() => { CloseMenu(); _ = PlayAsync(copy); }));
        OpenMenu(item.Name, older ? "Vous avez rejoué depuis cette partie enregistrée. Si vous avez sauvegardé dans le jeu, démarrez normalement pour ne rien perdre."
            : "Reprendre repart de l'instant exact où vous avez quitté le jeu.", null, older ? [normal, resume] : [resume, normal]);
    }

    /// <summary>Partie PS2 enregistrée par PCSX2 pour ce jeu, avec l'émulateur qui la lira.</summary>
    private static (GameCopy Copy, Ps2State State)? LeftAt(Item item) =>
        item.Emu is { Console.Id: "ps2" } emu && emu.PlayCopy() is { } copy && Ps2Resume.Find(copy.Emulator, emu.Key) is { } state ? (copy, state) : null;

    private async Task PlayAsync(GameCopy? copy, string? state = null)
    {
        if (_launching || Current is not { } item) return;
        _launching = true;
        UpdateAmbience();
        _started = false;
        _playing = item.Name;
        LaunchText.Text = item.Name;
        CloseSheet();
        PressTile();
        LaunchSub.Text = "Lancement…";
        LaunchLayer.Visibility = Visibility.Visible;
        LaunchLayer.IsHitTestVisible = true;
        UiSounds.Play(UiSounds.Kind.Launch);
        SpinnerTurn.Loop(RotateTransform.AngleProperty, F(new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever }));
        if (Wide)
        {
            // La nuit tombe peu à peu sous le logo qui s'envole ; les mots suivent.
            Hold(LaunchLayer, 1);
            LaunchNight.BeginAnimation(OpacityProperty, From(0, 1, 620, Glide));
            LaunchWords.BeginAnimation(OpacityProperty, From(0, 1, 420, Glide, 420));
        }
        else
        {
            foreach (var part in new UIElement[] { LaunchNight, LaunchWords }) Hold(part, 1);
            LaunchLayer.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(Home ? 130 : 0) }));
        }
        ShowLaunchArt(item);
        if (Wide) SinkAway();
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
                        Dispatcher.BeginInvoke(() => { EmuLibrary.RecordResult(emu, chosen, started, duration); emu.RefreshPlayed(); }), state);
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
        UpdateAmbience();
        if (LaunchLayer.Visibility == Visibility.Visible) Leave(LaunchLayer, () =>
        {
            LaunchLayer.Visibility = Visibility.Collapsed;
            SpinnerTurn.Loop(RotateTransform.AngleProperty, null);   // une animation sans fin, même cachée, ferait tout redessiner sans arrêt
            LaunchBack.Source = LaunchCover.Source = LaunchLogo.Source = null;
        });
        if (Home) ShowStrip(true);   // la tuile enfoncée au lancement reprend sa taille
        else if (Wide) RiseBack();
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

    private void Play_Click(object sender, RoutedEventArgs e) => Play();

    /// <summary>Batterie de la manette à côté de son icône : quatre barres, en rouge quand elle est faible.</summary>
    private void ShowPadPower()
    {
        var pad = PadBattery.Current;
        PadBars.Show(pad);
        if (pad == null) { PadIcon.ToolTip = "Manette"; return; }
        PadBars.ToolTip = pad.Describe();
        PadIcon.ToolTip = pad.Describe();
    }

    private void OnPadLow(PadPower pad) { if (IsActive) Note($"{pad.Name} : batterie {pad.Text}. Pensez à la recharger."); }

    private void Note(string message)
    {
        NoteText.Text = message;
        var fade = F(new DoubleAnimationUsingKeyFrames());
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(4800))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(5200))));
        NoteBox.BeginAnimation(OpacityProperty, fade);
    }
}
