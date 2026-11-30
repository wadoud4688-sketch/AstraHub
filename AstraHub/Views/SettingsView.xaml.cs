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
        this.Bind<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(() => RescanButton.IsEnabled = !App.Library.IsScanning));
        Refresh();
    }

    private void Refresh()
    {
        var s = App.Settings;
        SteamToggle.IsChecked = s.ScanSteam;
        SteamPathBox.Text = SteamScanner.FindSteamPath(s.SteamPath);
        RefreshSteamInfo();
        RefreshFolders();
        CoversToggle.IsChecked = s.DownloadCovers;
        ElevateToggle.IsChecked = s.AutoElevate;
        TrayToggle.IsChecked = s.CloseToTray;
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
        SteamInfo.Text = $"{libs.Count} bibliothèque(s) Steam : {string.Join("  ·  ", libs)}";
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
        App.Toast($"Analyse terminée : {App.Library.Games.Count} jeu(x) dans la bibliothèque.");
    }

    // ───────────── Steam ─────────────
    private async void SteamToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.ScanSteam = SteamToggle.IsChecked == true;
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
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Root}\"") { UseShellExecute = true });

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(AppPaths.LogFile)) { App.Toast("Le journal est vide."); return; }
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppPaths.LogFile}\"") { UseShellExecute = true });
    }
}
