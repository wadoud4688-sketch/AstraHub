using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;

namespace AstraHub.Views;

public partial class ModsView : UserControl
{
    private readonly ListCollectionView _games;
    private ModManager? _mgr;
    private bool _busy;

    public ModsView()
    {
        InitializeComponent();
        _games = new ListCollectionView(App.Library.Games) { Filter = g => g is Game { Hidden: false } };
        GamesList.ItemsSource = _games;
        IsVisibleChanged += (_, _) => { if (IsVisible) _games.Refresh(); };
    }

    public void SelectGame(Game game)
    {
        _games.Refresh();
        GamesList.SelectedItem = game;
        GamesList.ScrollIntoView(game);
    }

    private void Games_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GamesList.SelectedItem is not Game g)
        {
            _mgr = null;
            Panel.Visibility = Visibility.Collapsed;
            Placeholder.Visibility = Visibility.Visible;
            return;
        }
        _mgr = new ModManager(g);
        GameTitle.Text = g.Name;
        GamePath.Text = g.InstallDir;
        GamePath.ToolTip = g.InstallDir;
        Placeholder.Visibility = Visibility.Collapsed;
        Panel.Visibility = Visibility.Visible;
        RefreshMods();
    }

    private void RefreshMods(string? status = null)
    {
        if (_mgr == null) return;
        ModList.ItemsSource = null;
        ModList.ItemsSource = _mgr.State.Mods;
        NoMods.Visibility = _mgr.State.Mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int active = _mgr.State.Mods.Count(m => m.Enabled);
        StatusText.Text = status ?? $"{_mgr.State.Mods.Count} mod(s), {active} actif(s) · {_mgr.State.Deployed.Count} fichier(s) déployé(s) · {_mgr.BackupCount} fichier(s) d'origine en sauvegarde";
    }

    /// <summary>Exécute une opération de fichiers hors du fil d'interface, avec gestion d'erreur commune.</summary>
    private async Task RunAsync(Func<ModManager, string> action)
    {
        if (_mgr == null || _busy) return;
        var mgr = _mgr;
        _busy = true;
        Busy.Visibility = Visibility.Visible;
        string? status = null;
        try
        {
            status = await Task.Run(() => action(mgr));
            if (!string.IsNullOrEmpty(status)) App.Toast(status);
        }
        catch (UnauthorizedAccessException)
        {
            App.Toast("Accès refusé au dossier du jeu. Relancez AstraHub en administrateur (jeu installé dans Program Files ?).", true);
        }
        catch (Exception ex)
        {
            Log.Error("Mods", ex);
            App.Toast(ex.Message, true);
        }
        finally
        {
            _busy = false;
            Busy.Visibility = Visibility.Collapsed;
            if (_mgr == mgr) RefreshMods(string.IsNullOrEmpty(status) ? null : status);
        }
    }

    // ───────────── Ajout ─────────────
    private (string name, string target, bool strip)? AskImport(string defaultName, bool canStrip)
    {
        (string, string, bool)? result = null;
        var nameBox = new TextBox { Text = defaultName, Margin = new Thickness(0, 0, 0, 14) };
        var targetBox = new TextBox();
        var strip = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = false };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "NOM DU MOD", Style = (Style)FindResource("Label") });
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock { Text = "SOUS-DOSSIER CIBLE DANS LE JEU (VIDE = RACINE DU JEU)", Style = (Style)FindResource("Label") });
        panel.Children.Add(targetBox);
        panel.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("Dim"),
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0),
            Text = "Les fichiers du mod sont copiés dans ce dossier en conservant leur arborescence. Exemples : Mods, BepInEx\\plugins, Data. Référez-vous à la notice du mod."
        });
        if (canStrip)
        {
            var row = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            DockPanel.SetDock(strip, Dock.Right);
            row.Children.Add(strip);
            row.Children.Add(new TextBlock
            {
                Text = "Ignorer le dossier racine unique de l'archive (ne copier que son contenu)",
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            });
            panel.Children.Add(row);
        }
        var win = Dialogs.Shell("Ajouter un mod", panel, 500, out var buttons);
        buttons.Children.Add(Dialogs.MakeButton("Annuler", "GhostButton", win.Close));
        buttons.Children.Add(Dialogs.MakeButton("Ajouter", "PrimaryButton", () =>
        {
            if (nameBox.Text.Trim().Length == 0) return;
            result = (nameBox.Text.Trim(), targetBox.Text.Trim(), strip.IsChecked == true);
            win.Close();
        }));
        win.ShowDialog();
        return result;
    }

    private async void AddZip_Click(object sender, RoutedEventArgs e)
    {
        if (_mgr == null) return;
        var dlg = new OpenFileDialog { Title = "Archive du mod", Filter = "Archives ZIP (*.zip)|*.zip" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        bool canStrip;
        try { canStrip = ModManager.ZipHasSingleRoot(dlg.FileName); }
        catch (Exception ex) { App.Toast("Archive illisible : " + ex.Message, true); return; }
        var opt = AskImport(Path.GetFileNameWithoutExtension(dlg.FileName), canStrip);
        if (opt is not var (name, target, strip)) return;
        await RunAsync(m => { m.AddFromZip(dlg.FileName, name, target, strip); return $"Mod « {name} » ajouté (désactivé pour l'instant)."; });
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_mgr == null) return;
        var dlg = new OpenFolderDialog { Title = "Dossier contenant les fichiers du mod" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var opt = AskImport(Path.GetFileName(dlg.FolderName.TrimEnd('\\')), false);
        if (opt is not var (name, target, _)) return;
        await RunAsync(m => { m.AddFromFolder(dlg.FolderName, name, target); return $"Mod « {name} » ajouté (désactivé pour l'instant)."; });
    }

    // ───────────── Actions sur un mod ─────────────
    private static ModEntry? ModOf(object sender) => (sender as FrameworkElement)?.DataContext as ModEntry;

    private async void ModToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is not ModEntry mod || sender is not ToggleButton toggle) return;
        bool wanted = toggle.IsChecked == true;
        await RunAsync(m => m.SetEnabled(mod, wanted));
    }

    private async void ModUp_Click(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is ModEntry mod) await RunAsync(m => m.Move(mod, -1));
    }

    private async void ModDown_Click(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is ModEntry mod) await RunAsync(m => m.Move(mod, +1));
    }

    private void ModFiles_Click(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is not ModEntry mod || _mgr == null) return;
        var files = _mgr.ListFiles(mod);
        string text = string.Join("\n", files.Take(400)) + (files.Count > 400 ? $"\n… et {files.Count - 400} autre(s)" : "");
        Dialogs.Info($"{mod.Name} — destination des fichiers dans le jeu", text.Length > 0 ? text : "Aucun fichier.");
    }

    private async void ModDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ModOf(sender) is not ModEntry mod) return;
        if (!Dialogs.Confirm("Supprimer le mod", $"Supprimer « {mod.Name} » ? S'il est actif, ses fichiers sont retirés du jeu et les fichiers d'origine remis en place.", "Supprimer", true)) return;
        await RunAsync(m => { m.Remove(mod); return $"Mod « {mod.Name} » supprimé."; });
    }

    private async void RestoreOriginal_Click(object sender, RoutedEventArgs e)
    {
        if (_mgr == null) return;
        if (!Dialogs.Confirm("Restaurer l'état d'origine", "Tous les mods de ce jeu seront désactivés et les fichiers d'origine remis en place. Les mods restent disponibles dans la liste.", "Restaurer")) return;
        await RunAsync(m => m.RestoreOriginal());
    }

    private void OpenGameDir_Click(object sender, RoutedEventArgs e)
    {
        if (_mgr != null && Directory.Exists(_mgr.Game.InstallDir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_mgr.Game.InstallDir}\"") { UseShellExecute = true });
    }
}
