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
        PopupMotion.Attach(this);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        _game = game;
        var s = game.Settings;

        GameName.Text = game.Name;
        ShowPerf("pc:" + game.Id);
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
        // Steam et les autres lanceurs (Epic, Ubisoft, Battle.net, Xbox) gèrent eux-mêmes le lancement.
        AdminRow.Visibility = steam || Services.StoreScanner.LaunchTarget(game) != null ? Visibility.Collapsed : Visibility.Visible;
        NameBox.IsEnabled = !steam;
        RemoveButton.Visibility = game.Source == GameSource.Manuel ? Visibility.Visible : Visibility.Collapsed;

        BuildProfiles();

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

    // ───────────── Profil de lancement ─────────────
    private LaunchProfile _profile;

    private void BuildProfiles()
    {
        if (!Services.GameProfiles.Allowed(_game)) { ProfileBox.Visibility = Visibility.Collapsed; return; }
        _profile = _game.Settings.Profile;
        foreach (var p in Services.GameProfiles.All)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = Services.GameProfiles.Icon(p), Style = (Style)FindResource("Icon"), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) });
            content.Children.Add(new TextBlock { Text = Services.GameProfiles.Name(p) });
            var chip = new RadioButton { Style = (Style)FindResource("Chip"), GroupName = "LaunchProfile", Content = content, Margin = new Thickness(6, 0, 0, 0), IsChecked = p == _profile };
            chip.Checked += (_, _) => { _profile = p; ShowProfile(); };
            ProfileChips.Children.Add(chip);
        }
        ShowProfile();
    }

    private void ShowProfile()
    {
        ProfileHint.Text = Services.GameProfiles.Hint(_profile);
        ProfileSummary.Text = Services.GameProfiles.Summary(_game);
        ProfileDetails.Children.Clear();
        bool on = _profile != LaunchProfile.None;
        ProfileScroll.Visibility = ProfileActions.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        var tweaks = Services.GameProfiles.Preview(_game, _profile);
        foreach (var (label, value) in tweaks) AddDetail(label + " : " + value);
        if (Amd.Available) foreach (var v in Services.AmdProfile.Values(_profile).Where(v => v.Label.Length > 0)) AddDetail("AMD · " + v.Label);
        CaptureButton.Visibility = tweaks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ForgetButton.Visibility = Services.GameProfiles.IsCustom(_game, _profile) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddDetail(string text)
    {
        var box = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 0, 6, 6), Child = new TextBlock { Text = text, FontSize = 11 } };
        box.SetResourceReference(Border.BackgroundProperty, "CardAlt");
        ProfileDetails.Children.Add(box);
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        int n = Services.GameProfiles.Capture(_game, _profile);
        SettingsNotice.Show(n > 0 ? $"Profil {Services.GameProfiles.Name(_profile)} : {n} réglages repris du jeu." : "Aucun réglage lu.", n == 0);
        ShowProfile();
    }

    private void Forget_Click(object sender, RoutedEventArgs e) { Services.GameProfiles.Forget(_game, _profile); ShowProfile(); }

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
            SettingsNotice.Show("L'exécutable indiqué est introuvable.", true);
            return;
        }
        ulong mask = 0;
        for (int i = 0; i < _cores.Count; i++)
            if (_cores[i].IsChecked == true) mask |= 1UL << i;
        if (mask == 0) { SettingsNotice.Show("Sélectionnez au moins un cœur CPU.", true); return; }
        bool allCores = _cores.All(c => c.IsChecked == true);

        var s = _game.Settings;
        s.LaunchArgs = ArgsBox.Text.Trim();
        s.Priority = (GamePriority)Math.Max(0, PriorityBox.SelectedIndex);
        if (s.Profile != _profile) Services.GameProfiles.Select(_game, _profile);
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

    /// <summary>Historique des rapports de partie de ce jeu (5 dernières parties mesurées).</summary>
    private void ShowPerf(string key)
    {
        var list = App.Play.Sessions.Where(x => x.Key == key && x.Perf != null).TakeLast(5).Reverse().ToList();
        if (list.Count == 0) return;
        PerfBox.Visibility = Visibility.Visible;
        foreach (var x in list)
        {
            var p = x.Perf!;
            var line = new TextBlock { FontSize = 12, Margin = new Thickness(0, 0, 0, 5), TextTrimming = TextTrimming.CharacterEllipsis };
            line.Inlines.Add(new System.Windows.Documents.Run($"{x.Start:d MMM}  ") { Foreground = (Brush)FindResource("TextDim") });
            line.Inlines.Add(new System.Windows.Documents.Run(AstraHub.Views.PerfReportCard.Summary(p)) { FontWeight = FontWeights.SemiBold });
            string tags = (p.Boost ? " · Super Boost" : "") + (p.Latency ? " · Latency" : "");
            if (tags.Length > 0) line.Inlines.Add(new System.Windows.Documents.Run(tags) { Foreground = (Brush)FindResource("Accent2") });
            PerfList.Children.Add(line);
        }
    }
}
