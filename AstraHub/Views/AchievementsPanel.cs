using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Succès Steam d'un jeu sur sa fiche : l'anneau de progression, ceux de la dernière partie avec leur heure, puis tous les
/// succès, débloqués d'abord. Tout vient des fichiers de Steam et du journal ; un succès caché reste caché.
/// </summary>
internal sealed class AchievementsPanel : Border
{
    private const int FirstLook = 72;   // au-delà, « + N » ouvre le reste
    private readonly string _appId;
    private readonly WrapPanel _grid = new() { Margin = new Thickness(0, 0, -10, -10) };
    private readonly Grid _columns = new();
    private readonly FrameworkElement _all;
    private List<SteamAchievement> _sorted = [];

    public AchievementsPanel(string appId, List<SteamAchievement> list, List<PlaySession> sessions)
    {
        _appId = appId;
        CornerRadius = new CornerRadius(18);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(26, 22, 26, 22);
        SetResourceReference(BackgroundProperty, "Card");
        SetResourceReference(BorderBrushProperty, "Stroke");
        MinHeight = 382;

        // Partie la plus récente qui a rapporté des succès ; sinon les derniers débloqués, avec leur date.
        PlaySession? session = null;
        List<SteamAchievement> shown = [];
        foreach (var s in sessions.OrderByDescending(s => s.Start))
            if (SteamAchievements.During(list, s.Start, s.Minutes) is { Count: > 0 } during) { session = s; shown = during; break; }
        int won = list.Count(a => a.Unlocked);
        string title, note;
        if (session != null)
        {
            title = $"Partie du {session.Start.ToString(session.Start.Year == DateTime.Today.Year ? "d MMMM" : "d MMMM yyyy")}";
            note = $"{shown.Count} succès en {GameView.Duration(session.Minutes)}";
        }
        else if (won > 0)
        {
            shown = list.Where(a => a.Unlocked).OrderByDescending(a => a.When ?? DateTime.MinValue).ToList();
            title = "Derniers débloqués";
            note = "";
        }
        else
        {
            shown = list.Where(a => !a.Hidden).ToList();
            title = "À débloquer";
            note = "";
        }

        // ── Anneau ──
        var ring = new AchievementRing { Width = 142, Height = 142, Share = list.Count == 0 ? 0 : (double)won / list.Count, Value = won.ToString() };
        System.Windows.Automation.AutomationProperties.SetName(ring, $"{won} succès sur {list.Count}");
        var left = new StackPanel { Width = 170, HorizontalAlignment = HorizontalAlignment.Left };
        left.Children.Add(Text("SUCCÈS STEAM", 11, FontWeights.Bold, "TextDim").Tweak(t => t.Margin = new Thickness(0, 0, 0, 22)));
        left.Children.Add(ring);
        left.Children.Add(Text($"sur {list.Count}", 15, FontWeights.SemiBold, "Text").Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 12, 0, 0); }));
        left.Children.Add(Text(won == list.Count ? "tous débloqués" : $"{Math.Floor(100.0 * won / Math.Max(1, list.Count)):0} % débloqués", 13, FontWeights.Normal, "TextDim").Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 3, 0, 0); }));

        // ── Dernière partie ──
        var middle = new StackPanel();
        middle.Children.Add(Header(title, Text(note, 13, FontWeights.SemiBold, null).Tweak(t => t.Foreground = AchievementRing.Gold)));
        foreach (var a in shown.Take(5)) middle.Children.Add(Row(a, session != null));

        // ── Tous ──
        _sorted = list.OrderByDescending(a => a.Unlocked).ThenByDescending(a => a.When ?? DateTime.MinValue).ToList();
        Fill(FirstLook);
        _all = new StackPanel { Children = { Header("Tous les succès", Text("Débloqués d'abord", 13, FontWeights.Normal, "TextDim")), _grid } };

        _columns.Children.Add(left);
        _columns.Children.Add(middle);
        _columns.Children.Add(_all);
        Child = _columns;
        SizeChanged += (_, e) => { if (e.WidthChanged) Arrange(e.NewSize.Width); };
        Arrange(1441);
    }

    private int _layout;

    /// <summary>Trois colonnes ; fenêtre étroite : la grille passe dessous.</summary>
    private void Arrange(double width)
    {
        int layout = width >= 1040 ? 1 : 2;
        if (layout == _layout) return;
        _layout = layout;
        _columns.ColumnDefinitions.Clear();
        _columns.RowDefinitions.Clear();
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(204) });
        _columns.ColumnDefinitions.Add(new ColumnDefinition { Width = layout == 1 ? new GridLength(504) : new GridLength(1, GridUnitType.Star) });
        if (layout == 1) _columns.ColumnDefinitions.Add(new ColumnDefinition());
        else { _columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); }
        var middle = (FrameworkElement)_columns.Children[1];
        Grid.SetColumn(middle, 1);
        middle.Margin = new Thickness(0, 0, layout == 1 ? 34 : 0, 0);
        Grid.SetColumn(_all, layout == 1 ? 2 : 0);
        Grid.SetColumnSpan(_all, layout == 1 ? 1 : 2);
        Grid.SetRow(_all, layout == 1 ? 0 : 1);
        _all.Margin = new Thickness(0, layout == 1 ? 0 : 18, 0, 0);
    }

    private static TextBlock Text(string text, double size, FontWeight weight, string? color) =>
        new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis }.Tweak(t => { if (color != null) t.SetResourceReference(TextBlock.ForegroundProperty, color); });

    private static DockPanel Header(string title, TextBlock note)
    {
        DockPanel.SetDock(note, Dock.Right);
        note.VerticalAlignment = VerticalAlignment.Center;
        return new DockPanel { Margin = new Thickness(0, 0, 0, 16), Children = { note, Text(title, 14, FontWeights.Bold, "Text") } };
    }

    internal static readonly System.Windows.Media.Effects.DropShadowEffect Shine = NewShine();
    private static System.Windows.Media.Effects.DropShadowEffect NewShine()
    {
        var e = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0xFB, 0xBF, 0x24), ShadowDepth = 0, BlurRadius = 16, Opacity = .34 };
        e.Freeze();
        return e;
    }

    private static string NameOf(SteamAchievement a) => a.Hidden && !a.Unlocked ? "Succès caché" : a.Name;
    private static string TextOf(SteamAchievement a) => a.Hidden && !a.Unlocked ? "À découvrir en jouant." : a.Text;

    private DockPanel Row(SteamAchievement a, bool sameDay)
    {
        var icon = Tile(a, 46, 11);
        icon.Margin = new Thickness(0, 0, 13, 0);
        icon.ToolTip = null;
        if (a.Unlocked) icon.Effect = Shine;
        DockPanel.SetDock(icon, Dock.Left);
        string when = a.When is not DateTime w ? "" : sameDay ? w.ToString("HH:mm") : w.ToString("d MMM yyyy");
        var time = Text(when, 12, FontWeights.Normal, "TextDim").Tweak(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(12, 0, 0, 0); });
        DockPanel.SetDock(time, Dock.Right);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(NameOf(a), 14, FontWeights.SemiBold, "Text"), Text(TextOf(a), 12, FontWeights.Normal, "TextDim").Tweak(t => t.ToolTip = TextOf(a).Length > 60 ? TextOf(a) : null) } };
        return new DockPanel { Margin = new Thickness(0, 0, 0, 11), Children = { icon, time, text } };
    }

    /// <summary>Case d'un succès : son image, chargée hors du fil d'interface.</summary>
    private Border Tile(SteamAchievement a, double size, double radius) => Tile(_appId, a, size, radius);

    internal static Border Tile(string appId, SteamAchievement a, double size, double radius)
    {
        var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), Opacity = a.Unlocked ? 1 : .38,
            ToolTip = NameOf(a) + (TextOf(a).Length > 0 ? "\n" + TextOf(a) : "") + (a.When is DateTime w ? $"\nDébloqué le {w:d MMMM yyyy à HH:mm}" : a.Unlocked ? "\nDébloqué" : "") };
        System.Windows.Automation.AutomationProperties.SetName(tile, NameOf(a));
        tile.SetResourceReference(BackgroundProperty, "Raise3");
        Load(appId, tile, a.Shown, (int)size * 2);
        return tile;
    }

    private static async void Load(string appId, Border tile, string name, int pixels)
    {
        try
        {
            var image = await Task.Run(async () => await SteamAchievements.IconAsync(appId, name) is string file ? GameView.Load(file, pixels) : null);
            if (image == null)
            {
                // Image retirée du serveur de Steam, ou hors ligne.
                tile.Child = PerfParts.Glyph("\uE734", tile.Width * .38).Tweak(g => { g.HorizontalAlignment = HorizontalAlignment.Center; g.Foreground = Brushes.White; g.Opacity = .55; });
                return;
            }
            var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            tile.Background = brush;
        }
        catch (Exception e) { Core.Log.Error("Image d'un succès", e); }
    }

    private void Fill(int limit)
    {
        _grid.Children.Clear();
        bool more = _sorted.Count > limit;
        foreach (var a in more ? _sorted.Take(limit - 1) : _sorted) _grid.Children.Add(Tile(a, 41, 10).Tweak(t => t.Margin = new Thickness(0, 0, 10, 10)));
        if (!more) return;
        var rest = new Button { Width = 41, Height = 41, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(0), Template = GameView.GlassTemplate(), Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Afficher tous les succès", Content = Text($"+{_sorted.Count - limit + 1}", 12, FontWeights.SemiBold, "Text") };
        rest.Click += (_, _) => Fill(int.MaxValue);
        _grid.Children.Add(rest);
    }
}

/// <summary>Anneau de progression des succès, en or, avec leur nombre au centre.</summary>
internal sealed class AchievementRing : FrameworkElement
{
    public double Share { get; init; }
    public string Value { get; init; } = "";
    public double Thickness { get; init; } = 11;
    /// <summary>Taille du texte ; 0 : selon sa longueur.</summary>
    public double TextSize { get; init; }
    internal static readonly Brush Gold = Frozen(new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24)));
    private static readonly Brush Arc = Frozen(new LinearGradientBrush(Color.FromRgb(0xFB, 0xBF, 0x24), Color.FromRgb(0xF9, 0x73, 0x16), 90));
    private static readonly Brush Track = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));
    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        double thickness = Thickness;
        double r = (Math.Min(ActualWidth, ActualHeight) - thickness) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, thickness), center, r, r);
        double share = Math.Clamp(Share, 0, 1);
        var pen = new Pen(Arc, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (share >= .9999) dc.DrawEllipse(null, pen, center, r, r);
        else if (share > 0)
        {
            double a = share * 2 * Math.PI;
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                g.BeginFigure(new Point(center.X, center.Y - r), false, false);
                g.ArcTo(new Point(center.X + r * Math.Sin(a), center.Y - r * Math.Cos(a)), new Size(r, r), 0, share > .5, SweepDirection.Clockwise, true, false);
            }
            path.Freeze();
            dc.DrawGeometry(null, pen, path);
        }
        var text = new FormattedText(Value, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), TextSize > 0 ? TextSize : Value.Length > 3 ? 30 : 40, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
    }
}
