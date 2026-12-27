using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using Path = System.Windows.Shapes.Path;
using Shape = System.Windows.Shapes.Shape;

namespace AstraHub.Views;

/// <summary>
/// Accueil, section « À finir » : jeux joués puis désinstallés (historique de Steam et jeux retirés de la bibliothèque),
/// sur une ligne de pochettes comme « Récemment joués ». Un clic sur la pochette ouvre l'installation dans Steam ;
/// « Fini » et « Ne plus rappeler » retirent le jeu de la liste, « Finis et retirés » permet de le remettre.
/// </summary>
public sealed class UnfinishedShelf : UserControl
{
    private static readonly CoverConverter Covers = new();
    private readonly WrapPanel _items = new() { Margin = new Thickness(6, 6, 0, 0) };
    private readonly TextBlock _empty;
    private readonly Button _more, _marked;
    private readonly TextBlock _moreText, _markedText;
    private List<Unfinished> _list = new(), _done = new();
    /// <summary>Progression de l'histoire des jeux désinstallés : Steam garde leurs succès.</summary>
    private Dictionary<string, Story> _stories = new();
    private bool _all, _showMarked, _loading, _again, _fetched;
    private string _shown = "";

    public UnfinishedShelf()
    {
        Focusable = false;
        _more = PerfParts.Button("", "Tout voir", "GhostButton", () => { _all = !_all; Show(); }, out _moreText);
        _marked = PerfParts.Button("", "Finis et retirés", "GhostButton", () => { _showMarked = !_showMarked; Show(); }, out _markedText);
        foreach (var b in new[] { _more, _marked }) { b.Padding = new Thickness(12, 6, 14, 6); b.Margin = new Thickness(10, 0, 0, 0); }

        var head = new DockPanel { Margin = new Thickness(0, 18, 0, 8) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_more);
        buttons.Children.Add(_marked);
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(OpenBook());
        title.Children.Add(new TextBlock { Text = "À finir", Style = (Style)Application.Current.FindResource("H2"), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(title);

        _empty = new TextBlock { Style = (Style)Application.Current.FindResource("Dim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 4, 0, 8), Visibility = Visibility.Collapsed };

        var page = new StackPanel();
        page.Children.Add(head);
        page.Children.Add(_empty);
        page.Children.Add(_items);
        Content = page;

        _items.SizeChanged += (_, e) => { if (e.WidthChanged) Show(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
        this.BindVisible<Action>(h => UnfinishedGames.Changed += h, h => UnfinishedGames.Changed -= h, () => Dispatcher.BeginInvoke(Reload));
        this.BindVisible<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(Reload));
    }

    /// <summary>Livre ouvert, laissé en cours : la page de gauche est lue, celle de droite s'arrête au marque-page. Aux couleurs du thème.</summary>
    private static FrameworkElement OpenBook()
    {
        static Path Draw(string shape, double thickness, double opacity = 1)
        {
            var path = new Path { Data = Geometry.Parse(shape), StrokeThickness = thickness, Opacity = opacity,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            path.SetResourceReference(thickness > 0 ? Shape.StrokeProperty : Shape.FillProperty, "AccentGradient");
            return path;
        }
        const string left = "M16,5.4 C12.8,3 7.6,2.4 2.6,3 L2.6,21.6 C7.6,21 12.8,21.6 16,24", right = "M16,5.4 C19.2,3 24.4,2.4 29.4,3 L29.4,21.6 C24.4,21 19.2,21.6 16,24";
        var book = new Canvas { Width = 32, Height = 26 };
        book.Children.Add(Draw(left + " Z", 0, 0.22));
        book.Children.Add(Draw(right + " Z", 0, 0.1));
        book.Children.Add(Draw(left + " M16,5.4 L16,24 " + right, 1.7));
        // Lignes déjà lues, puis la phrase qui s'interrompt.
        book.Children.Add(Draw("M6.2,8 C8.6,7.9 10.6,8.3 12.6,9.2 M6.2,12 C8.6,11.9 10.6,12.3 12.6,13.2 M6.2,16 C8.6,15.9 10.6,16.3 12.6,17.2 M19.4,13.2 C20.2,12.8 21,12.5 21.8,12.3", 1.5));
        // Marque-page.
        book.Children.Add(Draw("M23.4,1.4 L27.2,1.4 L27.2,11.4 L25.3,9.6 L23.4,11.4 Z", 0));
        return new Viewbox { Child = book, Height = 26, Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    }

    private async void Reload()
    {
        if (_loading) { _again = true; return; }
        _loading = true;
        try
        {
            do
            {
                _again = false;
                string configured = App.Settings.SteamPath;
                (_list, _done, _stories) = await Task.Run(() =>
                {
                    var (pending, marked) = UnfinishedGames.Lists();
                    string steam = SteamScanner.FindSteamPath(configured) ?? "";
                    var stories = new Dictionary<string, Story>();
                    foreach (var u in pending.Concat(marked)) if (StoryReader.Of(steam, u.SteamAppId, "") is { } story) stories[u.Key] = story;
                    return (pending, marked, stories);
                });
                _shown = "";
                Show();
            }
            while (_again);
            // Pochettes absentes du cache de Steam : une fois par ouverture d'AstraHub.
            if (!_fetched)
            {
                _fetched = true;
                var all = _list.Concat(_done).ToList();
                if (await Task.Run(() => UnfinishedGames.FetchCoversAsync(all))) { _loading = false; Reload(); return; }
            }
        }
        catch (Exception e) { Log.Error("À finir", e); }
        finally { _loading = false; }
    }

    private void Show()
    {
        var source = _showMarked ? _done : _list;
        int fit = _items.ActualWidth > 0 ? Math.Max(1, (int)((_items.ActualWidth - 6 + 14) / 142)) : 8;
        var shown = _all || _showMarked ? source : source.Take(fit).ToList();

        _more.Visibility = !_showMarked && source.Count > fit ? Visibility.Visible : Visibility.Collapsed;
        _moreText.Text = _all ? "Moins" : $"Tout voir ({source.Count})";
        _marked.Visibility = _done.Count > 0 || _showMarked ? Visibility.Visible : Visibility.Collapsed;
        _markedText.Text = _showMarked ? "Retour à la liste" : $"Finis et retirés ({_done.Count})";
        _empty.Visibility = source.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = _showMarked ? "Aucun jeu marqué fini ou retiré."
            : "Aucun jeu à finir : rien de joué puis désinstallé pour l'instant. Quand vous désinstallez un jeu commencé, il s'affiche ici.";

        string key = (_showMarked ? "m" : "l") + string.Join("|", shown.Select(u => u.Key + u.Cover + u.Mark));
        if (key == _shown) return;
        _shown = key;
        _items.Children.Clear();
        foreach (var u in shown) _items.Children.Add(Card(u));
    }

    private FrameworkElement Card(Unfinished u)
    {
        var root = new StackPanel { Width = 128, Margin = new Thickness(0, 0, 14, 12), Background = Brushes.Transparent };
        var cover = new Grid { Height = 192, Cursor = Cursors.Hand, Background = Brushes.Transparent };
        var image = u.Cover.Length > 0 ? Covers.Convert(u.Cover, typeof(ImageSource), null!, CultureInfo.InvariantCulture) as ImageSource : null;
        if (image != null && !u.CoverIsIcon)
            cover.Children.Add(new TiltCover { Source = image, HoverTarget = root, CornerRadius = 12, MaxAngle = 20, Relief = true });
        else
        {
            var plate = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
            plate.SetResourceReference(Border.BackgroundProperty, "CardAlt");
            plate.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            var inner = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10) };
            if (image != null) inner.Children.Add(new Image { Source = image, Width = 64, Height = 64, Margin = new Thickness(0, 0, 0, 10) });
            var title = new TextBlock { Text = u.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            inner.Children.Add(title);
            plate.Child = inner;
            cover.Children.Add(plate);
        }
        if (u.Mark.Length > 0) cover.Opacity = 0.55;
        cover.MouseLeftButtonUp += (_, _) => Reinstall(u);
        root.Children.Add(cover);
        _stories.TryGetValue(u.Key, out var story);
        root.Children.Add(new StoryBar { Story = story, Height = 3, Margin = new Thickness(2, 4, 2, -7) });

        var name = new TextBlock { Text = u.Name, Margin = new Thickness(2, 8, 2, 0), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        root.Children.Add(name);
        var info = new TextBlock { Text = story is { Finished: true } ? story.Text : story is { Done: > 0 } ? $"{(story.Trophies ? story.Short + " succès" : story.Short)} · {Info(u)}" : Info(u), Margin = new Thickness(2, 2, 2, 0), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        info.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        root.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
        if (u.Mark.Length == 0)
        {
            actions.Children.Add(Small("", "Fini", $"J'ai fini {u.Name} : il quitte la liste.", () => Mark(u, "fini")));
            actions.Children.Add(Small("", null, "Ne plus me le rappeler (jeu sans fin, essai abandonné…).", () => Mark(u, "retiré")));
        }
        else
            actions.Children.Add(Small("", u.Mark == "fini" ? "Fini · remettre" : "Retiré · remettre", "Le remettre dans la liste « À finir ».", () => Mark(u, null)));
        root.Children.Add(actions);
        return root;
    }

    private static Button Small(string glyph, string? text, string tip, Action click)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(PerfParts.Glyph(glyph, 11));
        if (text != null) row.Children.Add(new TextBlock { Text = text, FontSize = 11.5, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)Application.Current.FindResource("GhostButton"), Padding = new Thickness(9, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), Content = row, ToolTip = tip };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>« 26 h · sept. 2026 » : temps de jeu connu et dernière partie.</summary>
    private static string Info(Unfinished u)
    {
        var parts = new List<string>();
        if (u.Minutes > 0) parts.Add(PlayTracker.Duration(u.Minutes));
        if (u.Last is DateTime last)
            parts.Add(DateTime.Now - last < TimeSpan.FromDays(45) ? "joué le " + last.ToString("d MMM", CultureInfo.GetCultureInfo("fr-FR")) : last.ToString("MMM yyyy", CultureInfo.GetCultureInfo("fr-FR")));
        return parts.Count > 0 ? string.Join(" · ", parts) : "temps de jeu inconnu";
    }

    private void Mark(Unfinished u, string? mark)
    {
        UnfinishedGames.Mark(u.Key, mark);
        App.Toast(mark == "fini" ? $"{u.Name} : marqué fini, bravo !" : mark == "retiré" ? $"{u.Name} ne sera plus rappelé." : $"{u.Name} est de retour dans « À finir ».");
    }

    private static void Reinstall(Unfinished u)
    {
        if (u.SteamAppId.Length > 0 && u.Where == "Steam")
        {
            // Fenêtre d'installation de Steam (aucun téléchargement sans votre accord dans Steam).
            bool ok = Admin.StartNormal("steam://install/" + u.SteamAppId, null, null, false);
            App.Toast(ok ? $"Steam ouvre l'installation de {u.Name}." : "Steam n'a pas pu être ouvert.", !ok);
        }
        else if (u.Where.Length > 2 && u.Where[1] == ':')
            App.Toast($"{u.Name} était installé dans {u.Where} : réinstallez-le pour le finir.");
        else
            App.Toast(u.Where.Length > 0 ? $"{u.Name} : réinstallez-le avec {u.Where} pour le finir." : $"{u.Name} : réinstallez-le pour le finir.");
    }
}
