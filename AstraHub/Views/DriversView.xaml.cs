using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class DriversView : UserControl
{
    private (string Vendor, string Url)? _gpuSite;
    private bool _busy;

    public DriversView()
    {
        InitializeComponent();
        AutoToggle.IsChecked = App.Settings.Drivers.AutoInstall;
        this.Bind<Action>(h => App.Drivers.Changed += h, h => App.Drivers.Changed -= h, () => Dispatcher.BeginInvoke(ShowUpdates));
        IsVisibleChanged += (_, _) => { if (IsVisible) { ShowUpdates(); RefreshAuto(); } };
        Loaded += async (_, _) => await LoadInstalledAsync();
        ShowUpdates();
        RefreshAuto();
    }

    // ───────────── Pilotes installés ─────────────
    private async Task LoadInstalledAsync()
    {
        var drivers = await Task.Run(DriverService.Installed);
        InstalledTitle.Text = $"Pilotes installés ({drivers.Count})";
        InstalledPanel.Children.Clear();
        foreach (var group in drivers.GroupBy(d => d.Category))
        {
            InstalledPanel.Children.Add(new TextBlock { Text = group.Key.ToUpper(), Style = (Style)FindResource("Label"), Margin = new Thickness(0, 14, 0, 4) });
            foreach (var d in group)
            {
                var version = new TextBlock { Text = d.Version + (d.Date is DateTime date ? $"  ·  {date:dd/MM/yyyy}" : ""), Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                DockPanel.SetDock(version, Dock.Right);
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                row.Children.Add(version);
                var text = new StackPanel { Orientation = Orientation.Horizontal };
                text.Children.Add(new TextBlock { Text = d.Device, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = "   " + d.Provider, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(text);
                InstalledPanel.Children.Add(row);
            }
        }

        var gpu = drivers.Where(d => d.Category == "Carte graphique").OrderByDescending(d => d.Date).FirstOrDefault();
        string gpuName = gpu?.Device ?? App.Sys.GpuName;
        _gpuSite = DriverService.GpuVendorPage(gpuName);
        bool amdChecked = AmdSite.ProductPage(gpuName) != null;
        GpuBox.Visibility = gpuName.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        GpuTitle.Text = gpuName.Length > 0 ? gpuName : "Carte graphique";
        string installed = gpu != null ? $"Pilote installé : {gpu.Version}" + (gpu.Date is DateTime d2 ? $" du {d2:dd/MM/yyyy}" : "") + (AmdSite.InstalledVersion(gpuName) is Version v ? $" (AMD Software {v})" : "") + ". " : "";
        GpuText.Text = installed + (amdChecked
            ? "La recherche interroge la page officielle AMD de ce modèle et propose toute version plus récente, en signalant les versions « Optional » (non certifiées)."
            : "Pour cette carte, AstraHub ne sait pas lire le site du fabricant : la recherche se limite à Windows Update et au catalogue Microsoft. Le bouton ci-contre ouvre la page officielle.");
        GpuButton.Visibility = _gpuSite != null ? Visibility.Visible : Visibility.Collapsed;
        if (_gpuSite != null) GpuButton.Content = $"Page officielle des pilotes {_gpuSite.Value.Vendor}";
    }

    private void GpuSite_Click(object sender, RoutedEventArgs e)
    {
        if (_gpuSite != null) Admin.OpenInBackground(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), _gpuSite.Value.Url, null);
    }

    // ───────────── Recherche ─────────────
    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "Recherche…");
        try
        {
            UpdatesState.Text = "1/2 — Windows Update…";
            try { await App.Drivers.SearchAsync(); }
            catch (Exception ex) { Log.Error("Recherche Windows Update", ex); App.Toast("Windows Update n'a pas répondu : " + ex.Message, true); }
            UpdatesState.Text = "2/2 — Recherche approfondie : catalogue Microsoft et site du fabricant…";
            await App.Drivers.DeepSearchAsync(step => Dispatcher.BeginInvoke(() => UpdatesState.Text = "2/2 — " + step));
            int n = App.Drivers.AllUpdates.Count;
            App.Toast(n == 0 ? "Aucun pilote plus récent trouvé, ni chez Windows Update, ni dans le catalogue Microsoft, ni sur le site du fabricant."
                : $"{n} pilote{(n > 1 ? "s" : "")} plus récent{(n > 1 ? "s" : "")} trouvé{(n > 1 ? "s" : "")}.");
        }
        catch (Exception ex)
        {
            Log.Error("Recherche de pilotes", ex);
            App.Toast("Recherche impossible : " + ex.Message, true);
        }
        finally { SetBusy(false, null); ShowUpdates(); }
    }

    private void SetBusy(bool busy, string? label)
    {
        _busy = busy;
        SearchButton.IsEnabled = !busy;
        SearchButton.Content = busy ? label : "Rechercher les mises à jour";
        UpdatesPanel.IsEnabled = !busy;
        InstallAllButton.IsEnabled = !busy;
    }

    private Border Badge(string text, string colorKey)
    {
        var color = ((SolidColorBrush)FindResource(colorKey)).Color;
        return new Border
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(color) { Opacity = 0.15 },
            Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(color) }
        };
    }

    private static bool IsExternal(DriverUpdate u) => u.Source != DriverUpdate.WindowsUpdate;
    /// <summary>Installable en lot sans avertissement particulier : stable, et pas un installateur de fabricant à suivre à la main.</summary>
    private static bool Batchable(DriverUpdate u) => !u.Unstable && u.Source != DriverUpdate.Amd && (IsExternal(u) || !u.Optional);

    private void ShowUpdates()
    {
        var updates = App.Drivers.AllUpdates;
        RebootBox.Visibility = App.Drivers.RebootPending ? Visibility.Visible : Visibility.Collapsed;
        UpdatesPanel.Children.Clear();
        if (App.Drivers.LastSearch is not DateTime when) return;
        UpdatesTitle.Text = updates.Count == 0 ? "Mises à jour disponibles" : $"Mises à jour disponibles ({updates.Count})";
        UpdatesState.Text = updates.Count == 0
            ? $"Aucun pilote plus récent trouvé (recherche de {when:HH:mm} : Windows Update, catalogue Microsoft, site du fabricant)."
            : $"Recherche de {when:HH:mm}." + (Admin.IsElevated ? "" : " Installation indisponible en mode limité : relancez AstraHub en administrateur.");
        InstallAllButton.Visibility = updates.Count(Batchable) > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var u in updates)
        {
            var install = new Button { Style = (Style)FindResource(u.Unstable ? "GhostButton" : "PrimaryButton"), Content = u.Source == DriverUpdate.Amd ? "Télécharger" : "Installer", Padding = new Thickness(16, 6, 16, 6), VerticalAlignment = VerticalAlignment.Center, IsEnabled = Admin.IsElevated };
            System.Windows.Automation.AutomationProperties.SetAutomationId(install, "Install_" + u.Id);
            install.Click += async (_, _) => await InstallAsync(new[] { u });
            DockPanel.SetDock(install, Dock.Right);

            var title = new StackPanel { Orientation = Orientation.Horizontal };
            title.Children.Add(new TextBlock { Text = IsExternal(u) && u.Source != DriverUpdate.Amd ? u.Device : u.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 430 });
            title.Children.Add(Badge(u.Source.ToUpper(), u.Source == DriverUpdate.WindowsUpdate ? "Accent2" : "Accent"));
            if (u.Unstable) title.Children.Add(Badge(u.Source == DriverUpdate.Amd ? "OPTIONAL — NON CERTIFIÉE" : "BÊTA / PRÉVERSION", "Bad"));
            else if (u.Optional && !IsExternal(u)) title.Children.Add(Badge("FACULTATIF", "Warn"));
            else title.Children.Add(Badge("STABLE", "Good"));

            string details = IsExternal(u)
                ? string.Join("  ·  ", new[] { $"installé {u.CurrentVersion} → {u.NewVersion}", u.Date?.ToString("d MMM yyyy") ?? "", u.Size > 0 ? Fmt.Bytes(u.Size) : "", u.Source == DriverUpdate.Amd ? "" : u.Title }.Where(s => s.Length > 0))
                : u.Details + (u.MayReboot ? "  ·  redémarrage possible" : "");
            var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            text.Children.Add(title);
            text.Children.Add(new TextBlock { Text = details, Style = (Style)FindResource("Dim"), FontSize = 11.5 });
            string? note = u.Unstable && u.Source == DriverUpdate.Amd ? "Version « Optional » d'AMD : pas encore certifiée, elle peut être instable."
                : u.Unstable ? "Version non définitive : elle peut être instable."
                : u.Source == DriverUpdate.Catalog ? "Trouvé par recherche approfondie : publié par le fabricant chez Microsoft, mais pas encore proposé à ce PC par Windows Update."
                : u.Optional ? "Windows ne l'installe pas de lui-même : à réserver au cas où ce composant pose un problème." : null;
            if (note != null) text.Children.Add(new TextBlock { Text = note, FontSize = 11.5, Foreground = (Brush)FindResource(u.Unstable ? "Bad" : "Warn"), TextWrapping = TextWrapping.Wrap });

            var row = new DockPanel { Margin = new Thickness(0, 9, 0, 9) };
            row.Children.Add(install);
            row.Children.Add(text);
            UpdatesPanel.Children.Add(row);
        }
    }

    // ───────────── Installation ─────────────
    private async void InstallAll_Click(object sender, RoutedEventArgs e) => await InstallAsync(App.Drivers.AllUpdates.Where(Batchable).ToList());

    /// <summary>Confirmation explicite, avec avertissement pour tout ce qui n'est pas une version stable proposée d'office, puis installation.</summary>
    private async Task InstallAsync(IReadOnlyList<DriverUpdate> updates)
    {
        if (_busy || updates.Count == 0) return;
        if (!Admin.IsElevated) { App.Toast("Droits administrateur requis pour installer un pilote.", true); return; }

        var message = new System.Text.StringBuilder();
        message.AppendLine(updates.Count == 1 ? "Installer ce pilote ?" : $"Installer ces {updates.Count} pilotes ?");
        foreach (var u in updates) message.AppendLine("• " + (IsExternal(u) ? $"{u.Device} : {u.CurrentVersion} → {u.NewVersion} ({u.Source})" : u.Title));
        bool risky = false;
        if (updates.Any(u => u.Unstable && u.Source == DriverUpdate.Amd))
        {
            risky = true;
            message.AppendLine().AppendLine("ATTENTION — VERSION « OPTIONAL » D'AMD : elle n'est pas certifiée WHQL, c'est l'équivalent d'une bêta. Elle peut provoquer des plantages, des écrans noirs ou des pertes de performances.");
        }
        if (updates.Any(u => u.Unstable && u.Source != DriverUpdate.Amd))
        {
            risky = true;
            message.AppendLine().AppendLine("ATTENTION — VERSION BÊTA OU PRÉVERSION : ce pilote n'est pas une version définitive. Il peut provoquer des plantages, des écrans noirs ou des pertes de performances.");
        }
        if (updates.Any(u => u.Source == DriverUpdate.Catalog))
        {
            risky = true;
            message.AppendLine().AppendLine("RECHERCHE APPROFONDIE : ce pilote vient du catalogue Microsoft Update, où le fabricant l'a publié, mais Windows Update ne le propose pas encore à ce PC. AstraHub a vérifié que le paquet déclare bien ce composant et ce Windows, et contrôlera son empreinte ; Windows garde le dernier mot à l'installation.");
        }
        if (updates.Any(u => u.Optional && !IsExternal(u)))
        {
            risky = true;
            message.AppendLine().AppendLine("PILOTE FACULTATIF : Windows ne l'installe pas de lui-même. Il peut être plus ancien que votre pilote actuel, ou viser un problème précis.");
        }
        if (updates.Any(u => u.Source == DriverUpdate.Amd))
            message.AppendLine().AppendLine("L'installateur officiel AMD (plusieurs centaines de Mo) sera téléchargé depuis drivers.amd.com, sa signature vérifiée, puis ouvert : c'est lui qui installe le pilote.");
        foreach (var u in updates.Where(u => !u.EulaAccepted && u.EulaText.Length > 0))
            message.AppendLine().AppendLine($"Contrat de licence de « {u.Title} » (accepté si vous confirmez) :").AppendLine(u.EulaText.Length > 900 ? u.EulaText[..900] + "…" : u.EulaText);
        message.AppendLine().Append("Un redémarrage peut être nécessaire. En cas de souci, un pilote se rétablit dans le Gestionnaire de périphériques (Propriétés du composant → Pilote → Restaurer le pilote).");
        if (!Dialogs.Confirm(risky ? "Installation d'un pilote : à lire avant de confirmer" : "Installation de pilotes", message.ToString(), risky ? "Installer quand même" : "Installer", danger: risky)) return;

        SetBusy(true, "Installation…");
        var lines = new List<string>();
        bool success = true;
        void Step(string s) => Dispatcher.BeginInvoke(() => UpdatesState.Text = s);
        try
        {
            var fromWindowsUpdate = updates.Where(u => !IsExternal(u)).Select(u => u.Id).ToList();
            if (fromWindowsUpdate.Count > 0)
            {
                var result = await App.Drivers.InstallAsync(fromWindowsUpdate, Step);
                lines.AddRange(result.Lines); success &= result.Success;
            }
            foreach (var u in updates.Where(IsExternal))
            {
                var result = await App.Drivers.InstallExternalAsync(u, Step);
                lines.AddRange(result.Lines); success &= result.Success;
            }
            App.Toast(string.Join("  ", lines), !success);
        }
        catch (Exception ex)
        {
            Log.Error("Installation de pilotes", ex);
            App.Toast("Installation impossible : " + ex.Message, true);
        }
        finally { SetBusy(false, null); ShowUpdates(); _ = LoadInstalledAsync(); }
    }

    // ───────────── Mode automatique ─────────────
    private void RefreshAuto()
    {
        var o = App.Settings.Drivers;
        AutoToggle.IsChecked = o.AutoInstall;
        AutoState.Text = !o.AutoInstall ? "" : !Admin.IsElevated ? "Activé, mais inactif en mode limité (droits administrateur requis)."
            : o.LastAutoCheck.Year > 2000 ? $"Activé — dernière vérification le {o.LastAutoCheck:dd/MM à HH:mm}." : "Activé — première vérification en cours ou au prochain démarrage.";
    }

    private async void AutoToggle_Click(object sender, RoutedEventArgs e)
    {
        bool wanted = AutoToggle.IsChecked == true;
        if (wanted && !Dialogs.Confirm("Installation automatique des pilotes",
                "AstraHub installera seul, sans vous demander, les mises à jour de pilotes stables que Windows Update sélectionne d'office.\n\nLes versions bêta, les pilotes facultatifs et ceux trouvés par recherche approfondie (catalogue Microsoft, site du fabricant) resteront soumis à votre accord. Un pilote, même stable, peut modifier le comportement d'un composant ; un redémarrage peut être demandé.",
                "Activer"))
        {
            AutoToggle.IsChecked = false;
            return;
        }
        App.Settings.Drivers.AutoInstall = wanted;
        App.SaveSettings();
        RefreshAuto();
        if (wanted) await App.RunDriverAutoUpdateAsync();
        RefreshAuto();
    }
}
