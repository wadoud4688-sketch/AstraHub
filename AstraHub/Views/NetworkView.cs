using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Réseau : un bandeau avec la connexion et le schéma PC → box → Internet (pings mesurés), quatre chiffres, le
/// comparatif des DNS en barres et les optimisations réversibles.
/// </summary>
public sealed class NetworkView : UserControl
{
    private readonly MediaHero _hero = new("Connexion");
    private readonly Button _test, _restoreDns;
    private readonly TextBlock _testText;
    private readonly Border _boxNode, _netNode, _pcNode;
    private readonly TextBlock _pcGlyph;
    private readonly TextBlock _boxPing = new() { FontSize = 13, FontWeight = FontWeights.Bold, Text = "—" }, _netPing = new() { FontSize = 13, FontWeight = FontWeights.Bold, Text = "—" };
    private readonly UniformGrid _stats = new() { Columns = 4, Margin = new Thickness(0, 14, -12, 14) };
    private readonly Border _verdict;
    private readonly TextBlock _verdictText = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };

    private readonly TextBlock _dnsNow = Dim("", 11.8);
    private readonly Button _bench;
    private readonly TextBlock _benchText;
    private readonly ProgressBar _benchProgress = new() { Maximum = 1, Margin = new Thickness(0, 8, 0, 4), Visibility = Visibility.Collapsed };
    private readonly StackPanel _dnsList = new();
    private readonly StackPanel _tweaks = new();

    private ActiveLink? _link;
    private WifiInfo? _wifi;
    private PingResult? _local, _net;
    private List<DnsScore> _scores = new();
    private bool _busy;

    public NetworkView()
    {
        // ── Bandeau ──
        _hero.Title.Text = "Connexion";
        _hero.Desc.Text = "Recherche de la carte réseau…";
        _test = Button("\uE9D9", "Tester la connexion", "PrimaryButton", async () => await TestAsync(), out _testText);
        _test.Padding = new Thickness(14, 8, 16, 8);
        _test.Margin = new Thickness(0, 0, 8, 0);
        _restoreDns = MediaHero.SmallButton("\uE777", "Remettre mes DNS", async () => await RestoreDnsAsync(), out _);
        _restoreDns.Visibility = Visibility.Collapsed;
        _hero.Buttons.Children.Add(_test);
        _hero.Buttons.Children.Add(_restoreDns);

        (_pcNode, _pcGlyph) = Node("\uE7F4");
        (_boxNode, _) = Node("\uE968");
        (_netNode, _) = Node("\uE774");
        _pcNode.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        _pcNode.BorderThickness = new Thickness(0);
        _pcGlyph.Foreground = Brushes.White;
        var diagram = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0),
            Children = { Labeled(_pcNode, "Ce PC"), Link(_boxPing), Labeled(_boxNode, "La box"), Link(_netPing), Labeled(_netNode, "Internet") } };
        _hero.Right.Child = new Viewbox { Child = diagram, StretchDirection = StretchDirection.DownOnly };

        // ── Verdict (après un test) ──
        var vIcon = Glyph("\uE946", 15);
        vIcon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        vIcon.Margin = new Thickness(0, 0, 10, 0);
        vIcon.VerticalAlignment = VerticalAlignment.Top;
        _verdict = new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 11, 16, 11), Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed,
            Child = new DockPanel { Children = { vIcon, _verdictText } } };
        DockPanel.SetDock(vIcon, Dock.Left);

        // ── DNS ──
        _bench = Button("\uE7C8", "Comparer les DNS", "PrimaryButton", async () => await BenchAsync(), out _benchText);
        _bench.Padding = new Thickness(11, 5, 13, 5);
        _bench.FontSize = 12;
        _bench.Margin = new Thickness(8, 0, 0, 0);
        var flush = MediaHero.SmallButton("\uE72C", "Vider le cache DNS",
            () => App.Toast(NetworkService.FlushDns() ? "Cache DNS vidé : les adresses seront redemandées." : "Le cache DNS n'a pas pu être vidé.", false), out _);
        flush.Padding = new Thickness(10, 5, 12, 5);
        flush.FontSize = 12;
        flush.Margin = new Thickness(0);
        var dnsHead = Header("Comparer les DNS", null);
        DockPanel.SetDock(_bench, Dock.Right);
        DockPanel.SetDock(flush, Dock.Right);
        dnsHead.Children.Insert(0, _bench);
        dnsHead.Children.Insert(0, flush);
        _benchProgress.Style = Res<Style>("MiniBar");
        _dnsNow.Margin = new Thickness(0, 0, 0, 4);
        var foot = Dim("Le DNS traduit les noms (steam.com…) en adresses : un DNS rapide accélère l'ouverture des pages, des boutiques et la connexion aux serveurs, pas le ping en partie. "
            + "Le plus rapide est mesuré depuis chez vous, il dépend de votre région et de votre fournisseur d'accès. Vos DNS d'origine sont gardés.", 11.2);
        foot.Margin = new Thickness(0, 8, 0, 0);
        var dnsCard = Card(dnsHead, new StackPanel { Children = { _dnsNow, _benchProgress, _dnsList, foot } }, new Thickness(0, 0, 6, 0));

        // ── Optimisations ──
        var tweaksCard = Card(Header("Optimisations", null), new StackPanel { Children = {
            Dim("Chaque réglage d'origine est gardé : couper l'interrupteur le remet.", 11.8).Tweak(t => t.Margin = new Thickness(0, 0, 0, 4)), _tweaks } }, new Thickness(6, 0, 0, 0));

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });
        Grid.SetColumn(tweaksCard, 1);
        body.Children.Add(dnsCard);
        body.Children.Add(tweaksCard);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16) };
        if (!Admin.IsElevated)
        {
            var note = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 12),
                Child = new TextBlock { Text = "Mode limité : les tests marchent, mais changer les DNS et les réglages réseau demande les droits administrateur.", FontSize = 12.5, TextWrapping = TextWrapping.Wrap }
                    .Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "WarnText")) };
            note.SetResourceReference(Border.BackgroundProperty, "WarnWash");
            note.SetResourceReference(Border.BorderBrushProperty, "WarnLine");
            page.Children.Add(note);
        }
        page.Children.Add(_hero);
        page.Children.Add(_stats);
        page.Children.Add(_verdict);
        page.Children.Add(SessionCard());
        page.Children.Add(body);
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        ShowStats();
        ShowScores();
        IsVisibleChanged += async (_, _) => { if (IsVisible) await RefreshAsync(); };
    }

    private Border SessionCard()
    {
        var session = NetworkSession.Current;
        var title = Label("Stabilité en jeu");
        var graph = new NetworkGraph();
        var all = new RadioButton { Content = "Session complète", Style = Res<Style>("Chip"), IsChecked = true };
        var recent = new RadioButton { Content = "Dernière minute", Style = Res<Style>("Chip") };
        var range = new WrapPanel { Margin = new Thickness(0,8,0,0), Children = { all, recent } };
        var percentiles = Dim("");
        var status = Dim("");
        var verdict = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), FontWeight = FontWeights.SemiBold };
        var metrics = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,6), LineHeight = 20 };
        var toggle = Button("\uE9D9", "Démarrer le suivi", "GhostButton", async () =>
        {
            if (session.Running) { session.Stop(); return; }
            var link = await Task.Run(NetworkService.Active);
            if (NetworkSession.Route.From(link) is not { } route)
            {
                App.Toast("Passerelle réseau introuvable.", true);
                return;
            }
            await session.Run(route, () => App.Play.Current, NetworkSession.Probe, NetworkSession.Reach,
                () => Task.Run(() => NetworkSession.Route.From(NetworkService.Active())));
        }, out var caption);
        DockPanel.SetDock(toggle, Dock.Right);
        var heading = new DockPanel { Children = { toggle, new StackPanel { Children = { title, status } } } };
        static string Line(string name, NetworkSession.Series data)
        {
            if (data.Mean == null) return $"{name}   ·   Aucune réponse sur {data.Sent} sondes";
            string variation = data.Jitter is double j ? $"{j:0.#} ms" : "indisponible";
            return $"{name}   ·   {data.MeanLabel} en moyenne   ·   pic {NetworkSession.Duration(data.Peak)}   ·   gigue {variation}   ·   {data.Missing}/{data.Sent} sans réponse";
        }
        void Update()
        {
            caption.Text = session.Running ? "Arrêter le suivi" : "Démarrer le suivi";
            var points = recent.IsChecked == true ? session.LastMinute() : session.History;
            graph.Update(points);
            range.Visibility = percentiles.Visibility = points.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            static string P95(IEnumerable<long?> series) => NetworkSession.P95(series) is long ms
                ? NetworkSession.Duration(ms) : "20 réponses requises";
            percentiles.Text = $"P95 du graphique   ·   Box {P95(points.Select(s => s.Box))}   ·   Internet {P95(points.Select(s => s.Remote))}";
            percentiles.ToolTip = "95 % des réponses sont à cette valeur ou en dessous. Les sondes sans réponse sont exclues.";
            status.Text = session.Status + (session.Game.Length > 0 ? "   ·   " + session.Game : "") +
                (session.PeakTime is DateTime time ? $"   ·   pic Internet à {time:HH:mm:ss}" : "") +
                (session.Event.Length > 0 ? "   ·   " + session.Event : "");
            verdict.Text = session.Diagnosis();
            verdict.Visibility = verdict.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            metrics.Visibility = session.Local.Sent == 0 ? Visibility.Collapsed : Visibility.Visible;
            metrics.Text = (recent.IsChecked == true ? "Session complète\n" : "") + Line("Box", session.Local) + "\n" + Line("Internet", session.Internet);
        }
        recent.Checked += (_, _) => Update();
        all.Checked += (_, _) => Update();
        IsVisibleChanged += (_, _) =>
        {
            session.Changed -= Update;
            if (IsVisible) { session.Changed += Update; Update(); }
        };
        Update();
        return new Border { Style = Res<Style>("CardBorder"), Margin = new Thickness(0,0,0,14),
            Child = new StackPanel { Children = { heading, verdict, range, graph, percentiles, metrics,
                Dim("Sondes vers la box et 1.1.1.1 toutes les 2 s pendant 30 min maximum. Le suivi repart à zéro au début du jeu détecté et s’arrête à sa fermeture. Quand Internet ne répond pas à la sonde, une connexion classique est essayée avant de parler de coupure. Ces sondes ne mesurent pas le serveur du jeu.") } } };
    }

    // ───────────── Schéma ─────────────
    private static (Border, TextBlock) Node(string glyph)
    {
        var g = Glyph(glyph, 22);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var b = new Border { Width = 54, Height = 54, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Child = g };
        b.SetResourceReference(Border.BackgroundProperty, "Raise2");
        b.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return (b, g);
    }

    private static StackPanel Labeled(Border node, string text) =>
        new() { Width = 74, Children = { node, Dim(text, 11.5).Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 7, 0, 0); }) } };

    /// <summary>Liaison pointillée avec le ping mesuré au milieu.</summary>
    private static Grid Link(TextBlock ping)
    {
        var line = new Line { X1 = 0, X2 = 1, Stretch = Stretch.Fill, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 3, 3 }, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.5 };
        line.SetResourceReference(Shape.StrokeProperty, "Accent");
        var pill = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(9, 2, 9, 3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = ping };
        pill.SetResourceReference(Border.BackgroundProperty, "Card");
        pill.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return new Grid { Width = 92, Height = 54, Margin = new Thickness(0, 0, 0, 22), VerticalAlignment = VerticalAlignment.Top, Children = { line, pill } };
    }

    // ───────────── Connexion ─────────────
    private async Task RefreshAsync()
    {
        _link = await Task.Run(NetworkService.Active);
        _wifi = _link?.Wifi == true ? await Task.Run(NetworkService.Wifi) : null;
        if (_link == null)
        {
            _hero.Title.Text = "Pas de connexion à Internet";
            _hero.Desc.Text = "Aucune carte réseau n'a de passerelle.";
            _hero.SetMeta(Array.Empty<(string, string?, string?)>());
            _test.IsEnabled = _bench.IsEnabled = false;
            // Carte en train de redémarrer, câble débranché… : les optimisations restent utilisables (pour tout remettre).
            foreach (var toggle in _tweaks.Children.OfType<FrameworkElement>().SelectMany(Toggles)) toggle.IsEnabled = Admin.IsElevated;
            ShowStats();
            return;
        }
        _test.IsEnabled = _bench.IsEnabled = !_busy;
        _pcGlyph.Text = _link.Wifi ? "\uE701" : "\uE7F4";
        _hero.Title.Text = _link.Wifi ? _wifi != null ? $"Wi-Fi · {_wifi.Ssid}" : "Wi-Fi" : "Ethernet (câble)";
        _hero.Desc.Text = $"{_link.Description} · {_link.Name}. Les pings sont mesurés depuis ce PC, vers votre box et vers Internet (1.1.1.1).";
        var current = NetworkService.Providers.FirstOrDefault(p => _link.Dns.Contains(p.V4[0]));
        var meta = new List<(string, string?, string?)>();
        if (_wifi != null)
        {
            meta.Add(("Signal", $"{_wifi.Signal} %", _wifi.Rssi != 0 ? $"{_wifi.Rssi} dBm" : null));
            meta.Add(($"{_wifi.Band} · canal", $"{_wifi.Channel}", _wifi.Standard));
        }
        meta.Add(("DNS", current?.Name ?? "de la box", string.Join(", ", _link.Dns.Take(2))));
        meta.Add((_link.Address, null, $"Adresse de ce PC ; box {_link.Gateway}"));
        _hero.SetMeta(meta);
        ShowStats();
        ShowDns();
        await BuildTweaksAsync();
    }

    private static IEnumerable<CheckBox> Toggles(FrameworkElement e) => e is Panel p ? p.Children.OfType<FrameworkElement>().SelectMany(Toggles) : e is Border { Child: FrameworkElement c } ? Toggles(c) : e is CheckBox cb ? new[] { cb } : Array.Empty<CheckBox>();

    private void ShowStats()
    {
        _stats.Children.Clear();
        _stats.Children.Add(PingStat("Jusqu'à la box", _local));
        _stats.Children.Add(PingStat("Jusqu'à Internet", _net));
        if (_wifi != null) _stats.Children.Add(GameView.Stat("Wi-Fi", $"{_wifi.RxMbps:0} Mb/s", $"envoi {_wifi.TxMbps:0} Mb/s · {_wifi.Standard}", null, "Débits négociés avec la box (réception / envoi)."));
        else _stats.Children.Add(GameView.Stat("Liaison", _link == null ? "—" : NetworkService.SpeedText(_link.Speed), _link?.Wifi == false ? "Ethernet (câble)" : "", null, null));
        var current = _link == null ? null : NetworkService.Providers.FirstOrDefault(p => _link.Dns.Contains(p.V4[0]));
        _stats.Children.Add(GameView.Stat("DNS actuel", _link == null ? "—" : current?.Name ?? "Votre box", current != null && NetworkService.Load().DnsIndex.Count > 0 ? "choisi dans AstraHub" : "ceux de votre fournisseur", null, null));
    }

    private static Border PingStat(string label, PingResult? r)
    {
        if (r == null) return GameView.Stat(label, "—", "lancez le test", null, null);
        if (r.Lost == r.Sent) return GameView.Stat(label, "pas de réponse", "", (PerfGrade.Level.Bad, "INJOIGNABLE"), null);
        var level = r.LossPercent >= 4 ? PerfGrade.Level.Bad : r.Jitter > 8 ? PerfGrade.Level.Mid : PerfGrade.Level.Good;
        return GameView.Stat(label, $"{r.Average:0} ms", $"meilleur {r.Best:0} ms · variation {r.Jitter:0.#} ms · perte {r.LossPercent:0} %", null, null)
            .Tweak(b => { if (level != PerfGrade.Level.Good) SetValueBrush(b, PerfGrade.Key(level)); });
    }

    /// <summary>Valeur en orange ou rouge quand la mesure est mauvaise.</summary>
    private static void SetValueBrush(Border card, string key)
    {
        if (card.Child is Grid g && g.Children.OfType<Border>().LastOrDefault()?.Child is StackPanel s && s.Children.Count > 1 && s.Children[1] is TextBlock v)
            v.SetResourceReference(TextBlock.ForegroundProperty, key);
    }

    // ───────────── Test de connexion ─────────────
    private async Task TestAsync()
    {
        if (_link == null || _busy) return;
        _busy = true;
        _test.IsEnabled = _bench.IsEnabled = false;
        _testText.Text = "Test en cours…";
        _boxPing.Text = _netPing.Text = "…";
        try
        {
            var local = NetworkService.PingAsync(_link.Gateway);
            var net = NetworkService.PingAsync("1.1.1.1");
            await Task.WhenAll(local, net);
            _local = local.Result;
            _net = net.Result;
            _boxPing.Text = Short(_local);
            _netPing.Text = Short(_net);
            _verdictText.Text = VerdictOf(_local, _net);
            _verdict.Visibility = Visibility.Visible;
            ShowStats();
        }
        finally
        {
            _busy = false;
            _test.IsEnabled = _bench.IsEnabled = _link != null;
            _testText.Text = "Tester à nouveau";
        }
    }

    private static string Short(PingResult r) => r.Lost == r.Sent ? "✗" : $"{r.Average:0} ms";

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
        _dnsNow.Text = _link == null ? "" : current != null ? $"Vous utilisez {current.Name} ({shown})." : $"Vous utilisez ceux de votre box ou de votre fournisseur ({shown}).";
        _restoreDns.Visibility = state.DnsIndex.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowScores();
    }

    private async Task BenchAsync()
    {
        if (_link == null || _busy) return;
        _busy = true;
        _bench.IsEnabled = _test.IsEnabled = false;
        _benchText.Text = "Mesure…";
        _benchProgress.Visibility = Visibility.Visible;
        _benchProgress.Value = 0;
        try { _scores = await NetworkService.BenchmarkAsync(_link.Dns, new Progress<double>(v => _benchProgress.Value = v)); }
        finally
        {
            _busy = false;
            _bench.IsEnabled = _test.IsEnabled = _link != null;
            _benchText.Text = "Comparer à nouveau";
            _benchProgress.Visibility = Visibility.Collapsed;
        }
        ShowScores();
    }

    private void ShowScores()
    {
        _dnsList.Children.Clear();
        if (_scores.Count == 0)
        {
            var empty = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Padding = new Thickness(14), Margin = new Thickness(0, 6, 0, 0),
                Child = Dim("Cloudflare, Google, Quad9, AdGuard, OpenDNS et ceux de votre box sont mesurés depuis ce PC (une dizaine de secondes).", 12).Tweak(t => t.TextAlignment = TextAlignment.Center) };
            empty.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            _dnsList.Children.Add(empty);
            return;
        }
        var ok = _scores.Where(s => s.Failed < s.Total).ToList();
        double worst = ok.Count == 0 ? 1 : Math.Max(1, ok.Max(s => (s.Median + s.Fresh) / 2));
        var best = _scores[0];
        bool first = true;
        foreach (var s in _scores)
        {
            bool inUse = _link != null && _link.Dns.Contains(s.Provider.V4[0]);
            bool isBest = s == best && s.Failed < s.Total;
            bool dead = s.Failed == s.Total;
            double ms = (s.Median + s.Fresh) / 2;
            string note = s.Provider.Note + (dead ? "" : $" · sites courants {s.Median:0} ms, nouveaux {s.Fresh:0} ms") + (s.Failed > 0 && !dead ? $" · {s.Failed} sans réponse" : "");

            var name = new TextBlock { Text = s.Provider.Name, FontSize = 12.8, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            var sub = Dim(note, 10.8);
            sub.TextWrapping = TextWrapping.NoWrap;
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Children = { name, sub }, ToolTip = note };

            var track = new Border { Height = 7, CornerRadius = new CornerRadius(4) };
            track.SetResourceReference(Border.BackgroundProperty, "Raise2");
            var fill = new Border { Height = 7, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Opacity = isBest ? 1 : 0.55 };
            fill.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
            var bar = new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { track, fill } };
            double share = dead ? 0 : Math.Max(0.04, ms / worst);
            bar.SizeChanged += (_, e) => fill.Width = e.NewSize.Width * share;

            var value = new TextBlock { Text = dead ? "aucune réponse" : $"{ms:0} ms", FontWeight = FontWeights.Bold, FontSize = 12.8, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
            FrameworkElement action;
            if (inUse) action = Pill(isBest ? "UTILISÉ · LE PLUS RAPIDE" : "UTILISÉ", "Good");
            else if (s.Provider.Id == "actuel") action = isBest ? Pill("LE PLUS RAPIDE", "Accent") : new Border();
            else
            {
                var use = new Button { Style = Res<Style>("GhostButton"), Content = "Utiliser", FontSize = 11.5, Padding = new Thickness(10, 4, 10, 5), IsEnabled = Admin.IsElevated && _link != null,
                    ToolTip = isBest ? "Le plus rapide d'ici" : null };
                var provider = s.Provider;
                use.Click += async (_, _) => await UseDnsAsync(provider);
                action = use;
            }
            action.HorizontalAlignment = HorizontalAlignment.Right;
            action.VerticalAlignment = VerticalAlignment.Center;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
            Grid.SetColumn(bar, 1);
            Grid.SetColumn(value, 2);
            Grid.SetColumn(action, 3);
            grid.Children.Add(who);
            grid.Children.Add(bar);
            grid.Children.Add(value);
            grid.Children.Add(action);
            var row = new Border { BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 8, 0, 8), Child = grid };
            row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            _dnsList.Children.Add(row);
            first = false;
        }
    }

    private static Border Pill(string text, string key)
    {
        var t = new TextBlock { Text = text, FontSize = 9.5, FontWeight = FontWeights.Bold };
        t.SetResourceReference(TextBlock.ForegroundProperty, key);
        var c = ((SolidColorBrush)Res<Brush>(key == "Accent" ? "Accent2" : key)).Color;
        return new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 3), Child = t, Background = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B)) };
    }

    private async Task UseDnsAsync(DnsProvider provider)
    {
        if (_link == null) return;
        if (!Dialogs.Confirm($"Utiliser les DNS {provider.Name} ?", $"{string.Join(" et ", provider.V4)} remplaceront les DNS actuels de {_link.Name} (IPv4 et IPv6). Vos DNS d'origine sont gardés : « Remettre mes DNS » les rétablit.", "Utiliser")) return;
        var link = _link;
        string result = await Task.Run(() => NetworkService.SetDns(link, provider));
        App.Toast(result.TrimStart('✓', '✗', '•', ' '), result.StartsWith("✗"));
        await RefreshAsync();
    }

    private async Task RestoreDnsAsync()
    {
        string result = await Task.Run(NetworkService.RestoreDns);
        App.Toast(result.TrimStart('✓', '✗', '•', ' '), result.StartsWith("✗"));
        await RefreshAsync();
    }

    // ───────────── Optimisations ─────────────
    private async Task BuildTweaksAsync()
    {
        if (_link == null) return;
        var link = _link;
        var (power, wifiPower, tcp, delivery, state) = await Task.Run(() => (NetworkService.PowerSettings(link), NetworkService.WifiPowerAc(), NetworkService.TcpTuning(), NetworkService.DeliveryOff(), NetworkService.Load()));
        // Ce que Windows a réellement en place (et pas seulement ce qu'AstraHub a demandé).
        var marked = App.Settings.NetGamePriority && Admin.IsElevated ? await Task.Run(NetworkService.ActiveQos) : new List<string>();
        _tweaks.Children.Clear();
        Tweak("\uE945", "Économies d'énergie de la carte réseau",
            power.Count > 0 ? "Encore actives : " + string.Join(", ", power.Select(p => p.Label)) + ". Elles mettent la carte en veille ou baissent sa vitesse entre deux paquets. La connexion se coupe 3 secondes le temps de redémarrer la carte."
                            : state.Adapter.Count > 0 ? "Désactivées par AstraHub." : "Déjà désactivées sur cette carte.",
            state.Adapter.Count > 0, power.Count > 0 || state.Adapter.Count > 0,
            on => on ? NetworkService.DisablePowerSaving(link) : NetworkService.RestorePowerSaving(), restarts: true);
        if (link.Wifi || wifiPower != null && NetworkService.Wifi() != null)
            Tweak("\uE701", "Wi-Fi à pleine puissance", wifiPower == 0 && state.WifiPowerAc == null ? "Déjà réglé par Windows sur « performances maximales »."
                : "Sur secteur, la carte Wi-Fi ne s'économise plus : moins de pics de latence. Réglage du plan d'alimentation actif.",
                state.WifiPowerAc != null, wifiPower != 0 || state.WifiPowerAc != null, on => NetworkService.WifiFullPower(on));
        Tweak("\uE896", "Réception TCP automatique", tcp == null ? "État illisible."
                : tcp.Equals("Normal", StringComparison.OrdinalIgnoreCase) && state.TcpTuning == null ? "Déjà sur « normal » : Windows ajuste la réception au débit de la ligne."
                : $"Réglée sur « {tcp} » (souvent par un ancien « optimiseur ») : ça bride les téléchargements. Remise sur « normal ».",
            state.TcpTuning != null, tcp != null && (!tcp.Equals("Normal", StringComparison.OrdinalIgnoreCase) || state.TcpTuning != null), on => NetworkService.TcpNormal(on));
        Tweak("\uE753", "Partage des mises à jour Windows avec d'autres PC",
            delivery && !state.DeliveryChanged ? "Déjà coupé." : "Windows envoie des morceaux de mises à jour à d'autres PC par Internet, sur votre connexion. Couper : il ne télécharge plus que depuis Microsoft.",
            state.DeliveryChanged, !delivery || state.DeliveryChanged, on => NetworkService.DeliveryP2P(on));
        Tweak("\uE7FC", "Priorité réseau du jeu",
            (App.Settings.NetGamePriority ? (marked.Count > 0 ? $"Règle active dans Windows pour : {string.Join(", ", marked)}. "
                : NetworkService.PrioritizedGames.Count > 0 ? "Windows n'a pas accepté la règle pour le jeu en cours (détail dans le journal d'AstraHub). "
                : "Active : le prochain jeu PC lancé passera devant. ") : "")
            + "Pendant une partie (jeux PC seulement), Windows marque les paquets du jeu « temps réel » (DSCP 46). En Wi-Fi, la carte les envoie avant le reste ; "
            + "une box ou un routeur qui respecte cette marque les fait aussi passer en premier. Sans effet sur ceux qui l'ignorent. Retiré à la fin de la partie.",
            App.Settings.NetGamePriority, true, on => NetworkService.GamePriority(on),
            warn: "Pendant chaque partie de jeu PC, AstraHub crée une règle de qualité de service de Windows qui marque les paquets du jeu comme prioritaires (DSCP 46, « temps réel »).\n\n"
                + "La règle est retirée à la fin de la partie, à la fermeture d'AstraHub, et Windows l'efface de toute façon au redémarrage : rien n'est gardé.\n\n"
                + "L'effet dépend du réseau : réel en Wi-Fi et sur les box ou routeurs qui respectent cette marque, nul sur ceux qui l'ignorent. Sur un réseau d'entreprise ou d'école, ces paquets peuvent être traités à part.");
    }

    private void Tweak(string glyph, string title, string text, bool on, bool enabled, Func<bool, string> apply, bool restarts = false, string? warn = null)
    {
        var toggle = new CheckBox { Style = Res<Style>("Switch"), IsChecked = on, IsEnabled = enabled && Admin.IsElevated, VerticalAlignment = VerticalAlignment.Center, LayoutTransform = new ScaleTransform(0.85, 0.85), Margin = new Thickness(10, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(toggle, title);
        toggle.Click += async (_, _) =>
        {
            bool want = toggle.IsChecked == true;
            if (restarts && UpdateService.Playing) { App.Toast("Une partie est en cours : la carte réseau ne sera pas redémarrée maintenant.", true); toggle.IsChecked = !want; return; }
            if (want && warn != null && !Dialogs.Confirm(title + " ?", warn, "Activer")) { toggle.IsChecked = false; return; }
            toggle.IsEnabled = false;
            string result = await Task.Run(() => apply(want));
            App.Toast(result.TrimStart('✓', '✗', '•', ' '), result.StartsWith("✗"));
            // La carte redémarre : on attend qu'elle soit revenue avant de relire son état (sinon la page la croit absente).
            for (int i = 0; restarts && i < 20 && await Task.Run(NetworkService.Active) == null; i++) await Task.Delay(1000);
            toggle.IsEnabled = true;
            await RefreshAsync();
        };
        var g = Glyph(glyph, 13.5);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "TextDim");
        var tile = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top, Child = g };
        tile.SetResourceReference(Border.BackgroundProperty, on ? "AccentWash" : "Raise2");
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
        {
            new TextBlock { Text = title, FontSize = 12.8, TextWrapping = TextWrapping.Wrap },
            Dim(text, 11.2).Tweak(t => t.Margin = new Thickness(0, 2, 0, 0)),
        } };
        DockPanel.SetDock(toggle, Dock.Right);
        DockPanel.SetDock(tile, Dock.Left);
        var row = new Border { BorderThickness = new Thickness(0, _tweaks.Children.Count == 0 ? 0 : 1, 0, 0), Padding = new Thickness(0, 8, 0, 8), Child = new DockPanel { Children = { toggle, tile, texts } } };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _tweaks.Children.Add(row);
    }
}
