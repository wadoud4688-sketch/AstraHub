using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Dolby Atmos : thèmes sonores, égaliseur 10 bandes (par Equalizer APO), son spatial et sortie audio. Bandeau avec
/// le thème actif et sa vraie courbe de réponse, thèmes en cartes avec leur courbe, égaliseur à curseurs verticaux.
/// Le son spatial Dolby Atmos lui-même est fourni par Dolby Access et sa licence ; AstraHub l'active quand Windows
/// l'accepte.
/// </summary>
public sealed class AudioView : UserControl
{
    private readonly MediaHero _hero = new("Thème actif");
    private readonly Button _reset;
    private readonly ResponseCurve _curve = new() { Margin = new Thickness(10, 12, 14, 8) };

    private readonly UniformGrid _themesGrid = new() { Rows = 1, Margin = new Thickness(0, 14, -12, 14) };
    private readonly Dictionary<string, (RadioButton Card, MiniCurve Curve, Border Tag)> _cards = new();

    private readonly TextBlock _eqTitle = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _engineOk, _engineBox, _exampleBox;
    private readonly StackPanel _signature = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _signatureText = Dim("", 11.5);
    private readonly Slider _intensity = new() { Minimum = 0, Maximum = 150, SmallChange = 5, LargeChange = 10, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _intensityText = new() { Width = 50, TextAlignment = TextAlignment.Right, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _fineTitle = Label("Réglage fin");
    private readonly Grid _bandsGrid = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly List<(Slider Slider, TextBlock Value)> _bands = new();
    private Slider _preamp = null!;
    private TextBlock _preampText = null!;
    private readonly ComboBox _themeSpatial = new() { Width = 250 };
    private readonly TextBlock _eqState = Dim("", 11.5);
    private readonly Button _removeEq;

    private readonly ComboBox _output = new() { DisplayMemberPath = "Name" };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 5 };
    private readonly TextBlock _volumeText = new() { FontWeight = FontWeights.Bold };
    private readonly CheckBox _mute = new();
    private readonly ComboBox _spatial = new() { DisplayMemberPath = "Name" };
    private readonly TextBlock _spatialHint = Dim("Format appliqué à la sortie par défaut. Dolby Atmos et DTS demandent une licence valide pour cette sortie.", 11.5);

    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(3) };
    private AudioValues _values = new();
    private bool _loading;
    private List<SpatialFormat> _formats = new();
    private string _outputName = "", _spatialName = "", _volumeLabel = "";

    private static AudioOptions Opt => App.Settings.Audio;

    public AudioView()
    {
        // ── Bandeau ──
        _reset = MediaHero.SmallButton("\uE777", "Réinitialiser le thème", Reset, out _);
        _reset.ToolTip = "Remet les valeurs prévues de ce thème.";
        _hero.Buttons.Children.Add(_reset);
        _hero.Buttons.Children.Add(MediaHero.SmallButton("\uE9F9", "Dernier résultat", () =>
            Dialogs.Info("Dernier résultat", App.Audio.LastReport.Count == 0 ? "Aucun thème appliqué pour l'instant." : string.Join("\n", App.Audio.LastReport)), out _));
        var curveBox = new Border { CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 14, 14, 14), Child = _curve,
            ToolTip = "Réponse réelle de l'égaliseur du thème : signature, réglage fin et compensation, de 20 Hz à 20 kHz." };
        curveBox.SetResourceReference(Border.BackgroundProperty, "Raise1");
        _hero.Right.Child = curveBox;
        _hero.ShowRight(true);

        // ── Thèmes ──
        _themesGrid.Columns = AudioService.Themes.Length;
        foreach (var t in AudioService.Themes) BuildCard(t);

        // ── Égaliseur ──
        var okText = new TextBlock { Text = "Equalizer APO détecté", FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        okText.SetResourceReference(TextBlock.ForegroundProperty, "Good");
        var okDot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        okDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Good");
        _engineOk = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Child = Row(okDot, okText), ToolTip = "Chaque curseur agit tout de suite sur le son du PC." };
        _engineOk.SetResourceReference(Border.BackgroundProperty, "Raise1");
        DockPanel.SetDock(_engineOk, Dock.Right);
        _eqTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var eqHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { _engineOk, _eqTitle } };

        _engineBox = Warn("Windows n'a pas d'égaliseur système. AstraHub pilote Equalizer APO (gratuit, open source), qui n'est pas installé sur ce PC : les curseurs ci-dessous sont enregistrés mais n'agissent pas sur le son tant qu'il n'est pas installé.",
            "Ouvrir la page officielle d'Equalizer APO", null, () => Admin.OpenInBackground(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), EqualizerApo.Website, null));
        _exampleBox = Warn("La configuration d'exemple livrée avec Equalizer APO est encore active : elle ajoute son propre préampli de -6 dB et des filtres de démonstration par-dessus vos thèmes. Le son est donc plus faible et coloré autrement que prévu.",
            "Désactiver la configuration d'exemple", "Met ces deux lignes en commentaire dans config.txt ; une copie du fichier est gardée à côté", () =>
            {
                var (ok, message) = EqualizerApo.DisableExample();
                App.Toast(message, !ok);
                RefreshEq();
            });

        // Signature et intensité
        _intensityText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var intensityName = new TextBlock { Text = "Intensité", Width = 70, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(intensityName, Dock.Left);
        DockPanel.SetDock(_intensityText, Dock.Right);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_intensity, "Intensity");
        _intensity.ValueChanged += (_, e) =>
        {
            _intensityText.Text = $"{e.NewValue:0} %";
            if (_loading) return;
            _values.Intensity = (int)Math.Round(e.NewValue);
            OnEdited();
        };
        _signature.Children.Add(Label("Signature du thème"));
        _signature.Children.Add(_signatureText);
        _signature.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { intensityName, _intensityText, _intensity } });
        _fineTitle.Margin = new Thickness(0, 14, 0, 0);
        _fineTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        BuildBands();

        // Son spatial du thème
        _themeSpatial.SelectionChanged += async (_, _) => await ThemeSpatialChanged();
        var themeSpatialText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        themeSpatialText.Children.Add(new TextBlock { Text = "Son spatial de ce thème", FontSize = 12.8 });
        themeSpatialText.Children.Add(Dim("Appliqué chaque fois que vous choisissez ce thème.", 11));
        DockPanel.SetDock(_themeSpatial, Dock.Right);
        var themeSpatialRow = Line(new DockPanel { Children = { _themeSpatial, themeSpatialText } }, 14);
        _removeEq = new Button { Style = Res<Style>("GhostButton"), Content = "Retirer l'égaliseur", Padding = new Thickness(12, 5, 12, 5), Visibility = Visibility.Collapsed,
            ToolTip = "Supprime le fichier d'AstraHub et sa ligne dans la configuration d'Equalizer APO" };
        _removeEq.Click += (_, _) =>
        {
            var (ok, message) = EqualizerApo.Remove();
            App.Toast(message, !ok);
            RefreshEq();
        };
        DockPanel.SetDock(_removeEq, Dock.Right);
        _eqState.TextWrapping = TextWrapping.Wrap;
        _eqState.VerticalAlignment = VerticalAlignment.Center;
        var stateRow = Line(new DockPanel { Children = { _removeEq, _eqState } }, 8);

        var eqBody = new StackPanel();
        eqBody.Children.Add(_engineBox);
        eqBody.Children.Add(_exampleBox);
        eqBody.Children.Add(_signature);
        eqBody.Children.Add(_fineTitle);
        eqBody.Children.Add(_bandsGrid);
        eqBody.Children.Add(themeSpatialRow);
        eqBody.Children.Add(stateRow);
        var eqCard = Card(eqHeader, eqBody, new Thickness(0, 0, 12, 0));
        eqCard.VerticalAlignment = VerticalAlignment.Top;

        // ── Sortie et son spatial ──
        System.Windows.Automation.AutomationProperties.SetAutomationId(_output, "Output");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_volume, "Volume");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_spatial, "Spatial");
        _output.SelectionChanged += async (_, _) => await OutputChanged();
        _volume.ValueChanged += (_, e) =>
        {
            _volumeText.Text = $"{e.NewValue:0} %";
            if (_loading) return;
            int level = (int)Math.Round(e.NewValue);
            Task.Run(() => Audio.SetVolume(level));
        };
        _volumeText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        _mute.Style = Res<Style>("Switch");
        _mute.Click += (_, _) => { bool muted = _mute.IsChecked == true; Task.Run(() => Audio.SetMute(muted)); };
        _spatial.SelectionChanged += async (_, _) => await SpatialChanged();

        var outBody = new StackPanel();
        outBody.Children.Add(Label("Sortie par défaut").Tweak(l => { l.Margin = new Thickness(0, 4, 0, 5); l.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"); }));
        outBody.Children.Add(_output);
        DockPanel.SetDock(_volumeText, Dock.Right);
        outBody.Children.Add(new DockPanel { Margin = new Thickness(0, 14, 0, 4), Children = { _volumeText, new TextBlock { Text = "Volume", FontSize = 12.8 } } });
        outBody.Children.Add(_volume);
        DockPanel.SetDock(_mute, Dock.Right);
        outBody.Children.Add(Line(new DockPanel { Children = { _mute, new TextBlock { Text = "Couper le son", FontSize = 12.8, VerticalAlignment = VerticalAlignment.Center } } }, 12));

        var spatialBody = new StackPanel();
        _spatialHint.Margin = new Thickness(0, 0, 0, 10);
        spatialBody.Children.Add(_spatialHint);
        spatialBody.Children.Add(_spatial);

        var right = new StackPanel();
        right.Children.Add(Card(Header("Sortie et volume", null), outBody, new Thickness(0, 0, 0, 12)));
        right.Children.Add(Card(Header("Son spatial de la sortie", null), spatialBody, new Thickness(0)));

        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 280 });
        lower.Children.Add(eqCard);
        Grid.SetColumn(right, 1);
        lower.Children.Add(right);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16) };
        page.Children.Add(_hero);
        page.Children.Add(_themesGrid);
        page.Children.Add(lower);
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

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
    private static Border Line(UIElement child, double top)
    {
        var b = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 0), Margin = new Thickness(0, top, 0, 0), Child = child };
        b.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return b;
    }

    private static Border Warn(string text, string button, string? tip, Action click)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "WarnText");
        var b = new Button { Style = Res<Style>("GhostButton"), Content = button, Margin = new Thickness(0, 9, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = tip };
        b.Click += (_, _) => click();
        var box = new Border { Margin = new Thickness(0, 4, 0, 8), Padding = new Thickness(14, 11, 14, 11), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
            Child = new StackPanel { Children = { t, b } } };
        box.SetResourceReference(Border.BackgroundProperty, "WarnWash");
        box.SetResourceReference(Border.BorderBrushProperty, "WarnLine");
        return box;
    }

    private void BuildCard(AudioTheme t)
    {
        var glyph = Glyph(t.Icon, 17);
        glyph.Foreground = Brushes.White; glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Child = glyph, Margin = new Thickness(0, 0, 10, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        var name = new TextBlock { Text = t.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var tagText = new TextBlock { Text = "MODIFIÉ", FontSize = 9.5, FontWeight = FontWeights.Bold };
        tagText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var tag = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Child = tagText, Margin = new Thickness(6, 0, 0, 0) };
        tag.SetResourceReference(Border.BackgroundProperty, "AccentWash");
        var checkGlyph = Glyph("\uE73E", 10);
        checkGlyph.Foreground = Brushes.White; checkGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        var check = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Child = checkGlyph, Margin = new Thickness(6, 0, 0, 0) };
        check.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(check, Dock.Right);
        DockPanel.SetDock(tag, Dock.Right);
        var top = new DockPanel { Children = { tile, check, tag, name } };
        var curve = new MiniCurve { Height = 30, Margin = new Thickness(0, 10, 0, 0) };
        var content = new StackPanel { Margin = new Thickness(12, 12, 12, 10), Children = { top, curve } };
        var card = new RadioButton { Style = Res<Style>("MediaCard"), GroupName = "AudioTheme", Content = content, ToolTip = t.Description };
        string id = t.Id;
        System.Windows.Automation.AutomationProperties.SetAutomationId(card, "AudioTheme_" + id);
        System.Windows.Automation.AutomationProperties.SetName(card, t.Name);
        card.Checked += async (_, _) => { check.Visibility = Visibility.Visible; name.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); if (!_loading) await ApplyTheme(id); };
        card.Unchecked += (_, _) => { check.Visibility = Visibility.Collapsed; name.SetResourceReference(TextBlock.ForegroundProperty, "Text"); };
        _cards[id] = (card, curve, tag);
        _themesGrid.Children.Add(card);
    }

    private static string Db(double v) => (v > 0 ? "+" : "") + v.ToString("0.0");

    /// <summary>Une colonne : valeur en haut, curseur vertical, fréquence en bas.</summary>
    private (Slider, TextBlock) AddBand(int column, string label, double min, double max, string automationId, bool accent2 = false)
    {
        _bandsGrid.ColumnDefinitions.Add(new ColumnDefinition());
        var value = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        value.SetResourceReference(TextBlock.ForegroundProperty, accent2 ? "Accent2" : "Accent");
        var slider = new Slider { Style = Res<Style>("VSlider"), Height = 118, Minimum = min, Maximum = max, SmallChange = 0.5, LargeChange = 1, TickFrequency = 0.5, IsSnapToTickEnabled = true,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6), ToolTip = label };
        System.Windows.Automation.AutomationProperties.SetAutomationId(slider, automationId);
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        var name = new TextBlock { Text = label, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var col = new StackPanel { Children = { value, slider, name } };
        Grid.SetColumn(col, column);
        _bandsGrid.Children.Add(col);
        return (slider, value);
    }

    private void BuildBands()
    {
        int n = EqualizerApo.Frequencies.Length;
        for (int i = 0; i < n; i++)
        {
            int f = EqualizerApo.Frequencies[i], index = i;
            var (slider, value) = AddBand(i, f >= 1000 ? $"{f / 1000}k" : $"{f}", -12, 12, "Band_" + i);
            slider.ToolTip = f >= 1000 ? $"{f / 1000} kHz" : $"{f} Hz";
            slider.ValueChanged += (_, e) =>
            {
                value.Text = Db(e.NewValue);
                if (_loading) return;
                _values.Bands[index] = e.NewValue;
                OnEdited();
            };
            _bands.Add((slider, value));
        }
        // Séparation fine avant le préampli
        _bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        var sep = new Border { Width = 1, Margin = new Thickness(0, 4, 0, 4) };
        sep.SetResourceReference(Border.BackgroundProperty, "Stroke");
        Grid.SetColumn(sep, n);
        _bandsGrid.Children.Add(sep);
        (_preamp, _preampText) = AddBand(n + 1, "Préampli", -15, 6, "Preamp", accent2: true);
        _preamp.ToolTip = "Préamplification (dB)";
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
        var theme = AudioService.Theme(Opt.Active);
        string id = theme.Id;
        _values = App.Audio.ValuesOf(id);
        for (int i = 0; i < _bands.Count; i++)
        {
            double v = Math.Clamp(i < _values.Bands.Length ? _values.Bands[i] : 0, -12, 12);
            _bands[i].Slider.Value = v;
            _bands[i].Value.Text = Db(v);
        }
        _preamp.Value = Math.Clamp(_values.Preamp, -15, 6);
        _preampText.Text = Db(_preamp.Value);
        if (_cards.TryGetValue(id, out var card)) card.Card.IsChecked = true;
        FillThemeSpatial();
        _eqTitle.Text = $"ÉGALISEUR DU THÈME {theme.Name.ToUpperInvariant()}";
        _intensity.Value = Math.Clamp(_values.Intensity, 0, 150);
        _intensityText.Text = $"{_intensity.Value:0} %";
        bool signed = theme.Filters.Length > 0;
        _signature.Visibility = signed ? Visibility.Visible : Visibility.Collapsed;
        _fineTitle.Text = signed ? "RÉGLAGE FIN, EN PLUS DE LA SIGNATURE" : "ÉGALISEUR 10 BANDES";
        _hero.Title.Text = theme.Name;
        _hero.Desc.Text = theme.Description;
        UpdateCurve();
        UpdateCards();
        RefreshEq();
        _loading = false;
    }

    private void UpdateCards()
    {
        foreach (var (id, c) in _cards)
        {
            c.Tag.Visibility = App.Audio.IsCustom(id) ? Visibility.Visible : Visibility.Collapsed;
            var v = App.Audio.ValuesOf(id);
            c.Curve.SetCurve(EqCurve.Response(v.Bands, AudioService.SignatureOf(id, v.Intensity), 60));
        }
        _reset.IsEnabled = App.Audio.IsCustom(Opt.Active);
        UpdateMeta();
    }

    private void UpdateMeta()
    {
        var meta = new List<(string, string?, string?)>();
        if (_outputName.Length > 0) meta.Add(("Sortie", _outputName, "Sortie audio par défaut de Windows"));
        if (_spatialName.Length > 0) meta.Add(("Son spatial", _spatialName, "Format spatial actif sur cette sortie"));
        if (_volumeLabel.Length > 0) meta.Add(("Volume", _volumeLabel, null));
        if (App.Audio.IsCustom(Opt.Active)) meta.Add(("Modifié par vous", null, "« Réinitialiser le thème » remet ses valeurs prévues"));
        _hero.SetMeta(meta);
    }

    private void RefreshEq()
    {
        bool installed = EqualizerApo.Installed, hooked = installed && EqualizerApo.IsHooked;
        _engineBox.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        _engineOk.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        _removeEq.Visibility = hooked ? Visibility.Visible : Visibility.Collapsed;
        _exampleBox.Visibility = installed && EqualizerApo.HasExample ? Visibility.Visible : Visibility.Collapsed;
        UpdateCurve();   // état de l'égaliseur et compensation
    }

    private async Task RefreshDevicesAsync()
    {
        try
        {
            var (outputs, volume, spatial) = await Task.Run(() => (Audio.Outputs(), Audio.GetVolume(), Audio.GetSpatial()));
            _loading = true;
            var current = outputs.FirstOrDefault(o => o.IsDefault);
            _outputName = current?.Name ?? "";
            if (!_output.IsDropDownOpen)
            {
                _output.ItemsSource = outputs;
                _output.SelectedItem = current;
            }
            if (volume is var (level, muted))
            {
                _volumeLabel = muted ? "coupé" : level + " %";
                if (!_volume.IsMouseCaptureWithin)
                {
                    _volume.Value = level;
                    _volumeText.Text = level + " %";
                    _mute.IsChecked = muted;
                }
            }
            var formats = new List<SpatialFormat> { new(AudioService.SpatialOff, "Désactivé") };
            formats.AddRange(spatial.Formats);
            var active = formats.FirstOrDefault(f => AudioService.IsOff(spatial.Active) ? f.Id == AudioService.SpatialOff : f.Id.Equals(spatial.Active, StringComparison.OrdinalIgnoreCase));
            _spatialName = spatial.Supported ? active?.Name ?? "" : "non pris en charge";
            if (!_spatial.IsDropDownOpen)
            {
                _spatial.ItemsSource = formats;
                _spatial.SelectedItem = active;
                _spatial.IsEnabled = spatial.Supported;
                _formats = spatial.Formats;
                _themeSpatial.IsEnabled = spatial.Supported;
                if (!_themeSpatial.IsDropDownOpen) FillThemeSpatial();
                _spatialHint.Text = spatial.Supported
                    ? "Format appliqué à la sortie par défaut. Dolby Atmos et DTS demandent une licence valide pour cette sortie."
                    : "Cette sortie ne prend pas en charge le son spatial de Windows.";
            }
            UpdateMeta();
        }
        catch (Exception e) { Log.Error("État audio", e); }
        finally { _loading = false; }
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
        _themeSpatial.ItemsSource = choices;
        _themeSpatial.SelectedItem = choices.First(c => c.Id.Equals(_values.Spatial, StringComparison.OrdinalIgnoreCase));
        _loading = previous;
    }

    /// <summary>Courbe affichée, texte de la signature et compensation, d'après les réglages en cours.</summary>
    private void UpdateCurve()
    {
        var filters = AudioService.SignatureOf(Opt.Active, _values.Intensity);
        _curve.SetCurve(EqCurve.Response(_values.Bands, filters, 160));
        _signatureText.Text = string.Join("  ·  ", filters.Select(f => f.Describe()));
        double auto = EqCurve.AutoPreamp(_values.Bands, filters);
        _eqState.Text = (EqualizerApo.Installed ? (EqualizerApo.IsHooked ? "Égaliseur actif dans Equalizer APO." : "Égaliseur prêt.") : "Égaliseur inactif : aucun moteur d'égalisation sur ce PC.")
            + (auto < 0 ? $" Compensation anti-saturation : {auto:0.0} dB." : "");
    }

    // ───────────── Actions ─────────────
    private async Task ApplyTheme(string id)
    {
        _themesGrid.IsEnabled = false;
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
            _themesGrid.IsEnabled = true;
            LoadActive();
            await RefreshDevicesAsync();
        }
    }

    private async Task ThemeSpatialChanged()
    {
        if (_loading || _themeSpatial.SelectedItem is not SpatialFormat choice || choice.Id == _values.Spatial) return;
        _values.Spatial = choice.Id;
        Opt.Custom[AudioService.Theme(Opt.Active).Id] = _values.Clone();
        await ApplyTheme(Opt.Active);
    }

    private void OnEdited()
    {
        UpdateCurve();
        Opt.Custom[AudioService.Theme(Opt.Active).Id] = _values.Clone();
        App.Audio.Preview(_values);
        _save.Stop();
        _save.Start();
    }

    private async void Reset()
    {
        App.Audio.ResetTheme(Opt.Active);
        await ApplyTheme(Opt.Active);
    }

    private async Task OutputChanged()
    {
        if (_loading || _output.SelectedItem is not AudioDevice device || device.IsDefault) return;
        bool ok = await Task.Run(() => Audio.SetDefault(device.Id));
        App.Toast(ok ? $"Sortie par défaut : {device.Name}." : "Windows a refusé le changement de sortie.", !ok);
        await RefreshDevicesAsync();
    }

    private async Task SpatialChanged()
    {
        if (_loading || _spatial.SelectedItem is not SpatialFormat format) return;
        string error = await Task.Run(() => Audio.SetSpatial(format.Id));
        App.Toast(error == "" ? $"Son spatial : {format.Name}." : $"{format.Name} : {error}", error != "");
        await RefreshDevicesAsync();
    }
}
