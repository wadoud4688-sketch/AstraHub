using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Gestionnaire de mods : la liste des jeux à gauche, le jeu choisi en bandeau (image, chiffres, boutons), ses mods
/// dans l'ordre de priorité, une zone où glisser une archive .zip ou un dossier, et le fonctionnement en 4 étapes.
/// Les mods sont gardés à part et copiés dans le jeu à l'activation ; tout fichier remplacé est sauvegardé.
/// </summary>
public sealed class ModsView : UserControl
{
    private static readonly CoverConverter Covers = new();

    private readonly TextBox _search = new() { Padding = new Thickness(30, 7, 8, 7), FontSize = 12.5 };
    private readonly StackPanel _games = new();
    private readonly Dictionary<string, (int Mods, int Active)> _counts = new();
    private readonly Dictionary<Game, Border> _gameRows = new();

    // Bandeau
    private readonly Grid _heroGrid = new();
    private readonly Image _art = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    private readonly Image _logo = new() { MaxHeight = 58, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _name = new() { FontSize = 28, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    private readonly WrapPanel _meta = new() { Margin = new Thickness(0, 0, 0, 10) };
    private readonly WrapPanel _heroButtons = new();
    private readonly TextBlock _path = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340 };
    private readonly Border _pathPill;
    private string _artFor = "";

    // Mods
    private readonly StackPanel _mods = new();
    private readonly TextBlock _empty = Dim("Aucun mod pour ce jeu. Ajoutez une archive .zip ou un dossier, ou glissez-les ci-dessous.", 12);
    private readonly TextBlock _status = Dim("", 11.5);
    private readonly Border _interrupted;
    private readonly Border _drop;
    private readonly Grid _body = new();
    private readonly StackPanel _placeholder;

    private ModManager? _mgr;
    private bool _busy;

    public ModsView()
    {
        // ── Liste des jeux ──
        var searchIcon = Glyph("\uE721", 12.5);
        searchIcon.Margin = new Thickness(11, 0, 0, 0);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.IsHitTestVisible = false;
        searchIcon.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        _search.TextChanged += (_, _) => FillGames();
        System.Windows.Automation.AutomationProperties.SetName(_search, "Rechercher un jeu");
        var searchHint = Dim("Rechercher un jeu", 12.5);
        searchHint.Margin = new Thickness(31, 0, 0, 0);
        searchHint.VerticalAlignment = VerticalAlignment.Center;
        searchHint.IsHitTestVisible = false;
        _search.TextChanged += (_, _) => searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var searchBox = new Grid { Margin = new Thickness(2, 0, 2, 8), Children = { _search, searchIcon, searchHint } };
        DockPanel.SetDock(searchBox, Dock.Top);
        var gamesScroll = new ScrollViewer { Content = _games, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        var left = new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(8, 10, 8, 10), Margin = new Thickness(0, 0, 12, 0), Width = 250, VerticalAlignment = VerticalAlignment.Stretch,
            Child = new DockPanel { Children = { searchBox, gamesScroll } } };

        // ── Bandeau du jeu ──
        var shade = new Border
        {
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0xEB, 0x06, 0x07, 0x0A), 0), new(Color.FromArgb(0x8C, 0x06, 0x07, 0x0A), 0.5), new(Color.FromArgb(0x1A, 0x06, 0x07, 0x0A), 0.8),
            }, new Point(0, 0), new Point(1, 0)),
            Child = new Border { Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0x99, 0x06, 0x07, 0x0A), 90) },
        };
        var kicker = new TextBlock { Text = "MODS DU JEU", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(0, 0, 0, 8) };
        var heroText = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 18, 26, 20), Children = { kicker, _logo, _name, _meta, _heroButtons } };
        _pathPill = GameView.Glass(_path, new Thickness(0, 16, 18, 0));
        _pathPill.Padding = new Thickness(9, 4, 9, 5);
        _pathPill.HorizontalAlignment = HorizontalAlignment.Right;
        _pathPill.VerticalAlignment = VerticalAlignment.Top;
        _pathPill.Cursor = Cursors.Hand;
        _pathPill.MouseLeftButtonUp += (_, _) => OpenGameDir();
        _heroButtons.Children.Add(HeroButton("\uE710", "Ajouter un mod (.zip)", true, AddZip, "Choisir une archive .zip contenant le mod"));
        _heroButtons.Children.Add(HeroButton("\uE8F4", "Depuis un dossier", false, AddFolder, "Choisir un dossier contenant les fichiers du mod"));
        _heroButtons.Children.Add(HeroButton("\uE838", "Dossier du jeu", false, OpenGameDir, null));
        _heroButtons.Children.Add(HeroButton("\uE81C", "Restaurer l'état d'origine", false, RestoreOriginal, "Désactive tous les mods et remet tous les fichiers d'origine du jeu"));
        _heroGrid.Children.Add(_art);
        _heroGrid.Children.Add(shade);
        _heroGrid.Children.Add(heroText);
        _heroGrid.Children.Add(_pathPill);
        var hero = new Border { Height = 226, CornerRadius = new CornerRadius(18), Child = _heroGrid, ClipToBounds = true,
            Background = new LinearGradientBrush(Color.FromRgb(0x1C, 0x17, 0x33), Color.FromRgb(0x0D, 0x12, 0x20), 20) };
        hero.Loaded += (_, _) => GameView.ClipRounded(hero, 18);
        hero.SizeChanged += (_, _) => GameView.ClipRounded(hero, 18);

        // ── Mods ──
        var hint = Dim("En cas de conflit, le dernier mod de la liste l’emporte.", 11.5);
        hint.Margin = new Thickness(0,4,0,0);
        var modsHeader = new StackPanel { Margin = new Thickness(0, 0, 0, 6), Children = { Label("Mods installés").Tweak(Dimmed), hint } };
        var dropIcon = Glyph("\uE896", 17);
        dropIcon.HorizontalAlignment = HorizontalAlignment.Center;
        dropIcon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var dropTile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Child = dropIcon, Margin = new Thickness(0, 0, 12, 0) };
        dropTile.SetResourceReference(Border.BackgroundProperty, "Raise2");
        var dropTitle = new TextBlock { Text = "Glissez une archive .zip ou un dossier ici", FontSize = 12.8, FontWeight = FontWeights.SemiBold };
        dropTitle.TextWrapping = TextWrapping.Wrap;
        dropTitle.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var dropText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { dropTitle, Dim("Les archives .7z et .rar doivent d'abord être extraites.", 11.5) } };
        var dashed = new System.Windows.Shapes.Rectangle { RadiusX = 14, RadiusY = 14, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 } };
        dashed.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Stroke");
        _drop = new Border { Margin = new Thickness(0, 10, 0, 0), Child = new Grid { Children = { dashed, new DockPanel { Margin = new Thickness(14), Children = { dropTile, dropText } } } } };
        DockPanel.SetDock(dropTile, Dock.Left);
        _status.Margin = new Thickness(0, 10, 0, 0);
        _empty.Margin = new Thickness(0, 4, 0, 4);
        var resume = Button("\uE72C", "Terminer la copie", "GhostButton", async () => await RunAsync(m => m.Resume()), out _);
        resume.Margin = new Thickness(0, 8, 0, 0);
        resume.HorizontalAlignment = HorizontalAlignment.Left;
        var interruptedText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
            Text = "La dernière opération sur les mods a été coupée. Le jeu contient peut-être un mélange de fichiers. Termine la copie ou restaure l’état d’origine avant de jouer." };
        interruptedText.SetResourceReference(TextBlock.ForegroundProperty, "WarnText");
        _interrupted = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 11, 14, 12), Margin = new Thickness(0, 4, 0, 8), Visibility = Visibility.Collapsed,
            Child = new StackPanel { Children = { interruptedText, resume } } };
        _interrupted.SetResourceReference(Border.BackgroundProperty, "WarnWash");
        var modsCard = Card(modsHeader, new StackPanel { Children = { _interrupted, _mods, _empty, _drop, _status } }, new Thickness(0, 0, 12, 0));
        modsCard.VerticalAlignment = VerticalAlignment.Top;

        var steps = new StackPanel();
        var profiles = Button("\uE8B7", "Mes profils", "GhostButton", Profiles, out _);
        var conflicts = Button("\uE946", "Voir les conflits", "GhostButton", () => ReviewConflicts(), out _);
        var history = Button("\uE81C", "Historique", "GhostButton", History, out _);
        profiles.Margin = conflicts.Margin = history.Margin = new Thickness(0,8,6,0);
        modsHeader.Children.Add(new WrapPanel { Children = { profiles, conflicts, history } });
        AddStep(steps, 1, "Le mod est gardé à part", "dans AstraHub : rien ne touche le jeu à l'ajout");
        AddStep(steps, 2, "À l'activation, ses fichiers sont copiés", "dans le sous-dossier du jeu choisi à l'ajout");
        AddStep(steps, 3, "Un fichier du jeu remplacé est sauvegardé", "et remis en place à la désactivation");
        AddStep(steps, 4, "« Restaurer l'état d'origine »", "coupe tous les mods et rend le jeu intact");
        var howCard = Card(new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { Label("Comment ça marche").Tweak(Dimmed) } }, steps, new Thickness(0));
        howCard.VerticalAlignment = VerticalAlignment.Top;

        var lower = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 230 });
        lower.Children.Add(modsCard);
        Grid.SetColumn(howCard, 1);
        lower.Children.Add(howCard);
        lower.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        lower.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        lower.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 730;
            Grid.SetColumnSpan(modsCard, narrow ? 2 : 1);
            Grid.SetColumnSpan(howCard, narrow ? 2 : 1);
            Grid.SetRow(howCard, narrow ? 1 : 0);
            Grid.SetColumn(howCard, narrow ? 0 : 1);
            modsCard.Margin = narrow ? new Thickness(0,0,0,12) : new Thickness(0,0,12,0);
            hero.Height = narrow ? 288 : 226;
        };
        var rightStack = new StackPanel { Children = { hero, lower } };
        var rightScroll = new ScrollViewer { Content = rightStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Padding = new Thickness(0, 0, 6, 0) };

        // Aucun jeu choisi (bibliothèque vide)
        var phIcon = Glyph("\uEA86", 46);
        phIcon.HorizontalAlignment = HorizontalAlignment.Center;
        phIcon.SetResourceReference(TextBlock.ForegroundProperty, "Stroke");
        _placeholder = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 380, Visibility = Visibility.Collapsed,
            Children = { phIcon, new TextBlock { Text = "Choisissez un jeu", FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 6) },
                Dim("Sélectionnez un jeu à gauche pour ajouter, activer ou retirer ses mods.", 12).Tweak(t => t.TextAlignment = TextAlignment.Center) } };

        _body.Children.Add(rightScroll);
        _body.Children.Add(_placeholder);
        var root = new Grid { Margin = new Thickness(0, 0, 4, 12) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.Children.Add(left);
        Grid.SetColumn(_body, 1);
        root.Children.Add(_body);
        Content = root;

        // Glisser-déposer : une archive .zip ou un dossier, n'importe où sur la page.
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = _mgr != null && DroppedPath(e) != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) =>
        {
            if (_mgr == null || DroppedPath(e) is not { } path) return;
            e.Handled = true;
            Dispatcher.BeginInvoke(() => { if (Directory.Exists(path)) AddFolder(path); else AddZip(path); });
        };

        IsVisibleChanged += (_, _) => { if (IsVisible) { FillGames(); CountModsAsync(); } };
        FillGames();
        CountModsAsync();
        SelectFirst();
    }

    private static void Dimmed(TextBlock t) => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");

    private static string? DroppedPath(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files) return null;
        string p = files[0];
        return Directory.Exists(p) || (File.Exists(p) && p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) ? p : null;
    }

    private static void AddStep(StackPanel steps, int n, string title, string detail)
    {
        var num = new TextBlock { Text = n.ToString(), FontSize = 10.5, FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var dot = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Child = num, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        dot.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        DockPanel.SetDock(dot, Dock.Left);
        var text = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 12.5, TextWrapping = TextWrapping.Wrap }, Dim(detail, 11) } };
        var row = new Border { BorderThickness = new Thickness(0, steps.Children.Count == 0 ? 0 : 1, 0, 0), Padding = new Thickness(0, 8, 0, 8), Child = new DockPanel { Children = { dot, text } } };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        steps.Children.Add(row);
    }

    /// <summary>Bouton « verre » du bandeau (lisible sur l'image du jeu).</summary>
    private static Border HeroButton(string glyph, string text, bool primary, Action click, string? tip)
    {
        var g = Glyph(glyph, 13);
        g.Foreground = Brushes.White;
        g.Margin = new Thickness(0, 0, 7, 0);
        var b = new Button { Content = Row(g, new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 12.5, FontWeight = FontWeights.SemiBold }), Cursor = Cursors.Hand, Padding = new Thickness(12, 7, 13, 8),
            ToolTip = tip, FocusVisualStyle = null, Template = GameView.GlassTemplate() };
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        var wrap = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(primary ? 0 : 1), Child = b, Margin = new Thickness(0, 6, 8, 0) };
        if (primary) wrap.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        else { wrap.Background = new SolidColorBrush(Color.FromArgb(0x6B, 0, 0, 0)); wrap.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)); }
        return wrap;   // le bouton reste un Button (clavier, accessibilité) ; son cadre porte la couleur
    }

    // ───────────── Jeux ─────────────
    private void FillGames()
    {
        string q = _search.Text.Trim();
        var games = App.Library.Games.Where(g => !g.Hidden && (q.Length == 0 || g.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(g => _counts.GetValueOrDefault(g.Id).Mods > 0).ThenByDescending(g => g.LastPlayed).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _games.Children.Clear();
        _gameRows.Clear();
        foreach (var g in games)
        {
            var row = GameRow(g);
            _gameRows[g] = row;
            _games.Children.Add(row);
        }
        Highlight();
    }

    private Border GameRow(Game g)
    {
        var cover = new Grid { Width = 28, Height = 38, Margin = new Thickness(0, 0, 10, 0) };
        var back = new Border { CornerRadius = new CornerRadius(5) };
        back.SetResourceReference(Border.BackgroundProperty, "CardAlt");
        cover.Children.Add(back);
        if (Covers.Convert(g.CoverPath, typeof(ImageSource), "small", CultureInfo.CurrentCulture) is ImageSource src)
            cover.Children.Add(new Image { Source = src, Stretch = g.CoverIsIcon ? Stretch.Uniform : Stretch.UniformToFill, Margin = new Thickness(g.CoverIsIcon ? 4 : 0) });
        else cover.Children.Add(Glyph("\uE7FC", 13).Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; Dimmed(t); }));
        cover.Clip = new RectangleGeometry(new Rect(0, 0, 28, 38), 5, 5);
        var (mods, active) = _counts.GetValueOrDefault(g.Id);
        var name = new TextBlock { Text = g.Name, FontSize = 12.8, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        string where = g.StoreName;
        var sub = Dim(mods == 0 ? where : $"{where} · {Plural(active, "mod actif", "mods actifs")}", 10.5);
        sub.TextWrapping = TextWrapping.NoWrap;
        var dock = new DockPanel { Children = { cover } };
        DockPanel.SetDock(cover, Dock.Left);
        if (mods > 0)
        {
            var count = new TextBlock { Text = mods.ToString(), FontSize = 10, FontWeight = FontWeights.Bold };
            count.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            var badge = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Child = count };
            badge.SetResourceReference(Border.BackgroundProperty, "AccentWash");
            DockPanel.SetDock(badge, Dock.Right);
            dock.Children.Add(badge);
        }
        dock.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, sub } });
        var row = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(7, 5, 8, 5), Margin = new Thickness(0, 0, 0, 2), Child = dock, Cursor = Cursors.Hand,
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Tag = name };
        System.Windows.Automation.AutomationProperties.SetName(row, g.Name);
        row.MouseEnter += (_, _) => { if (_mgr?.Game != g) row.SetResourceReference(Border.BackgroundProperty, "Raise1"); };
        row.MouseLeave += (_, _) => { if (_mgr?.Game != g) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (_, _) => Select(g);
        return row;
    }

    private void Highlight()
    {
        foreach (var (g, row) in _gameRows)
        {
            bool on = _mgr?.Game == g;
            if (on) { row.SetResourceReference(Border.BackgroundProperty, "AccentWash"); row.SetResourceReference(Border.BorderBrushProperty, "Accent2Line"); }
            else { row.Background = Brushes.Transparent; row.BorderBrush = Brushes.Transparent; }
            ((TextBlock)row.Tag).SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "Text");
        }
    }

    /// <summary>Nombre de mods de chaque jeu (fichiers de l'état, lus hors du fil d'interface).</summary>
    private async void CountModsAsync()
    {
        try
        {
            var games = App.Library.Games.ToList();
            var counts = await Task.Run(() => games.Where(g => File.Exists(Path.Combine(AppPaths.Mods, g.Id, "mods.json")))
                .Select(g => (g.Id, State: Store.Load<ModState>(Path.Combine(AppPaths.Mods, g.Id, "mods.json")))).ToList());
            bool changed = false;
            foreach (var (id, state) in counts)
            {
                var c = (state.Mods.Count, state.Mods.Count(m => m.Enabled));
                if (_counts.GetValueOrDefault(id) != c) { _counts[id] = c; changed = true; }
            }
            if (changed) FillGames();
        }
        catch (Exception e) { Log.Error("Mods / comptage", e); }
    }

    private void SelectFirst()
    {
        var first = App.Library.Games.Where(g => !g.Hidden).OrderByDescending(g => g.LastPlayed).FirstOrDefault();
        if (first != null) Select(first); else ShowEmpty();
    }

    private void ShowEmpty()
    {
        _mgr = null;
        _placeholder.Visibility = Visibility.Visible;
        ((UIElement)_body.Children[0]).Visibility = Visibility.Collapsed;
    }

    public void SelectGame(Game game)
    {
        if (!_gameRows.ContainsKey(game)) { _search.Text = ""; FillGames(); }
        Select(game);
        _gameRows.GetValueOrDefault(game)?.BringIntoView();
    }

    private void Select(Game g)
    {
        if (_mgr?.Game == g) return;
        try { _mgr = new ModManager(g); }
        catch (Exception ex)
        {
            ShowEmpty();
            Log.Error("Journal des mods", ex);
            App.Toast("Journal des mods illisible. Déploiement bloqué pour préserver les originaux.", true);
            return;
        }
        _placeholder.Visibility = Visibility.Collapsed;
        ((UIElement)_body.Children[0]).Visibility = Visibility.Visible;
        _name.Text = g.Name;
        _path.Text = g.InstallDir;
        _pathPill.Visibility = string.IsNullOrEmpty(g.InstallDir) ? Visibility.Collapsed : Visibility.Visible;
        _pathPill.ToolTip = g.InstallDir + "\nCliquer pour ouvrir le dossier du jeu";
        Highlight();
        LoadArtAsync(g);
        RefreshMods();
    }

    private async void LoadArtAsync(Game g)
    {
        _artFor = g.Id;
        _art.BeginAnimation(OpacityProperty, null);
        _art.Opacity = 0; _art.Source = null; _art.Margin = new Thickness(0);
        _logo.Visibility = Visibility.Collapsed; _name.Visibility = Visibility.Visible;
        try
        {
            bool isSteam = g.Source == GameSource.Steam;
            string appId = g.SteamAppId, cover = g.CoverIsIcon ? "" : g.CoverPath, steam = "";
            if (isSteam) try { steam = SteamScanner.FindSteamPath(App.Settings.SteamPath) ?? ""; } catch { }
            var (hero, logo, blurred) = await Task.Run(() => GameView.LoadArt(isSteam, steam, appId, cover, g.Panorama));
            if (_artFor != g.Id) return;
            if (hero != null)
            {
                if (blurred)
                {
                    double width = Math.Max(600, ActualWidth) + 120;
                    hero = await Task.Run(() => SoftBlur.Of(hero, width, width * hero.PixelHeight / hero.PixelWidth, 40, false));
                    if (_artFor != g.Id) return;
                    _art.Margin = new Thickness(-60);
                }
                _art.Source = hero;
                _art.BeginAnimation(OpacityProperty, new DoubleAnimation(blurred ? 0.6 : 1, TimeSpan.FromMilliseconds(260)));
            }
            if (logo != null) { _logo.Source = logo; _logo.Visibility = Visibility.Visible; _name.Visibility = Visibility.Collapsed; }
        }
        catch (Exception e) { Log.Error("Mods / image du jeu", e); }
    }

    private static string Plural(int n, string one, string many) => $"{n} {(n > 1 ? many : one)}";

    private void SetMeta(params string[] items)
    {
        _meta.Children.Clear();
        foreach (var text in items)
        {
            var t = new TextBlock { Text = text, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)) };
            _meta.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(0, 0, 6, 6), Child = t,
                Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF)) });
        }
    }

    // ───────────── Mods ─────────────
    private void RefreshMods(string? status = null)
    {
        if (_mgr == null) return;
        var state = _mgr.State;
        int active = state.Mods.Count(m => m.Enabled), backups = _mgr.BackupCount;
        SetMeta(Plural(state.Mods.Count, "mod", "mods"), Plural(active, "actif", "actifs"), Plural(state.Deployed.Count, "fichier déployé", "fichiers déployés"),
            Plural(backups, "fichier d'origine gardé", "fichiers d'origine gardés"));
        _mods.Children.Clear();
        for (int i = 0; i < state.Mods.Count; i++) _mods.Children.Add(ModRow(state, state.Mods[i], i));
        _empty.Visibility = state.Mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _interrupted.Visibility = !_busy && state.Interrupted ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = _busy ? "Opération en cours…" : status ?? "";
        _status.Visibility = _status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _counts[_mgr.Game.Id] = (state.Mods.Count, active);
    }

    private Border ModRow(ModState state, ModEntry mod, int index)
    {
        var num = new TextBlock { Text = (index + 1).ToString(), FontSize = 11, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Dimmed(num);
        var order = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(7), Child = num, Margin = new Thickness(0, 0, 10, 0), ToolTip = "Ordre d'application : le plus bas l'emporte en cas de conflit" };
        order.SetResourceReference(Border.BackgroundProperty, "Raise2");
        var icon = Glyph("\uEA86", 15);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Child = icon, Margin = new Thickness(0, 0, 12, 0) };
        if (mod.Enabled) { tile.SetResourceReference(Border.BackgroundProperty, "AccentGradient"); icon.Foreground = Brushes.White; }
        else { tile.SetResourceReference(Border.BackgroundProperty, "Raise2"); Dimmed(icon); }

        int replaced = state.Deployed.Count(d => d.ModId == mod.Id && d.HadOriginal);
        var title = new DockPanel();
        var name = new TextBlock { Text = mod.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        if (replaced > 0)
        {
            var tagText = new TextBlock { Text = replaced == 1 ? "remplace un fichier" : $"remplace {replaced} fichiers", FontSize = 10, FontWeight = FontWeights.Bold };
            tagText.SetResourceReference(TextBlock.ForegroundProperty, "WarnText");
            var tag = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = tagText,
                ToolTip = "Les fichiers d'origine remplacés sont gardés en sauvegarde et remis en place à la désactivation." };
            tag.SetResourceReference(Border.BackgroundProperty, "WarnWash");
            DockPanel.SetDock(tag, Dock.Right);
            title.Children.Add(tag);
        }
        title.Children.Add(name);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        string target = mod.TargetSubDir.Length == 0 ? "racine du jeu" : mod.TargetSubDir;
        var info = Dim($"{target} · {Plural(mod.FileCount, "fichier", "fichiers")} · {Fmt.Bytes(mod.SizeBytes)} · ajouté le {mod.AddedAt.ToString(mod.AddedAt.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy")}", 11.5);
        info.TextWrapping = TextWrapping.NoWrap;
        info.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, info } };

        var toggle = new CheckBox { Style = Res<Style>("Switch"), IsChecked = mod.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), ToolTip = mod.Enabled ? "Désactiver (remet les fichiers d'origine)" : "Activer (copie les fichiers dans le jeu)" };
        System.Windows.Automation.AutomationProperties.SetName(toggle, "Activer " + mod.Name);
        toggle.Click += async (_, _) =>
        {
            bool wanted = toggle.IsChecked == true;
            toggle.IsChecked = mod.Enabled;
            if (wanted) ReviewConflicts(mod);
            else await RunAsync(m => m.SetEnabled(mod, false));
        };
        var actions = Row(
            IconBtn("\uE70E", "Monter (priorité plus faible)", async () => await RunAsync(m => m.Move(mod, -1)), index > 0),
            IconBtn("\uE70D", "Descendre (l'emporte en cas de conflit)", async () => await RunAsync(m => m.Move(mod, +1)), index < state.Mods.Count - 1),
            IconBtn("\uE8A5", "Voir les fichiers du mod", () => ShowFiles(mod), true),
            IconBtn("\uE74D", "Supprimer le mod", () => Delete(mod), true, bad: true),
            toggle);
        actions.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(order, Dock.Left);
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(actions, Dock.Right);
        var row = new Border { BorderThickness = new Thickness(0, index == 0 ? 0 : 1, 0, 0), Padding = new Thickness(2, 9, 2, 9), Child = new DockPanel { Children = { order, tile, actions, text } } };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return row;
    }

    private static Button IconBtn(string glyph, string tip, Action click, bool enabled, bool bad = false)
    {
        var b = new Button { Style = Res<Style>("IconButton"), Content = glyph, FontSize = 12, ToolTip = tip, Margin = new Thickness(2, 0, 2, 0), IsEnabled = enabled };
        if (bad) b.SetResourceReference(ForegroundProperty, "Bad");
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    private void History()
    {
        if (_mgr is not { } mgr || _busy) return;
        if (mgr.State.History.Count == 0) { App.Toast("Aucune configuration précédente pour ce jeu."); return; }
        var item = Dialogs.Pick("Historique des mods", "Choisis une configuration à prévisualiser. Les mods supprimés ne sont pas conservés.", mgr.State.History);
        if (item != null && mgr == _mgr) ReviewConflicts(profile: item);
    }

    private async void Profiles()
    {
        if (_mgr is not { } mgr || _busy) return;
        int choice = Dialogs.Choose("Profils de mods", "Un profil mémorise les mods actifs et leur priorité pour ce jeu. Les fichiers restent dans la bibliothèque de mods.",
            "Enregistrer", "Supprimer", "Charger");
        if (choice < 0 || mgr != _mgr) return;
        if (choice == 0)
        {
            string? name = Dialogs.EditText("Nouveau profil", "Nom de la configuration actuelle", "");
            if (!string.IsNullOrWhiteSpace(name) && mgr == _mgr)
                await RunAsync(m => { m.SaveProfile(name); return "Profil enregistré."; });
            return;
        }
        if (mgr.State.Profiles.Count == 0) { App.Toast("Aucun profil enregistré pour ce jeu."); return; }
        var profile = Dialogs.Pick("Profils de mods", mgr.Game.Name, mgr.State.Profiles);
        if (profile == null || mgr != _mgr) return;
        if (choice == 2) ReviewConflicts(profile: profile);
        else if (Dialogs.Confirm("Supprimer le profil", $"Retirer « {profile.Name} » sans supprimer les mods ?", "Supprimer", true) && mgr == _mgr)
            await RunAsync(m => { m.DeleteProfile(profile); return "Profil supprimé."; });
    }

    private async void ReviewConflicts(ModEntry? adding = null, ModProfile? profile = null)
    {
        if (_mgr is not { } mgr || _busy) return;
        _busy = true;
        try
        {
            var ordered = profile != null ? mgr.Resolve(profile) : mgr.State.Mods.Where(m => m.Enabled || m == adding).ToList();
            var conflicts = await Task.Run(() => mgr.Conflicts(ordered));
            if (mgr != _mgr || !IsVisible) return;
            if (adding != null) conflicts.RemoveAll(c => !c.Owners.Contains(adding));
            string details = conflicts.Count == 0 ? "Aucun fichier partagé." :
                Fmt.Agree(conflicts.Count, $"{conflicts.Count} fichier(s) partagé(s)") + " · le dernier mod de chaque ligne l’emporte.\n\n" +
                string.Join("\n\n", conflicts.Take(100).Select(c => c.Path + "\n" + string.Join(" → ", c.Owners.Select(m => m.Name)))) +
                (conflicts.Count > 100 ? "\n\nAperçu limité aux 100 premiers fichiers." : "");
            if (adding == null && profile == null) { Dialogs.Info("Conflits des mods actifs", details); return; }
            if (profile != null || conflicts.Count > 0)
            {
                string title = profile != null ? $"Charger « {profile.Name} »" : $"Activer « {adding!.Name} »";
                if (profile != null)
                    details = "Les autres mods seront désactivés.\n" +
                        (ordered.Count == 0 ? "Aucun mod actif" : string.Join(" → ", ordered.Select(m => m.Name))) + "\n\n" + details;
                var scroll = new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = Dim(details, 13) };
                var win = Dialogs.Shell(title, scroll, 540, out var buttons);
                buttons.Children.Add(Dialogs.MakeButton("Annuler", "GhostButton", win.Close));
                buttons.Children.Add(Dialogs.MakeButton("Appliquer", "PrimaryButton", () => win.DialogResult = true));
                if (win.ShowDialog() != true || mgr != _mgr) return;
            }
        }
        catch (Exception ex) { App.Toast(ex.Message, true); return; }
        finally { _busy = false; }
        await RunAsync(m => profile != null ? m.ApplyProfile(profile) : m.SetEnabled(adding!, true));
    }

    /// <summary>Exécute une opération de fichiers hors du fil d'interface, avec gestion d'erreur commune.</summary>
    private async Task RunAsync(Func<ModManager, string> action)
    {
        if (_mgr == null || _busy) return;
        var mgr = _mgr;
        _busy = true;
        RefreshMods();
        string? status = null;
        try
        {
            status = await Task.Run(() => action(mgr));
            if (!string.IsNullOrEmpty(status)) App.Toast(status);
        }
        catch (UnauthorizedAccessException)
        {
            App.Toast("Accès refusé au dossier du jeu. Relancez AstraHub en administrateur (jeu installé dans Program Files ?).", true);
        }
        catch (Exception ex)
        {
            Log.Error("Mods", ex);
            App.Toast(ex.Message, true);
        }
        finally
        {
            _busy = false;
            if (_mgr == mgr) RefreshMods(string.IsNullOrEmpty(status) ? null : status);
            FillGames();
        }
    }

    // ───────────── Ajout ─────────────
    private (string name, string target, bool strip)? AskImport(string defaultName, bool canStrip)
    {
        (string, string, bool)? result = null;
        var nameBox = new TextBox { Text = defaultName, Margin = new Thickness(0, 0, 0, 14) };
        var targetBox = new TextBox();
        var strip = new CheckBox { Style = Res<Style>("Switch"), IsChecked = false };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "NOM DU MOD", Style = Res<Style>("Label") });
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock { Text = "SOUS-DOSSIER CIBLE DANS LE JEU (VIDE = RACINE DU JEU)", Style = Res<Style>("Label") });
        panel.Children.Add(targetBox);
        panel.Children.Add(new TextBlock
        {
            Style = Res<Style>("Dim"), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap,
            Text = "Les fichiers du mod sont copiés dans ce dossier en conservant leur arborescence. Exemples : Mods, BepInEx\\plugins, Data. Référez-vous à la notice du mod."
        });
        if (canStrip)
        {
            var row = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
            DockPanel.SetDock(strip, Dock.Right);
            row.Children.Add(strip);
            row.Children.Add(new TextBlock { Text = "Ignorer le dossier racine unique de l'archive (ne copier que son contenu)", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
            panel.Children.Add(row);
        }
        var win = Dialogs.Shell("Ajouter un mod", panel, 500, out var buttons);
        buttons.Children.Add(Dialogs.MakeButton("Annuler", "GhostButton", win.Close));
        buttons.Children.Add(Dialogs.MakeButton("Ajouter", "PrimaryButton", () =>
        {
            if (nameBox.Text.Trim().Length == 0) return;
            result = (nameBox.Text.Trim(), targetBox.Text.Trim(), strip.IsChecked == true);
            win.Close();
        }));
        win.ShowDialog();
        return result;
    }

    private void AddZip()
    {
        if (_mgr == null) return;
        var dlg = new OpenFileDialog { Title = "Archive du mod", Filter = "Archives ZIP (*.zip)|*.zip" };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) AddZip(dlg.FileName);
    }

    private async void AddZip(string file)
    {
        if (_mgr == null) return;
        bool canStrip;
        try { canStrip = ModManager.ZipHasSingleRoot(file); }
        catch (Exception ex) { App.Toast("Archive illisible : " + ex.Message, true); return; }
        if (AskImport(Path.GetFileNameWithoutExtension(file), canStrip) is not var (name, target, strip)) return;
        await RunAsync(m => { m.AddFromZip(file, name, target, strip); return $"Mod « {name} » ajouté (désactivé pour l'instant)."; });
    }

    private void AddFolder()
    {
        if (_mgr == null) return;
        var dlg = new OpenFolderDialog { Title = "Dossier contenant les fichiers du mod" };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) AddFolder(dlg.FolderName);
    }

    private async void AddFolder(string folder)
    {
        if (_mgr == null) return;
        if (AskImport(Path.GetFileName(folder.TrimEnd('\\')), false) is not var (name, target, _)) return;
        await RunAsync(m => { m.AddFromFolder(folder, name, target); return $"Mod « {name} » ajouté (désactivé pour l'instant)."; });
    }

    // ───────────── Actions ─────────────
    private void ShowFiles(ModEntry mod)
    {
        if (_mgr == null) return;
        var files = _mgr.ListFiles(mod);
        string text = string.Join("\n", files.Take(400)) + (files.Count > 400 ? Fmt.Agree(files.Count - 400, $"\n… et {files.Count - 400} autre(s)") : "");
        Dialogs.Info($"{mod.Name} — destination des fichiers dans le jeu", text.Length > 0 ? text : "Aucun fichier.");
    }

    private async void Delete(ModEntry mod)
    {
        if (!Dialogs.Confirm("Supprimer le mod", $"Supprimer « {mod.Name} » ? S'il est actif, ses fichiers sont retirés du jeu et les fichiers d'origine remis en place.", "Supprimer", true)) return;
        await RunAsync(m => { m.Remove(mod); return $"Mod « {mod.Name} » supprimé."; });
    }

    private async void RestoreOriginal()
    {
        if (_mgr == null) return;
        if (!Dialogs.Confirm("Restaurer l'état d'origine", "Tous les mods de ce jeu seront désactivés et les fichiers d'origine remis en place. Les mods restent disponibles dans la liste.", "Restaurer")) return;
        await RunAsync(m => m.RestoreOriginal());
    }

    private void OpenGameDir()
    {
        if (_mgr != null && Directory.Exists(_mgr.Game.InstallDir))
            Admin.OpenInBackground(Admin.Explorer, $"\"{_mgr.Game.InstallDir}\"", null);
        else App.Toast("Dossier du jeu introuvable.", true);
    }
}
