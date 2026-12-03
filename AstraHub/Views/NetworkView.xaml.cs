using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class NetworkView : UserControl
{
    /// <summary>Ligne du comparatif DNS.</summary>
    public record DnsRow(DnsProvider Provider, string Name, string Badge, string Note, string Ms, double BarWidth, Brush BarBrush, Brush RowBorder, string Action, bool CanUse, Visibility ActionVisibility);

    private ActiveLink? _link;
    private List<DnsScore> _scores = new();
    private bool _busy;

    public NetworkView()
    {
        InitializeComponent();
        AdminNote.Visibility = Admin.IsElevated ? Visibility.Collapsed : Visibility.Visible;
        IsVisibleChanged += async (_, _) => { if (IsVisible) await RefreshAsync(); };
    }

    private async Task RefreshAsync()
    {
        _link = await Task.Run(NetworkService.Active);
        var wifi = _link?.Wifi == true ? await Task.Run(NetworkService.Wifi) : null;
        LinkFacts.Children.Clear();
        if (_link == null)
        {
            // Carte en train de redémarrer, câble débranché… : les optimisations restent utilisables (pour tout remettre).
            foreach (var toggle in Tweaks.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<CheckBox>())) toggle.IsEnabled = Admin.IsElevated;
            LinkTitle.Text = "Pas de connexion à Internet";
            LinkSub.Text = "Aucune carte réseau n'a de passerelle.";
            TestButton.IsEnabled = BenchButton.IsEnabled = false;
            return;
        }
        TestButton.IsEnabled = BenchButton.IsEnabled = !_busy;
        LinkIcon.Text = _link.Wifi ? "" : "";
        LinkTitle.Text = _link.Wifi ? wifi != null ? $"Wi-Fi · {wifi.Ssid}" : "Wi-Fi" : "Ethernet (câble)";
        LinkSub.Text = $"{_link.Description} · {_link.Name}";
        if (wifi != null)
        {
            Fact("", $"Signal {wifi.Signal} %" + (wifi.Rssi != 0 ? $" ({wifi.Rssi} dBm)" : ""));
            Fact("", $"{wifi.Band} · canal {wifi.Channel}");
            Fact("", wifi.Standard);
            Fact("", $"{wifi.RxMbps:0} / {wifi.TxMbps:0} Mb/s");
        }
        else Fact("", "Liaison " + NetworkService.SpeedText(_link.Speed));
        Fact("", $"{_link.Address} → box {_link.Gateway}");
        ShowDns();
        await BuildTweaksAsync(wifi);
    }

    private void Fact(string icon, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = icon, Style = (Style)FindResource("Icon"), FontSize = 12, Margin = new Thickness(0, 0, 8, 0), Foreground = (Brush)FindResource("Accent2") });
        row.Children.Add(new TextBlock { Text = text, FontSize = 12 });
        var box = new Border { Child = row, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 5, 12, 6), Margin = new Thickness(0, 0, 8, 6) };
        box.SetResourceReference(Border.BackgroundProperty, "CardAlt");
        LinkFacts.Children.Add(box);
    }

    // ───────────── Test de connexion ─────────────
    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_link == null || _busy) return;
        _busy = true;
        TestButton.IsEnabled = false;
        TestText.Text = "Test en cours…";
        Results.Visibility = Visibility.Visible;
        LocalPing.Text = NetPing.Text = "…";
        LocalSub.Text = NetSub.Text = "";
        try
        {
            var local = NetworkService.PingAsync(_link.Gateway);
            var net = NetworkService.PingAsync("1.1.1.1");
            await Task.WhenAll(local, net);
            Show(local.Result, LocalPing, LocalSub);
            Show(net.Result, NetPing, NetSub);
            Verdict.Text = VerdictOf(local.Result, net.Result);
            Verdict.Visibility = Visibility.Visible;
        }
        finally
        {
            _busy = false;
            TestButton.IsEnabled = true;
            TestText.Text = "Tester à nouveau";
        }
    }

    private void Show(PingResult r, TextBlock value, TextBlock sub)
    {
        value.Text = r.Lost == r.Sent ? "pas de réponse" : $"{r.Average:0} ms";
        sub.Text = r.Lost == r.Sent ? "" : $"meilleur {r.Best:0} ms · variation {r.Jitter:0.#} ms · perte {r.LossPercent:0} %";
        value.Foreground = (Brush)FindResource(r.Lost == r.Sent || r.LossPercent >= 4 ? "Bad" : r.Jitter > 8 ? "Warn" : "Text");
    }

    private string VerdictOf(PingResult local, PingResult net)
    {
        bool wifi = _link?.Wifi == true;
        if (local.Lost == local.Sent) return "La box ne répond pas au test (certaines box le bloquent) : seul le résultat Internet compte.";
        if (local.Jitter > 5 || local.LossPercent > 1 || local.Average > 8)
            return wifi ? "⚠ C'est entre le PC et la box que ça coince : signal Wi-Fi instable. Rapprochez-vous de la box, passez en 5 GHz si elle le propose, ou branchez un câble Ethernet pour jouer."
                        : "⚠ La liaison câblée jusqu'à la box est instable : vérifiez le câble et le port (un câble abîmé suffit).";
        if (net.LossPercent >= 2) return "⚠ Des paquets se perdent après la box : c'est la ligne ou le fournisseur d'accès. Relancez le test à un autre moment ; si ça dure, contactez votre fournisseur.";
        if (net.Jitter > 10) return "La liaison jusqu'à la box est bonne, la ligne Internet varie un peu (téléchargements en cours ailleurs sur le réseau ?).";
        return $"✓ Connexion propre : {local.Average:0} ms jusqu'à la box, {net.Average:0} ms jusqu'à Internet, sans perte.";
    }

    // ───────────── DNS ─────────────
    private void ShowDns()
    {
        var state = NetworkService.Load();
        var current = NetworkService.Providers.FirstOrDefault(p => _link != null && _link.Dns.Contains(p.V4[0]));
        string shown = _link == null ? "" : string.Join(", ", _link.Dns.Where(d => !d.StartsWith("fe80", StringComparison.OrdinalIgnoreCase)).Take(2));
        DnsNow.Text = _link == null ? "" : current != null ? $"Vous utilisez {current.Name} ({shown})." : $"Vous utilisez ceux de votre box ou de votre fournisseur ({shown}).";
        RestoreDnsButton.Visibility = state.DnsIndex.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowScores();
    }

    private async void Bench_Click(object sender, RoutedEventArgs e)
    {
        if (_link == null || _busy) return;
        _busy = true;
        BenchButton.IsEnabled = TestButton.IsEnabled = false;
        BenchText.Text = "Mesure…";
        BenchProgress.Visibility = Visibility.Visible;
        BenchProgress.Value = 0;
        try { _scores = await NetworkService.BenchmarkAsync(_link.Dns, new Progress<double>(v => BenchProgress.Value = v)); }
        finally
        {
            _busy = false;
            BenchButton.IsEnabled = TestButton.IsEnabled = true;
            BenchText.Text = "Comparer à nouveau";
            BenchProgress.Visibility = Visibility.Collapsed;
        }
        ShowScores();
    }

    private void ShowScores()
    {
        if (_scores.Count == 0) { DnsList.ItemsSource = null; return; }
        var ok = _scores.Where(s => s.Failed < s.Total).ToList();
        double worst = ok.Count == 0 ? 1 : Math.Max(1, ok.Max(s => (s.Median + s.Fresh) / 2));
        var best = _scores[0];
        Brush accent = (Brush)FindResource("AccentGradient"), plain = (Brush)FindResource("Raise4"), good = (Brush)FindResource("Accent2"), none = Brushes.Transparent;
        DnsList.ItemsSource = _scores.Select(s =>
        {
            bool inUse = _link != null && _link.Dns.Contains(s.Provider.V4[0]);
            bool isBest = s == best && s.Failed < s.Total;
            string ms = s.Failed == s.Total ? "aucune réponse" : $"{(s.Median + s.Fresh) / 2:0} ms";
            string action = inUse ? "Utilisé" : s.Provider.Id == "actuel" ? "" : "Utiliser";
            string detail = s.Failed == s.Total ? "" : $" · sites courants {s.Median:0} ms, nouveaux {s.Fresh:0} ms";
            return new DnsRow(s.Provider, s.Provider.Name, isBest ? "   LE PLUS RAPIDE ICI" : "", s.Provider.Note + detail + (s.Failed > 0 && s.Failed < s.Total ? $" · {s.Failed} sans réponse" : ""),
                ms, s.Failed == s.Total ? 0 : Math.Max(6, 150 * (s.Median + s.Fresh) / 2 / worst), isBest ? accent : plain, inUse ? good : none,
                action, !inUse && action.Length > 0 && Admin.IsElevated, action.Length == 0 ? Visibility.Collapsed : Visibility.Visible);
        }).ToList();
    }

    private async void UseDns_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DnsRow row || _link == null) return;
        if (!Dialogs.Confirm($"Utiliser les DNS {row.Name} ?", $"{string.Join(" et ", row.Provider.V4)} remplaceront les DNS actuels de {_link.Name} (IPv4 et IPv6). Vos DNS d'origine sont gardés : « Remettre mes DNS » les rétablit.", "Utiliser")) return;
        var link = _link;
        string result = await Task.Run(() => NetworkService.SetDns(link, row.Provider));
        App.Toast(result.TrimStart('✓', '✗', '•', ' '), result.StartsWith("✗"));
        await RefreshAsync();
    }

    private async void RestoreDns_Click(object sender, RoutedEventArgs e)
    {
        string result = await Task.Run(NetworkService.RestoreDns);
        App.Toast(result.TrimStart('✓', '✗', '•', ' '), result.StartsWith("✗"));
        await RefreshAsync();
    }

    private void Flush_Click(object sender, RoutedEventArgs e) =>
        App.Toast(NetworkService.FlushDns() ? "Cache DNS vidé : les adresses seront redemandées." : "Le cache DNS n'a pas pu être vidé.", false);

    // ───────────── Optimisations ─────────────
    private async Task BuildTweaksAsync(WifiInfo? wifi)
    {
        if (_link == null) return;
        var link = _link;
        var (power, wifiPower, tcp, delivery, state) = await Task.Run(() => (NetworkService.PowerSettings(link), NetworkService.WifiPowerAc(), NetworkService.TcpTuning(), NetworkService.DeliveryOff(), NetworkService.Load()));
        Tweaks.Children.Clear();
        Row("", "Économies d'énergie de la carte réseau",
            power.Count > 0 ? "Encore actives : " + string.Join(", ", power.Select(p => p.Label)) + ". Elles mettent la carte en veille ou baissent sa vitesse entre deux paquets. La connexion se coupe 3 secondes le temps de redémarrer la carte."
                            : state.Adapter.Count > 0 ? "Désactivées par AstraHub." : "Déjà désactivées sur cette carte.",
            state.Adapter.Count > 0, power.Count > 0 || state.Adapter.Count > 0,
            on => on ? NetworkService.DisablePowerSaving(link) : NetworkService.RestorePowerSaving(), restarts: true);
        if (link.Wifi || wifiPower != null && NetworkService.Wifi() != null)
            Row("", "Wi-Fi à pleine puissance", wifiPower == 0 && state.WifiPowerAc == null ? "Déjà réglé par Windows sur « performances maximales »."
                : "Sur secteur, la carte Wi-Fi ne s'économise plus : moins de pics de latence. Réglage du plan d'alimentation actif.",
                state.WifiPowerAc != null, wifiPower != 0 || state.WifiPowerAc != null, on => NetworkService.WifiFullPower(on));
        Row("", "Réception TCP automatique", tcp == null ? "État illisible."
                : tcp.Equals("Normal", StringComparison.OrdinalIgnoreCase) && state.TcpTuning == null ? "Déjà sur « normal » : Windows ajuste la réception au débit de la ligne."
                : $"Réglée sur « {tcp} » (souvent par un ancien « optimiseur ») : ça bride les téléchargements. Remise sur « normal ».",
            state.TcpTuning != null, tcp != null && (!tcp.Equals("Normal", StringComparison.OrdinalIgnoreCase) || state.TcpTuning != null), on => NetworkService.TcpNormal(on));
        Row("", "Partage des mises à jour Windows avec d'autres PC",
            delivery && !state.DeliveryChanged ? "Déjà coupé." : "Windows envoie des morceaux de mises à jour à d'autres PC par Internet, sur votre connexion. Couper : il ne télécharge plus que depuis Microsoft.",
            state.DeliveryChanged, !delivery || state.DeliveryChanged, on => NetworkService.DeliveryP2P(on));
    }

    private void Row(string icon, string title, string text, bool on, bool enabled, Func<bool, string> apply, bool restarts = false)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, IsEnabled = enabled && Admin.IsElevated, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        toggle.Click += async (_, _) =>
        {
            bool want = toggle.IsChecked == true;
            if (restarts && UpdateService.Playing) { App.Toast("Une partie est en cours : la carte réseau ne sera pas redémarrée maintenant.", true); toggle.IsChecked = !want; return; }
            toggle.IsEnabled = false;
            string result = await Task.Run(() => apply(want));
            App.Toast(result.TrimStart('✓', '✗', '•', ' '), result.StartsWith("✗"));
            // La carte redémarre : on attend qu'elle soit revenue avant de relire son état (sinon la page la croit absente).
            for (int i = 0; restarts && i < 20 && await Task.Run(NetworkService.Active) == null; i++) await Task.Delay(1000);
            toggle.IsEnabled = true;
            await RefreshAsync();
        };
        var tile = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = icon, Style = (Style)FindResource("Icon"), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        tile.SetResourceReference(Border.BackgroundProperty, on ? "AccentWash" : "CardAlt");
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        texts.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
        DockPanel.SetDock(toggle, Dock.Right);
        DockPanel.SetDock(tile, Dock.Left);
        row.Children.Add(toggle);
        row.Children.Add(tile);
        row.Children.Add(texts);
        Tweaks.Children.Add(row);
    }
}
