using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Journal : le temps de jeu gardé sur ce PC. Bandeau « jeu du mois » avec l'image du jeu, quatre chiffres, les
/// 14 derniers jours et l'activité, les jeux les plus joués et les dernières parties (clic droit : page du jeu, retirer).
/// </summary>
public sealed class JournalView : UserControl
{
    private static readonly CoverConverter Covers = new();

    // Bandeau
    private readonly Border _hero;
    private readonly Image _art = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    private readonly Border _shade = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _kicker = new() { FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Image _logo = new() { MaxHeight = 74, MaxWidth = 340, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock _name = new() { FontSize = 30, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 6), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    private readonly TextBlock _big = new() { FontSize = 24, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _bigUnit = new() { FontSize = 12, Margin = new Thickness(6, 0, 18, 4), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _meta = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _status = new() { FontSize = 11.5, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly CheckBox _enabled = new();
    private string _artKey = "", _heroKey = "";
    private bool _hasArt;

    private readonly UniformGrid _stats = new() { Columns = 4, Margin = new Thickness(0, 14, -12, 14) };
    private readonly DayBars _days = new() { Height = 170 };
    private readonly TextBlock _daysTotal = Dim("", 11.5);
    private readonly ActivityCalendar _calendar = new() { Height = 150 };
    private readonly StackPanel _top = new();
    private readonly TextBlock _topEmpty = Dim("Aucune partie sur cette période.", 12);
    private readonly RadioButton _range30, _range365, _rangeAll;
    private readonly StackPanel _sessions = new();
    private readonly TextBlock _sessionsEmpty = Dim("Vos prochaines parties apparaîtront ici, lancées depuis AstraHub ou non. Elles sont notées à partir d'une minute.", 12);
    private readonly TextBlock _sessionsHint = Dim("Clic droit sur une partie : page du jeu, retirer du journal.", 11);

    public JournalView()
    {
        // ── Bandeau ──
        _shade.Background = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0xE6, 0x08, 0x08, 0x10), 0), new(Color.FromArgb(0xA0, 0x08, 0x08, 0x10), 0.45), new(Color.FromArgb(0x10, 0x08, 0x08, 0x10), 1),
        }, new Point(0, 0), new Point(1, 0));
        var bottomShade = new Border { Visibility = Visibility.Collapsed, Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0x99, 0, 0, 0), 90) };
        _shade.Child = bottomShade;
        bottomShade.Visibility = Visibility.Visible;

        var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { _big, _bigUnit, _meta } };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(28, 20, 28, 22), Children = { _kicker, _logo, _name, line, _status } };

        var toggleText = new TextBlock { Text = "Noter mes parties", Foreground = Brushes.White, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0) };
        _enabled.Style = Res<Style>("Switch");
        _enabled.IsChecked = App.Settings.Journal;
        _enabled.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_enabled, "JournalEnabled");
        System.Windows.Automation.AutomationProperties.SetName(_enabled, "Noter mes parties");
        _enabled.Click += (_, _) =>
        {
            App.Settings.Journal = _enabled.IsChecked == true;
            App.Play.JournalChanged();
            App.SaveSettings();
            Refresh();
        };
        var toggle = GameView.Glass(Row(toggleText, _enabled), new Thickness(0, 16, 16, 0));
        toggle.Padding = new Thickness(6, 5, 6, 5);
        toggle.HorizontalAlignment = HorizontalAlignment.Right;
        toggle.VerticalAlignment = VerticalAlignment.Top;
        toggle.ToolTip = "Désactivé : les nouvelles parties ne sont plus notées. Le journal existant est gardé.";

        var heroGrid = new Grid { Children = { _art, _shade, text, toggle } };
        _hero = new Border { Height = 230, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Child = heroGrid, ClipToBounds = true };
        _hero.SetResourceReference(Border.BackgroundProperty, "Card");
        _hero.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _hero.Loaded += (_, _) => GameView.ClipRounded(_hero, 18);
        _hero.SizeChanged += (_, _) => GameView.ClipRounded(_hero, 18);
        _hero.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside(d, toggle)) return;
            if (GameOf(_heroKey) is { } g) OpenGame(g);
        };

        // ── Graphiques ──
        DockPanel.SetDock(_daysTotal, Dock.Right);
        _daysTotal.TextWrapping = TextWrapping.NoWrap;
        _daysTotal.VerticalAlignment = VerticalAlignment.Center;
        var daysCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { _daysTotal, Label("14 derniers jours").Tweak(Dimmed) } }, _days, new Thickness(0, 0, 0, 12));
        var calendarCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { Label("Activité").Tweak(Dimmed) } }, _calendar, new Thickness(0));
        var left = new StackPanel { Margin = new Thickness(0, 0, 12, 0), Children = { daysCard, calendarCard } };

        // ── Les plus joués ──
        _range30 = RangeChip("30 jours", true, null);
        _range365 = RangeChip("1 an", false, null);
        _rangeAll = RangeChip("Depuis toujours", false, "Comprend le temps de jeu tenu par Steam");
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Children = { _range30, _range365, _rangeAll } };
        DockPanel.SetDock(chips, Dock.Right);
        _topEmpty.Visibility = Visibility.Collapsed;
        var topCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 12), Children = { chips, Label("Les plus joués").Tweak(Dimmed) } },
            new StackPanel { Children = { _top, _topEmpty } }, new Thickness(0, 0, 0, 12));

        // ── Dernières parties ──
        _sessionsHint.Margin = new Thickness(0, 4, 0, 0);
        var sessionsCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 12), Children = { Label("Dernières parties").Tweak(Dimmed) } },
            new StackPanel { Children = { _sessions, _sessionsEmpty, _sessionsHint } }, new Thickness(0));
        var right = new StackPanel { Children = { topCard, sessionsCard } };

        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        lower.Children.Add(left);
        Grid.SetColumn(right, 1);
        lower.Children.Add(right);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _hero, _stats, lower } };
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(Refresh));
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        Refresh();
    }

    private static void Dimmed(TextBlock t) => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");

    private static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (var e = d; e != null; e = e is Visual || e is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(e) : LogicalTreeHelper.GetParent(e))
            if (e == parent) return true;
        return false;
    }

    private RadioButton RangeChip(string text, bool on, string? tip)
    {
        var chip = new RadioButton { Style = Res<Style>("Chip"), GroupName = "JournalRange", Content = text, IsChecked = on, Margin = new Thickness(6, 0, 0, 0), ToolTip = tip, FontSize = 11.5, Padding = new Thickness(10, 3, 10, 4) };
        chip.Click += (_, _) => ShowTop(App.Play.Sessions);
        return chip;
    }

    // ───────────── Jeux ─────────────
    private static Game? GameOf(string key) => key.StartsWith("pc:") ? App.Library.Games.FirstOrDefault(g => g.Id == key[3..]) : null;

    private static void OpenGame(Game g) => (Application.Current.MainWindow as MainWindow)?.Navigate("bibliotheque", g);

    private static string CoverOf(string key)
    {
        if (key.StartsWith("pc:")) return GameOf(key)?.CoverPath ?? "";
        return key.StartsWith("emu:") ? RomCovers.Cached(key[4..]) ?? "" : "";
    }

    private static bool IsIcon(string key) => GameOf(key)?.CoverIsIcon == true;

    private static FrameworkElement Cover(string key, double width, double height)
    {
        var back = new Border { CornerRadius = new CornerRadius(6) };
        back.SetResourceReference(Border.BackgroundProperty, "CardAlt");
        var img = new Image { Stretch = IsIcon(key) ? Stretch.Uniform : Stretch.UniformToFill, Margin = new Thickness(IsIcon(key) ? 6 : 0) };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        img.Source = Covers.Convert(CoverOf(key), typeof(ImageSource), null!, CultureInfo.CurrentCulture) as ImageSource;
        var grid = new Grid { Width = width, Height = height, Children = { back, img } };
        grid.Clip = new RectangleGeometry(new Rect(0, 0, width, height), 6, 6);
        if (img.Source == null)
        {
            var g = Glyph("\uE7FC", height * 0.36);
            g.HorizontalAlignment = HorizontalAlignment.Center;
            g.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
            grid.Children.Add(g);
        }
        return grid;
    }

    /// <summary>Temps par jour ; une partie qui passe minuit est partagée entre les deux jours.</summary>
    public static Dictionary<DateTime, double> PerDay(IEnumerable<PlaySession> sessions)
    {
        var days = new Dictionary<DateTime, double>();
        foreach (var s in sessions)
        {
            var at = s.Start;
            double left = s.Minutes;
            while (left > 0.01)
            {
                double part = Math.Min(left, (at.Date.AddDays(1) - at).TotalMinutes);
                days[at.Date] = days.GetValueOrDefault(at.Date) + part;
                left -= part;
                at = at.Date.AddDays(1);
            }
        }
        return days;
    }

    private static string DayName(DateTime d) => d.Date == DateTime.Today ? "Aujourd'hui" : d.Date == DateTime.Today.AddDays(-1) ? "Hier" : d.ToString(d.Year == DateTime.Today.Year ? "ddd d MMM" : "d MMM yyyy");

    private static string Plural(int n, string one, string many) => $"{n} {(n > 1 ? many : one)}";

    // ───────────── Affichage ─────────────
    public void Refresh()
    {
        var sessions = App.Play.Sessions;
        var today = DateTime.Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var perDay = PerDay(sessions);
        double Sum(DateTime from, DateTime to) => perDay.Where(d => d.Key >= from && d.Key < to).Sum(d => d.Value);
        var month = new DateTime(today.Year, today.Month, 1);
        var monthSessions = sessions.Where(s => s.Start >= month).ToList();
        double monthMinutes = Sum(month, today.AddDays(1));

        ShowHero(sessions, monthSessions);

        // Chiffres
        double week = Sum(monday, today.AddDays(1)), before = Sum(monday.AddDays(-7), today.AddDays(-6));
        var weekSessions = sessions.Where(s => s.Start >= monday).ToList();
        string weekDetail = before < 1 && week < 1 ? "pas encore de partie" : before < 1 ? "rien la semaine dernière" : $"{(week >= before ? "+" : "−")}{PlayTracker.Duration(Math.Abs(week - before))} par rapport à la semaine dernière";
        int monthGames = monthSessions.Select(s => s.Key).Distinct().Count();
        double wh = monthSessions.Sum(s => s.Wh);
        string energy = "—", energyDetail = "mesurée pendant les parties";
        if (wh > 0)
        {
            double kwh = PowerMonitor.Wall(wh, new PowerOptions { Rating = App.Settings.Power.Rating }) / 1000;
            energy = kwh < 0.1 ? $"≈ {kwh * 1000:0} Wh" : $"≈ {kwh:0.0} kWh";
            energyDetail = $"≈ {kwh * App.Settings.Power.PricePerKwh:0.00} € à la prise (estimé)";
        }
        var first = sessions.Count == 0 ? (DateTime?)null : sessions.Min(s => s.Start);
        _stats.Children.Clear();
        _stats.Children.Add(GameView.Stat("Cette semaine", week < 1 ? "0 min" : PlayTracker.Duration(week), weekDetail, null,
            weekSessions.Count == 0 ? "Depuis lundi, comparé à la semaine dernière au même jour" : $"{Plural(weekSessions.Count, "partie", "parties")} depuis lundi, comparé à la semaine dernière au même jour"));
        _stats.Children.Add(GameView.Stat("Ce mois-ci", monthMinutes < 1 ? "0 min" : PlayTracker.Duration(monthMinutes),
            monthSessions.Count == 0 ? "aucune partie" : $"{Plural(monthSessions.Count, "partie", "parties")}, {Plural(monthGames, "jeu", "jeux")}", null, null));
        _stats.Children.Add(GameView.Stat("Parties", sessions.Count.ToString(), first is { } f ? "depuis le " + f.ToString(f.Year == today.Year ? "d MMM" : "d MMM yyyy") : "aucune pour l'instant", null,
            "Parties notées dans le journal, à partir d'une minute"));
        _stats.Children.Add(GameView.Stat("Énergie du mois", energy, energyDetail, null,
            "Énergie des parties du mois : processeur et carte graphique mesurés, reste du PC et rendement de l'alimentation estimés. L'écran n'est pas compris."));

        // Graphiques
        var last14 = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).Select(d => (d, perDay.GetValueOrDefault(d))).ToList();
        _days.Show(last14);
        double total14 = last14.Sum(d => d.Item2);
        _daysTotal.Text = total14 < 1 ? "rien" : PlayTracker.Duration(total14) + " au total";
        _calendar.Show(perDay);
        ShowTop(sessions);
        ShowSessions(sessions);
    }

    /// <summary>Le jeu du mois (sinon le dernier joué), avec son image et son logo quand Steam les a en cache.</summary>
    private void ShowHero(List<PlaySession> sessions, List<PlaySession> monthSessions)
    {
        var top = monthSessions.GroupBy(s => s.Key).OrderByDescending(g => g.Sum(s => s.Minutes)).FirstOrDefault();
        var last = sessions.OrderByDescending(s => s.Start).FirstOrDefault();
        string current = App.Play.Current;
        _status.Text = !App.Settings.Journal ? "Le journal est en pause : les nouvelles parties ne sont pas notées."
            : current.Length > 0 ? $"En cours : {current}." : "Votre temps de jeu, gardé sur ce PC et nulle part ailleurs.";
        _enabled.IsChecked = App.Settings.Journal;

        if (top != null)
        {
            var mine = top.ToList();
            double wh = mine.Sum(s => s.Wh);
            _heroKey = top.Key;
            _kicker.Text = "JEU DU MOIS";
            _name.Text = mine[^1].Name;
            _big.Text = PlayTracker.Duration(mine.Sum(s => s.Minutes));
            _bigUnit.Text = "ce mois-ci";
            _meta.Text = string.Join("  ·  ", new[] { Plural(mine.Count, "partie", "parties"), wh >= 1 ? $"{wh:0} Wh" : "", "Dernière : " + DayName(mine.Max(s => s.Start)).ToLower() }.Where(x => x.Length > 0));
        }
        else if (last != null)
        {
            _heroKey = last.Key;
            _kicker.Text = "DERNIER JEU";
            _name.Text = last.Name;
            _big.Text = PlayTracker.Duration(App.Play.TotalMinutes(last.Key));
            _bigUnit.Text = "au total";
            _meta.Text = "Dernière partie : " + DayName(last.Start).ToLower() + "  ·  rien ce mois-ci";
        }
        else
        {
            _heroKey = "";
            _kicker.Text = "JOURNAL";
            _name.Text = "Pas encore de partie";
            _big.Text = ""; _bigUnit.Text = "";
            _meta.Text = "Lancez un jeu, depuis AstraHub ou non : il apparaîtra ici après une minute.";
        }
        _hero.Cursor = GameOf(_heroKey) != null ? Cursors.Hand : null;
        _hero.ToolTip = GameOf(_heroKey) != null ? "Ouvrir la page du jeu" : null;
        if (_heroKey != _artKey) LoadArtAsync(_heroKey);
        Colorize();
    }

    /// <summary>Texte blanc sur l'image du jeu, couleurs du thème sans image.</summary>
    private void Colorize()
    {
        foreach (var t in new[] { _name, _big })
            if (_hasArt) t.Foreground = Brushes.White; else t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        foreach (var t in new[] { _bigUnit, _meta, _status })
            if (_hasArt) t.Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)); else t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        if (_hasArt) _kicker.Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)); else _kicker.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        _shade.Visibility = _hasArt ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void LoadArtAsync(string key)
    {
        _artKey = key;
        _art.BeginAnimation(OpacityProperty, null);
        _art.Opacity = 0; _art.Source = null; _art.Effect = null; _art.Margin = new Thickness(0);
        _logo.Source = null; _logo.Visibility = Visibility.Collapsed; _name.Visibility = Visibility.Visible;
        _hasArt = false;
        Colorize();
        if (key.Length == 0) return;
        try
        {
            var game = GameOf(key);
            bool isSteam = game?.Source == GameSource.Steam;
            string appId = game?.SteamAppId ?? "", cover = IsIcon(key) ? "" : CoverOf(key), steam = "";
            if (isSteam) try { steam = SteamScanner.FindSteamPath(App.Settings.SteamPath) ?? ""; } catch { }
            var (hero, logo, blurred) = await Task.Run(() => GameView.LoadArt(isSteam, steam, appId, cover, game?.Panorama));
            if (key != _artKey) return;   // un autre jeu entre-temps
            if (hero != null)
            {
                _art.Source = hero;
                if (blurred) { _art.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 40 }; _art.Margin = new Thickness(-60); }
                _art.BeginAnimation(OpacityProperty, new DoubleAnimation(blurred ? 0.7 : 1, TimeSpan.FromMilliseconds(260)));
                _hasArt = true;
            }
            if (logo != null) { _logo.Source = logo; _logo.Visibility = Visibility.Visible; _name.Visibility = Visibility.Collapsed; }
            Colorize();
        }
        catch (Exception e) { Log.Error("Journal / image du jeu", e); }
    }

    private void ShowTop(List<PlaySession> sessions)
    {
        List<(string Key, string Name, string Where, double Minutes)> rows;
        if (_rangeAll.IsChecked == true)
        {
            var known = sessions.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => (g.Last().Name, g.Last().Where));
            foreach (var g in App.Library.Games.Where(g => !g.Hidden)) known["pc:" + g.Id] = (g.Name, g.StoreName);
            foreach (var g in EmuLibrary.Last) known["emu:" + g.Key] = (g.Title, g.Console.Name);
            rows = known.Select(k => (k.Key, k.Value.Name, k.Value.Where, App.Play.TotalMinutes(k.Key))).ToList();
        }
        else
        {
            var from = DateTime.Today.AddDays(_range30.IsChecked == true ? -29 : -364);
            rows = sessions.Where(s => s.Start >= from).GroupBy(s => s.Key).Select(g => (g.Key, g.Last().Name, g.Last().Where, g.Sum(s => s.Minutes))).ToList();
        }
        rows = rows.Where(r => r.Minutes >= 1).OrderByDescending(r => r.Minutes).Take(8).ToList();
        double max = rows.Count == 0 ? 1 : rows[0].Minutes, all = Math.Max(1, rows.Sum(r => r.Minutes));
        _top.Children.Clear();
        foreach (var r in rows)
        {
            var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 };
            name.Inlines.Add(new System.Windows.Documents.Run(r.Name) { FontWeight = FontWeights.SemiBold });
            var where = new System.Windows.Documents.Run("   " + r.Where) { FontSize = 11.5 };
            where.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextDim");
            name.Inlines.Add(where);
            var bar = new ProgressBar { Style = Res<Style>("MiniBar"), Value = 100 * r.Minutes / max, Margin = new Thickness(0, 7, 0, 0) };
            bar.SetResourceReference(ForegroundProperty, "Accent");
            var time = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), MinWidth = 64 };
            time.Children.Add(new TextBlock { Text = PlayTracker.Duration(r.Minutes), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right });
            if (_rangeAll.IsChecked != true) time.Children.Add(Dim($"{100 * r.Minutes / all:0} %", 11).Tweak(t => t.TextAlignment = TextAlignment.Right));
            var cover = Cover(r.Key, 38, 50);
            cover.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(cover, Dock.Left);
            DockPanel.SetDock(time, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent,
                ToolTip = App.Play.LastPlayed(r.Key) is DateTime d ? "Dernière partie : " + DayName(d).ToLower() : r.Name,
                Children = { cover, time, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, bar } } } };
            if (GameOf(r.Key) is { } g) { row.Cursor = Cursors.Hand; row.MouseLeftButtonUp += (_, _) => OpenGame(g); }
            _top.Children.Add(row);
        }
        _topEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowSessions(List<PlaySession> sessions)
    {
        _sessions.Children.Clear();
        foreach (var s in sessions.OrderByDescending(s => s.Start).Take(14))
        {
            string when = $"{DayName(s.Start)} à {s.Start:HH:mm} · {s.Where}";
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = s.Name, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(Dim(when, 11.5).Tweak(t => { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }));
            if (s.Perf is { } p)
            {
                var perf = new TextBlock { Text = PerfReportCard.Summary(p) + (p.Boost ? " · Super Boost" : "") + (p.Latency ? " · Latency" : ""), FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = "Mesuré pendant la partie : FPS moyens, 1 % low, latence d'affichage, températures maximales" };
                perf.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
                text.Children.Add(perf);
            }
            var time = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            time.Children.Add(new TextBlock { Text = PlayTracker.Duration(s.Minutes), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right });
            if (s.Wh >= 1) time.Children.Add(Dim($"{s.Wh:0} Wh", 11).Tweak(t => { t.TextAlignment = TextAlignment.Right; t.ToolTip = $"≈ {s.Wh / Math.Max(1, s.Minutes) * 60:0} W en moyenne"; }));
            var cover = Cover(s.Key, 30, 40);
            cover.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(cover, Dock.Left);
            DockPanel.SetDock(time, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent, Children = { cover, time, text } };

            var menu = new ContextMenu { Style = Res<Style>("DarkMenu") };
            if (GameOf(s.Key) is { } g)
            {
                var open = new MenuItem { Header = "Page du jeu", Style = Res<Style>("DarkMenuItem"), Tag = "\uE8A7" };
                open.Click += (_, _) => OpenGame(g);
                menu.Items.Add(open);
            }
            var remove = new MenuItem { Header = "Retirer du journal", Style = Res<Style>("DarkMenuItem"), Tag = "\uE74D" };
            var session = s;
            remove.Click += (_, _) =>
            {
                if (Dialogs.Confirm("Retirer cette partie ?", $"{session.Name}, {when} ({PlayTracker.Duration(session.Minutes)}). Seul le journal change, pas le jeu ni ses sauvegardes.", "Retirer"))
                    App.Play.Remove(session);
            };
            menu.Items.Add(remove);
            row.ContextMenu = menu;
            _sessions.Children.Add(row);
        }
        _sessionsEmpty.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _sessionsHint.Visibility = sessions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
