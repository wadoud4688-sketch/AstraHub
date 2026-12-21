using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Haut de l'accueil : « Reprendre » avec le dernier jeu PC lancé (image du cache local de Steam, sinon sa pochette
/// floutée), puis quatre raccourcis réels : Super Boost et Latency (interrupteurs), profil d'image et thème de son actifs.
/// Sans partie connue, le bloc « Reprendre » est caché : aucune valeur inventée.
/// </summary>
public sealed class HomeTop : UserControl
{
    private readonly Grid _layout = new();
    private readonly Border _hero;
    private readonly Image _art = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    private readonly Image _logo = new() { MaxWidth = 320, MaxHeight = 86, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
    private readonly TextBlock _title = new() { FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    private readonly TextBlock _meta = new() { FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 0, 0, 14) };
    private readonly Button _play;
    private readonly TextBlock _playText = new() { Text = "Jouer", FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Tile _boost, _latency, _picture, _audio;
    private Game? _game;

    /// <summary>Jeu affiché dans « Reprendre » (exclu des jeux récents juste en dessous).</summary>
    public Game? Current => _game;
    public event Action? CurrentChanged;

    public HomeTop()
    {
        Focusable = false;
        Margin = new Thickness(0, 0, 0, 8);

        // ── Reprendre ──
        _play = new Button { Style = Res<Style>("PrimaryButton"), Padding = new Thickness(22, 10, 26, 10), Tag = 12 };
        _play.Content = Row(Glyph("", 15), _playText.Tweak(t => t.Margin = new Thickness(10, 0, 0, 0)));
        _play.Click += async (_, _) => { if (_game != null) await App.Launcher.LaunchAsync(_game); };
        var open = new Button { Template = GameView.GlassTemplate(), Cursor = Cursors.Hand, Padding = new Thickness(14, 9, 14, 9), FocusVisualStyle = null, ToolTip = "Mesures, sauvegardes et réglages du jeu" };
        open.Content = new TextBlock { Text = "Page du jeu", Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => OpenGame();
        var actions = Row(_play, GameView.Glass(open, new Thickness(10, 0, 0, 0)).Tweak(g => g.Padding = new Thickness(0)));

        var label = new TextBlock { Text = "REPRENDRE", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 0, 0, 8) };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 26, 22) };
        text.Children.Add(label);
        text.Children.Add(_logo);
        text.Children.Add(_title);
        text.Children.Add(_meta);
        text.Children.Add(actions);
        _logo.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.White, ShadowDepth = 0, BlurRadius = 20, Opacity = 0.4 };

        var heroGrid = new Grid();
        var back = new Border();
        back.SetResourceReference(Border.BackgroundProperty, "HeroGradient");
        heroGrid.Children.Add(back);
        heroGrid.Children.Add(_art);
        heroGrid.Children.Add(new Border
        {
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0xF0, 0x06, 0x07, 0x0C), 0), new(Color.FromArgb(0x88, 0x06, 0x07, 0x0C), 0.5), new(Color.FromArgb(0x08, 0x06, 0x07, 0x0C), 1),
            }, new Point(0, 0.5), new Point(1, 0.5)),
        });
        heroGrid.Children.Add(new Border
        {
            Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.4), new(Color.FromArgb(0xB0, 0x06, 0x07, 0x0C), 1) }, new Point(0, 0), new Point(0, 1)),
        });
        heroGrid.Children.Add(text);
        _hero = new Border { Height = 262, CornerRadius = new CornerRadius(18), Child = heroGrid, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 16, 0) };
        _hero.Loaded += (_, _) => GameView.ClipRounded(_hero, 18);
        _hero.SizeChanged += (_, _) => GameView.ClipRounded(_hero, 18);
        _hero.MouseLeftButtonUp += (_, e) => { if (!FromButton(e.OriginalSource)) OpenGame(); };

        // ── Raccourcis ──
        _boost = new Tile("", "Super Boost", "Cliquer pour le régler", () => App.Shell?.Navigate("boost"), ToggleBoost);
        _latency = new Tile("", "Latency", "Cliquer pour le régler", () => App.Shell?.Navigate("latency"), ToggleLatency);
        _picture = new Tile("", "Image", "Profils d'image (Dolby Vision)", () => App.Shell?.Navigate("picture"), null);
        _audio = new Tile("", "Son", "Thèmes de son (Dolby Atmos)", () => App.Shell?.Navigate("audio"), null);
        var tiles = new UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(-6) };
        foreach (var t in new[] { _boost, _latency, _picture, _audio }) tiles.Children.Add(t.Root);

        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        _layout.Children.Add(_hero);
        Grid.SetColumn(tiles, 1);
        _layout.Children.Add(tiles);
        Content = _layout;

        this.BindVisible<Action>(h => App.Boost.Changed += h, h => App.Boost.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Latency.Changed += h, h => App.Latency.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Picture.Changed += h, h => App.Picture.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Audio.Changed += h, h => App.Audio.Changed -= h, () => Dispatcher.BeginInvoke(RefreshTiles));
        this.BindVisible<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(RefreshGame));
        this.BindVisible<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(RefreshGame));
        IsVisibleChanged += (_, _) => { if (IsVisible) { RefreshTiles(); RefreshGame(); } };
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

    // ───────────── Dernier jeu PC lancé ─────────────
    /// <summary>Le jeu PC visible joué le plus récemment : journal des parties d'abord, sinon la date connue de la bibliothèque.</summary>
    private static (Game? Game, DateTime When) LastGame()
    {
        var lastByKey = new Dictionary<string, DateTime>();
        foreach (var s in App.Play.Sessions)
            if (s.Key.StartsWith("pc:", StringComparison.Ordinal) && (!lastByKey.TryGetValue(s.Key, out var d) || s.Start > d)) lastByKey[s.Key] = s.Start;
        Game? best = null;
        DateTime bestWhen = DateTime.MinValue;
        foreach (var g in App.Library.Games)
        {
            if (g.Hidden) continue;
            var when = g.LastPlayed;
            if (lastByKey.TryGetValue(g.JournalKey, out var j) && j > when) when = j;
            if (when > bestWhen) { best = g; bestWhen = when; }
        }
        return bestWhen > DateTime.MinValue.AddYears(1) ? (best, bestWhen) : (null, DateTime.MinValue);
    }

    private string _panorama = "";
    private void RefreshGame()
    {
        var (game, when) = LastGame();
        if (!ReferenceEquals(game, _game) || _panorama != (game?.Panorama ?? ""))
        {
            _panorama = game?.Panorama ?? "";
            if (_game != null) PropertyChangedEventManager.RemoveHandler(_game, OnGameChanged, nameof(Game.IsRunning));
            _game = game;
            if (_game != null) PropertyChangedEventManager.AddHandler(_game, OnGameChanged, nameof(Game.IsRunning));
            _art.BeginAnimation(OpacityProperty, null);
            _art.Opacity = 0;
            _art.Source = null;
            _logo.Source = null;
            _logo.Visibility = Visibility.Collapsed;
            _title.Visibility = Visibility.Visible;
            if (_game != null) LoadArtAsync(_game);
            CurrentChanged?.Invoke();
        }
        _hero.Visibility = _game == null ? Visibility.Collapsed : Visibility.Visible;
        // Sans jeu, les raccourcis prennent toute la largeur.
        Grid.SetColumn(_layout.Children[1], _game == null ? 0 : 1);
        Grid.SetColumnSpan(_layout.Children[1], _game == null ? 2 : 1);
        if (_game == null) return;

        _title.Text = _game.Name;
        double total = App.Play.Sessions.Where(s => s.Key == _game.JournalKey).Sum(s => s.Minutes);
        _meta.Text = string.Join("   ·   ", new[] { _game.SourceLabel, Ago(when), total > 0 ? GameView.Duration(total) + " au total" : "" }.Where(s => s.Length > 0));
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

    private static string Ago(DateTime when)
    {
        var days = (DateTime.Today - when.Date).Days;
        return days switch
        {
            <= 0 => $"Joué aujourd'hui à {when:HH:mm}",
            1 => "Joué hier",
            < 7 => $"Joué il y a {days} jours",
            _ => $"Joué le {when:d MMMM}",
        };
    }

    private async void LoadArtAsync(Game game)
    {
        string panorama = game.Panorama, appId = game.SteamAppId, cover = game.CoverIsIcon ? "" : game.CoverPath;
        bool isSteam = game.Source == GameSource.Steam;
        var (hero, logo, blurred) = await Task.Run(() =>
        {
            string steam = "";
            try { steam = isSteam ? SteamScanner.FindSteamPath(App.Settings.SteamPath) : ""; } catch { }
            return GameView.LoadArt(isSteam, steam, appId, cover, panorama);
        });
        if (!ReferenceEquals(game, _game) || panorama != _panorama) return;   // un autre jeu a pris la place entre-temps
        if (hero != null)
        {
            _art.Source = hero;
            _art.Effect = blurred ? new System.Windows.Media.Effects.BlurEffect { Radius = 40 } : null;
            _art.Margin = blurred ? new Thickness(-60) : new Thickness(0);
            _art.BeginAnimation(OpacityProperty, new DoubleAnimation(blurred ? 0.6 : 1, TimeSpan.FromMilliseconds(260)));
        }
        if (logo != null) { _logo.Source = logo; _logo.Visibility = Visibility.Visible; _title.Visibility = Visibility.Collapsed; }
    }

    // ───────────── Raccourcis ─────────────
    private void RefreshTiles()
    {
        bool boost = App.Boost.IsActive, latency = App.Latency.IsActive;
        _boost.Show(App.Boost.NeedsRestore, App.Boost.Label);
        _latency.Show(latency, latency ? $"Actif depuis le {App.Latency.ActiveSince:dd/MM}" : "Désactivé");
        string picture = App.Settings.Picture.Active, audio = App.Settings.Audio.Active;
        _picture.Show(picture != "defaut", PictureService.Profile(picture).Name);
        _audio.Show(audio != "defaut", AudioService.Theme(audio).Name);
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
        private readonly Border _icon;
        private readonly TextBlock _glyph, _state;
        private readonly CheckBox? _switch;

        public Tile(string glyph, string name, string tip, Action open, Action<bool>? toggle)
        {
            _glyph = Glyph(glyph, 17).Tweak(t => t.HorizontalAlignment = HorizontalAlignment.Center);
            _icon = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(12), Child = _glyph, HorizontalAlignment = HorizontalAlignment.Left };
            _state = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            var title = new TextBlock { Text = name, FontSize = 14.5, FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");

            var top = new DockPanel { LastChildFill = true };
            if (toggle != null)
            {
                _switch = new CheckBox { Style = Res<Style>("Switch"), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Activer ou désactiver" };
                _switch.Click += (_, _) => toggle(_switch.IsChecked == true);
                DockPanel.SetDock(_switch, Dock.Right);
                top.Children.Add(_switch);
            }
            top.Children.Add(_icon);

            var body = new DockPanel();
            var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            bottom.Children.Add(title);
            bottom.Children.Add(_state);
            DockPanel.SetDock(top, Dock.Top);
            body.Children.Add(top);
            body.Children.Add(bottom);

            Root = new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(6), Child = body, Cursor = Cursors.Hand, ToolTip = tip };
            Root.MouseEnter += (_, _) => InteractionMotion.SetLift(_icon, -3);
            Root.MouseLeave += (_, _) => InteractionMotion.SetLift(_icon, 0);
            Root.MouseLeftButtonUp += (_, e) => { if (!FromButton(e.OriginalSource)) open(); };
        }

        public void Show(bool on, string state)
        {
            _state.Text = state;
            _state.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent2" : "TextDim");
            _icon.SetResourceReference(Border.BackgroundProperty, on ? "AccentGradient" : "AccentWash");
            if (on) _glyph.Foreground = Brushes.White; else _glyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            if (_switch != null) { _switch.IsChecked = on; _switch.IsEnabled = true; }
        }

        public void Busy(string state)
        {
            _state.Text = state;
            if (_switch != null) _switch.IsEnabled = false;
        }
    }
}
