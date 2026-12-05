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
        public Emulator? App;   // l'émulateur lui-même
        public string Key => Game != null ? "pc:" + Game.Id : Emu != null ? "emu:" + Emu.Key : "app:emu_" + App!.Id;
        public string Name => Game?.Name ?? Emu?.Title ?? App!.Name;
        public DateTime Last;
        public SaveTarget Target => Game != null ? SaveTarget.Of(Game) : SaveTarget.Of(Emu!);
    }
    private sealed record Shelf(string Name, List<Item> Items);

    private const double Slot = 186, CoverHeight = 232, Left = 96;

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
    /// <summary>« jeux » : jeux PC et reprises ; « emulateurs » : consoles et émulateurs.</summary>
    private string _mode = "jeux";
    private bool _emuLoaded, _sheet;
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
        Root.Children.Add(_beat);
        SourceInitialized += (_, _) => CoverScreen();
        Loaded += async (_, _) =>
        {
            _input.Tick += (_, _) => _pad.Poll(IsActive);
            Fast(IsActive);
            if (!_fast) _input.Start();
            _clock.Tick += (_, _) => Tick();
            _clock.Start();
            Tick();
            BuildShelves();
            PlayIntro();
            if (App.Settings.Couch.PauseMedia) _ = PauseMedia();
            await LoadEmuAsync();
        };
        Closed += (_, _) =>
        {
            Fast(false);
            _ = MediaPause.ResumeAsync();
            _input.Stop();
            _clock.Stop();
            App.Launcher.Status -= OnStatus;
            PadBattery.Changed -= ShowPadPower;
            PadBattery.WentLow -= OnPadLow;
            App.Launcher.GameStarted -= OnGameStarted;
            App.Launcher.Finished -= OnGameFinished;
            if (Instance == this) Instance = null;
            Mouse.OverrideCursor = null;
            App.UpdateMonitoring();
        };
        Activated += (_, _) => { if (IsLoaded) Fast(true); App.UpdateMonitoring(); if (_launching && _started) EndLaunch(); };
        Deactivated += (_, _) => { if (IsLoaded) Fast(false); App.UpdateMonitoring(); Mouse.OverrideCursor = null; };
        _pad.Pressed += p => { _padUsed = true; OnPad(p); };
        // Manette-jauge toujours affichée : estompée sans manette, pleine quand une manette est connectée.
        _pad.KindChanged += () => { PadIcon.Opacity = _pad.Kind.Length > 0 ? 1 : 0.35; ShowLegend(); };
        PadIcon.ToolTip = "Manette";
        PadBattery.Changed += ShowPadPower;
        PadBattery.WentLow += OnPadLow;
        ShowPadPower();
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

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("602D4995-B13A-429b-A66E-1935E44F4317"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList2
    {
        void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h);
        void MarkFullscreenWindow(IntPtr h, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool fullscreen);
    }
    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList { }

    /// <summary>
    /// Place la fenêtre sur tout l'écran, moins la dernière ligne de pixels, bouchée par une bande d'un pixel de la couleur du
    /// fond. Une fenêtre qui couvre l'écran exactement (ou le dépasse) est prise par Windows et le pilote graphique pour un jeu
    /// en plein écran : la cadence de WPF s'y dérègle (mesuré sur un écran 280 Hz : 115 à 140 images en retard toutes les 5 s,
    /// contre aucune ainsi). La barre des tâches est prévenue que la fenêtre est en plein écran : elle reste cachée.
    /// </summary>
    public static Window Cover(Window owner, IntPtr hwnd, System.Drawing.Rectangle bounds)
    {
        for (int i = 0; i < 2; i++) SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height - 1, 0x0004 | 0x0020);
        // Bande du bas : fenêtre rattachée au mode canapé (passe devant ou derrière avec lui, se ferme avec lui), jamais active.
        var strip = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false,
            Background = new SolidColorBrush(Color.FromRgb(0x06, 0x08, 0x0D)), Owner = owner, Width = 1, Height = 1, Left = -32000, Top = -32000,
        };
        strip.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(strip).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x00000080);   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
        };
        strip.Show();
        SetWindowPos(new WindowInteropHelper(strip).Handle, IntPtr.Zero, bounds.X, bounds.Bottom - 1, bounds.Width, 1, 0x0010 | 0x0020);   // SWP_NOACTIVATE
        try
        {
            var bar = (ITaskbarList2)new TaskbarList();
            bar.HrInit();
            bar.MarkFullscreenWindow(hwnd, true);
        }
        catch (Exception ex) { Log.Error("Mode canapé : barre des tâches", ex); }
        return strip;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    private static int GetWindowLong(IntPtr h, int i) => (int)GetWindowLongPtr(h, i);
    private static void SetWindowLong(IntPtr h, int i, int v) => SetWindowLongPtr(h, i, v);
    private Window? _strip;

    /// <summary>Tout l'écran qui contient la fenêtre principale (pixels réels, quelle que soit l'échelle de chaque écran).</summary>
    private void CoverScreen()
    {
        var main = App.Shell;
        IntPtr reference = main != null ? new WindowInteropHelper(main).Handle : new WindowInteropHelper(this).Handle;
        var screen = System.Windows.Forms.Screen.FromHandle(reference);
        var bounds = screen.Bounds;
        _rate = Rate(Screens.CurrentHz(screen.DeviceName));
        Box.MaxRate = _rate;
        _strip?.Close();
        _strip = Cover(this, new WindowInteropHelper(this).Handle, bounds);
    }

    /// <summary>Fréquence des animations : celle de l'écran (mesuré sur 280 Hz : une image toutes les 3,6 ms, sans à-coup ; la moitié, 140, donne une cadence irrégulière).</summary>
    public static int Rate(int hz) => hz < 50 ? 60 : Math.Min(hz, 500);

    private void Front()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    // ───────────── Surveillance des à-coups ─────────────
    // Tant que le mode canapé est devant : une image en retard (plus de 25 ms et plus de 4 rafraîchissements) est comptée,
    // avec ce qui occupait le fil d'interface (opérations de plus de 12 ms) et les nettoyages mémoire de .NET. Un résumé
    // va dans le journal toutes les 5 s, seulement s'il y a eu un à-coup : de quoi trouver la cause exacte chez l'utilisateur.
    private static readonly System.Reflection.FieldInfo? OpMethod = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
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
        Report();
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
            _beat.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever }));
        }
        else
        {
            CompositionTarget.Rendering -= OnFrame;
            Watch(false);
            CouchBoost.Set(false);
            _beat.BeginAnimation(OpacityProperty, null);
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
        _pad.Poll(IsActive);
        if (PadIcon.IsVisible) PadIcon.Tick(dt);
        if (!IsActive || MenuLayer.Visibility == Visibility.Visible) return;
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
        var consoles = EmuLibrary.Shelves(_emu).Select(s => new Shelf(s.Console.Name, s.Games.Select(g => new Item { Emu = g, Last = App.Play.LastPlayed("emu:" + g.Key) ?? default }).ToList())).ToList();
        var emuItems = consoles.SelectMany(c => c.Items).ToList();
        List<Item> Recent(IEnumerable<Item> items) => items.Where(i => i.Last != default).OrderByDescending(i => i.Last).Take(14).ToList();
        if (_mode == "jeux")
        {
            var recent = Recent(pc.Concat(emuItems));
            if (recent.Count > 0) shelves.Add(new Shelf("Reprendre", recent));
            if (pc.Count > 0) shelves.Add(new Shelf("Tous les jeux PC", pc));
            var steam = pc.Where(i => i.Game!.Source == GameSource.Steam).ToList();
            if (steam.Count > 0 && steam.Count < pc.Count)
            {
                shelves.Add(new Shelf("Steam", steam));
                shelves.Add(new Shelf("Hors Steam", pc.Except(steam).ToList()));
            }
            var tuned = pc.Where(i => i.Game!.Settings.Profile != LaunchProfile.None).ToList();
            if (tuned.Count > 0) shelves.Add(new Shelf("Avec un profil", tuned));
        }
        else
        {
            var recent = Recent(emuItems);
            if (recent.Count > 0) shelves.Add(new Shelf("Reprendre", recent));
            shelves.AddRange(consoles);
            if (emuItems.Count > 0 && consoles.Count > 1) shelves.Add(new Shelf("Tous les jeux", emuItems.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList()));
            var apps = App.Settings.Emulators.Where(x => x.Exists).Select(x => new Item { App = x, Last = App.Play.LastPlayed("app:emu_" + x.Id) ?? default }).ToList();
            if (apps.Count > 0) shelves.Add(new Shelf("Mes émulateurs", apps));
        }
        _shelves = shelves;
        ShowModes();
        Empty.Visibility = shelves.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _mode == "jeux" ? "Aucun jeu dans la bibliothèque pour l'instant."
            : !_emuLoaded ? "Lecture de vos jeux d'émulateurs…" : "Aucun émulateur pour l'instant.\nOuvrez le menu rapide (Start, ou Tab au clavier) pour les chercher sur ce PC.";
        int shelf = Math.Max(0, shelves.FindIndex(s => s.Name == name));
        int index = keep == null || shelves.Count == 0 ? 0 : Math.Max(0, shelves[shelf].Items.FindIndex(i => i.Key == keep));
        GoTo(shelf, index, true);
    }

    private void GoTo(int shelf, int index, bool rebuild)
    {
        if (_shelves.Count == 0)
        {
            Tabs.Children.Clear();
            foreach (var v in _visuals.Values) Strip.Children.Remove(v);
            _visuals.Clear();
            Position.Text = "";
            Info.Visibility = BoxHost.Visibility = TabRow.Visibility = Visibility.Collapsed;
            return;
        }
        Info.Visibility = BoxHost.Visibility = TabRow.Visibility = Visibility.Visible;
        _shelf = Math.Clamp(shelf, 0, _shelves.Count - 1);
        _index = Math.Clamp(index, 0, _shelves[_shelf].Items.Count - 1);
        _positions[_mode + _shelves[_shelf].Name] = _index;
        if (rebuild)
        {
            ShowTabs();
            foreach (var v in _visuals.Values) Strip.Children.Remove(v);
            _visuals.Clear();
            StripShift.BeginAnimation(TranslateTransform.XProperty, null);
            StripShift.X = TargetShift();
            Strip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))));
        }
        else StripShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(TargetShift(), TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));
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
        // Beaucoup de consoles : la ligne glisse pour garder l'étagère choisie visible.
        Tabs.UpdateLayout();
        if (Tabs.Children.Count > _shelf && Tabs.Children[_shelf] is FrameworkElement tab)
        {
            double right = tab.TranslatePoint(new Point(tab.ActualWidth, 0), Tabs).X, width = Tabs.Children.OfType<FrameworkElement>().Sum(c => c.ActualWidth + 32);
            double shift = width <= TabClip.MaxWidth ? 0 : -Math.Max(0, Math.Min(width - TabClip.MaxWidth, right - TabClip.MaxWidth * 0.6));
            TabShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(shift, TimeSpan.FromMilliseconds(240))));
        }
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
        Root.Children.Add(_intro);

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

        // 4) L'écran se dévoile
        Reveal(RevealAt);
    }

    private void Reveal(double at)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        void Slide(UIElement e, DependencyProperty property, double from, double to, double delay, double length)
        {
            e.BeginAnimation(property, F(new DoubleAnimation(from, to, TimeSpan.FromSeconds(length)) { BeginTime = TimeSpan.FromSeconds(at + delay), EasingFunction = ease }));
            _revealed.Add((e, property));
        }
        void Enter(FrameworkElement e, double dx, double dy, double delay, double length = 0.55)
        {
            // Décalage : celui de l'élément s'il en a un (le jeu choisi glisse déjà ainsi), sinon un nouveau.
            TranslateTransform? shift = e.RenderTransform as TranslateTransform;
            if (shift == null && (e.RenderTransform == null || e.RenderTransform.Value.IsIdentity && e.RenderTransform is not TransformGroup)) e.RenderTransform = shift = new TranslateTransform();
            if (shift != null && shift.IsFrozen) e.RenderTransform = shift = new TranslateTransform();
            Slide(e, OpacityProperty, 0, 1, delay, length * 0.8);
            if (shift != null) { shift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(dx, 0, TimeSpan.FromSeconds(length)) { BeginTime = TimeSpan.FromSeconds(at + delay), EasingFunction = ease })); shift.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(dy, 0, TimeSpan.FromSeconds(length)) { BeginTime = TimeSpan.FromSeconds(at + delay), EasingFunction = ease })); }
        }
        if (Modes.Parent is FrameworkElement header && header.Parent is FrameworkElement top) Enter(top, 0, -36, 0);
        Enter(TabRow, 0, -24, 0.08);
        Enter(Info, -70, 0, 0.16, 0.7);
        Enter(Legend, 0, 30, 0.5);
        Enter(Position, 0, 30, 0.5);
        Enter(BoxHost, 0, 0, 0.22, 0.7);
        var pop = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            BoxZoom.BeginAnimation(p, F(new DoubleAnimation(0.78, 1, TimeSpan.FromSeconds(0.75)) { BeginTime = TimeSpan.FromSeconds(at + 0.22), EasingFunction = pop }));
        _ = Task.Delay(TimeSpan.FromSeconds(at + 0.6)).ContinueWith(_ => Dispatcher.BeginInvoke(() => Box.Shine(0)));
        // Les jaquettes montent une à une.
        foreach (var (index, v) in _visuals.OrderBy(x => x.Key))
        {
            double delay = 0.3 + Math.Max(0, index - _index + 1) * 0.05;
            double y0 = Canvas.GetTop(v);
            v.BeginAnimation(Canvas.TopProperty, F(new DoubleAnimation(y0 + 120, y0, TimeSpan.FromSeconds(0.6)) { BeginTime = TimeSpan.FromSeconds(at + delay), EasingFunction = ease }));
            var target = v.Opacity;
            v.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, index == _index ? 1 : 0.62, TimeSpan.FromSeconds(0.45)) { BeginTime = TimeSpan.FromSeconds(at + delay) }));
        }
    }

    /// <summary>Passe directement à l'écran des jeux.</summary>
    private void SkipIntro()
    {
        if (_intro == null) return;
        foreach (var (e, p) in _revealed) e.BeginAnimation(p, null);
        foreach (var e in new UIElement[] { TabRow, Info, Legend, Position }) if (e is FrameworkElement f && f.RenderTransform is TranslateTransform t) { t.BeginAnimation(TranslateTransform.XProperty, null); t.BeginAnimation(TranslateTransform.YProperty, null); }
        if (Modes.Parent is FrameworkElement h && h.Parent is FrameworkElement top && top.RenderTransform is TranslateTransform tt) { tt.BeginAnimation(TranslateTransform.XProperty, null); tt.BeginAnimation(TranslateTransform.YProperty, null); }
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) BoxZoom.BeginAnimation(p, null);
        foreach (var v in _visuals.Values) v.BeginAnimation(Canvas.TopProperty, null);
        ShowStrip();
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
        _ = Task.Delay(250).ContinueWith(_ => Dispatcher.BeginInvoke(() => Root.Children.Remove(intro)));
    }

    // ───────────── Modes ─────────────
    private void ShowModes()
    {
        Modes.Children.Clear();
        foreach (var (key, icon, text) in new[] { ("jeux", "\uE7FC", "Jeux PC"), ("emulateurs", "\uE990", "Émulateurs") })
        {
            bool on = key == _mode;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = icon, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 21, Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = text, FontSize = 23, FontWeight = FontWeights.SemiBold });
            var pill = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 8, 26, 10), Child = row, Cursor = Cursors.Hand, Background = Brushes.Transparent, Opacity = on ? 1 : 0.62 };
            if (on) pill.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
            pill.MouseLeftButtonDown += (_, _) => SetMode(key);
            Modes.Children.Add(pill);
        }
    }

    private void SetMode(string mode)
    {
        if (mode == _mode || _launching) return;
        CloseSheet();
        _mode = mode;
        _shelf = 0;
        _index = 0;
        BuildShelves();
        Stage.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(300))));
    }

    // ───────────── Vue en grand ─────────────
    /// <summary>Boîte en grand, à tourner au stick droit, avec la fiche du jeu quand elle existe.</summary>
    private async void OpenSheet(Item item)
    {
        if (item.Emu is not { } emu) return;
        _sheet = true;
        Info.Visibility = Visibility.Collapsed;
        TabRow.Opacity = Strip.Opacity = Position.Opacity = 0;
        Strip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(200))));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BoxZoom.BeginAnimation(ScaleTransform.ScaleXProperty, F(new DoubleAnimation(1.42, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease }));
        BoxZoom.BeginAnimation(ScaleTransform.ScaleYProperty, F(new DoubleAnimation(1.42, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease }));
        BoxMove.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(110, TimeSpan.FromMilliseconds(380)) { EasingFunction = ease }));
        SheetWhere.Text = emu.Console.Name.ToUpper();
        SheetTitle.Text = emu.Title;
        SheetText.Text = "Recherche de la fiche du jeu…";
        SheetFacts.Text = "";
        Sheet.Visibility = Visibility.Visible;
        Sheet.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))));
        ShowLegend();
        try
        {
            var hq = RomCovers.ResolveHqAsync(emu.Query);
            var found = RomCovers.SheetAsync(emu.Query);
            if (await hq is string file && _sheet && Current == item && CoverArt.Load(file, 1400) is { } image) Box.Source = image;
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
        _sheet = false;
        Sheet.Visibility = Visibility.Collapsed;
        Info.Visibility = Visibility.Visible;
        TabRow.Opacity = Position.Opacity = 1;
        Strip.BeginAnimation(OpacityProperty, F(new DoubleAnimation(1, TimeSpan.FromMilliseconds(240))));
        foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) BoxZoom.BeginAnimation(p, F(new DoubleAnimation(1, TimeSpan.FromMilliseconds(260))));
        BoxMove.BeginAnimation(TranslateTransform.YProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(260))));
        Box.ResetView();
        ShowLegend();
    }

    private void SwitchShelf(int shelf)
    {
        if (_shelves.Count == 0) return;
        shelf = (shelf + _shelves.Count) % _shelves.Count;
        if (shelf == _shelf) return;
        GoTo(shelf, _positions.GetValueOrDefault(_mode + _shelves[shelf].Name), true);
    }

    private void Move(int delta)
    {
        if (_launching || _sheet || _shelves.Count == 0) return;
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
            var anim = F(new DoubleAnimation(on ? 1.13 : 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            v.BeginAnimation(OpacityProperty, F(new DoubleAnimation(on ? 1 : 0.62, TimeSpan.FromMilliseconds(220))));
            ((Border)((Grid)v).Children[1]).Opacity = on ? 1 : 0;
        }
        Position.Text = $"{_index + 1} / {items.Count}";
    }

    private FrameworkElement MakeCover(Item item, int index)
    {
        ImageSource? source = item.Emu?.Cover ?? (ImageSource?)((System.Windows.Data.IValueConverter)Application.Current.FindResource("Cover")).Convert(item.Game?.CoverPath ?? item.App?.IconPath ?? "", typeof(ImageSource), null!, null!);
        bool icon = item.Game?.CoverIsIcon == true || item.App != null || source == null;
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
        Where.Text = (item.Emu?.Console.Name ?? (item.App != null ? item.App.Platform : item.Game!.Source == GameSource.Steam ? "Steam" : "PC")).ToUpper();
        Dot.Fill = item.Emu?.AccentBrush ?? (Brush)FindResource("Accent");
        Tint(((SolidColorBrush)Dot.Fill).Color);
        GameTitle.Text = item.Name;
        GameTitle.FontSize = item.Name.Length > 34 ? 58 : 74;
        GameTitle.LineHeight = item.Name.Length > 34 ? 67 : 84;
        var copy = item.Emu?.PlayCopy();
        With.Text = copy == null ? "" : "avec " + copy.Emulator.Name;
        PlayButton.Content = item.App != null ? "Ouvrir" : item.Game?.IsRunning == true ? "En cours" : item.Last == default ? "Jouer" : "Reprendre";
        PlayButton.IsEnabled = item.Game != null || item.App != null || copy != null;
        Facts.Children.Clear();
        double total = App.Play.TotalMinutes(item.Key);
        if (total >= 1) AddFact("\uE823", PlayTracker.Duration(total));
        if (item.App is { } app)
        {
            int count = _emu.Count(g => g.Copies.Any(c => c.Emulator.Id == app.Id));
            AddFact("\uE7FC", count == 1 ? "1 jeu" : $"{count} jeux");
            var built = EmuLibrary.BuildDate(app.ExePath);
            if (built != DateTime.MinValue) AddFact("\uE787", "Version du " + built.ToString("d MMM yyyy"));
            if (EmuTuning.Supports(app) && App.Settings.Emu.Optimize) AddFact("\uE9F5", "Réglages optimisés");
        }
        else AddFact("\uE81C", item.Last == default ? "Jamais lancé" : EmuGame.Ago(item.Last));
        if (item.Emu != null && App.Settings.Emu.AutoBest && item.Emu.Copies.Where(c => c.Emulator.Exists).Select(c => c.Emulator.Id).Distinct().Count() > 1) AddFact("\uE735", item.Emu.Best().Reason);
        ShowProfiles(item);
        ShowLegend();
        ShowBox(item);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Info.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0.15, 1, TimeSpan.FromMilliseconds(300))));
        InfoShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(22, 0, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease }));
        BoxHost.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0.1, 1, TimeSpan.FromMilliseconds(320))));
        // Fond et état des sauvegardes : après un court arrêt sur le jeu, pas pendant un défilement rapide.
        _ = Task.Delay(220).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            if (token != _shown || Current != item) return;
            ShowBackdrop(item, token);
            if (item.App != null) return;
            var target = item.Target;
            Task.Run(() => SaveBackup.Versions(target).FirstOrDefault()).ContinueWith(t => Dispatcher.BeginInvoke(() =>
            {
                if (token == _shown && t.Status == TaskStatus.RanToCompletion && t.Result is { } v) AddFact("\uE74E", "Sauvegardé " + SaveBackup.Ago(v.Created));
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
                AddFact("\uE895", "Mis à jour " + patch.When);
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
        if (MenuLayer.Visibility != Visibility.Visible || MenuTitle.Text != "Actualités" || Current != item) return;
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

    /// <summary>Couleur d'ambiance : celle de la console, ou celle du thème pour un jeu PC.</summary>
    private void Tint(Color c)
    {
        GlowIn.BeginAnimation(GradientStop.ColorProperty, F(new ColorAnimation(Color.FromArgb(0x4C, c.R, c.G, c.B), TimeSpan.FromMilliseconds(450))));
        GlowOut.BeginAnimation(GradientStop.ColorProperty, F(new ColorAnimation(Color.FromArgb(0, c.R, c.G, c.B), TimeSpan.FromMilliseconds(450))));
    }

    /// <summary>Profils de lancement (jeux PC seulement).</summary>
    private void ShowProfiles(Item item)
    {
        Profiles.Children.Clear();
        if (item.Game is not { } game || !GameProfiles.Allowed(game)) return;
        foreach (var p in GameProfiles.All)
        {
            bool on = game.Settings.Profile == p;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = GameProfiles.Icon(p), FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = GameProfiles.Name(p), FontSize = 20, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal });
            var pill = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 8, 18, 9), Margin = new Thickness(0, 0, 10, 0), BorderThickness = new Thickness(2), Child = row, Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(on ? (byte)0x30 : (byte)0x10, 0xFF, 0xFF, 0xFF)), BorderBrush = Brushes.Transparent, Opacity = on ? 1 : 0.6 };
            if (on) pill.SetResourceReference(Border.BorderBrushProperty, "AccentGradient");
            pill.MouseLeftButtonDown += (_, _) => SetProfile(item, p);
            Profiles.Children.Add(pill);
        }
    }

    private void SetProfile(Item item, LaunchProfile p)
    {
        if (item.Game is not { } game || !GameProfiles.Allowed(game)) return;
        GameProfiles.Select(game, p);
        ShowProfiles(item);
        Note($"{GameProfiles.Name(p)} : {GameProfiles.Hint(p)}");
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
        bool icon = item.App != null || item.Game is { } g && (g.CoverIsIcon || g.CoverPath.Length == 0 || !File.Exists(g.CoverPath));
        IconBox.Visibility = icon ? Visibility.Visible : Visibility.Collapsed;
        Box.Visibility = icon ? Visibility.Collapsed : Visibility.Visible;
        Box.ResetView();
        if (icon)
        {
            BoxHost.Width = 374;
            string path = item.Game?.CoverPath ?? item.App?.IconPath ?? "";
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
        BoxHost.Width = image == null ? 374 : Math.Clamp(BoxHost.Height * image.PixelWidth / image.PixelHeight, 280, 660);
        Box.EdgeBrush = null;
        Box.Depth = 0;
        Box.SpineSource = null;
        Box.BackSource = null;
        Box.PlasticBrush = null;
        Box.Shape = null;
        Box.RimColor = null;
        Box.Source = image;
        Sharpen(item, item.Game.CoverPath);
    }

    private readonly Dictionary<string, BitmapSource> _sharp = new();

    /// <summary>
    /// Jaquette en grande taille, lue hors du fil d'interface : le défilement ne s'arrête jamais pour décoder une image.
    /// Elle est aussi mise d'avance au format d'affichage de WPF : sinon le fil de rendu la convertissait en arrivant,
    /// et sur un écran 280 Hz cela pouvait faire sauter quelques images juste après le changement de jeu.
    /// </summary>
    private async void Sharpen(Item item, string path)
    {
        if (!_sharp.TryGetValue(path, out var big))
        {
            try { big = await Task.Run(() => Displayable(CoverArt.Load(path, 900))); }
            catch (Exception ex) { Log.Error("Mode canapé : jaquette en grand", ex); return; }
            if (big == null) return;
            if (_sharp.Count >= 12) _sharp.Clear();   // une douzaine de jaquettes prêtes, une trentaine de Mo au plus
            _sharp[path] = big;
        }
        if (Current == item && !_sheet) Box.Source = big;
    }

    /// <summary>Image copiée au format natif du rendu (Pbgra32), figée : prête à afficher sans travail sur le fil de rendu.</summary>
    private static BitmapSource? Displayable(BitmapSource? source)
    {
        if (source == null || source.Format == PixelFormats.Pbgra32) return source;
        var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        int w = converted.PixelWidth, h = converted.PixelHeight;
        var pixels = new byte[w * h * 4];
        converted.CopyPixels(pixels, w * 4, 0);
        var ready = BitmapSource.Create(w, h, source.DpiX, source.DpiY, PixelFormats.Pbgra32, null, pixels, w * 4);
        ready.Freeze();
        return ready;
    }

    private bool _backFlip;
    private readonly Dictionary<string, BitmapSource> _blurred = new();

    /// <summary>Fond flouté du jeu choisi. Il est préparé hors du fil d'interface : le fabriquer ici coûtait 9 à 14 ms, soit
    /// 3 à 5 images perdues en plein défilement sur un écran 280 Hz.</summary>
    private async void ShowBackdrop(Item item, int token)
    {
        if (!_blurred.TryGetValue(item.Key, out var back))
        {
            var emu = item.Emu?.Cover as BitmapSource;
            if (emu is { IsFrozen: false }) emu = emu.CanFreeze ? (BitmapSource)emu.GetAsFrozen() : null;
            string? path = item.Emu == null && item.Game is { CoverIsIcon: false } g ? g.CoverPath : null;
            try { back = await Task.Run(() => (emu ?? CoverArt.Load(path, 220)) is { } source ? Blur(source) : null); }
            catch (Exception ex) { Log.Error("Mode canapé : fond flouté", ex); back = null; }
            if (back != null) { if (_blurred.Count > 60) _blurred.Clear(); _blurred[item.Key] = back; }
            if (token != _shown || Instance != this) return;
        }
        var (show, hide) = _backFlip ? (BackA, BackB) : (BackB, BackA);
        _backFlip = !_backFlip;
        show.Source = back;
        show.BeginAnimation(OpacityProperty, F(new DoubleAnimation(back == null ? 0 : 0.95, TimeSpan.FromMilliseconds(600))));
        hide.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, TimeSpan.FromMilliseconds(600))));
    }

    /// <summary>
    /// Jaquette recadrée en 16:9 et floutée une seule fois, en petit (320×180) : aucun effet à recalculer en grand.
    /// Calcul direct sur les pixels (trois passes de flou en boîte, proches d'un flou gaussien), possible hors du fil d'interface.
    /// </summary>
    [ThreadStatic] private static byte[]? _px;
    [ThreadStatic] private static float[]? _blurA, _blurB;
    [ThreadStatic] private static byte[]? _out;

    private static BitmapSource Blur(BitmapSource source)
    {
        const int w = 320, h = 180, margin = 40, r = 8;
        BitmapSource bgra = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);   // format natif du rendu WPF : rien à convertir à l'affichage
        // Remplissage d'une zone un peu plus grande que l'image finale (les bords flous restent pleins), puis recadrage au centre.
        double scale = Math.Max((w + 2.0 * margin) / bgra.PixelWidth, (h + 2.0 * margin) / bgra.PixelHeight);
        var scaled = new TransformedBitmap(bgra, new ScaleTransform(scale, scale));
        int sw = scaled.PixelWidth, sh = scaled.PixelHeight;
        // Tampons gardés d'un jeu à l'autre (un par fil) : pas 3 Mo de mémoire neuve à chaque jeu, donc pas de grand
        // nettoyage mémoire de .NET qui figerait l'image de temps en temps.
        int size = sw * sh * 4;
        if (_px == null || _px.Length < size) { _px = new byte[size]; _blurA = new float[size]; _blurB = new float[size]; }
        byte[] px = _px;
        float[] a = _blurA!, b = _blurB!;
        scaled.CopyPixels(new Int32Rect(0, 0, sw, sh), px, sw * 4, 0);
        for (int i = 0; i < size; i++) a[i] = px[i];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxBlur(a, b, sw, sh, r, true);
            BoxBlur(b, a, sw, sh, r, false);
        }
        int ox = (sw - w) / 2, oy = (sh - h) / 2;
        var output = _out ??= new byte[w * h * 4];   // recopié par BitmapSource.Create : réutilisable
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w * 4; x++)
                output[y * w * 4 + x] = (byte)Math.Clamp(a[((y + oy) * sw + ox) * 4 + x] + 0.5f, 0, 255);
        var bmp = BitmapSource.Create(w, h, 96, 96, bgra.Format, null, output, w * 4);
        bmp.Freeze();
        return bmp;
    }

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
        if (_intro != null) { SkipIntro(); return; }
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
        if (_sheet)
        {
            switch (p)
            {
                case Pad.B or Pad.Back: CloseSheet(); break;
                case Pad.X: Flip(); break;
                case Pad.A: CloseSheet(); _ = PlayAsync(null); break;
                case Pad.Left: Box.SpinTo(Box.Spin - 90); break;
                case Pad.Right: Box.SpinTo(Box.Spin + 90); break;
            }
            return;
        }
        switch (p)
        {
            case Pad.LT: SetMode("jeux"); break;
            case Pad.RT: SetMode("emulateurs"); break;
            case Pad.Start: OpenQuickMenu(); break;
            case Pad.X when Current?.Game is { } pc: if (GameProfiles.Allowed(pc)) SetProfile(Current, GameProfiles.Next(pc.Settings.Profile)); break;
            case Pad.X when Current?.Emu != null: OpenSheet(Current); break;
            case Pad.X: break;
            case Pad.Left: Move(-1); break;
            case Pad.Right: Move(1); break;
            case Pad.Up or Pad.LB: SwitchShelf(_shelf - 1); break;
            case Pad.Down or Pad.RB: SwitchShelf(_shelf + 1); break;
            case Pad.A: _ = PlayAsync(null); break;
            case Pad.Y: OpenGameMenu(); break;
            case Pad.B or Pad.Back: OpenExitMenu(); break;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_intro != null) { SkipIntro(); e.Handled = true; return; }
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

    private void ShowLegend()
    {
        bool ps = _pad.Kind == "playstation", pad = _pad.Kind.Length > 0;
        Legend.Children.Clear();
        void Add(string xbox, string sony, string key, string text)
        {
            Legend.Children.Add(Glyph(pad ? ps ? sony : xbox : key));
            Legend.Children.Add(new TextBlock { Text = text, FontSize = 20, Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0xCA, 0xD6)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 34, 0) });
        }
        if (_sheet) { Add("X", "□", "R", "Retourner"); Add("A", "✕", "Entrée", "Jouer"); Add("B", "○", "Échap", "Revenir"); }
        else
        {
            Add("A", "✕", "Entrée", Current?.App != null ? "Ouvrir" : "Jouer");
            if (Current?.Game is { } game && GameProfiles.Allowed(game)) Add("X", "□", "P", "Profil");
            else if (Current?.Emu != null) Add("X", "□", "R", "Voir la boîte");
            Add("Y", "△", "M", "Options");
            Add("☰", "OPT", "Tab", "Menu rapide");
            Add("B", "○", "Échap", "Quitter");
        }
        if (Legend.Children[^1] is FrameworkElement last) last.Margin = new Thickness(12, 0, 0, 0);
        GlyphLT.Child = Glyph(pad ? ps ? "L2" : "LT" : "F1");
        GlyphRT.Child = Glyph(pad ? ps ? "R2" : "RT" : "F2");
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
            MenuLayer.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))));
            MenuShift.BeginAnimation(TranslateTransform.XProperty, F(new DoubleAnimation(80, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));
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
        if (item.App is { } app) { OpenEmulatorMenu(item, app); return; }
        var items = new List<(string, string, Action)> { ("\uE768", item.Last == default ? "Jouer" : "Reprendre", () => { CloseMenu(); _ = PlayAsync(null); }) };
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
        if (item.Game is { } pcGame && GameProfiles.Allowed(pcGame)) items.Add((GameProfiles.Icon(pcGame.Settings.Profile), "Profil : " + GameProfiles.Name(pcGame.Settings.Profile), () => OpenProfileMenu(item, pcGame)));
        if (item.Game is { HasNews: true } news) items.Add(("\uE8A5", "Actualités du jeu", () => _ = OpenNews(item, news)));
        items.Add(("\uE74E", "Sauvegarder maintenant", () => { CloseMenu(); _ = BackupAsync(item); }));
        items.Add(("\uE81C", "Remettre une sauvegarde", () => OpenVersions(item)));
        items.Add(("\uE8BB", "Fermer ce menu", CloseMenu));
        double total = App.Play.TotalMinutes(item.Key);
        OpenMenu(item.Name, total >= 1 ? $"{PlayTracker.Duration(total)} de jeu" : "", null, items.ToArray());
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

    private void OpenEmulatorMenu(Item item, Emulator app) => OpenMenu(app.Name, app.Platform, null,
        ("\uE768", "Ouvrir l'émulateur", () => { CloseMenu(); _ = PlayAsync(null); }),
        ("\uE7FC", "Voir ses jeux", () =>
        {
            CloseMenu();
            var first = _emu.FirstOrDefault(g => g.Copies.Any(c => c.Emulator.Id == app.Id));
            int shelf = first == null ? -1 : _shelves.FindIndex(s => s.Name == first.Console.Name);
            if (shelf >= 0) GoTo(shelf, 0, true); else Note("Aucun jeu trouvé pour cet émulateur.");
        }),
        ("\uE8BB", "Fermer ce menu", CloseMenu));

    // ───────────── Menu rapide ─────────────
    private void OpenQuickMenu()
    {
        string watts = App.Power.Last is { Complete: true } w ? $"Processeur {w.Cpu:0} W · carte graphique {w.Gpu:0} W" : "";
        OpenMenu("Menu rapide", watts, null,
            ("\uE945", App.Boost.IsActive ? "Super Boost : actif" : "Super Boost : inactif", () => _ = Toggle("Super Boost", App.Boost.IsActive, () => App.Boost.Apply(), () => App.Boost.Restore())),
            ("\uEC4A", App.Latency.IsActive ? "Latency : actif" : "Latency : inactif", () => _ = Toggle("Latency", App.Latency.IsActive, () => App.Latency.Apply(), () => App.Latency.Restore())),
            ("\uE7F4", "Image : " + PictureService.Profile(App.Settings.Picture.Active).Name, () => OpenMenu("Image", "Profil appliqué tout de suite.", OpenQuickMenu,
                PictureService.Profiles.Select(p => ("\uE7F4", p.Name + (p.Id == App.Settings.Picture.Active ? "  ✓" : ""), (Action)(() => _ = Run("Image " + p.Name, () => App.Picture.Apply(p.Id))))).ToArray())),
            ("\uE767", "Son : " + AudioService.Theme(App.Settings.Audio.Active).Name, () => OpenMenu("Son", "Thème appliqué tout de suite.", OpenQuickMenu,
                AudioService.Themes.Select(t => ("\uE767", t.Name + (t.Id == App.Settings.Audio.Active ? "  ✓" : ""), (Action)(() => _ = Run("Son " + t.Name, () => App.Audio.Apply(t.Id))))).ToArray())),
            ("\uE9D9", "Libérer la mémoire", () => _ = Run("Mémoire libérée", () => { App.CleanRam(); return new List<string>(); })),
            ("\uE990", "Réglages des émulateurs", OpenEmuSettings),
            ("\uE714", "Fluidité du mode canapé", OpenCouchSettings),
            ("\uE7E8", "Quitter ou mettre en veille", OpenExitMenu));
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
        OpenMenu("Fluidité du mode canapé", "Vidéos et musiques en pause pendant le mode canapé, priorité processeur et carte graphique tant qu'il est devant.", OpenQuickMenu,
            ("\uE714", "Vidéos en pause à l'ouverture : " + (o.PauseMedia ? "oui" : "non"), () => { o.PauseMedia = !o.PauseMedia; App.SaveSettings(); OpenCouchSettings(); }),
            ("\uE945", "Priorité au mode canapé : " + (o.Priority ? "oui" : "non"), () => { o.Priority = !o.Priority; App.SaveSettings(); CouchBoost.Set(o.Priority && IsActive); OpenCouchSettings(); }),
            ("\uE72B", "Retour", OpenQuickMenu));
    }

    /// <summary>Met en pause ce qui joue (vidéo, musique) : relancé à la fermeture du mode canapé.</summary>
    private async Task PauseMedia()
    {
        try
        {
            var names = await MediaPause.PauseAsync();
            if (names.Count > 0) Note("Lecture en pause (" + string.Join(", ", names) + ") : reprise en quittant le mode canapé.");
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
            ("\uE72C", "Relire mes jeux", async () => { CloseMenu(); Note("Lecture des dossiers de jeux…"); await LoadEmuAsync(); Note("Jeux à jour."); }),
            ("\uE721", "Chercher des émulateurs sur ce PC", () => _ = DetectEmulators()),
            ("\uE72B", "Retour", OpenQuickMenu));
    }

    private async Task DetectEmulators()
    {
        CloseMenu();
        Note("Recherche des émulateurs…");
        try
        {
            var found = await Task.Run(() => EmulatorService.Detect(App.Settings.Emulators.ToList()));
            foreach (var emu in found) { await EmulatorService.EnsureIconAsync(emu); App.Settings.Emulators.Add(emu); }
            App.Settings.EmulatorsScanned = true;
            App.SaveSettings();
            if (found.Count > 0)
            {
                foreach (var emu in found)
                    foreach (string folder in await Task.Run(() => EmulatorService.SuggestRomFolders(emu)))
                        if (!emu.RomFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) emu.RomFolders.Add(folder);
                App.SaveSettings();
                await LoadEmuAsync();
                SetMode("emulateurs");
            }
            Note(found.Count == 0 ? "Aucun nouvel émulateur trouvé." : $"{found.Count} émulateur{(found.Count > 1 ? "s" : "")} : {string.Join(", ", found.Select(f => f.Name))}.");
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
        ("\uE8A7", "Retour à AstraHub", () => { Close(); App.ShowMain(); }),
        ("\uE708", "Mettre le PC en veille", () => OpenMenu("Mettre le PC en veille ?", "Les jeux en cours restent ouverts.", OpenExitMenu,
            ("\uE711", "Annuler", OpenExitMenu),
            ("\uE708", "Mettre en veille", () => { CloseMenu(); System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); }))));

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
        CloseSheet();
        LaunchSub.Text = "Lancement…";
        LaunchLayer.Visibility = Visibility.Visible;
        SpinnerTurn.BeginAnimation(RotateTransform.AngleProperty, F(new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever }));
        LaunchLayer.BeginAnimation(OpacityProperty, F(new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))));
        bool ok;
        try
        {
            if (item.Game is { } game) ok = await App.Launcher.LaunchAsync(game);
            else if (item.App is { } app) ok = await EmulatorsView.LaunchAsync(app, null);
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
        SpinnerTurn.BeginAnimation(RotateTransform.AngleProperty, null);   // une animation sans fin, même cachée, ferait tout redessiner sans arrêt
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

    /// <summary>Batterie de la manette à côté de son icône : pourcentage (ou niveau), en rouge quand elle est faible.</summary>
    private void ShowPadPower()
    {
        var pad = PadBattery.Current;
        PadIcon.Show(pad);
        PadPower.Visibility = pad == null || pad.Wired ? Visibility.Collapsed : Visibility.Visible;
        if (pad == null) { PadIcon.ToolTip = "Manette"; return; }
        PadPower.Text = (pad.Charging ? "⚡ " : "") + pad.Text;
        PadPower.Foreground = pad.Low ? (Brush)FindResource("Bad") : new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF));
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
