using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Views;

/// <summary>Réglages propres à un jeu : exécutable, options, priorité, affinité CPU, boost, RAM.</summary>
public partial class GameSettingsWindow : Window
{
    private readonly Game _game;
    private readonly List<ToggleButton> _cores = new();
    private string? _newCover;
    private bool _resetCover;

    public GameSettingsWindow(Game game)
    {
        InitializeComponent();
        _game = game;
        var s = game.Settings;

        GameName.Text = game.Name;
        GameInfo.Text = $"{game.SourceLabel}  ·  {game.InstallDir}";
        GameInfo.ToolTip = game.InstallDir;
        ShowCover(game.CoverPath, game.CoverIsIcon);

        NameBox.Text = game.Name;
        ExeBox.Text = game.ExePath;
        ArgsBox.Text = s.LaunchArgs;
        PriorityBox.SelectedIndex = (int)s.Priority;
        BoostCheck.IsChecked = s.BoostOnLaunch;
        RamCheck.IsChecked = s.FreeRamBeforeLaunch;
        AdminCheck.IsChecked = s.RunAsAdmin;

        bool steam = game.Source == GameSource.Steam;
        AdminRow.Visibility = steam ? Visibility.Collapsed : Visibility.Visible;   // Steam gère lui-même le lancement
        NameBox.IsEnabled = !steam;
        RemoveButton.Visibility = game.Source == GameSource.Manuel ? Visibility.Visible : Visibility.Collapsed;

        int count = Math.Min(Environment.ProcessorCount, 64);
        var chip = (Style)FindResource("Chip");
        for (int i = 0; i < count; i++)
        {
            var t = new ToggleButton
            {
                Content = i.ToString(),
                Style = chip,
                MinWidth = 38,
                Padding = new Thickness(6, 5, 6, 5),
                IsChecked = s.AffinityMask == 0 || (s.AffinityMask & (1UL << i)) != 0,
            };
            _cores.Add(t);
            CoresPanel.Children.Add(t);
        }
    }

    private void ShowCover(string path, bool isIcon)
    {
        var image = new CoverConverter().Convert(path, typeof(ImageSource), null!, System.Globalization.CultureInfo.CurrentCulture) as ImageSource;
        CoverIcon.Source = isIcon ? image : null;
        CoverPoster.Background = isIcon || image == null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    private void Drag_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Border or TextBlock or StackPanel or DockPanel or Grid) { try { DragMove(); } catch { } }
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Exécutable du jeu",
            Filter = "Programmes (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|Tous les fichiers (*.*)|*.*",
            DereferenceLinks = false,
            InitialDirectory = Directory.Exists(_game.InstallDir) ? _game.InstallDir : "",
        };
        if (dlg.ShowDialog(this) == true) ExeBox.Text = dlg.FileName;
    }

    private void BrowseCover_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Image de pochette", Filter = "Images (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp" };
        if (dlg.ShowDialog(this) != true) return;
        _newCover = dlg.FileName;
        _resetCover = false;
        ShowCover(_newCover, false);
    }

    private void ResetCover_Click(object sender, RoutedEventArgs e)
    {
        _newCover = null;
        _resetCover = true;
        CoverIcon.Source = null;
        CoverPoster.Background = null;
    }

    private void AllCores_Click(object sender, RoutedEventArgs e)
    {
        foreach (var c in _cores) c.IsChecked = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string exe = ExeBox.Text.Trim().Trim('"');
        if (exe.Length > 0 && !File.Exists(exe))
        {
            App.Toast("L'exécutable indiqué est introuvable.", true);
            return;
        }
        ulong mask = 0;
        for (int i = 0; i < _cores.Count; i++)
            if (_cores[i].IsChecked == true) mask |= 1UL << i;
        if (mask == 0) { App.Toast("Sélectionnez au moins un cœur CPU.", true); return; }
        bool allCores = _cores.All(c => c.IsChecked == true);

        var s = _game.Settings;
        s.LaunchArgs = ArgsBox.Text.Trim();
        s.Priority = (GamePriority)Math.Max(0, PriorityBox.SelectedIndex);
        s.AffinityMask = allCores ? 0 : mask;
        s.BoostOnLaunch = BoostCheck.IsChecked == true;
        s.FreeRamBeforeLaunch = RamCheck.IsChecked == true;
        s.RunAsAdmin = AdminCheck.IsChecked == true;

        string newName = NameBox.Text.Trim();
        if (NameBox.IsEnabled && newName.Length > 0 && newName != _game.Name)
        {
            _game.Name = newName;
            _game.CustomName = true;
        }
        if (!string.Equals(exe, _game.ExePath, StringComparison.OrdinalIgnoreCase))
        {
            _game.ExePath = exe;
            _game.CustomExe = exe.Length > 0;
            if (_game.Source == GameSource.Manuel && exe.Length > 0) _game.InstallDir = Path.GetDirectoryName(exe) ?? _game.InstallDir;
        }

        try
        {
            if (_newCover != null)
            {
                string target = Path.Combine(AppPaths.Covers, _game.Id + "_perso" + Path.GetExtension(_newCover).ToLowerInvariant());
                File.Copy(_newCover, target, true);
                _game.CustomCover = true;
                _game.CoverIsIcon = false;
                _game.CoverPath = "";          // force le rafraîchissement de l'image
                _game.CoverPath = target;
            }
            else if (_resetCover)
            {
                _game.CustomCover = false;
                _game.CoverPath = "";
                _ = App.Library.ResolveCoversAsync(Services.SteamScanner.FindSteamPath(App.Settings.SteamPath), App.Settings.DownloadCovers);
            }
        }
        catch (Exception ex) { Log.Error("Pochette personnalisée", ex); }

        App.Library.Save();
        App.Toast($"Réglages de {_game.Name} enregistrés.");
        Close();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm("Retirer le jeu", $"Retirer « {_game.Name} » de la bibliothèque ? Les fichiers du jeu ne sont pas supprimés.", "Retirer", true)) return;
        App.Library.Remove(_game);
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
