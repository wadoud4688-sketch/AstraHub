using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;

namespace AstraHub.Views;

public partial class SecurityView : UserControl
{
    private SecurityOptions Sec => App.Settings.Security;
    private bool _adBusy;

    public SecurityView()
    {
        InitializeComponent();
        BlockedLog.ItemsSource = App.Guard.BlockedLog;
        this.Bind<Action>(h => App.Guard.Blocked += h, h => App.Guard.Blocked -= h, RefreshBlocked);
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshAll(); };
        RefreshAll();
    }

    private void RefreshAll()
    {
        RefreshLists();
        RefreshAdStatus();
        WinAdsToggle.IsChecked = RegTweaks.IsApplied(PopupTweaks.WindowsAds);
        BrowserToggle.IsChecked = RegTweaks.IsApplied(PopupTweaks.Browsers);
        GuardToggle.IsChecked = Sec.GuardEnabled;
        RefreshRules();
        RefreshBlocked();
    }

    // ═════════ Anti-pub ═════════
    private void RefreshLists()
    {
        ListsControl.ItemsSource = null;
        ListsControl.ItemsSource = Sec.Lists;
    }

    private void RefreshAdStatus()
    {
        int n = App.AdBlock.ActiveCount();
        AdToggle.IsChecked = n > 0;
        AdStatus.Text = n > 0 ? $"Actif — {n:N0} domaines bloqués pour tout le système" : "Désactivé — filtrage DNS local via le fichier hosts";
        AdStatus.Foreground = (Brush)FindResource(n > 0 ? "Good" : "TextDim");
    }

    /// <summary>Applique (ou retire) le bloc dans hosts hors du fil d'interface.</summary>
    private async Task ApplyAdBlockAsync(bool enable, bool quiet = false)
    {
        if (_adBusy) return;
        _adBusy = true;
        AdToggle.IsEnabled = false;
        AdStatus.Text = enable ? "Mise à jour du fichier hosts…" : "Restauration du fichier hosts…";
        try
        {
            var (ok, message) = await Task.Run(() => enable ? App.AdBlock.Enable(Sec) : App.AdBlock.Disable());
            if (!quiet || !ok) App.Toast(message, !ok);
        }
        finally
        {
            _adBusy = false;
            AdToggle.IsEnabled = true;
            RefreshAdStatus();
        }
    }

    private async void AdToggle_Click(object sender, RoutedEventArgs e) => await ApplyAdBlockAsync(AdToggle.IsChecked == true);

    /// <summary>Après une modification de liste : réapplique si la protection est active.</summary>
    private async Task ListsChangedAsync()
    {
        App.SaveSettings();
        RefreshLists();
        if (App.AdBlock.IsActive)
        {
            if (Sec.Lists.Any(l => l.Enabled && l.Count > 0)) await ApplyAdBlockAsync(true, quiet: true);
            else await ApplyAdBlockAsync(false);
        }
    }

    private static BlockList? ListOf(object sender) => (sender as FrameworkElement)?.DataContext as BlockList;

    private async void ListToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ListOf(sender) is not BlockList list || sender is not ToggleButton t) return;
        list.Enabled = t.IsChecked == true;
        await ListsChangedAsync();
    }

    private async void ListEdit_Click(object sender, RoutedEventArgs e)
    {
        if (ListOf(sender) is not BlockList list) return;
        if (list.Count > 20000)
        {
            Dialogs.Info(list.Name, "Cette liste est trop volumineuse pour être modifiée ici. Désactivez-la, ou ajoutez vos exceptions dans la liste blanche.");
            return;
        }
        string? text = Dialogs.EditText(list.Name, "Un domaine par ligne (les lignes commençant par # sont des commentaires). Les formats « 0.0.0.0 domaine » et « ||domaine^ » sont acceptés.",
            App.AdBlock.ReadList(list), multiline: true);
        if (text == null) return;
        App.AdBlock.WriteList(list, text);
        App.Toast($"{list.Name} : {list.Count:N0} domaines valides.");
        await ListsChangedAsync();
    }

    private async void ListDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ListOf(sender) is not BlockList list || list.BuiltIn) return;
        if (!Dialogs.Confirm("Supprimer la liste", $"Supprimer la liste « {list.Name} » ?", "Supprimer", true)) return;
        App.AdBlock.DeleteList(list);
        Sec.Lists.Remove(list);
        await ListsChangedAsync();
    }

    private async void AddUrl_Click(object sender, RoutedEventArgs e)
    {
        string? url = Dialogs.EditText("Ajouter une liste par URL",
            "Adresse https d'une liste au format hosts ou « un domaine par ligne ». Une liste publique reconnue est proposée par défaut ; elle est téléchargée une seule fois.",
            AdBlockService.SuggestedListUrl);
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            App.Toast("Téléchargement de la liste…");
            string name = Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ? $"Liste {uri.Host}" : "Liste externe";
            var list = await App.AdBlock.ImportUrlAsync(name, url.Trim());
            Sec.Lists.Add(list);
            App.Toast($"{list.Name} ajoutée : {list.Count:N0} domaines.");
            await ListsChangedAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Import de liste", ex);
            App.Toast("Import impossible : " + ex.Message, true);
        }
    }

    private async void AddFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Liste de domaines", Filter = "Fichiers texte (*.txt;*.hosts;*.list)|*.txt;*.hosts;*.list|Tous les fichiers (*.*)|*.*" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var list = App.AdBlock.ImportText(Path.GetFileNameWithoutExtension(dlg.FileName), await File.ReadAllTextAsync(dlg.FileName));
            Sec.Lists.Add(list);
            App.Toast($"{list.Name} ajoutée : {list.Count:N0} domaines.");
            await ListsChangedAsync();
        }
        catch (Exception ex) { App.Toast("Import impossible : " + ex.Message, true); }
    }

    private async void Whitelist_Click(object sender, RoutedEventArgs e)
    {
        string? text = Dialogs.EditText("Liste blanche", "Domaines à ne jamais bloquer, un par ligne. Utile si un site ou un jeu ne fonctionne plus correctement.",
            App.AdBlock.ReadWhitelist(), multiline: true);
        if (text == null) return;
        App.AdBlock.WriteWhitelist(text);
        await ListsChangedAsync();
    }

    private void OpenHosts_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AdBlockService.HostsPath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { App.Toast(ex.Message, true); }
    }

    // ═════════ Anti pop-up ═════════
    private void WinAds_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (WinAdsToggle.IsChecked == true)
            {
                RegTweaks.Apply(PopupTweaks.WindowsAds, PopupTweaks.WindowsAdsValues);
                App.Toast("Suggestions et publicités de Windows désactivées (valeurs d'origine sauvegardées).");
            }
            else
            {
                RegTweaks.Restore(PopupTweaks.WindowsAds);
                App.Toast("Réglages Windows d'origine restaurés.");
            }
        }
        catch (Exception ex) { Log.Error("Réglages Windows", ex); App.Toast(ex.Message, true); }
        WinAdsToggle.IsChecked = RegTweaks.IsApplied(PopupTweaks.WindowsAds);
    }

    private void Browser_Click(object sender, RoutedEventArgs e)
    {
        if (!Admin.IsElevated)
        {
            App.Toast("Droits administrateur requis pour les stratégies des navigateurs.", true);
            BrowserToggle.IsChecked = RegTweaks.IsApplied(PopupTweaks.Browsers);
            return;
        }
        try
        {
            if (BrowserToggle.IsChecked == true)
            {
                RegTweaks.Apply(PopupTweaks.Browsers, PopupTweaks.BrowserValues);
                App.Toast("Stratégie appliquée à Chrome, Edge, Brave et Firefox. Redémarrez vos navigateurs.");
            }
            else
            {
                RegTweaks.Restore(PopupTweaks.Browsers);
                App.Toast("Stratégies des navigateurs retirées. Redémarrez vos navigateurs.");
            }
        }
        catch (Exception ex) { Log.Error("Stratégies navigateurs", ex); App.Toast(ex.Message, true); }
        BrowserToggle.IsChecked = RegTweaks.IsApplied(PopupTweaks.Browsers);
    }

    private void Guard_Click(object sender, RoutedEventArgs e)
    {
        Sec.GuardEnabled = GuardToggle.IsChecked == true;
        App.SaveSettings();
        App.Guard.SetRules(Sec.Rules);
        if (Sec.GuardEnabled)
        {
            App.Guard.Start();
            App.Toast(Sec.Rules.Count == 0 ? "Gardien activé. Ajoutez une règle pour qu'il agisse." : "Gardien de fenêtres activé.");
        }
        else
        {
            App.Guard.Stop();
            App.Toast("Gardien de fenêtres désactivé.");
        }
    }

    private void RefreshRules()
    {
        RulesControl.ItemsSource = null;
        RulesControl.ItemsSource = Sec.Rules;
    }

    private void RulesChanged()
    {
        App.SaveSettings();
        App.Guard.SetRules(Sec.Rules);
        RefreshRules();
    }

    private void RefreshBlocked()
    {
        NoBlocked.Visibility = App.Guard.BlockedLog.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BlockedTitle.Text = $"DERNIÈRES FENÊTRES FERMÉES ({App.Guard.BlockedCount})";
    }

    private void AddRule(PopupRule rule)
    {
        if (!PopupGuard.IsValid(rule))
        {
            App.Toast("Règle refusée : elle est trop large ou vise un processus système protégé.", true);
            return;
        }
        Sec.Rules.Add(rule);
        RulesChanged();
        App.Toast(Sec.GuardEnabled ? "Règle ajoutée." : "Règle ajoutée. Activez le gardien pour qu'elle s'applique.");
    }

    private void RuleFromWindow_Click(object sender, RoutedEventArgs e)
    {
        var win = Dialogs.Pick("Créer une règle depuis une fenêtre ouverte",
            "Choisissez la fenêtre indésirable (elle doit être ouverte en ce moment). Vous pourrez ensuite ajuster le texte du titre à surveiller.",
            PopupGuard.ListWindows());
        if (win == null) return;
        string? title = Dialogs.EditText("Texte du titre à surveiller",
            $"Processus : {win.Process}. Indiquez le texte que le titre doit contenir. Laissez vide pour fermer TOUTES les fenêtres de ce programme.", win.Title);
        if (title == null) return;
        AddRule(new PopupRule { Process = win.Process, TitleContains = title.Trim() });
    }

    private void RuleManual_Click(object sender, RoutedEventArgs e)
    {
        string? process = Dialogs.EditText("Nouvelle règle — processus", "Nom du processus sans « .exe » (exemple : monlogiciel). Laissez vide pour viser tous les programmes.", "");
        if (process == null) return;
        string? title = Dialogs.EditText("Nouvelle règle — titre", "Texte que le titre de la fenêtre doit contenir (3 caractères minimum si aucun processus n'est indiqué).", "");
        if (title == null) return;
        AddRule(new PopupRule { Process = process.Trim(), TitleContains = title.Trim() });
    }

    private void RuleToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PopupRule rule || sender is not ToggleButton t) return;
        rule.Enabled = t.IsChecked == true;
        App.SaveSettings();
        App.Guard.SetRules(Sec.Rules);
    }

    private void RuleDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PopupRule rule) return;
        Sec.Rules.Remove(rule);
        RulesChanged();
    }
}
