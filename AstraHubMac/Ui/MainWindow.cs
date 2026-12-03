using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AstraHubMac.Services;
using static AstraHubMac.Ui.Kit;

namespace AstraHubMac.Ui;

/// <summary>Fenêtre principale : menu en cinq familles (comme sur Windows), roue dentée des paramètres en haut.</summary>
public class MainWindow : Window
{
    private ContentControl _host = new();
    private StackPanel _nav = new() { Spacing = 6 };
    private readonly Dictionary<string, Func<Control>> _pages;
    private readonly Dictionary<string, Control> _cache = new();
    private string _current = "";
    public string Current => _current;
    private TextBlock _cpu = new(), _ram = new(), _gpu = new();
    private Border _boostIcon = new(), _latencyIcon = new(), _gearIcon = new();

    public MainWindow()
    {
        Title = "AstraHub";
        Width = 1240; Height = 800; MinWidth = 1040; MinHeight = 680;
        ExtendClientAreaToDecorationsHint = true;   // boutons de fenêtre de macOS posés sur l'interface
        _pages = new()
        {
            ["home"] = () => new HomePage(),
            ["games"] = () => new GamesPage(),
            ["perf"] = () => new PerfPage(),
            ["media"] = () => new MediaPage(),
            ["care"] = () => new CarePage(),
            ["settings"] = () => new SettingsPage(),
        };

        Build();
        App.Sys.Updated += s => Dispatcher.UIThread.Post(() =>
        {
            _cpu.Text = $"{s.Cpu:0} %"; _ram.Text = $"{s.RamPercent:0} %"; _gpu.Text = s.Gpu is double g ? $"{g:0} %" : "—";
        });
        MacModes.Changed += () => Dispatcher.UIThread.Post(UpdateIcons);
        Show("home");
    }

    /// <summary>Construit toute l'interface aux couleurs du thème (rappelé quand le thème change).</summary>
    public void Build()
    {
        Background = B(Bg0);
        _cache.Clear();
        _host = new ContentControl(); _nav = new StackPanel { Spacing = 6 };
        _cpu = new TextBlock(); _ram = new TextBlock(); _gpu = new TextBlock();
        // ───── Barre latérale ─────
        var logo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(22, 48, 0, 26) };
        logo.Children.Add(new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = AccentGradient, Child = Icon(Bolt, 20, Brushes.White) });
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock { Text = "AstraHub", FontSize = 17, FontWeight = FontWeight.Bold, Foreground = B(Text) });
        name.Children.Add(new TextBlock { Text = "CENTRE DE JEU · MAC " + Platform.Version, FontSize = 9.5, FontWeight = FontWeight.SemiBold, Foreground = B(Muted) });
        logo.Children.Add(name);
        _nav.Children.Add(new TextBlock { Text = "MENU", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = B(Muted), Margin = new Thickness(26, 0, 0, 6), Opacity = 0.7 });
        foreach (var (key, icon, title, sub) in new[]
        {
            ("home", Home, "Accueil", "Tableau de bord"), ("games", Pad, "Jeux", "Bibliothèque, journal, mods"), ("perf", Bolt, "Performances", "Super Boost, Latency"),
            ("media", Screen, "Image et son", "Dolby Vision, Dolby Atmos"), ("care", Broom, "Entretien", "Nettoyage, réseau"),
        }) _nav.Children.Add(NavItem(key, icon, title, sub));

        var meters = new StackPanel { Spacing = 4 };
        foreach (var (label, value) in new[] { ("CPU", _cpu), ("RAM", _ram), ("GPU", _gpu) })
        {
            var row = new DockPanel();
            value.FontSize = 11; value.Foreground = B(Text);
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            row.Children.Add(new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = B(Muted) });
            meters.Children.Add(row);
        }
        var sidebar = new DockPanel { Background = B(Sidebar), Width = 248 };
        var meterBox = new Border { Margin = new Thickness(14, 0, 14, 16), Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(14), Background = B(Raise0), BorderBrush = B(Stroke), BorderThickness = new Thickness(1), Child = meters };
        DockPanel.SetDock(logo, Dock.Top);
        DockPanel.SetDock(meterBox, Dock.Bottom);
        sidebar.Children.Add(logo);
        sidebar.Children.Add(meterBox);
        sidebar.Children.Add(_nav);

        // ───── Barre du haut : paramètres, Super Boost, Latency ─────
        _gearIcon = SquareIcon(Gear, "Paramètres", () => Show("settings"));
        _boostIcon = SquareIcon(Bolt, "Super Boost", () => { PerfPage.Open = "boost"; Show("perf"); });
        _latencyIcon = SquareIcon(Target, "Latency", () => { PerfPage.Open = "latency"; Show("perf"); });
        Border? themeIcon = null;
        themeIcon = SquareIcon(Palette, "Thèmes", () => ShowThemes(themeIcon!));
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(32, 14, 0, 0) };
        top.Children.Add(_gearIcon); top.Children.Add(themeIcon); top.Children.Add(_boostIcon); top.Children.Add(_latencyIcon);

        var content = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        content.Children.Add(top);
        _host.Margin = new Thickness(32, 18, 32, 24);
        content.Children.Add(_host);

        var root = new DockPanel();
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        root.Children.Add(content);
        Content = root;
        UpdateIcons();
    }

    /// <summary>Choix du thème : pastilles aux couleurs de chaque thème, comme sur Windows.</summary>
    private void ShowThemes(Border anchor)
    {
        var panel = new WrapPanel { Width = 236 };
        foreach (var t in Themes)
        {
            bool on = t.Id == CurrentTheme;
            var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Gradient(Color.Parse(t.Accent), Color.Parse(t.Accent2)), BorderBrush = on ? Brushes.White : B(Color.Parse(t.Card)), BorderThickness = new Thickness(on ? 2 : 3) };
            var cell = new StackPanel { Spacing = 5, Width = 56 };
            dot.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(dot);
            cell.Children.Add(new TextBlock { Text = t.Name, FontSize = 10.5, Foreground = B(on ? Text : Muted), HorizontalAlignment = HorizontalAlignment.Center });
            var item = Clickable(cell, () => { anchor.Tag = null; Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(anchor)?.Hide(); App.SetTheme(t.Id); }, Brushes.Transparent, 10, new Thickness(2, 8));
            panel.Children.Add(item);
        }
        var box = new StackPanel { Spacing = 8 };
        box.Children.Add(Label("Thème"));
        box.Children.Add(panel);
        var flyout = new Flyout { Content = new Border { Padding = new Thickness(12), Child = box }, Placement = PlacementMode.BottomEdgeAlignedLeft };
        Avalonia.Controls.Primitives.FlyoutBase.SetAttachedFlyout(anchor, flyout);
        Avalonia.Controls.Primitives.FlyoutBase.ShowAttachedFlyout(anchor);
    }

    private Control NavItem(string key, string icon, string title, string sub)
    {
        var tile = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(13), Background = B(TileBg), BorderBrush = B(Stroke), BorderThickness = new Thickness(1), Child = Icon(icon, 18, B(Muted)), Tag = "tile" };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 0, 0) };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = B(Muted) });
        texts.Children.Add(new TextBlock { Text = sub, FontSize = 10.5, Opacity = 0.62, Foreground = B(Muted) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 10) };
        row.Children.Add(tile); row.Children.Add(texts);
        var item = Clickable(row, () => Show(key), null, 15);
        item.Margin = new Thickness(12, 0);
        item.Tag = key;
        return item;
    }

    private static Border SquareIcon(string icon, string tip, Action click)
    {
        var b = Clickable(Icon(icon, 15, B(Muted)), click, B(Raise0), 9);
        b.Width = 32; b.Height = 32; b.BorderBrush = B(Stroke); b.BorderThickness = new Thickness(1);
        ToolTip.SetTip(b, tip);
        ((Control)b.Child!).HorizontalAlignment = HorizontalAlignment.Center;
        ((Control)b.Child!).VerticalAlignment = VerticalAlignment.Center;
        return b;
    }

    private static void Light(Border b, bool on, IBrush brush)
    {
        b.Background = on ? brush : B(Raise0);
        b.BorderThickness = new Thickness(on ? 0 : 1);
        if (b.Child is PathIcon p) p.Foreground = on ? Brushes.White : B(Muted);
    }

    private void UpdateIcons()
    {
        Light(_boostIcon, MacModes.State.BoostOn, AccentGradient);
        Light(_latencyIcon, MacModes.State.LatencyOn, Gradient(Accent2, Good));
        Light(_gearIcon, _current == "settings", AccentGradient);
        ToolTip.SetTip(_boostIcon, MacModes.State.BoostOn ? $"Super Boost actif depuis {MacModes.State.BoostSince:HH:mm}" : "Super Boost inactif");
        ToolTip.SetTip(_latencyIcon, MacModes.State.LatencyOn ? $"Latency actif depuis {MacModes.State.LatencySince:HH:mm}" : "Latency inactif");
    }

    public void Show(string key)
    {
        _current = key;
        if (!_cache.TryGetValue(key, out var page)) _cache[key] = page = _pages[key]();
        _host.Content = page;
        if (page is IRefresh r) r.Refresh();
        foreach (var item in _nav.Children.OfType<Border>())
        {
            bool on = item.Tag as string == key;
            item.Background = on ? B(NavOn) : Brushes.Transparent;
            if (item.Child is StackPanel row && row.Children[0] is Border tile && row.Children[1] is StackPanel texts)
            {
                tile.Background = on ? AccentGradient : B(TileBg);
                if (tile.Child is PathIcon p) p.Foreground = on ? Brushes.White : B(Muted);
                foreach (var t in texts.Children.OfType<TextBlock>()) t.Foreground = on ? Brushes.White : B(Muted);
            }
        }
        UpdateIcons();
    }

    /// <summary>Essais : rend une page en image.</summary>
    public Control? Page(string key) { Show(key); return _host.Content as Control; }
}

/// <summary>Page qui se relit quand elle redevient visible.</summary>
public interface IRefresh { void Refresh(); }
