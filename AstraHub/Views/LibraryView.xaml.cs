using AstraHub.Controls;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;

namespace AstraHub.Views;

public partial class LibraryView : UserControl
{
    private readonly ListCollectionView _view;
    private double _savedOffset;

    // Garder le modèle, le tri, la recherche et la fiche ouverte. Seules les cartes sont recréées.
    internal void ReleaseCards()
    {
        if (GameList.ItemsSource == null) return;
        _savedOffset = Scroller.VerticalOffset;
        GameList.ItemsSource = null;
    }

    internal void RestoreCards()
    {
        if (GameList.ItemsSource != null) return;
        GameList.ItemsSource = _view;
        Scroller.ScrollToVerticalOffset(_savedOffset);
    }

    public LibraryView()
    {
        InitializeComponent();
        _view = new ListCollectionView(App.Library.Games) { Filter = Matches };
        _loading = true;
        SortBox.SelectedItem = SortBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == App.Settings.LibrarySort) ?? SortBox.Items[0];
        (App.Settings.LibraryList ? ListMode : GridMode).IsChecked = true;
        _loading = false;
        PlayedText.Reset();
        ApplySort();
        ApplyLayout();
        GameList.ItemsSource = _view;
        this.Bind<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(() => { RefreshState(); RefreshStories(); }));
        this.Bind<Action<Game, bool, TimeSpan>>(h => App.Launcher.Finished += h, h => App.Launcher.Finished -= h,
            (game, started, _) => { if (started) Dispatcher.BeginInvoke(() => AfterPlay("pc:" + game.Id)); });
        this.Bind<Action<string, string>>(h => App.Play.Ended += h, h => App.Play.Ended -= h,
            (key, _) => Dispatcher.BeginInvoke(() => AfterPlay(key)));
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(() => { PlayedText.Reset(); if (IsVisible) { ApplySort(); } }));
        this.Bind<System.Collections.Specialized.NotifyCollectionChangedEventHandler>(
            h => App.Library.Games.CollectionChanged += h, h => App.Library.Games.CollectionChanged -= h,
            (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) UpdateCount(); }));
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { _storyVersion++; _checked.Clear(); return; }
            PlayedText.Reset();
            ApplySort();
            RestoreCards();
            RefreshState();
            RefreshStories();
        };
    }

    private int _storyVersion;
    private readonly Dictionary<Game, long> _checked = new();
    private readonly SemaphoreSlim _storyReader = new(1, 1);

    private void RefreshStories()
    {
        if (!IsVisible) return;
        _storyVersion++;
        _checked.Clear();
        foreach (var card in _visibleCards.ToArray()) ReadStory(card);
    }

    private readonly HashSet<FrameworkElement> _visibleCards = new();
    private void StoryLoaded(object sender, RoutedEventArgs e)
    {
        var card = (FrameworkElement)sender;
        _visibleCards.Add(card);
        ReadStory(card);
    }

    private void StoryUnloaded(object sender, RoutedEventArgs e) => _visibleCards.Remove((FrameworkElement)sender);

    private async void AfterPlay(string key)
    {
        if (!IsVisible || !key.StartsWith("pc:", StringComparison.Ordinal)) return;
        await Task.Delay(2000); // Laisser le jeu terminer l’écriture.
        foreach (var g in _checked.Keys.Where(g => g.Id == key[3..]).ToArray()) _checked.Remove(g);
        foreach (var card in _visibleCards.ToArray())
            if (card.DataContext is Game game && game.Id == key[3..]) ReadStory(card);
    }

    private async void ReadStory(FrameworkElement card)
    {
        if (!IsVisible || card.DataContext is not Game game || game.IsRunning ||
            game.Id.StartsWith("emu_", StringComparison.Ordinal) ||
            (game.InstallDir.Length == 0 && game.ExePath.Length == 0 && game.SteamAppId.Length == 0)) return;
        long stamp = Environment.TickCount64;
        if (_checked.TryGetValue(game, out long last) && stamp - last < 60000) return;
        int version = _storyVersion;
        _checked[game] = stamp;
        await _storyReader.WaitAsync();
        try
        {
            if (version != _storyVersion) return;
            if (!card.IsLoaded || card.DataContext != game) { _checked.Remove(game); return; }
            var story = await Task.Run(() => StoryDiscovery.Find(game));
            if (version == _storyVersion && _checked.GetValueOrDefault(game) == stamp) game.Story = story;
        }
        catch (Exception ex) { Core.Log.Error("Lecture de la progression", ex); }
        finally { _storyReader.Release(); }
    }

    private bool Matches(object item)
    {
        if (item is not Game g) return false;
        if (FilterHidden.IsChecked == true) { if (!g.Hidden) return false; }
        else
        {
            if (g.Hidden) return false;
            if (FilterSteam.IsChecked == true && g.Source != GameSource.Steam) return false;
            if (FilterStores.IsChecked == true && !g.IsStore) return false;
            if (FilterFolder.IsChecked == true && g.Source != GameSource.Dossier) return false;
            if (FilterManual.IsChecked == true && g.Source != GameSource.Manuel) return false;
        }
        string q = SearchBox.Text.Trim();
        return q.Length == 0 || g.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool _loading;

    private void RefreshState()
    {
        RescanButton.IsEnabled = !App.Library.IsScanning;
        RescanButton.ToolTip = App.Library.IsScanning ? "Analyse de Steam, des autres lanceurs et de vos dossiers en cours…" : "Analyser de nouveau Steam, les autres lanceurs et vos dossiers";
        RescanIcon.Opacity = App.Library.IsScanning ? 0.4 : 1;
        UpdateCount();
    }

    /// <summary>Filtres avec leur nombre de jeux ; « Ajouts manuels » et « Masqués » n'apparaissent que s'ils ont des jeux.</summary>
    private void UpdateCount()
    {
        int total = 0, steam = 0, folder = 0, manual = 0, hidden = 0, stores = 0;
        foreach (var game in App.Library.Games)
        {
            if (game.Hidden) { hidden++; continue; }
            total++;
            if (game.Source == GameSource.Steam) steam++;
            if (game.Source == GameSource.Dossier) folder++;
            if (game.Source == GameSource.Manuel) manual++;
            if (game.IsStore) stores++;
        }
        Chip(FilterAll, "Tous", total, true);
        Chip(FilterSteam, "Steam", steam, steam > 0);
        Chip(FilterStores, "Autres lanceurs", stores, stores > 0);
        Chip(FilterFolder, "Dossiers", folder, folder > 0);
        Chip(FilterManual, "Ajouts manuels", manual, manual > 0);
        Chip(FilterHidden, "Masqués", hidden, hidden > 0);
        EmptyState.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = App.Library.IsScanning ? "Analyse en cours…" : "Aucun jeu ici";
    }

    private void Chip(RadioButton chip, string name, int count, bool show)
    {
        // Un filtre choisi reste affiché même vide (sinon on ne pourrait plus en sortir).
        chip.Visibility = show || chip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (chip.Tag is int previous && previous == count) return;
        chip.Tag = count;
        var text = new StackPanel { Orientation = Orientation.Horizontal };
        text.Children.Add(new TextBlock { Text = name });
        text.Children.Add(new TextBlock { Text = count.ToString(), FontWeight = FontWeights.Normal, Opacity = 0.75, Margin = new Thickness(6, 0, 0, 0) });
        chip.Content = text;
    }

    // ───────────── Tri et présentation ─────────────
    private void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SortBox.SelectedItem is not ComboBoxItem item) return;
        App.Settings.LibrarySort = (string)item.Tag;
        App.SaveSettings();
        PlayedText.Reset();
        ApplySort();
    }

    // Réaffecter CustomSort force WPF à recréer toutes les cartes, même à ordre identique.
    // Les données du journal peuvent changer pendant que la vue est détachée.
    private readonly record struct SortInput(string Id, string Name, GameSource Source, bool Hidden,
        DateTime Last, double Minutes);
    private SortInput[] _inputs = [];
    private string? _sort;
    private DateTime _day;

    private void ApplySort(bool refresh = false)
    {
        string sort = App.Settings.LibrarySort;
        var games = App.Library.Snapshot();
        var today = DateTime.Today;
        bool changed = sort != _sort || _day != today || _inputs.Length != games.Length;
        if (_inputs.Length != games.Length) _inputs = new SortInput[games.Length];
        for (int i = 0; i < games.Length; i++)
        {
            var g = games[i];
            var (last, duration) = PlayedText.Stats(g);
            var input = new SortInput(g.Id, g.Name, g.Source, g.Hidden, last, duration);
            changed |= input != _inputs[i];
            _inputs[i] = input;
        }
        if (!changed)
        {
            if (refresh) _view.Refresh();
            return;
        }
        _sort = sort;
        _day = today;
        var minutes = sort == "temps" ? PlayedText.Minutes() : null;
        _view.CustomSort = new GameOrder(sort, minutes);
    }

    private sealed class GameOrder(string sort, Dictionary<string, double>? minutes) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y)
        {
            if (x is not Game a || y is not Game b) return 0;
            int c = sort switch
            {
                "temps" => minutes!.GetValueOrDefault("pc:" + b.Id).CompareTo(minutes!.GetValueOrDefault("pc:" + a.Id)),
                "nom" => 0,
                _ => PlayedText.Last(b).CompareTo(PlayedText.Last(a)),
            };
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    private void Layout_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.LibraryList = ListMode.IsChecked == true;
        App.SaveSettings();
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        bool list = App.Settings.LibraryList;
        GameList.ItemTemplate = (DataTemplate)FindResource(list ? "GameRow" : "GameCard");
        GameList.ItemsPanel = (ItemsPanelTemplate)FindResource(list ? "ListPanel" : "GridPanel");
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
        ApplySort(refresh: true);
        UpdateCount();
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        Scroller.ScrollToTop();
        ApplySort(refresh: true);
        UpdateCount();
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        await App.Library.RescanAsync(App.Settings);
        ApplySort(refresh: true);
        App.Toast($"Analyse terminée : {App.Library.Games.Count} jeu(x) dans la bibliothèque.");
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choisir l'exécutable du jeu",
            Filter = "Programmes et raccourcis (*.exe;*.lnk;*.bat;*.cmd;*.url)|*.exe;*.lnk;*.bat;*.cmd;*.url|Tous les fichiers (*.*)|*.*",
            DereferenceLinks = false,
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var g = App.Library.AddManual(dlg.FileName);
        if (g == null) { App.Toast("Fichier introuvable.", true); return; }
        ApplySort(refresh: true);
        App.Toast($"{g.Name} ajouté à la bibliothèque.");
    }

    private static Game? GameOf(object sender) => (sender as FrameworkElement)?.DataContext as Game;

    /// <summary>Clic droit sur un jeu : les actions rapides (le reste est sur la page du jeu).</summary>
    private void Card_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement card || card.DataContext is not Game g || card.ContextMenu is not ContextMenu menu) return;
        var style = (Style)FindResource("DarkMenuItem");
        menu.Items.Clear();
        void Item(string icon, string text, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = text, Tag = icon, Style = style, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("\uE768", g.IsRunning ? "En cours" : "Jouer", () => _ = App.Launcher.LaunchAsync(g), !g.IsRunning);
        Item("\uE8A7", "Page du jeu", () => OpenGame(g));
        menu.Items.Add(new Separator { Style = (Style)FindResource("DarkSeparator") });
        Item("\uE713", "Réglages du jeu", () => OpenSettings(g));
        Item("\uEA86", "Mods du jeu", () => App.Shell?.Navigate("mods", g));
        if (g.HasNews) Item("\uE8A5", "Actualités du jeu", () => NewsWindow.Show(g));
        Item("\uE8B7", "Ouvrir le dossier du jeu", () => OpenFolder(g));
        Item("\uED1A", g.Hidden ? "Réafficher dans la bibliothèque" : "Masquer de la bibliothèque", () => ToggleHidden(g));
    }

    private void CardRoot_Enter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not StackPanel root || root.FindName("CoverSlot") is not Border
            { IsVisible: true, Child: null } slot) return;
        var cover = new Controls.TiltCover { CornerRadius = 12, MaxAngle = 12, ShadeOnHover = true, HoverTarget = root };
        cover.SetBinding(Controls.TiltCover.SourceProperty, new Binding(nameof(Game.CoverPath))
        {
            Converter = (Controls.CoverConverter)FindResource("Cover"), ConverterParameter = "card"
        });
        slot.Background = null;
        slot.Child = cover;
    }

    /// <summary>Survol d'une carte : un halo doux aux couleurs de la jaquette (calculées hors du fil d'interface, gardées en cache).</summary>
    private async void Card_Enter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!App.Settings.Couch.GameColors || sender is not Grid root || root.DataContext is not Game { CoverIsIcon: false } g) return;
        if (root.Children.OfType<Border>().FirstOrDefault(b => b.Name == "Glow") is not { } glow) return;
        string path = g.CoverPath;
        (System.Windows.Media.Color Main, System.Windows.Media.Color Second)? tint;
        try { tint = await System.Threading.Tasks.Task.Run(() => CoverArt.TintOf(path)); }
        catch { return; }
        if (tint is not { } t || !root.IsMouseOver) return;
        var brush = new System.Windows.Media.RadialGradientBrush(System.Windows.Media.Color.FromArgb(0x66, t.Main.R, t.Main.G, t.Main.B), System.Windows.Media.Color.FromArgb(0, t.Second.R, t.Second.G, t.Second.B));
        brush.Freeze();
        glow.Background = brush;
        glow.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
    }

    private void Card_Leave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is Grid root && root.Children.OfType<Border>().FirstOrDefault(b => b.Name == "Glow") is { } glow)
            glow.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));
    }

    /// <summary>Clic sur une carte (hors de ses boutons) : page du jeu.</summary>
    private void Card_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null && d != sender; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is System.Windows.Controls.Primitives.ButtonBase) return;
        if (GameOf(sender) is Game g) OpenGame(g);
    }

    /// <summary>Affiche la page d'un jeu à la place de la liste.</summary>
    public void OpenGame(Game g)
    {
        if (GamePane.Content is GameView { Game: var shown } && shown == g && GamePane.Visibility == Visibility.Visible) return;
        GamePane.Content = new GameView(g, CloseGame);
        GamePane.Visibility = Visibility.Visible;
        ListPane.Visibility = Visibility.Hidden;
        var shift = new System.Windows.Media.TranslateTransform();
        GamePane.RenderTransform = shift;
        GamePane.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        shift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
    }

    public void CloseGame()
    {
        GamePane.Visibility = Visibility.Collapsed;
        GamePane.Content = null;
        ListPane.Visibility = Visibility.Visible;
        ApplySort(refresh: true);
        UpdateCount();
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is Game g) await App.Launcher.LaunchAsync(g);
    }

    private void OpenSettings(Game g)
    {
        new GameSettingsWindow(g) { Owner = Window.GetWindow(this) }.ShowDialog();
        ApplySort(refresh: true);
        UpdateCount();
    }

    private static void OpenFolder(Game g)
    {
        if (Directory.Exists(g.InstallDir)) Core.Admin.OpenInBackground(Core.Admin.Explorer, $"\"{g.InstallDir}\"", null);
        else App.Toast("Dossier du jeu introuvable.", true);
    }

    public void ToggleHidden(Game g)
    {
        g.Hidden = !g.Hidden;
        App.Library.Save();
        ApplySort(refresh: true);
        UpdateCount();
        App.Toast(g.Hidden ? $"{g.Name} masqué (visible dans le filtre « Masqués »)." : $"{g.Name} réaffiché.");
    }
}

/// <summary>
/// « 58 min · hier », « Joué le 5 déc. » ou « Jamais lancé » : temps de jeu du journal et dernière partie (journal ou
/// date connue de la bibliothèque). Calculé une fois par affichage de la bibliothèque.
/// </summary>
public sealed class PlayedText : IValueConverter
{
    private static Dictionary<string, (double Minutes, DateTime Last)>? _cache;

    public static void Reset() => _cache = null;

    private static Dictionary<string, (double Minutes, DateTime Last)> Data()
    {
        if (_cache != null) return _cache;
        var data = new Dictionary<string, (double Minutes, DateTime Last)>();
        foreach (var s in App.Play.Sessions)
        {
            var (m, last) = data.GetValueOrDefault(s.Key);
            data[s.Key] = (m + s.Minutes, s.Start > last ? s.Start : last);
        }
        return _cache = data;
    }

    public static Dictionary<string, double> Minutes() => Data().ToDictionary(k => k.Key, k => k.Value.Minutes);

    public static DateTime Last(Game g) => Stats(g).Last;

    internal static (DateTime Last, double Minutes) Stats(Game g)
    {
        var v = Data().GetValueOrDefault("pc:" + g.Id);
        return (v.Last > g.LastPlayed ? v.Last : g.LastPlayed, v.Minutes);
    }

    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        if (value is not Game g) return "";
        var (last, minutes) = Stats(g);
        if (last < DateTime.MinValue.AddYears(1)) return "Jamais lancé";
        int days = (DateTime.Today - last.Date).Days;
        string when = days switch { <= 0 => "aujourd'hui", 1 => "hier", < 7 => $"il y a {days} jours", _ => $"le {last:d MMM}" };
        return minutes > 0 ? $"{GameView.Duration(minutes)} · {when}" : $"Joué {when}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
}
