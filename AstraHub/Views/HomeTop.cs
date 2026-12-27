using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Haut de l'accueil : « Reprendre » avec l'image du dernier jeu lancé sur toute la fenêtre, et quatre raccourcis réels à
/// droite : Super Boost et Latency (interrupteurs), profil d'image et thème de son actifs. Un jeu sans aucune image ne
/// prend pas la place ; sans jeu du tout, la page garde le fond du thème.
/// </summary>
public sealed class HomeTop : UserControl
{
    private readonly Grid _layout = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly StackPanel _hero;
    private readonly Border _panel;
    private readonly TextBlock _kicker = new() { FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) };
    private readonly Image _logo = new() { MaxWidth = 392, MaxHeight = 176, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Cursor = Cursors.Hand, Visibility = Visibility.Collapsed };
    private readonly TextBlock _title = new() { FontSize = 50, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap, MaxHeight = 136, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    private readonly TextBlock _meta = new() { FontSize = 14, Margin = new Thickness(0, 14, 0, 20), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _actions;
    private readonly Button _play;
    private readonly TextBlock _playText = new() { Text = "Jouer", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Tile _boost, _latency, _picture, _audio;
    private Game? _game, _latest, _picked;
    private BackdropArt? _art;
    private readonly HashSet<Game> _bare = new();   // jeux sans aucune image

    /// <summary>Jeu affiché en grand.</summary>
    public Game? Current => _game;
    /// <summary>Couleur tirée de l'image du jeu.</summary>
    internal Color Tone => _art?.Tone ?? Color.FromRgb(0x7C, 0x5C, 0xFF);
    /// <summary>L'image du jeu occupe la fenêtre.</summary>
    internal bool HasBackdrop => _art is { HasImage: true };
    public event Action? CurrentChanged;

    public HomeTop()
    {
        Focusable = false;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_meta, "HomeState");   // toujours affiché, avec ou sans jeu
        Backdrop.Still(_logo);

        // ── Reprendre ──
        _play = new Button { Style = Res<Style>("PrimaryButton"), Padding = new Thickness(26, 0, 26, 0), Height = 46, Tag = 13 };
        _play.Content = Row(Glyph("\uE768", 15), _playText.Tweak(t => t.Margin = new Thickness(10, 0, 0, 0)));
        _play.Click += async (_, _) => { if (_game != null) await App.Launcher.LaunchAsync(_game); };
        var open = new Button { Template = GameView.GlassTemplate(), Cursor = Cursors.Hand, Height = 44, Padding = new Thickness(18, 0, 18, 0), FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), ToolTip = "Mesures, succès, sauvegardes et réglages du jeu" };
        open.Content = new TextBlock { Text = "Page du jeu", Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => OpenGame();
        _actions = Row(_play, GameView.Glass(open, new Thickness(12, 0, 0, 0)).Tweak(g => { g.Padding = new Thickness(0); g.CornerRadius = new CornerRadius(13); }));

        _kicker.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        _title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _meta.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _logo.MouseLeftButtonUp += (_, _) => OpenGame();
        _hero = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { _kicker, _logo, _title, _meta, _actions } };

        // ── Raccourcis ──
        _boost = new Tile("\uE945", "Super Boost", "Cliquer pour le régler", () => App.Shell?.Navigate("boost"), ToggleBoost);
        _latency = new Tile("\uEC4A", "Latency", "Cliquer pour le régler", () => App.Shell?.Navigate("latency"), ToggleLatency);
        _picture = new Tile("\uE7F4", "Image", "Profils d'image (Dolby Vision)", () => App.Shell?.Navigate("picture"), null);
        _audio = new Tile("\uE767", "Son", "Thèmes de son (Dolby Atmos)", () => App.Shell?.Navigate("audio"), null);
        var rows = new StackPanel();
        foreach (var t in new[] { _boost, _latency, _picture, _audio })
        {
            if (rows.Children.Count > 0) rows.Children.Add(new Border { Height = 1, Margin = new Thickness(18, 0, 18, 0) }.Tweak(b => b.SetResourceReference(Border.BackgroundProperty, "Stroke")));
            rows.Children.Add(t.Root);
        }
        _panel = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(0, 6, 0, 6), VerticalAlignment = VerticalAlignment.Top, Child = rows };
        _panel.SetResourceReference(Border.BackgroundProperty, "Card");
        _panel.SetResourceReference(Border.BorderBrushProperty, "Stroke");

        _layout.Children.Add(_hero);
        _layout.Children.Add(_panel);
        Content = _layout;
        SizeChanged += (_, e) => { if (e.WidthChanged) Arrange(e.NewSize.Width); };
        Arrange(1441);

        this.BindVisible<Action>(h => App.Boost.Changed += h, h => App.Boost.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Latency.Changed += h, h => App.Latency.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Picture.Changed += h, h => App.Picture.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Audio.Changed += h, h => App.Audio.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(() => { PlayedText.Reset(); RefreshGame(); }));
        this.BindVisible<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(() => { _bare.Clear(); RefreshGame(); }));
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { PlayedText.Reset(); RefreshTiles(); RefreshGame(); }
            ShowBackdrop();
        };
    }

    private int _columns;

    /// <summary>Raccourcis à droite ; fenêtre étroite : sous le jeu.</summary>
    private void Arrange(double width)
    {
        int columns = width >= 820 ? 2 : 1;
        if (columns == _columns) return;
        _columns = columns;
        _layout.ColumnDefinitions.Clear();
        _layout.RowDefinitions.Clear();
        if (columns == 2)
        {
            _layout.ColumnDefinitions.Add(new ColumnDefinition());
            _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        else for (int i = 0; i < 2; i++) _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(_panel, columns - 1);
        Grid.SetRow(_panel, 2 - columns);
        _panel.Width = columns == 2 ? 330 : double.NaN;
        _panel.Margin = new Thickness(0, columns == 2 ? 0 : 26, 0, 0);
        _hero.Margin = new Thickness(0, 0, columns == 2 ? 28 : 0, 0);
    }

    private static T Res<T>(string key) => (T)Application.Current.FindResource(key);
    private static TextBlock Glyph(string g, double size) => new() { Text = g, FontFamily = Res<FontFamily>("IconFont"), FontSize = size, VerticalAlignment = VerticalAlignment.Center };

    private static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    private static bool FromButton(object source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase) return true;
        return false;
    }

    private void OpenGame() { if (_game != null) App.Shell?.Navigate("library", _game); }

    // ───────────── Jeu affiché ─────────────
    /// <summary>Jeux visibles, le dernier joué d'abord : journal des parties, sinon la date connue de la bibliothèque.</summary>
    internal static List<Game> Recent() => App.Library.Games.Where(g => !g.Hidden)
        .Select(g => (Game: g, PlayedText.Stats(g).Last)).OrderByDescending(x => x.Last).ThenBy(x => x.Game.Name).Select(x => x.Game).ToList();

    /// <summary>Jeux de la rangée : celui que la page met en grand d'elle-même d'abord, puis les autres, du plus récent au plus ancien.</summary>
    internal List<Game> Shelf()
    {
        var recent = Recent();
        if (recent.FirstOrDefault(g => !_bare.Contains(g)) is { } lead && recent.Remove(lead)) recent.Insert(0, lead);
        return recent;
    }

    /// <summary>Montre un autre jeu en grand, jusqu'à la prochaine partie.</summary>
    internal void Select(Game game)
    {
        _picked = game;
        RefreshGame();
    }

    private string _panorama = "", _cover = "";
    private void RefreshGame()
    {
        var recent = Recent();
        var latest = recent.FirstOrDefault();
        if (!ReferenceEquals(latest, _latest)) { _latest = latest; _picked = null; }   // une nouvelle partie reprend la place
        if (_picked != null && !recent.Contains(_picked)) _picked = null;
        var game = _picked ?? recent.FirstOrDefault(g => !_bare.Contains(g)) ?? latest;
        string cover = game == null || game.CoverIsIcon ? "" : game.CoverPath;
        if (!ReferenceEquals(game, _game) || _panorama != (game?.Panorama ?? "") || (_cover != cover && _art?.Logo == null))
        {
            bool other = !ReferenceEquals(game, _game);
            _panorama = game?.Panorama ?? "";
            _cover = cover;
            if (_game != null) PropertyChangedEventManager.RemoveHandler(_game, OnGameChanged, nameof(Game.IsRunning));
            _game = game;
            if (_game != null)
            {
                PropertyChangedEventManager.AddHandler(_game, OnGameChanged, nameof(Game.IsRunning));
                LoadArtAsync(_game);
            }
            else { _art = null; ShowArt(); }
            if (other) CurrentChanged?.Invoke();
        }
        ShowText();
    }

    private void ShowText()
    {
        _actions.Visibility = _game == null ? Visibility.Collapsed : Visibility.Visible;
        if (_game == null)
        {
            _kicker.Text = "";
            _title.Text = DateTime.Now.Hour is >= 5 and < 18 ? "Bonjour" : "Bonsoir";
            _meta.Text = "Aucun jeu pour l'instant. L'analyse de Steam et de vos dossiers démarre automatiquement ; ajoutez des emplacements dans Paramètres.";
            return;
        }
        var sessions = App.Play.Sessions.Where(s => s.Key == _game.JournalKey).ToList();
        var month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        double now = sessions.Where(s => s.Start >= month).Sum(s => s.Minutes), total = sessions.Sum(s => s.Minutes);
        var when = PlayedText.Stats(_game).Last;
        // Steam connaît aussi les parties faites sans AstraHub : la mesure n'est alors pas celle de la dernière partie.
        var measured = sessions.LastOrDefault(s => s.Perf?.Fps > 0);
        double fps = measured?.Perf?.Fps ?? 0;
        bool latest = measured != null && measured == sessions[^1] && when <= measured.Start.AddMinutes(measured.Minutes + 10);
        _kicker.Text = when.Year > 1 ? "REPRENDRE" : "PAS ENCORE JOUÉ";
        _title.Text = _game.Name;
        _meta.Text = string.Join("  ·  ", new[]
        {
            _game.StoreName, when.Year > 1 ? Ago(when) : "",
            now >= 1 ? GameView.Duration(now) + " ce mois-ci" : total >= 1 ? GameView.Duration(total) + " au total" : "",
            fps > 0 ? $"{fps:0} FPS " + (latest ? "à la dernière partie" : $"le {measured!.Start:d MMMM}") : "",
        }.Where(s => s.Length > 0));
        ShowRunning();
    }

    private void OnGameChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Game.IsRunning)) Dispatcher.BeginInvoke(ShowRunning);
    }

    private void ShowRunning()
    {
        bool running = _game?.IsRunning == true;
        _playText.Text = running ? "En cours" : "Jouer";
        _play.IsEnabled = !running;
    }

    private static string Ago(DateTime when) => (DateTime.Today - when.Date).Days switch
    {
        <= 0 => $"Joué aujourd'hui à {when:HH:mm}",
        1 => "Joué hier",
        < 300 => $"Joué {when:dddd d MMMM}",
        _ => $"Joué le {when:d MMMM yyyy}",
    };

    private int _artVersion;
    private async void LoadArtAsync(Game game)
    {
        int version = ++_artVersion;
        BackdropArt art;
        try { art = await Backdrop.LoadAsync(game); }
        catch (Exception e) { Log.Error("Image de " + game.Name, e); return; }
        if (version != _artVersion) return;   // un autre jeu a pris la place entre-temps
        if (!art.HasImage && _picked == null && _bare.Add(game) && App.Library.Games.Any(g => !g.Hidden && !_bare.Contains(g)))
        {
            RefreshGame();   // pas d'image : le jeu suivant prend la place
            return;
        }
        _art = art;
        ShowArt();
    }

    /// <summary>L'image, le logo ou la couleur a changé.</summary>
    public event Action? ArtChanged;

    private void ShowArt()
    {
        bool logo = _art?.Logo != null;
        _logo.Source = _art?.Logo;
        _logo.Effect = logo ? _art!.LogoEffect() : null;
        System.Windows.Automation.AutomationProperties.SetName(_logo, _game?.Name ?? "");
        _logo.Visibility = logo ? Visibility.Visible : Visibility.Collapsed;
        _title.Visibility = logo ? Visibility.Collapsed : Visibility.Visible;
        if (HasBackdrop) _kicker.Foreground = new SolidColorBrush(_art!.Light);
        else _kicker.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        foreach (var t in new[] { _boost, _latency, _picture, _audio }) t.Night = HasBackdrop || !ThemeService.IsLight;
        RefreshTiles();
        ShowBackdrop();
        ArtChanged?.Invoke();
    }

    private void ShowBackdrop()
    {
        if (App.Shell?.Backdrop is not { } backdrop) return;
        if (IsVisible && HasBackdrop) backdrop.Show(this, _art!, BackdropShade.Home);
        else backdrop.Leave(this);
    }

    // ───────────── Raccourcis ─────────────
    private void RefreshTiles()
    {
        bool boost = App.Boost.IsActive, latency = App.Latency.IsActive;
        _boost.Show(App.Boost.NeedsRestore, App.Boost.Label);
        _latency.Show(latency, latency ? $"Actif depuis le {App.Latency.ActiveSince:dd/MM}" : "Désactivé");
        string picture = App.Settings.Picture.Active, audio = App.Settings.Audio.Active;
        _picture.Show(picture != "defaut", PictureService.Profile(picture).Name);
        _ = ShowAudioAsync(audio);
    }

    /// <summary>« Film · 200 % », ou « Pas branché » quand AstraHub n'agit pas sur la sortie du moment.</summary>
    private async Task ShowAudioAsync(string theme)
    {
        try
        {
            var (motor, boost) = await Task.Run(() =>
            {
                string? output = Core.Audio.DefaultOutput();
                return (AudioService.MotorOf(output), SoundEngine.KeyOf(output) is { } key ? App.Settings.Audio.Output(key).Boost : 100);
            });
            if (motor != AudioService.Motor.Astra) boost = 100;
            string name = AudioService.Theme(theme).Name;
            if (theme != "defaut" && motor == AudioService.Motor.None) _audio.Show(false, "Pas branché");
            else _audio.Show(theme != "defaut" || boost > 100, boost > 100 ? $"{name} · {boost} %" : name);
        }
        catch (Exception e) { Core.Log.Error("Tuile du son", e); }
    }

    private async void ToggleBoost(bool wanted)
    {
        _boost.Busy(wanted ? "Activation…" : "Restauration…");
        try
        {
            if (wanted) await Task.Run(() => App.Boost.Apply());
            else await Task.Run(() => App.Boost.Restore());
            App.Toast(App.Boost.ResultText, App.Boost.IsActive != wanted || App.Boost.Status == BoostStatus.Incomplete);
        }
        catch (Exception ex) { Log.Error("Super Boost (accueil)", ex); App.Toast("Super Boost : " + ex.Message, true); }
        finally { RefreshTiles(); }
    }

    private async void ToggleLatency(bool wanted)
    {
        _latency.Busy(wanted ? "Activation…" : "Restauration…");
        try
        {
            var report = wanted ? await Task.Run(() => App.Latency.Apply()) : await Task.Run(() => App.Latency.Restore());
            bool problem = report.Any(l => l.Contains('✗'));
            App.Toast(problem ? "Mode latence : certains réglages ont été refusés, voir le rapport."
                : wanted ? "Mode latence minimale activé." : "Mode latence désactivé : réglages d'origine restaurés.", problem);
        }
        catch (Exception ex) { Log.Error("Mode latence (accueil)", ex); App.Toast("Mode latence : " + ex.Message, true); }
        finally { RefreshTiles(); }
    }

    /// <summary>Raccourci : icône, nom, état ; interrupteur pour les modes qui s'activent d'un clic.</summary>
    private sealed class Tile
    {
        public Border Root { get; }
        public bool Night { get; set; } = true;
        private readonly TextBlock _glyph, _state;
        private readonly CheckBox? _switch;

        public Tile(string glyph, string name, string tip, Action open, Action<bool>? toggle)
        {
            _glyph = Glyph(glyph, 19).Tweak(t => t.Margin = new Thickness(0, 0, 13, 0));
            _state = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) };
            _state.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            var title = new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var row = new DockPanel { Margin = new Thickness(18, 0, 18, 0) };
            DockPanel.SetDock(_glyph, Dock.Left);
            row.Children.Add(_glyph);
            if (toggle != null)
            {
                _switch = new CheckBox { Style = Res<Style>("Switch"), ToolTip = "Activer ou désactiver" };
                System.Windows.Automation.AutomationProperties.SetName(_switch, name);
                _switch.Click += (_, _) => toggle(_switch.IsChecked == true);
                DockPanel.SetDock(_switch, Dock.Right);
                row.Children.Add(_switch);
            }
            row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, _state } });
            Root = new Border { Height = 64, Background = Brushes.Transparent, Child = row, Cursor = Cursors.Hand, ToolTip = tip };
            Root.MouseEnter += (_, _) => InteractionMotion.SetLift(_glyph, -3);
            Root.MouseLeave += (_, _) => InteractionMotion.SetLift(_glyph, 0);
            Root.MouseLeftButtonUp += (_, e) => { if (!FromButton(e.OriginalSource)) open(); };
        }

        public void Show(bool on, string state)
        {
            _state.Text = state;
            var accent = ((SolidColorBrush)Res<Brush>("Accent")).Color;
            // Sur l'image d'un jeu, l'accent est éclairci pour rester net.
            _glyph.Foreground = !Night ? Res<Brush>("Accent") : new SolidColorBrush(Color.FromRgb((byte)(accent.R + (255 - accent.R) * .46), (byte)(accent.G + (255 - accent.G) * .46), (byte)(accent.B + (255 - accent.B) * .3)));
            if (_switch != null) { _switch.IsChecked = on; _switch.IsEnabled = true; }
        }

        public void Busy(string state)
        {
            _state.Text = state;
            if (_switch != null) _switch.IsEnabled = false;
        }
    }
}
