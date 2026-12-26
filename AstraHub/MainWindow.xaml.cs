using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

namespace AstraHub;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _pages = new();
    private string _current = "";
    private bool _background;
    private int _visibilityGeneration;
    private bool _releasePending;
    /// <summary>Image du jeu derrière la fenêtre, demandée par la page affichée.</summary>
    internal Backdrop Backdrop { get; } = new();

    /// <summary>Sur l'image d'un jeu, le dock et la barre du haut prennent la palette de nuit, même en mode Clair.</summary>
    private static readonly Brush RingBase = new SolidColorBrush(Color.FromArgb(0xE6, 0x0C, 0x0C, 0x14));
    private void OnBackdrop(bool on)
    {
        foreach (var ring in new[] { SideCpu, SideGpu, SideRam }) ring.Base = on ? RingBase : null;
        foreach (var part in new FrameworkElement[] { SideDock, ModeIcons, WindowButtons })
        {
            part.Resources.MergedDictionaries.Clear();
            if (on)
            {
                var night = ThemeService.Night();
                if (part == WindowButtons) night["TextDim"] = night["Text"];   // réduire, agrandir, fermer : bien visibles sur l'image
                part.Resources.MergedDictionaries.Add(night);
            }
            if (on) part.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
            else part.ClearValue(System.Windows.Documents.TextElement.ForegroundProperty);
        }
    }

    private LibraryView? CachedLibrary => (_pages.GetValueOrDefault("games") as HubView)?.CachedLibrary;

    internal void SetBackground(bool background)
    {
        if (background == _background) return;
        _background = background;
        _releasePending = false;
        int generation = ++_visibilityGeneration;
        if (background) ReleaseAfterDelay(generation);
        else if (CachedLibrary is { IsVisible: true } library) library.RestoreCards();
    }

    private async void ReleaseAfterDelay(int generation)
    {
        bool Stale() => generation != _visibilityGeneration || App.Quitting || Dispatcher.HasShutdownStarted;
        // Éviter de reconstruire la grille lors d'un aller-retour rapide.
        await Task.Delay(3000);
        if (Stale()) return;
        CachedLibrary?.ReleaseCards();
        Controls.CoverArt.ReleaseBackgroundCache();
        CouchWindow.Instance?.Spare();   // resté ouvert derrière la partie
        // Sans partie en cours, la page reste prête un moment : une fenêtre réduite est souvent rouverte aussitôt.
        for (int second = 0; second < 12 && !UpdateService.Playing; second++)
        {
            await Task.Delay(1000);
            if (Stale()) return;
        }
        bool parked = Park();
        // Laisser WPF traiter les déchargements avant de rendre les segments inutilisés au système.
        await Task.Delay(500);
        if (Stale()) return;
        bool dropped = _parked && await DropEngineAsync();
        if (!parked && !dropped) { ReleaseIfIdle(generation); return; }
        await Task.Delay(1000);   // le fil de rendu rend ses surfaces
        if (Stale()) return;
        // Une seule fois par réduction, même en jeu : 18 ms mesurées, sur les fils d'AstraHub.
        await Task.Run(Sweep);
    }

    /// <summary>Rend au système la mémoire qui ne sert plus. Les images ne la quittent vraiment qu'au second passage.</summary>
    private static void Sweep()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    // ───────────── Ménage tranquille, fenêtre ouverte ─────────────
    private System.Windows.Threading.DispatcherTimer? _quiet;
    private static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Page changée : trois minutes plus tard, les pages pleines d'images qu'on n'a pas revues sont rendues (mesuré après une
    /// visite de tous les onglets : 65 Mo). Une fois par visite, et seulement quand la souris et le clavier sont au repos.
    /// </summary>
    internal void PageLeft()
    {
        if (_quiet == null)
        {
            _quiet = new(System.Windows.Threading.DispatcherPriority.Background);
            _quiet.Tick += (_, _) => WhenQuiet();
        }
        _quiet.Stop();
        _quiet.Interval = QuietAfter;
        _quiet.Start();
    }

    private void WhenQuiet()
    {
        _quiet!.Stop();
        // Fenêtre cachée, mode canapé, partie ou mesure : chacun a déjà son propre ménage.
        if (_background || Views.CouchWindow.Instance != null || UpdateService.Playing || App.Perf.Measuring || App.Quitting) return;
        if (Native.IdleMs() < 4000 || _launch != null || ComponentDispatcher.IsThreadModal)
        {
            _quiet.Interval = TimeSpan.FromSeconds(5);
            _quiet.Start();
            return;
        }
        foreach (var hub in _pages.Values.OfType<HubView>()) hub.Forget();
        Controls.CoverArt.Trim(16L * 1024 * 1024);
        _ = Task.Run(Sweep);
    }

    /// <summary>
    /// Mode canapé quitté : ses grandes images et ses surfaces quittent la mémoire dès que la fenêtre principale est posée,
    /// au lieu d'y rester jusqu'à la fermeture d'AstraHub. Rien si le canapé est rouvert entre-temps, ou pendant une partie.
    /// </summary>
    internal async void AfterCouch()
    {
        await Task.Delay(1800);
        if (Views.CouchWindow.Instance != null || UpdateService.Playing || App.Perf.Measuring || App.Quitting || Dispatcher.HasShutdownStarted) return;
        Controls.CoverArt.ReleaseLarge();
        await Task.Run(Sweep);
    }

    // ───────────── Pages rendues quand AstraHub est caché ─────────────
    private bool _parked;
    private Game? _parkedGame;

    /// <summary>
    /// Rend les pages pleines d'images (accueil, fiche d'un jeu, succès, journal, performances) à la mémoire et à la carte
    /// graphique. Les autres restent : un nettoyage, un pilote ou un test en cours continue. Faux s'il n'y a rien à rendre.
    /// </summary>
    internal bool Park()
    {
        if (_parked || _launch != null || Opening || ComponentDispatcher.IsThreadModal) return false;
        _parked = true;
        if (RegularPage.Content is DashboardView) RegularPage.Content = null;
        _pages.Remove("home");
        if (CachedLibrary is { OpenedGame: { } game } library) { _parkedGame = game; library.CloseGame(); }
        foreach (var hub in _pages.Values.OfType<HubView>()) hub.Park();
        return true;
    }

    /// <summary>Remet la page que l'utilisateur avait laissée.</summary>
    internal void Unpark()
    {
        WakeEngine();
        if (!_parked) return;
        _parked = false;
        foreach (var hub in _pages.Values.OfType<HubView>()) hub.Unpark();
        if (_current.Length > 0 && !_pages.ContainsKey(_current)) { string key = _current; _current = ""; ShowPage(key); }
        if (_parkedGame is { } game && App.Library.Games.Contains(game)) CachedLibrary?.OpenGame(game);
        _parkedGame = null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    private const int ExtendedStyle = -20, ToolWindow = 0x80, AppWindow = 0x40000;

    private static bool _engineOff;
    private IntPtr? _style;   // style d'origine, pendant le passage sans bouton dans la barre des tâches

    /// <summary>
    /// Rend le moteur 3D de Windows : il garde ses surfaces tant qu'une fenêtre existe, même réduite. Mesuré : 118 Mo de carte
    /// graphique et une centaine de Mo de mémoire. Rien ne se dessine pendant ce temps ; il est recréé avant tout retour à l'écran.
    /// </summary>
    /// <remarks>Jamais quand le mode canapé est ouvert : une surface recréée une fois en place défile deux fois moins vite.</remarks>
    private async Task<bool> DropEngineAsync()
    {
        if (_engineOff || CouchWindow.Instance != null || RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly) return false;
        _engineOff = true;
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        SideDock.Opacity = .99;   // appliqué au prochain dessin seulement : un changement invisible le provoque
        if (IsVisible) return true;
        // Près de l'horloge : une fenêtre cachée ne dessine jamais. Elle passe réduite un instant, sans bouton dans la barre
        // des tâches et sans changer la fenêtre active.
        IntPtr handle = new WindowInteropHelper(this).Handle;
        _style = GetWindowLongPtr(handle, ExtendedStyle);
        SetWindowLongPtr(handle, ExtendedStyle, (IntPtr)(_style.Value.ToInt64() & ~AppWindow | ToolWindow));
        ShowWindow(handle, 7);   // SW_SHOWMINNOACTIVE
        await Task.Delay(250);
        if (!IsVisible) ShowWindow(handle, 0);
        Restyle();
        return true;
    }

    private void Restyle()
    {
        if (_style is not { } style) return;
        _style = null;
        SetWindowLongPtr(new WindowInteropHelper(this).Handle, ExtendedStyle, style);
    }

    /// <summary>Une fenêtre d'AstraHub va s'afficher : le moteur 3D revient d'abord.</summary>
    internal static void WakeEngine()
    {
        if (!_engineOff) return;
        _engineOff = false;
        RenderOptions.ProcessRenderMode = RenderMode.Default;
        if (App.Shell is not { } shell) return;
        shell.SideDock.Opacity = 1;
        shell.Restyle();
    }

    /// <summary>Taille de la fenêtre quand elle est ouverte : normale ou agrandie.</summary>
    internal WindowState OpenState { get; private set; }
    internal void Unminimize() => WindowState = OpenState;

    internal StandAside Aside { get; }
    internal void CloseLaunch() => _launch?.Close();

    internal async void ResumeBackgroundRelease()
    {
        if (!_releasePending) return;
        int generation = _visibilityGeneration;
        _releasePending = false;
        // Une bascule rapide du bandeau ne doit pas déclencher de collecte en jeu.
        await Task.Delay(5000);
        ReleaseIfIdle(generation);
    }

    private void ReleaseIfIdle(int generation)
    {
        if (generation != _visibilityGeneration || !_background || App.Quitting || Dispatcher.HasShutdownStarted) return;
        if (App.Perf.Measuring || App.Play.Current.Length != 0)
        {
            _releasePending = true;
            return;
        }
        if (Views.CouchWindow.Instance?.IsActive == true ||
            GC.GetGCMemoryInfo().TotalCommittedBytes < 16 * 1024 * 1024) return;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    public MainWindow()
    {
        InitializeComponent();
        BackdropHost.Children.Add(Backdrop);
        Aside = new StandAside(this);
        Backdrop.Changed += OnBackdrop;
        ThemeService.Changed += () => OnBackdrop(Backdrop.IsOn);
        App.Launcher.Step += OnLaunchStep;
        Closed += (_, _) => App.Launcher.Step -= OnLaunchStep;
        Activated += (_, _) => { _activatedAt = Environment.TickCount64; _launch?.Front(true); };
        Deactivated += (_, _) => _launch?.Front(false);
        PreviewMouseDown += (_, _) => _touchedAt = Environment.TickCount64;
        foreach (var button in new[] { NavHome, NavGames, NavPerf, NavMedia, NavCare })
            button.PreviewMouseLeftButtonDown += PageTransition.OnPress;

        SourceInitialized += (_, _) =>
        {
            // Coins arrondis natifs sous Windows 11 (sans effet sous Windows 10).
            int round = 2;
            Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
            StatsOverlay.Changed += () => Dispatcher.BeginInvoke(UpdateStatsIcon);
            UpdateStatsIcon();
        };
        // La croix réduit AstraHub dans la zone de notification (option) ; « Quitter » le ferme vraiment.
        Closing += (_, e) =>
        {
            if (App.Quitting || !App.Settings.CloseToTray) return;
            e.Cancel = true;
            Hide();
            App.Tray.HintOnce();
        };
        // Mesures du système au rythme de ce qui est vu : fenêtre active, en arrière-plan (jeu devant), ou cachée.
        // L'icône des modes ne s'anime que fenêtre au premier plan : rien ne tourne derrière un jeu.
        Activated += (_, _) => { App.UpdateMonitoring(); UpdateModeBars(); Dispatcher.BeginInvoke(new Action(BiosPrompt.ShowPending)); };
        Deactivated += (_, _) => { App.UpdateMonitoring(); UpdateModeBars(); };
        IsVisibleChanged += (_, _) => { UpdateModeBars(); if (IsVisible) UpdatePrompt.ShowPending(); };
        IsVisibleChanged += (_, _) => App.UpdateMonitoring();
        PadBattery.Changed += ShowBatteries;
        MouseBattery.Changed += ShowBatteries;
        ShowBatteries();
        StateChanged += (_, _) =>
        {
            App.UpdateMonitoring();
            if (WindowState != WindowState.Minimized) OpenState = WindowState;
            bool max = WindowState == WindowState.Maximized;
            Frame.Margin = new Thickness(max ? 7 : 0);
            MaxButton.Content = max ? "" : "";
        };

        if (!Admin.IsElevated)
        {
            LimitedBanner.Visibility = Visibility.Visible;
            AdminBadge.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFB, 0xBF, 0x24));
            AdminBadgeIcon.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            AdminBadge.ToolTip = "Mode limité : relancez AstraHub en administrateur pour tout débloquer";
        }

        // Suivi immédiat de la fermeture (l'événement Closed n'arrive qu'après l'animation de fondu).
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Primitives.Popup.IsOpenProperty, typeof(System.Windows.Controls.Primitives.Popup))
            .AddValueChanged(ThemePopup, (_, _) => { if (!ThemePopup.IsOpen) _themeClosedAt = Environment.TickCount64; });
        // Mode « Suivre Windows » : Windows vient de passer en clair ou en sombre.
        ThemeService.Changed += () => { AppIcon.Refresh(); RebuildPages(); };
        App.Sys.Updated += s => Dispatcher.BeginInvoke(() => UpdateSidebar(s));
        App.Boost.Changed += () => Dispatcher.BeginInvoke(UpdateModeBars);
        App.Latency.Changed += () => Dispatcher.BeginInvoke(UpdateModeBars);
        UpdateModeBars();

        Loaded += (_, _) =>
        {
            NavHome.IsChecked = true;
            if (App.RecoveredBoost)
                ShowToast(App.Boost.ResultText, App.Boost.Status == BoostStatus.Incomplete);
        };
    }

    // ───────────── Écran de lancement et fin de partie ─────────────
    private LaunchScreen? _launch;
    private long _activatedAt, _touchedAt;

    private void OnLaunchStep(Game game, LaunchStep step, string detail) => Dispatcher.BeginInvoke(() =>
    {
        try
        {
            if (step != LaunchStep.Started) { if (_launch?.Game == game) _launch.OnStep(step, detail); return; }
            _launch?.Close();
            // Un émulateur ouvert sans jeu montre sa propre bibliothèque : pas d'écran de lancement.
            bool wanted = App.Settings.LaunchScreen && IsActive && WindowState != WindowState.Minimized && (!game.Id.StartsWith("emu_") || game.RomPath.Length > 0);
            if (wanted) ShowLaunch(game);
        }
        catch (Exception e) { Log.Error("Écran de lancement", e); }
    });

    // ───────────── Ouverture d'AstraHub ─────────────
    private BootScreen? _boot;
    /// <summary>L'animation d'ouverture est à l'écran.</summary>
    internal bool Opening => _boot != null;

    internal void PlayOpening(bool sound)
    {
        if (sound) UiSounds.WarmStart();
        var boot = new BootScreen(sound);
        Grid.SetColumnSpan(boot, 2);
        Panel.SetZIndex(boot, 100);
        boot.Revealing += () =>
        {
            foreach (FrameworkElement part in new FrameworkElement[] { SideDock, Stage }) Rise(part);
        };
        boot.Done += () =>
        {
            if (_boot != boot) return;
            _boot = null;
            ((Grid)Frame.Child).Children.Remove(boot);
            if (_late is { } late) ShowToast(late.Message, late.Error);
            _late = null;
            UpdatePrompt.ShowPending();
            BiosPrompt.ShowPending();
        };
        _boot = boot;
        ((Grid)Frame.Child).Children.Add(boot);
    }

    /// <summary>La page monte à sa place en apparaissant.</summary>
    private static void Rise(FrameworkElement part)
    {
        var shift = new TranslateTransform();
        part.RenderTransform = shift;
        int rate = Math.Max(60, PageTransition.AnimationRate(part));
        DoubleAnimation Move(double from, double to, double at, double seconds)
        {
            var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { BeginTime = TimeSpan.FromSeconds(at), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Timeline.SetDesiredFrameRate(a, rate);
            return a;
        }
        var fade = Move(0, 1, .1, 1.1);
        fade.Completed += (_, _) =>
        {
            part.BeginAnimation(OpacityProperty, null);
            part.Opacity = 1;
            if (part.RenderTransform == shift) part.RenderTransform = Transform.Identity;
        };
        part.Opacity = 0;
        part.BeginAnimation(OpacityProperty, fade);
        shift.Y = 46;
        shift.BeginAnimation(TranslateTransform.YProperty, Move(46, 0, 0, 1.15));
    }

    internal LaunchScreen ShowLaunch(Game game)
    {
        var screen = new LaunchScreen(game, App.Play.Sessions);
        Grid.SetColumnSpan(screen, 2);
        Panel.SetZIndex(screen, 50);
        screen.Closed += () => { if (_launch == screen) _launch = null; };
        _launch = screen;
        ((Grid)Frame.Child).Children.Add(screen);
        return screen;
    }

    /// <summary>
    /// Une partie vient de finir : elle s'ouvre en pleine page si AstraHub est à l'écran, sauf si l'utilisateur est déjà en
    /// train de s'en servir. Rend false si rien n'a changé à l'écran.
    /// </summary>
    internal bool OfferSession(PlaySession session)
    {
        if (!UpdateService.Playing) Aside.Return();
        if (!IsVisible || WindowState == WindowState.Minimized || CouchWindow.Instance != null || _launch != null || ComponentDispatcher.IsThreadModal) return false;
        if (IsActive && _touchedAt > _activatedAt) return false;
        ShowSession(session, Origin());
        return true;
    }

    /// <summary>Ouvre une partie mesurée en pleine page ; elle se referme sur <paramref name="back"/>, sinon sur le Journal.</summary>
    internal void ShowSession(PlaySession session, Action? back = null)
    {
        Navigate("journal");
        if (_pages.GetValueOrDefault("games") is HubView games && games.Open("journal") is JournalView journal) journal.OpenSession(session, back);
    }

    /// <summary>La page affichée, pour y revenir.</summary>
    private Action? Origin()
    {
        if (_current == "settings" || _current.Length == 0) return null;
        if (_pages.GetValueOrDefault(_current) is not HubView hub) { string page = _current; return () => Navigate(page); }
        string tab = hub.Current;
        if (tab == "journal") return null;
        var game = tab == "bibliotheque" ? hub.CachedLibrary?.OpenedGame : null;
        return () => Navigate(tab == "bibliotheque" ? "library" : tab, game);
    }

    // ───────────── Navigation ─────────────
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { CommandParameter: string key }) ShowPage(key);
    }

    /// <summary>Famille de chaque page (anciens onglets) : jeux, performances, image et son, entretien.</summary>
    private static string HubOf(string page) => page switch
    {
        "library" or "emulators" or "mods" or "sauvegardes" or "journal" or "succes" => "games",
        "boost" or "latency" or "smartlatency" or "mesures" or "monitoring" => "perf",
        "picture" or "audio" or "esthetique" => "media",
        "dyson" or "reseau" or "drivers" or "security" => "care",
        _ => page,
    };

    public void Navigate(string key, Game? game = null)
    {
        Unpark();
        string hub = HubOf(key);
        RadioButton? button = hub switch { "home" => NavHome, "games" => NavGames, "perf" => NavPerf, "media" => NavMedia, "care" => NavCare, _ => null };
        if (button == null) { OpenSettings(); return; }
        button.IsChecked = true;   // déclenche ShowPage
        if (hub != key && _pages.TryGetValue(hub, out var page) && page is HubView hubView)
        {
            var view = hubView.Open(key == "library" ? "bibliotheque" : key);
            if (game != null && view is ModsView mods) mods.SelectGame(game);
            if (view is LibraryView library) { if (game != null) library.OpenGame(game); else library.CloseGame(); }
        }
    }

    /// <summary>Onglet Monitoring, sur une de ses pages (« cpu », « gpu », « ram », « disques »…).</summary>
    public void OpenMonitoring(string section)
    {
        Navigate("monitoring");
        if (_pages.TryGetValue("perf", out var page) && page is HubView hub && hub.Open("monitoring") is MonitoringView view) view.Open(section);
    }

    private static HubView Hub(string key, params HubTab[] tabs) => new(key, tabs);

    private void ShowPage(string key)
    {
        if (!IsInitialized || PageHost == null || key == _current) return;
        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "home" => new DashboardView(),
                "games" => Hub("games",
                    new HubTab("bibliotheque", "\uE7FC", "Bibliothèque", () => new LibraryView()),
                    new HubTab("emulators", "\uE990", "Émulateurs", () => new EmulatorsView()),
                    new HubTab("mods", "\uEA86", "Mods", () => new ModsView()),
                    new HubTab("sauvegardes", "\uE74E", "Sauvegardes", () => new SavesView()),
                    new HubTab("succes", "\uE734", "Succès", () => new AchievementsHall()),
                    new HubTab("journal", "\uE823", "Journal", () => new JournalView())),
                "perf" => Hub("perf",
                    new HubTab("boost", "\uE945", "Super Boost", () => new BoostView()),
                    new HubTab("latency", "\uEC4A", "Latency", () => new LatencyView()),
                    new HubTab("smartlatency", "\uE945", "Latency intelligent", () => new SmartLatencyView()),
                    new HubTab("mesures", "\uE9D9", "Mes performances", () => new PerformanceView()),
                    new HubTab("monitoring", "\uE9D2", "Monitoring", () => new MonitoringView())),
                "media" => Hub("media",
                    new HubTab("picture", "\uE7F4", "Dolby Vision", () => new PictureView()),
                    new HubTab("audio", "\uE767", "Dolby Atmos", () => new AudioView()),
                    new HubTab("esthetique", "\uE771", "Esthétique", () => new LooksView())),
                "care" => Hub("care",
                    new HubTab("dyson", "", "Dyson", () => new DysonView(), "VacuumIcon"),
                    new HubTab("controle", "\uE95E", "Contrôle", () => new CheckupView()),
                    new HubTab("reseau", "\uE701", "Réseau", () => new NetworkView()),
                    new HubTab("drivers", "\uE950", "Drivers", () => new DriversView()),
                    new HubTab("security", "\uEA18", "Sécurité", () => new SecurityView())),
                _ => new SettingsView(),
            };
            _pages[key] = page;
        }
        bool first = _current.Length == 0;
        bool settings = key == "settings";
        if (settings != (_current == "settings"))
        {
            SettingsOn.BeginAnimation(OpacityProperty, new DoubleAnimation(settings ? 1 : 0, TimeSpan.FromMilliseconds(250)));
            SettingsOutline.BeginAnimation(OpacityProperty, new DoubleAnimation(settings ? 0 : 1, TimeSpan.FromMilliseconds(250)));
        }
        static int Index(string pageKey) => pageKey switch
        {
            "home" => 0, "games" => 1, "perf" => 2, "media" => 3, "care" => 4, _ => 5
        };
        int next = Index(key), previous = Index(_current);
        DockMarker.Visibility = settings ? Visibility.Hidden : Visibility.Visible;
        double pitch = NavHome.Height + NavHome.Margin.Top + NavHome.Margin.Bottom;
        PageTransition.MoveMarker(DockMarker, MarkerShift, next * pitch, !first && !settings && previous < 5);
        _current = key;
        PageLeft();
        // Garder les deux arbres WPF pendant les allers-retours Accueil / Jeux.
        // Les fiches et les autres onglets reçoivent toujours Unloaded à leur départ.
        if (key == "games")
        {
            RegularPage.Visibility = Visibility.Collapsed;
            if (RegularPage.Content is not DashboardView) RegularPage.Content = null;
            GamesPage.Content = page;
            GamesPage.Visibility = Visibility.Visible;
        }
        else
        {
            GamesPage.Visibility = Visibility.Collapsed;
            if (key != "home" || GamesPage.Content is not HubView { CanParkLibrary: true })
                GamesPage.Content = null;
            RegularPage.Content = page;
            RegularPage.Visibility = Visibility.Visible;
        }
        if (!first) PageTransition.Play(PageHost, PageShift, 0, Math.Sign(next - previous));
    }

    // ───────────── Thèmes (bouton carré « T-shirt ») ─────────────
    private List<ThemeSwatch>? _swatches;
    private long _themeClosedAt;

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        BuildThemeChoices();
        // Un clic sur le bouton pendant que la fenêtre est ouverte la ferme d'abord (clic extérieur) : on ne la rouvre pas aussitôt.
        if (ThemePopup.IsOpen) { ThemePopup.IsOpen = false; return; }
        if (Environment.TickCount64 - _themeClosedAt < 250) return;
        ThemePopup.IsOpen = true;
    }

    /// <summary>Choix du mode (Sombre, Noir OLED, Clair, Suivre Windows) et pastilles des couleurs, aperçues dans le mode affiché.</summary>
    private void BuildThemeChoices()
    {
        ModeItems.Children.Clear();
        foreach (var mode in ThemeService.Modes)
        {
            var chip = new RadioButton
            {
                Style = (Style)FindResource("Chip"), GroupName = "ThemeMode", Content = mode.Name, IsChecked = mode.Id == ThemeService.Mode,
                Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(11, 6, 11, 6),
            };
            if (mode.Id == "auto") chip.ToolTip = "Clair ou sombre comme Windows, et change avec lui";
            chip.Checked += (_, _) =>
            {
                if (App.Settings.ThemeMode == mode.Id) return;
                App.Settings.ThemeMode = mode.Id;
                ApplyTheme();
            };
            ModeItems.Children.Add(chip);
        }
        _swatches = ThemeService.Themes.Select(t => new ThemeSwatch(t, ThemeService.Shown)).ToList();
        foreach (var s in _swatches) s.SetCurrent(s.Def.Id == ThemeService.Current);
        ThemeItems.ItemsSource = _swatches;
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ThemeSwatch swatch) return;
        App.Settings.Theme = swatch.Def.Id;
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        ThemeService.Apply(App.Settings.ThemeMode, App.Settings.Theme);
        App.SaveSettings();
        AppIcon.Refresh();
        BuildThemeChoices();
        RebuildPages();
    }

    /// <summary>Les pages construisent une partie de leur contenu en code : on les recrée avec les couleurs du thème.</summary>
    private void RebuildPages()
    {
        string key = _current;
        GamesPage.Content = null;
        RegularPage.Content = null;
        _pages.Clear();
        if (!_parked)   // caché : la page sera créée au retour, avec les nouvelles couleurs
        {
            _current = "";
            if (key.Length > 0) ShowPage(key);
        }
        UpdateModeBars();   // couleurs du nouveau thème
    }

    // ───────────── Barres d'état des modes ─────────────
    private bool _boostOn, _latencyOn, _boostMoving, _latencyMoving;

    /// <summary>
    /// Pastille des batteries : manette et souris, chacune seulement si elle est détectée et donne son niveau.
    /// Aucun appareil : pas de pastille. Rouge quand la batterie est faible, petit éclair vert en charge.
    /// </summary>
    private void ShowBatteries()
    {
        var pad = PadBattery.Current;
        var mouse = MouseBattery.Current;
        BatteryPill.Visibility = pad == null && mouse == null ? Visibility.Collapsed : Visibility.Visible;
        PadPart.Visibility = pad == null ? Visibility.Collapsed : Visibility.Visible;
        MousePart.Visibility = mouse == null ? Visibility.Collapsed : Visibility.Visible;
        BatterySep.Visibility = pad != null && mouse != null ? Visibility.Visible : Visibility.Collapsed;
        if (pad != null)
        {
            PadText.Text = pad.Text;
            PadCharge.Visibility = pad.Charging ? Visibility.Visible : Visibility.Collapsed;
            Tone(PadGlyph, PadText, pad.Low);
            PadPart.ToolTip = pad.Describe() + (pad.Low ? "\nPensez à la recharger." : "");
            System.Windows.Automation.AutomationProperties.SetHelpText(PadPart, pad.Describe());
        }
        if (mouse != null)
        {
            MouseText.Text = mouse.Text;
            MouseCharge.Visibility = mouse.Charging ? Visibility.Visible : Visibility.Collapsed;
            Tone(MouseGlyph, MouseText, mouse.Low);
            MousePart.ToolTip = mouse.Describe() + (mouse.Low ? "\nPensez à la recharger." : "");
            System.Windows.Automation.AutomationProperties.SetHelpText(MousePart, mouse.Describe());
        }

        static void Tone(TextBlock glyph, TextBlock text, bool low)
        {
            glyph.SetResourceReference(TextBlock.ForegroundProperty, low ? "Bad" : "Accent");
            text.SetResourceReference(TextBlock.ForegroundProperty, low ? "Bad" : "Text");
        }
    }

    /// <summary>
    /// Deux icônes, une par mode, chacune avec son animation : Super Boost (éclair aux couleurs du thème, une charge de
    /// lumière remonte l'éclair) et Latency (cible cyan, un radar tourne autour). Éteintes au repos. Les animations
    /// s'arrêtent quand AstraHub n'est pas au premier plan : rien ne tourne derrière un jeu.
    /// </summary>
    private void UpdateModeBars()
    {
        if (BoostIcon == null) return;
        bool boost = App.Boost.IsActive, latency = App.Latency.IsActive;
        bool visible = IsActive && IsVisible && WindowState != WindowState.Minimized;
        BoostIcon.ToolTip = "Super Boost • " + App.Boost.Label + "\nCliquer pour le régler";
        LatencyIcon.ToolTip = (latency ? $"Latency actif depuis le {App.Latency.ActiveSince:dd/MM à HH:mm}" : "Latency inactif") + "\nCliquer pour le régler";
        System.Windows.Automation.AutomationProperties.SetHelpText(BoostIcon, App.Boost.Label);
        System.Windows.Automation.AutomationProperties.SetHelpText(LatencyIcon, latency ? "actif" : "inactif");
        if (LatencyOn.Fill == null || LatencyOn.Fill.IsFrozen || !ReferenceEquals(LatencyOn.Tag, FindResource("Accent2")))
        {
            // Dégradé de Latency : cyan du thème vers le vert « actif », refait à chaque thème.
            LatencyOn.Fill = new LinearGradientBrush(((SolidColorBrush)FindResource("Accent2")).Color, ((SolidColorBrush)FindResource("Good")).Color, 45);
            LatencyOn.Tag = FindResource("Accent2");
        }
        Light(BoostOn, BoostOutline, BoostPop, boost, ref _boostOn);
        Light(LatencyOn, LatencyOutline, LatencyPop, latency, ref _latencyOn);

        // Super Boost : la charge remonte l'éclair, puis une courte pause.
        bool boostMove = boost && visible;
        if (boostMove != _boostMoving)
        {
            _boostMoving = boostMove;
            if (boostMove)
            {
                var sweep = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
                sweep.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                sweep.KeyFrames.Add(new EasingDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.9)), new SineEase { EasingMode = EasingMode.EaseInOut }));
                sweep.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.6))));
                BoostChargeMove.Loop(TranslateTransform.YProperty, sweep);
                BoostCharge.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
            }
            else
            {
                BoostChargeMove.Loop(TranslateTransform.YProperty, null);
                BoostCharge.BeginAnimation(OpacityProperty, new DoubleAnimation(boost ? 0.55 : 0, TimeSpan.FromMilliseconds(250)));
            }
        }
        else if (!boost) BoostCharge.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));

        // Latency : le radar tourne autour de la cible.
        bool latencyMove = latency && visible;
        if (latencyMove != _latencyMoving)
        {
            _latencyMoving = latencyMove;
            if (latencyMove) LatencyTurn.Loop(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
            else LatencyTurn.Loop(RotateTransform.AngleProperty, null);
        }
        LatencyRadar.BeginAnimation(OpacityProperty, new DoubleAnimation(latency ? 1 : 0, TimeSpan.FromMilliseconds(300)));
    }

    /// <summary>Allume ou éteint une icône ; à l'allumage, petit rebond.</summary>
    private static void Light(UIElement on, UIElement outline, ScaleTransform pop, bool active, ref bool was)
    {
        on.BeginAnimation(OpacityProperty, new DoubleAnimation(active ? 1 : 0, TimeSpan.FromMilliseconds(350)));
        outline.BeginAnimation(OpacityProperty, new DoubleAnimation(active ? 0 : 1, TimeSpan.FromMilliseconds(350)));
        if (active && !was)
        {
            var bounce = new DoubleAnimationUsingKeyFrames();
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(1.25, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560)), new ElasticEase { Oscillations = 1, Springiness = 4 }));
            pop.BeginAnimation(ScaleTransform.ScaleXProperty, bounce);
            pop.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
        }
        was = active;
    }

    /// <summary>Paramètres : hors du menu ; les entrées du menu se désélectionnent (un clic dessus y ramène).</summary>
    private void OpenSettings()
    {
        foreach (var nav in new[] { NavHome, NavGames, NavPerf, NavMedia, NavCare }) nav.IsChecked = false;
        ShowPage("settings");
    }

    private void SettingsIcon_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void BoostIcon_Click(object sender, RoutedEventArgs e) => Navigate("boost");

    // ───────────── Mesures en jeu (bouton carré « compteur », Ctrl+Maj+F) ─────────────
    private System.Windows.Threading.DispatcherTimer? _statsLive;

    private void UpdateStatsIcon()
    {
        bool on = App.Settings.Stats.Enabled && App.Settings.Stats.Overlay;
        StatsIcon.Opacity = App.Settings.Stats.Enabled ? 1 : 0.5;
        StatsOn.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(220)));
        System.Windows.Automation.AutomationProperties.SetHelpText(StatsIcon, on ? "affichage en jeu actif" : "affichage en jeu inactif");
    }

    private void StatsIcon_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = App.Settings.Stats.Enabled;
        StatsEnabledToggle.IsChecked = enabled;
        StatsEnabledNote.Text = enabled ? "Activées pendant vos parties" : "Désactivées : rien n'est mesuré";
        StatsOptionsPanel.IsEnabled = enabled;
        StatsOptionsPanel.Opacity = enabled ? 1 : 0.4;
        StatsOverlayToggle.IsChecked = App.Settings.Stats.Overlay;
        StatsReportToggle.IsChecked = App.Settings.Stats.Report;
        StatsCorners.Children.Clear();
        foreach (var (key, glyph, name) in new[] { ("haut-gauche", "↖", "En haut à gauche"), ("haut-droite", "↗", "En haut à droite"), ("bas-gauche", "↙", "En bas à gauche"), ("bas-droite", "↘", "En bas à droite") })
        {
            var b = new Button
            {
                Content = glyph, ToolTip = name, Width = 40, Height = 30, Margin = new Thickness(0, 0, 6, 0), FontSize = 15,
                Style = (Style)FindResource("GhostButton"),
            };
            if (App.Settings.Stats.Corner == key) { b.BorderBrush = (Brush)FindResource("Accent2"); b.Foreground = (Brush)FindResource("Accent2"); }
            b.Click += (_, _) => { App.Settings.Stats.Corner = key; App.SaveSettings(); StatsIcon_Click(sender, e); };
            StatsCorners.Children.Add(b);
        }
        RefreshStatsLive();
        RefreshLaboRow();
        StatsPopup.IsOpen = true;
        if (_statsLive == null)
        {
            _statsLive = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _statsLive.Tick += (_, _) => { if (StatsPopup.IsOpen) RefreshStatsLive(); else { _statsLive.Stop(); App.Perf.Release(); } };
        }
        if (!_statsLive.IsEnabled) { App.Perf.Want(); _statsLive.Start(); }
    }

    private Game? _laboGame;

    /// <summary>Le Labo du dernier jeu PC joué, dans le panneau Mesures.</summary>
    private void RefreshLaboRow()
    {
        try
        {
            var sessions = App.Play.Sessions;
            _laboGame = sessions.Where(s => s.Key.StartsWith("pc:")).OrderByDescending(s => s.Start)
                .Select(s => App.Library.Games.FirstOrDefault(g => "pc:" + g.Id == s.Key)).FirstOrDefault(g => g != null && g.HasProfiles);
            if (_laboGame == null) { LaboRow.Visibility = Visibility.Collapsed; return; }
            LaboRowIcon.Content ??= AstraHub.Controls.LabIcon.Create(28);
            LaboRowText.Text = Views.LaboPanel.Summary(_laboGame, sessions.Where(s => s.Key == "pc:" + _laboGame.Id).ToList());
            LaboRow.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { Log.Error("Labo / panneau Mesures", ex); LaboRow.Visibility = Visibility.Collapsed; }
    }

    private void LaboRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        StatsPopup.IsOpen = false;
        if (_laboGame != null) Navigate("library", _laboGame);
    }

    private void RefreshStatsLive()
    {
        var live = App.Perf.Last;
        if (!App.Settings.Stats.Enabled) { StatsLive.Text = "Mesures désactivées : aucun suivi des images, ni affichage en jeu, ni rapport de fin de partie."; StatsCpuNote.Visibility = StatsLicense.Visibility = Visibility.Collapsed; return; }
        if (App.Perf.Problem.Length > 0) StatsLive.Text = App.Perf.Problem;
        else if (live is { Pid: > 0, Frames: { } f })
        {
            string name = "";
            try { name = System.Diagnostics.Process.GetProcessById(live.Pid).ProcessName; } catch { }
            StatsLive.Text = $"{name} : {f.Fps:0} FPS · 1 % low {f.Low1Fps:0}" + (double.IsNaN(f.LatencyMs) ? "" : $" · {f.LatencyMs:0.0} ms") + (f.Mode.Length > 0 ? "\n" + f.Mode : "");
            if (live.Stutters >= 0)
                StatsLive.Text += "\n" + (live.Stutters == 0 ? "Aucune saccade depuis le début de la partie"
                    : $"{live.Stutters} saccade{(live.Stutters > 1 ? "s" : "")} depuis le début de la partie"
                      + (live.StutterCause is { } c ? $" · dernière à {live.StutterAt:HH:mm:ss} : {Services.StutterProbe.Describe(c)} (probable)" : ""));
        }
        else StatsLive.Text = "Aucun jeu en cours : lancez un jeu pour voir ses mesures ici.";
        string cpu = CpuTemp.Value is double t ? $"Processeur {t:0} °C" : CpuTemp.Status.Length > 0 ? "Température du processeur : " + CpuTemp.Status.ToLowerInvariant() : "";
        if (live?.GpuTemp is double g) cpu += (cpu.Length > 0 ? " · " : "") + $"carte graphique {g:0} °C";
        StatsCpuNote.Text = cpu;
        StatsCpuNote.Visibility = cpu.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatsLicense.Visibility = CpuTemp.IsAmd && !App.Settings.Stats.AmdLicense ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StatsOverlay_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Stats.Overlay = StatsOverlayToggle.IsChecked == true;
        App.SaveSettings();
        StatsOverlay.Apply();
        UpdateStatsIcon();
    }

    private void StatsEnabled_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Stats.Enabled = StatsEnabledToggle.IsChecked == true;
        App.Perf.SettingsChanged();
        App.SaveSettings();
        StatsOverlay.Apply();
        UpdateStatsIcon();
        StatsIcon_Click(sender, e);
    }

    private void StatsReport_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Stats.Report = StatsReportToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void StatsLicense_Click(object sender, RoutedEventArgs e)
    {
        StatsPopup.IsOpen = false;
        if (StatsOverlay.AskAmdLicense()) ShowToast("Température du processeur activée.", false);
    }
    private void LatencyIcon_Click(object sender, RoutedEventArgs e) => Navigate("latency");

    // ───────────── Mode canapé (bouton carré « manette », F11) ─────────────
    private void Couch_Click(object sender, RoutedEventArgs e) => CouchWindow.Open();

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        // N'importe quelle touche passe l'animation d'ouverture ; Alt, Ctrl, Maj et Windows gardent leur rôle.
        if (_boot != null && e.Key is not (System.Windows.Input.Key.System or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin) && System.Windows.Input.Keyboard.Modifiers == 0)
        {
            _boot.Skip();
            e.Handled = true;
            return;
        }
        _touchedAt = Environment.TickCount64;
        if (e.Key == System.Windows.Input.Key.F11) { CouchWindow.Open(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    // ───────────── Indicateurs ─────────────
    private void UpdateSidebar(SystemMonitor.Snapshot s)
    {
        SideCpu.Value = s.Cpu;
        SideCpuText.Text = $"{s.Cpu:0} %";
        SideRam.Value = s.RamPercent;
        SideRamText.Text = $"{s.RamPercent:0} %";
        SideGpu.Value = s.Gpu ?? 0;
        SideGpuText.Text = s.Gpu is double g ? $"{g:0} %" : "N/D";
    }

    // ───────────── Notifications ─────────────
    public void ShowToast(string message, bool error)
    {
        if (Opening) _late = (message, error);   // l'animation d'ouverture le cacherait : montré juste après
        else ToastBox.Show(message, error);
    }
    private (string Message, bool Error)? _late;

    // ───────────── Barre de titre ─────────────
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Elevate_Click(object sender, RoutedEventArgs e)
    {
        if (Admin.RelaunchElevated()) Application.Current.Shutdown();
        else ShowToast("Élévation refusée : AstraHub reste en mode limité.", true);
    }
}

/// <summary>Pastille d'un thème dans la fenêtre de choix.</summary>
public class ThemeSwatch : Observable
{
    private Brush _border = Brushes.Transparent;
    public ThemeDef Def { get; }
    public string Name => Def.Name;
    public string AutomationId => "Theme_" + Def.Id;
    public Brush BgBrush { get; }
    public Brush CardBrush { get; }
    public Brush GradientBrush { get; }
    public Brush BorderBrush { get => _border; private set => Set(ref _border, value); }

    public Brush TextBrush { get; }
    private readonly Color _accent;
    private readonly bool _light;

    public ThemeSwatch(ThemeDef def, string shown)
    {
        Def = def;
        var (bg, card, a, b) = ThemeService.Preview(shown, def);
        _accent = a;
        _light = shown == "clair";
        BgBrush = new SolidColorBrush(bg);
        CardBrush = new SolidColorBrush(card);
        GradientBrush = new LinearGradientBrush(a, b, 0);
        TextBrush = new SolidColorBrush(_light ? ThemeService.Parse("#141722") : ThemeService.Parse("#E9ECF5"));
    }

    public void SetCurrent(bool current) =>
        BorderBrush = current ? new SolidColorBrush(_accent) : new SolidColorBrush(_light ? Color.FromArgb(0x24, 0x14, 0x17, 0x22) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
}
