using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class PictureView : UserControl
{
    private record SliderDef(string Label, string Hint, int Min, int Max, int Step, Func<PictureValues, int> Get, Action<PictureValues, int> Set, Func<int, string> Format, string Needs = "");

    private static readonly SliderDef[] Defs =
    {
        new("Luminosité du moniteur", "Réglage matériel de l'écran (DDC/CI). Tout à gauche : ne pas y toucher.", -1, 100, 1,
            v => v.Backlight, (v, x) => v.Backlight = x, x => x < 0 ? "inchangée" : x + " %", "backlight"),
        new("Luminosité de l'image", "Éclaircit ou assombrit toute l'image.", -50, 50, 1, v => v.Brightness, (v, x) => v.Brightness = x, x => (x > 0 ? "+" : "") + x),
        new("Contraste", "Écart entre les tons clairs et les tons sombres.", 50, 150, 1, v => v.Contrast, (v, x) => v.Contrast = x, x => x + " %"),
        new("Gamma", "Au-dessus de 1 : tons moyens plus denses (cinéma). En dessous : plus clairs.", 60, 160, 1, v => v.Gamma, (v, x) => v.Gamma = x, x => (x / 100.0).ToString("0.00")),
        new("Zones sombres", "Éclaircit les ombres sans délaver le noir (utile en FPS).", 0, 100, 1, v => v.Shadows, (v, x) => v.Shadows = x, x => x + " %"),
        new("Température", "Plus bas : blanc chaud, moins de bleu. Plus haut : blanc froid. 6500 K = neutre.", 4000, 10000, 100, v => v.Temperature, (v, x) => v.Temperature = x, x => x + " K"),
        new("Couleurs (saturation)", "Intensité des couleurs, réglée par le pilote AMD. 100 = fidèle.", 0, 200, 1, v => v.Saturation, (v, x) => v.Saturation = x, x => x + " %", "amd"),
        new("Nuance", "Décale toutes les teintes, réglée par le pilote AMD. 0 = fidèle.", -30, 30, 1, v => v.Hue, (v, x) => v.Hue = x, x => (x > 0 ? "+" : "") + x + "°", "amd"),
    };

    private readonly Dictionary<string, RadioButton> _cards = new();
    private readonly List<(SliderDef def, Slider slider, TextBlock value, TextBlock hint)> _sliders = new();
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _hdrTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private PictureValues _values = new();
    private bool _loading, _hdrAnimated;
    private string _hdrShown = "";

    private static PictureOptions Opt => App.Settings.Picture;

    public PictureView()
    {
        InitializeComponent();
        BuildProfiles();
        BuildSliders();
        AddOption("Garder le profil après la fermeture d'AstraHub", "Le profil reste appliqué et revient à chaque démarrage. Désactivé : l'écran retrouve exactement ses réglages de départ quand vous quittez AstraHub.",
            () => Opt.KeepAfterExit, v => Opt.KeepAfterExit = v);
        AddOption("Régler aussi la luminosité du moniteur", "Autorise les profils à commander l'écran lui-même (DDC/CI).",
            () => Opt.UseBacklight, v => { Opt.UseBacklight = v; RefreshCaps(); });
        AddOption("Maintenir le profil", "Repose le profil si Windows le réinitialise (veille, changement de mode, jeu en plein écran).",
            () => Opt.KeepApplied, v => Opt.KeepApplied = v);
        AddOption("Profil FPS automatique en jeu", "Active le profil FPS quand un jeu est lancé depuis AstraHub, puis revient au profil précédent à sa fermeture.",
            () => Opt.FpsOnGameLaunch, v => Opt.FpsOnGameLaunch = v);

        _save.Tick += (_, _) =>
        {
            _save.Stop();
            App.SaveSettings();
            ReportList.ItemsSource = App.Picture.LastReport.ToList();
            UpdateCards();
        };
        this.Bind<Action>(h => App.Picture.Changed += h, h => App.Picture.Changed -= h, () => Dispatcher.BeginInvoke(LoadActive));
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { LoadActive(); RefreshCaps(); _hdrTimer.Start(); }
            else { _hdrTimer.Stop(); AnimateHdr(false); }
        };
        // Indicateur HDR en direct (Win+Alt+B, jeux, Paramètres), seulement tant que l'onglet est affiché.
        _hdrTimer.Tick += async (_, _) => await RefreshHdr();
        LoadActive();
        RefreshCaps();
    }

    // ───────────── Construction ─────────────
    private void BuildProfiles()
    {
        foreach (var p in PictureService.Profiles)
        {
            var content = new StackPanel();
            var icon = new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Left,
                Background = (Brush)FindResource("AccentGradient"),
                Child = new TextBlock { Text = p.Icon, Style = (Style)FindResource("Icon"), FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center }
            };
            var badge = new TextBlock { Text = "personnalisé", FontSize = 10, Foreground = (Brush)FindResource("Accent2"), Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Hidden };
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = p.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 3) });
            content.Children.Add(new TextBlock { Text = p.Description, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MinHeight = 62 });
            content.Children.Add(badge);
            var card = new RadioButton { Style = (Style)FindResource("ProfileCard"), GroupName = "PictureProfile", Content = content, Tag = badge };
            string id = p.Id;
            System.Windows.Automation.AutomationProperties.SetAutomationId(card, "Profile_" + id);
            System.Windows.Automation.AutomationProperties.SetName(card, p.Name);
            // « Checked » plutôt que « Click » : fonctionne aussi au clavier et avec les outils d'accessibilité.
            card.Checked += async (_, _) => { if (!_loading) await ApplyProfile(id); };
            _cards[id] = card;
            ProfilesGrid.Children.Add(card);
        }
    }

    private void BuildSliders()
    {
        foreach (var def in Defs)
        {
            var value = new TextBlock { FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Accent2") };
            DockPanel.SetDock(value, Dock.Right);
            var header = new DockPanel { Margin = new Thickness(0, 12, 0, 2) };
            header.Children.Add(value);
            header.Children.Add(new TextBlock { Text = def.Label, FontWeight = FontWeights.SemiBold });
            var slider = new Slider
            {
                Minimum = def.Min, Maximum = def.Max, SmallChange = def.Step, LargeChange = def.Step * 5,
                TickFrequency = def.Step, IsSnapToTickEnabled = true
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(slider, "Slider_" + _sliders.Count);
            System.Windows.Automation.AutomationProperties.SetName(slider, def.Label);
            var hint = new TextBlock { Text = def.Hint, Style = (Style)FindResource("Dim"), FontSize = 11 };
            slider.ValueChanged += (_, e) =>
            {
                int x = (int)Math.Round(e.NewValue);
                value.Text = def.Format(x);
                if (_loading) return;
                def.Set(_values, x);
                OnEdited();
            };
            SlidersPanel.Children.Add(header);
            SlidersPanel.Children.Add(slider);
            SlidersPanel.Children.Add(hint);
            _sliders.Add((def, slider, value, hint));
        }
    }

    private void AddOption(string title, string description, Func<bool> get, Action<bool> set)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        toggle.Click += (_, _) => { set(toggle.IsChecked == true); App.SaveSettings(); };
        DockPanel.SetDock(toggle, Dock.Right);
        var text = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = description, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        row.Children.Add(toggle);
        row.Children.Add(text);
        OptionsPanel.Children.Add(row);
    }

    // ───────────── État ─────────────
    private void LoadActive()
    {
        _loading = true;
        string id = PictureService.Profile(Opt.Active).Id;
        _values = App.Picture.ValuesOf(id);
        foreach (var (def, slider, value, _) in _sliders)
        {
            int x = Math.Clamp(def.Get(_values), def.Min, def.Max);
            slider.Value = x;
            value.Text = def.Format(x);
        }
        HdrCombo.SelectedIndex = Math.Clamp(_values.Hdr, 0, 2);
        if (_cards.TryGetValue(id, out var card)) card.IsChecked = true;
        SlidersTitle.Text = $"Réglages du profil « {PictureService.Profile(id).Name} »";
        ReportList.ItemsSource = App.Picture.LastReport.ToList();
        UpdateCards();
        _loading = false;
    }

    private void UpdateCards()
    {
        foreach (var (id, card) in _cards)
            ((TextBlock)card.Tag).Visibility = App.Picture.IsCustom(id) ? Visibility.Visible : Visibility.Hidden;
        ResetButton.IsEnabled = App.Picture.IsCustom(Opt.Active);
    }

    /// <summary>Lit en arrière-plan ce que le matériel accepte, puis grise les curseurs sans effet.</summary>
    private async void RefreshCaps()
    {
        _ = RefreshHdr();
        var (amd, backlight, hdr, amdStatus, hdrCap) = await Task.Run(() =>
        {
            var on = HdrDisplays.List().FirstOrDefault(d => d.Supported);
            return (App.Picture.HasAmdColor, App.Picture.HasBacklight, Screens.GetHdr(), Amd.Status, on == null ? (Ok: false, Detail: "") : HdrColor.Capability(on));
        });
        bool hdrReady = hdr.Enabled && hdrCap.Ok;
        CapsPanel.Children.Clear();
        AddCap(true, "Luminosité, contraste, gamma, ombres, température", hdr.Enabled ? "en SDR : table gamma de Windows" : "table gamma de Windows");
        AddCap(amd, "Saturation et nuance", amd ? "pilote AMD Radeon" + (hdr.Enabled ? " (en SDR)" : "") : amdStatus);
        if (hdr.Supported) AddCap(hdrCap.Ok, "Tous ces réglages en HDR", hdrCap.Ok && !Admin.IsElevated ? "droits administrateur requis" : hdrCap.Detail);
        AddCap(backlight, "Luminosité du moniteur", backlight ? "DDC/CI" : "l'écran ne répond pas en DDC/CI");
        AddCap(hdr.Supported, "HDR de Windows", !hdr.Supported ? "écran non HDR" : hdr.Enabled ? "actuellement activé" : "actuellement désactivé");
        foreach (var (def, slider, _, hint) in _sliders)
        {
            bool ok = def.Needs switch { "amd" => amd || hdrReady, "backlight" => backlight && Opt.UseBacklight, _ => true };
            slider.IsEnabled = ok;
            hint.Text = ok ? def.Hint : def.Needs == "amd" ? "Indisponible : pilote AMD Radeon requis." : backlight ? "Désactivé dans les options." : "Indisponible : l'écran ne répond pas en DDC/CI.";
        }
        HdrCombo.IsEnabled = hdr.Supported;
        HdrHint.Text = hdr.Supported ? "L'écran clignote une seconde au changement." : "Cet écran n'est pas HDR.";
        HdrNote.Visibility = hdr.Enabled ? Visibility.Visible : Visibility.Collapsed;
        HdrNoteText.Text = hdrReady
            ? "HDR actif : les profils sont appliqués par la carte graphique (jeux plein écran compris), par-dessus votre étalonnage HDR. L'effet est complet jusqu'au blanc SDR de Windows et s'efface dans les hautes lumières. La plupart des écrans verrouillent leur luminosité matérielle en HDR."
            : "HDR actif, mais " + (hdrCap.Detail.Length > 0 ? hdrCap.Detail : "correction indisponible") + " : les profils ne peuvent pas agir sur cet écran tant qu'il est en HDR.";
    }

    private void AddCap(bool ok, string title, string detail)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        row.Children.Add(new TextBlock
        {
            Text = ok ? "" : "", Style = (Style)FindResource("Icon"), FontSize = 12, Margin = new Thickness(0, 3, 10, 0),
            VerticalAlignment = VerticalAlignment.Top, Foreground = (Brush)FindResource(ok ? "Good" : "TextDim")
        });
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = detail, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
        row.Children.Add(text);
        CapsPanel.Children.Add(row);
    }

    // ───────────── Indicateur HDR ─────────────
    private static readonly Color[] Rainbow = new[] { "#FF5F6D", "#FFC371", "#5EEAD4", "#60A5FA", "#C084FC", "#FF5F6D" }
        .Select(c => (Color)ColorConverter.ConvertFromString(c)).ToArray();

    private async Task RefreshHdr()
    {
        var state = await Task.Run(() =>
        {
            var all = HdrDisplays.List();
            var on = all.Where(d => d.Active).Select(d => (d.Name, Peak: HdrDisplays.Range(d.Device)?.Peak ?? 0)).ToList();
            return (Supported: all.Any(d => d.Supported), On: on);
        });
        bool active = state.On.Count > 0;
        bool front = Window.GetWindow(this)?.IsActive == true;
        string key = active + "|" + state.Supported + "|" + string.Join(";", state.On);
        if (key != _hdrShown)
        {
            bool first = _hdrShown.Length == 0;
            _hdrShown = key;
            ShowHdr(active, state.Supported, string.Join("  +  ", state.On.Select(d => d.Peak > 80 ? $"{d.Name} · {d.Peak:N0} nits" : d.Name)));
            if (!first) RefreshCaps();   // les curseurs et leurs explications suivent le mode
        }
        AnimateHdr(active && IsVisible && front);
    }

    /// <summary>Pastille : arc-en-ciel lumineux (actif), discrète (inactif ou écran non HDR).</summary>
    public void ShowHdr(bool active, bool supported, string detail)
    {
        HdrPill.Visibility = Visibility.Visible;
        HdrPillText.Text = active ? "HDR ACTIF" : supported ? "HDR inactif" : "Écran SDR";
        HdrPillSub.Text = active ? detail : supported ? "Win + Alt + B pour l'activer" : "";
        HdrPillSub.Visibility = HdrPillSub.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (active)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1), RelativeTransform = new RotateTransform(0, 0.5, 0.5) };
            for (int i = 0; i < Rainbow.Length; i++) brush.GradientStops.Add(new GradientStop(Rainbow[i], i / (double)(Rainbow.Length - 1)));
            HdrPill.Background = brush;
            HdrDot.Fill = brush;
            var text = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i < 4; i++) text.GradientStops.Add(new GradientStop(Rainbow[i + 1], i / 3.0));
            HdrPillText.Foreground = text;
            HdrPill.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Rainbow[3], BlurRadius = 18, ShadowDepth = 0, Opacity = 0.55 };
        }
        else
        {
            HdrPill.SetResourceReference(Border.BackgroundProperty, "Stroke");
            HdrDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextDim");
            HdrPillText.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            HdrPill.Effect = null;
        }
        _hdrAnimated = false;
    }

    /// <summary>Rotation lente des couleurs du liseré, arrêtée quand AstraHub n'est pas au premier plan.</summary>
    private void AnimateHdr(bool on)
    {
        if (on == _hdrAnimated || HdrPill.Background is not LinearGradientBrush { RelativeTransform: RotateTransform turn }) return;
        _hdrAnimated = on;
        if (!on) { turn.BeginAnimation(RotateTransform.AngleProperty, null); return; }
        var spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(6)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
        System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(spin, 30);
        turn.BeginAnimation(RotateTransform.AngleProperty, spin);
    }

    // ───────────── Actions ─────────────
    private async Task ApplyProfile(string id)
    {
        ProfilesGrid.IsEnabled = false;
        try
        {
            var report = await Task.Run(() => App.Picture.Apply(id));
            App.SaveSettings();
            bool refused = report.Any(l => l.StartsWith("✗"));
            App.Toast(refused ? report.First(l => l.StartsWith("✗"))[2..] : $"Profil « {PictureService.Profile(id).Name} » appliqué.", refused);
        }
        catch (Exception ex)
        {
            Log.Error("Profil d'image", ex);
            App.Toast("Profil d'image : " + ex.Message, true);
        }
        finally
        {
            ProfilesGrid.IsEnabled = true;
            LoadActive();
            RefreshCaps();
        }
    }

    /// <summary>Un curseur a bougé : le profil actif devient personnalisé et l'image suit immédiatement.</summary>
    private void OnEdited()
    {
        Opt.Custom[PictureService.Profile(Opt.Active).Id] = _values.Clone();
        App.Picture.Preview(_values);
        _save.Stop();
        _save.Start();
    }

    private async void Hdr_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || HdrCombo.SelectedIndex < 0) return;
        _values.Hdr = HdrCombo.SelectedIndex;
        Opt.Custom[PictureService.Profile(Opt.Active).Id] = _values.Clone();
        await ApplyProfile(Opt.Active);
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        App.Picture.ResetProfile(Opt.Active);
        await ApplyProfile(Opt.Active);
    }
}
