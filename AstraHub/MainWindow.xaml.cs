using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

namespace AstraHub;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _pages = new();
    private string _current = "";

    public MainWindow()
    {
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            // Coins arrondis natifs sous Windows 11 (sans effet sous Windows 10).
            int round = 2;
            Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
            InstanceSignal.Listen(this, App.ShowMain, App.Quit);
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
        Activated += (_, _) => { App.UpdateMonitoring(); UpdateModeBars(); };
        Deactivated += (_, _) => { App.UpdateMonitoring(); UpdateModeBars(); };
        IsVisibleChanged += (_, _) => UpdateModeBars();
        IsVisibleChanged += (_, _) => App.UpdateMonitoring();
        StateChanged += (_, _) =>
        {
            App.UpdateMonitoring();
            bool max = WindowState == WindowState.Maximized;
            Frame.Margin = new Thickness(max ? 7 : 0);
            MaxButton.Content = max ? "" : "";
        };

        if (!Admin.IsElevated)
        {
            LimitedBanner.Visibility = Visibility.Visible;
            AdminBadge.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFB, 0xBF, 0x24));
            AdminBadgeIcon.Foreground = AdminBadgeText.Foreground = (Brush)FindResource("Warn");
            AdminBadgeText.Text = "Mode limité";
        }

        // Suivi immédiat de la fermeture (l'événement Closed n'arrive qu'après l'animation de fondu).
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Primitives.Popup.IsOpenProperty, typeof(System.Windows.Controls.Primitives.Popup))
            .AddValueChanged(ThemePopup, (_, _) => { if (!ThemePopup.IsOpen) _themeClosedAt = Environment.TickCount64; });
        App.Sys.Updated += s => Dispatcher.BeginInvoke(() => UpdateSidebar(s));
        App.Boost.Changed += () => Dispatcher.BeginInvoke(UpdateModeBars);
        App.Latency.Changed += () => Dispatcher.BeginInvoke(UpdateModeBars);
        UpdateModeBars();
        App.Launcher.Status += (_, message) => App.Toast(message);

        Loaded += (_, _) =>
        {
            NavHome.IsChecked = true;
            if (App.RecoveredBoost)
                ShowToast("Un Super Boost était resté actif : les réglages Windows d'origine ont été restaurés.", false);
        };
    }

    // ───────────── Navigation ─────────────
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { CommandParameter: string key }) ShowPage(key);
    }

    /// <summary>Famille de chaque page (anciens onglets) : jeux, performances, image et son, entretien.</summary>
    private static string HubOf(string page) => page switch
    {
        "library" or "emulators" or "mods" or "sauvegardes" or "journal" => "games",
        "boost" or "latency" => "perf",
        "picture" or "audio" => "media",
        "dyson" or "drivers" or "security" => "care",
        _ => page,
    };

    public void Navigate(string key, Game? game = null)
    {
        string hub = HubOf(key);
        var button = hub switch { "home" => NavHome, "games" => NavGames, "perf" => NavPerf, "media" => NavMedia, "care" => NavCare, _ => NavSettings };
        button.IsChecked = true;   // déclenche ShowPage
        if (hub != key && _pages.TryGetValue(hub, out var page) && page is HubView hubView)
        {
            var view = hubView.Open(key == "library" ? "bibliotheque" : key);
            if (game != null && view is ModsView mods) mods.SelectGame(game);
        }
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
                    new HubTab("journal", "\uE823", "Journal", () => new JournalView())),
                "perf" => Hub("perf",
                    new HubTab("boost", "\uE945", "Super Boost", () => new BoostView()),
                    new HubTab("latency", "\uEC4A", "Latency", () => new LatencyView())),
                "media" => Hub("media",
                    new HubTab("picture", "\uE7F4", "Dolby Vision", () => new PictureView()),
                    new HubTab("audio", "\uE767", "Dolby Atmos", () => new AudioView())),
                "care" => Hub("care",
                    new HubTab("dyson", "", "Dyson", () => new DysonView(), "VacuumIcon"),
                    new HubTab("drivers", "\uE950", "Drivers", () => new DriversView()),
                    new HubTab("security", "\uEA18", "Sécurité", () => new SecurityView())),
                _ => new SettingsView(),
            };
            _pages[key] = page;
        }
        _current = key;
        PageHost.Content = page;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)));
        PageShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
    }

    // ───────────── Thèmes (bouton carré « T-shirt ») ─────────────
    private List<ThemeSwatch>? _swatches;
    private long _themeClosedAt;

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        _swatches ??= ThemeService.Themes.Select(t => new ThemeSwatch(t)).ToList();
        foreach (var s in _swatches) s.SetCurrent(s.Def.Id == ThemeService.Current);
        ThemeItems.ItemsSource = _swatches;
        // Un clic sur le bouton pendant que la fenêtre est ouverte la ferme d'abord (clic extérieur) : on ne la rouvre pas aussitôt.
        if (ThemePopup.IsOpen) { ThemePopup.IsOpen = false; return; }
        if (Environment.TickCount64 - _themeClosedAt < 250) return;
        ThemePopup.IsOpen = true;
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ThemeSwatch swatch) return;
        ThemeService.Apply(swatch.Def.Id);
        AppIcon.Refresh();
        App.Settings.Theme = swatch.Def.Id;
        App.SaveSettings();
        foreach (var s in _swatches!) s.SetCurrent(s == swatch);
        RebuildPages();
    }

    /// <summary>Les pages construisent une partie de leur contenu en code : on les recrée avec les couleurs du thème.</summary>
    private void RebuildPages()
    {
        string key = _current;
        _pages.Clear();
        _current = "";
        if (key.Length > 0) ShowPage(key);
        UpdateModeBars();   // couleurs du nouveau thème
    }

    // ───────────── Barres d'état des modes ─────────────
    private int _waves = -1;
    private bool _wasOn;

    /// <summary>
    /// Une icône pour Super Boost et Latency : éteinte au repos ; allumée (dégradé du thème, halo) quand l'un est actif,
    /// avec une onde qui part de l'icône (deux ondes quand les deux le sont). Les ondes s'arrêtent fenêtre en arrière-plan.
    /// </summary>
    private void UpdateModeBars()
    {
        if (ModeButton == null) return;
        bool boost = App.Boost.IsActive, latency = App.Latency.IsActive, on = boost || latency;
        ModeButton.ToolTip = (boost ? $"Super Boost actif depuis {App.Boost.ActiveSince:HH:mm}" : "Super Boost inactif") + "\n"
            + (latency ? $"Latency actif depuis le {App.Latency.ActiveSince:dd/MM à HH:mm}" : "Latency inactif") + "\nCliquer pour les régler";
        System.Windows.Automation.AutomationProperties.SetHelpText(ModeButton, ModeButton.ToolTip.ToString());
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ModeOn.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(350)));
        ModeOutline.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0 : 1, TimeSpan.FromMilliseconds(350)));
        if (on && !_wasOn)
        {
            // Allumage : petit rebond de l'icône.
            var pop = new DoubleAnimationUsingKeyFrames();
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), ease));
            pop.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), new ElasticEase { Oscillations = 1, Springiness = 4 }));
            ModePop.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            ModePop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
        _wasOn = on;
        int waves = !on || !IsActive || !IsVisible || WindowState == WindowState.Minimized ? 0 : boost && latency ? 2 : 1;
        if (waves == _waves) return;
        _waves = waves;
        void Wave(Border ring, ScaleTransform scale, bool run, double delay)
        {
            if (!run)
            {
                foreach (var p in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) scale.BeginAnimation(p, null);
                ring.BeginAnimation(OpacityProperty, null);
                ring.Opacity = 0;
                return;
            }
            var grow = new DoubleAnimation(1, 1.75, TimeSpan.FromSeconds(1.9)) { BeginTime = TimeSpan.FromSeconds(delay), RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0, TimeSpan.FromSeconds(1.9)) { BeginTime = TimeSpan.FromSeconds(delay), RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease });
        }
        Wave(ModeWave, ModeWaveScale, waves >= 1, 0);
        Wave(ModeWave2, ModeWaveScale2, waves >= 2, 0.95);
    }

    private void ModeButton_Click(object sender, RoutedEventArgs e) => Navigate(App.Latency.IsActive && !App.Boost.IsActive ? "latency" : "boost");

    // ───────────── Mode canapé (bouton carré « manette », F11) ─────────────
    private void Couch_Click(object sender, RoutedEventArgs e) => CouchWindow.Open();

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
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
        ToastText.Text = message;
        ToastDot.Fill = (Brush)FindResource(error ? "Bad" : "Accent2");
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(error ? 6500 : 4000))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(error ? 6900 : 4400))));
        ToastBox.BeginAnimation(OpacityProperty, fade);
        ToastShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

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

    public ThemeSwatch(ThemeDef def)
    {
        Def = def;
        BgBrush = new SolidColorBrush(ThemeService.Parse(def.Bg));
        CardBrush = new SolidColorBrush(ThemeService.Parse(def.Card));
        GradientBrush = new LinearGradientBrush(ThemeService.Parse(def.Accent), ThemeService.Parse(def.Accent2), 0);
    }

    public void SetCurrent(bool current) =>
        BorderBrush = current ? new SolidColorBrush(ThemeService.Parse(Def.Accent)) : new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
}