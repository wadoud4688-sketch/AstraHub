using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>Processeur : charge et température, fréquence, puissance, et chaque cœur avec ses threads.</summary>
internal sealed class CpuSection : MonitoringSection
{
    private readonly Hero _hero;
    private readonly Stat _clock = new("Fréquence", "Fréquence réelle du cœur le plus rapide, boost compris."), _temp = new("Température"), _watts = new("Puissance", "Processeur entier, d'après ses propres compteurs d'énergie."),
        _kernel = new("Windows et pilotes", "Part du temps passée dans Windows plutôt que dans vos programmes."),
        _drivers = new("Réponse au matériel", "Interruptions et appels différés des pilotes. Une valeur qui reste haute peut causer des saccades."),
        _programs = new("Programmes en cours"), _switches = new("Changements de tâche", "Combien de fois par seconde les cœurs passent d'un thread à un autre.");
    private readonly List<(PcCore Tile, CpuCore Core)> _cores = new();
    private readonly Button _license;
    private double _peakWatts, _peakTemp;
    private readonly string _facts;

    private sealed class PcCore
    {
        public Border Root { get; }
        private readonly TextBlock _load = new() { FontSize = 15, FontWeight = FontWeights.SemiBold }, _sub = Dim("", 11.5);
        private readonly ProgressBar[] _bars;

        public PcCore(string name, int threads)
        {
            var title = Label(name).Tweak(t => t.TextTrimming = TextTrimming.CharacterEllipsis);
            DockPanel.SetDock(_load, Dock.Right);
            _bars = Enumerable.Range(0, threads).Select(_ => new ProgressBar { Style = Res<Style>("MiniBar"), Margin = new Thickness(0, 5, 0, 0) }).ToArray();
            _sub.TextWrapping = TextWrapping.NoWrap;
            _sub.Margin = new Thickness(0, 7, 0, 0);
            var stack = new StackPanel { Children = { new DockPanel { Children = { _load, title }, Margin = new Thickness(0, 0, 0, 2) } } };
            foreach (var b in _bars) stack.Children.Add(b);
            stack.Children.Add(_sub);
            Root = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(13, 10, 13, 11), Margin = new Thickness(5), Child = stack };
            Root.SetResourceReference(Border.BackgroundProperty, "CardAlt");
        }

        public void Show(PcMonitor.CoreUse c)
        {
            _load.Text = Percent(c.Percent);
            for (int i = 0; i < _bars.Length && i < c.Threads.Length; i++) _bars[i].Value = c.Threads[i];
            _sub.Text = (c.Mhz > 0 ? Ghz(c.Mhz) : "") + (c.Watts is double w ? $"  ·  {w:0.0} W" : "");
        }
    }

    public CpuSection()
    {
        _facts = PcSheet.CoresText() + (PcSheet.CachesText() is { Length: > 0 } caches ? "  ·  " + caches : "");
        _hero = new Hero("\uE950", HomeBar.ShortName(App.Sys.CpuName), new LiveChart(
            new ChartLine(App.Pc.CpuLoad, "Charge", Violet, Percent), new ChartLine(App.Pc.CpuHeat, "Température", Amber, v => $"{v:0} °C", false)) { Axis = v => $"{v:0}" });
        _license = PerfParts.Button("\uE9CA", "Afficher la température du processeur…", "GhostButton", () => { if (StatsOverlay.AskAmdLicense()) CpuTemp.Retry(); }, out _);
        _license.HorizontalAlignment = HorizontalAlignment.Left;
        _license.Margin = new Thickness(0, 12, 0, 0);
        _license.Visibility = Visibility.Collapsed;
        _hero.Below.Children.Add(_license);
        Children.Add(_hero.Root);
        Children.Add(Stats(_clock, _temp, _watts, _programs, _kernel, _drivers, _switches));

        var grid = new UniformGrid { Margin = new Thickness(-5, 0, -5, -5) };
        bool hybrid = CpuTopology.Hybrid;
        int best = CpuTopology.Cores.Max(c => c.Efficiency);
        foreach (var core in CpuTopology.Cores)
        {
            var tile = new PcCore($"Cœur {core.Index + 1}" + (hybrid ? core.Efficiency == best ? " · performant" : " · économe" : ""), core.Threads.Length);
            _cores.Add((tile, core));
            grid.Children.Add(tile.Root);
        }
        grid.SizeChanged += (_, e) => { if (e.WidthChanged) grid.Columns = Math.Clamp((int)(e.NewSize.Width / 190), 2, 8) is var n && n > 4 && _cores.Count == 8 ? n >= 8 ? 8 : 4 : n; };
        bool pairs = CpuTopology.Cores.Any(c => c.Threads.Length > 1);
        Children.Add(Block("Cœurs", grid).Tweak(h => h.ToolTip = pairs ? "Chaque cœur exécute deux threads : une barre par thread." : null));
    }

    public override void Show(PcMonitor.Snapshot s)
    {
        var c = s.Cpu;
        _hero.Set($"{c.Percent:0} %", _facts);
        _hero.Legend(0, Percent(c.Percent));
        _hero.Legend(1, c.Temp is double heat ? $"{heat:0} °C" : null);
        _hero.Chart.Refresh();
        int nominal = (int)(c.Cores.Count > 0 ? App.Pc.NominalMhz : 0);
        _clock.Set(c.Mhz > 0 ? Ghz(c.Mhz) : null, nominal > 0 ? $"{Ghz(nominal)} sans boost" : "");
        if (c.Temp is double t)
        {
            _peakTemp = Math.Max(_peakTemp, t);
            _temp.Set($"{t:0} °C", $"plus haut vu : {_peakTemp:0} °C", Heat(t, 85, 93));
        }
        else _temp.Set(null, c.TempStatus.Length > 0 ? c.TempStatus : "lecture…");
        _license.Visibility = c.Temp == null && CpuTemp.IsAmd && !App.Settings.Stats.AmdLicense ? Visibility.Visible : Visibility.Collapsed;
        if (c.Watts is double w) { _peakWatts = Math.Max(_peakWatts, w); _watts.Set($"{w:0} W", $"plus haut vu : {_peakWatts:0} W"); }
        else _watts.Set(null, "ce processeur ne la donne pas à Windows");
        _programs.Set($"{c.Processes:N0}", $"{c.Threads:N0} threads  ·  {c.Handles:N0} objets ouverts");
        _kernel.Set(Percent(c.Kernel), "du temps processeur");
        _drivers.Set($"{c.Drivers:0.00} %", c.Drivers > 3 ? "élevé" : "normal", c.Drivers > 3 ? "Warn" : null);
        _switches.Set($"{c.Switches:N0}", "par seconde");
        for (int i = 0; i < _cores.Count && i < c.Cores.Count; i++) _cores[i].Tile.Show(c.Cores[i]);
    }
}

/// <summary>Carte graphique : charge, températures, mémoire, moteurs ; l'autre circuit graphique du PC en dessous.</summary>
internal sealed class GpuSection : MonitoringSection
{
    private readonly Hero _hero;
    private readonly Stat _temp = new("Température"), _hot = new("Point chaud", "Capteur le plus chaud de la puce."), _watts = new("Puissance"), _clock = new("Fréquence"), _memoryClock = new("Fréquence mémoire"),
        _fan = new("Ventilateurs"), _volts = new("Tension"), _shared = new("Mémoire partagée", "RAM du PC prêtée à la carte graphique."), _link = new("Liaison");
    private readonly ProgressBar _vramBar = new() { Style = Res<Style>("MiniBar"), Height = 9, Margin = new Thickness(0, 8, 0, 7) };
    private readonly TextBlock _vram = new() { FontSize = 22, FontWeight = FontWeights.SemiBold }, _vramSub = Dim("", 11.5);
    private readonly StackPanel _engines = new(), _others = new();
    private readonly Dictionary<string, Meter> _meters = new();
    private readonly Border _othersCard;
    private PcSheet? _sheet;
    private double _peakTemp, _peakWatts;

    public GpuSection()
    {
        _hero = new Hero("\uE7F4", HomeBar.ShortName(App.Sys.GpuName), new LiveChart(
            new ChartLine(App.Pc.GpuLoad, "Charge", Green, Percent), new ChartLine(App.Pc.GpuHeat, "Température", Amber, v => $"{v:0} °C", false),
            new ChartLine(App.Pc.GpuHotspot, "Point chaud", Red, v => $"{v:0} °C", false), new ChartLine(App.Pc.GpuMemory, "Mémoire", Lilac, Percent, false)) { Axis = v => $"{v:0}" });
        Children.Add(_hero.Root);
        Children.Add(Stats(_temp, _hot, _watts, _clock, _memoryClock, _fan, _volts, _shared, _link));

        _vramBar.SetResourceReference(ProgressBar.ForegroundProperty, "GreenGradient");
        var memory = Block("Mémoire de la carte", new StackPanel { Children = { _vram, _vramBar, _vramSub } }, new Thickness(0, 0, 8, 0));
        var engines = Block("Moteurs", _engines, new Thickness(8, 0, 0, 0)).Tweak(b => b.ToolTip = "Chaque moteur de la carte travaille à part : le jeu occupe la 3D, une vidéo le décodeur, un enregistrement l'encodeur. La charge affichée en haut est celle du moteur le plus occupé.");
        var pair = new UniformGrid { Rows = 1, Margin = new Thickness(0, 16, 0, 0), Children = { memory, engines } };
        Children.Add(pair);
        _othersCard = Block("Autre circuit graphique", _others);
        Children.Add(_othersCard);
        Load();
    }

    private async void Load()
    {
        _sheet = await PcSheet.LoadAsync();
        if (App.Pc.Last is { } s) Show(s);
    }

    public override void Show(PcMonitor.Snapshot s)
    {
        if (s.MainGpu is not { } g) { _hero.Set("—", "Aucune carte graphique reconnue."); return; }
        var r = g.Reading;
        string sub = string.Join("  ·  ", new[] { r.MemoryTotal > 0 ? $"{Fmt.Bytes(r.MemoryTotal)} {r.MemoryType}".Trim() : "", _sheet?.GpuDriver ?? "", _sheet?.GpuDriverDate is { } d ? $"pilote du {d:dd/MM/yyyy}" : "" }.Where(x => x.Length > 0));
        _hero.Set(r.Usage is double u ? $"{u:0} %" : "—", sub, HomeBar.ShortName(r.Name));
        double? share = r is { MemoryUsed: long used, MemoryTotal: > 0 } ? Math.Min(100, used * 100.0 / r.MemoryTotal) : null;
        _hero.Legend(0, r.Usage is double load ? Percent(load) : null);
        _hero.Legend(1, r.Temp is double h ? $"{h:0} °C" : null);
        _hero.Legend(2, r.Hotspot is double hs ? $"{hs:0} °C" : null);
        _hero.Legend(3, share is double m ? Percent(m) : null);
        _hero.Chart.Refresh();

        const string silent = "non donnée par ce pilote";
        if (r.Temp is double t) { _peakTemp = Math.Max(_peakTemp, t); _temp.Set($"{t:0} °C", $"plus haut vu : {_peakTemp:0} °C", Heat(t, 85, 95)); } else _temp.Set(null, silent);
        if (r.Hotspot is double hot) _hot.Set($"{hot:0} °C", r.Temp is double core ? $"{hot - core:0} °C de plus que la puce" : "", Heat(hot, 100, 108)); else _hot.Set(null, silent);
        if (r.Watts is double w) { _peakWatts = Math.Max(_peakWatts, w); _watts.Set($"{w:0} W", (r.WholeCard ? "carte entière" : "puce seule") + $"  ·  pic {_peakWatts:0} W"); } else _watts.Set(null, silent);
        _clock.Set(r.Clock is int c ? $"{c:N0} MHz" : null, r.Clock == null ? silent : "puce graphique");
        _memoryClock.Set(r.MemoryClock is int mc ? $"{mc:N0} MHz" : null, r.MemoryClock == null ? silent : r.MemoryType);
        _fan.Set(r.FanRpm is int rpm ? rpm == 0 ? "À l'arrêt" : $"{rpm:N0} tr/min" : r.FanPercent is int p ? $"{p} %" : null, r.FanRpm == 0 ? "la carte est assez froide" : r is { FanRpm: null, FanPercent: null } ? silent : "");
        _volts.Set(r.Millivolts is int mv ? $"{mv / 1000.0:0.000} V" : null, r.Millivolts == null ? silent : "puce graphique");
        _shared.Set(Fmt.Bytes(g.Shared), "prise sur la RAM");
        _link.Set(_sheet is { Pcie.Length: > 0 } ? _sheet.Pcie : null, _sheet is { Pcie.Length: > 0 } ? "avec la carte mère" : "");

        _vram.Text = r.MemoryUsed is long v ? Fmt.Bytes(v) : "—";
        _vramBar.Value = share ?? 0;
        _vramSub.Text = r.MemoryTotal > 0 ? $"sur {Fmt.Bytes(r.MemoryTotal)}" + (share is double q ? $"  ·  {q:0} % utilisés" : "") : "";
        foreach (var (name, percent) in g.Engines)
        {
            if (!_meters.TryGetValue(name, out var meter)) { meter = _meters[name] = new Meter(name, "GreenGradient"); _engines.Children.Add(meter.Root); }
            meter.Set(percent, Percent(percent));
        }
        // Windows ne liste un moteur que si un programme l'utilise : sans programme, il est à zéro, pas à sa dernière valeur.
        foreach (var (name, meter) in _meters) if (!g.Engines.Any(e => e.Name == name)) meter.Set(0, Percent(0));

        var rest = s.Gpus.Where(x => !ReferenceEquals(x, g)).ToList();
        _othersCard.Visibility = rest.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        while (_others.Children.Count < rest.Count) _others.Children.Add(new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 4) });
        for (int i = 0; i < _others.Children.Count; i++)
        {
            var line = (TextBlock)_others.Children[i];
            if (i >= rest.Count) { line.Text = ""; continue; }
            var o = rest[i].Reading;
            line.Text = string.Join("  ·  ", new[] { o.Name.Trim() + (o.Integrated ? " (intégré au processeur)" : ""), o.Usage is double ou ? Percent(ou) : "", o.Temp is double ot ? $"{ot:0} °C" : "", o.Clock is int oc ? $"{oc:N0} MHz" : "" }.Where(x => x.Length > 0));
        }
    }
}

/// <summary>Mémoire : de quoi elle est remplie, ce qui est promis aux programmes, les barrettes, et le bouton pour la libérer.</summary>
internal sealed class MemorySection : MonitoringSection
{
    private readonly Hero _hero;
    private readonly Grid _bar = new() { Height = 16 };
    private readonly TextBlock[] _parts = new TextBlock[4];
    private readonly Stat _available = new("Disponible", "Libre tout de suite pour un programme : mémoire vide, plus le cache que Windows rend aussitôt."),
        _commit = new("Promise aux programmes", "Total réservé par les programmes. S'il atteint la limite, Windows leur refuse de la mémoire et ils se ferment."),
        _compressed = new("Compressée", "Pages peu utilisées que Windows garde compressées au lieu de les écrire sur le disque."),
        _pageFile = new("Fichier d'échange", "Part utilisée du fichier d'échange sur le disque."),
        _reads = new("Relectures du disque", "Pages relues depuis le disque chaque seconde : au chargement c'est normal, en continu la RAM manque."),
        _pools = new("Windows et pilotes", "Mémoire réservée par le noyau. La part non paginée ne quitte jamais la RAM : si elle gonfle sans fin, un pilote fuit.");
    private readonly TextBlock _result = Dim("", 12);
    private static readonly (string Name, string Tint)[] Slices = [("Utilisée", Pink), ("Modifiée", Amber), ("En cache", Cyan), ("Libre", "")];

    public MemorySection()
    {
        _hero = new Hero("\uE964", "Mémoire", new LiveChart(new ChartLine(App.Pc.MemoryLoad, "Utilisée", Pink, Percent), new ChartLine(App.Pc.Commit, "Promise aux programmes", Lilac, Percent, false)), RamCleanup.LabelledButton());
        _result.Visibility = Visibility.Collapsed;
        _result.Margin = new Thickness(0, 10, 0, 0);
        _hero.Below.Children.Add(_result);
        this.Bind<Action<RamCleaner.Result>>(h => RamCleanup.Done += h, h => RamCleanup.Done -= h, r => Dispatcher.BeginInvoke(() =>
        {
            _result.Visibility = Visibility.Visible;
            _result.Text = $"Dernière libération à {DateTime.Now:HH:mm} : {Fmt.Bytes(r.UsedBefore)} → {Fmt.Bytes(r.UsedAfter)}  ·  {r.Trimmed} programmes réduits, {r.Skipped} protégés" + (r.StandbyPurged ? "  ·  cache vidé" : "");
        }));
        Children.Add(_hero.Root);

        var legend = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < Slices.Length; i++)
        {
            _bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var slice = new Border { Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0), CornerRadius = new CornerRadius(i == 0 ? 8 : 0, i == 3 ? 8 : 0, i == 3 ? 8 : 0, i == 0 ? 8 : 0) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            if (Slices[i].Tint.Length > 0) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Slices[i].Tint)); slice.Background = brush; dot.Fill = brush; }
            else { slice.SetResourceReference(Border.BackgroundProperty, "Raise3"); dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Raise5"); }
            Grid.SetColumn(slice, i);
            _bar.Children.Add(slice);
            _parts[i] = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 24, 0) };
            legend.Children.Add(Row(dot, Dim(Slices[i].Name, 12.5).Tweak(t => t.TextWrapping = TextWrapping.NoWrap), _parts[i]));
        }
        Children.Add(Block("Contenu de la RAM", new StackPanel { Children = { _bar, legend } }));
        Children.Add(Stats(_available, _commit, _compressed, _pageFile, _reads, _pools));
        Modules();
    }

    private async void Modules()
    {
        var sheet = await PcSheet.LoadAsync();
        if (sheet.Memory.Count == 0) return;
        _hero.Set("—", sheet.MemoryText);
        _facts = sheet.MemoryText;
        var list = new StackPanel();
        foreach (var m in sheet.Memory)
        {
            int speed = m.Configured > 0 ? m.Configured : m.Speed;
            string made = PcSheet.Join(m.Maker, m.Part);
            var place = new TextBlock { Text = m.Locator.Length > 0 ? m.Locator : "Barrette", FontSize = 13, FontWeight = FontWeights.SemiBold, Width = 190, TextTrimming = TextTrimming.CharacterEllipsis };
            var text = Dim($"{m.SizeMB / 1024.0:0.#} Go {Checkup.MemoryKind(m.Type)}" + (speed > 0 ? $"  ·  {speed} MT/s" : "") + (made.Length > 0 ? $"  ·  {made}" : ""), 12.5);
            list.Children.Add(new DockPanel { Margin = new Thickness(0, 5, 0, 5), Children = { place, text } });
        }
        if (sheet.MemorySlots > sheet.Memory.Count) list.Children.Add(Dim(sheet.MemorySlots - sheet.Memory.Count is var free && free > 1 ? $"{free} emplacements libres sur {sheet.MemorySlots}." : $"Un emplacement libre sur {sheet.MemorySlots}.", 12).Tweak(t => t.Margin = new Thickness(0, 6, 0, 2)));
        Children.Add(Block("Barrettes", list));
        if (App.Pc.Last is { } s) Show(s);
    }
    private string _facts = "";

    public override void Show(PcMonitor.Snapshot s)
    {
        var m = s.Memory;
        _hero.Set($"{m.Percent:0} %", _facts.Length > 0 ? _facts : $"{Fmt.Bytes(m.Total)} au total");
        _hero.Legend(0, $"{Fmt.Bytes(m.Total - m.Available)} sur {Fmt.Bytes(m.Total)}");
        _hero.Legend(1, m.CommitLimit > 0 ? $"{Fmt.Bytes(m.Committed)} sur {Fmt.Bytes(m.CommitLimit)}" : null);
        _hero.Chart.Refresh();
        long[] sizes = [m.Used, m.Modified, m.Cached, m.Free];
        for (int i = 0; i < 4; i++)
        {
            _bar.ColumnDefinitions[i].Width = new GridLength(Math.Max(0, sizes[i]), GridUnitType.Star);
            _parts[i].Text = Fmt.Bytes(sizes[i]);
        }
        double free = m.Total > 0 ? m.Available * 100.0 / m.Total : 100;
        _available.Set(Fmt.Bytes(m.Available), $"{free:0} % de la RAM", free < 8 ? "Bad" : free < 15 ? "Warn" : null);
        double promised = m.CommitLimit > 0 ? m.Committed * 100.0 / m.CommitLimit : 0;
        _commit.Set($"{promised:0} %", $"{Fmt.Bytes(m.Committed)} sur {Fmt.Bytes(m.CommitLimit)}", promised >= 95 ? "Bad" : promised >= 88 ? "Warn" : null);
        _compressed.Set(Fmt.Bytes(m.Compressed), "tenue en RAM");
        _pageFile.Set(m.PageFile is double p ? Percent(p) : null, m.PageFile == null ? "désactivé" : "du fichier d'échange");
        _reads.Set($"{m.DiskReads:N0}", "pages par seconde");
        _pools.Set(Fmt.Bytes(m.Nonpaged + m.Paged), $"dont {Fmt.Bytes(m.Nonpaged)} non paginés");
    }
}

/// <summary>Stockage : les cartes de disque, avec leurs débits en courbe et leur temps de réponse.</summary>
internal sealed class DiskSection : MonitoringSection
{
    private readonly StackPanel _panel = new() { Margin = new Thickness(0, -16, 0, 0) };
    private readonly Dictionary<int, DiskCard> _cards = new();
    private readonly Dictionary<int, (LiveChart Chart, TextBlock Facts)> _live = new();

    public DiskSection() => Children.Add(_panel);

    private void Create(int index, DiskCard card)
    {
        var (read, write) = App.Pc.Disk(index);
        var chart = new LiveChart(new ChartLine(read, "Lecture", Cyan, Rate), new ChartLine(write, "Écriture", Pink, Rate)) { Maximum = 0, Floor = 10 << 20, Axis = Rate, Height = 150, Margin = new Thickness(0, 16, 0, 0) };
        var facts = Dim("", 12).Tweak(t => { t.VerticalAlignment = VerticalAlignment.Center; t.TextAlignment = TextAlignment.Right; });
        var legend = Row();
        foreach (var line in chart.Lines)
            legend.Children.Add(Row(new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(line.Color), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center }, Dim(line.Name, 12.5)).Tweak(r => r.Margin = new Thickness(0, 0, 20, 0)));
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(legend, Dock.Left);
        foot.Children.Add(legend);
        foot.Children.Add(facts);
        card.Extra.Children.Add(chart);
        card.Extra.Children.Add(foot);
        _live[index] = (chart, facts);
    }

    public override void Show(PcMonitor.Snapshot s)
    {
        var last = App.Disk.Last;
        DiskCard.Sync(this, _panel, _cards, last.Disks, Create);
        foreach (var d in last.Disks)
        {
            _cards[d.Index].Update(d, last.Activity.GetValueOrDefault(d.Index));
            var (chart, facts) = _live[d.Index];
            chart.Refresh();
            if (s.Disks.GetValueOrDefault(d.Index) is { } u)
                facts.Text = $"Temps de réponse : {(u.Operations < .5 ? "au repos" : u.Milliseconds < .1 ? "moins de 0,1 ms" : $"{u.Milliseconds:0.0} ms")}  ·  {u.Operations:N0} opérations par seconde  ·  {u.Queue:0} en attente";
        }
    }
}

/// <summary>Réseau : débits de la carte qui sort sur Internet.</summary>
internal sealed class NetworkSection : MonitoringSection
{
    private readonly Hero _hero;
    private readonly Stat _received = new("Reçu", "Depuis que la carte réseau est active."), _sent = new("Envoyé", "Depuis que la carte réseau est active."), _speed = new("Vitesse du lien", "Vitesse entre ce PC et la box ou le routeur, pas celle d'Internet."),
        _wifi = new("Signal Wi-Fi"), _address = new("Adresse locale"), _gateway = new("Box ou routeur"), _dns = new("Serveurs DNS");
    private int _tick;
    private double _peakDown, _peakUp;

    public NetworkSection()
    {
        var open = PerfParts.Button("\uE8A7", "Ping et réglages", "GhostButton", () => App.Shell?.Navigate("reseau"), out _);
        open.Padding = new Thickness(13, 7, 15, 7);
        _hero = new Hero("\uE701", "Réseau", new LiveChart(new ChartLine(App.Pc.Down, "Réception", Cyan, Bits), new ChartLine(App.Pc.Up, "Envoi", Lilac, Bits)) { Maximum = 0, Floor = 125_000, Axis = Bits }, open);
        Children.Add(_hero.Root);
        Children.Add(Stats(_received, _sent, _speed, _wifi, _address, _gateway, _dns));
        _wifi.Root.Visibility = Visibility.Collapsed;
    }

    /// <summary>Débit en bits, l'unité des offres Internet.</summary>
    internal static string Bits(double bytesPerSecond)
    {
        double bits = bytesPerSecond * 8;
        return bits >= 1e9 ? $"{bits / 1e9:0.00} Gb/s" : bits >= 1e6 ? $"{bits / 1e6:0.0} Mb/s" : $"{bits / 1e3:0} kb/s";
    }

    public override void Show(PcMonitor.Snapshot s)
    {
        if (s.Network is not { } n)
        {
            _hero.Set("—", "Aucune connexion active.");
            _hero.Legend(0, null);
            _hero.Legend(1, null);
            foreach (var old in new[] { _received, _sent, _speed, _wifi, _address, _gateway, _dns }) old.Set(null);
            return;
        }
        _peakDown = Math.Max(_peakDown, n.Down); _peakUp = Math.Max(_peakUp, n.Up);
        _hero.Icon = n.Link.Wifi ? "\uE701" : "\uE839";
        _hero.Set(Bits(n.Down), $"{n.Link.Name}  ·  {n.Link.Description}");
        _hero.Legend(0, Bits(n.Down));
        _hero.Legend(1, Bits(n.Up));
        _hero.Chart.Refresh();
        _received.Set(Fmt.Bytes(n.Received), $"plus haut vu : {Bits(_peakDown)}");
        _sent.Set(Fmt.Bytes(n.Sent), $"plus haut vu : {Bits(_peakUp)}");
        _speed.Set(NetworkService.SpeedText(n.Link.Speed), n.Link.Wifi ? "Wi-Fi" : "câble");
        _address.Set(n.Link.Address, "sur votre réseau");
        _gateway.Set(n.Link.Gateway, "passerelle");
        _dns.Set(n.Link.Dns.Length > 0 ? n.Link.Dns[0] : null, string.Join("  ·  ", n.Link.Dns.Skip(1).Take(3)));
        _wifi.Root.Visibility = n.Link.Wifi ? Visibility.Visible : Visibility.Collapsed;
        if (n.Link.Wifi && _tick++ % 5 == 0) Signal();
    }

    private async void Signal()
    {
        var w = await Task.Run(() => { try { return Checkup.Wifi(); } catch { return null; } });
        if (w != null) _wifi.Set($"{w.Quality} %", $"{w.Ssid}  ·  canal {w.Channel}", w.Quality < 40 ? "Bad" : w.Quality < 60 ? "Warn" : null);
    }
}

/// <summary>Programmes les plus gourmands, triés par processeur, mémoire, carte graphique ou disque.</summary>
internal sealed class ProgramSection : MonitoringSection
{
    private static readonly (string Key, string Text)[] Orders = [("cpu", "Processeur"), ("ram", "Mémoire"), ("gpu", "Carte graphique"), ("disk", "Disque")];
    private static string _order = "cpu";
    private readonly List<Line> _lines = new();
    private readonly TextBlock[] _heads = new TextBlock[5];
    private static readonly double[] Widths = [100, 105, 105, 105, 115];

    private sealed class Line
    {
        public Grid Root { get; } = new() { Height = 42 };
        private readonly Image _icon = new() { Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBlock _plain = Glyph("\uECAA", 17).Tweak(g => { g.HorizontalAlignment = HorizontalAlignment.Left; g.Margin = new Thickness(2, 0, 0, 0); g.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"); });
        private readonly TextBlock _name = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _count = Dim("", 11.5);
        private readonly TextBlock[] _cells = new TextBlock[5];
        private string _exe = "";

        public Line()
        {
            Columns(Root);
            _count.VerticalAlignment = VerticalAlignment.Center;
            _count.Margin = new Thickness(8, 0, 0, 0);
            _count.TextWrapping = TextWrapping.NoWrap;
            var name = new DockPanel { LastChildFill = false, Children = { _name, _count } };
            Grid.SetColumn(name, 1);
            Root.Children.Add(_plain);
            Root.Children.Add(_icon);
            Root.Children.Add(name);
            for (int i = 0; i < 5; i++)
            {
                _cells[i] = new TextBlock { FontSize = 13, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(_cells[i], i + 2);
                Root.Children.Add(_cells[i]);
            }
            var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), IsHitTestVisible = false };
            line.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            Grid.SetColumnSpan(line, 7);
            Root.Children.Add(line);
            Root.Background = Brushes.Transparent;
            Root.SizeChanged += (_, e) => { if (e.WidthChanged) _name.MaxWidth = Math.Max(60, e.NewSize.Width - 34 - Widths.Sum() - 46); };
        }

        /// <summary>Un service de Windows n'a pas d'icône : le symbole d'application ordinaire tient la place.</summary>
        private void Name(ProgramNames known)
        {
            _name.Text = known.Name;
            _icon.Source = known.Icon;
            _plain.Visibility = known.Icon == null ? Visibility.Visible : Visibility.Hidden;
        }

        public void Show(PcMonitor.ProgramUse? p, int sorted)
        {
            Root.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
            if (p == null) return;
            if (_exe != p.Exe)
            {
                _exe = p.Exe;
                var known = ProgramNames.Get(p.Exe, p.Path);
                Name(known);
                Root.ToolTip = p.Path ?? p.Exe;
                if (!known.Ready) known.Loaded += () => { if (_exe == p.Exe) Name(known); };
            }
            _count.Text = p.Count > 1 ? $"{p.Count} processus" : "";
            string[] text = [Percent(p.Cpu), Fmt.Bytes(p.Memory), p.Gpu > 0 ? Percent(p.Gpu) : "—", p.GpuMemory > 0 ? Fmt.Bytes(p.GpuMemory) : "—", p.Disk >= 1024 ? Rate(p.Disk) : "—"];
            for (int i = 0; i < 5; i++)
            {
                _cells[i].Text = text[i];
                _cells[i].SetResourceReference(TextBlock.ForegroundProperty, i == sorted ? "Text" : "TextDim");
                _cells[i].FontWeight = i == sorted ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
    }

    private static void Columns(Grid g)
    {
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (double w in Widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
    }

    public ProgramSection()
    {
        var chips = Row();
        foreach (var (key, text) in Orders)
        {
            var b = MonitoringView.Segment(text, "MonitoringOrder", 12);
            b.IsChecked = key == _order;
            b.Checked += (_, _) => { _order = key; if (App.Pc.Last is { } s) Show(s); };
            chips.Children.Add(b);
        }
        var title = new TextBlock { Text = "Programmes les plus gourmands", FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(chips, Dock.Right);
        top.Children.Add(chips);
        top.Children.Add(title);
        var head = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        Columns(head);
        string[] names = ["Processeur", "Mémoire", "Carte graph.", "VRAM", "Disque"];
        for (int i = 0; i < 5; i++) { _heads[i] = Label(names[i]); _heads[i].TextAlignment = TextAlignment.Right; Grid.SetColumn(_heads[i], i + 2); head.Children.Add(_heads[i]); }
        var rows = new StackPanel { Children = { top, head } };
        for (int i = 0; i < PcMonitor.Shown; i++) { var line = new Line(); _lines.Add(line); rows.Children.Add(line.Root); }
        Children.Add(new Border { Style = Res<Style>("CardBorder"), Child = rows });
        Children.Add(Dim("La colonne Disque compte tout ce que le programme lit et écrit, réseau et canaux internes compris. Le Gestionnaire des tâches (Ctrl + Maj + Échap) permet de fermer un programme.", 12).Tweak(t => t.Margin = new Thickness(4, 12, 0, 0)));
    }

    /// <summary>Tri stable : à égalité, le plus gros en mémoire, pour que la liste ne danse pas à chaque seconde.</summary>
    internal static List<PcMonitor.ProgramUse> Sort(IEnumerable<PcMonitor.ProgramUse> all, string order) => (order switch
    {
        "ram" => all.OrderByDescending(p => p.Memory),
        "gpu" => all.Where(p => p.Gpu > 0 || p.GpuMemory > 0).OrderByDescending(p => Math.Round(p.Gpu, 1)).ThenByDescending(p => p.GpuMemory),
        "disk" => all.Where(p => p.Disk >= 1024).OrderByDescending(p => p.Disk),
        _ => all.OrderByDescending(p => Math.Round(p.Cpu, 1)).ThenByDescending(p => p.Memory),
    }).Take(PcMonitor.Shown).ToList();

    public override void Show(PcMonitor.Snapshot s)
    {
        int sorted = _order switch { "ram" => 1, "gpu" => 2, "disk" => 4, _ => 0 };
        for (int i = 0; i < 5; i++) _heads[i].SetResourceReference(TextBlock.ForegroundProperty, i == sorted ? "Accent" : "TextDim");
        var list = Sort(s.Programs, _order);
        for (int i = 0; i < _lines.Count; i++) _lines[i].Show(i < list.Count ? list[i] : null, sorted);
    }
}

/// <summary>Nom clair et icône d'un programme, lus une fois dans son exécutable, hors du fil de l'interface.</summary>
internal sealed class ProgramNames
{
    private static readonly Dictionary<string, ProgramNames> Known = new(StringComparer.OrdinalIgnoreCase);
    public string Name { get; private set; } = "";
    public ImageSource? Icon { get; private set; }
    public bool Ready { get; private set; }
    public event Action? Loaded;

    /// <summary>À appeler depuis le fil de l'interface.</summary>
    public static ProgramNames Get(string exe, string? path)
    {
        if (Known.TryGetValue(exe, out var p)) return p;
        p = Known[exe] = new ProgramNames { Name = Plain(exe), Ready = path == null };
        if (path != null) p.Load(path);
        return p;
    }

    internal static string Plain(string exe) => exe switch
    {
        "System" => "Système",
        "Memory Compression" or "MemCompression" => "Mémoire compressée",
        "Registry" => "Registre de Windows",
        "Secure System" => "Système sécurisé",
        "svchost.exe" => "Services de Windows",
        "MsMpEng.exe" => "Antivirus Microsoft Defender",
        "services.exe" => "Gestionnaire des services",
        "csrss.exe" => "Sous-système de Windows",
        "lsass.exe" => "Connexion à Windows",
        "dwm.exe" => "Affichage du bureau",
        _ => exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe,
    };

    private async void Load(string path)
    {
        string? text = await Task.Run(() =>
        {
            try { var v = FileVersionInfo.GetVersionInfo(path); return new[] { v.FileDescription, v.ProductName }.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim(); }
            catch { return null; }
        });
        Icon = await IconExtractor.LoadAsync(path);
        if (text != null) Name = text;
        Ready = true;
        Loaded?.Invoke();
        Loaded = null;
    }
}

/// <summary>Fiche des composants, à copier d'un clic.</summary>
internal sealed class SheetSection : MonitoringSection
{
    private readonly UniformGrid _grid = new() { Margin = new Thickness(-8, -8, -8, 0) };
    private PcSheet? _sheet;
    private IReadOnlyList<SheetScreen> _screens = [];
    private int _shownDisks = -1;
    private readonly TextBlock _note = Dim("", 12);
    private bool _waiting;

    public SheetSection()
    {
        var copy = PerfParts.Button("\uE8C8", "Copier la fiche", "GhostButton", Copy, out _);
        copy.Margin = new Thickness(0);
        copy.ToolTip = "Copie la liste des composants en texte, sans nom de PC ni numéro de série : prête à coller dans un message.";
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = "Composants du PC", FontSize = 16, FontWeight = FontWeights.SemiBold }, _note } };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(copy, Dock.Right);
        top.Children.Add(copy);
        top.Children.Add(title);
        Children.Add(top);
        Children.Add(_grid);
        _grid.SizeChanged += (_, e) => { if (e.WidthChanged) _grid.Columns = e.NewSize.Width < 820 ? 1 : 2; };
        Children.Add(Dim("Ventilateurs du boîtier, tensions et températures de la carte mère : Windows ne les donne à aucun programme sans un pilote tiers ajouté au système. AstraHub n'en installe pas, donc ces valeurs ne sont pas affichées.", 12).Tweak(t => t.Margin = new Thickness(4, 14, 0, 0)));
        // Les réponses arrivent d'internet, une par une et hors de ce fil : une seule remise à jour de la page à la fois.
        Action answered = () => { if (!_waiting) { _waiting = true; Dispatcher.BeginInvoke(() => { _waiting = false; if (IsVisible) Fill(); }); } };
        IsVisibleChanged += (_, _) =>
        {
            App.Parts.Changed -= answered;
            if (!IsVisible) return;
            App.Parts.Changed += answered;
            Load();
        };
    }

    private async void Load()
    {
        _sheet = await PcSheet.LoadAsync();
        _screens = await Task.Run(() => { try { return PcSheet.ReadScreens(); } catch { return []; } });   // un écran se branche et change de mode
        Fill();
    }

    public override void Show(PcMonitor.Snapshot s) { if (_sheet != null && App.Disk.Last.Disks.Count != _shownDisks) Fill(); }

    private void Fill()
    {
        if (_sheet is not { } p) return;
        App.Parts.Check(p, App.Disk.Last.Disks);
        _note.Text = "Ce que le BIOS, Windows et les pilotes déclarent." + (App.Parts.Checking ? "  Recherche de nouvelles versions…" : App.Parts.CheckedAt is { } at ? $"  Nouvelles versions vérifiées à {at:HH:mm}." : "");
        _grid.Children.Clear();
        void Add(string glyph, string label, string main, params string[] lines) => AddPart(glyph, label, main, null, lines);
        void AddPart(string glyph, string label, string main, PartUpdate? update, params string[] lines)
        {
            if (main.Length == 0) return;
            var icon = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top,
                Child = Glyph(glyph, 18).Tweak(g => { g.HorizontalAlignment = HorizontalAlignment.Center; g.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); }) };
            icon.SetResourceReference(Border.BackgroundProperty, "AccentWash");
            var text = new StackPanel { Children = { Label(label), new TextBlock { Text = main, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 1) } } };
            foreach (string line in lines.Where(l => l.Length > 0)) text.Children.Add(Dim(line, 12.5).Tweak(t => t.Margin = new Thickness(0, 2, 0, 0)));
            if (update != null && Hint(update) is { } hint) text.Children.Add(hint);
            DockPanel.SetDock(icon, Dock.Left);
            _grid.Children.Add(new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(8), Child = new DockPanel { Children = { icon, text } } });
        }
        Add("\uE950", "Processeur", p.Cpu, PcSheet.CoresText(), PcSheet.CachesText(), string.Join("  ·  ", new[] { p.BaseMhz > 0 ? $"{Ghz(p.BaseMhz)} sans boost" : "", p.Socket.Length > 0 ? "support " + p.Socket : "" }.Where(x => x.Length > 0)));
        foreach (var g in p.Gpus)
        {
            bool main = !Checkup.IsIntegrated(g);
            AddPart("\uE7F4", main ? "Carte graphique" : "Circuit graphique intégré", g.Name.Trim(), g == p.Gpus.FirstOrDefault(x => !Checkup.IsIntegrated(x)) ? App.Parts.Of(PartUpdates.Gpu) : null, g.Vram > 0 ? $"{Fmt.Bytes(g.Vram)} de mémoire" : "",
                main ? string.Join("  ·  ", new[] { p.GpuDriver, p.GpuDriverDate is { } d ? $"du {d:dd/MM/yyyy}" : "" }.Where(x => x.Length > 0)) : "", main ? p.Pcie : "");
        }
        Add("\uE964", "Mémoire", p.MemoryText, string.Join("  ·  ", p.Memory.Select(m => PcSheet.Join(m.Maker, m.Part)).Where(x => x.Length > 0).Distinct()),
            p.MemorySlots > 0 ? $"{p.Memory.Count} emplacements occupés sur {p.MemorySlots}" : "");
        AddPart("\uE9F5", "Carte mère", p.Board.Length > 0 ? p.Board : p.Machine, App.Parts.Of(PartUpdates.Bios), p.Board.Length > 0 ? p.Machine : "", p.Bios.Length > 0 ? $"BIOS {p.Bios}" + (p.BiosDate is { } b ? $" du {b:dd/MM/yyyy}" : "") : "");
        var disks = App.Disk.Last.Disks;
        _shownDisks = disks.Count;
        foreach (var d in disks) AddPart("\uEDA2", d.IsSsd ? "SSD" : "Disque dur", d.Model, App.Parts.Of(PartUpdates.Disk(d)), $"{d.Bus}  ·  {Fmt.Bytes(d.Size)}" + (d.Firmware.Length > 0 ? "  ·  micrologiciel " + d.Firmware : ""), d.Volumes.Count > 0 ? string.Join("  ·  ", d.Volumes.Select(v => $"{v.Letter} {Fmt.Bytes(v.Free)} libres")) : "");
        foreach (var s in _screens)
            Add("\uE7F4", "Écran", s.Name.Length > 0 ? s.Name : "Écran", $"{s.Width} × {s.Height} à {s.Hz} Hz" + (s.MaxHz > s.Hz ? $" (jusqu'à {s.MaxHz} Hz)" : ""), s.Hdr ? "HDR actif" : s.HdrSupported ? "HDR possible, désactivé" : "sans HDR");
        AddPart("\uE770", "Système", p.Windows, App.Parts.Of(PartUpdates.Windows), p.Installed is { } i ? $"installé ou mis à niveau le {i:dd/MM/yyyy}" : "");
    }

    /// <summary>Ligne sous un composant : verte et cliquable quand une nouvelle version existe, grise sinon.</summary>
    private static FrameworkElement? Hint(PartUpdate u)
    {
        if (u.State == PartState.Checking) return null;
        bool newer = u.State == PartState.Newer, link = u.Url.Length > 0;
        string color = newer ? "Good" : "TextDim";
        var text = new TextBlock { FontSize = 12.5, FontWeight = newer ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, Text = u.Text + (u.When.Length > 0 ? "  ·  " + u.When : "") };
        text.SetResourceReference(TextBlock.ForegroundProperty, color);
        var icon = Glyph(newer ? "\uE74A" : u.State == PartState.UpToDate ? "\uE73E" : u.State == PartState.Manual ? "\uE8A7" : "\uE783", 11).Tweak(g => { g.Margin = new Thickness(0, 3, 7, 0); g.VerticalAlignment = VerticalAlignment.Top; });
        icon.SetResourceReference(TextBlock.ForegroundProperty, color);
        DockPanel.SetDock(icon, Dock.Left);
        var row = new DockPanel { Background = Brushes.Transparent, Children = { icon, text } };
        FrameworkElement line = row;
        if (link)
        {
            // Un vrai bouton, sans décor : il se prend aussi au clavier.
            var frame = new FrameworkElementFactory(typeof(ContentPresenter));
            var button = new Button { Content = row, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Template = new ControlTemplate(typeof(Button)) { VisualTree = frame } };
            button.MouseEnter += (_, _) => text.TextDecorations = TextDecorations.Underline;
            button.MouseLeave += (_, _) => text.TextDecorations = null;
            button.Click += (_, _) => Admin.OpenInBackground(u.Url, null, null);
            System.Windows.Automation.AutomationProperties.SetName(button, text.Text);
            line = button;
        }
        line.Margin = new Thickness(0, 6, 0, 0);
        if (u.Tip.Length > 0) line.ToolTip = u.Tip;
        return line;
    }

    private void Copy()
    {
        if (_sheet == null) return;
        try { Clipboard.SetText(_sheet.ToText(App.Disk.Last.Disks, _screens)); App.Toast("Fiche du PC copiée."); }
        catch (Exception e) { Log.Error("Copie de la fiche", e); App.Toast("Le presse-papiers est occupé, réessayez.", true); }
    }
}
