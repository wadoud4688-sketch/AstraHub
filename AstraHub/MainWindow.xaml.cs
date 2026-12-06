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
            RegisterStatsHotkey();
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
        IsVisibleChanged += (_, _) => { UpdateModeBars(); if (IsVisible) UpdatePrompt.ShowPending(); };
        IsVisibleChanged += (_, _) => App.UpdateMonitoring();
        PadBattery.Changed += ShowPadBattery;
        ShowPadBattery();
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
        "dyson" or "reseau" or "drivers" or "security" => "care",
        _ => page,
    };

    public void Navigate(string key, Game? game = null)
    {
        string hub = HubOf(key);
        RadioButton? button = hub switch { "home" => NavHome, "games" => NavGames, "perf" => NavPerf, "media" => NavMedia, "care" => NavCare, _ => null };
        if (button == null) { OpenSettings(); return; }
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
                    new HubTab("reseau", "\uE701", "Réseau", () => new NetworkView()),
                    new HubTab("drivers", "\uE950", "Drivers", () => new DriversView()),
                    new HubTab("security", "\uEA18", "Sécurité", () => new SecurityView())),
                _ => new SettingsView(),
            };
            _pages[key] = page;
        }
        _current = key;
        bool settings = key == "settings";
        SettingsOn.BeginAnimation(OpacityProperty, new DoubleAnimation(settings ? 1 : 0, TimeSpan.FromMilliseconds(250)));
        SettingsOutline.BeginAnimation(OpacityProperty, new DoubleAnimation(settings ? 0 : 1, TimeSpan.FromMilliseconds(250)));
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
    private bool _boostOn, _latencyOn, _boostMoving, _latencyMoving;

    /// <summary>Tuile de la batterie de la manette : niveau dessiné dans la pile, rouge quand elle est faible.</summary>
    private void ShowPadBattery()
    {
        var pad = PadBattery.Current;
        PadBatteryIcon.Visibility = pad == null ? Visibility.Collapsed : Visibility.Visible;
        if (pad == null) return;
        PadBatteryFill.Width = Math.Max(1.5, 14.5 * pad.Fill);
        if (pad.Low) PadBatteryTile.Fill = (Brush)FindResource("Bad");
        else PadBatteryTile.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentGradient");
        PadBatteryIcon.ToolTip = pad.Describe() + (pad.Low ? "\nPensez à la recharger." : "");
        System.Windows.Automation.AutomationProperties.SetHelpText(PadBatteryIcon, pad.Describe());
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
        BoostIcon.ToolTip = (boost ? $"Super Boost actif depuis {App.Boost.ActiveSince:HH:mm}" : "Super Boost inactif") + "\nCliquer pour le régler";
        LatencyIcon.ToolTip = (latency ? $"Latency actif depuis le {App.Latency.ActiveSince:dd/MM à HH:mm}" : "Latency inactif") + "\nCliquer pour le régler";
        System.Windows.Automation.AutomationProperties.SetHelpText(BoostIcon, boost ? "actif" : "inactif");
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
                BoostChargeMove.BeginAnimation(TranslateTransform.YProperty, sweep);
                BoostCharge.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
            }
            else
            {
                BoostChargeMove.BeginAnimation(TranslateTransform.YProperty, null);
                BoostCharge.BeginAnimation(OpacityProperty, new DoubleAnimation(boost ? 0.55 : 0, TimeSpan.FromMilliseconds(250)));
            }
        }
        else if (!boost) BoostCharge.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));

        // Latency : le radar tourne autour de la cible.
        bool latencyMove = latency && visible;
        if (latencyMove != _latencyMoving)
        {
            _latencyMoving = latencyMove;
            if (latencyMove) LatencyTurn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
            else LatencyTurn.BeginAnimation(RotateTransform.AngleProperty, null);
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
    private const int StatsHotkeyId = 0xA570;
    private System.Windows.Threading.DispatcherTimer? _statsLive;

    private void RegisterStatsHotkey()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        // Ctrl+Maj+F, sans répétition : fonctionne même quand le jeu est au premier plan.
        if (!RegisterHotKey(hwnd, StatsHotkeyId, 0x0002 | 0x0004 | 0x4000, 0x46)) Log.Info("Raccourci Ctrl+Maj+F déjà pris par une autre application.");
        HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == 0x0312 && (int)w == StatsHotkeyId) { StatsOverlay.Toggle(); handled = true; }
            return IntPtr.Zero;
        });
        StatsOverlay.Changed += () => Dispatcher.BeginInvoke(UpdateStatsIcon);
        StatsOverlay.Apply();
        UpdateStatsIcon();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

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
        StatsPopup.IsOpen = true;
        if (_statsLive == null)
        {
            _statsLive = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _statsLive.Tick += (_, _) => { if (StatsPopup.IsOpen) RefreshStatsLive(); else { _statsLive.Stop(); App.Perf.Release(); } };
        }
        if (!_statsLive.IsEnabled) { App.Perf.Want(); _statsLive.Start(); }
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