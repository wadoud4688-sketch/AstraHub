using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class BoostView : UserControl
{
    private BoostOptions Opt => App.Settings.Boost;

    public BoostView()
    {
        InitializeComponent();
        CompareHost.Content = new PerfCompare("boost", "Super Boost", p => p.Boost, () => App.Boost.IsActive,
            on => Task.Run(() => { if (on) App.Boost.Apply(); else App.Boost.Restore(); }));
        AddOption("Jeu prioritaire", "Pendant la partie, le jeu passe en priorité haute et Windows ne bride jamais ses threads (même en Alt+Tab). Rendu à la fin de la partie.",
            () => Opt.GameFocus, v => Opt.GameFocus = v);
        AddOption("Applications de fond en retrait", "Pendant la partie, navigateur, launchers et utilitaires passent en priorité basse et en mode efficacité : ils ne volent plus de temps processeur au jeu (meilleurs 1 % low). Jamais touchés : système, audio, voix (Discord…), streaming (OBS), anti-triche, Steam.",
            () => Opt.BackgroundEco, v => Opt.BackgroundEco = v);
        AddOption("Mémoire en attente vidée en jeu", "Si la mémoire libre passe sous 1 Go en pleine partie, le cache « en attente » est vidé d'un coup au lieu d'être recyclé page par page (saccades). Administrateur requis.",
            () => Opt.StandbyPurge, v => Opt.StandbyPurge = v);
        AddOption("Plan d'alimentation « AstraHub Super Boost »", "Processeur jamais ralenti (état minimal 100 %), aucun cœur mis en veille, boost agressif, lien PCIe de la carte graphique sans économie. Copie temporaire de « Performances élevées » ; le plan d'origine revient ensuite.",
            () => Opt.PowerPlan, v => Opt.PowerPlan = v);
        AddOption("Mode Jeu de Windows", "Priorise le jeu et suspend les mises à jour de pilotes et notifications de redémarrage.",
            () => Opt.GameMode, v => Opt.GameMode = v);
        AddOption("Couper l'enregistrement en arrière-plan", "Désactive la capture Game DVR de la Xbox Game Bar pendant le boost.",
            () => Opt.DisableGameDvr, v => Opt.DisableGameDvr = v);
        AddOption("Préférence GPU hautes performances", "Demande à Windows d'utiliser la carte graphique dédiée pour les jeux de la bibliothèque. Utile surtout sur les PC à deux cartes graphiques (portables).",
            () => Opt.GpuPreference, v => Opt.GpuPreference = v);
        AddOption("Libérer la RAM", "Réduit la mémoire des processus non essentiels à l'activation.",
            () => Opt.FreeRam, v => Opt.FreeRam = v);
        AddOption("Arrêter les services non essentiels", "Arrêt temporaire des services de la liste ci-contre (administrateur requis).",
            () => Opt.StopServices, v => Opt.StopServices = v);
        AddOption("Fermer les applications d'arrière-plan", "Ferme les applications de la liste ci-contre.",
            () => Opt.CloseApps, v => Opt.CloseApps = v);
        AddOption("Garder le Super Boost actif après la fermeture d'AstraHub", "Le boost reste en place, même après un redémarrage de Windows, jusqu'à ce que vous le désactiviez ici. Désactivé : tout est restauré quand vous quittez AstraHub.",
            () => Opt.KeepAfterExit, v => Opt.KeepAfterExit = v);
        AddOption("Relancer les applications à la fin", "Redémarre les applications fermées quand le boost est désactivé.",
            () => Opt.RelaunchApps, v => Opt.RelaunchApps = v);

        this.Bind<Action>(h => App.Boost.Changed += h, h => App.Boost.Changed -= h, () => Dispatcher.BeginInvoke(RefreshState));
        this.Bind<Action>(h => App.GameBoost.Changed += h, h => App.GameBoost.Changed -= h, () => Dispatcher.BeginInvoke(RefreshState));
        IsVisibleChanged += (_, _) => { if (IsVisible) { RefreshState(); RefreshLists(); RefreshHardcore(); } };
        RefreshState();
        RefreshLists();
        RefreshHardcore();
    }

    private void AddOption(string title, string description, Func<bool> get, Action<bool> set)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = get() };
        toggle.Click += (_, _) => { set(toggle.IsChecked == true); App.SaveSettings(); };
        DockPanel.SetDock(toggle, Dock.Right);
        var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = description, Style = (Style)FindResource("Dim"), FontSize = 11.5 });
        var row = new DockPanel { Margin = new Thickness(0, 9, 0, 9) };
        row.Children.Add(toggle);
        row.Children.Add(text);
        OptionsPanel.Children.Add(row);
    }

    private void RefreshState()
    {
        bool on = App.Boost.IsActive;
        MainToggle.IsChecked = on;
        StateTitle.Text = on ? $"Super Boost actif depuis {App.Boost.ActiveSince:HH:mm}" : "Super Boost désactivé";
        StateTitle.Foreground = on ? (Brush)FindResource("Accent2") : (Brush)FindResource("Text");
        var report = App.Boost.LastReport.ToList();
        if (on) report.Add("Partie en cours : " + (App.GameBoost.Status.Length > 0 ? App.GameBoost.Status : "aucun jeu détecté pour l'instant"));
        ReportList.ItemsSource = report;
        NoReport.Visibility = report.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ───────────── Mode hardcore ─────────────
    private void RefreshHardcore()
    {
        bool requested = HardcoreMode.Requested;
        bool? running = HardcoreMode.RunningNow;
        HardcoreToggle.IsChecked = requested;
        HardcoreState.Text = HardcoreMode.Describe(WasChangedByUs);
        // Redémarrage utile quand l'état réel ne correspond pas encore à ce qui est demandé.
        bool pending = running != null && (requested ? running == true : running == false && WasChangedByUs);
        HardcoreRestart.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Annulé dans cette session : le redémarrage rétablira la protection.</summary>
    private bool WasChangedByUs;

    private void HardcoreToggle_Click(object sender, RoutedEventArgs e)
    {
        bool want = HardcoreToggle.IsChecked == true;
        try
        {
            if (want)
            {
                bool ok = Dialogs.Confirm("Mode hardcore",
                    "Couper l'intégrité de la mémoire (isolation du noyau) de Windows :\n\n"
                    + "• Gain : souvent quelques % de FPS, parfois jusqu'à environ 10 % dans les jeux limités par le processeur. "
                    + "Faible ou nul si le jeu est limité par la carte graphique.\n"
                    + "• Contrepartie : Windows ne bloque plus certains logiciels malveillants qui visent le noyau ni les pilotes "
                    + "vulnérables connus. La Sécurité Windows signalera que la protection est désactivée.\n"
                    + "• Certains anti-triches peuvent exiger cette protection : si un jeu refuse de se lancer, désactivez ce mode.\n"
                    + "• Un redémarrage est nécessaire maintenant, et de nouveau pour revenir en arrière.\n\n"
                    + "La valeur d'origine est sauvegardée et remise à l'identique quand vous désactivez ce mode.",
                    "Couper la protection", danger: true);
                if (!ok) { HardcoreToggle.IsChecked = false; return; }
                App.Toast(HardcoreMode.Enable() + " Redémarrez Windows pour l'appliquer.");
            }
            else
            {
                App.Toast(HardcoreMode.Disable() + " Redémarrez Windows pour l'appliquer.");
                WasChangedByUs = true;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Mode hardcore", ex);
            App.Toast("Mode hardcore impossible : " + ex.Message, true);
        }
        RefreshHardcore();
    }

    private void HardcoreRestart_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm("Redémarrer Windows", "Windows va redémarrer dans 10 secondes. Enregistrez votre travail en cours.", "Redémarrer")) return;
        try { HardcoreMode.RestartWindows(); }
        catch (Exception ex) { App.Toast("Redémarrage impossible : " + ex.Message, true); }
    }

    private async void RefreshLists()
    {
        ServicesList.ItemsSource = null;
        ServicesList.ItemsSource = Opt.Services;
        AppsList.ItemsSource = null;
        AppsList.ItemsSource = Opt.Apps;
        // État lu hors du fil d'interface, et un seul parcours des processus pour toute la liste (au lieu d'un par
        // application) : l'onglet ne se fige plus à l'affichage. Le texte de chaque ligne se met à jour tout seul.
        var services = Opt.Services.ToList();
        var apps = Opt.Apps.ToList();
        try
        {
            var (serviceInfo, appInfo) = await Task.Run(() =>
            {
                var s = services.Select(x =>
                {
                    uint? state = ServiceControl.State(x.Name);
                    return state == null ? "Service absent sur ce PC"
                        : $"{ServiceControl.DisplayName(x.Name)} — {(state == Native.SERVICE_RUNNING ? "en cours" : "arrêté")}";
                }).ToList();
                var running = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in System.Diagnostics.Process.GetProcesses())
                    using (p) { try { running[p.ProcessName] = running.GetValueOrDefault(p.ProcessName) + 1; } catch { } }
                var a = apps.Select(x => running.GetValueOrDefault(Path.GetFileNameWithoutExtension(x.Name)) is int n && n > 0
                    ? $"en cours ({n} processus)" : "pas en cours d'exécution").ToList();
                return (s, a);
            });
            for (int i = 0; i < services.Count; i++) services[i].Info = serviceInfo[i];
            for (int i = 0; i < apps.Count; i++) apps[i].Info = appInfo[i];
        }
        catch (Exception e) { Log.Error("Super Boost / état des listes", e); }
    }

    private async void MainToggle_Click(object sender, RoutedEventArgs e)
    {
        bool wanted = MainToggle.IsChecked == true;
        MainToggle.IsEnabled = false;
        StateTitle.Text = wanted ? "Activation en cours…" : "Restauration des réglages d'origine…";
        try
        {
            if (wanted) await Task.Run(() => App.Boost.Apply());
            else await Task.Run(() => App.Boost.Restore());
            App.Toast(wanted ? "Super Boost activé." : "Super Boost désactivé : réglages d'origine restaurés.");
        }
        catch (Exception ex)
        {
            Log.Error("Super Boost", ex);
            App.Toast("Super Boost : " + ex.Message, true);
        }
        finally
        {
            MainToggle.IsEnabled = true;
            RefreshState();
            RefreshLists();
        }
    }

    // ───────────── Listes services / applications ─────────────
    private static bool IsServiceRow(object sender)
    {
        DependencyObject? d = sender as DependencyObject;
        while (d != null && d is not ItemsControl) d = VisualTreeHelper.GetParent(d);
        return (d as ItemsControl)?.Tag as string == "svc";
    }

    private void ItemToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NamedToggle item || sender is not ToggleButton t) return;
        item.Enabled = t.IsChecked == true;
        App.SaveSettings();
    }

    private void ItemRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NamedToggle item) return;
        if (IsServiceRow(sender)) Opt.Services.Remove(item); else Opt.Apps.Remove(item);
        App.SaveSettings();
        RefreshLists();
    }

    private void AddService_Click(object sender, RoutedEventArgs e)
    {
        string? name = Dialogs.EditText("Ajouter un service",
            "Nom court du service (colonne « Nom » de services.msc, par exemple : Spooler). N'ajoutez que des services dont vous connaissez le rôle.", "");
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (ServiceControl.State(name) == null) { App.Toast($"Le service « {name} » n'existe pas sur ce PC.", true); return; }
        if (Opt.Services.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        Opt.Services.Add(new NamedToggle { Name = name, Enabled = true });
        App.SaveSettings();
        RefreshLists();
    }

    private void AddApp_Click(object sender, RoutedEventArgs e)
    {
        string? name = Dialogs.EditText("Ajouter une application", "Nom du processus tel qu'affiché dans le Gestionnaire des tâches (exemple : Discord).", "");
        name = Path.GetFileNameWithoutExtension(name?.Trim() ?? "");
        if (name.Length == 0) return;
        if (RamCleaner.Critical.Contains(name) || name.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            App.Toast("Ce processus système ne peut pas être ajouté.", true);
            return;
        }
        if (Opt.Apps.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
        Opt.Apps.Add(new NamedToggle { Name = name, Enabled = true });
        App.SaveSettings();
        RefreshLists();
    }
}
