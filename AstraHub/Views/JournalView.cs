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
/// Journal : le temps de jeu gardé sur ce PC. D'abord le bilan du mois en pleine page, sur l'image du jeu le plus joué ;
/// dessous, quatre chiffres, les 14 derniers jours et l'activité, les jeux les plus joués et les dernières parties (clic
/// droit : page du jeu, retirer).
/// </summary>
public sealed class JournalView : UserControl
{
    private static readonly CoverConverter Covers = new();

    // Bilan du mois
    private readonly ScrollViewer _scroll;
    private readonly ContentControl _recapHost = new() { Focusable = false };
    private readonly StackPanel _empty;
    private readonly TextBlock _emptyText = Dim("", 13);
    private MonthRecap? _recap;
    private MonthSummary? _month;
    private DateTime? _chosen;   // mois choisi avec les flèches ; null : le plus récent
    private BackdropArt? _art;
    private (int Count, string Detail)? _won;
    private string _shown = "", _artFrom = "";
    private bool _night;
    private HubView? _hub;
    private SessionPage? _session;   // une partie ouverte en pleine page
    private readonly TextBlock _status = new() { FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly CheckBox _enabled = new();

    private readonly UniformGrid _stats = new() { Columns = 4, Margin = new Thickness(0, 16, -12, 14) };
    private readonly DayBars _days = new() { Height = 170 };
    private readonly TextBlock _daysTotal = Dim("", 11.5);
    private readonly ActivityCalendar _calendar = new() { Height = 150 };
    private readonly StackPanel _top = new();
    private readonly TextBlock _topEmpty = Dim("Aucune partie sur cette période.", 12);
    private readonly RadioButton _range30, _range365, _rangeAll;
    private readonly StackPanel _sessions = new();
    private readonly TextBlock _sessionsEmpty = Dim("Vos prochaines parties apparaîtront ici, lancées depuis AstraHub ou non. Elles sont notées à partir d'une minute.", 12);
    private readonly TextBlock _sessionsHint = Dim("Clic sur une partie : ses mesures en grand. Clic droit : page du jeu, retirer du journal.", 11);

    public JournalView()
    {
        // ── Titre du journal, sous le bilan ──
        var toggleText = new TextBlock { Text = "Noter mes parties", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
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
        var toggle = Row(toggleText, _enabled);
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.ToolTip = "Désactivé : les nouvelles parties ne sont plus notées. Le journal existant est gardé.";
        DockPanel.SetDock(toggle, Dock.Right);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var head = new DockPanel { Margin = new Thickness(0, 30, 0, 0), Children = { toggle, new StackPanel { Children = { new TextBlock { Text = "Votre journal", Style = Res<Style>("H2") }, _status } } } };
        _emptyText.Margin = new Thickness(0, 8, 0, 0);
        _empty = new StackPanel { Margin = new Thickness(0, 26, 0, 6), Visibility = Visibility.Collapsed, Children = { new TextBlock { Text = "Pas encore de partie", Style = Res<Style>("H1") }, _emptyText } };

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

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _recapHost, _empty, head, _stats, lower } };
        Margin = new Thickness(0, 0, -18, 0);   // la barre de défilement va dans la marge de la fenêtre
        SetResourceReference(ForegroundProperty, "Text");
        Content = _scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        _scroll.SizeChanged += (_, e) => { if (e.HeightChanged) _recapHost.MinHeight = e.NewSize.Height; };
        _scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) App.Shell?.Backdrop.Scroll(this, e.VerticalOffset); };
        Unloaded += (_, _) => { CloseSession(); _hub?.Night(false); App.Shell?.Backdrop.Leave(this); };
        Loaded += (_, _) => ShowBackdrop();

        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(Refresh));
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); ShowBackdrop(); };
        Refresh();
    }

    private static void Dimmed(TextBlock t) => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");

    private RadioButton RangeChip(string text, bool on, string? tip)
    {
        var chip = new RadioButton { Style = Res<Style>("Chip"), GroupName = "JournalRange", Content = text, IsChecked = on, Margin = new Thickness(6, 0, 0, 0), ToolTip = tip, FontSize = 11.5, Padding = new Thickness(10, 3, 10, 4) };
        chip.Click += (_, _) => ShowTop(App.Play.Sessions);
        return chip;
    }

    // ───────────── Jeux ─────────────
    internal static Game? GameOf(string key) => key.StartsWith("pc:") ? App.Library.Games.FirstOrDefault(g => g.Id == key[3..]) : null;

    private static void OpenGame(Game g) => (Application.Current.MainWindow as MainWindow)?.Navigate("bibliotheque", g);

    /// <summary>Image large, logo et teinte du jeu d'une partie, lus hors du fil d'interface.</summary>
    internal static Task<BackdropArt> ArtAsync(string key, int width = 1920, int logo = 760, bool tint = true)
    {
        var game = GameOf(key);
        string cover = IsIcon(key) ? "" : CoverOf(key), app = game?.SteamAppId ?? "", panorama = game?.Panorama ?? "";
        bool steam = game?.Source == GameSource.Steam;
        return Task.Run(() => Backdrop.Load(steam, app, cover, panorama, width, logo, tint));
    }

    // ───────────── Une partie en pleine page ─────────────
    /// <summary>Ouvre une partie mesurée en pleine page. <paramref name="back"/> : où revenir ; sinon, au Journal.</summary>
    internal bool SessionOpen => _session != null;

    internal void OpenSession(PlaySession session, Action? back = null)
    {
        _session = new SessionPage(session, App.Play.Sessions, () => { CloseSession(); back?.Invoke(); });
        _hub?.Night(false);
        Content = _session;
        PopupMotion.Enter(_session);
    }

    private void CloseSession()
    {
        if (_session == null) return;
        _session = null;
        Content = _scroll;
        ShowBackdrop();
    }

    private static string CoverOf(string key)
    {
        if (key.StartsWith("pc:")) return GameOf(key)?.CoverPath ?? "";
        return key.StartsWith("emu:") ? RomCovers.Cached(key[4..]) ?? "" : "";
    }

    private static bool IsIcon(string key) => GameOf(key)?.CoverIsIcon == true;

    internal static FrameworkElement Cover(string key, double width, double height)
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

        ShowRecap(sessions);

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

    // ───────────── Bilan du mois ─────────────
    /// <summary>Le mois choisi, sinon le plus récent qui a des parties.</summary>
    private void ShowRecap(List<PlaySession> sessions)
    {
        string current = App.Play.Current;
        _status.Text = !App.Settings.Journal ? "Le journal est en pause : les nouvelles parties ne sont pas notées."
            : current.Length > 0 ? $"En cours : {current}." : "Votre temps de jeu, gardé sur ce PC et nulle part ailleurs.";
        _enabled.IsChecked = App.Settings.Journal;

        var months = sessions.Select(s => new DateTime(s.Start.Year, s.Start.Month, 1)).Distinct().Order().ToList();
        if (_chosen is { } c && !months.Contains(c)) _chosen = null;
        _month = months.Count == 0 ? null : MonthSummary.Of(sessions, _chosen ?? months[^1], DateTime.Today);
        _empty.Visibility = _month == null ? Visibility.Visible : Visibility.Collapsed;
        _recapHost.Visibility = _month == null ? Visibility.Collapsed : Visibility.Visible;
        if (_month == null)
        {
            _emptyText.Text = "Lancez un jeu, depuis AstraHub ou non : il apparaîtra ici après une minute, et le bilan du mois se remplira tout seul.";
            _recapHost.Content = _recap = null;
            _shown = _artFrom = "";
            _art = null;
            ShowBackdrop();
            return;
        }
        string signature = _month.Signature + "|" + months.Count;
        if (signature == _shown) return;
        _shown = signature;
        Build(months);
        LoadAsync(_month);
    }

    private void Build(List<DateTime> months)
    {
        if (_month == null) return;
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        int at = months.IndexOf(_month.Month);
        if (months.Count > 1)
        {
            // Mois précédent et suivant, parmi ceux qui ont des parties.
            void Step(string glyph, string tip, int to)
            {
                var b = GameView.GlassButton(glyph, tip, () => { _chosen = to == months.Count - 1 ? null : months[to]; Refresh(); });
                b.IsEnabled = to >= 0 && to < months.Count;
                b.Opacity = b.IsEnabled ? 1 : .4;
                actions.Children.Add(b);
            }
            Step("\uE76B", "Mois précédent", at - 1);
            Step("\uE76C", "Mois suivant", at + 1);
        }
        var save = new Button { Template = GameView.GlassTemplate(), Cursor = Cursors.Hand, Height = 44, Padding = new Thickness(18, 0, 18, 0), FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold,
            ToolTip = "Enregistre ce bilan en PNG, à partager ou à garder", Content = Row(Glyph("\uE72D", 13).Tweak(g => g.Margin = new Thickness(0, 0, 9, 0)), new TextBlock { Text = "Enregistrer l'image", VerticalAlignment = VerticalAlignment.Center }) };
        System.Windows.Automation.AutomationProperties.SetName(save, "Enregistrer l'image");
        save.Click += (_, _) => SaveImage();
        actions.Children.Add(GameView.Glass(save, new Thickness(10, 0, 0, 0)).Tweak(b => { b.Padding = new Thickness(0); b.CornerRadius = new CornerRadius(13); }));
        _recap = new MonthRecap(_month, _artFrom == ArtKey(_month) ? _art : null, actions, key => { if (GameOf(key) is { } g) OpenGame(g); });
        _recap.ShowThird(_won);
        _recapHost.Content = _recap;
        _months = months;
    }

    private List<DateTime> _months = new();
    private int _round;
    private static string ArtKey(MonthSummary m) => m.Top[0].Key + "|" + (GameOf(m.Top[0].Key)?.Panorama ?? "");

    /// <summary>Image du jeu du mois et succès Steam du mois, lus hors du fil d'interface.</summary>
    private async void LoadAsync(MonthSummary month)
    {
        int round = ++_round;
        string from = ArtKey(month), key = month.Top[0].Key, steam = App.Settings.SteamPath;
        var game = GameOf(key);
        string cover = IsIcon(key) ? "" : CoverOf(key);
        var names = App.Library.Games.Where(g => g.SteamAppId.Length > 0).GroupBy(g => g.SteamAppId).ToDictionary(g => g.Key, g => g.First().Name);
        try
        {
            var known = from == _artFrom ? _art : null;
            var (art, won) = await Task.Run(() =>
            {
                var image = known ?? Backdrop.Load(game?.Source == GameSource.Steam, game?.SteamAppId ?? "", cover, game?.Panorama);
                string path = "";
                try { path = SteamScanner.FindSteamPath(steam) ?? ""; } catch { }
                return (image, SteamAchievements.Between(path, month.Month, month.Month.AddMonths(1)));
            });
            if (round != _round) return;   // un autre mois ou une nouvelle partie entre-temps
            int count = won.Sum(w => w.Count);
            (int, string)? third = null;
            if (count > 0) third = (count, won.Count == 1 && names.TryGetValue(won[0].AppId, out var only) ? $"dans {only}"
                : names.TryGetValue(won[0].AppId, out var most) ? $"dont {won[0].Count} dans {most}" : $"sur {won.Count} jeux");
            bool same = ReferenceEquals(art, _art) && third == _won;
            _art = art;
            _artFrom = from;
            _won = third;
            if (!same || _recap == null) Build(_months);
            ShowBackdrop();
        }
        catch (Exception e) { Log.Error("Journal / bilan du mois", e); }
    }

    /// <summary>L'image du jeu du mois derrière la fenêtre, avec la palette de nuit ; sans image, les couleurs du thème.</summary>
    private void ShowBackdrop()
    {
        if (_session != null) return;   // la partie ouverte a son propre fond
        bool night = _month != null && _art is { HasImage: true };
        if (night != _night)
        {
            _night = night;
            Resources.MergedDictionaries.Clear();
            if (night) Resources.MergedDictionaries.Add(ThemeService.Night());
        }
        if (IsVisible) _hub = HubView.Of(this);
        _hub?.Night(night && IsVisible);
        if (App.Shell?.Backdrop is not { } backdrop) return;
        if (!night || !IsVisible) { backdrop.Leave(this); return; }
        backdrop.Show(this, _art!, BackdropShade.Recap);
        backdrop.Scroll(this, _scroll.VerticalOffset);
    }

    private void SaveImage()
    {
        if (_month == null) return;
        var ask = new Microsoft.Win32.SaveFileDialog { FileName = $"AstraHub - {_month.Title}.png", DefaultExt = ".png", Filter = "Image PNG|*.png", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            MonthRecap.Save(_month, _art, _won, ask.FileName);
            App.Toast("Bilan enregistré.");
        }
        catch (Exception e) { Log.Error("Image du bilan", e); App.Toast("Enregistrement impossible : " + e.Message, true); }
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
                    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = "Mesuré pendant la partie : FPS moyens, 1 % low, latence estimée du clic à l'écran, températures maximales" };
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
            if (s.Perf is { Fps: > 0 }) { row.Cursor = Cursors.Hand; row.MouseLeftButtonUp += (_, _) => OpenSession(session); }
            _sessions.Children.Add(row);
        }
        _sessionsEmpty.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _sessionsHint.Visibility = sessions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
