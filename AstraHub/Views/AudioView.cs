using System.Diagnostics;
using System.Text.RegularExpressions;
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
/// Dolby Atmos : le son du PC. En haut, la sortie du moment et ce qu'AstraHub y fait réellement, niveaux en direct ; puis
/// l'amplificateur et les sons faibles, les thèmes, le réglage fin, la sortie et le son 3D. Le traitement est fait par le moteur
/// d'AstraHub (<see cref="SoundEngine"/>) ; le format Dolby Atmos lui-même vient de Dolby Access et de sa licence.
/// </summary>
public sealed class AudioView : UserControl
{
    /// <summary>Tout ce que la page affiche de Windows, lu d'un coup hors du fil d'interface.</summary>
    internal sealed record Situation(List<AudioDevice> Outputs, (int Volume, bool Muted)? Volume, bool SpatialSupported, List<SpatialFormat> Formats,
        string Spatial, SoundEngine.Link Link, string Why, AudioService.Motor Motor)
    {
        public AudioDevice? Current => Outputs.FirstOrDefault(o => o.IsDefault);

        public static Situation Read()
        {
            var outputs = Audio.Outputs();
            string? id = outputs.FirstOrDefault(o => o.IsDefault)?.Id;
            var spatial = Audio.GetSpatial();
            var link = SoundEngine.LinkOf(id, out string why);
            return new Situation(outputs, Audio.GetVolume(), spatial.Supported, spatial.Formats, spatial.Active, link, why, AudioService.MotorOf(id));
        }
    }

    // Bandeau : sortie du moment et niveaux
    private readonly MediaHero _hero = new("Sortie du son");
    private readonly TextBlock _pillText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Shapes.Ellipse _pillDot = new() { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _connect, _disconnect, _leave;
    private readonly TextBlock _connectText;
    private readonly RadioButton _with = MonitoringView.Segment("Avec AstraHub", "AudioCompare"), _without = MonitoringView.Segment("Son d'origine", "AudioCompare");
    private readonly StackPanel _compare;
    private readonly LevelBar _before = new("Raise5"), _after = new("AccentGradient");
    private readonly TextBlock _beforeDb = Level(), _afterDb = Level(), _beforeName = Dim("Avant", 12), _held = Dim("", 12);
    private readonly Grid _afterRow;

    // Amplificateur et sons faibles
    private readonly TextBlock _boostBig = new() { FontSize = 44, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), LineHeight = 48, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
    private readonly TextBlock _boostText = Dim("", 12.5), _boostDb = new(), _boostHint = Dim("", 12);
    private readonly Slider _boost = new() { Minimum = 100, Maximum = SoundOutput.MaxBoost, SmallChange = 5, LargeChange = 25, TickFrequency = 5, IsSnapToTickEnabled = true };
    private readonly List<(int Percent, ToggleButton Chip)> _steps = new();
    private readonly RadioButton[] _levels = { MonitoringView.Segment("D'origine", "AudioLevel"), MonitoringView.Segment("Remontés", "AudioLevel"), MonitoringView.Segment("Mode nuit", "AudioLevel") };
    private readonly TextBlock _levelText = Dim("", 12);
    private readonly StackPanel _boostBody = new(), _levelBody = new();
    private static readonly string[] LevelTexts =
    {
        "Le son tel que le jeu ou le film l'a prévu.",
        "Pas, voix et petits bruits remontent, les explosions sont un peu retenues. Utile en jeu et pour les films aux dialogues trop bas.",
        "Tout reste au même niveau : on entend les dialogues sans que les explosions réveillent la maison.",
    };

    // Thèmes
    private readonly UniformGrid _themesGrid = new() { Rows = 1, Margin = new Thickness(0, 0, -12, 12) };
    private readonly Dictionary<string, (RadioButton Card, MiniCurve Curve, Border Tag)> _cards = new();

    private readonly GameSoundCard _games;

    // Réglage fin
    private readonly TextBlock _eqTitle = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _themeText = Dim("", 12);
    private readonly ResponseCurve _curve = new() { Height = 132, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _exampleBox;
    private readonly StackPanel _signature = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Slider _intensity = new() { Minimum = 0, Maximum = 150, SmallChange = 5, LargeChange = 10, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _intensityText = new() { Width = 50, TextAlignment = TextAlignment.Right, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _bandsGrid = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly List<(Slider Slider, TextBlock Value)> _bands = new();
    private Slider _preamp = null!;
    private TextBlock _preampText = null!;
    private readonly ComboBox _themeSpatial = new() { Width = 250 };
    private readonly Button _reset;

    // Sortie et son 3D
    private readonly ComboBox _output = new() { DisplayMemberPath = "Name" };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 5 };
    private readonly TextBlock _volumeText = new() { FontWeight = FontWeights.Bold };
    private readonly CheckBox _mute = new();
    private readonly ComboBox _spatial = new() { DisplayMemberPath = "Name" };
    private readonly TextBlock _spatialHint = Dim("", 11.5);

    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _frame = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _heldDb, _heldUntil;
    private long _nextText;
    private LiveSound? _live;
    private Situation? _now;
    private AudioValues _values = new();
    private bool _loading, _busy, _comparing;
    private List<SpatialFormat> _formats = new();

    private static AudioOptions Opt => App.Settings.Audio;
    private string? Key => SoundEngine.KeyOf(_now?.Current?.Id);
    private bool Ours => _now?.Motor == AudioService.Motor.Astra;

    private static TextBlock Level()
    {
        var t = new TextBlock { Width = 52, FontSize = 12, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        return t;
    }

    public AudioView()
    {
        // ── Bandeau ──
        var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center, Child = Row(_pillDot, _pillText) };
        pill.SetResourceReference(Border.BackgroundProperty, "Raise1");
        _hero.KickerRow.Children.Add(pill);
        _hero.KickerRow.Margin = new Thickness(0, 0, 0, 5);
        _hero.Title.FontSize = 26;
        _hero.Desc.MaxHeight = 54;
        _connect = PerfParts.Button("\uE71B", "Brancher AstraHub", "PrimaryButton", () => _ = ConnectAsync(), out _connectText);
        _connect.Padding = new Thickness(15, 8, 17, 8);
        _disconnect = MediaHero.SmallButton("\uE711", "Débrancher", () => _ = DisconnectAsync(), out _);
        _disconnect.ToolTip = "Rend à cette sortie ses effets d'origine. Le son est coupé une à deux secondes.";
        _leave = MediaHero.SmallButton("\uE711", "Retirer d'Equalizer APO", () => { var (ok, message) = EqualizerApo.Remove(); App.Toast(message, !ok); ShowState(); }, out _);
        _leave.ToolTip = "Enlève la ligne et le fichier d'AstraHub de sa configuration ; le reste n'est pas touché.";
        _with.Checked += (_, _) => Compare(false);
        _without.Checked += (_, _) => Compare(true);
        _compare = Segments(_with, _without);
        _compare.Margin = new Thickness(0, 0, 10, 0);
        _compare.ToolTip = "Pour entendre la différence : le son d'origine, sans rien couper.";
        foreach (UIElement e in new UIElement[] { _connect, _compare, _disconnect, _leave }) _hero.Buttons.Children.Add(e);

        _held.Margin = new Thickness(0, 12, 0, 0);
        _held.MinHeight = 34;
        _afterRow = Bar(Dim("Après", 12), _after, _afterDb);
        var meters = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 20, 0),
            Children = { Label("En direct").Tweak(t => t.Margin = new Thickness(0, 0, 0, 12)), Bar(_beforeName, _before, _beforeDb), _afterRow, _held } };
        var meterBox = new Border { CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 14, 14, 14), Child = meters };
        meterBox.SetResourceReference(Border.BackgroundProperty, "Raise1");
        _hero.Right.Child = meterBox;
        _hero.ShowRight(true);

        // ── Amplificateur ──
        System.Windows.Automation.AutomationProperties.SetAutomationId(_boost, "Boost");
        System.Windows.Automation.AutomationProperties.SetName(_boost, "Amplificateur");
        _boostBig.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _boostText.VerticalAlignment = VerticalAlignment.Center;
        _boostText.Margin = new Thickness(16, 0, 0, 0);
        DockPanel.SetDock(_boostBig, Dock.Left);
        _boost.Margin = new Thickness(0, 8, 0, 10);
        _boost.ValueChanged += (_, e) => BoostChanged((int)Math.Round(e.NewValue));
        var steps = new WrapPanel();
        foreach (int percent in new[] { 100, 150, 200, 300, 400 })
        {
            var chip = new ToggleButton { Style = Res<Style>("Chip"), Content = percent + " %" };
            chip.Click += (_, _) => { chip.IsChecked = true; _boost.Value = percent; };
            _steps.Add((percent, chip));
            steps.Children.Add(chip);
        }
        _boostHint.Margin = new Thickness(0, 4, 0, 2);
        _boostBody.Children.Add(new DockPanel { Children = { _boostBig, _boostText } });
        _boostBody.Children.Add(_boost);
        _boostBody.Children.Add(steps);
        var boostCard = Card(Header("Amplificateur", _boostDb), new StackPanel { Children = { _boostBody, _boostHint } }, new Thickness(0, 0, 12, 0));

        // ── Sons faibles ──
        var levels = Segments(_levels);
        levels.Margin = new Thickness(0, 6, 0, 10);
        for (int i = 0; i < _levels.Length; i++)
        {
            int level = i;
            System.Windows.Automation.AutomationProperties.SetAutomationId(_levels[i], "Level_" + i);
            _levels[i].Checked += (_, _) => LevelChanged(level);
        }
        _levelText.MinHeight = 50;
        _levelBody.Children.Add(levels);
        _levelBody.Children.Add(_levelText);
        var levelCard = Card(Header("Sons faibles", null), _levelBody, new Thickness(0));

        var upper = Columns(boostCard, levelCard);
        upper.Margin = new Thickness(0, 12, 0, 14);

        // ── Thèmes ──
        _themesGrid.Columns = AudioService.Themes.Length;
        foreach (var t in AudioService.Themes) BuildCard(t);
        _games = new GameSoundCard(UseGame);

        // ── Réglage fin ──
        _reset = MediaHero.SmallButton("\uE777", "Réinitialiser", Reset, out _);
        _reset.Margin = new Thickness(0);
        _reset.ToolTip = "Remet les valeurs prévues de ce thème.";
        DockPanel.SetDock(_reset, Dock.Right);
        _eqTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var eqHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 2), Children = { _reset, _eqTitle } };
        _curve.ToolTip = "Ce que le thème change au son, des graves (20 Hz) aux aigus (20 kHz).";
        _exampleBox = Warn("La configuration d'exemple livrée avec Equalizer APO est encore active : elle ajoute son propre préampli de -6 dB et des filtres de démonstration par-dessus vos thèmes.",
            "Désactiver la configuration d'exemple", "Met ces deux lignes en commentaire dans config.txt ; une copie du fichier est gardée à côté", () =>
            {
                var (ok, message) = EqualizerApo.DisableExample();
                App.Toast(message, !ok);
                ShowState();
            });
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
        _signature.Children.Add(new DockPanel { Children = { intensityName, _intensityText, _intensity } });
        BuildBands();
        _themeSpatial.SelectionChanged += async (_, _) => await ThemeSpatialChanged();
        var themeSpatialText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        themeSpatialText.Children.Add(new TextBlock { Text = "Son 3D de ce thème", FontSize = 12.8 });
        themeSpatialText.Children.Add(Dim("Appliqué chaque fois que vous choisissez ce thème.", 11));
        DockPanel.SetDock(_themeSpatial, Dock.Right);
        var eqBody = new StackPanel { Children = { _themeText, _exampleBox, _curve, _signature, _bandsGrid, Line(new DockPanel { Children = { _themeSpatial, themeSpatialText } }, 14) } };
        var eqCard = Card(eqHeader, eqBody, new Thickness(0, 0, 12, 0));
        eqCard.VerticalAlignment = VerticalAlignment.Top;

        // ── Sortie et son 3D ──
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
        outBody.Children.Add(_output.Tweak(o => o.Margin = new Thickness(0, 4, 0, 0)));
        DockPanel.SetDock(_volumeText, Dock.Right);
        outBody.Children.Add(new DockPanel { Margin = new Thickness(0, 14, 0, 4), Children = { _volumeText, new TextBlock { Text = "Volume de Windows", FontSize = 12.8 } } });
        outBody.Children.Add(_volume);
        DockPanel.SetDock(_mute, Dock.Right);
        outBody.Children.Add(Line(new DockPanel { Children = { _mute, new TextBlock { Text = "Couper le son", FontSize = 12.8, VerticalAlignment = VerticalAlignment.Center } } }, 12));
        _spatialHint.Margin = new Thickness(0, 8, 0, 2);
        var spatialBody = new StackPanel { Children = { _spatial.Tweak(s => s.Margin = new Thickness(0, 4, 0, 0)), _spatialHint } };
        var right = new StackPanel();
        right.Children.Add(Card(Header("Sortie et volume", null), outBody, new Thickness(0, 0, 0, 12)));
        right.Children.Add(Card(Header("Son 3D", null), spatialBody, new Thickness(0)));

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16) };
        page.Children.Add(_hero);
        page.Children.Add(upper);
        page.Children.Add(Label("Thème du son").Tweak(t => t.Margin = new Thickness(2, 0, 0, 8)));
        page.Children.Add(_themesGrid);
        page.Children.Add(_games);
        page.Children.Add(Columns(eqCard, right));
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        _save.Tick += (_, _) => { _save.Stop(); App.SaveSettings(); UpdateCards(); };
        _refresh.Tick += async (_, _) => { if (IsVisible) await RefreshAsync(); };
        _frame.Tick += (_, _) => Frame();
        this.Bind<Action>(h => App.Audio.Changed += h, h => App.Audio.Changed -= h, () => Dispatcher.BeginInvoke(LoadActive));
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible)
            {
                LoadActive();
                await RefreshAsync();
                if (!IsVisible) return;                 // onglet quitté pendant la lecture : pas de minuteur
                _live ??= new LiveSound();
                _refresh.Start(); _frame.Start();
            }
            else
            {
                _refresh.Stop(); _frame.Stop();
                _live?.Dispose(); _live = null;
                if (_comparing) _with.IsChecked = true;   // la page fermée, le réglage est toujours remis
            }
        };
        LoadActive();
        ShowState();
    }

    // ───────────── Construction ─────────────
    private static Grid Columns(UIElement left, UIElement right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        g.Children.Add(left);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    private static StackPanel Segments(params RadioButton[] items)
    {
        var box = new Border { CornerRadius = new CornerRadius(13), Padding = new Thickness(3), Child = Row(items) };
        box.SetResourceReference(Border.BackgroundProperty, "Raise1");
        var row = Row(box);
        row.HorizontalAlignment = HorizontalAlignment.Left;
        row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    private static Grid Bar(TextBlock name, LevelBar bar, TextBlock value)
    {
        name.VerticalAlignment = VerticalAlignment.Center;
        var g = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(bar, 1);
        Grid.SetColumn(value, 2);
        g.Children.Add(name); g.Children.Add(bar); g.Children.Add(value);
        return g;
    }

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
        var content = new StackPanel { Margin = new Thickness(12, 11, 12, 9), Children = { top, curve } };
        var card = new RadioButton { Style = Res<Style>("MediaCard"), GroupName = "AudioTheme", Content = content, ToolTip = t.Description };
        string id = t.Id;
        System.Windows.Automation.AutomationProperties.SetAutomationId(card, "AudioTheme_" + id);
        System.Windows.Automation.AutomationProperties.SetName(card, t.Name);
        card.Checked += async (_, _) => { check.Visibility = Visibility.Visible; name.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); if (_loading) return; if (id == AudioService.GamesId) _games.RevealUnder = _themesGrid; await ApplyTheme(id); };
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
    /// <summary>« Haut-parleurs (HyperX Cloud II Wireless) » → « HyperX Cloud II Wireless » ; « 2 - XG27AQWMG (AMD High Definition Audio Device) » → « XG27AQWMG ».</summary>
    internal static string ShortName(string name)
    {
        if (Regex.Match(name, @"^(?:\d+\s*-\s*)?(.+?)\s*\((?:\d+\s*-\s*)?(.+)\)\s*$") is not { Success: true } m) return name;
        string kind = m.Groups[1].Value.Trim(), device = m.Groups[2].Value.Trim();
        // Le premier mot n'est souvent que le genre de sortie ; quand c'est un vrai nom (écran, sortie renommée), c'est lui qu'on reconnaît.
        bool generic = Regex.IsMatch(kind, @"^(haut-parleurs?|speakers?|casque|headphones?|headset|écouteurs?|earphones?|enceintes?)\b", RegexOptions.IgnoreCase);
        return !generic ? kind : Regex.IsMatch(device, "High Definition Audio|USB Audio", RegexOptions.IgnoreCase) || device.Length < 3 ? name : device;
    }

    private async Task RefreshAsync()
    {
        if (_busy) return;
        try
        {
            var now = await Task.Run(Situation.Read);
            if (_busy) return;
            // Sortie changée pendant une comparaison : l'ancienne retrouve son réglage.
            if (_comparing && now.Current?.Id != _now?.Current?.Id) _with.IsChecked = true;
            _now = now;
            ShowState();
        }
        catch (Exception e) { Log.Error("État audio", e); }
    }

    /// <summary>Bandeau, amplificateur, sortie et son 3D, d'après la dernière lecture de Windows.</summary>
    private void ShowState()
    {
        bool previous = _loading;
        _loading = true;
        var current = _now?.Current;
        var motor = _now?.Motor ?? AudioService.Motor.None;
        bool ours = motor == AudioService.Motor.Astra, blocked = _now?.Link == SoundEngine.Link.Blocked;

        _hero.Title.Text = current == null ? _now == null ? "Lecture du son…" : "Aucune sortie audio" : ShortName(current.Name);
        _hero.Title.ToolTip = current?.Name;
        _hero.Desc.Text = current == null ? _now == null ? "" : "Branchez un casque ou des enceintes pour régler le son."
            : ours ? "Tout ce que joue le PC passe par AstraHub avant de sortir : thème, amplificateur et limiteur. Il continue même AstraHub fermé."
            : blocked ? _now!.Why + " AstraHub peut réparer le branchement."
            : motor == AudioService.Motor.EqualizerApo ? "Equalizer APO est branché ici : les thèmes agissent, mais pas l'amplificateur ni les sons faibles. AstraHub peut prendre sa place."
            : "AstraHub n'est pas encore branché sur cette sortie : les thèmes et l'amplificateur n'y changent rien pour l'instant.";
        _connect.Visibility = current != null && !ours ? Visibility.Visible : Visibility.Collapsed;
        _connectText.Text = blocked ? "Réparer le branchement" : "Brancher AstraHub";
        _connect.IsEnabled = _disconnect.IsEnabled = !_busy;
        _compare.Visibility = _disconnect.Visibility = ours ? Visibility.Visible : Visibility.Collapsed;
        _leave.Visibility = motor == AudioService.Motor.EqualizerApo && EqualizerApo.IsHooked ? Visibility.Visible : Visibility.Collapsed;
        _hero.Buttons.Visibility = current != null ? Visibility.Visible : Visibility.Collapsed;
        _afterRow.Visibility = ours ? Visibility.Visible : Visibility.Collapsed;
        _beforeName.Text = ours ? "Avant" : "Niveau";
        if (!_comparing) _with.IsChecked = true;

        var o = ours && Key is { } key ? Opt.Output(key) : new SoundOutput();
        _boostBody.IsEnabled = _levelBody.IsEnabled = ours && !_comparing;
        _boostBody.Opacity = _levelBody.Opacity = ours ? 1 : 0.5;
        if (!_boost.IsMouseCaptureWithin) _boost.Value = Math.Clamp(o.Boost, 100, SoundOutput.MaxBoost);
        _levels[Math.Clamp(o.Level, 0, 2)].IsChecked = true;
        _levelText.Text = LevelTexts[Math.Clamp(o.Level, 0, 2)];
        ShowBoost();

        if (_now != null)
        {
            if (!_output.IsDropDownOpen) { _output.ItemsSource = _now.Outputs; _output.SelectedItem = current; }
            if (_now.Volume is var (level, muted) && !_volume.IsMouseCaptureWithin)
            {
                _volume.Value = level;
                _volumeText.Text = level + " %";
                _mute.IsChecked = muted;
            }
            var formats = new List<SpatialFormat> { new(AudioService.SpatialOff, "Désactivé") };
            formats.AddRange(_now.Formats);
            if (!_spatial.IsDropDownOpen)
            {
                _spatial.ItemsSource = formats;
                _spatial.SelectedItem = formats.FirstOrDefault(f => AudioService.IsOff(_now.Spatial) ? f.Id == AudioService.SpatialOff : f.Id.Equals(_now.Spatial, StringComparison.OrdinalIgnoreCase));
                _spatial.IsEnabled = _themeSpatial.IsEnabled = _now.SpatialSupported;
                _formats = _now.Formats;
                if (!_themeSpatial.IsDropDownOpen) FillThemeSpatial();
            }
            bool dolby = _now.Formats.Any(f => f.Name.StartsWith("Dolby", StringComparison.Ordinal));
            _spatialHint.Text = !_now.SpatialSupported ? "Cette sortie ne prend pas en charge le son 3D de Windows."
                : dolby ? "Situe les sons autour de vous, avec les jeux et films compatibles."
                : "Situe les sons autour de vous. Dolby Atmos n'est pas proposé ici : il demande l'application Dolby Access et une licence valable pour cette sortie.";
        }
        _exampleBox.Visibility = motor == AudioService.Motor.EqualizerApo && EqualizerApo.HasExample ? Visibility.Visible : Visibility.Collapsed;
        _loading = previous;
        ShowPill();
    }

    private void Pill(string text, string brush)
    {
        if (_pillText.Text == text) return;
        _pillText.Text = text;
        _pillText.SetResourceReference(TextBlock.ForegroundProperty, brush);
        _pillDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brush);
    }

    /// <summary>Ce qui se passe réellement, d'après l'état publié par le moteur : « branché » dans Windows ne suffit pas à dire « actif ».</summary>
    private void ShowPill()
    {
        if (_busy) return;
        var live = _live?.Last;
        if (_now?.Current == null) Pill(_now == null ? "Lecture…" : "Rien de branché", "TextDim");
        else if (Ours)
        {
            if (_comparing) Pill("Son d'origine, pour comparer", "Warn");
            else if (live?.State is { AgeMs: < 1500 }) Pill("AstraHub agit en direct", "Good");
            else if (live is { Playing: true }) Pill("Le son ne passe pas encore par AstraHub", "Warn");
            else Pill("Branché, rien ne joue", "Good");
        }
        else if (_now.Link == SoundEngine.Link.Blocked) Pill("Branchement interrompu", "Warn");
        else if (_now.Motor == AudioService.Motor.EqualizerApo) Pill("Equalizer APO branché", "Accent2");
        else Pill("Pas branché", "Warn");
    }

    private void Frame()
    {
        if (_live is not { } live) return;
        live.Resting = Window.GetWindow(this) is not { WindowState: not WindowState.Minimized };
        if (live.Resting) return;
        double seconds = Math.Min(0.1, _clock.Elapsed.TotalSeconds);
        _clock.Restart();
        var r = live.Last;
        bool running = Ours && r.State is { AgeMs: < 400 };
        double before = running ? r.State!.In : r.Peak, after = running ? r.State!.Out : 0;
        _before.Show(before, seconds);
        _after.Show(after, seconds);
        if (Environment.TickCount64 < _nextText) { ShowPill(); return; }
        _nextText = Environment.TickCount64 + 120;   // les chiffres changent huit fois par seconde : lisibles, et bien moins de travail
        Text(_beforeDb, _before.Db is { } b ? $"{b:0} dB" : "–");
        Text(_afterDb, _after.Db is { } a ? $"{a:0} dB" : "–");

        // Le limiteur agit par à-coups : sa plus forte retenue reste affichée une seconde.
        double held = running && r.State!.Held > 0 ? -20 * Math.Log10(r.State.Held) : 0, now = Environment.TickCount64 / 1000.0;
        if (held >= _heldDb || now > _heldUntil) { _heldDb = held; _heldUntil = now + 1; }
        Text(_held, !Ours ? _now == null ? "" : "Une fois AstraHub branché, vous verrez ici le son avant et après."
            : _comparing ? "Vous écoutez le son d'origine."
            : !running && r.Playing ? "Relancez le programme qui joue ; si rien ne change, redémarrez le PC."
            : _heldDb >= 6 ? $"Le limiteur retient {_heldDb:0} dB : ce son est déjà au maximum, monter encore ne ferait que l'écraser."
            : _heldDb >= 0.5 ? $"Le limiteur retient {_heldDb:0.#} dB sur les pointes : aucune saturation."
            : "Le limiteur n'a rien à retenir : aucune saturation.");
        ShowPill();

        static void Text(TextBlock t, string text) { if (t.Text != text) t.Text = text; }
    }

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
        _eqTitle.Text = $"RÉGLAGE FIN DU THÈME {AudioService.NameOf(id).ToUpperInvariant()}";
        _themeText.Text = AudioService.PresetOf(id)?.About ?? theme.Description;
        _intensity.Value = Math.Clamp(_values.Intensity, 0, 150);
        _intensityText.Text = $"{_intensity.Value:0} %";
        _signature.Visibility = AudioService.SignatureOf(id, 100).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCurve();
        UpdateCards();
        _games.Refresh();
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
        _reset.Visibility = App.Audio.IsCustom(Opt.Active) ? Visibility.Visible : Visibility.Hidden;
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

    private void UpdateCurve() => _curve.SetCurve(EqCurve.Response(_values.Bands, AudioService.SignatureOf(Opt.Active, _values.Intensity), 160));

    // ───────────── Amplificateur et sons faibles ─────────────
    private void ShowBoost()
    {
        int percent = (int)Math.Round(_boost.Value);
        double db = 20 * Math.Log10(percent / 100.0);
        _boostBig.Text = percent + " %";
        _boostDb.Text = percent == 100 ? "0 dB" : $"+{db:0.#} dB";
        _boostText.Text = percent == 100 ? "Le volume maximum d'origine." : percent < 200 ? "Plus fort que le maximum de Windows." : percent == 200 ? "Deux fois le maximum de Windows." : percent < 400 ? "Bien au-delà du maximum de Windows." : "Quatre fois le maximum de Windows.";
        foreach (var (p, chip) in _steps) chip.IsChecked = p == percent;
        bool loud = Ours && percent >= 250, low = Ours && percent > 100 && _now?.Volume is { Volume: < 90 };
        _boostHint.Text = !Ours ? "Disponible une fois AstraHub branché sur cette sortie."
            : loud ? "Très fort : baissez d'abord le volume de Windows, surtout au casque, et montez doucement."
            : low ? $"Le volume de Windows est à {_now!.Volume!.Value.Volume} % : il reste de la marge de ce côté-là aussi."
            : "Pour un film, une vidéo ou un jeu trop bas. Un limiteur empêche le son de saturer. Réglage propre à cette sortie.";
        _boostHint.SetResourceReference(TextBlock.ForegroundProperty, loud ? "WarnText" : "TextDim");
    }

    private void BoostChanged(int percent)
    {
        ShowBoost();
        if (_loading || !Ours || Key is not { } key) return;
        Opt.Output(key).Boost = percent;
        App.Audio.PreviewOutput(key);
        _save.Stop(); _save.Start();
    }

    private void LevelChanged(int level)
    {
        _levelText.Text = LevelTexts[level];
        if (_loading || !Ours || Key is not { } key) return;
        Opt.Output(key).Level = level;
        App.Audio.PreviewOutput(key);
        _save.Stop(); _save.Start();
    }

    /// <summary>Son d'origine ou réglé, en 25 ms et sans coupure : la différence s'entend tout de suite.</summary>
    private void Compare(bool original)
    {
        if (_loading || original == _comparing || Key is not { } key) return;
        _comparing = original;
        _ = Task.Run(() => original ? App.Audio.SendOriginal(key) : App.Audio.SendOutput(key));
        _boostBody.IsEnabled = _levelBody.IsEnabled = Ours && !_comparing;
        ShowPill();
    }

    // ───────────── Brancher ─────────────
    private async Task ConnectAsync()
    {
        if (_busy || _now?.Current is not { } output || !Ready()) return;
        string name = ShortName(output.Name);
        bool unsigned = await Task.Run(() => SoundEngine.NeedsUnsigned);
        if (!Dialogs.Confirm("Brancher AstraHub sur cette sortie ?",
            $"AstraHub ajoute son module au moteur audio de Windows pour « {name} ». Thèmes, amplificateur et limiteur agiront alors sur tout ce que joue le PC.\n\n" +
            "• Le son est coupé une à deux secondes. Un programme déjà ouvert peut rester muet : il suffit de le relancer.\n" +
            "• Les effets déjà en place (DTS, Dolby, Realtek…) restent.\n" +
            (unsigned ? "• D'ordinaire, Windows n'accepte dans son moteur audio que les modules signés par Microsoft. AstraHub lève cette règle, pour le son seulement : de rares films protégés pourraient refuser de se lire.\n" : "") +
            "• « Débrancher » remet tout comme avant.", "Brancher")) return;
        await Work(step => App.Audio.Connect(output.Id, step));
    }

    private async Task DisconnectAsync()
    {
        if (_busy || _now?.Current is not { } output || !Ready()) return;
        if (!Dialogs.Confirm("Débrancher AstraHub ?", $"« {ShortName(output.Name)} » retrouve ses effets d'origine : les thèmes et l'amplificateur n'y agiront plus. Le son est coupé une à deux secondes.", "Débrancher")) return;
        await Work(_ => App.Audio.Disconnect(output.Id));
    }

    /// <summary>Droits administrateur, et jamais pendant une partie : le jeu resterait muet.</summary>
    private static bool Ready()
    {
        if (!Admin.IsElevated) { App.Toast("Ouvrez AstraHub en administrateur pour changer le branchement du son.", true); return false; }
        if (App.Play.Current is { Length: > 0 } game) { App.Toast($"{game} est ouvert : le son du jeu serait coupé. À faire après la partie.", true); return false; }
        return true;
    }

    private async Task Work(Func<Action<string>, (bool Ok, string Message)> action)
    {
        _busy = true;
        _comparing = false;
        ShowState();
        Pill("Un instant…", "Accent");
        try
        {
            var (ok, message) = await Task.Run(() => action(step => Dispatcher.BeginInvoke(() => Pill(step, "Accent"))));
            App.SaveSettings();
            App.Toast(message, !ok);
        }
        catch (Exception e) { Log.Error("Branchement du son", e); App.Toast("Branchement du son : " + e.Message, true); }
        finally { _busy = false; }
        await RefreshAsync();
    }

    // ───────────── Thèmes ─────────────
    private Task ApplyTheme(string id) => ApplyTheme(id, () => App.Audio.Apply(id));

    /// <summary>Réglage publié pour un jeu, ou retour au thème Jeux d'origine (vide).</summary>
    private Task UseGame(string presetId) => ApplyTheme(AudioService.GamesId, () => App.Audio.UseGame(presetId));

    private async Task ApplyTheme(string id, Func<List<string>> apply)
    {
        _themesGrid.IsEnabled = false;
        try
        {
            var report = await Task.Run(apply);
            App.SaveSettings();
            string name = AudioService.NameOf(id);
            string? refused = report.FirstOrDefault(l => l.StartsWith("✗"));
            bool idle = _now?.Current != null && _now.Motor == AudioService.Motor.None && id != "defaut";
            App.Toast(refused != null ? refused[2..] : idle ? $"« {name} » choisi, mais il n'agira qu'une fois AstraHub branché sur cette sortie." : $"Thème sonore « {name} » appliqué.", refused != null || idle);
        }
        catch (Exception ex)
        {
            Log.Error("Thème sonore", ex);
            App.Toast("Thème sonore : " + ex.Message, true);
        }
        finally
        {
            _themesGrid.IsEnabled = true;
            _comparing = false;
            LoadActive();
            await RefreshAsync();
        }
    }

    private async Task ThemeSpatialChanged()
    {
        if (_loading || _themeSpatial.SelectedItem is not SpatialFormat choice || choice.Id == _values.Spatial) return;
        _values.Spatial = choice.Id;
        App.Audio.Keep(_values);
        await ApplyTheme(Opt.Active);
    }

    private void OnEdited()
    {
        UpdateCurve();
        App.Audio.Keep(_values);
        App.Audio.Preview(_values);
        if (_comparing) { _comparing = false; _with.IsChecked = true; }
        _save.Stop();
        _save.Start();
    }

    private async void Reset()
    {
        App.Audio.ResetTheme(Opt.Active);
        await ApplyTheme(Opt.Active);
    }

    // ───────────── Sortie et son 3D ─────────────
    private async Task OutputChanged()
    {
        if (_loading || _output.SelectedItem is not AudioDevice device || device.IsDefault) return;
        bool ok = await Task.Run(() => Audio.SetDefault(device.Id));
        App.Toast(ok ? $"Sortie par défaut : {device.Name}." : "Windows a refusé le changement de sortie.", !ok);
        await RefreshAsync();
    }

    private async Task SpatialChanged()
    {
        if (_loading || _spatial.SelectedItem is not SpatialFormat format) return;
        string error = await Task.Run(() => Audio.SetSpatial(format.Id));
        App.Toast(error == "" ? $"Son 3D : {format.Name}." : $"{format.Name} : {error}", error != "");
        await RefreshAsync();
    }
}
