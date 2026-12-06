using AstraHub.Controls;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Views;

public partial class LibraryView : UserControl
{
    private readonly ListCollectionView _view;

    public LibraryView()
    {
        InitializeComponent();
        _view = new ListCollectionView(App.Library.Games) { Filter = Matches };
        GameList.ItemsSource = _view;
        this.Bind<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(RefreshState));
        App.Library.Games.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(UpdateCount);
        IsVisibleChanged += (_, _) => { if (IsVisible) { _view.Refresh(); RefreshState(); } };
        RefreshState();
    }

    private bool Matches(object item)
    {
        if (item is not Game g) return false;
        if (FilterHidden.IsChecked == true) { if (!g.Hidden) return false; }
        else
        {
            if (g.Hidden) return false;
            if (FilterSteam.IsChecked == true && g.Source != GameSource.Steam) return false;
            if (FilterFolder.IsChecked == true && g.Source != GameSource.Dossier) return false;
            if (FilterManual.IsChecked == true && g.Source != GameSource.Manuel) return false;
        }
        string q = SearchBox.Text.Trim();
        return q.Length == 0 || g.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    private void RefreshState()
    {
        RescanButton.IsEnabled = !App.Library.IsScanning;
        RescanText.Text = App.Library.IsScanning ? "Analyse…" : "Actualiser";
        UpdateCount();
    }

    private void UpdateCount()
    {
        int total = App.Library.Games.Count(g => !g.Hidden), steam = App.Library.Games.Count(g => !g.Hidden && g.Source == GameSource.Steam);
        CountText.Text = App.Library.IsScanning
            ? "Analyse de Steam et de vos dossiers en cours…"
            : $"{total} jeu(x) — {steam} Steam, {total - steam} hors Steam";
        EmptyState.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = App.Library.IsScanning ? "Analyse en cours…" : "Aucun jeu ici";
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _view.Refresh();
        UpdateCount();
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        _view.Refresh();
        UpdateCount();
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        await App.Library.RescanAsync(App.Settings);
        _view.Refresh();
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
        _view.Refresh();
        App.Toast($"{g.Name} ajouté à la bibliothèque.");
    }

    private static Game? GameOf(object sender) => (sender as FrameworkElement)?.DataContext as Game;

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
        _view.Refresh();
        UpdateCount();
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is Game g) await App.Launcher.LaunchAsync(g);
    }

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is not Game g) return;
        var p = Services.GameProfiles.Next(g.Settings.Profile);
        Services.GameProfiles.Select(g, p);
        App.Toast(p == LaunchProfile.None ? $"{g.Name} : vos réglages." : $"{g.Name} : profil {Services.GameProfiles.Name(p)} au prochain lancement.");
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is not Game g) return;
        new GameSettingsWindow(g) { Owner = Window.GetWindow(this) }.ShowDialog();
        _view.Refresh();
        UpdateCount();
    }

    private void News_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is { HasNews: true } g) NewsWindow.Show(g);
    }

    private void Mods_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is Game g) App.Shell?.Navigate("mods", g);
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is not Game g) return;
        if (Directory.Exists(g.InstallDir)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{g.InstallDir}\"") { UseShellExecute = true });
        else App.Toast("Dossier du jeu introuvable.", true);
    }

    private void Hide_Click(object sender, RoutedEventArgs e)
    {
        if (GameOf(sender) is not Game g) return;
        g.Hidden = !g.Hidden;
        App.Library.Save();
        _view.Refresh();
        UpdateCount();
        App.Toast(g.Hidden ? $"{g.Name} masqué (visible dans le filtre « Masqués »)." : $"{g.Name} réaffiché.");
    }
}
