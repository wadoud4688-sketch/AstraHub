using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>Bon, moyen ou mauvais : couleur d'un résultat de partie (vert, orange, rouge).</summary>
public static class PerfGrade
{
    public enum Level { Good, Mid, Bad }

    /// <summary>Images par seconde : vert dès 100, orange de 60 à 99, rouge sous 60.</summary>
    public static (Level, string) Fps(double v) => v >= 100 ? (Level.Good, "Fluide") : v >= 60 ? (Level.Mid, "Correct") : (Level.Bad, "Saccadé");
    /// <summary>1 % low comparé à la moyenne : vert dès 70 %, orange de 50 à 69 %, rouge sous 50 %.</summary>
    public static (Level, string) Low(double low, double fps)
    {
        double r = fps > 0 ? low / fps : 0;
        return r >= 0.7 ? (Level.Good, "Stable") : r >= 0.5 ? (Level.Mid, "Quelques à-coups") : (Level.Bad, "À-coups");
    }
    /// <summary>Latence d'affichage : vert sous 25 ms, orange jusqu'à 50 ms, rouge au-delà.</summary>
    public static (Level, string) Latency(double ms) => ms < 25 ? (Level.Good, "Très réactif") : ms <= 50 ? (Level.Mid, "Correct") : (Level.Bad, "Lent");

    public static string Key(Level l) => l switch { Level.Good => "Good", Level.Mid => "Warn", _ => "Bad" };

    public const string FpsHelp = "Vert : 100 et plus · Orange : 60 à 99 · Rouge : moins de 60";
    public const string LowHelp = "Images les plus lentes comparées à la moyenne. Vert : 70 % et plus (stable) · Orange : 50 à 69 % · Rouge : moins de 50 % (à-coups)";
    public const string LatencyHelp = "Vert : moins de 25 ms · Orange : 25 à 50 ms · Rouge : plus de 50 ms";
}

/// <summary>
/// Page d'un jeu, ouverte depuis la bibliothèque ou l'accueil : grande image du jeu (cache local de Steam, sinon sa
/// pochette), bouton Jouer, profil de lancement (jeux PC seulement), mesures de la dernière partie en couleur, effet du
/// Super Boost mesuré sur ce jeu, sauvegardes et réglages. Tout vient du journal et de la bibliothèque : aucune valeur inventée.
/// </summary>
public sealed class GameView : UserControl
{
    private readonly Game _game;
    private readonly Action _back;
    private BackdropArt? _art;
    private HubView? _hub;
    private readonly ScrollViewer _scroll;
    private readonly ContentControl _achievements = new() { Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed, Focusable = false };
    private readonly Image _logo = new() { MaxWidth = 440, MaxHeight = 180, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Stretch = Stretch.Uniform };
    private readonly TextBlock _title = new() { FontSize = 52, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 10), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    private readonly TextBlock _meta = new() { FontSize = 14, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _play;
    private readonly TextBlock _playText = new() { Text = "Jouer", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Controls.Primitives.UniformGrid _stats = new() { Rows = 1, Columns = 4, Margin = new Thickness(0, 28, -14, 14) };
    private readonly StoryBar _storyBar = new() { Always = true, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _storyText = new() { FontSize = 25, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock _storyNow = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, _storySource = Dim("", 12.5);
    private readonly Border _story;
    private readonly ContentControl _crash = new() { Margin = new Thickness(0, 0, 0, 16), Visibility = Visibility.Collapsed, Focusable = false };
    /// <summary>Le Labo et l'Enquêteur de saccades (jeux PC seulement).</summary>
    private readonly Grid _labo = new() { Margin = new Thickness(0, 0, 0, 16), Visibility = Visibility.Collapsed };
    private int _laboRound;
    private readonly StackPanel _boostBody = new();
    private readonly StackPanel _savesBody = new();
    private readonly StackPanel _settingsBody = new();
    private readonly StackPanel _profiles = new() { Orientation = Orientation.Horizontal };

    public Game Game => _game;

    public GameView(Game game, Action back)
    {
        _game = game;
        _back = back;
        Focusable = false;
        Resources.MergedDictionaries.Add(ThemeService.Night());
        Backdrop.Still(_logo);
        Margin = new Thickness(0, 0, -18, 0);   // la barre de défilement va dans la marge : les cartes gardent toute la largeur
        SetResourceReference(ForegroundProperty, "Text");

        // ── En-tête : retour ──
        var backButton = new Button { Template = GlassTemplate(), Cursor = System.Windows.Input.Cursors.Hand, FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), Padding = new Thickness(17, 0, 18, 0), Height = 34, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
        System.Windows.Automation.AutomationProperties.SetName(backButton, "Bibliothèque");
        backButton.Content = Row(Glyph("", 12), new TextBlock { Text = "Bibliothèque", Margin = new Thickness(8, 0, 0, 0) });
        backButton.Foreground = Brushes.White;
        backButton.Click += (_, _) => _back();

        // ── Grande image ──
        _play = new Button { Style = Res<Style>("PrimaryButton"), Padding = new Thickness(26, 0, 26, 0), Height = 46, Tag = 13 };
        _play.Content = Row(Glyph("", 15), _playText.Tweak(t => t.Margin = new Thickness(10, 0, 0, 0)));
        _play.Click += async (_, _) => await App.Launcher.LaunchAsync(_game);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(_play);
        if (_game.HasProfiles) { BuildProfiles(); actions.Children.Add(Glass(_profiles, new Thickness(12, 0, 0, 0))); }
        actions.Children.Add(GlassButton("", "Réglages du jeu", OpenSettings));
        actions.Children.Add(GlassButton("", "Ouvrir le dossier du jeu", OpenFolder));
        actions.Children.Add(GlassButton("", "Mods du jeu", () => App.Shell?.Navigate("mods", _game)));
        if (_game.HasNews) actions.Children.Add(GlassButton("", "Actualités du jeu (Steam)", () => NewsWindow.Show(_game)));
        actions.Children.Add(GlassButton("", _game.Hidden ? "Réafficher dans la bibliothèque" : "Masquer de la bibliothèque", ToggleHidden));

        var heroText = new StackPanel { Margin = new Thickness(0, 28, 0, 0) };
        _title.VerticalAlignment = VerticalAlignment.Bottom;
        heroText.Children.Add(new Grid { MinHeight = 180, Margin = new Thickness(0, 0, 0, 14), Children = { _logo, _title } });
        _meta.Margin = new Thickness(0, 0, 0, 18);
        heroText.Children.Add(_meta);
        heroText.Children.Add(actions);
        _title.Text = _game.Name;
        _logo.Visibility = Visibility.Collapsed;

        // ── Cartes du bas ──
        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lower.Children.Add(Card("Super Boost : avant / après", _boostBody, 0, new Thickness(0, 0, 12, 0)));
        lower.Children.Add(Card("Sauvegardes", _savesBody, 1, new Thickness(0, 0, 12, 0)));
        lower.Children.Add(Card("Réglages du jeu", _settingsBody, 2, new Thickness(0)));

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 10) };
        var decor = new Button { Template = GlassTemplate(), Cursor = System.Windows.Input.Cursors.Hand, FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), Padding = new Thickness(17, 0, 18, 0), Height = 34, FontSize = 12.5, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, Content = new TextBlock { Text = "Personnaliser le décor" } };
        System.Windows.Automation.AutomationProperties.SetName(decor, "Personnaliser le décor");
        decor.Click += (_, _) => ChoosePanorama();
        var decorBox = Glass(decor, new Thickness(0)).Tweak(b => { b.Padding = new Thickness(0); b.CornerRadius = new CornerRadius(13); });
        DockPanel.SetDock(decorBox, Dock.Right);
        var backBox = Glass(backButton, new Thickness(0)).Tweak(b => { b.Padding = new Thickness(0); b.CornerRadius = new CornerRadius(13); b.HorizontalAlignment = HorizontalAlignment.Left; });
        page.Children.Add(new DockPanel { Children = { decorBox, backBox } });
        page.Children.Add(heroText);
        page.Children.Add(_stats);
        page.Children.Add(_story = StoryCard());
        page.Children.Add(_crash);
        page.Children.Add(_achievements);
        page.Children.Add(_labo);
        page.Children.Add(lower);
        Content = _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = page };
        _scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) App.Shell?.Backdrop.Scroll(this, e.VerticalOffset); };
        IsVisibleChanged += (_, _) => ShowBackdrop();
        Loaded += (_, _) => ShowBackdrop();
        Unloaded += (_, _) => { _hub?.Uncover(this); App.Shell?.Backdrop.Leave(this); };

        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(Refresh));
        this.Bind<Action<string>>(h => Labo.Changed += h, h => Labo.Changed -= h, id => { if (id == _game.Id) Dispatcher.BeginInvoke(Refresh); });
        // Une fiche est recréée à chaque ouverture. Le jeu reste dans la bibliothèque.
        this.Bind<System.ComponentModel.PropertyChangedEventHandler>(
            h => _game.PropertyChanged += h, h => _game.PropertyChanged -= h,
            (_, e) =>
            {
                if (e.PropertyName == nameof(Game.IsRunning)) Dispatcher.BeginInvoke(ShowRunning);
                if (e.PropertyName == nameof(Game.Story)) Dispatcher.BeginInvoke(ShowStory);
            });
        Loaded += (_, _) => ShowRunning();
        Refresh();
        LoadArtAsync();
    }

    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    private static TextBlock Glyph(string g, double size) => new() { Text = g, FontFamily = Res<FontFamily>("IconFont"), FontSize = size, VerticalAlignment = VerticalAlignment.Center };

    private static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    internal static void ClipRounded(FrameworkElement e, double r) =>
        e.Clip = new RectangleGeometry(new Rect(0, 0, e.ActualWidth, e.ActualHeight), r, r);

    /// <summary>Fond « verre » sur l'image du jeu (lisible quelle que soit l'image).</summary>
    internal static Border Glass(UIElement child, Thickness margin) => new()
    {
        Child = child, Margin = margin, Padding = new Thickness(3), CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Center,
        Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
    };

    internal static Border GlassButton(string glyph, string tip, Action click)
    {
        var b = new Button { Content = Glyph(glyph, 15).Tweak(t => t.Foreground = Brushes.White), ToolTip = tip, Cursor = System.Windows.Input.Cursors.Hand, Padding = new Thickness(10), FocusVisualStyle = null };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Template = GlassTemplate();
        b.Click += (_, _) => click();
        return Glass(b, new Thickness(8, 0, 0, 0)).Tweak(g => g.Padding = new Thickness(0));
    }

    /// <summary>Bouton « verre » avec une icône et un texte.</summary>
    internal static Border GlassAction(string glyph, string text, string tip, Action click)
    {
        var b = new Button { Template = GlassTemplate(), Cursor = System.Windows.Input.Cursors.Hand, Height = 44, Padding = new Thickness(18, 0, 18, 0), FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), Foreground = Brushes.White, ToolTip = tip,
            Content = Row(Glyph(glyph, 13).Tweak(g => g.Margin = new Thickness(0, 0, 9, 0)), new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }) };
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return Glass(b, new Thickness(0)).Tweak(g => { g.Padding = new Thickness(0); g.CornerRadius = new CornerRadius(13); });
    }

    internal static ControlTemplate GlassTemplate(HorizontalAlignment align = HorizontalAlignment.Center)
    {
        var t = new ControlTemplate(typeof(Button));
        var root = new FrameworkElementFactory(typeof(Border), "B");
        root.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        root.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        root.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, align);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        root.AppendChild(cp);
        t.VisualTree = root;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), "B"));
        t.Triggers.Add(hover);
        return t;
    }

    private Border Card(string title, UIElement body, int column, Thickness margin)
    {
        var stack = new StackPanel();
        stack.Children.Add(Label(title).Tweak(l => l.Margin = new Thickness(0, 0, 0, 10)));
        stack.Children.Add(body);
        var card = new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 14, 16, 16), Margin = margin, Child = stack };
        Grid.SetColumn(card, column);
        return card;
    }

    private static TextBlock Label(string text) => new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, }
        .Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"));

    private static TextBlock Dim(string text, double size = 11.5) => new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }
        .Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"));

    // ───────────── Image du jeu (hors du fil d'interface) ─────────────
    private int _artVersion;

    private async void ChoosePanorama()
    {
        string path = "";
        int choice = _game.Panorama.Length == 0 ? 1 : Dialogs.Choose("Décor de la fiche",
            "La jaquette et les fichiers du jeu restent inchangés.", "Revenir au décor automatique", "Choisir une image");
        if (choice == 1)
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Choisir un panorama • image horizontale",
                Filter = "Images JPEG et PNG|*.jpg;*.jpeg;*.png" };
            if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
            path = picker.FileName;
            if (await Task.Run(() => PanoramaImage(path)) == null)
            {
                App.Toast("Choisissez une image horizontale JPEG ou PNG locale et lisible.", true);
                return;
            }
        }
        else if (choice != 0) return;
        _game.Panorama = path;
        App.Library.Save();
        LoadArtAsync();
    }

    internal static BitmapSource? PanoramaImage(string? file)
    {
        if (string.IsNullOrEmpty(file) || !Path.IsPathFullyQualified(file) || file.StartsWith(@"\\") ||
            !File.Exists(file) || Path.GetExtension(file).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) return null;
        try
        {
            using var stream = File.OpenRead(file);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            if (frame.PixelWidth <= frame.PixelHeight) return null;
            return Load(file, Math.Min(frame.PixelWidth, 1600));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        { return null; }
    }

    private async void LoadArtAsync()
    {
        int version = ++_artVersion;
        var art = await Backdrop.LoadAsync(_game);
        if (version != _artVersion) return;
        _art = art;
        ShowBackdrop();
        if (art.Logo != null) { _logo.Source = art.Logo; _logo.Effect = art.LogoEffect(); _logo.Visibility = Visibility.Visible; _title.Visibility = Visibility.Collapsed; }
    }

    /// <summary>L'image du jeu occupe le fond de la fenêtre tant que sa fiche est affichée.</summary>
    private void ShowBackdrop()
    {
        // La fiche occupe toute la page : elle a son propre bouton de retour, le sélecteur de la famille se cache.
        if (IsVisible) { _hub = HubView.Of(this); _hub?.Cover(this); }
        else _hub?.Uncover(this);
        if (App.Shell?.Backdrop is not { } backdrop) return;
        if (!IsVisible) { backdrop.Leave(this); return; }
        if (_art == null) return;
        backdrop.Show(this, _art, BackdropShade.Game);
        backdrop.Scroll(this, _scroll.VerticalOffset);
    }

    /// <summary>Grande image et logo du jeu depuis le cache local de Steam (sinon la pochette, à flouter). À appeler hors du fil d'interface.</summary>
    internal static (BitmapSource? Hero, BitmapSource? Logo, bool Blurred) LoadArt(bool isSteam, string steam, string appId, string cover, string? panorama = null)
    {
        BitmapSource? h = PanoramaImage(panorama), l = null; bool blur = false;
        string? heroFile = h == null && isSteam ? SteamScanner.FindLocalArt(steam, appId, "library_hero") : null;
        if (heroFile != null) h = Backdrop.Unframe(Load(heroFile, 1600));
        if (h == null && cover.Length > 0 && File.Exists(cover)) { h = Load(cover, 600); blur = true; }   // sans image large : la pochette, floutée
        string? logoFile = isSteam ? SteamScanner.FindLocalArt(steam, appId, "logo") : null;
        if (logoFile != null) l = Load(logoFile, 760);
        return (h, l, blur);
    }

    internal static BitmapSource? Load(string file, int width)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            b.UriSource = new Uri(file);
            b.DecodePixelWidth = width;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    // ───────────── Profil de lancement ─────────────
    private void BuildProfiles()
    {
        _profiles.Children.Clear();
        foreach (var p in GameProfiles.All)
        {
            var chip = new RadioButton
            {
                GroupName = "Profile_" + _game.Id, Content = GameProfiles.Name(p), IsChecked = _game.Settings.Profile == p, Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = GameProfiles.Hint(p), FocusVisualStyle = null, Template = ProfileTemplate(),
                FontWeight = FontWeights.SemiBold, FontSize = 12.5,
            };
            chip.Checked += (_, _) =>
            {
                if (_game.Settings.Profile == p) return;
                GameProfiles.Select(_game, p);
                App.Toast(p == LaunchProfile.None ? $"{_game.Name} : vos réglages." : $"{_game.Name} : profil {GameProfiles.Name(p)} au prochain lancement.");
            };
            _profiles.Children.Add(chip);
        }
    }

    private static ControlTemplate ProfileTemplate()
    {
        var t = new ControlTemplate(typeof(RadioButton));
        var root = new FrameworkElementFactory(typeof(Border), "B");
        root.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        root.SetValue(Border.PaddingProperty, new Thickness(12, 7, 12, 7));
        root.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        // Couleur du texte posée dans le modèle (pas sur la puce) : sinon le déclencheur « choisi » ne peut pas la changer.
        root.SetValue(TextElement.ForegroundProperty, new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)));
        var text = new FrameworkElementFactory(typeof(ContentPresenter));
        root.AppendChild(text);
        t.VisualTree = root;
        var on = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        on.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0xEB, 0xFF, 0xFF, 0xFF)), "B"));
        on.Setters.Add(new Setter(TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x11, 0x12, 0x18)), "B"));
        t.Triggers.Add(on);
        var hover = new MultiTrigger();
        hover.Conditions.Add(new Condition(UIElement.IsMouseOverProperty, true));
        hover.Conditions.Add(new Condition(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, false));
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), "B"));
        t.Triggers.Add(hover);
        return t;
    }

    private void ToggleHidden()
    {
        _game.Hidden = !_game.Hidden;
        App.Library.Save();
        App.Toast(_game.Hidden ? $"{_game.Name} masqué (visible dans le filtre « Masqués »)." : $"{_game.Name} réaffiché.");
        _back();
    }

    // ───────────── Données ─────────────
    private string Key => "pc:" + _game.Id;

    internal bool ShowsRunning => !_play.IsEnabled;

    private void ShowRunning()
    {
        _playText.Text = _game.IsRunning ? "En cours" : "Jouer";
        _play.IsEnabled = !_game.IsRunning;
    }

    /// <summary>Histoire du jeu : pourcentage fini, et le nom du chapitre ou de la mission en cours. Cachée quand rien de sûr ne la donne.</summary>
    private Border StoryCard()
    {
        var left = new StackPanel { Margin = new Thickness(0, 0, 34, 0), VerticalAlignment = VerticalAlignment.Center, Children = { Label("Histoire"), _storyText } };
        DockPanel.SetDock(_storySource, Dock.Right);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 0),
            Children = { _storyBar, new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { _storySource, _storyNow } } } };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() }, Children = { left, right } };
        Grid.SetColumn(right, 1);
        var card = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(18, 15, 22, 15), Margin = new Thickness(0, 0, 0, 14), Child = grid, Visibility = Visibility.Collapsed };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return card;
    }

    private void ShowStory()
    {
        // Les succès ont déjà leur propre panneau sur la fiche.
        var story = _game.Story is { Trophies: false } s ? s : null;
        _story.Visibility = story == null ? Visibility.Collapsed : Visibility.Visible;
        if (story == null) return;
        _storyBar.Story = story;
        _storyText.Text = story.Text;
        _storyNow.Text = story.Now;
        _storySource.Text = story.Detail + (story.FromSaves ? "  ·  lu dans vos sauvegardes" : "  ·  lu dans vos succès Steam");
    }

    private void Refresh()
    {
        ShowRunning();
        ShowStory();
        StoryReader.Refresh();
        var sessions = App.Play.Sessions.Where(s => s.Key == Key).OrderBy(s => s.Start).ToList();
        double total = sessions.Sum(s => s.Minutes);
        var last = sessions.LastOrDefault();
        DateTime? lastDate = last?.Start ?? (_game.LastPlayed > DateTime.MinValue.AddYears(1) ? _game.LastPlayed : null);
        _meta.Text = _game.StoreName + "  ·  " + (sessions.Count > 0 ? $"{Duration(total)} au total" : "Pas encore de partie dans le journal")
                     + (lastDate is DateTime d ? $"  ·  Dernière partie le {d:d MMMM}" : "");

        // Mesures de la dernière partie mesurée.
        var perf = sessions.LastOrDefault(s => s.Perf is { Fps: > 0 })?.Perf;
        _stats.Children.Clear();
        var withWh = sessions.LastOrDefault(s => s.Wh > 0);
        string played = sessions.Count switch { 0 => "pas encore joué", 1 => "1 partie", int n => $"{n} parties" };
        _stats.Children.Add(BigStat("Temps de jeu", sessions.Count > 0 ? Duration(total) : "—", played + (withWh != null ? $"  ·  {withWh.Wh:0} Wh la dernière fois" : ""), null, "Temps noté dans le journal d'AstraHub, et énergie de la dernière partie mesurée"));
        if (perf != null)
        {
            _stats.Children.Add(BigStat("Images / s", $"{perf.Fps:0}", "moyenne", PerfGrade.Fps(perf.Fps), PerfGrade.FpsHelp));
            _stats.Children.Add(BigStat("1 % low", $"{perf.Low1:0}", $"{Math.Round(perf.Low1 / perf.Fps * 100):0} % de la moyenne", PerfGrade.Low(perf.Low1, perf.Fps), PerfGrade.LowHelp));
            _stats.Children.Add(perf.LatencyMs > 0
                ? BigStat("Latence", $"{perf.LatencyMs:0} ms", "affichage", PerfGrade.Latency(perf.LatencyMs), PerfGrade.LatencyHelp)
                : BigStat("Latence", "—", "non mesurable dans ce mode d'affichage", null, null));
        }
        else
        {
            string why = App.Settings.Stats.Enabled ? "mesuré à la prochaine partie" : "mesures désactivées";
            _stats.Children.Add(BigStat("Images / s", "—", why, null, null));
            _stats.Children.Add(BigStat("1 % low", "—", why, null, null));
            _stats.Children.Add(BigStat("Latence", "—", why, null, null));
        }

        // Dernière partie terminée par un plantage : cause probable et conseil.
        if (last?.Crash is { } crash)
        {
            int recent = sessions.TakeLast(10).Count(s => s.Crash != null);
            var head = new TextBlock { FontSize = 12, Margin = new Thickness(2, 0, 0, 6), TextWrapping = TextWrapping.Wrap,
                Text = $"Dernière partie fermée par un plantage, le {crash.When:d MMMM à HH:mm}" + (recent > 1 ? $" · {recent} plantages sur les 10 dernières parties" : "") };
            head.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            _crash.Content = new StackPanel { Children = { head, PerfReportCard.CrashBox(crash) } };
            _crash.Visibility = Visibility.Visible;
        }
        else _crash.Visibility = Visibility.Collapsed;

        ShowBoost(sessions);
        ShowSettings();
        ShowSavesAsync();
        ShowLaboAsync(sessions);
        ShowAchievementsAsync(sessions);
    }

    private int _achievementsRound;
    private List<SteamAchievement>? _achievementsShown;
    private int _achievementsSessions;

    /// <summary>Succès Steam gardés sur ce PC. Rien ne s'affiche si Steam n'a pas la liste de ce jeu.</summary>
    private async void ShowAchievementsAsync(List<PlaySession> sessions)
    {
        if (_game.Source != GameSource.Steam || _game.SteamAppId.Length == 0) return;
        int round = ++_achievementsRound;
        string appId = _game.SteamAppId, configured = App.Settings.SteamPath;
        List<SteamAchievement> list;
        try { list = await Task.Run(() => SteamAchievements.Read(SteamScanner.FindSteamPath(configured) ?? "", appId)); }
        catch (Exception e) { Log.Error("Succès de " + _game.Name, e); return; }
        if (round != _achievementsRound || (ReferenceEquals(list, _achievementsShown) && _achievementsSessions == sessions.Count)) return;
        _achievementsShown = list;
        _achievementsSessions = sessions.Count;
        _achievements.Content = list.Count > 0 ? new AchievementsPanel(appId, list, sessions) : null;
        _achievements.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Le Labo (objectif, essai, ce qu'il surveille) et l'Enquêteur de saccades. Fichiers du jeu lus hors du fil d'interface.</summary>
    private async void ShowLaboAsync(List<PlaySession> sessions)
    {
        if (!_game.HasProfiles) { _labo.Visibility = Visibility.Collapsed; return; }
        int round = ++_laboRound;
        LaboData data;
        try { data = await Task.Run(() => LaboData.Read(_game, sessions)); }
        catch (Exception e) { Log.Error("Labo de " + _game.Name, e); return; }
        if (round != _laboRound) return;
        _labo.Children.Clear();
        _labo.Children.Add(LaboPanel.Card(data));
        _labo.Visibility = Visibility.Visible;
    }

    internal static string Duration(double minutes) => minutes < 60 ? $"{Math.Max(1, Math.Round(minutes)):0} min" : $"{Math.Floor(minutes / 60):0} h {Math.Round(minutes % 60):00}";

    /// <summary>Carte de mesure posée sur l'image du jeu : filet de couleur en haut quand le résultat se juge, et le mot qui va avec.</summary>
    internal static FrameworkElement BigStat(string label, string value, string detail, (PerfGrade.Level Level, string Text)? grade, string? help)
    {
        var number = new TextBlock { Text = value, FontSize = 25, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 3, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis };
        var note = Dim(grade is { } g ? $"{detail}  ·  {g.Text.ToLowerInvariant()}" : detail, 12).Tweak(t => { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; });
        var card = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(18, 17, 18, 15), Child = new StackPanel { Children = { Label(label), number, note } } };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        var box = new Grid { Margin = new Thickness(0, 0, 14, 0), ToolTip = help, Children = { card } };
        if (grade is not { } mark) return box;
        number.SetResourceReference(TextBlock.ForegroundProperty, PerfGrade.Key(mark.Level));
        var line = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(0, 3, 0, 0), IsHitTestVisible = false };
        line.SetResourceReference(Border.BorderBrushProperty, PerfGrade.Key(mark.Level));
        box.Children.Add(line);
        return box;
    }

    /// <summary>Carte de mesure ; colorée (bon, moyen, mauvais) quand le résultat se juge.</summary>
    internal static Border Stat(string label, string value, string detail, (PerfGrade.Level Level, string Text)? grade, string? help)
    {
        var stack = new StackPanel();
        stack.Children.Add(Label(label));
        var v = new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        stack.Children.Add(v);
        var grid = new Grid();
        if (grade is { } g)
        {
            string key = PerfGrade.Key(g.Level);
            v.SetResourceReference(TextBlock.ForegroundProperty, key);
            var dot = new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key);
            var text = new TextBlock { Text = g.Text, FontSize = 10.5, FontWeight = FontWeights.Bold };
            text.SetResourceReference(TextBlock.ForegroundProperty, key);
            var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 9, 3), Margin = new Thickness(0, 7, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = Row(dot, text) };
            var wash = ((SolidColorBrush)Res<Brush>(key)).Color;
            pill.Background = new SolidColorBrush(Color.FromArgb(0x26, wash.R, wash.G, wash.B));
            stack.Children.Add(pill);
            var bar = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Top };
            bar.SetResourceReference(Border.BackgroundProperty, key);
            grid.Children.Add(bar);
        }
        stack.Children.Add(Dim(detail).Tweak(t => t.Margin = new Thickness(0, 5, 0, 0)));
        grid.Children.Add(new Border { Padding = new Thickness(16, 14, 16, 14), Child = stack });
        var card = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0), Child = grid, ToolTip = help, ClipToBounds = true };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        card.Loaded += (_, _) => ClipRounded(card, 16);
        card.SizeChanged += (_, _) => ClipRounded(card, 16);
        return card;
    }

    /// <summary>Super Boost sur ce jeu : moyenne des parties mesurées avec et sans, pondérée par leur durée, à réglages graphiques égaux.</summary>
    private void ShowBoost(List<PlaySession> sessions)
    {
        _boostBody.Children.Clear();
        var measured = sessions.Where(s => s.Perf is { Fps: > 0, Minutes: > 0 }).ToList();
        var (pair, why, _) = PerfEffect.Compare("", measured, p => p.Boost, "Super Boost");
        if (pair == null)
        {
            bool with = measured.Any(s => s.Perf!.Boost), without = measured.Any(s => !s.Perf!.Boost);
            _boostBody.Children.Add(Dim(measured.Count == 0
                ? "Aucune partie mesurée pour l'instant. Jouez une fois avec et une fois sans Super Boost : la différence s'affichera ici."
                : !with ? "Mesuré seulement sans Super Boost : faites une partie avec pour voir la différence."
                : !without ? "Mesuré seulement avec Super Boost : faites une partie sans pour voir la différence."
                : $"Comparaison écartée : {why}. Les parties jouées avec d'autres réglages graphiques ou une autre génération d'images ne sont pas comparées, "
                  + "l'écart viendrait du jeu et pas du Super Boost. Le test précis (page Super Boost) mesure les deux au même endroit, avec les mêmes réglages.", 12));
            return;
        }
        var off = pair.Off;
        var on = pair.On;
        double max = Math.Max(on.Fps, off.Fps) * 1.15;
        _boostBody.Children.Add(CompareRow("Sans", off.Fps / max, $"{off.Fps:0} FPS", null, muted: true));
        _boostBody.Children.Add(CompareRow("Avec", on.Fps / max, $"{on.Fps:0} FPS", PerfGrade.Key(PerfGrade.Fps(on.Fps).Item1), muted: false));
        double gain = (on.Fps - off.Fps) / off.Fps * 100;
        string gainKey = gain >= 3 ? "Good" : gain > -3 ? "Warn" : "Bad";
        _boostBody.Children.Add(CompareRow("Gain", Math.Min(1, Math.Abs(gain) / 50), $"{(gain >= 0 ? "+" : "")}{gain:0} %", gainKey, muted: false, fillKey: gainKey));
        if (off.Low1 > 0 && on.Low1 > 0)
        {
            double lowGain = (on.Low1 - off.Low1) / off.Low1 * 100;
            _boostBody.Children.Add(Dim($"1 % low : {off.Low1:0} → {on.Low1:0} ({(lowGain >= 0 ? "+" : "")}{lowGain:0} %)").Tweak(t => t.Margin = new Thickness(0, 8, 0, 0)));
        }
    }

    private static Grid CompareRow(string name, double fill, string value, string? valueKey, bool muted, string? fillKey = null)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        var n = Dim(name, 12);
        var track = new Border { Height = 9, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        track.SetResourceReference(Border.BackgroundProperty, "Raise2");
        var bar = new Border { CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left };
        if (muted) bar.SetResourceReference(Border.BackgroundProperty, "Raise5");
        else bar.SetResourceReference(Border.BackgroundProperty, fillKey ?? "AccentGradient");
        track.Child = bar;
        track.SizeChanged += (_, _) => bar.Width = Math.Max(4, track.ActualWidth * Math.Clamp(fill, 0, 1));
        var v = new TextBlock { Text = value, FontWeight = FontWeights.Bold, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Right };
        if (valueKey != null) v.SetResourceReference(TextBlock.ForegroundProperty, valueKey);
        Grid.SetColumn(track, 1);
        Grid.SetColumn(v, 2);
        g.Children.Add(n); g.Children.Add(track); g.Children.Add(v);
        return g;
    }

    private void ShowSettings()
    {
        _settingsBody.Children.Clear();
        var s = _game.Settings;
        int cores = 0;
        for (ulong m = s.AffinityMask; m != 0; m &= m - 1) cores++;
        void Line(string k, string v)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var value = new TextBlock { Text = v, FontWeight = FontWeights.SemiBold, FontSize = 12.5 };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            row.Children.Add(Dim(k, 12.5));
            _settingsBody.Children.Add(row);
        }
        Line("Priorité", s.Priority switch { GamePriority.High => "Haute", GamePriority.AboveNormal => "Au-dessus de la normale", _ => "Normale" });
        Line("Cœurs", s.AffinityMask == 0 ? "Tous" : $"{cores}");
        Line("Super Boost au lancement", s.BoostOnLaunch ? "Oui" : "Non");
        if (_game.HasProfiles) Line("Profil", GameProfiles.Name(s.Profile));
        var edit = new Button { Style = Res<Style>("GhostButton"), Content = "Modifier", Padding = new Thickness(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        edit.Click += (_, _) => OpenSettings();
        _settingsBody.Children.Add(edit);
    }

    private async void ShowSavesAsync()
    {
        var target = SaveTarget.Of(_game);
        List<SaveVersion> versions;
        try { versions = await Task.Run(() => SaveBackup.Versions(target)); }
        catch (Exception e) { Log.Error("Sauvegardes de " + _game.Name, e); versions = new(); }
        _savesBody.Children.Clear();
        var latest = versions.OrderByDescending(v => v.Created).FirstOrDefault();
        if (latest == null) _savesBody.Children.Add(Dim("Aucune copie pour l'instant. AstraHub en fait une après chaque partie quand il trouve les sauvegardes du jeu.", 12));
        else
        {
            _savesBody.Children.Add(Row(Glyph("", 14).Tweak(t => t.Margin = new Thickness(0, 0, 7, 0)), new TextBlock { Text = $"{latest.Created:d MMM, HH:mm}", FontSize = 13, FontWeight = FontWeights.SemiBold }));
            _savesBody.Children.Add(Dim(Fmt.Agree(latest.Files, $"{latest.Files} fichier(s)") + $" · {Size(latest.Bytes)} · {latest.ReasonText}").Tweak(t => t.Margin = new Thickness(0, 3, 0, 0)));
            if (versions.Count > 1) _savesBody.Children.Add(Dim($"{versions.Count} copies gardées"));
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var save = new Button { Style = Res<Style>("GhostButton"), Padding = new Thickness(11, 5, 11, 5), Content = Row(Glyph("", 12), new TextBlock { Text = "Sauvegarder", Margin = new Thickness(7, 0, 0, 0) }) };
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            var r = await Task.Run(() => SaveBackup.Backup(target, "manuel"));
            App.Toast(r.Message, r.Outcome == SaveOutcome.Failed);
            ShowSavesAsync();
        };
        var all = new Button { Style = Res<Style>("GhostButton"), Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(6, 0, 0, 0), Content = Row(Glyph("", 12), new TextBlock { Text = "Versions", Margin = new Thickness(7, 0, 0, 0) }) };
        all.ToolTip = "Toutes les copies, et la restauration (avec une copie de sécurité)";
        all.Click += (_, _) => App.Shell?.Navigate("sauvegardes");
        row.Children.Add(save);
        row.Children.Add(all);
        _savesBody.Children.Add(row);
    }

    private static string Size(long bytes) => bytes < 1 << 20 ? $"{Math.Max(1, bytes / 1024)} Ko" : bytes < 1L << 30 ? $"{bytes / (1024.0 * 1024):0.#} Mo" : $"{bytes / (1024.0 * 1024 * 1024):0.##} Go";

    private void OpenSettings()
    {
        new GameSettingsWindow(_game) { Owner = Window.GetWindow(this) }.ShowDialog();
        if (_game.HasProfiles) BuildProfiles();
        ShowSettings();
    }

    private void OpenFolder()
    {
        if (Directory.Exists(_game.InstallDir)) Admin.OpenInBackground(Admin.Explorer, $"\"{_game.InstallDir}\"", null);
        else App.Toast("Dossier du jeu introuvable.", true);
    }
}

internal static class FluentExtensions
{
    /// <summary>Petite aide de construction : règle un objet et le rend.</summary>
    public static T Tweak<T>(this T value, Action<T> set) { set(value); return value; }
}
