using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using Microsoft.Win32;

namespace AstraHub.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        DataPath.Text = AppPaths.Root;
        VersionText.Text = $"AstraHub {App.VersionLabel} · .NET {Environment.Version} · {Environment.OSVersion.VersionString}";
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        this.Bind<Action>(h => App.Updates.Changed += h, h => App.Updates.Changed -= h, () => Dispatcher.BeginInvoke(RefreshUpdates));
        this.Bind<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(() => RescanButton.IsEnabled = !App.Library.IsScanning));
        Refresh();
    }

    // ───────────── Mises à jour ─────────────
    private void RefreshUpdates()
    {
        var u = App.Settings.Updates;
        UpdateAutoToggle.IsChecked = u.Auto;
        UpdateCheckToggle.IsChecked = u.Check;
        BiosToggle.IsChecked = App.Settings.Bios.Notify;
        bool busy = App.Updates.Busy;
        UpdateButton.IsEnabled = !busy;
        if (busy) UpdateSpin.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        else UpdateSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        var available = App.Updates.Available;
        UpdateButtonText.Text = busy ? "Recherche…" : available != null ? $"Installer la {available.Label}" : "Rechercher une mise à jour";
        UpdateButtonIcon.Text = available != null && !busy ? "\uE896" : "\uE72C";
        string last = u.LastCheck == default ? "jamais vérifié" : "vérifié " + Services.SaveBackup.Ago(u.LastCheck);
        UpdateState.Text = $"Version {App.VersionLabel} · " + (App.Updates.Status.Length > 0 && App.Updates.Status != "Recherche…" ? App.Updates.Status : last);
        UpdateState.Foreground = (Brush)FindResource(available != null ? "Accent2" : "TextDim");
    }

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        if (App.Updates.Available is { } ready) { UpdatePrompt.Show(ready, false); return; }
        var found = await App.Updates.CheckAsync(manual: true);
        App.SaveSettings();
        if (found == null) App.Toast(App.Updates.Status, App.Updates.Status.StartsWith("Recherche impossible") || App.Updates.Status.Contains("sans signature valable"));
    }

    private void UpdateAuto_Click(object sender, RoutedEventArgs e) { App.Settings.Updates.Auto = UpdateAutoToggle.IsChecked == true; App.SaveSettings(); }
    private void UpdateCheckAuto_Click(object sender, RoutedEventArgs e) { App.Settings.Updates.Check = UpdateCheckToggle.IsChecked == true; App.SaveSettings(); }
    private void BiosToggle_Click(object sender, RoutedEventArgs e) { App.Settings.Bios.Notify = BiosToggle.IsChecked == true; App.SaveSettings(); }

    private void Refresh()
    {
        var s = App.Settings;
        RefreshUpdates();
        SteamToggle.IsChecked = s.ScanSteam;
        StoresToggle.IsChecked = s.ScanStores;
        SteamPathBox.Text = SteamScanner.FindSteamPath(s.SteamPath);
        RefreshSteamInfo();
        RefreshFolders();
        CoversToggle.IsChecked = s.DownloadCovers;
        ElevateToggle.IsChecked = s.AutoElevate;
        TrayToggle.IsChecked = s.CloseToTray;
        SoftwareToggle.IsChecked = s.SoftwareRendering;
        NavigationSoundsToggle.IsChecked = s.NavigationSounds;
        LaunchScreenToggle.IsChecked = s.LaunchScreen;
        HideInGameToggle.IsChecked = s.HideInGame;
        StartAnimationToggle.IsChecked = s.StartAnimation;
        StartSoundToggle.IsChecked = s.StartSound;
        StartSoundToggle.IsEnabled = s.StartAnimation;
        TrayHintToggle.IsChecked = s.TrayHint;
        DeepToggle.IsChecked = s.DeepClean;
        ExclusionsBox.Text = string.Join(", ", s.RamExclusions);
        ElevationState.Text = Admin.IsElevated ? "AstraHub fonctionne en mode administrateur." : "AstraHub fonctionne en mode limité (sans droits administrateur).";
        ElevationState.Foreground = (Brush)FindResource(Admin.IsElevated ? "Good" : "Warn");
        ElevateNow.Visibility = Admin.IsElevated ? Visibility.Collapsed : Visibility.Visible;
        RescanButton.IsEnabled = !App.Library.IsScanning;
    }

    private void RefreshSteamInfo()
    {
        string path = SteamPathBox.Text.Trim();
        if (path.Length == 0 || !Directory.Exists(path)) { SteamInfo.Text = "Steam introuvable : indiquez son dossier d'installation."; return; }
        var libs = SteamScanner.GetLibraries(path);
        SteamInfo.Text = Fmt.Agree(libs.Count, $"{libs.Count} bibliothèque(s) Steam") + $" : {string.Join("  ·  ", libs)}";
    }

    private void RefreshFolders()
    {
        FoldersList.ItemsSource = null;
        FoldersList.ItemsSource = App.Settings.GameFolders;
        NoFolders.Visibility = App.Settings.GameFolders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RescanAsync()
    {
        App.SaveSettings();
        await App.Library.RescanAsync(App.Settings);
        App.Toast(Fmt.Agree(App.Library.Games.Count, $"Analyse terminée : {App.Library.Games.Count} jeu(x) dans la bibliothèque."));
    }

    // ───────────── Steam ─────────────
    private async void SteamToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.ScanSteam = SteamToggle.IsChecked == true;
        await RescanAsync();
    }

    private async void StoresToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.ScanStores = StoresToggle.IsChecked == true;
        await RescanAsync();
    }

    private void SteamPath_LostFocus(object sender, RoutedEventArgs e)
    {
        string path = SteamPathBox.Text.Trim().Trim('"');
        if (path == App.Settings.SteamPath || path == SteamScanner.FindSteamPath(App.Settings.SteamPath)) return;
        App.Settings.SteamPath = Directory.Exists(path) ? path : "";
        App.SaveSettings();
        RefreshSteamInfo();
    }

    private async void BrowseSteam_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Dossier d'installation de Steam (celui qui contient steam.exe)" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        if (!File.Exists(Path.Combine(dlg.FolderName, "steam.exe")) && !Directory.Exists(Path.Combine(dlg.FolderName, "steamapps")))
        {
            App.Toast("Ce dossier ne contient ni steam.exe ni « steamapps ».", true);
            return;
        }
        App.Settings.SteamPath = dlg.FolderName;
        SteamPathBox.Text = dlg.FolderName;
        RefreshSteamInfo();
        await RescanAsync();
    }

    private async void DetectSteam_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.SteamPath = "";
        string found = SteamScanner.FindSteamPath("");
        SteamPathBox.Text = found;
        RefreshSteamInfo();
        if (found.Length == 0) { App.Toast("Steam n'a pas été trouvé sur ce PC.", true); return; }
        await RescanAsync();
    }

    // ───────────── Dossiers ─────────────
    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Dossier ou lecteur contenant des jeux", Multiselect = true };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        int added = 0;
        foreach (string folder in dlg.FolderNames)
        {
            if (App.Settings.GameFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) continue;
            App.Settings.GameFolders.Add(folder);
            added++;
        }
        if (added == 0) return;
        RefreshFolders();
        await RescanAsync();
    }

    private async void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not string folder) return;
        App.Settings.GameFolders.Remove(folder);
        RefreshFolders();
        await RescanAsync();
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e) => await RescanAsync();

    private void StartAnimation_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.StartAnimation = StartSoundToggle.IsEnabled = StartAnimationToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void StartSound_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.StartSound = StartSoundToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void StartAnimationShow_Click(object sender, RoutedEventArgs e)
    {
        if (App.Shell is not { Opening: false } shell) return;
        shell.Navigate("home");
        shell.PlayOpening(App.Settings.StartSound);
    }

    private void HideInGame_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.HideInGame = HideInGameToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void LaunchScreen_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.LaunchScreen = LaunchScreenToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void CoversToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.DownloadCovers = CoversToggle.IsChecked == true;
        App.SaveSettings();
    }

    // ───────────── Droits ─────────────
    private void ElevateToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.AutoElevate = ElevateToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void TrayHintToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.TrayHint = TrayHintToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void NavigationSounds_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.NavigationSounds = NavigationSoundsToggle.IsChecked == true;
        App.SaveSettings();
        if (App.Settings.NavigationSounds) UiSounds.Navigate(false);
    }

    /// <summary>Dossier où l'utilisateur met ses propres sons, console par console : créé au premier clic, avec son mode d'emploi.</summary>
    private void ConsoleSounds_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Admin.Explorer, $"\"{OwnSounds.Prepare()}\"") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Error("Dossier des sons de console", ex); }
    }

    private void SoftwareToggle_Changed(object sender, RoutedEventArgs e)
    {
        bool enabled = SoftwareToggle.IsChecked == true;
        if (App.Settings.SoftwareRendering == enabled) return;
        App.Settings.SoftwareRendering = enabled;
        App.SaveSettings();
    }

    private void TrayToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.CloseToTray = TrayToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void ElevateNow_Click(object sender, RoutedEventArgs e)
    {
        if (Admin.RelaunchElevated()) Application.Current.Shutdown();
        else App.Toast("Élévation refusée : AstraHub reste en mode limité.", true);
    }

    // ───────────── Mémoire ─────────────
    private void DeepToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.DeepClean = DeepToggle.IsChecked == true;
        App.SaveSettings();
    }

    private void Exclusions_LostFocus(object sender, RoutedEventArgs e)
    {
        App.Settings.RamExclusions = ExclusionsBox.Text
            .Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Path.GetFileNameWithoutExtension).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        App.SaveSettings();
    }

    // ───────────── Données ─────────────
    private void OpenData_Click(object sender, RoutedEventArgs e) =>
        Admin.OpenInBackground(Admin.Explorer, $"\"{AppPaths.Root}\"", null);

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(AppPaths.LogFile)) { App.Toast("Le journal est vide."); return; }
        Admin.OpenInBackground(Admin.Notepad, $"\"{AppPaths.LogFile}\"", null);
    }
}
