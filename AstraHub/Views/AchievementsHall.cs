using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Salle des succès : tous les succès Steam du compte connecté, lus dans les fichiers que Steam garde sur ce PC. Le total,
/// année par année, les derniers débloqués, puis chaque jeu avec sa progression. Un clic ouvre la page du jeu, ou ses succès
/// s'il n'est pas installé.
/// </summary>
internal sealed class AchievementsHall : UserControl
{
    private const int CardHeight = 178, Gap = 18;
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _page = new() { Margin = new Thickness(0, 0, 10, 16) }, _empty;
    private readonly TextBlock _total = new() { FontSize = 92, FontWeight = FontWeights.ExtraBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), LineHeight = 94, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Margin = new Thickness(-4, 0, 0, 0) };
    private readonly TextBlock _since = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 24, 0) };
    private readonly ContentControl _years = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _latest = new();
    private readonly System.Windows.Controls.Primitives.UniformGrid _cards = new() { Margin = new Thickness(-Gap / 2.0, -Gap / 2.0, -Gap / 2.0, 0) };
    private readonly TextBlock _sortText = new() { FontSize = 13 };
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private List<SteamGameAchievements> _games = [];
    private List<Card> _all = [];
    private BackdropArt? _art;
    private string _artOf = "";
    private HubView? _hub;
    private int _sort;
    private bool _reading;
    private UIElement? _detail;
    private BackdropArt? _detailArt;

    private static readonly string[] Sorts = ["Les plus proches de 100 % d'abord", "Les derniers débloqués d'abord", "Le plus de succès d'abord"];
    private static readonly Brush GoldText = NewGold();
    private static Brush NewGold() { var b = new LinearGradientBrush(Color.FromRgb(0xFD, 0xE6, 0x8A), Color.FromRgb(0xF9, 0x73, 0x16), new Point(0, 0), new Point(1, 1)); b.Freeze(); return b; }

    public AchievementsHall()
    {
        Resources.MergedDictionaries.Add(ThemeService.Night());
        SetResourceReference(ForegroundProperty, "Text");
        Focusable = true;
        FocusVisualStyle = null;
        _total.Foreground = GoldText;
        _total.ToolTip = "Compté dans les fichiers que Steam garde sur ce PC pour le compte connecté";

        // ── Total et années ──
        var kicker = new TextBlock { Text = "VOS SUCCÈS", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0xFD, 0xE2, 0xB0)) };
        var head = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new StackPanel { Children = { kicker, _total, _since } });
        Grid.SetColumn(_years, 1);
        head.Children.Add(_years);

        // ── Jeux ──
        var sort = new Button { Cursor = Cursors.Hand, FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), Template = GameView.GlassTemplate(), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, -10, 0), ToolTip = "Changer l'ordre" };
        _sortText.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        sort.Content = Row(_sortText, Glyph("\uE76C", 10).Tweak(g => { g.Margin = new Thickness(9, 1, 0, 0); Faded(g); }));
        sort.Click += (_, _) => { _sort = (_sort + 1) % Sorts.Length; Arrange(); };
        DockPanel.SetDock(sort, Dock.Right);
        var gamesHead = new DockPanel { Margin = new Thickness(0, 30, 0, 12), Children = { sort, new TextBlock { Text = "Vos jeux", Style = Res<Style>("H2"), VerticalAlignment = VerticalAlignment.Center } } };

        _page.Children.Add(head);
        _page.Children.Add(new TextBlock { Text = "Derniers débloqués", Style = Res<Style>("H2"), Margin = new Thickness(0, 30, 0, 16) });
        _page.Children.Add(_latest);
        _page.Children.Add(gamesHead);
        _page.Children.Add(_cards);
        _empty = new StackPanel { Margin = new Thickness(0, 26, 0, 0), Visibility = Visibility.Collapsed, Children = { new TextBlock { Text = "Pas encore de succès", Style = Res<Style>("H1") },
            Dim("Vos succès Steam apparaîtront ici. AstraHub les lit dans les fichiers que Steam garde sur ce PC, pour le compte connecté : ouvrez Steam et un de vos jeux au moins une fois.", 13).Tweak(t => { t.Margin = new Thickness(0, 8, 0, 0); t.MaxWidth = 620; t.HorizontalAlignment = HorizontalAlignment.Left; }) } };
        _page.Visibility = Visibility.Hidden;

        Margin = new Thickness(0, 0, -18, 0);
        _scroll = new ScrollViewer { Content = new Grid { Children = { _page, _empty } }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        Content = _scroll;
        _scroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange != 0 && _detail == null) App.Shell?.Backdrop.Scroll(this, e.VerticalOffset);
            if (!_settle.IsEnabled) _settle.Start();
        };
        _settle.Tick += (_, _) => { _settle.Stop(); LoadVisible(); };
        _cards.SizeChanged += (_, _) => Columns();
        _latest.SizeChanged += (_, e) => { if (e.WidthChanged) ShowLatest(); };
        head.SizeChanged += (_, e) => _years.Width = Math.Min(720, Math.Max(320, e.NewSize.Width - 330));

        Loaded += (_, _) => { ShowBackdrop(); Refresh(); };
        IsVisibleChanged += (_, _) => { ShowBackdrop(); if (IsVisible) Refresh(); };
        Unloaded += (_, _) => { CloseDetail(); _hub?.Night(false); App.Shell?.Backdrop.Leave(this); foreach (var c in _all) c.Release(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && _detail != null) { e.Handled = true; CloseDetail(); } };
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(Refresh));
    }

    private static void Faded(TextBlock t) => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");

    // ───────────── Lecture ─────────────
    private async void Refresh()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            string configured = App.Settings.SteamPath;
            var games = await Task.Run(() => SteamAchievements.All(SteamScanner.FindSteamPath(configured) ?? ""));
            if (_games.Count > 0 && games.Count == _games.Count && games.Zip(_games).All(p => ReferenceEquals(p.First, p.Second))) return;
            _games = games;
            bool any = games.Count > 0;
            _page.Visibility = any ? Visibility.Visible : Visibility.Hidden;
            _empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            if (!any) { ShowBackdrop(); return; }
            // En plusieurs temps, pour que la page reste fluide pendant qu'elle se remplit.
            ShowHead();
            await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            ShowLatest();
            var cards = new List<Card>(games.Count);
            foreach (var g in games)
            {
                if (cards.Count % 4 == 0) await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                cards.Add(new Card(g, Open));
            }
            foreach (var c in _all) c.Release();
            _all = cards;
            Arrange();
            ShowBackdrop();
            await LoadArt();
        }
        catch (Exception e) { Log.Error("Salle des succès", e); }
        finally { _reading = false; }
    }

    private void ShowHead()
    {
        int total = _games.Sum(g => g.Won.Count);
        _total.Text = total.ToString("N0");
        var dated = _games.SelectMany(g => g.Won.Where(a => a.When != null).Select(a => (Game: g, a.When!.Value))).OrderBy(x => x.Value).ToList();
        _since.Inlines.Clear();
        _since.Inlines.Add("dans ");
        _since.Inlines.Add(new Bold(new Run(_games.Count == 1 ? "un jeu" : $"{_games.Count} jeux")));
        if (dated.Count == 0) { _years.Content = null; return; }
        _since.Inlines.Add($", depuis le {dated[0].Value:d MMMM yyyy} et {dated[0].Game.Name}");

        // ── Année par année, sans trou ; au plus les quinze dernières ──
        var counts = dated.GroupBy(x => x.Value.Year).ToDictionary(g => g.Key, g => g.Count());
        int last = Math.Max(DateTime.Today.Year, counts.Keys.Max()), first = Math.Max(counts.Keys.Min(), last - 14), most = counts.Where(c => c.Key >= first).Max(c => c.Value);
        var bars = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(-5, 0, -5, 0) };
        bool best = false;
        for (int year = first; year <= last; year++)
        {
            int n = counts.GetValueOrDefault(year);
            bool top = !best && n == most;
            best |= top;
            var bar = new Border { Height = Math.Max(n > 0 ? 3 : 1, (double)n / most * 80), CornerRadius = new CornerRadius(5), Background = top ? Bar : new SolidColorBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF)) };
            var count = new TextBlock { Text = n.ToString(), FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4), Foreground = top ? AchievementRing.Gold : new SolidColorBrush(Color.FromRgb(0xCF, 0xD5, 0xE6)) };
            bars.Children.Add(new StackPanel { Margin = new Thickness(5, 0, 5, 0), ToolTip = $"{year} : {n} succès", Children = {
                new Border { Height = 104, Child = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { count, bar } } },
                Dim(year.ToString(), 11).Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 6, 0, 0); t.TextWrapping = TextWrapping.NoWrap; }) } });
        }
        var panel = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(24, 18, 24, 14), Child = new StackPanel { Children = { Label("Année par année").Tweak(t => t.Margin = new Thickness(0, 0, 0, 4)), bars } } };
        panel.SetResourceReference(Border.BackgroundProperty, "Card");
        panel.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _years.Content = panel;
    }

    private static readonly Brush Bar = NewBar();
    private static Brush NewBar() { var b = new LinearGradientBrush(Color.FromRgb(0xFB, 0xBF, 0x24), Color.FromRgb(0xF9, 0x73, 0x16), 90); b.Freeze(); return b; }

    // ───────────── Derniers débloqués ─────────────
    private string _latestShown = "";

    private void ShowLatest()
    {
        double width = _latest.ActualWidth;
        if (width <= 0 || _games.Count == 0) return;
        int room = Math.Clamp((int)((width + 14) / 102), 4, 24);
        // Au plus cinq par jeu : une longue soirée sur un seul jeu ne remplit pas toute la rangée.
        var perGame = new Dictionary<string, int>();
        var latest = _games.SelectMany(g => g.Won.Where(a => a.When != null).Select(a => (Game: g, Item: a))).OrderByDescending(x => x.Item.When)
            .Where(x => (perGame[x.Game.AppId] = perGame.GetValueOrDefault(x.Game.AppId) + 1) <= 5).Take(room).ToList();
        string shown = room + "|" + string.Join("|", latest.Select(x => x.Game.AppId + x.Item.Icon + x.Item.When));
        if (shown == _latestShown) return;
        _latestShown = shown;
        _latest.Children.Clear();
        _latest.ColumnDefinitions.Clear();
        for (int i = 0; i < latest.Count; i++)
        {
            // Première case calée à gauche, dernière à droite.
            if (i > 0) _latest.ColumnDefinitions.Add(new ColumnDefinition { Width = latest.Count == room ? new GridLength(1, GridUnitType.Star) : new GridLength(20) });
            _latest.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            var (game, a) = latest[i];
            var icon = AchievementsPanel.Tile(game.AppId, a, 78, 17);
            icon.Background = new SolidColorBrush(Color.FromRgb(0x4A, 0x4F, 0x63));
            icon.ToolTip = null;
            if (i < 5) Backdrop.Still(icon).Effect = AchievementsPanel.Shine;
            TextBlock Line(string text, double size, FontWeight weight) => new() { Text = text, FontSize = size, FontWeight = weight, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var cell = new Button { Foreground = Brushes.White, Template = GameView.GlassTemplate(HorizontalAlignment.Stretch), Cursor = Cursors.Hand, FocusVisualStyle = Res<Style>("GlassKeyboardFocus"), Padding = new Thickness(5, 0, 5, 6), Margin = new Thickness(-5, 0, -5, 0),
                ToolTip = $"{a.Name}\n{(a.Text.Length > 0 ? a.Text + "\n" : "")}{game.Name}, le {a.When:d MMMM yyyy à HH:mm}",
                Content = new StackPanel { Children = { icon, Line(a.Name, 11.5, FontWeights.SemiBold).Tweak(t => t.Margin = new Thickness(0, 8, 0, 0)), Line(a.When!.Value.ToString(a.When.Value.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy"), 11, FontWeights.Normal).Tweak(Faded) } } };
            System.Windows.Automation.AutomationProperties.SetName(cell, a.Name + ", " + game.Name);
            cell.Click += (_, _) => Open(game);
            Grid.SetColumn(cell, i * 2);
            _latest.Children.Add(cell);
        }
    }

    // ───────────── Cartes des jeux ─────────────
    private void Arrange()
    {
        _sortText.Text = Sorts[_sort];
        var order = _sort switch
        {
            1 => _all.OrderByDescending(c => c.Data.Last ?? DateTime.MinValue),
            2 => _all.OrderByDescending(c => c.Data.Won.Count),
            _ => _all.OrderBy(c => c.Data.Left == 0).ThenByDescending(c => (double)c.Data.Won.Count / c.Data.Total).ThenByDescending(c => c.Data.Won.Count),
        };
        _cards.Children.Clear();
        foreach (var c in order) _cards.Children.Add(c);
        Columns();
        if (!_settle.IsEnabled) _settle.Start();
    }

    private void Columns()
    {
        double width = _cards.ActualWidth > 0 ? _cards.ActualWidth : _page.ActualWidth;
        _cards.Columns = Math.Max(2, (int)Math.Round(width / 362));
    }

    /// <summary>Images des cartes visibles et de la rangée d'après ; celles qui sont loin sont rendues.</summary>
    private void LoadVisible()
    {
        if (!IsVisible || _detail != null) return;
        foreach (var c in _all)
        {
            if (!c.IsDescendantOf(_scroll) || c.ActualHeight <= 0) continue;
            double y = c.TranslatePoint(new Point(0, 0), _scroll).Y;
            if (y > -CardHeight * 3 && y < _scroll.ActualHeight + CardHeight * 2) c.Load();
            else if (y < -2400 || y > _scroll.ActualHeight + 2400) c.Release();
        }
    }

    private sealed class Card : Button
    {
        public readonly SteamGameAchievements Data;
        private readonly GameStrip _strip = new() { CornerRadius = new CornerRadius(18), Subject = .5 };
        private readonly Image _logo = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 150, MaxHeight = 66, Margin = new Thickness(18, 0, 0, 16) };
        private readonly TextBlock _name;
        private int _state;   // 0 : sans image, 1 : en cours, 2 : affichée

        public Card(SteamGameAchievements data, Action<SteamGameAchievements> open)
        {
            Data = data;
            Height = CardHeight;
            Margin = new Thickness(Gap / 2.0);
            Foreground = Brushes.White;
            Cursor = Cursors.Hand;
            FocusVisualStyle = Res<Style>("GlassKeyboardFocus");
            bool near = data.Left is > 0 and <= 5;
            string left = data.Left == 0 ? "tous débloqués" : near ? $"plus que {data.Left} !" : $"{data.Won.Count} sur {data.Total}";
            ToolTip = $"{data.Name}\n{data.Won.Count} succès sur {data.Total}{(data.Last is DateTime d ? $", le dernier le {d:d MMMM yyyy}" : "")}";
            System.Windows.Automation.AutomationProperties.SetName(this, $"{data.Name}, {data.Won.Count} succès sur {data.Total}");
            double share = (double)data.Won.Count / data.Total;
            var ring = new AchievementRing { Width = 66, Height = 66, Thickness = 6, TextSize = 13, Share = share, Value = $"{Math.Floor(share * 100):0} %", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 14, 0) };
            var count = new TextBlock { Text = left, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 16, 14) };
            _name = new TextBlock { Text = data.Name, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxHeight = 42, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(18, 0, 130, 14) };
            var face = new Grid { Children = { _strip, new Border { CornerRadius = new CornerRadius(18), Background = Side }, new Border { CornerRadius = new CornerRadius(18), Background = Down }, _logo, _name, ring, count } };
            // Presque fini : liseré et lueur d'or, dessinés avec des traits plutôt qu'un flou recalculé au défilement.
            if (near)
                for (int i = 0; i < 6; i++)
                    face.Children.Insert(0, new Border { Margin = new Thickness(-2 - i * 2), CornerRadius = new CornerRadius(20 + i * 2), BorderThickness = new Thickness(2.4), BorderBrush = Glow[i], IsHitTestVisible = false });
            var t = new ControlTemplate(typeof(Button));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter), "Face");
            t.VisualTree = presenter;
            t.Triggers.Add(new Trigger { Property = IsMouseOverProperty, Value = true, Setters = { new Setter(OpacityProperty, .9, "Face") } });
            Template = t;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Content = Backdrop.Still(face);
            Click += (_, _) => open(data);
        }

        private static readonly Brush Side = Shade(0, (0x59, 0), (0x1A, .5), (0xB8, 1)), Down = Shade(90, (0, .4), (0xD9, 1));
        private static readonly Brush[] Glow = new byte[] { 0xFF, 0x46, 0x30, 0x1E, 0x10, 0x07 }.Select(a => { var b = new SolidColorBrush(Color.FromArgb(a, 0xFB, 0xBF, 0x24)); b.Freeze(); return (Brush)b; }).ToArray();
        private static Brush Shade(double angle, params (byte A, double At)[] stops)
        {
            var b = new LinearGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(Color.FromArgb(s.A, 8, 9, 14), s.At))), angle);
            b.Freeze();
            return b;
        }

        public async void Load()
        {
            if (_state != 0) return;
            _state = 1;
            try
            {
                string app = Data.AppId;
                var game = Installed(app);
                var art = await Task.Run(() => GameStrip.Read(game, app, game?.CoverIsIcon == false ? game.CoverPath : "", 760, 340));
                if (_state != 1) return;
                _state = 2;
                _strip.Show(art);
                _logo.Source = art.Logo;
                _logo.Effect = art.Logo == null ? null : art.LogoEffect();
                _name.Visibility = art.Logo == null ? Visibility.Visible : Visibility.Collapsed;
                if (PopupMotion.Enabled) _strip.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.2, 1, TimeSpan.FromMilliseconds(180)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
            }
            catch (Exception e) { Log.Error("Image de " + Data.Name, e); }
        }

        public void Release()
        {
            if (_state == 0) return;
            _state = 0;
            _strip.Show(null);
            _logo.Source = null;
            _logo.Effect = null;
            _name.Visibility = Visibility.Visible;
        }
    }

    private static Game? Installed(string appId) => App.Library.Games.FirstOrDefault(g => g.Source == GameSource.Steam && g.SteamAppId == appId);

    // ───────────── Un jeu ─────────────
    private void Open(SteamGameAchievements data)
    {
        if (Installed(data.AppId) is { } game) { App.Shell?.Navigate("library", game); return; }
        ShowDetail(data);
    }

    /// <summary>Succès d'un jeu qui n'est pas installé : il n'a pas de page dans la bibliothèque.</summary>
    private async void ShowDetail(SteamGameAchievements data)
    {
        try
        {
            string configured = App.Settings.SteamPath, app = data.AppId;
            var (list, art) = await Task.Run(() => (SteamAchievements.Read(SteamScanner.FindSteamPath(configured) ?? "", app), Backdrop.Load(true, app, "", "")));
            if (!IsVisible || list.Count == 0) return;
            var back = GameView.GlassAction("\uE72B", "Vos succès", "Revenir à tous les jeux (Échap)", CloseDetail);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            FrameworkElement title = art.Logo is { } logo ? new Image { Source = logo, Stretch = Stretch.Uniform, MaxWidth = 440, MaxHeight = 180, HorizontalAlignment = HorizontalAlignment.Left, Effect = art.LogoEffect() }
                : new TextBlock { Text = data.Name, FontSize = 52, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
            System.Windows.Automation.AutomationProperties.SetName(title, data.Name);
            title.Margin = new Thickness(0, 46, 0, 18);
            var state = new TextBlock { FontSize = 14, Text = "Pas installé" + (data.Last is DateTime d ? $"  ·  dernier succès le {d:d MMMM yyyy}" : ""), Margin = new Thickness(0, 0, 0, 28) };
            var panel = new AchievementsPanel(app, list, App.Play.Sessions.Where(s => s.Name == data.Name).ToList());
            var page = new StackPanel { Margin = new Thickness(0, 8, 28, 16), Children = { back, title, state, panel } };
            _detail = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            _detailArt = art;
            Content = _detail;
            _hub?.Cover(this);
            ShowBackdrop();
            PopupMotion.Enter(page);
            Focus();
        }
        catch (Exception e) { Log.Error("Succès de " + data.Name, e); }
    }

    private void CloseDetail()
    {
        if (_detail == null) return;
        _detail = null;
        _detailArt = null;
        Content = _scroll;
        _hub?.Uncover(this);
        ShowBackdrop();
    }

    // ───────────── Fond ─────────────
    /// <summary>Image du jeu où le joueur a le plus gagné en proportion, parmi ceux où il a beaucoup joué.</summary>
    private async Task LoadArt()
    {
        var star = _games.OrderByDescending(g => g.Won.Count * Math.Sqrt((double)g.Won.Count / g.Total)).Take(6).ToList();
        if (star.Count == 0 || star[0].AppId == _artOf) return;
        _artOf = star[0].AppId;
        var art = await Task.Run(() => star.Select(g => Backdrop.Load(true, g.AppId, "", "")).FirstOrDefault(a => a.HasImage));
        _art = art;
        ShowBackdrop();
    }

    private void ShowBackdrop()
    {
        _hub ??= HubView.Of(this);
        if (App.Shell?.Backdrop is not { } backdrop || !IsLoaded) return;
        if (!IsVisible) { _hub?.Night(false); backdrop.Leave(this); return; }
        _hub?.Night(true);
        backdrop.Show(this, (_detail != null ? _detailArt : _art) ?? new BackdropArt(null, null, Color.FromRgb(0x7C, 0x5C, 0xFF)), _detail != null ? BackdropShade.Game : BackdropShade.Achievements);
        backdrop.Scroll(this, _detail != null ? 0 : _scroll.VerticalOffset);
    }
}
