using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Monitoring : tout ce que le PC mesure, en direct. Une vue d'ensemble, puis une page par composant avec ses courbes, les
/// programmes les plus gourmands et la fiche des composants. Rien n'est mesuré quand l'onglet n'est pas à l'écran.
/// </summary>
public sealed class MonitoringView : UserControl
{
    private readonly record struct Page(string Key, string Text, Func<MonitoringSection?> Create);

    private static readonly Page[] Pages =
    [
        new("ensemble", "Vue d'ensemble", () => null),
        new("cpu", "Processeur", () => new CpuSection()),
        new("gpu", "Carte graphique", () => new GpuSection()),
        new("ram", "Mémoire", () => new MemorySection()),
        new("disques", "Stockage", () => new DiskSection()),
        new("reseau", "Réseau", () => new NetworkSection()),
        new("programmes", "Programmes", () => new ProgramSection()),
        new("composants", "Composants", () => new SheetSection()),
    ];

    private readonly Dictionary<string, RadioButton> _tabs = new();
    private readonly Dictionary<string, FrameworkElement> _built = new();
    private readonly ScrollViewer _scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(0, 0, -18, 0) };
    private readonly ContentControl _host = new() { Focusable = false, Margin = new Thickness(0, 0, 18, 24) };
    private readonly TextBlock _uptime = Dim("", 12);
    private static string _lastPage = "ensemble";
    internal string Current { get; private set; } = "";

    public MonitoringView()
    {
        var tabs = new WrapPanel();
        foreach (var page in Pages)
        {
            var tab = Segment(page.Text, "Monitoring");
            System.Windows.Automation.AutomationProperties.SetName(tab, page.Text);
            System.Windows.Automation.AutomationProperties.SetAutomationId(tab, "Monitoring-" + page.Key);
            tab.Checked += (_, _) => Show(page.Key);
            _tabs[page.Key] = tab;
            tabs.Children.Add(tab);
        }
        var bar = new Border { CornerRadius = new CornerRadius(13), Padding = new Thickness(4), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Child = tabs };
        bar.SetResourceReference(Border.BackgroundProperty, "Raise0");
        bar.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _uptime.VerticalAlignment = VerticalAlignment.Center;
        _uptime.TextWrapping = TextWrapping.NoWrap;
        _uptime.Margin = new Thickness(18, 0, 0, 0);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(_uptime, Dock.Right);
        head.Children.Add(_uptime);
        head.Children.Add(bar);
        _scroller.Content = _host;
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        root.Children.Add(_scroller);
        Content = root;

        SizeChanged += (_, e) => { if (e.WidthChanged) _uptime.Visibility = e.NewSize.Width < 1120 ? Visibility.Collapsed : Visibility.Visible; };
        this.BindVisible<Action<PcMonitor.Snapshot>>(h => App.Pc.Updated += h, h => App.Pc.Updated -= h, s => Dispatcher.BeginInvoke(() => OnUpdate(s)));
        IsVisibleChanged += (_, _) =>
        {
            App.MonitoringVisible = IsVisible;
            App.UpdateMonitoring();
            if (IsVisible) Uptime();
        };
        Open(_lastPage);
    }

    private static Style? _segment;

    /// <summary>Sélecteur en segments, comme celui de « Mes performances », aux couleurs du thème.</summary>
    internal static RadioButton Segment(string text, string group, double size = 12.5) =>
        new() { Style = _segment ??= SegmentStyle(), GroupName = group, Content = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold } };

    private static Style SegmentStyle()
    {
        var t = new ControlTemplate(typeof(RadioButton));
        var b = new FrameworkElementFactory(typeof(Border), "Pad");
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        b.SetValue(Border.PaddingProperty, new Thickness(14, 7, 14, 8));
        b.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        b.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        t.VisualTree = b;
        t.Triggers.Add(new Trigger { Property = IsMouseOverProperty, Value = true, Setters = { new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Raise2"), "Pad") } });
        t.Triggers.Add(new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true, Setters = { new Setter(Border.BackgroundProperty, new DynamicResourceExtension("Text"), "Pad") } });
        // Le texte est l'enfant logique du bouton : sa couleur vient du bouton, pas du cadre du modèle.
        return new Style(typeof(RadioButton))
        {
            Setters = { new Setter(TemplateProperty, t), new Setter(ForegroundProperty, new DynamicResourceExtension("TextDim")), new Setter(CursorProperty, Cursors.Hand), new Setter(FocusVisualStyleProperty, Res<Style>("GlassKeyboardFocus")) },
            Triggers =
            {
                new Trigger { Property = IsMouseOverProperty, Value = true, Setters = { new Setter(ForegroundProperty, new DynamicResourceExtension("Text")) } },
                new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true, Setters = { new Setter(ForegroundProperty, new DynamicResourceExtension("Bg0")) } },
            },
        };
    }

    public void Open(string key)
    {
        if (!_tabs.TryGetValue(key, out var tab)) return;
        if (tab.IsChecked == true) Show(key); else tab.IsChecked = true;
    }

    private void Show(string key)
    {
        if (Current == key) return;
        Current = _lastPage = key;
        if (!_built.TryGetValue(key, out var page))
        {
            page = Pages.First(p => p.Key == key).Create();
            if (page == null)
            {
                var overview = new PcOverview();
                overview.Opened += Open;
                string names = string.Join("  ·  ", new[] { Environment.MachineName, App.Sys.CpuName, App.Sys.GpuName }.Where(s => s.Length > 0));
                page = new StackPanel { Children = { Dim(names, 12.5).Tweak(t => t.Margin = new Thickness(2, 0, 0, 12)), overview } };
            }
            _built[key] = page;
        }
        _host.Content = page;
        _scroller.ScrollToVerticalOffset(0);
        if (page is MonitoringSection section && App.Pc.Last is { } s) section.Show(s);
    }

    private void OnUpdate(PcMonitor.Snapshot s)
    {
        if (!IsVisible) return;
        Uptime();
        if (_host.Content is MonitoringSection section) section.Show(s);
    }

    /// <summary>Temps depuis le dernier vrai démarrage de Windows (le démarrage rapide ne le remet pas à zéro).</summary>
    private void Uptime()
    {
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        string text = "Allumé depuis " + (up.TotalDays >= 1 ? $"{(int)up.TotalDays} j {up.Hours} h" : up.TotalHours >= 1 ? $"{up.Hours} h {up.Minutes:00}" : $"{up.Minutes} min");
        if (_uptime.Text != text) _uptime.Text = text;
    }
}

/// <summary>Page d'un composant : construite à la première visite, mise à jour à chaque relevé tant qu'elle est affichée.</summary>
internal abstract class MonitoringSection : StackPanel
{
    public abstract void Show(PcMonitor.Snapshot s);

    protected const string Violet = "Accent", Green = "#34D399", Pink = "#F472B6", Amber = "#FBBF24", Red = "#F87171", Cyan = "#22D3EE", Lilac = "#A78BFA";

    /// <summary>Une valeur et son explication, comme les cases des cartes de disque.</summary>
    internal sealed class Stat
    {
        public StackPanel Root { get; }
        private readonly TextBlock _value = new() { Text = "—", FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _sub = new() { Style = Res<Style>("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };

        public Stat(string label, string? tip = null)
        {
            Root = new StackPanel { Margin = new Thickness(10, 0, 10, 0), Background = Brushes.Transparent, Children = { new TextBlock { Text = label.ToUpperInvariant(), Style = Res<Style>("Label"), TextTrimming = TextTrimming.CharacterEllipsis }, _value, _sub } };
            if (tip != null) Root.ToolTip = tip;
        }

        public void Set(string? value, string sub = "", string? color = null)
        {
            string text = value ?? "—";
            if (_value.Text != text) _value.Text = text;
            if (_sub.Text != sub) _sub.Text = sub;
            _value.SetResourceReference(TextBlock.ForegroundProperty, value == null ? "TextDim" : color ?? "Text");
        }
    }

    /// <summary>Carte de valeurs, sur autant de colonnes que la largeur le permet.</summary>
    protected static Border Stats(params Stat[] stats)
    {
        var grid = new UniformGrid { Margin = new Thickness(-10, -9, -10, -9) };
        foreach (var s in stats) { s.Root.Margin = new Thickness(10, 9, 10, 9); grid.Children.Add(s.Root); }
        grid.SizeChanged += (_, e) => { if (e.WidthChanged) grid.Columns = Balanced(stats.Count(s => s.Root.Visibility == Visibility.Visible), Math.Clamp((int)(e.NewSize.Width / 205), 2, 6)); };
        return new Border { Style = Res<Style>("CardBorder"), Margin = new Thickness(0, 16, 0, 0), Child = grid };
    }

    /// <summary>Colonnes pour <paramref name="count"/> cases sans en laisser une seule sur la dernière ligne : 7 cases, 4 + 3 plutôt que 6 + 1.</summary>
    internal static int Balanced(int count, int most)
    {
        if (count <= most) return Math.Max(1, count);
        int rows = (count + most - 1) / most;
        return (count + rows - 1) / rows;
    }

    /// <summary>Carte titrée, aux marges des autres cartes de la page.</summary>
    protected static Border Block(string title, UIElement body, Thickness? margin = null) => new()
    {
        Style = Res<Style>("CardBorder"), Margin = margin ?? new Thickness(0, 16, 0, 0),
        Child = new StackPanel { Children = { Label(title).Tweak(t => { t.Margin = new Thickness(0, 0, 0, 10); t.HorizontalAlignment = HorizontalAlignment.Left; }), body } },
    };

    /// <summary>Carte principale : icône, nom, valeur en grand, courbes, légende en direct et durée affichée.</summary>
    protected sealed class Hero
    {
        public Border Root { get; }
        public LiveChart Chart { get; }
        public StackPanel Below { get; } = new();
        private readonly TextBlock _title = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _sub = Dim("", 12);
        private readonly TextBlock _icon;
        private readonly TextBlock _big = new() { FontSize = 34, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        private readonly Dictionary<ChartLine, TextBlock> _values = new();

        public Hero(string glyph, string title, LiveChart chart, UIElement? action = null)
        {
            Chart = chart;
            chart.Height = 230;
            _title.Text = title;
            var icon = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 14, 0),
                Child = _icon = Glyph(glyph, 20).Tweak(g => { g.HorizontalAlignment = HorizontalAlignment.Center; g.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); }) };
            icon.SetResourceReference(Border.BackgroundProperty, "AccentWash");
            _sub.TextWrapping = TextWrapping.NoWrap;
            _sub.TextTrimming = TextTrimming.CharacterEllipsis;
            var head = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            var right = Row(_big);
            if (action != null) { if (action is FrameworkElement f) f.Margin = new Thickness(20, 0, 0, 0); right.Children.Add(action); }
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(icon);
            head.Children.Add(right);
            head.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), Children = { _title, _sub } });

            var legend = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var line in chart.Lines)
            {
                var value = _values[line] = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 20, 0) };
                var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(line.Color), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                legend.Children.Add(Row(dot, Dim(line.Name, 12.5).Tweak(t => t.TextWrapping = TextWrapping.NoWrap), value));
            }
            var spans = Row();
            string group = "Duree" + Guid.NewGuid().ToString("N");
            foreach (var (text, seconds) in new[] { ("1 min", 60), ("5 min", 300), ("15 min", 900) })
            {
                var b = MonitoringView.Segment(text, group, 11.5);
                b.IsChecked = seconds == 60;
                b.Checked += (_, _) => chart.Show(seconds);
                spans.Children.Add(b);
            }
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(spans, Dock.Right);
            foot.Children.Add(spans);
            foot.Children.Add(legend);
            Root = new Border { Style = Res<Style>("CardBorder"), Child = new StackPanel { Children = { head, chart.Tweak(c => c.Margin = new Thickness(0, 18, 0, 0)), foot, Below } } };
        }

        public void Set(string big, string sub, string? title = null)
        {
            if (_big.Text != big) _big.Text = big;
            if (_sub.Text != sub) _sub.Text = sub;
            if (title != null && _title.Text != title) _title.Text = title;
        }

        public string Icon { set { if (_icon.Text != value) _icon.Text = value; } }

        /// <summary>Valeur actuelle d'une courbe dans la légende ; null : ce PC ne la donne pas, elle disparaît.</summary>
        public void Legend(int line, string? value)
        {
            var text = _values[Chart.Lines[line]];
            text.Text = value ?? "";
            ((UIElement)text.Parent).Visibility = value == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Barre nommée : « 3D ▬▬▬▬ 42 % ».</summary>
    protected sealed class Meter
    {
        public DockPanel Root { get; }
        private readonly ProgressBar _bar = new() { Style = Res<Style>("MiniBar"), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _value = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };

        public Meter(string name, string brush, double label = 130, double value = 60)
        {
            _bar.SetResourceReference(ProgressBar.ForegroundProperty, brush);
            _value.Width = value;
            var text = Dim(name, 12.5).Tweak(t => { t.Width = label; t.VerticalAlignment = VerticalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap; });
            DockPanel.SetDock(text, Dock.Left);
            DockPanel.SetDock(_value, Dock.Right);
            Root = new DockPanel { Margin = new Thickness(0, 6, 0, 6), Children = { text, _value, _bar } };
        }

        public void Set(double percent, string text) { _bar.Value = percent; _value.Text = text; }
    }

    protected static string Rate(double bytesPerSecond) => bytesPerSecond < 1024 ? "0 Ko/s" : Fmt.Bytes(bytesPerSecond) + "/s";
    protected static string Percent(double v) => v is >= .05 and < 9.95 ? $"{v:0.0} %" : $"{v:0} %";
    internal static string Ghz(double mhz) => mhz < 1000 ? $"{mhz:0} MHz" : $"{mhz / 1000:0.00} GHz";
    /// <summary>Couleur d'une température : ambre puis rouge près de la limite du composant.</summary>
    protected static string? Heat(double t, double warm, double hot) => t >= hot ? "Bad" : t >= warm ? "Warn" : null;
}
