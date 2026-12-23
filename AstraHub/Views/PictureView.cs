using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Dolby Vision : un profil d'image par situation, appliqué à l'écran en un clic. Bandeau avec le profil actif et un
/// aperçu avant / après sur une image de jeu, profils en cartes illustrées, curseurs sur deux colonnes, ce que le PC
/// peut régler et les options. Ce sont de vrais réglages de l'image (Windows, pilote AMD, moniteur) ; le format HDR
/// « Dolby Vision » lui-même dépend de l'écran et du contenu.
/// </summary>
public sealed class PictureView : UserControl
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

    private readonly MediaHero _hero = new("Profil actif");
    private readonly Border _hdrPill, _hdrInner;
    private readonly Ellipse _hdrDot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hdrText = new() { FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _reset;
    private readonly Image _before = new() { Stretch = Stretch.UniformToFill }, _after = new() { Stretch = Stretch.UniformToFill };
    private readonly Grid _compare = new() { ClipToBounds = true, Cursor = Cursors.SizeWE, Background = Brushes.Black };
    private readonly TextBlock _afterTag = new();
    private double _split = 0.5;
    private PicturePreview.Pixels? _main, _thumb;

    private readonly UniformGrid _cardsGrid = new() { Rows = 1, Margin = new Thickness(0, 14, -12, 14) };
    private readonly Dictionary<string, (RadioButton Card, Border Thumb, Border Check, Border Tag)> _cards = new();
    private readonly Border _hdrNote;
    private readonly Border _fidelity;
    private readonly StackPanel _fidelityBody = new();
    private bool _faithfulShown;
    private int _fidelityRun;
    private StackPanel _fidelityGames = new();
    private readonly TextBlock _hdrNoteText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), FontSize = 12 };
    private readonly TextBlock _slidersTitle = new() { FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<(SliderDef Def, Slider Slider, TextBlock Value, Border Row)> _sliders = new();
    private readonly ComboBox _hdrCombo = new() { Width = 190 };
    private readonly TextBlock _hdrHint = Dim("L'écran clignote une seconde au changement.", 11);
    private readonly StackPanel _caps = new();
    private readonly List<Option> _options = new();

    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer _preview = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private readonly DispatcherTimer _hdrTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private PictureValues _values = new();
    private bool _loading, _hdrAnimated;
    private string _hdrShown = "";

    private static PictureOptions Opt => App.Settings.Picture;

    public PictureView()
    {
        // ── Bandeau ──
        _hdrInner = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 9, 3), Child = Row(_hdrDot, _hdrText) };
        _hdrInner.SetResourceReference(Border.BackgroundProperty, "Card");
        _hdrPill = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(1.5), Margin = new Thickness(10, 0, 0, 0), Child = _hdrInner, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        _hero.KickerRow.Children.Add(_hdrPill);
        _reset = MediaHero.SmallButton("\uE777", "Réinitialiser le profil", Reset, out _);
        _reset.ToolTip = "Remet les valeurs prévues de ce profil.";
        _hero.Buttons.Children.Add(_reset);
        _hero.Buttons.Children.Add(MediaHero.SmallButton("\uE9F9", "Dernier résultat", () =>
            Dialogs.Info("Dernier résultat", App.Picture.LastReport.Count == 0 ? "Aucun profil appliqué pour l'instant." : string.Join("\n", App.Picture.LastReport)), out _));

        // Aperçu avant / après : glisser pour déplacer la séparation.
        _after.Clip = new RectangleGeometry();
        var divider = new Border { Width = 2, Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.6 } };
        var knob = Glyph("\uE76B", 10);
        knob.Foreground = Brushes.Black; knob.HorizontalAlignment = HorizontalAlignment.Center;
        var handle = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Child = knob };
        _compare.Children.Add(_before);
        _compare.Children.Add(_after);
        _compare.Children.Add(divider);
        _compare.Children.Add(handle);
        _compare.Children.Add(CornerTag(_afterTag, HorizontalAlignment.Left));
        _compare.Children.Add(CornerTag(new TextBlock { Text = "SANS" }, HorizontalAlignment.Right));
        void Place()
        {
            double w = _compare.ActualWidth, h = _compare.ActualHeight, x = w * _split;
            ((RectangleGeometry)_after.Clip).Rect = new Rect(0, 0, x, h);
            divider.Margin = new Thickness(x - 1, 0, 0, 0);
            handle.Margin = new Thickness(x - 14, 0, 0, 0);
        }
        void Move(MouseEventArgs e) { if (_compare.ActualWidth > 0) { _split = Math.Clamp(e.GetPosition(_compare).X / _compare.ActualWidth, 0.04, 0.96); Place(); } }
        _compare.SizeChanged += (_, _) => Place();
        _compare.MouseLeftButtonDown += (_, e) => { _compare.CaptureMouse(); Move(e); };
        _compare.MouseMove += (_, e) => { if (_compare.IsMouseCaptured) Move(e); };
        _compare.MouseLeftButtonUp += (_, _) => _compare.ReleaseMouseCapture();
        _compare.ToolTip = "Aperçu sur une image de jeu, calculé avec la même correction que celle envoyée à l'écran. Couleurs et nuance (pilote AMD) sont approchées ; la luminosité du moniteur n'est pas représentée. Glissez pour comparer.";
        // Changer d'image : un autre jeu de la bibliothèque.
        var shuffle = GameView.GlassButton("\uE8B1", "Autre image de jeu", () => LoadPreviewAsync());
        shuffle.HorizontalAlignment = HorizontalAlignment.Right;
        shuffle.VerticalAlignment = VerticalAlignment.Bottom;
        shuffle.Margin = new Thickness(0, 0, 10, 10);
        _compare.Children.Add(shuffle);
        _hero.Right.Child = _compare;
        _hero.ShowRight(false);

        // ── Profils ──
        _cardsGrid.Columns = PictureService.Profiles.Length;
        foreach (var p in PictureService.Profiles) BuildCard(p);

        // ── Note HDR ──
        var noteIcon = Glyph("\uE946", 14);
        noteIcon.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
        DockPanel.SetDock(noteIcon, Dock.Left);
        _hdrNote = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed,
            Child = new DockPanel { Children = { noteIcon, _hdrNoteText } } };
        _hdrNote.SetResourceReference(Border.BackgroundProperty, "Accent2Wash");
        _hdrNote.SetResourceReference(Border.BorderBrushProperty, "Accent2Line");
        _hdrNoteText.SetResourceReference(TextBlock.ForegroundProperty, "InfoText");

        // ── Analyse du profil Fidèle ──
        var source = Dim("écran, signal, Windows, pilote et moniteur", 11);
        source.TextWrapping = TextWrapping.NoWrap;
        source.VerticalAlignment = VerticalAlignment.Center;
        var fidelityHeader = Header("Analyse de l'écran · Auto IA", null);
        DockPanel.SetDock(source, Dock.Right);
        fidelityHeader.Children.Insert(0, source);
        _fidelity = Card(fidelityHeader, _fidelityBody, new Thickness(0, 0, 0, 12));
        _fidelity.Visibility = Visibility.Collapsed;

        // ── Curseurs ──
        var sliders = new List<UIElement>();
        foreach (var def in Defs) sliders.Add(BuildSlider(def));
        _hdrCombo.Items.Add(new ComboBoxItem { Content = "Ne pas modifier" });
        _hdrCombo.Items.Add(new ComboBoxItem { Content = "Activer le HDR" });
        _hdrCombo.Items.Add(new ComboBoxItem { Content = "Couper le HDR" });
        _hdrCombo.SelectionChanged += async (_, _) => await HdrChanged();
        var hdrText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        hdrText.Children.Add(new TextBlock { Text = "HDR de Windows", FontSize = 12.8 });
        hdrText.Children.Add(_hdrHint);
        DockPanel.SetDock(_hdrCombo, Dock.Right);
        var hdrRow = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 2), Margin = new Thickness(0, 4, 0, 0), Child = new DockPanel { Children = { _hdrCombo, hdrText } } };
        hdrRow.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        var slidersBody = new StackPanel();
        slidersBody.Children.Add(Options(sliders, 2));
        slidersBody.Children.Add(hdrRow);
        var hint = Dim("l'image change tout de suite", 11.5);
        hint.TextWrapping = TextWrapping.NoWrap;
        hint.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(hint, Dock.Right);
        _slidersTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var slidersHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { hint, _slidersTitle } };
        var slidersCard = Card(slidersHeader, slidersBody, new Thickness(0, 0, 12, 0));
        slidersCard.VerticalAlignment = VerticalAlignment.Top;

        // ── Ce que le PC peut régler, options ──
        AddOption("\uE718", "Garder après la fermeture", "Le profil reste appliqué et revient à chaque démarrage. Désactivé : l'écran retrouve exactement ses réglages de départ quand vous quittez AstraHub.",
            () => Opt.KeepAfterExit, v => Opt.KeepAfterExit = v);
        AddOption("\uE706", "Régler la luminosité du moniteur", "Autorise les profils à commander l'écran lui-même (DDC/CI).",
            () => Opt.UseBacklight, v => { Opt.UseBacklight = v; RefreshCaps(); });
        AddOption("\uE895", "Maintenir le profil", "Repose le profil si Windows le réinitialise (veille, changement de mode, jeu en plein écran).",
            () => Opt.KeepApplied, v => Opt.KeepApplied = v);
        AddOption("\uE7FC", "Profil FPS automatique en jeu", "Active le profil FPS quand un jeu est lancé depuis AstraHub, puis revient au profil précédent à sa fermeture.",
            () => Opt.FpsOnGameLaunch, v => Opt.FpsOnGameLaunch = v);
        var right = new StackPanel();
        right.Children.Add(Card(Header("Ce que ce PC peut régler", null), _caps, new Thickness(0, 0, 0, 12)));
        right.Children.Add(Card(Header("Options", null), Options(_options.Select(o => (UIElement)o.Root).ToList(), 1), new Thickness(0)));

        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 280 });
        lower.Children.Add(slidersCard);
        Grid.SetColumn(right, 1);
        lower.Children.Add(right);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16) };
        page.Children.Add(_hero);
        page.Children.Add(_cardsGrid);
        page.Children.Add(_fidelity);
        page.Children.Add(_hdrNote);
        page.Children.Add(lower);
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        _save.Tick += (_, _) => { _save.Stop(); App.SaveSettings(); UpdateCards(); RenderThumb(Opt.Active); };
        _preview.Tick += (_, _) => { _preview.Stop(); RenderMain(); };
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
        LoadPreviewAsync();
    }

    private static Border CornerTag(TextBlock text, HorizontalAlignment side)
    {
        text.FontSize = 10; text.FontWeight = FontWeights.ExtraBold; text.Foreground = Brushes.White;
        return new Border { Background = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(10),
            HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top, Child = text, IsHitTestVisible = false };
    }

    // ───────────── Construction ─────────────
    private void BuildCard(PictureProfile p)
    {
        var bigIcon = Glyph(p.Icon, 22);
        bigIcon.Foreground = Brushes.White; bigIcon.HorizontalAlignment = HorizontalAlignment.Center; bigIcon.Opacity = 0.9;
        var thumb = new Border { Height = 64, CornerRadius = new CornerRadius(12.5, 12.5, 0, 0), Child = bigIcon };
        thumb.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        var name = new TextBlock { Text = p.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var tagText = new TextBlock { Text = "MODIFIÉ", FontSize = 9.5, FontWeight = FontWeights.Bold };
        tagText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var tag = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, Child = tagText };
        tag.SetResourceReference(Border.BackgroundProperty, "AccentWash");
        var icon = Glyph(p.Icon, 13);
        icon.Margin = new Thickness(0, 0, 8, 0);
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var bottom = new DockPanel { Margin = new Thickness(11, 8, 10, 9) };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(tag, Dock.Right);
        bottom.Children.Add(icon);
        bottom.Children.Add(tag);
        bottom.Children.Add(name);
        var checkGlyph = Glyph("\uE73E", 10);
        checkGlyph.Foreground = Brushes.White; checkGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        var check = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(7), Visibility = Visibility.Collapsed, Child = checkGlyph };
        check.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        var content = new Grid();
        content.Children.Add(new StackPanel { Children = { thumb, bottom } });
        content.Children.Add(check);
        var card = new RadioButton { Style = Res<Style>("MediaCard"), GroupName = "PictureProfile", Content = content, ToolTip = p.Description };
        string id = p.Id;
        System.Windows.Automation.AutomationProperties.SetAutomationId(card, "Profile_" + id);
        System.Windows.Automation.AutomationProperties.SetName(card, p.Name);
        // « Checked » plutôt que « Click » : fonctionne aussi au clavier et avec les outils d'accessibilité.
        card.Checked += async (_, _) => { check.Visibility = Visibility.Visible; name.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); if (!_loading) await ApplyProfile(id); };
        card.Unchecked += (_, _) => { check.Visibility = Visibility.Collapsed; name.SetResourceReference(TextBlock.ForegroundProperty, "Text"); };
        _cards[id] = (card, thumb, check, tag);
        _cardsGrid.Children.Add(card);
    }

    private Border BuildSlider(SliderDef def)
    {
        var value = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 12.5 };
        value.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(value, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
        header.Children.Add(value);
        header.Children.Add(new TextBlock { Text = def.Label, FontSize = 12.8, TextTrimming = TextTrimming.CharacterEllipsis });
        var slider = new Slider { Minimum = def.Min, Maximum = def.Max, SmallChange = def.Step, LargeChange = def.Step * 5, TickFrequency = def.Step, IsSnapToTickEnabled = true };
        System.Windows.Automation.AutomationProperties.SetAutomationId(slider, "Slider_" + _sliders.Count);
        System.Windows.Automation.AutomationProperties.SetName(slider, def.Label);
        slider.ValueChanged += (_, e) =>
        {
            int x = (int)Math.Round(e.NewValue);
            value.Text = def.Format(x);
            if (_loading) return;
            def.Set(_values, x);
            OnEdited();
        };
        var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 4), Background = Brushes.Transparent, ToolTip = def.Hint,
            Child = new StackPanel { Children = { header, slider } } };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _sliders.Add((def, slider, value, row));
        return row;
    }

    private void AddOption(string glyph, string title, string description, Func<bool> get, Action<bool> set) => _options.Add(new Option(glyph, title, null, description, get, set));

    // ───────────── Aperçu ─────────────
    private async void LoadPreviewAsync()
    {
        try
        {
            var (main, thumb, game) = await Task.Run(() => { var (m, name) = PicturePreview.Load(720); return (m, m == null ? null : Shrink(m, 280), name); });
            if (main == null) return;
            _compare.ToolTip = $"Aperçu sur une image de {game}, calculé avec la même correction que celle envoyée à l'écran. Couleurs et nuance (pilote AMD) sont approchées ; la luminosité du moniteur n'est pas représentée. Glissez pour comparer.";
            _main = main; _thumb = thumb;
            var before = BitmapSource.Create(main.Width, main.Height, 96, 96, PixelFormats.Bgra32, null, main.Bgra, main.Width * 4);
            before.Freeze();
            _before.Source = before;
            _hero.ShowRight(true);
            RenderMain();
            foreach (var p in PictureService.Profiles) RenderThumb(p.Id);
        }
        catch (Exception e) { Log.Error("Aperçu d'image", e); }
    }

    private static PicturePreview.Pixels Shrink(PicturePreview.Pixels p, int width)
    {
        var bmp = BitmapSource.Create(p.Width, p.Height, 96, 96, PixelFormats.Bgra32, null, p.Bgra, p.Width * 4);
        bmp.Freeze();
        return PicturePreview.From(bmp, width);
    }

    private async void RenderMain()
    {
        if (_main == null) return;
        try
        {
            var v = _values.Clone();
            var main = _main;
            _after.Source = await Task.Run(() => PicturePreview.Render(main, v));
        }
        catch (Exception e) { Log.Error("Aperçu d'image", e); }
    }

    private async void RenderThumb(string id)
    {
        if (_thumb == null || !_cards.TryGetValue(id, out var c)) return;
        try
        {
            var v = App.Picture.ValuesOf(id);
            var thumb = _thumb;
            var bmp = await Task.Run(() => PicturePreview.Render(thumb, v));
            c.Thumb.Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
            c.Thumb.Child = null;
        }
        catch (Exception e) { Log.Error("Aperçu d'image", e); }
    }

    // ───────────── État ─────────────
    private void LoadActive()
    {
        _loading = true;
        var profile = PictureService.Profile(Opt.Active);
        _values = App.Picture.ValuesOf(profile.Id);
        foreach (var (def, slider, value, _) in _sliders)
        {
            int x = Math.Clamp(def.Get(_values), def.Min, def.Max);
            slider.Value = x;
            value.Text = def.Format(x);
        }
        _hdrCombo.SelectedIndex = Math.Clamp(_values.Hdr, 0, 2);
        if (_cards.TryGetValue(profile.Id, out var card)) card.Card.IsChecked = true;
        _slidersTitle.Text = $"RÉGLAGES DU PROFIL {profile.Name.ToUpperInvariant()}";
        _hero.Title.Text = profile.Name;
        _hero.Desc.Text = profile.Description;
        _afterTag.Text = "AVEC " + profile.Name.ToUpperInvariant();
        bool faithful = profile.Id == PictureService.Faithful;
        _fidelity.Visibility = faithful ? Visibility.Visible : Visibility.Collapsed;
        if (faithful) RefreshFidelity();
        if (faithful != _faithfulShown) { _faithfulShown = faithful; RefreshCaps(); }
        UpdateCards();
        RenderMain();
        _loading = false;
    }

    private void UpdateCards()
    {
        foreach (var (id, c) in _cards) c.Tag.Visibility = App.Picture.IsCustom(id) ? Visibility.Visible : Visibility.Collapsed;
        bool custom = App.Picture.IsCustom(Opt.Active);
        _reset.IsEnabled = custom;
        var v = _values;
        var meta = new List<(string, string?, string?)>
        {
            ("Gamma", (v.Gamma / 100.0).ToString("0.00"), null),
            ("Contraste", v.Contrast + " %", null),
            ("Couleurs", v.Saturation + " %", "Réglées par le pilote AMD"),
            ("Blanc", v.Temperature + " K", null),
        };
        if (Opt.Active == PictureService.Faithful)
        {
            meta = new() { ("Selon le contenu", null, "Bureau et jeux SDR en SDR exact, jeux HDR en HDR, d'après l'analyse de l'écran") };
            foreach (var plan in App.Picture.LastPlans)
                meta.Add((plan.Screen, plan.Hdr == true ? "SDR · HDR en jeu" : plan.Sdr ? "SDR" : "HDR", null));
            int fixes = App.Picture.LastPlans.Sum(p => p.Checks.Count(c => c.State == 1));
            meta.Add(fixes > 0 ? (Fmt.Agree(fixes, $"{fixes} réglage(s) corrigé(s)"), null, "Remis sur la référence par Auto IA (voir l'analyse)") : ("Aucune retouche", null, "Gamma, contraste, couleurs et blanc d'origine"));
            _hero.SetMeta(meta);
            return;
        }
        if (v.Hdr == 1) meta.Add(("HDR demandé", null, "Le profil active le HDR de Windows si l'écran le permet"));
        if (custom) meta.Add(("Modifié par vous", null, "« Réinitialiser le profil » remet ses valeurs prévues"));
        _hero.SetMeta(meta);
    }

    /// <summary>Lit en arrière-plan ce que le matériel accepte, puis grise les curseurs sans effet.</summary>
    private async void RefreshCaps()
    {
        _ = RefreshHdr();
        try
        {
            var (amd, backlight, hdr, amdStatus, hdrCap) = await Task.Run(() =>
            {
                var on = HdrDisplays.List().FirstOrDefault(d => d.Supported);
                return (App.Picture.HasAmdColor, App.Picture.HasBacklight, Screens.GetHdr(), Amd.Status, on == null ? (Ok: false, Detail: "") : HdrColor.Capability(on));
            });
            bool hdrReady = hdr.Enabled && hdrCap.Ok;
            _caps.Children.Clear();
            AddCap(true, "Luminosité, contraste, gamma, ombres, température", hdr.Enabled ? "en SDR : table gamma de Windows" : "table gamma de Windows");
            AddCap(amd, "Couleurs et nuance", amd ? "pilote AMD Radeon" + (hdr.Enabled ? " (en SDR)" : "") : amdStatus);
            if (hdr.Supported) AddCap(hdrCap.Ok, "Tous ces réglages en HDR", hdrCap.Ok && !Admin.IsElevated ? "droits administrateur requis" : hdrCap.Detail);
            AddCap(backlight, "Luminosité du moniteur", backlight ? "DDC/CI" : "l'écran ne répond pas en DDC/CI");
            AddCap(hdr.Supported, "HDR de Windows", !hdr.Supported ? "écran non HDR" : hdr.Enabled ? "actuellement activé" : "actuellement désactivé");
            bool faithful = Opt.Active == PictureService.Faithful;
            foreach (var (def, slider, _, row) in _sliders)
            {
                bool ok = !faithful && (def.Needs switch { "amd" => amd || hdrReady, "backlight" => backlight && Opt.UseBacklight, _ => true });
                slider.IsEnabled = ok;
                row.ToolTip = faithful ? "Auto IA : aucune retouche, tout est réglé d'après l'écran et le jeu en cours."
                    : ok ? def.Hint : def.Needs == "amd" ? "Indisponible : pilote AMD Radeon requis." : backlight ? "Désactivé dans les options." : "Indisponible : l'écran ne répond pas en DDC/CI.";
                row.Opacity = ok ? 1 : 0.6;
            }
            _hdrCombo.IsEnabled = hdr.Supported && !faithful;
            _hdrHint.Text = faithful ? "Automatique : SDR au bureau, HDR pendant les jeux HDR, d'où qu'ils soient lancés." : hdr.Supported ? "L'écran clignote une seconde au changement." : "Cet écran n'est pas HDR.";
            _hdrNote.Visibility = hdr.Enabled && !faithful ? Visibility.Visible : Visibility.Collapsed;
            _hdrNoteText.Text = hdrReady
                ? "HDR actif : les profils sont appliqués par la carte graphique (jeux plein écran compris), par-dessus votre étalonnage HDR. L'effet est complet jusqu'au blanc SDR de Windows et s'efface dans les hautes lumières. La plupart des écrans verrouillent leur luminosité matérielle en HDR."
                : "HDR actif, mais " + (hdrCap.Detail.Length > 0 ? hdrCap.Detail : "correction indisponible") + " : les profils ne peuvent pas agir sur cet écran tant qu'il est en HDR.";
        }
        catch (Exception e) { Log.Error("Image / capacités", e); }
    }

    /// <summary>Analyse des écrans (EDID, étalonnage HDR de Windows) en arrière-plan, affichée sous les profils.</summary>
    private async void RefreshFidelity()
    {
        int run = ++_fidelityRun;
        try
        {
            var plans = await Task.Run(App.Picture.AnalyzeFidelity);
            if (run != _fidelityRun || Opt.Active != PictureService.Faithful) return;
            ShowFidelity(plans);
            _loading = true;
            _hdrCombo.SelectedIndex = PictureService.FaithfulHdr(plans, false);
            _loading = false;
            UpdateCards();
            if (plans.Any(p => p.Hdr == true))
            {
                var games = await Task.Run(PictureService.GamesHdr);
                if (run == _fidelityRun && Opt.Active == PictureService.Faithful) ShowGames(games);
            }
        }
        catch (Exception e) { Log.Error("Image / Auto IA", e); }
    }

    private void ShowFidelity(List<FidelityPlan> plans)
    {
        _fidelityBody.Children.Clear();
        // En ce moment : ce qu'Auto IA voit tourner, et le mode de l'écran
        var playing = App.Picture.NowPlaying();
        bool hdrNow = plans.Any(p => p.Display?.Active == true);
        var nowRow = CheckRow(new("", playing.Count == 0 ? "En ce moment : bureau" : "En ce moment : " + string.Join(", ", playing.Select(p => $"{p.Name} ({(p.App ? "appli" : "jeu")} {(p.Hdr ? "HDR" : "SDR")})")), 0,
            $"écran en {(hdrNow ? "HDR" : "SDR")}. Auto IA surveille les jeux et applis qui démarrent et se ferment, d'où qu'ils soient lancés."));
        nowRow.Margin = new Thickness(0, 0, 0, 10);
        _fidelityBody.Children.Add(nowRow);
        foreach (var plan in plans)
        {
            // Écran et choix
            var name = new TextBlock { Text = plan.Screen, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            string mode = plan.Hdr == true ? "SDR · HDR EN JEU" : plan.Hdr == false ? "SDR" : plan.Sdr ? "SDR (inchangé)" : "HDR (inchangé)";
            var modeText = new TextBlock { Text = mode, FontSize = 10.5, FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White };
            var badge = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = modeText };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
            var top = Row(name, badge);
            top.Margin = new Thickness(0, _fidelityBody.Children.Count <= 1 ? 2 : 14, 0, 8);
            _fidelityBody.Children.Add(top);

            // Ce que l'écran annonce
            var facts = new WrapPanel();
            if (plan.Peak is double peak) facts.Children.Add(Fact($"crête {peak:0} nits"));
            if (plan.FullFrame is double full) facts.Children.Add(Fact($"plein écran {full:0} nits"));
            if (plan.Black is double black && plan.Peak != null) facts.Children.Add(Fact(black < 0.001 ? "noir < 0,001 nit" : $"noir {black:0.###} nit"));
            if (plan.Oled) facts.Children.Add(Fact("noirs profonds (OLED)"));
            if (plan.P3 is double p3) facts.Children.Add(Fact($"≈ {Math.Min(p3, 1) * 100:0} % du DCI-P3"));
            if (plan.Calibrated is double cal) facts.Children.Add(Fact($"étalonnage Windows « {plan.Calibration} » : {cal:0} nits"));
            if (facts.Children.Count > 0) _fidelityBody.Children.Add(facts);

            // Pourquoi
            foreach (string why in plan.Why)
            {
                var mark = Glyph("\uE73E", 9);
                mark.Margin = new Thickness(0, 3, 9, 0);
                mark.VerticalAlignment = VerticalAlignment.Top;
                mark.SetResourceReference(TextBlock.ForegroundProperty, "Good");
                var text = new TextBlock { Text = why, FontSize = 12.3, TextWrapping = TextWrapping.Wrap };
                text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                DockPanel.SetDock(mark, Dock.Left);
                _fidelityBody.Children.Add(new DockPanel { Margin = new Thickness(0, 2, 0, 3), Children = { mark, text } });
            }

            // À reporter dans les jeux (HDR)
            if (plan.Advice != null)
            {
                var title = new TextBlock { Text = "DANS L'ÉTALONNAGE HDR DE VOS JEUX", FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 3) };
                title.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
                var advice = new TextBlock { Text = plan.Advice, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
                advice.SetResourceReference(TextBlock.ForegroundProperty, "InfoText");
                var box = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(12, 8, 12, 9), Margin = new Thickness(0, 8, 0, 2),
                    Child = new StackPanel { Children = { title, advice } } };
                box.SetResourceReference(Border.BackgroundProperty, "Accent2Wash");
                box.SetResourceReference(Border.BorderBrushProperty, "Accent2Line");
                _fidelityBody.Children.Add(box);
            }

            // Chaîne d'affichage, maillon par maillon
            if (plan.Checks.Count > 0)
            {
                var chain = new TextBlock { Text = "CHAÎNE D'AFFICHAGE", FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 2) };
                chain.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
                _fidelityBody.Children.Add(chain);
                foreach (var area in plan.Checks.GroupBy(c => c.Area))
                {
                    var head = new TextBlock { Text = area.Key, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 1) };
                    head.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
                    _fidelityBody.Children.Add(head);
                    foreach (var check in area) _fidelityBody.Children.Add(CheckRow(check));
                }
            }
        }
        if (plans.Count == 0) _fidelityBody.Children.Add(Dim("Aucun écran actif détecté.", 12));
        _fidelityGames = new StackPanel();
        _fidelityBody.Children.Add(_fidelityGames);
        var limits = Dim("AstraHub ne mesure pas la lumière de l'écran (il faudrait une sonde colorimétrique) : il remet chaque maillon sur la référence d'après ce que l'écran annonce, votre étalonnage HDR de Windows "
            + "et les réglages lus dans le moniteur. Il ne règle pas les menus des jeux à votre place. Lancé depuis AstraHub, un jeu HDR trouve l'écran déjà en HDR ; lancé ailleurs (Steam, Epic…), le HDR arrive une à deux secondes après son démarrage : si un jeu ne le voit pas, relancez-le. Le mode ne change pas quand vous passez d'un jeu au bureau avec Alt+Tab (le jeu perdrait son HDR) : seulement à son ouverture et à sa fermeture. Tout est annulé en choisissant un autre profil.", 11);
        limits.Margin = new Thickness(0, 10, 0, 0);
        _fidelityBody.Children.Add(limits);
    }

    /// <summary>Un maillon : ✓ bon, ✓ réglé par Fidèle, ! à faire soi-même, i information.</summary>
    private static DockPanel CheckRow(FidelityCheck c)
    {
        var mark = Glyph(c.State switch { 2 => "\uE7BA", 3 => "\uE946", _ => "\uE73E" }, 10);
        mark.Margin = new Thickness(0, 2, 9, 0);
        mark.VerticalAlignment = VerticalAlignment.Top;
        mark.SetResourceReference(TextBlock.ForegroundProperty, c.State switch { 0 => "Good", 1 => "Accent", 2 => "Warn", _ => "TextDim" });
        var title = new Run(c.Title) { FontWeight = FontWeights.SemiBold };
        var text = new TextBlock { FontSize = 12.2, TextWrapping = TextWrapping.Wrap };
        text.Inlines.Add(title);
        if (c.State == 1) text.Inlines.Add(new Run("  · réglé par Auto IA") { FontSize = 11, FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new Run(" — " + c.Detail));
        text.SetResourceReference(TextBlock.ForegroundProperty, c.State == 2 ? "WarnText" : "Text");
        if (c.State == 1) ((Run)text.Inlines.ElementAt(1)).SetResourceReference(TextElement.ForegroundProperty, "Accent");
        DockPanel.SetDock(mark, Dock.Left);
        return new DockPanel { Margin = new Thickness(0, 2, 0, 2), Children = { mark, text } };
    }

    /// <summary>Jeux PC de la bibliothèque : ceux qui passeront en HDR à leur démarrage.</summary>
    private void ShowGames(List<(Game Game, bool? Hdr, bool Chosen)> games)
    {
        _fidelityGames.Children.Clear();
        var title = new TextBlock { Text = "JEUX", FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 3) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        _fidelityGames.Children.Add(title);
        string Names(IEnumerable<(Game Game, bool? Hdr, bool Chosen)> list) =>
            string.Join(", ", list.Select(g => g.Game.Name + (g.Chosen ? " (votre choix)" : "")).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
        var hdr = games.Where(g => g.Hdr == true).ToList();
        var sdr = games.Where(g => g.Hdr == false).ToList();
        var unknown = games.Where(g => g.Hdr == null).ToList();
        _fidelityGames.Children.Add(CheckRow(new("Jeux", hdr.Count > 0 ? $"En HDR : {Names(hdr)}" : "Aucun jeu HDR reconnu", hdr.Count > 0 ? 0 : 3,
            "HDR activé dès leur démarrage (AstraHub, Steam ou ailleurs), SDR exact rétabli à leur fermeture.")));
        if (sdr.Count > 0)
            _fidelityGames.Children.Add(CheckRow(new("Jeux", $"En SDR : {Names(sdr)}", 3, "HDR coupé dans leurs propres réglages : ils restent en SDR.")));
        if (unknown.Count > 0)
            _fidelityGames.Children.Add(CheckRow(new("Jeux", Fmt.Agree(unknown.Count, $"{unknown.Count} jeu(x) en SDR par défaut"), 3,
                (unknown.Count > 1 ? "leurs" : "ses") + " réglages ne parlent pas de HDR. Pour un jeu HDR, basculez le HDR pendant la partie (Win + Alt + B) : AstraHub retient ce choix pour ce jeu.")));
        var apps = PictureService.AppsHdr();
        _fidelityGames.Children.Add(CheckRow(new("Applis", apps.Count(a => a.Hdr) > 0 ? $"Applis en HDR (votre choix) : {string.Join(", ", apps.Where(a => a.Hdr).Select(a => a.Name))}" : "Applis en SDR exact", 3,
            "leur rendu prévu. Pour une appli vidéo ou photo HDR (Netflix, lecteur…), basculez le HDR une fois avec Win + Alt + B pendant qu'elle est au premier plan : Auto IA s'en souviendra à chaque ouverture.")));
        if (games.Any(g => g.Chosen) || apps.Count > 0)
        {
            var forget = new Button { Content = "Oublier mes choix HDR", Style = Res<Style>("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(19, 6, 0, 0) };
            forget.Click += (_, _) => { App.Picture.ForgetHdrGames(); App.SaveSettings(); RefreshFidelity(); };
            _fidelityGames.Children.Add(forget);
        }
    }

    private static Border Fact(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 11.2 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 0, 6, 6), Child = t };
        b.SetResourceReference(Border.BackgroundProperty, "Raise2");
        return b;
    }

    private void AddCap(bool ok, string title, string detail)
    {
        var mark = Glyph(ok ? "\uE73E" : "\uE711", 9);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Good" : "TextDim");
        var icon = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top, Child = mark };
        if (ok && Res<Brush>("Good") is SolidColorBrush good) icon.Background = new SolidColorBrush(Color.FromArgb(0x2E, good.Color.R, good.Color.G, good.Color.B));
        else icon.SetResourceReference(Border.BackgroundProperty, "Raise2");
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontSize = 12.8, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(Dim(detail, 11));
        DockPanel.SetDock(icon, Dock.Left);
        var row = new Border { BorderThickness = new Thickness(0, _caps.Children.Count == 0 ? 0 : 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), Child = new DockPanel { Children = { icon, text } } };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _caps.Children.Add(row);
    }

    // ───────────── Indicateur HDR ─────────────
    private static readonly Color[] Rainbow = new[] { "#FF5F6D", "#FFC371", "#5EEAD4", "#60A5FA", "#C084FC", "#FF5F6D" }
        .Select(c => (Color)ColorConverter.ConvertFromString(c)).ToArray();

    private async Task RefreshHdr()
    {
        try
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
        catch (Exception e) { Log.Error("Image / HDR", e); }
    }

    /// <summary>Pastille : arc-en-ciel lumineux (actif), discrète (inactif ou écran non HDR).</summary>
    private void ShowHdr(bool active, bool supported, string detail)
    {
        _hdrPill.Visibility = Visibility.Visible;
        _hdrText.Text = active ? "HDR ACTIF" : supported ? "HDR INACTIF" : "ÉCRAN SDR";
        _hdrPill.ToolTip = active ? detail : supported ? "Win + Alt + B pour l'activer" : null;
        if (active)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1), RelativeTransform = new RotateTransform(0, 0.5, 0.5) };
            for (int i = 0; i < Rainbow.Length; i++) brush.GradientStops.Add(new GradientStop(Rainbow[i], i / (double)(Rainbow.Length - 1)));
            _hdrPill.Background = brush;
            _hdrDot.Fill = new SolidColorBrush(Rainbow[2]);
            _hdrText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            _hdrPill.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Rainbow[3], BlurRadius = 14, ShadowDepth = 0, Opacity = 0.5 };
        }
        else
        {
            _hdrPill.SetResourceReference(Border.BackgroundProperty, "Stroke");
            _hdrDot.SetResourceReference(Shape.FillProperty, "TextDim");
            _hdrText.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            _hdrPill.Effect = null;
        }
        _hdrAnimated = false;
    }

    /// <summary>Rotation lente des couleurs du liseré, arrêtée quand AstraHub n'est pas au premier plan.</summary>
    private void AnimateHdr(bool on)
    {
        if (on == _hdrAnimated || _hdrPill.Background is not LinearGradientBrush { RelativeTransform: RotateTransform turn }) return;
        _hdrAnimated = on;
        if (!on) { turn.BeginAnimation(RotateTransform.AngleProperty, null); return; }
        var spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(6)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
        System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(spin, 30);
        turn.BeginAnimation(RotateTransform.AngleProperty, spin);
    }

    // ───────────── Actions ─────────────
    private async Task ApplyProfile(string id)
    {
        _cardsGrid.IsEnabled = false;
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
            _cardsGrid.IsEnabled = true;
            LoadActive();
            RefreshCaps();
        }
    }

    /// <summary>Un curseur a bougé : le profil actif devient personnalisé et l'image suit immédiatement.</summary>
    private void OnEdited()
    {
        Opt.Custom[PictureService.Profile(Opt.Active).Id] = _values.Clone();
        App.Picture.Preview(_values);
        UpdateCards();
        _preview.Stop(); _preview.Start();
        _save.Stop(); _save.Start();
    }

    private async Task HdrChanged()
    {
        if (_loading || _hdrCombo.SelectedIndex < 0) return;
        _values.Hdr = _hdrCombo.SelectedIndex;
        Opt.Custom[PictureService.Profile(Opt.Active).Id] = _values.Clone();
        await ApplyProfile(Opt.Active);
    }

    private async void Reset()
    {
        App.Picture.ResetProfile(Opt.Active);
        await ApplyProfile(Opt.Active);
        RenderThumb(Opt.Active);
    }
}
