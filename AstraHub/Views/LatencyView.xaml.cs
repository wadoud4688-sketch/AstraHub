using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Views;

public partial class LatencyView : UserControl
{
    private readonly Dictionary<string, TextBlock> _current = new();
    private static LatencyOptions Opt => App.Settings.Latency;

    public LatencyView()
    {
        InitializeComponent();
        CompareHost.Content = new PerfCompare("latency", "mode Latency", p => p.Latency, () => App.Latency.IsActive,
            on => Task.Run(() => { if (on) App.Latency.Apply(); else App.Latency.Restore(); }));

        Add(AmdPanel, "FreeSyncOff", "Désactiver FreeSync / VRR", "Fréquence fixe : l'écran n'attend plus l'image suivante. L'écran clignote une seconde au changement.",
            () => Opt.FreeSyncOff, v => Opt.FreeSyncOff = v);
        Add(AmdPanel, "VsrOff", "Désactiver Virtual Super Resolution", "Supprime le rendu en définition supérieure remis à l'échelle par la carte.",
            () => Opt.VsrOff, v => Opt.VsrOff = v);
        Add(AmdPanel, "AntiLagOn", "Activer Radeon Anti-Lag", "Le pilote retient le processeur pour que l'image parte au plus près de votre dernière action. C'est le réglage qui réduit le plus la latence.",
            () => Opt.AntiLagOn, v => Opt.AntiLagOn = v);
        Add(AmdPanel, "VSyncOff", "Synchronisation verticale toujours désactivée", "Aucune attente du rafraîchissement de l'écran, même si le jeu la demande.",
            () => Opt.VSyncOff, v => Opt.VSyncOff = v);
        Add(AmdPanel, "EnhancedSyncOff", "Désactiver Enhanced Sync", "Évite la file d'images supplémentaire de ce mode.",
            () => Opt.EnhancedSyncOff, v => Opt.EnhancedSyncOff = v);
        Add(AmdPanel, "ChillOff", "Désactiver Radeon Chill", "Chill baisse le nombre d'images quand vous bougez peu, ce qui allonge le délai.",
            () => Opt.ChillOff, v => Opt.ChillOff = v);

        Add(WindowsPanel, "GameFocus", "Jeu prioritaire pendant la partie", "Le jeu passe devant tout le reste sur le processeur et n'est jamais bridé ; les applications de fond passent en retrait. Le traitement de vos clics et de l'image n'attend plus derrière elles. Rendu à la fin de la partie.",
            () => Opt.GameFocus, v => Opt.GameFocus = v);
        Add(WindowsPanel, "TimerResolution", "Minuteur de Windows à 0,5 ms en jeu", "Pendant la partie, Windows découpe le temps en tranches de 0,5 ms au lieu de 15,6 : limiteurs d'images et cadence plus précis, moins de délai entre l'entrée et l'image. Windows 11 : autorisation posée une fois, effective après un redémarrage.",
            () => Opt.TimerResolution, v => Opt.TimerResolution = v);
        Add(WindowsPanel, "UsbAwake", "Souris, clavier et manettes jamais en veille", "Désactive la veille sélective USB : un périphérique ne met plus quelques millisecondes à se réveiller après une pause.",
            () => Opt.UsbAwake, v => Opt.UsbAwake = v);
        Add(WindowsPanel, "NagleOff", "Réseau sans attente (Nagle désactivé)", "Les petits paquets partent tout de suite au lieu d'être regroupés. Utile pour les jeux en ligne qui passent par TCP (MMO, certains jeux de stratégie) ; sans effet sur ceux en UDP (la plupart des FPS). Complet après redémarrage.",
            () => Opt.NagleOff, v => Opt.NagleOff = v);
        Add(HardcorePanel, "HardcoreNoIdle", "Processeur jamais en veille en jeu", "Pendant la partie seulement, les cœurs du processeur n'ont plus le droit de s'endormir : aucun délai de réveil, latence système la plus basse et la plus stable. Contrepartie : consommation et chaleur bien plus élevées tant que la partie dure. Rendu à la fin de la partie.",
            () => Opt.HardcoreNoIdle, v => Opt.HardcoreNoIdle = v,
            () => Dialogs.Confirm("Mode hardcore Latency",
                "Processeur jamais en veille pendant vos parties :\n\n"
                + "• Gain : les cœurs ne s'endorment plus, donc plus aucun délai de réveil. C'est la latence système la plus basse et la plus régulière (gain de l'ordre de la fraction de milliseconde).\n"
                + "• Contrepartie : tant que la partie dure, le processeur consomme et chauffe nettement plus, même dans les menus. Ventilateurs plus bruyants, températures plus hautes ; à éviter sur un PC portable ou avec un refroidissement juste.\n"
                + "• Seulement pendant les parties : le repos normal du processeur revient à la fin de chaque partie, à la fermeture d'AstraHub, et au démarrage suivant si AstraHub s'est arrêté brutalement.\n\n"
                + "Le mode Latency doit être activé pour que ce réglage agisse.",
                "Activer le mode hardcore", danger: true));
        Add(WindowsPanel, "WindowsVrrOff", "Désactiver la fréquence variable de Windows", "Réglage « Fréquence de rafraîchissement variable » des paramètres graphiques.",
            () => Opt.WindowsVrrOff, v => Opt.WindowsVrrOff = v);
        Add(WindowsPanel, "WindowedOptimizations", "Optimisations des jeux fenêtrés", "Affichage direct (« flip ») pour les jeux DirectX 10/11 en fenêtre ou sans bordure.",
            () => Opt.WindowedOptimizations, v => Opt.WindowedOptimizations = v);
        Add(WindowsPanel, "MaxRefresh", "Fréquence d'affichage maximale", "Passe chaque écran à la fréquence la plus haute disponible pour sa définition.",
            () => Opt.MaxRefresh, v => Opt.MaxRefresh = v);
        Add(WindowsPanel, "Multimedia", "Planificateur multimédia", "Réserve processeur des tâches de fond à 10 % et réseau non bridé pendant le son (administrateur requis).",
            () => Opt.Multimedia, v => Opt.Multimedia = v);
        Add(WindowsPanel, "MouseAccelOff", "Désactiver l'accélération de la souris", "Mouvement 1:1. N'agit pas sur la latence, mais sur la régularité de la visée.",
            () => Opt.MouseAccelOff, v => Opt.MouseAccelOff = v);

        this.Bind<Action>(h => App.Latency.Changed += h, h => App.Latency.Changed -= h, () => Dispatcher.BeginInvoke(RefreshState));
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshState(); };
        RefreshState();
    }

    private void Add(Panel panel, string key, string title, string description, Func<bool> get, Action<bool> set, Func<bool>? confirmOn = null)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        toggle.Click += (_, _) =>
        {
            // Réglage à risque : il faut confirmer en connaissance de cause avant de l'activer.
            if (toggle.IsChecked == true && confirmOn != null && !confirmOn()) { toggle.IsChecked = false; return; }
            set(toggle.IsChecked == true);
            App.SaveSettings();
        };
        DockPanel.SetDock(toggle, Dock.Right);
        var current = new TextBlock { FontSize = 11.5, Foreground = (Brush)FindResource("Accent2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), Text = "Actuellement : …" };
        _current[key] = current;
        var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = description, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(current);
        var row = new DockPanel { Margin = new Thickness(0, 9, 0, 9) };
        row.Children.Add(toggle);
        row.Children.Add(text);
        panel.Children.Add(row);
    }

    private async void RefreshState()
    {
        bool on = App.Latency.IsActive;
        MainToggle.IsChecked = on;
        StateTitle.Text = on ? $"Mode latence minimale actif depuis le {App.Latency.ActiveSince:dd/MM à HH:mm}" : "Mode latence minimale désactivé";
        StateTitle.Foreground = on ? (Brush)FindResource("Accent2") : (Brush)FindResource("Text");
        var report = App.Latency.LastReport;
        ReportList.ItemsSource = report.ToList();
        NoReport.Visibility = report.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var (values, amd, status) = await Task.Run(() => (App.Latency.Current(), Amd.Available, Amd.Status));
            foreach (var (key, block) in _current)
            {
                string noun = key switch { "FreeSyncOff" => "FreeSync ", "VsrOff" => "VSR ", "AntiLagOn" => "Anti-Lag ", "EnhancedSyncOff" => "Enhanced Sync ", "ChillOff" => "Chill ", _ => "" };
                string v = values.TryGetValue(key, out string? found) ? found : "inconnu";
                block.Text = "Actuellement : " + (v.Contains(" : ") ? v : noun + v);
            }
            AmdSub.Text = amd
                ? "Mêmes réglages que dans AMD Software: Adrenalin, écrits directement dans le pilote."
                : $"Indisponible sur ce PC ({status}) : ces réglages seront ignorés.";
        }
        catch (Exception e) { Log.Error("État latence", e); }
    }

    private async void MainToggle_Click(object sender, RoutedEventArgs e)
    {
        bool wanted = MainToggle.IsChecked == true;
        MainToggle.IsEnabled = false;
        StateTitle.Text = wanted ? "Activation en cours…" : "Restauration des réglages d'origine…";
        try
        {
            var report = wanted ? await Task.Run(() => App.Latency.Apply()) : await Task.Run(() => App.Latency.Restore());
            bool problem = report.Any(l => l.Contains('✗'));
            App.Toast(problem ? "Mode latence : certains réglages ont été refusés, voir le rapport."
                : wanted ? "Mode latence minimale activé." : "Mode latence désactivé : réglages d'origine restaurés.", problem);
        }
        catch (Exception ex)
        {
            Log.Error("Mode latence", ex);
            App.Toast("Mode latence : " + ex.Message, true);
        }
        finally
        {
            MainToggle.IsEnabled = true;
            RefreshState();
        }
    }
}
