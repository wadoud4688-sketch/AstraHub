using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>Un mois de jeu, calculé depuis le journal.</summary>
internal sealed record MonthSummary(DateTime Month, double Minutes, int Parties, int Games, DateTime First, DateTime Last, (DateTime Day, double Minutes) Best,
    List<(DateTime Day, double Minutes)> Days, List<(string Key, string Name, int Parties, double Minutes)> Top, PlaySession Longest, double Wh)
{
    /// <summary>Changement utile de l'affichage : une nouvelle partie, ou une partie qui s'allonge.</summary>
    public string Signature => $"{Month:yyyyMM}|{Parties}|{Minutes:0}|{Top[0].Key}|{Days.Count}";

    public string Title => char.ToUpper(Month.ToString("MMMM yyyy")[0]) + Month.ToString("MMMM yyyy")[1..];

    /// <summary>Résumé d'un mois, ou null s'il n'a aucune partie.</summary>
    public static MonthSummary? Of(List<PlaySession> sessions, DateTime month, DateTime today)
    {
        month = new DateTime(month.Year, month.Month, 1);
        var end = month.AddMonths(1);
        var mine = sessions.Where(s => s.Start >= month && s.Start < end).OrderBy(s => s.Start).ToList();
        if (mine.Count == 0) return null;
        var perDay = JournalView.PerDay(sessions);
        int last = today >= month && today < end ? today.Day : DateTime.DaysInMonth(month.Year, month.Month);   // mois en cours : jusqu'à aujourd'hui
        var days = Enumerable.Range(0, last).Select(i => month.AddDays(i)).Select(d => (d, perDay.GetValueOrDefault(d))).ToList();
        var top = mine.GroupBy(s => s.Key).Select(g => (g.Key, g.Last().Name, g.Count(), g.Sum(s => s.Minutes))).OrderByDescending(g => g.Item4).ToList();
        return new(month, days.Sum(d => d.Item2), mine.Count, top.Count, mine[0].Start.Date, mine[^1].Start.Date, days.MaxBy(d => d.Item2), days, top,
            mine.Where(s => s.Key == top[0].Key).MaxBy(s => s.Minutes)!, mine.Sum(s => s.Wh));
    }
}

/// <summary>
/// Bilan d'un mois en pleine page, posé sur l'image du jeu le plus joué : quatre chiffres, le temps jour par jour et les
/// trois premiers jeux. Tout vient du journal et des fichiers de Steam. S'enregistre en image, sans rien de personnel.
/// </summary>
internal sealed class MonthRecap : UserControl
{
    private readonly Grid _header = new(), _panels = new(), _figures = new() { Margin = new Thickness(0, 46, 0, 0) };
    private readonly FrameworkElement _daysCard, _topCard;
    private readonly List<FrameworkElement> _cells = new();
    private readonly StackPanel _won = new();
    private readonly MonthSummary _month;
    private readonly BackdropArt? _art;

    public MonthRecap(MonthSummary month, BackdropArt? art, FrameworkElement? actions, Action<string>? open)
    {
        _month = month;
        _art = art;
        Focusable = false;
        bool pictured = art is { HasImage: true };
        Brush? light = pictured ? new SolidColorBrush(art!.Light) : null;
        TextBlock Small(string text, double size, double bottom) => new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, bottom) }
            .Tweak(t => { if (light != null) t.Foreground = light; else t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"); });

        // ── Titre ──
        var title = Big(month.Title, 60).Tweak(t => { t.FontWeight = FontWeights.ExtraBold; t.LineHeight = 66; t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; });
        var names = new StackPanel { Children = { Small("VOTRE BILAN", 12, 0).Tweak(t => t.FontWeight = FontWeights.Bold), title } };
        _header.Children.Add(names);
        if (actions != null)
        {
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            actions.VerticalAlignment = VerticalAlignment.Top;
            actions.Margin = new Thickness(0, 20, 0, 0);
            _header.Children.Add(actions);
        }

        // ── Jeu du mois ──
        var first = month.Top[0];
        var hero = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 28, 0, 0), Children = { Small("Jeu du mois", 14, 10) } };
        FrameworkElement name = art?.Logo != null
            ? new Image { Source = art.Logo, MaxWidth = 352, MaxHeight = 158, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Effect = art.LogoEffect() }
            : Big(first.Name, 44).Tweak(t => t.TextTrimming = TextTrimming.CharacterEllipsis);
        System.Windows.Automation.AutomationProperties.SetName(name, first.Name);
        if (open != null && JournalView.GameOf(first.Key) != null)
        {
            name.Cursor = Cursors.Hand;
            name.ToolTip = "Ouvrir la page du jeu";
            name.MouseLeftButtonUp += (_, _) => open(first.Key);
        }
        hero.Children.Add(name);
        var story = new TextBlock { FontSize = 15, Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap };
        string on = month.Longest.Start.ToString("d MMMM");
        if (first.Parties == 1) story.Inlines.Add($"{GameView.Duration(first.Minutes)} en une partie, le {on}");
        else
        {
            story.Inlines.Add($"{GameView.Duration(first.Minutes)} en {first.Parties} parties, dont une de ");
            story.Inlines.Add(new Bold(new Run(GameView.Duration(month.Longest.Minutes))));
            story.Inlines.Add($" le {on}");
        }
        hero.Children.Add(story);

        // ── Quatre chiffres ──
        string span = month.First == month.Last ? $"le {month.First:d MMMM}" : $"du {month.First.Day} au {month.Last:d MMMM}";
        Figure(new StackPanel(), GameView.Duration(month.Minutes), "de jeu", span);
        Figure(new StackPanel(), month.Parties.ToString(), month.Parties > 1 ? "parties" : "partie", month.Games > 1 ? $"sur {month.Games} jeux" : "sur un seul jeu");
        ShowThird(null);
        _cells.Add(_won);
        Figure(new StackPanel(), GameView.Duration(month.Best.Minutes), "le plus gros jour", month.Best.Day.ToString("dddd d MMMM"));
        foreach (var c in _cells) _figures.Children.Add(c);

        // ── Panneaux ──
        var bars = new MonthBars { Height = 156, Margin = new Thickness(0, 20, 0, 0) };
        bars.Show(month.Days, pictured ? art!.Tone : null);
        _daysCard = Panel("Jour par jour", bars);
        var games = new StackPanel { Margin = new Thickness(0, 12, 0, -10) };
        for (int i = 0; i < Math.Min(3, month.Top.Count); i++) games.Children.Add(GameRow(i, month.Top[i], light, open));
        _topCard = Panel(month.Top.Count switch { 1 => "Votre jeu", 2 => "Vos deux jeux", _ => "Vos trois jeux" }, games);
        _panels.Children.Add(_daysCard);
        _panels.Children.Add(_topCard);

        var root = new Grid();
        foreach (var h in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) root.RowDefinitions.Add(new RowDefinition { Height = h });
        int row = 0;
        foreach (var part in new FrameworkElement[] { _header, hero, _figures, _panels }) { Grid.SetRow(part, row++); root.Children.Add(part); }
        Content = root;
        SizeChanged += (_, e) => { if (e.WidthChanged) Arrange(e.NewSize.Width); };
        Arrange(1441);
    }

    private static TextBlock Big(string text, double size) => new() { Text = text, FontSize = size, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };

    private static void Fill(StackPanel cell, string value, string label, string detail)
    {
        cell.Children.Clear();
        cell.Children.Add(Big(value, 42).Tweak(t => { t.LineHeight = 46; t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }));
        cell.Children.Add(new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 0) });
        cell.Children.Add(Dim(detail, 12.5).Tweak(t => t.Margin = new Thickness(0, 2, 0, 0)));
        cell.Margin = new Thickness(0, 0, 16, 0);
    }

    private void Figure(StackPanel cell, string value, string label, string detail) { Fill(cell, value, label, detail); _cells.Add(cell); }

    /// <summary>Troisième chiffre : les succès Steam du mois ; sans succès, l'énergie mesurée, sinon les jours joués.</summary>
    public void ShowThird((int Count, string Detail)? won)
    {
        int days = _month.Days.Count(d => d.Minutes >= 1);
        double kwh = _month.Wh <= 0 ? 0 : PowerMonitor.Wall(_month.Wh, new PowerOptions { Rating = App.Settings.Power.Rating }) / 1000;
        if (won is { } w) Fill(_won, w.Count.ToString(), w.Count > 1 ? "succès débloqués" : "succès débloqué", w.Detail);
        else if (kwh >= .1) Fill(_won, $"≈ {kwh:0.0} kWh", "d'énergie", $"≈ {kwh * App.Settings.Power.PricePerKwh:0.00} € à la prise (estimé)");
        else Fill(_won, days.ToString(), days > 1 ? "jours joués" : "jour joué", $"sur {_month.Days.Count}");
    }

    private static Border Panel(string title, FrameworkElement body)
    {
        var card = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(26, 22, 26, 20), Child = new StackPanel { Children = { Label(title), body } } };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return card;
    }

    private static DockPanel GameRow(int rank, (string Key, string Name, int Parties, double Minutes) g, Brush? light, Action<string>? open)
    {
        var number = new TextBlock { Text = (rank + 1).ToString(), FontSize = 20, FontWeight = FontWeights.Bold, Width = 32, VerticalAlignment = VerticalAlignment.Center };
        if (rank == 0 && light != null) number.Foreground = light; else number.SetResourceReference(TextBlock.ForegroundProperty, rank == 0 ? "Accent" : "TextDim");
        var cover = JournalView.Cover(g.Key, 42, 58);
        cover.Margin = new Thickness(0, 0, 14, 0);
        var time = new TextBlock { Text = GameView.Duration(g.Minutes), FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        DockPanel.SetDock(number, Dock.Left);
        DockPanel.SetDock(cover, Dock.Left);
        DockPanel.SetDock(time, Dock.Right);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = g.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, Dim(g.Parties > 1 ? $"{g.Parties} parties" : "1 partie", 13) } };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent, Children = { number, cover, time, text } };
        if (open != null && JournalView.GameOf(g.Key) != null)
        {
            row.Cursor = Cursors.Hand;
            row.ToolTip = "Ouvrir la page du jeu";
            row.MouseLeftButtonUp += (_, _) => open(g.Key);
        }
        return row;
    }

    private int _layout;

    /// <summary>Quatre chiffres et deux panneaux côte à côte ; fenêtre étroite : deux par deux, puis l'un sous l'autre.</summary>
    private void Arrange(double width)
    {
        int layout = width >= 980 ? 1 : 2;
        if (layout == _layout) return;
        _layout = layout;
        int columns = layout == 1 ? 4 : 2;
        _figures.ColumnDefinitions.Clear();
        _figures.RowDefinitions.Clear();
        for (int i = 0; i < columns; i++) _figures.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 4 / columns; i++) _figures.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < _cells.Count; i++)
        {
            Grid.SetColumn(_cells[i], i % columns);
            Grid.SetRow(_cells[i], i / columns);
            _cells[i].Margin = new Thickness(0, i < columns ? 0 : 22, 0, 0);
        }
        _panels.ColumnDefinitions.Clear();
        _panels.RowDefinitions.Clear();
        _panels.Margin = new Thickness(0, layout == 1 ? 46 : 28, 0, 0);
        if (layout == 1)
        {
            _panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(850, GridUnitType.Star) });
            _panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(570, GridUnitType.Star) });
        }
        else for (int i = 0; i < 2; i++) _panels.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(_topCard, layout == 1 ? 1 : 0);
        Grid.SetRow(_topCard, layout == 1 ? 0 : 1);
        _daysCard.Margin = new Thickness(0, 0, layout == 1 ? 21 : 0, 0);
        _topCard.Margin = new Thickness(0, layout == 1 ? 0 : 16, 0, 0);
    }

    // ───────────── Image à enregistrer ─────────────
    /// <summary>Dessine le bilan hors écran, en 2400 × 1440, et l'écrit en PNG. À appeler sur le fil d'interface.</summary>
    public static void Save(MonthSummary month, BackdropArt? art, (int Count, string Detail)? won, string file)
    {
        var recap = new MonthRecap(month, art, null, null) { Margin = new Thickness(80, 64, 80, 60) };
        recap.ShowThird(won);
        SaveSheet(recap, art ?? new BackdropArt(null, null, Color.FromRgb(0x7C, 0x5C, 0xFF)), BackdropShade.Recap, null, file);
    }

    /// <summary>Dessine une page sur l'image du jeu, hors écran, et l'écrit en PNG.</summary>
    internal static void SaveSheet(FrameworkElement page, BackdropArt art, BackdropShade shade, FrameworkElement? decor, string file)
    {
        const int width = 1600, height = 960;
        const double scale = 1.5;
        var sheet = new Grid { Width = width, Height = height, UseLayoutRounding = true };
        sheet.Resources.MergedDictionaries.Add(ThemeService.Night());
        sheet.SetResourceReference(TextElement.ForegroundProperty, "Text");
        TextElement.SetFontFamily(sheet, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        TextElement.SetFontSize(sheet, 13);
        var back = new Backdrop();
        sheet.Children.Add(back);
        sheet.Children.Add(page);
        back.Show(page, art, shade, still: true, decor: decor);
        for (int pass = 0; pass < 2; pass++)   // la seconde passe place les éléments qui dépendent de la largeur
        {
            sheet.Measure(new Size(width, height));
            sheet.Arrange(new Rect(0, 0, width, height));
            sheet.UpdateLayout();
        }
        var image = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(sheet);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        string temp = file + ".tmp";
        using (var stream = File.Create(temp)) png.Save(stream);
        File.Move(temp, file, true);
    }
}
