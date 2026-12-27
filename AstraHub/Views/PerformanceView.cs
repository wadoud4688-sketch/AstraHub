using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Mes performances : un jeu en pleine page et la courbe de toutes ses parties mesurées, dans la couleur du jeu, avec ce qui
/// a changé entre deux parties (génération d'images, réglages), le record et le détail de la partie choisie. Les autres jeux
/// mesurés sont à droite. Tout vient du journal.
/// </summary>
internal sealed class PerformanceView : UserControl
{
    /// <summary>Une grandeur à tracer. <see cref="Second"/> : seconde courbe, plus basse ou à côté.</summary>
    private sealed record Metric(string Name, string Format, Func<PerfReport, double?> Value, Func<PerfReport, double?>? Second, Func<PerfReport, string> Color, Func<PerfReport, string>? SecondColor, int Best, string Legend, double Floor = 0);

    private static double? Known(double v) => v > 0 ? v : null;
    private static readonly Metric[] Metrics =
    [
        new("Images par seconde", "0", p => Known(p.Fps), p => Known(p.Low1), p => PerfGrade.Key(PerfGrade.Fps(p.Fps).Item1), p => PerfGrade.Key(PerfGrade.Low(p.Low1, p.Fps).Item1), 1, "En haut la moyenne, en bas le 1 % low"),
        new("Latence", "0.0", p => Known(p.LatencyMs), null, p => PerfGrade.Key(PerfGrade.Latency(p.LatencyMs).Item1), null, -1, "Latence d'affichage en millisecondes : plus c'est bas, mieux c'est"),
        new("Température", "0", p => p.GpuTempMax, p => p.CpuTempMax, _ => "Text", _ => "TextDim", 0, "Carte graphique au plus chaud, et processeur en plus fin", .6),
        // Parties d'avant la 2.11 : saccades non mesurées, à ne pas montrer comme zéro.
        new("Saccades", "0.#", p => (p.FtAvg != null || p.StutterCauses != null) && p.Minutes > 0 ? p.Stutters / p.Minutes : null, null, _ => "Text", null, -1, "Saccades par minute : plus c'est bas, mieux c'est"),
    ];

    private readonly Canvas _chart = new() { Background = Brushes.Transparent, Cursor = Cursors.Hand };
    private readonly PerformanceCurve _curve = new();
    private readonly Grid _root = new() { ClipToBounds = false };
    private readonly StackPanel _head = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock _kicker = new() { Text = "VOS PERFORMANCES", FontSize = 12, FontWeight = FontWeights.Bold };
    private readonly ContentControl _title = new() { Focusable = false };
    private readonly StackPanel _figures = new() { Orientation = Orientation.Horizontal }, _chips = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _summary = new() { FontSize = 14, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 640 };
    private readonly Border _chipBar;
    private readonly TextBlock _legend = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Brushes.White, Opacity = .85 };
    private readonly StackPanel _games = new();
    private readonly ScrollViewer _gamesScroll;
    private readonly StackPanel _empty;
    private readonly Border _card = new() { Width = 300, Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1), Background = new SolidColorBrush(Color.FromArgb(0xE4, 0x0E, 0x0C, 0x12)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)) };

    private readonly Dictionary<string, BackdropArt> _arts = new();
    private readonly Dictionary<string, BackdropArt> _strips = new();
    private List<PlaySession> _sessions = [], _shown = [];
    private string _key = "", _shownState = "";
    private Metric _metric = Metrics[0];
    private PlaySession? _selected;
    private BackdropArt? _art;
    private BackdropShade _shade = BackdropShade.Performance(new BackdropArt(null, null, Colors.Black));
    private HubView? _hub;
    private List<Point> _points = [];

    public PerformanceView()
    {
        Resources.MergedDictionaries.Add(ThemeService.Night());
        SetResourceReference(ForegroundProperty, "Text");
        Focusable = true;
        FocusVisualStyle = null;
        System.Windows.Automation.AutomationProperties.SetName(this, "Mes performances");

        foreach (var m in Metrics)
        {
            var chip = new RadioButton { GroupName = "PerfMetric", IsChecked = m == _metric, Content = m.Name, ToolTip = m.Legend, Template = ChipTemplate(), Cursor = Cursors.Hand, FontSize = 12.5, FontWeight = FontWeights.SemiBold, FocusVisualStyle = Res<Style>("GlassKeyboardFocus") };
            chip.Checked += (_, _) => { _metric = m; Draw(true); };
            _chips.Children.Add(chip);
        }
        _chipBar = new Border { Child = _chips, Padding = new Thickness(4), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(0x86, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF)) };
        _head.Children.Add(_kicker);
        _head.Children.Add(_title);
        _head.Children.Add(_figures);
        _head.Children.Add(_summary);
        _figures.Effect = Shadow;
        _summary.Effect = Shadow;
        foreach (var part in new FrameworkElement[] { _curve, _chart, _head }) Backdrop.Still(part);
        _gamesScroll = new ScrollViewer { Content = _games, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 0, 0) };
        _empty = new StackPanel { Margin = new Thickness(0, 26, 0, 0), Visibility = Visibility.Collapsed, Children = { new TextBlock { Text = "Pas encore de mesure", Style = Res<Style>("H1") },
            Dim("Jouez au moins deux minutes à un jeu : ses images par seconde, sa latence et ses saccades apparaîtront ici, partie après partie. L'option « Mesures » de la barre du haut doit rester activée.", 13).Tweak(t => { t.Margin = new Thickness(0, 8, 0, 0); t.MaxWidth = 620; t.HorizontalAlignment = HorizontalAlignment.Left; }) } };
        _root.Children.Add(_chart);
        _root.Children.Add(_head);
        _root.Children.Add(_chipBar);
        _root.Children.Add(Shadowed(_legend));
        _root.Children.Add(_gamesScroll);
        _gamesScroll.ScrollChanged += (_, _) => FadeRows();
        _root.Children.Add(_empty);
        Content = _root;

        _chart.MouseLeftButtonUp += (_, e) => { Focus(); if (Nearest(e.GetPosition(_chart).X) is { } s) Select(s); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right) || _shown.Count == 0 || Keyboard.FocusedElement is RadioButton) return;
            int i = _selected == null ? _shown.Count - 1 : _shown.IndexOf(_selected) + (e.Key == Key.Left ? -1 : 1);
            if (i >= 0 && i < _shown.Count) Select(_shown[i]);
            e.Handled = true;
        };
        SizeChanged += (_, _) => Draw(false);
        Loaded += (_, _) => { ShowBackdrop(); Refresh(); };
        IsVisibleChanged += (_, _) => { ShowBackdrop(); if (IsVisible) Refresh(); };
        Unloaded += (_, _) => { _hub?.Night(false); App.Shell?.Backdrop.Leave(this); foreach (string k in _arts.Keys.Where(k => k != _key).ToList()) _arts.Remove(k); };
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(Refresh));
    }

    private static ControlTemplate ChipTemplate()
    {
        var t = new ControlTemplate(typeof(RadioButton));
        var b = new FrameworkElementFactory(typeof(Border), "Pad");
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        b.SetValue(Border.PaddingProperty, new Thickness(16, 7, 16, 8));
        b.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        b.SetValue(TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xE6, 0xE9, 0xF3)));
        b.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        t.VisualTree = b;
        t.Triggers.Add(new Trigger { Property = IsMouseOverProperty, Value = true, Setters = { new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)), "Pad") } });
        t.Triggers.Add(new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true, Setters = { new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0xEB, 0xFF, 0xFF, 0xFF)), "Pad"), new Setter(TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x11, 0x12, 0x18)), "Pad") } });
        return t;
    }

    // ───────────── Données ─────────────
    private static bool Measured(PlaySession s) => s.Perf is { Fps: > 0, Minutes: >= 2 };

    /// <summary>Mêmes réglages graphiques et même génération d'images, pour autant qu'on le sache.</summary>
    internal static bool SameSetup(PerfReport a, PerfReport b) => Change(a, b) == null;

    /// <summary>Ce qui a changé entre deux parties qui se suivent ; null : rien de connu.</summary>
    internal static string? Change(PerfReport before, PerfReport after)
    {
        if (before.FrameGenOn is { } a && after.FrameGenOn is { } b && a != b)
            return a.Length == 0 ? "Génération d'images activée" : b.Length == 0 ? "Génération d'images coupée" : a.Split(' ')[0] == b.Split(' ')[0] ? null : "Autre génération d'images";
        return GameConfig.Differs(before.Settings, after.Settings) || GameConfig.Differs(before.FrameGen, after.FrameGen) ? "Réglages du jeu changés" : null;
    }

    /// <summary>Moyenne pondérée par la durée, sur les parties où la valeur est connue.</summary>
    internal static double? Mean(IEnumerable<PlaySession> sessions, Func<PerfReport, double?> value)
    {
        double sum = 0, weight = 0;
        foreach (var s in sessions) if (value(s.Perf!) is double v) { sum += v * s.Perf!.Minutes; weight += s.Perf.Minutes; }
        return weight > 0 ? sum / weight : null;
    }

    /// <summary>Dernières parties jouées avec les réglages de la toute dernière, sans remonter au-delà d'un changement ; et celles d'avant ce changement, elles aussi homogènes.</summary>
    internal static (List<PlaySession> Now, List<PlaySession> Before) Setups(IReadOnlyList<PlaySession> sessions)
    {
        int Start(int end)
        {
            int i = end;
            while (i > 0 && SameSetup(sessions[i - 1].Perf!, sessions[i].Perf!) && !sessions[i].Perf!.SettingsChanged) i--;
            return i;
        }
        if (sessions.Count == 0) return ([], []);
        int from = Start(sessions.Count - 1), old = from > 0 ? Start(from - 1) : 0;
        return (sessions.Skip(from).ToList(), sessions.Skip(old).Take(from - old).ToList());
    }

    private void Refresh()
    {
        if (!IsVisible) return;
        var all = App.Play.Sessions.Where(Measured).OrderBy(s => s.Start).ToList();
        string state = all.Count + "|" + (all.Count > 0 ? all[^1].Start.Ticks + "|" + all[^1].Minutes : "");
        if (state == _shownState) return;
        bool newer = _shownState.Length > 0;
        _shownState = state;
        bool any = all.Count > 0;
        _empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        _head.Visibility = _chipBar.Visibility = _gamesScroll.Visibility = _legend.Visibility = _chart.Visibility = _curve.Visibility = any ? Visibility.Visible : Visibility.Hidden;
        if (!any) { ShowBackdrop(); return; }
        // Une nouvelle partie est toujours celle qu'on vient voir.
        string key = newer || _key.Length == 0 || all.All(s => s.Key != _key) ? all[^1].Key : _key;
        ShowGames(all);
        Pick(key);
    }

    // ───────────── Jeux à droite ─────────────
    private const int RowGap = 3, RowHeight = 62 + 4 + 4 + RowGap;
    private readonly Dictionary<string, (Button Row, GameStrip Strip, TextBlock Fps)> _rows = new();

    private void ShowGames(List<PlaySession> all)
    {
        _games.Children.Clear();
        _rows.Clear();
        foreach (var g in all.GroupBy(s => s.Key).OrderByDescending(g => g.Max(s => s.Start)))
        {
            var list = g.OrderBy(s => s.Start).ToList();
            double fps = Mean(Setups(list).Now, p => p.Fps) ?? 0;
            string key = g.Key, name = list[^1].Name;
            var strip = new GameStrip { Width = 176, Height = 62, CornerRadius = new CornerRadius(14) };
            var number = new TextBlock { Text = $"{fps:0}", FontSize = 17, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Right };
            number.SetResourceReference(TextBlock.ForegroundProperty, PerfGrade.Key(PerfGrade.Fps(fps).Item1));
            var pill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(Color.FromArgb(0x66, 0x08, 0x08, 0x0C)),
                Child = new StackPanel { Children = { number, Dim("FPS", 11).Tweak(t => t.TextAlignment = TextAlignment.Right) } } };
            var row = new Button { Foreground = Brushes.White, Template = GameView.GlassTemplate(HorizontalAlignment.Right), Cursor = Cursors.Hand, FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), Padding = new Thickness(4, 2, 0, 2), Margin = new Thickness(0, 0, 0, RowGap), ToolTip = $"{name}\n{fps:0} FPS avec les réglages actuels, {list.Count} {(list.Count > 1 ? "parties mesurées" : "partie mesurée")}",
                Content = Row(pill, new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(16), Padding = new Thickness(0), Child = strip }) };
            System.Windows.Automation.AutomationProperties.SetName(row, $"{name}, {fps:0} images par seconde");
            row.Click += (_, _) => Pick(key);
            _games.Children.Add(row);
            _rows[key] = (row, strip, number);
            LoadStrip(key, strip);
        }
    }

    private async void LoadStrip(string key, GameStrip strip)
    {
        try
        {
            if (!_strips.TryGetValue(key, out var art)) _strips[key] = art = await JournalView.ArtAsync(key, 420, 40, false);
            strip.Show(art);
            if (art.Image != null) return;
            string name = App.Play.Sessions.LastOrDefault(s => s.Key == key)?.Name ?? "";
            strip.Child = new TextBlock { Text = name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 36, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        }
        catch (Exception e) { Log.Error("Image d'un jeu mesuré", e); }
    }

    private async void Pick(string key)
    {
        try
        {
            bool other = key != _key;
            _key = key;
            _sessions = App.Play.Sessions.Where(s => s.Key == key && Measured(s)).OrderBy(s => s.Start).ToList();
            if (_sessions.Count == 0) return;
            _selected = _sessions[^1];
            foreach (var (k, row) in _rows)
            {
                var frame = (Border)((StackPanel)row.Row.Content).Children[1];
                frame.BorderBrush = k == key ? Brushes.White : Brushes.Transparent;
                row.Row.Opacity = k == key ? 1 : .86;
                row.Fps.FontSize = k == key ? 22 : 17;
                if (k == key) row.Row.BringIntoView();
            }
            if (!_arts.TryGetValue(key, out var art))
            {
                art = await JournalView.ArtAsync(key);
                if (_key != key) return;   // un autre jeu a été choisi entre-temps
                _arts[key] = art;
            }
            _art = art;
            _shade = BackdropShade.Performance(art);
            _curve.Paint(art);
            _kicker.Foreground = new SolidColorBrush(art.Light);
            ShowHead();
            ShowBackdrop();
            Draw(other);
        }
        catch (Exception e) { Log.Error("Mes performances", e); }
    }

    // ───────────── Titre et chiffres ─────────────
    private void ShowHead()
    {
        string name = _sessions[^1].Name;
        FrameworkElement title = _art?.Logo is { } logo
            ? new Image { Source = logo, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 330, Effect = _art.DarkLogo && _art.BrightLeft ? null : _art.LogoEffect() }
            : new TextBlock { Text = name, FontSize = 40, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left };
        System.Windows.Automation.AutomationProperties.SetName(title, name);
        _title.Content = title;

        var (now, before) = Setups(_sessions);
        double fps = Mean(now, p => p.Fps) ?? 0, low = Mean(now, p => p.Low1) ?? 0;
        double? ms = Mean(now, p => Known(p.LatencyMs));
        _figures.Children.Clear();
        _big = Number($"{fps:0}", 118, FontWeights.ExtraBold, PerfGrade.Key(PerfGrade.Fps(fps).Item1));
        _big.Inlines.Add(new Run(" FPS") { FontSize = 24, FontWeight = FontWeights.SemiBold });
        _big.ToolTip = PerfGrade.FpsHelp;
        _figures.Children.Add(_big);
        void Small(string value, string label, string color, string help) => _figures.Children.Add(new StackPanel { Margin = new Thickness(44, 0, 0, 10), VerticalAlignment = VerticalAlignment.Bottom, ToolTip = help,
            Children = { Number(value, 34, FontWeights.Bold, color), new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold } } });
        Small($"{low:0}", "1 % low", PerfGrade.Key(PerfGrade.Low(low, fps).Item1), PerfGrade.LowHelp);
        if (ms is double latency) Small($"{latency:0.0} ms", "de latence", PerfGrade.Key(PerfGrade.Latency(latency).Item1), PerfGrade.LatencyHelp);

        string known = now[^1].Perf!.Settings != null || now[^1].Perf!.FrameGenOn != null ? " avec les réglages actuels" : "";
        _summary.Text = (now.Count == 1 ? "Votre dernière partie" + known : $"Vos {now.Count} parties{(known.Length > 0 ? known : " mesurées")}")
            + (Mean(before, p => p.Fps) is double old ? $". Avant le changement : {old:0} FPS." : ".");
        Compact();
    }

    private TextBlock? _big;
    private static TextBlock Number(string text, double size, FontWeight weight, string color) =>
        new TextBlock(new Run(text)) { FontSize = size, FontWeight = weight, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), LineHeight = size * 1.05, LineStackingStrategy = LineStackingStrategy.BlockLineHeight }.Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, color));

    /// <summary>Fenêtre basse : titre et chiffres plus petits, la courbe garde sa place.</summary>
    private void Compact()
    {
        bool small = Window().Height < 880;
        if (_title.Content is Image logo) logo.MaxHeight = small ? 72 : 128;
        _title.Margin = new Thickness(0, small ? 6 : 12, 0, small ? 0 : 6);
        if (_big == null) return;
        _big.FontSize = small ? 76 : 118;
        _big.LineHeight = small ? 80 : 118;
    }

    // ───────────── Courbe ─────────────
    /// <summary>Taille de la fenêtre, et position de la page dedans : la courbe est dessinée derrière toute la fenêtre.</summary>
    private Rect Window()
    {
        if (App.Shell?.Backdrop is { ActualWidth: > 0 } back && PresentationSource.FromVisual(this) != null && PresentationSource.FromVisual(back) != null)
        {
            var at = TransformToVisual(back).Transform(new Point(0, 0));
            return new Rect(at.X, at.Y, back.ActualWidth, back.ActualHeight);
        }
        return new Rect(124, 82, ActualWidth + 156, ActualHeight + 108);
    }

    private int _rowsShown;

    /// <summary>Nombre de jeux visibles à droite. S'il y en a d'autres en dessous, le dernier s'estompe : la liste défile.</summary>
    private void Rows(int count)
    {
        _rowsShown = count;
        _gamesScroll.MaxHeight = count * RowHeight;
        FadeRows();
    }

    private void FadeRows()
    {
        double below = _games.Children.Count * RowHeight - _gamesScroll.VerticalOffset - _rowsShown * RowHeight;
        _gamesScroll.OpacityMask = below < RowHeight / 2 ? null : RowsFade;
    }

    private static readonly Brush RowsFade = NewRowsFade();
    private static Brush NewRowsFade()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Colors.White, .72), new GradientStop(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 1) } };
        b.Freeze();
        return b;
    }

    private void Draw(bool animate)
    {
        if (ActualWidth <= 0 || _sessions.Count == 0 || !IsVisible) return;
        Compact();
        var win = Window();
        _head.UpdateLayout();
        double headEnd = _head.TranslatePoint(new Point(0, _head.ActualHeight), _root).Y;
        double chips = Math.Max(win.Height * .483 - win.Y, headEnd + 14);
        _chipBar.Margin = new Thickness(0, chips, 0, 0);
        _chipBar.UpdateLayout();
        _legend.Text = _metric.Legend;
        _legend.Margin = new Thickness(_chipBar.ActualWidth + 18, chips + _chipBar.ActualHeight / 2 - 9, 0, 0);
        _legend.UpdateLayout();
        _legend.Opacity = .85;
        Rows(Math.Max(2, (int)((chips + _chipBar.ActualHeight - 14 + RowGap) / RowHeight)));

        // ── Parties montrées : les plus récentes, autant que la largeur le permet ──
        var known = _sessions.Where(s => _metric.Value(s.Perf!) != null).ToList();
        int room = Math.Clamp((int)((win.Width - 290) / 128) + 1, 3, 16);
        _shown = known.Skip(Math.Max(0, known.Count - room)).ToList();
        _chart.Children.Clear();
        _points = [];
        if (_selected == null || !_shown.Contains(_selected)) _selected = _shown.LastOrDefault();
        if (_shown.Count == 0)
        {
            _curve.Set([], [], win.Size, false, false, false);
            Put(new TextBlock { Text = "Cette mesure n'existe pas encore pour ce jeu.", FontSize = 14 }, 0, chips + 80, false);
            return;
        }

        // ── Échelle ──
        double top = Math.Max(win.Height * .573, win.Y + chips + _chipBar.ActualHeight + 52), bottom = win.Height - 110;
        double first = win.X + 80, last = win.Width - 85;
        double X(int i) => _shown.Count == 1 ? (first + last) / 2 : first + i * (last - first) / (_shown.Count - 1);
        var values = _shown.Select(s => _metric.Value(s.Perf!)!.Value).ToList();
        var seconds = _metric.Second == null ? null : _shown.Select(s => _metric.Second(s.Perf!)).ToList();
        double most = Math.Max(values.Max(), seconds?.Max() ?? 0), least = Math.Min(values.Min(), seconds?.Min() ?? double.MaxValue);
        double high = Math.Max(most * 1.106, _metric.Floor > 0 ? 0 : most + .2), floor = _metric.Floor * least;
        double Y(double v) => bottom - (v - floor) / Math.Max(1e-6, high - floor) * (bottom - top);
        _points = values.Select((v, i) => new Point(X(i), Y(v))).ToList();
        var under = seconds == null ? [] : seconds.Select((v, i) => (v, i)).Where(x => x.v != null).Select(x => new Point(X(x.i), Y(x.v!.Value))).ToList();
        _curve.Set(_points, under, win.Size, seconds?[0] != null, seconds?[^1] != null, _metric == Metrics[0]);

        int best = -1;
        if (_metric.Best != 0 && known.Count >= 3)
        {
            var all = known.Select(s => _metric.Value(s.Perf!)!.Value);
            double record = _metric.Best > 0 ? all.Max() : all.Min();
            best = values.IndexOf(record);
        }

        // ── Ce qui a changé entre deux parties : le trait ici, l'étiquette en dernier, là où il reste de la place ──
        var changes = new List<(double X, double Gap, string Text)>();
        var taken = new List<Rect>();
        for (int i = 1; i < _shown.Count; i++)
        {
            var (a, b) = (_shown[i - 1].Perf!, _shown[i].Perf!);
            string? change = Change(a, b) ?? (b.SettingsChanged ? "Réglages changés pendant la partie" : null);
            if (change == null) continue;
            double x = change.EndsWith("partie") ? X(i) : (X(i - 1) + X(i)) / 2;
            Put(new Line { X1 = 0, X2 = 0, Y1 = top + 6, Y2 = bottom + 22, Stroke = new SolidColorBrush(Color.FromRgb(0xDD, 0xD0, 0xFF)), StrokeThickness = 1.5, StrokeDashArray = [2, 3.4] }, x, 0);
            changes.Add((x, X(i) - X(i - 1), change));
        }

        // ── Points, valeurs et dates ──
        double longest = Math.Max(20, _shown.Max(s => s.Minutes));
        for (int i = 0; i < _shown.Count; i++)
        {
            var (s, p) = (_shown[i], _points[i]);
            bool on = s == _selected;
            double r = 5.5 + Math.Min(6, s.Minutes / longest * 7);
            if (on)
            {
                Put(new Line { X1 = 0, X2 = 0, Y1 = p.Y, Y2 = bottom + 22, Stroke = Brushes.White, Opacity = .55, StrokeThickness = 1.5 }, p.X, 0);
                Dot(p, r + 7, new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)), null, 0);
            }
            if (seconds?[i] is double low)
            {
                string tone = _metric.SecondColor!(s.Perf!);
                double y = Y(low);
                Dot(new Point(p.X, y), 6, null, Ink, 2, tone);
                if (Math.Abs(y - p.Y) > 26)
                {
                    var pill = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 1, 9, 3), Background = new SolidColorBrush(Color.FromArgb(0xC7, 0x14, 0x0A, 0x0C)), Child = new TextBlock { Text = low.ToString(_metric.Format), FontSize = 13, FontWeight = FontWeights.Bold }.Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, tone)) };
                    Center(pill, p.X + (on ? 34 : 0), y + 11, above: false, win);
                }
            }
            Dot(p, r, on ? Brushes.White : Ink, null, 3, null, _metric.Color(s.Perf!));
            taken.Add(new Rect(p.X - r, p.Y - r, r * 2, r * 2));
            string value = values[i].ToString(_metric.Format);
            if (!on)
            {
                var label = Shadowed(new TextBlock { Text = value, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
                taken.Add(Center(label, p.X, p.Y - 14, above: true, win));
            }
            if (i == best && !on)
                taken.Add(Center(new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(13, 1, 13, 3), Background = AchievementRing.Gold, Child = new TextBlock { Text = "RECORD", FontSize = 11.5, FontWeight = FontWeights.ExtraBold, Foreground = new SolidColorBrush(Color.FromRgb(0x24, 0x15, 0)) } }, p.X, p.Y - 42, above: true, win));

            var date = new StackPanel { Children = { Under(s.Start.ToString("d MMM"), on), Under($"{s.Start.Hour} h {s.Start.Minute:00}", on) } };
            var modes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
            if (s.Perf!.Boost) modes.Children.Add(Glyph("\uE945", 12).Tweak(g => { g.ToolTip = "Super Boost actif"; g.Margin = new Thickness(2, 0, 2, 0); }));
            if (s.Perf.Latency) modes.Children.Add(Glyph("\uEC4A", 12).Tweak(g => { g.ToolTip = "Mode Latency actif"; g.Margin = new Thickness(2, 0, 2, 0); }));
            date.Children.Add(modes);
            Center(date, p.X, bottom + 32, above: false, win);
        }
        if (ShowCard(win, best) is { } card) taken.Add(card);
        changes.Reverse();   // le changement le plus récent se place en premier
        foreach (var c in changes) Explain(c.X, c.Gap, c.Text, top - 8, taken, win);
        if (animate) Rise();
    }

    private static readonly Brush Ink = NewInk();
    private static Brush NewInk() { var b = new SolidColorBrush(Color.FromRgb(0x18, 0x0C, 0x0E)); b.Freeze(); return b; }
    private static readonly DropShadowEffect Shadow = NewShadow();
    private static DropShadowEffect NewShadow() { var e = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 1, Direction = 270, BlurRadius = 9, Opacity = .75 }; e.Freeze(); return e; }
    private static TextBlock Shadowed(TextBlock t) { t.Effect = Shadow; return t; }
    private static TextBlock Under(string text, bool on) => Shadowed(new TextBlock { Text = text, FontSize = 12, FontWeight = on ? FontWeights.Bold : FontWeights.Normal, Opacity = on ? 1 : .9, Foreground = Brushes.White, TextAlignment = TextAlignment.Center });

    /// <summary>Pose un élément aux coordonnées de la fenêtre (ou de la page).</summary>
    private void Put(UIElement e, double x, double y, bool window = true)
    {
        var win = window ? Window() : default;
        Canvas.SetLeft(e, x - win.X);
        Canvas.SetTop(e, y - win.Y);
        if (e is not Border) e.IsHitTestVisible = false;
        _chart.Children.Add(e);
    }

    /// <summary>Étiquette d'un changement, au-dessus de son trait ou juste à côté. Sans place : un petit engrenage, le texte au survol.</summary>
    private void Explain(double x, double gap, string change, double low, List<Rect> taken, Rect win)
    {
        var tint = new SolidColorBrush(Color.FromRgb(0xE4, 0xDA, 0xFF));
        var text = Shadowed(new TextBlock { Text = change, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = Math.Max(110, gap * 1.35), Foreground = tint });
        var gear = new Border { Background = Brushes.Transparent, Padding = new Thickness(3), ToolTip = change, Child = Shadowed(Glyph("\uE713", 14).Tweak(g => g.Foreground = tint)) };
        foreach (var e in new FrameworkElement[] { text, gear })
        {
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = e.DesiredSize;
            foreach (double end in e == gear ? new[] { low, low + 14 + size.Height, low + 52 + size.Height } : [low])
            foreach (double middle in new[] { x, x + size.Width / 2 + 9, x - size.Width / 2 - 9 })
            {
                if (end != low && middle == x) continue;   // plus bas, le trait passe là
                double left = Math.Clamp(middle - size.Width / 2, win.X - 6, win.Width - size.Width - 10);
                var spot = new Rect(left, end - size.Height, size.Width, size.Height);
                var around = Rect.Inflate(spot, e == gear ? 2 : 7, 1);
                if (Math.Abs(left + size.Width / 2 - x) > size.Width / 2 + 12 || taken.Any(t => t.IntersectsWith(around))) continue;
                Put(e, spot.X, spot.Y);
                taken.Add(spot);
                return;
            }
        }
    }

    private Rect Center(FrameworkElement e, double x, double y, bool above, Rect win)
    {
        e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = e.DesiredSize.Width;
        var place = new Rect(Math.Clamp(x - w / 2, win.X - 6, win.Width - w - 10), above ? y - e.DesiredSize.Height : y, w, e.DesiredSize.Height);
        Put(e, place.X, place.Y);
        return place;
    }

    private void Dot(Point p, double r, Brush? fill, Brush? stroke, double thickness, string? fillKey = null, string? strokeKey = null)
    {
        var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = fill, Stroke = stroke, StrokeThickness = thickness };
        if (fillKey != null) e.SetResourceReference(Shape.FillProperty, fillKey);
        if (strokeKey != null) e.SetResourceReference(Shape.StrokeProperty, strokeKey);
        Put(e, p.X - r, p.Y - r);
    }

    private PlaySession? Nearest(double x)
    {
        if (_points.Count == 0) return null;
        x += Window().X;
        return _shown[Enumerable.Range(0, _points.Count).MinBy(i => Math.Abs(_points[i].X - x))];
    }

    private void Select(PlaySession session)
    {
        if (session == _selected) return;
        _selected = session;
        Draw(false);
    }

    // ───────────── Partie choisie ─────────────
    private Rect? ShowCard(Rect win, int best)
    {
        if (_selected is not { Perf: { } p } s) return null;
        int at = _shown.IndexOf(s);
        double value = _metric.Value(p)!.Value;
        string unit = Array.IndexOf(Metrics, _metric) switch { 0 => " FPS", 1 => " ms", 2 => " °C", _ => " par minute" };
        var number = new TextBlock { Text = value.ToString(_metric.Format) + unit, FontSize = unit.Length > 6 ? 18 : 24, FontWeight = FontWeights.Bold };
        number.SetResourceReference(TextBlock.ForegroundProperty, _metric.Color(p));
        var played = Dim(GameView.Duration(s.Minutes) + " de jeu", 13).Tweak(t => { t.VerticalAlignment = VerticalAlignment.Bottom; t.Margin = new Thickness(10, 0, 0, 3); });
        DockPanel.SetDock(played, Dock.Right);
        var facts = new List<string>();
        if (_metric != Metrics[0]) facts.Add($"{p.Fps:0} FPS");
        if (_metric != Metrics[1] && p.LatencyMs > 0) facts.Add($"{p.LatencyMs:0.0} ms");
        if (_metric != Metrics[2] && _metric != Metrics[3] && p.GpuTempMax is double gpu) facts.Add($"carte graphique {gpu:0} °C");
        if (Metrics[3].Value(p) != null) facts.Add(p.Stutters switch { 0 => "aucune saccade", 1 => "1 saccade", _ => $"{p.Stutters} saccades{(_metric == Metrics[3] ? " en tout" : "")}" });
        var open = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), Foreground = new SolidColorBrush(_art?.Light ?? Colors.White) };
        open.Inlines.Add("Voir la partie en grand  ");
        open.Inlines.Add(new Run("\uE76C") { FontFamily = Res<FontFamily>("IconFont"), FontSize = 10 });
        var body = new StackPanel { Children = { new DockPanel { Children = { played, number } }, new TextBlock { Text = string.Join("  ·  ", facts), FontSize = 12.5, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap }, open } };
        if (at == best) body.Children.Insert(0, new TextBlock { Text = "RECORD", FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = AchievementRing.Gold, Margin = new Thickness(0, 0, 0, 2) });
        _card.Child = body;
        _card.Cursor = Cursors.Hand;
        _card.ToolTip = "Voir la partie en grand";
        System.Windows.Automation.AutomationProperties.SetName(_card, "Voir la partie en grand");
        if (!_wired) { _wired = true; _card.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (_selected is { } chosen) App.Shell?.ShowSession(chosen, () => App.Shell?.Navigate("mesures")); }; }
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = 300, h = _card.DesiredSize.Height;

        // ── Au-dessus du point, sans couvrir les mesures, les valeurs voisines ni la liste des jeux ──
        var pt = _points[at];
        double chipsEnd = win.Y + _chipBar.Margin.Top + _chipBar.ActualHeight, chipsRight = win.X + _legend.Margin.Left + _legend.ActualWidth + 14;
        double gamesEnd = 0, gamesLeft = win.Width - 32 - 280;
        void Games() => gamesEnd = win.Y + 14 + Math.Min(_games.Children.Count, _rowsShown) * RowHeight;
        Games();
        double Limit(double x) => Math.Max(x < chipsRight ? chipsEnd + 8 : 0, x + w > gamesLeft ? gamesEnd + 8 : 0);
        double Free(double x)   // bas de la carte : au-dessus de toute valeur qu'elle survole
        {
            double y = pt.Y - 26;
            for (int i = 0; i < _points.Count; i++) if (i != at && _points[i].X > x - 26 && _points[i].X < x + w + 26) y = Math.Min(y, _points[i].Y - (i == best ? 66 : 44));
            return y;
        }
        var spots = new[] { pt.X - w / 2, pt.X - w + 40, pt.X - 40, pt.X + 26, pt.X - w - 26 }.Select(x => Math.Clamp(x, win.X, win.Width - w - 24)).Distinct().ToList();
        double left = spots[0], topY = double.NaN;
        bool Find()
        {
            foreach (double x in spots)
                if (Free(x) - h >= Limit(x)) { left = x; topY = Free(x) - h; return true; }
            return false;
        }
        if (!Find())
        {
            // Petite fenêtre : la légende (gardée au survol des boutons), puis un jeu de la liste, laissent la place à la carte.
            chipsRight = win.X + _chipBar.ActualWidth + 14;
            if (Find()) _legend.Opacity = 0;
            else if (Math.Min(_games.Children.Count, _rowsShown) > 2)
            {
                int rows = _rowsShown;
                Rows(2);
                Games();
                if (Find()) _legend.Opacity = left < win.X + _legend.Margin.Left + _legend.ActualWidth + 14 ? 0 : .85;
                else { Rows(rows); Games(); }
            }
        }
        if (double.IsNaN(topY))   // pas la place au-dessus : à côté du point, vers l'intérieur
        {
            left = Math.Clamp(pt.X + (pt.X > win.Width / 2 ? -w - 26 : 26), win.X, win.Width - w - 24);
            topY = Math.Max(Limit(left), Math.Min(pt.Y - h / 2, win.Height - 118 - h));
        }
        Put(_card, left, topY);
        return new Rect(left, topY, w, h);
    }

    private bool _wired;

    /// <summary>Le jeu ou la mesure change : la courbe monte depuis le bas.</summary>
    private void Rise()
    {
        if (!PopupMotion.Enabled) return;
        int rate = PageTransition.AnimationRate(this);
        DoubleAnimation Move(double from, double to, int ms)
        {
            var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            if (rate > 60) Timeline.SetDesiredFrameRate(a, rate);
            return a;
        }
        var scale = new ScaleTransform(1, 1);
        _curve.RenderTransformOrigin = new Point(.5, 1);
        _curve.RenderTransform = scale;
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Move(.82, 1, 380));
        _curve.BeginAnimation(OpacityProperty, Move(0, 1, 260));
        _chart.BeginAnimation(OpacityProperty, Move(0, 1, 380));
    }

    // ───────────── Fond ─────────────
    private void ShowBackdrop()
    {
        _hub ??= HubView.Of(this);
        if (App.Shell?.Backdrop is not { } backdrop || !IsLoaded) return;
        if (!IsVisible) { _hub?.Night(false); backdrop.Leave(this); return; }
        _hub?.Night(true);
        backdrop.Show(this, _art ?? new BackdropArt(null, null, Color.FromRgb(0x7C, 0x5C, 0xFF)), _shade, decor: _curve);
    }
}

/// <summary>
/// Les deux courbes et leurs surfaces, dans la couleur du jeu, sur toute la largeur de la fenêtre et jusqu'au bord du bas.
/// </summary>
internal sealed class PerformanceCurve : Grid
{
    private readonly Path _area = new(), _low = new(), _lowLine = new() { StrokeThickness = 2, Stroke = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xF1, 0xEC)) }, _line = new() { StrokeThickness = 4 };

    public PerformanceCurve()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        foreach (var p in new[] { _area, _low, _lowLine, _line }) Children.Add(p);
    }

    /// <summary>Teinte du jeu, vive : c'est elle qui éclaire le bas de la page.</summary>
    internal static Color Vivid(Color tone)
    {
        double most = Math.Max(1.0, Math.Max(tone.R, Math.Max(tone.G, tone.B)));
        byte Up(byte c) => (byte)Math.Clamp(255 - (255 - c / most * 255) * 1.12, 0, 255);
        return Color.FromRgb(Up(tone.R), Up(tone.G), Up(tone.B));
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    private static Brush Fall(Color top, double a, Color bottom, double b)
    {
        var g = new LinearGradientBrush(Color.FromArgb((byte)(a * 255), top.R, top.G, top.B), Color.FromArgb((byte)(b * 255), bottom.R, bottom.G, bottom.B), 90);
        g.Freeze();
        return g;
    }

    public void Paint(BackdropArt art)
    {
        Color main = Vivid(art.Tone);
        // Image claire : surface plus profonde, les chiffres blancs restent lisibles.
        double light = Math.Clamp((art.Bright - .25) * 2, 0, 1), calm = 1 - light * .3;
        main = Mix(main, Backdrop.Deep(art.Tone, .92), light);
        Color deep = Mix(main, Colors.Black, .22);
        _area.Fill = Fall(Mix(main, Colors.White, .12), .58 * calm, deep, .36 * calm);
        _low.Fill = Fall(Mix(main, Colors.White, .26), .52 * calm, main, .20 * calm);
        _line.Stroke = new SolidColorBrush(Mix(Colors.White, main, .07));
        _line.Effect = new DropShadowEffect { Color = Mix(main, Colors.White, .2), ShadowDepth = 0, BlurRadius = 26, Opacity = 1 };
    }

    /// <summary>Points des deux courbes, dans la fenêtre. La seconde ne va jusqu'aux bords que si elle y est mesurée ; sa surface n'a de sens que sous la première.</summary>
    public void Set(List<Point> top, List<Point> low, Size size, bool fromLeft, bool toRight, bool fill)
    {
        (_line.Data, _area.Data) = Shape(top, size, true, true);
        (_lowLine.Data, _low.Data) = Shape(low, size, fromLeft, toRight);
        if (!fill) _low.Data = null;
        // Les courbes s'effacent derrière les jauges de la barre de gauche.
        var mask = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(130, 0), GradientStops = { new(Color.FromArgb(0x30, 0, 0, 0), 0), new(Color.FromArgb(0x30, 0, 0, 0), .6), new(Colors.Black, 1) } };
        mask.Freeze();
        _line.OpacityMask = _lowLine.OpacityMask = mask;
    }

    private static (Geometry? Line, Geometry? Area) Shape(List<Point> points, Size size, bool left, bool right)
    {
        if (points.Count == 0) return (null, null);
        var p = new List<Point>(points);
        if (left) p.Insert(0, new Point(-40, points[0].Y + 10));
        if (right) p.Add(new Point(size.Width + 40, points[^1].Y + 8));
        if (p.Count < 2) return (null, null);
        Geometry Build(bool filled)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(p[0], filled, filled);
                for (int i = 1; i < p.Count; i++)
                {
                    double middle = (p[i - 1].X + p[i].X) / 2;
                    c.BezierTo(new Point(middle, p[i - 1].Y), new Point(middle, p[i].Y), p[i], !filled, true);
                }
                if (filled) { c.LineTo(new Point(p[^1].X, size.Height + 2), false, false); c.LineTo(new Point(p[0].X, size.Height + 2), false, false); }
            }
            g.Freeze();
            return g;
        }
        return (Build(false), Build(true));
    }
}
