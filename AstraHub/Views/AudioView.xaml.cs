using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class AudioView : UserControl
{
    private readonly Dictionary<string, RadioButton> _cards = new();
    private readonly List<(Slider slider, TextBlock value)> _bands = new();
    private Slider _preamp = null!;
    private TextBlock _preampText = null!;
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(3) };
    private AudioValues _values = new();
    private bool _loading;
    private List<SpatialFormat> _formats = new();

    private static AudioOptions Opt => App.Settings.Audio;

    public AudioView()
    {
        InitializeComponent();
        BuildThemes();
        BuildBands();
        _save.Tick += (_, _) => { _save.Stop(); App.SaveSettings(); RefreshEq(); UpdateCards(); };
        _refresh.Tick += async (_, _) => { if (IsVisible) await RefreshDevicesAsync(); };
        this.Bind<Action>(h => App.Audio.Changed += h, h => App.Audio.Changed -= h, () => Dispatcher.BeginInvoke(LoadActive));
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) { LoadActive(); await RefreshDevicesAsync(); if (IsVisible) _refresh.Start(); }   // onglet quitté pendant la lecture : pas de minuteur
            else _refresh.Stop();
        };
        LoadActive();
    }

    // ───────────── Construction ─────────────
    private void BuildThemes()
    {
        foreach (var t in AudioService.Themes)
        {
            var content = new StackPanel();
            content.Children.Add(new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Left,
                Background = (Brush)FindResource("AccentGradient"),
                Child = new TextBlock { Text = t.Icon, Style = (Style)FindResource("Icon"), FontSize = 18, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center }
            });
            var badge = new TextBlock { Text = "personnalisé", FontSize = 10, Foreground = (Brush)FindResource("Accent2"), Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Hidden };
            content.Children.Add(new TextBlock { Text = t.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 3) });
            content.Children.Add(new TextBlock { Text = t.Description, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MinHeight = 48 });
            content.Children.Add(badge);
            var card = new RadioButton { Style = (Style)FindResource("ProfileCard"), GroupName = "AudioTheme", Content = content, Tag = badge };
            string id = t.Id;
            System.Windows.Automation.AutomationProperties.SetAutomationId(card, "AudioTheme_" + id);
            System.Windows.Automation.AutomationProperties.SetName(card, t.Name);
            card.Checked += async (_, _) => { if (!_loading) await ApplyTheme(id); };
            _cards[id] = card;
            ThemesGrid.Children.Add(card);
        }
    }

    private (Slider, TextBlock) AddRow(string label, double min, double max, string automationId)
    {
        var value = new TextBlock { Width = 62, TextAlignment = TextAlignment.Right, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Accent2") };
        var name = new TextBlock { Text = label, Width = 70, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = min, Maximum = max, SmallChange = 0.5, LargeChange = 1, TickFrequency = 0.5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetAutomationId(slider, automationId);
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(value, Dock.Right);
        var row = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
        row.Children.Add(name);
        row.Children.Add(value);
        row.Children.Add(slider);
        BandsPanel.Children.Add(row);
        return (slider, value);
    }

    private static string Db(double v) => (v > 0 ? "+" : "") + v.ToString("0.0") + " dB";

    private void BuildBands()
    {
        for (int i = 0; i < EqualizerApo.Frequencies.Length; i++)
        {
            int f = EqualizerApo.Frequencies[i], index = i;
            var (slider, value) = AddRow(f >= 1000 ? $"{f / 1000} kHz" : $"{f} Hz", -12, 12, "Band_" + i);
            slider.ValueChanged += (_, e) =>
            {
                value.Text = Db(e.NewValue);
                if (_loading) return;
                _values.Bands[index] = e.NewValue;
                OnEdited();
            };
            _bands.Add((slider, value));
        }
        (_preamp, _preampText) = AddRow("Préampli", -15, 6, "Preamp");
        _preamp.ValueChanged += (_, e) =>
        {
            _preampText.Text = Db(e.NewValue);
            if (_loading) return;
            _values.Preamp = e.NewValue;
            OnEdited();
        };
    }

    // ───────────── État ─────────────
    private void LoadActive()
    {
        _loading = true;
        string id = AudioService.Theme(Opt.Active).Id;
        _values = App.Audio.ValuesOf(id);
        for (int i = 0; i < _bands.Count; i++)
        {
            double v = Math.Clamp(i < _values.Bands.Length ? _values.Bands[i] : 0, -12, 12);
            _bands[i].slider.Value = v;
            _bands[i].value.Text = Db(v);
        }
        _preamp.Value = Math.Clamp(_values.Preamp, -15, 6);
        _preampText.Text = Db(_preamp.Value);
        if (_cards.TryGetValue(id, out var card)) card.IsChecked = true;
        FillThemeSpatial();
        EqTitle.Text = $"Égaliseur du thème « {AudioService.Theme(id).Name} »";
        IntensitySlider.Value = Math.Clamp(_values.Intensity, 0, 150);
        IntensityText.Text = $"{IntensitySlider.Value:0} %";
        bool signed = AudioService.Theme(id).Filters.Length > 0;
        SignaturePanel.Visibility = signed ? Visibility.Visible : Visibility.Collapsed;
        FineTitle.Text = signed ? "RÉGLAGE FIN, EN PLUS DE LA SIGNATURE" : "ÉGALISEUR 10 BANDES";
        UpdateCurve();
        ReportList.ItemsSource = App.Audio.LastReport.ToList();
        UpdateCards();
        RefreshEq();
        _loading = false;
    }

    private void UpdateCards()
    {
        foreach (var (id, card) in _cards)
            ((TextBlock)card.Tag).Visibility = App.Audio.IsCustom(id) ? Visibility.Visible : Visibility.Hidden;
        ResetButton.IsEnabled = App.Audio.IsCustom(Opt.Active);
    }

    private void RefreshEq()
    {
        bool installed = EqualizerApo.Installed, hooked = installed && EqualizerApo.IsHooked;
        EngineBox.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        EngineOk.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        RemoveEqButton.Visibility = hooked ? Visibility.Visible : Visibility.Collapsed;
        ExampleBox.Visibility = installed && EqualizerApo.HasExample ? Visibility.Visible : Visibility.Collapsed;
        UpdateCurve();   // état de l'égaliseur et compensation
    }

    private async Task RefreshDevicesAsync()
    {
        try
        {
            var (outputs, volume, spatial) = await Task.Run(() => (Audio.Outputs(), Audio.GetVolume(), Audio.GetSpatial()));
            _loading = true;
            if (!OutputCombo.IsDropDownOpen)
            {
                OutputCombo.ItemsSource = outputs;
                OutputCombo.SelectedItem = outputs.FirstOrDefault(o => o.IsDefault);
            }
            if (volume is var (level, muted) && !VolumeSlider.IsMouseCaptureWithin)
            {
                VolumeSlider.Value = level;
                VolumeText.Text = level + " %";
                MuteToggle.IsChecked = muted;
            }
            if (!SpatialCombo.IsDropDownOpen)
            {
                var formats = new List<SpatialFormat> { new(AudioService.SpatialOff, "Désactivé") };
                formats.AddRange(spatial.Formats);
                SpatialCombo.ItemsSource = formats;
                SpatialCombo.SelectedItem = formats.FirstOrDefault(f => AudioService.IsOff(spatial.Active) ? f.Id == AudioService.SpatialOff : f.Id.Equals(spatial.Active, StringComparison.OrdinalIgnoreCase));
                SpatialCombo.IsEnabled = spatial.Supported;
                _formats = spatial.Formats;
                ThemeSpatialCombo.IsEnabled = spatial.Supported;
                if (!ThemeSpatialCombo.IsDropDownOpen) FillThemeSpatial();
                if (!spatial.Supported) SpatialHint.Text = "Cette sortie ne prend pas en charge le son spatial de Windows.";
            }
        }
        catch (Exception e) { Log.Error("État audio", e); }
        finally { _loading = false; }
    }

    // ───────────── Actions ─────────────
    private async Task ApplyTheme(string id)
    {
        ThemesGrid.IsEnabled = false;
        try
        {
            var report = await Task.Run(() => App.Audio.Apply(id));
            App.SaveSettings();
            bool refused = report.Any(l => l.StartsWith("✗"));
            App.Toast(refused ? report.First(l => l.StartsWith("✗"))[2..] : $"Thème sonore « {AudioService.Theme(id).Name} » appliqué.", refused);
        }
        catch (Exception ex)
        {
            Log.Error("Thème sonore", ex);
            App.Toast("Thème sonore : " + ex.Message, true);
        }
        finally
        {
            ThemesGrid.IsEnabled = true;
            LoadActive();
            await RefreshDevicesAsync();
        }
    }

    /// <summary>Choix du son spatial du thème : garder, couper, automatique, ou un format précis accepté par la sortie.</summary>
    private void FillThemeSpatial()
    {
        bool previous = _loading;
        _loading = true;
        var choices = new List<SpatialFormat>
        {
            new("keep", "Garder mon réglage d'origine"), new("off", "Désactivé (stéréo pure)"), new("auto", "Automatique : le meilleur accepté")
        };
        choices.AddRange(_formats);
        if (!choices.Any(c => c.Id.Equals(_values.Spatial, StringComparison.OrdinalIgnoreCase))) choices.Add(new SpatialFormat(_values.Spatial, "Format enregistré"));
        ThemeSpatialCombo.ItemsSource = choices;
        ThemeSpatialCombo.SelectedItem = choices.First(c => c.Id.Equals(_values.Spatial, StringComparison.OrdinalIgnoreCase));
        _loading = previous;
    }

    private async void ThemeSpatial_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeSpatialCombo.SelectedItem is not SpatialFormat choice || choice.Id == _values.Spatial) return;
        _values.Spatial = choice.Id;
        Opt.Custom[AudioService.Theme(Opt.Active).Id] = _values.Clone();
        await ApplyTheme(Opt.Active);
    }

    /// <summary>Courbe affichée, texte de la signature et compensation, d'après les réglages en cours.</summary>
    private void UpdateCurve()
    {
        var filters = AudioService.SignatureOf(Opt.Active, _values.Intensity);
        Curve.SetCurve(EqCurve.Response(_values.Bands, filters, 160));
        SignatureText.Text = string.Join("  ·  ", filters.Select(f => f.Describe()));
        double auto = EqCurve.AutoPreamp(_values.Bands, filters);
        EqState.Text = (EqualizerApo.Installed ? (EqualizerApo.IsHooked ? "Égaliseur actif dans Equalizer APO." : "Égaliseur prêt.") : "Égaliseur inactif : aucun moteur d'égalisation sur ce PC.")
            + (auto < 0 ? $" Compensation anti-saturation : {auto:0.0} dB." : "");
    }

    private void Intensity_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IntensityText == null) return;
        IntensityText.Text = $"{e.NewValue:0} %";
        if (_loading) return;
        _values.Intensity = (int)Math.Round(e.NewValue);
        OnEdited();
    }

    private void OnEdited()
    {
        UpdateCurve();
        Opt.Custom[AudioService.Theme(Opt.Active).Id] = _values.Clone();
        App.Audio.Preview(_values);
        _save.Stop();
        _save.Start();
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        App.Audio.ResetTheme(Opt.Active);
        await ApplyTheme(Opt.Active);
    }

    private void DisableExample_Click(object sender, RoutedEventArgs e)
    {
        var (ok, message) = EqualizerApo.DisableExample();
        App.Toast(message, !ok);
        RefreshEq();
    }

    private void RemoveEq_Click(object sender, RoutedEventArgs e)
    {
        var (ok, message) = EqualizerApo.Remove();
        App.Toast(message, !ok);
        RefreshEq();
    }

    private void OpenEngineSite_Click(object sender, RoutedEventArgs e) => Admin.OpenInBackground(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), EqualizerApo.Website, null);

    private async void Output_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || OutputCombo.SelectedItem is not AudioDevice device || device.IsDefault) return;
        bool ok = await Task.Run(() => Audio.SetDefault(device.Id));
        App.Toast(ok ? $"Sortie par défaut : {device.Name}." : "Windows a refusé le changement de sortie.", !ok);
        await RefreshDevicesAsync();
    }

    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeText != null) VolumeText.Text = $"{e.NewValue:0} %";
        if (_loading) return;
        int level = (int)Math.Round(e.NewValue);
        Task.Run(() => Audio.SetVolume(level));
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        bool muted = MuteToggle.IsChecked == true;
        Task.Run(() => Audio.SetMute(muted));
    }

    private async void Spatial_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SpatialCombo.SelectedItem is not SpatialFormat format) return;
        string error = await Task.Run(() => Audio.SetSpatial(format.Id));
        App.Toast(error == "" ? $"Son spatial : {format.Name}." : $"{format.Name} : {error}", error != "");
        await RefreshDevicesAsync();
    }
}
