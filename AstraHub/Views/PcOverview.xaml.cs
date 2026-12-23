using System.Windows;
using System.Windows.Controls;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>Vue d'ensemble du Monitoring : jauges du processeur, de la mémoire et de la carte graphique, alimentation, disques.</summary>
public partial class PcOverview : UserControl
{
    /// <summary>Une jauge a été cliquée : ouvrir sa page (« cpu », « gpu », « ram »).</summary>
    internal event Action<string>? Opened;

    public PcOverview()
    {
        InitializeComponent();
        string cpu = App.Sys.CpuName, gpu = App.Sys.GpuName;
        CpuSub.Text = $"{Environment.ProcessorCount} cœurs logiques";
        CpuSub.ToolTip = cpu;
        GpuSub.Text = gpu.Length > 0 ? gpu : "Carte graphique";
        GpuSub.ToolTip = gpu;
        CleanHost.Content = RamCleanup.SmallButton();
        this.BindVisible<Action<SystemMonitor.Snapshot>>(h => App.Sys.Updated += h, h => App.Sys.Updated -= h, s => Dispatcher.BeginInvoke(() => OnStats(s)));
        this.BindVisible<Action<DiskMonitor.Snapshot>>(h => App.Disk.Updated += h, h => App.Disk.Updated -= h, s => Dispatcher.BeginInvoke(() => OnDisks(s)));
        this.BindVisible<Action<PowerMonitor.Snapshot>>(h => App.Power.Updated += h, h => App.Power.Updated -= h, s => Dispatcher.BeginInvoke(() => OnPower(s)));
        this.BindVisible<Action<PcMonitor.Snapshot>>(h => App.Pc.Updated += h, h => App.Pc.Updated -= h, s => Dispatcher.BeginInvoke(() => OnDetail(s)));
        OnDisks(App.Disk.Last);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            // Ce qui vient d'être mesuré sur les autres pages de l'onglet : les petites courbes ne repartent pas de rien.
            var recent = new List<(long At, double Value)>();
            foreach (var (history, spark) in new[] { (App.Pc.CpuLoad, CpuSpark), (App.Pc.MemoryLoad, RamSpark), (App.Pc.GpuLoad, GpuSpark) })
            {
                history.Copy(Environment.TickCount64 - 60_000, recent);
                if (recent.Count > 1) spark.Fill(recent.Select(p => p.Value));
            }
            // Dernières valeurs connues tout de suite, sans attendre la prochaine seconde.
            OnDisks(App.Disk.Last);
            if (App.Power.Last.Known) OnPower(App.Power.Last);
            if (App.Pc.Last is { } s) OnDetail(s);
        };
    }

    private void Gauge_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Opened?.Invoke((string)((FrameworkElement)sender).Tag);

    private void OnStats(SystemMonitor.Snapshot s)
    {
        CpuSpark.Push(s.Cpu);
        RamSpark.Push(s.RamPercent);
        GpuSpark.Push(s.Gpu ?? 0);
        if (!IsVisible) return;
        CpuGauge.AnimateTo(s.Cpu);
        CpuValue.Text = $"{s.Cpu:0}";
        RamGauge.AnimateTo(s.RamPercent);
        RamValue.Text = $"{s.RamPercent:0}";
        RamSub.Text = $"{Fmt.Bytes(s.RamUsed)} sur {Fmt.Bytes(s.RamTotal)}";
        if (s.Gpu is double g)
        {
            GpuGauge.AnimateTo(g);
            GpuValue.Text = $"{g:0}";
        }
        else
        {
            GpuValue.Text = "N/D";
            GpuSub.Text = "Compteurs GPU indisponibles (pilote WDDM 2.0+ requis)";
        }
    }

    /// <summary>Température et fréquence sous le nom, quand le PC les donne.</summary>
    private void OnDetail(PcMonitor.Snapshot s)
    {
        static string Join(params string?[] parts) => string.Join("  ·  ", parts.Where(p => p != null));
        CpuLive.Text = Join(s.Cpu.Temp is double t ? $"{t:0} °C" : null, s.Cpu.Mhz > 0 ? MonitoringSection.Ghz(s.Cpu.Mhz) : null);
        if (s.MainGpu?.Reading is { } g)
            GpuLive.Text = Join(g.Temp is double h ? $"{h:0} °C" : null, g.Clock is int mhz ? MonitoringSection.Ghz(mhz) : null);
    }

    // ───────────── Consommation électrique ─────────────
    private static PowerOptions PowerOpt => App.Settings.Power;
    private bool _powerLoading;

    private void BuildPowerSettings()
    {
        _powerLoading = true;
        foreach (int w in new[] { 0, 400, 450, 500, 550, 600, 650, 700, 750, 800, 850, 1000, 1200, 1300, 1500, 1600 })
            PsuCombo.Items.Add(new ComboBoxItem { Content = w == 0 ? "Non renseignée" : w + " W", Tag = w });
        foreach (var (id, name) in new[] { ("standard", "80+ / inconnue"), ("bronze", "80+ Bronze"), ("silver", "80+ Silver"), ("gold", "80+ Gold"), ("platinum", "80+ Platinum"), ("titanium", "80+ Titanium") })
            RatingCombo.Items.Add(new ComboBoxItem { Content = name, Tag = id });
        PsuCombo.SelectedItem = PsuCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == PowerOpt.PsuWatts) ?? PsuCombo.Items[0];
        RatingCombo.SelectedItem = RatingCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == PowerOpt.Rating) ?? RatingCombo.Items[0];
        PriceBox.Text = PowerOpt.PricePerKwh.ToString("0.00##", System.Globalization.CultureInfo.CurrentCulture);
        _powerLoading = false;
    }

    private void PowerSettings_Click(object sender, RoutedEventArgs e)
    {
        if (PsuCombo.Items.Count == 0) BuildPowerSettings();
        PowerSettings.Visibility = PowerSettings.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Psu_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_powerLoading || PsuCombo.SelectedItem is not ComboBoxItem psu || RatingCombo.SelectedItem is not ComboBoxItem rating) return;
        PowerOpt.PsuWatts = (int)psu.Tag;
        PowerOpt.Rating = (string)rating.Tag;
        App.SaveSettings();
        OnPower(App.Power.Last);
    }

    private void Price_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(PriceBox.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double price) && price is >= 0 and < 5)
        {
            PowerOpt.PricePerKwh = price;
            App.SaveSettings();
        }
        else App.Toast("Prix du kWh illisible (exemple : 0,20).", true);
        OnPower(App.Power.Last);
    }

    public void OnPower(PowerMonitor.Snapshot s)
    {
        bool known = s.Known;
        int psu = s.Battery == null ? PowerOpt.PsuWatts : 0;
        double scale = psu > 0 ? psu : s.Battery != null ? 120 : 600;   // sans puissance connue : échelle fixe de la jauge
        if (known) PowerSpark.Push(100 * s.Load / scale);
        if (!IsVisible) return;
        PowerCpu.Text = s.Cpu is double c ? $"{c:0} W" : "N/D";
        PowerCpuSub.Text = s.Cpu != null ? "mesuré" : known ? "pas de compteur" : "lecture…";
        PowerGpu.Text = s.Gpu is double g ? $"{g:0} W" : s.HasGpu ? "N/D" : "—";
        PowerGpuSub.Text = s.Gpu != null ? s.GpuBoard ? "mesuré" : "mesuré (puce seule)" : s.HasGpu ? "non mesurable ici" : known ? "pas de carte dédiée" : "";
        PowerRest.Text = s.Battery == null ? $"≈ {s.Rest:0} W" : "compris";
        if (!known) { PowerValue.Text = "—"; return; }
        PowerGauge.AnimateTo(100 * s.Load / scale);
        PowerValue.Text = s.LoadText;
        string peak = App.Power.Peak > 0 ? $" · pic vu {App.Power.Peak:0} W" : "";
        PowerSub.Text = s.Battery != null ? "total mesuré sur la batterie"
            : !s.Complete ? "mesure partielle : " + (s.Cpu == null ? "processeur" : "carte graphique") + " sans capteur lisible"
            : psu > 0 ? $"{100 * s.Load / psu:0} % de {psu} W{peak}" : "indiquez la puissance de l'alim (⚙)" + peak;
        if (s.Battery != null || !s.Complete) { PowerWall.Text = "—"; PowerCost.Text = ""; }
        else
        {
            double wall = PowerMonitor.Wall(s.Load, PowerOpt);
            PowerWall.Text = $"≈ {wall:0} W";
            PowerCost.Text = $"≈ {wall / 1000 * PowerOpt.PricePerKwh:0.000} €/h";
        }
        bool high = s.TooHigh(psu);
        PowerWarning.Visibility = high ? Visibility.Visible : Visibility.Collapsed;
        if (high) PowerWarningText.Text = $"⚠ Charge élevée : environ {s.Load:0} W pour une alimentation de {psu} W. Les pics très courts de la carte graphique peuvent dépasser cette moyenne et faire redémarrer le PC.";
    }

    // ───────────── Stockage ─────────────
    private readonly Dictionary<int, DiskCard> _diskCards = new();

    private void OnDisks(DiskMonitor.Snapshot s)
    {
        DiskCard.Sync(this, DisksPanel, _diskCards, s.Disks);
        if (!IsVisible && _diskCards.Values.All(c => c.Filled)) return;
        foreach (var disk in s.Disks) _diskCards[disk.Index].Update(disk, s.Activity.GetValueOrDefault(disk.Index));
    }
}
