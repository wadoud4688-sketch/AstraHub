using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>Ligne d'un jeu dans l'onglet Sauvegardes.</summary>
public class SaveRow : Observable
{
    public record VersionRow(SaveRow Row, SaveVersion Version)
    {
        public string Text => $"{Version.Created:dddd d MMMM à HH:mm}   ·   {Version.Files} fichier{(Version.Files > 1 ? "s" : "")}, {Fmt.Bytes(Version.Bytes)}   ·   {Version.ReasonText}";
    }

    private bool _open, _idle = true;
    public required SaveTarget Target { get; init; }
    public List<SaveSource> Sources { get; private set; } = new();
    public List<VersionRow> Versions { get; private set; } = new();
    public int Files { get; private set; }
    public long Bytes { get; private set; }

    public string Name => Target.Name;
    public string WhereText => "   " + Target.Where;
    public string CoverPath => Target.CoverPath;
    public Thickness CoverMargin => new(Target.CoverIsIcon ? 8 : 0);
    public bool Found => Files > 0;
    public bool HasVersions => Versions.Count > 0;
    public bool Open { get => _open; set => Set(ref _open, value); }
    public bool Idle { get => _idle; set => Set(ref _idle, value); }
    public bool Excluded => App.Settings.Saves.Excluded.Contains(Target.Key);
    /// <summary>Cartes mémoire communes : les restaurer touche tous les jeux de la console.</summary>
    public bool Shared => Target.Emu != null && Sources.Any(s => s.Path.EndsWith(".ps2", StringComparison.OrdinalIgnoreCase) || s.Path.EndsWith(".raw", StringComparison.OrdinalIgnoreCase));
    public string VersionsText => Versions.Count == 1 ? "1 version" : $"{Versions.Count} versions";
    public string AutoIcon => Excluded ? "\uE769" : "\uE895";
    public string AutoTip => Excluded ? "Sauvegarde automatique en pause pour ce jeu (cliquer pour la reprendre)" : "Sauvegardé après chaque partie (cliquer pour exclure ce jeu)";
    public string ChooseTip => App.Settings.Saves.Custom.ContainsKey(Target.Key) ? "Dossier choisi par vous (cliquer pour l'oublier)" : "Choisir soi-même le dossier des sauvegardes de ce jeu";
    public string StateText => !Found ? "Aucune sauvegarde trouvée. Lancez le jeu une fois, ou choisissez son dossier."
        : Versions.Count == 0 ? $"Pas encore à l'abri · {Files} fichier{(Files > 1 ? "s" : "")}, {Fmt.Bytes(Bytes)}"
        : $"À l'abri {SaveBackup.Ago(Versions[0].Version.Created)} · {Files} fichier{(Files > 1 ? "s" : "")}, {Fmt.Bytes(Bytes)}" + (Excluded ? " · automatique en pause" : "");
    public Brush StateBrush => (Brush)Application.Current.FindResource(!Found ? "TextDim" : Versions.Count == 0 ? "Warn" : "Good");
    public string PlaceText => Sources.Count == 0 ? "" : string.Join("  ·  ", Sources.Take(2).Select(s => s.Path)) + (Sources.Count > 2 ? $"  ·  et {Sources.Count - 2} de plus" : "") + (Shared ? "  ·  carte mémoire commune à plusieurs jeux" : "");
    public string? PlaceTip => Sources.Count == 0 ? null : string.Join("\n", Sources.Take(12).Select(s => $"{s.Path}  ({s.Origin})"));

    /// <summary>Lecture du disque : hors du fil d'interface.</summary>
    public void Read()
    {
        var sources = SaveFinder.Find(Target);
        var files = SaveBackup.FilesOf(sources);
        // Emplacement vide (dossier créé mais sans partie) : pas une sauvegarde.
        Sources = sources;
        Files = files.Count;
        Bytes = files.Sum(f => f.Length);
        Versions = SaveBackup.Versions(Target).Select(v => new VersionRow(this, v)).ToList();
    }

    public void Notify()
    {
        foreach (string p in new[] { nameof(Found), nameof(HasVersions), nameof(VersionsText), nameof(StateText), nameof(StateBrush), nameof(PlaceText), nameof(PlaceTip), nameof(Versions), nameof(AutoIcon), nameof(AutoTip), nameof(ChooseTip) }) Raise(p);
    }
}

/// <summary>
/// Sauvegardes de jeux : un bandeau avec ce qui est à l'abri (versions, taille, dernière archive, mosaïque des jeux),
/// les réglages sur deux colonnes, puis chaque jeu en carte avec son état, ses boutons et la frise de ses versions.
/// </summary>
public sealed class SavesView : UserControl
{
    private static readonly CoverConverter Covers = new();

    private readonly MediaHero _hero = new("Sauvegardes de jeux");
    private readonly TextBlock _allText;
    private readonly Button _all;
    private readonly UniformGrid _mosaic = new() { Columns = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-6) };
    private long _bytes;
    private readonly CheckBox _auto = new(), _list = new();
    private readonly ComboBox _keep = new() { Width = 76 };
    private readonly TextBlock _folder = new() { FontSize = 12.8, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _search = new() { Padding = new Thickness(30, 7, 8, 7), FontSize = 12.5 };
    private readonly RadioButton _found, _missing;
    private readonly StackPanel _listPanel = new();
    private readonly TextBlock _emptyText = Dim("", 12);

    private List<SaveRow> _rows = new();
    private readonly HashSet<string> _busy = new();
    private bool _loading, _scanning;

    public SavesView()
    {
        // ── Bandeau ──
        _hero.Title.Text = "Sauvegardes";
        _hero.Desc.Text = "Après chaque partie, une archive datée est ajoutée si quelque chose a changé. Avant une restauration, l'état actuel est gardé lui aussi.";
        _all = Button("\uE74E", "Tout sauvegarder", "PrimaryButton", SaveAll, out _allText);
        _all.Padding = new Thickness(14, 8, 16, 8);
        _all.Margin = new Thickness(0, 0, 8, 0);
        _hero.Buttons.Children.Add(_all);
        _hero.Buttons.Children.Add(MediaHero.SmallButton("\uE838", "Ouvrir le dossier", OpenFolder, out _));
        _hero.Right.Child = new Grid { ClipToBounds = true, Children = { _mosaic } };
        _hero.ShowRight(false);

        // ── Réglages ──
        _loading = true;
        _auto.IsChecked = App.Settings.Saves.Auto;
        _list.IsChecked = App.Settings.Saves.UseList;
        foreach (int k in new[] { 3, 5, 10, 20, 50 }) _keep.Items.Add(k);
        _keep.SelectedItem = _keep.Items.Contains(App.Settings.Saves.Keep) ? App.Settings.Saves.Keep : 10;
        _loading = false;
        _auto.Click += (_, _) => { App.Settings.Saves.Auto = _auto.IsChecked == true; App.SaveSettings(); };
        _list.Click += async (_, _) => { App.Settings.Saves.UseList = _list.IsChecked == true; App.SaveSettings(); await ScanAsync(); };
        _keep.SelectionChanged += (_, _) => { if (!_loading && _keep.SelectedItem is int k) { App.Settings.Saves.Keep = k; App.SaveSettings(); } };
        var change = new Button { Style = Res<Style>("GhostButton"), Content = "Changer…", Padding = new Thickness(12, 5, 12, 5), FontSize = 12 };
        change.Click += async (_, _) => await ChangeFolder();
        ShowFolder();
        var folderText = new TextBlock { FontSize = 12.8, VerticalAlignment = VerticalAlignment.Center, Text = "Gardées dans ", Margin = new Thickness(0, 0, 4, 0) };
        var folderLine = new DockPanel { Children = { folderText, _folder } };
        DockPanel.SetDock(folderText, Dock.Left);
        Dimmed(_folder);
        var settings = Options(new List<UIElement>
        {
            Setting("\uE81C", "Après chaque partie", "À la fermeture du jeu, une archive datée est ajoutée si quelque chose a changé.", null, Switch(_auto, "Après chaque partie")),
            Setting("\uE8FD", "Versions gardées par jeu", "Les plus anciennes sont effacées au-delà de ce nombre.", null, _keep),
            Setting("\uE838", null, "Un autre disque protège aussi d'une panne.", folderLine, change),
            Setting("\uE753", "Liste publique des emplacements",
                "Emplacements des jeux PC : liste publique Ludusavi, d'après PCGamingWiki (licence CC BY-NC-SA), téléchargée au plus toutes les deux semaines. Rien sur vous ni sur vos jeux n'est envoyé.", null, Switch(_list, "Liste publique des emplacements")),
        }, 2);
        var settingsCard = new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 14, 0, 14), Child = settings };

        // ── Recherche et filtre ──
        var searchIcon = Glyph("\uE721", 12.5);
        searchIcon.Margin = new Thickness(11, 0, 0, 0);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.IsHitTestVisible = false;
        Dimmed(searchIcon);
        _search.TextChanged += (_, _) => Show();
        System.Windows.Automation.AutomationProperties.SetName(_search, "Rechercher un jeu");
        _found = FilterChip("Trouvées", true);
        _missing = FilterChip("Non trouvées", false);
        var chips = Row(_found, _missing);
        chips.Margin = new Thickness(10, 0, 0, 0);
        var listLabel = Label("Vos jeux").Tweak(l => { Dimmed(l); l.Margin = new Thickness(0, 0, 12, 0); });
        DockPanel.SetDock(listLabel, Dock.Left);
        DockPanel.SetDock(chips, Dock.Right);
        var searchHint = Dim("Rechercher un jeu", 12.5);
        searchHint.Margin = new Thickness(31, 0, 0, 0);
        searchHint.VerticalAlignment = VerticalAlignment.Center;
        searchHint.IsHitTestVisible = false;
        _search.TextChanged += (_, _) => searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var filterRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10), Children = { listLabel, chips, new Grid { Children = { _search, searchIcon, searchHint } } } };
        _emptyText.Margin = new Thickness(2, 4, 0, 12);
        _emptyText.Visibility = Visibility.Collapsed;

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _hero, settingsCard, filterRow, _emptyText, _listPanel } };
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        this.Bind<Action<string>>(h => SaveBackup.Changed += h, h => SaveBackup.Changed -= h, key => Dispatcher.BeginInvoke(async () => await RefreshRow(key)));
        IsVisibleChanged += async (_, _) => { if (IsVisible) await ScanAsync(); };
    }

    private static void Dimmed(TextBlock t) => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");

    private static CheckBox Switch(CheckBox c, string name)
    {
        c.Style = Res<Style>("Switch");
        c.VerticalAlignment = VerticalAlignment.Center;
        c.LayoutTransform = new ScaleTransform(0.85, 0.85);
        System.Windows.Automation.AutomationProperties.SetName(c, name);
        return c;
    }

    /// <summary>Ligne de réglage : icône, titre (ou contenu), explication au survol, commande à droite.</summary>
    private static Border Setting(string glyph, string? title, string tip, UIElement? content, FrameworkElement right)
    {
        var g = Glyph(glyph, 13.5);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var icon = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Child = g, Margin = new Thickness(0, 0, 10, 0) };
        icon.SetResourceReference(Border.BackgroundProperty, "AccentWash");
        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        var dock = new DockPanel { Children = { icon, right, content ?? new TextBlock { Text = title, FontSize = 12.8, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } };
        var row = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), Child = dock, Background = Brushes.Transparent, ToolTip = tip };
        row.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return row;
    }

    private RadioButton FilterChip(string text, bool on)
    {
        var chip = new RadioButton { Style = Res<Style>("Chip"), GroupName = "SaveFilter", Content = text, IsChecked = on, Margin = new Thickness(6, 0, 0, 0), FontSize = 12, Padding = new Thickness(12, 4, 12, 5) };
        chip.Click += (_, _) => Show();
        return chip;
    }

    private void ShowFolder()
    {
        _folder.Text = ShortPath(SaveBackup.Folder);
        _folder.ToolTip = SaveBackup.Folder;
    }

    /// <summary>« Documents\AstraHub\Sauvegardes » plutôt que le chemin complet quand il est sous le profil.</summary>
    private static string ShortPath(string path)
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return path.StartsWith(docs, StringComparison.OrdinalIgnoreCase) ? "Documents" + path[docs.Length..] : path;
    }

    // ───────────── Recherche ─────────────
    /// <summary>Jeux de la bibliothèque (non masqués) et jeux d'émulateurs, avec l'emplacement de leurs sauvegardes.</summary>
    private async Task ScanAsync()
    {
        if (_scanning) return;
        _scanning = true;
        if (_rows.Count == 0) { _hero.Title.Text = "Recherche des sauvegardes…"; _hero.SetMeta(Array.Empty<(string, string?, string?)>()); }
        try
        {
            var games = App.Library.Games.Where(g => !g.Hidden).ToList();
            await SaveFinder.PrepareAsync(App.Library.Games.ToList(), App.Settings.Saves.UseList);
            var emu = EmuLibrary.Last;
            if (emu.Count == 0 && App.Settings.Emulators.Count > 0) emu = await EmuLibrary.ScanAsync(App.Settings.Emulators.ToList());
            var emulatorDirs = App.Settings.Emulators.Select(e => e.ExePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var open = _rows.Where(r => r.Open).Select(r => r.Target.Key).ToHashSet();
            var rows = games.Where(g => !emulatorDirs.Contains(g.ExePath)).Select(SaveTarget.Of).Concat(emu.Select(SaveTarget.Of))
                .Select(t => new SaveRow { Target = t, Open = open.Contains(t.Key) }).ToList();
            await Task.Run(() => Parallel.ForEach(rows, new ParallelOptions { MaxDegreeOfParallelism = 4 }, r =>
            {
                try
                {
                    r.Read();
                    // Pochette décodée ici et gardée en mémoire : l'affichage n'a plus qu'à la reprendre.
                    if (r.Found || r.HasVersions) CoverArt.Thumbnail(r.CoverPath, 360);
                }
                catch (Exception e) { Log.Error("Sauvegardes de " + r.Name, e); }
            }));
            _bytes = await Task.Run(() => SaveBackup.Totals().Bytes);
            _rows = rows.OrderByDescending(r => r.HasVersions ? r.Versions[0].Version.Created : DateTime.MinValue)
                .ThenByDescending(r => App.Play.LastPlayed(r.Target.Key) ?? DateTime.MinValue).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Show();
        }
        catch (Exception e) { Log.Error("Onglet Sauvegardes", e); _hero.Title.Text = "Recherche impossible"; _hero.Desc.Text = e.Message; }
        finally { _scanning = false; }
    }

    private async Task RefreshRow(string key)
    {
        if (_rows.FirstOrDefault(r => r.Target.Key == key) is not { } row) return;
        await Task.Run(row.Read);
        _bytes = await Task.Run(() => SaveBackup.Totals().Bytes);
        Show();
    }

    // ───────────── Affichage ─────────────
    private int _filling;

    private void Show()
    {
        ShowHero();
        string q = _search.Text.Trim();
        bool found = _found.IsChecked == true;
        // Un jeu dont les sauvegardes ont disparu mais dont une archive existe reste visible : c'est là qu'on en a besoin.
        // Une recherche porte sur tous les jeux, trouvés ou non : chaque carte dit déjà où en sont ses sauvegardes.
        var rows = _rows.Where(r => q.Length > 0 ? r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) : (r.Found || r.HasVersions) == found).ToList();
        // Première ouverture : les cartes arrivent par petits groupes, entre deux images. Ensuite d'un seul coup : la liste ne doit
        // pas raccourcir un instant, le défilement y perdrait sa place.
        bool first = _listPanel.Children.Count == 0;
        int turn = ++_filling;
        _listPanel.Children.Clear();
        void Fill(int from, int count)
        {
            if (turn != _filling) return;
            int to = Math.Min(rows.Count, from + count);
            for (int i = from; i < to; i++) _listPanel.Children.Add(Card(rows[i]));
            if (to < rows.Count) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Fill(to, count));
        }
        if (first) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => Fill(0, 3)); else Fill(0, rows.Count);
        _emptyText.Text = q.Length > 0 ? "Aucun jeu ne correspond." : found ? "Aucune sauvegarde trouvée pour l'instant." : "Toutes les sauvegardes connues ont été trouvées.";
        _emptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowHero()
    {
        var safe = _rows.Where(r => r.HasVersions).ToList();
        int known = _rows.Count(r => r.Found), versions = safe.Sum(r => r.Versions.Count);
        long bytes = _bytes;
        _hero.Title.Text = safe.Count == 0 ? (known == 0 ? "Aucune sauvegarde trouvée" : "Rien à l'abri pour l'instant")
            : safe.Count == 1 ? "1 jeu à l'abri" : $"{safe.Count} jeux à l'abri";
        var meta = new List<(string, string?, string?)>();
        if (versions > 0) meta.Add(("Versions", versions.ToString(), "Archives datées, toutes les versions de tous les jeux"));
        if (bytes > 0) meta.Add(("Archives", Fmt.Bytes(bytes), "Taille de toutes les archives gardées"));
        if (safe.Count > 0)
        {
            var last = safe.Max(r => r.Versions[0].Version.Created);
            meta.Add(("Dernière", When(last), null));
        }
        if (known > safe.Count) meta.Add(("Pas encore à l'abri", (known - safe.Count).ToString(), "Jeux dont les sauvegardes sont trouvées mais pas encore archivées"));
        _hero.SetMeta(meta);
        _all.IsEnabled = known > 0 && !_busy.Contains("*");

        // Mosaïque : les pochettes des jeux à l'abri, les plus récents d'abord.
        _mosaic.Children.Clear();
        var tiles = safe.Take(6).ToList();
        _mosaic.Columns = Math.Min(3, Math.Max(1, tiles.Count));
        foreach (var t in tiles) _mosaic.Children.Add(Tile(t));
        _hero.ShowRight(tiles.Count > 0);
    }

    private static string When(DateTime d) => d.ToString(d.Year == DateTime.Today.Year ? "ddd d MMM 'à' HH:mm" : "d MMM yyyy 'à' HH:mm");

    private static FrameworkElement Cover(SaveRow r, double radius)
    {
        var grid = new Grid();
        var back = new Border { CornerRadius = new CornerRadius(radius) };
        back.SetResourceReference(Border.BackgroundProperty, "Raise2");
        grid.Children.Add(back);
        if (Covers.Convert(r.CoverPath, typeof(ImageSource), null!, CultureInfo.CurrentCulture) is ImageSource src)
        {
            var img = new Image { Source = src, Stretch = r.Target.CoverIsIcon ? Stretch.Uniform : Stretch.UniformToFill, Margin = new Thickness(r.Target.CoverIsIcon ? 6 : 0) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            grid.Children.Add(img);
        }
        else
        {
            var initials = string.Concat(r.Name.Split(new[] { ' ', ':', '-' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).Take(2).Select(w => char.ToUpperInvariant(w[0])));
            var t = new TextBlock { Text = initials, FontSize = 15, FontWeight = FontWeights.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Dimmed(t);
            grid.Children.Add(t);
        }
        grid.SizeChanged += (_, _) => grid.Clip = new RectangleGeometry(new Rect(grid.RenderSize), radius, radius);
        return grid;
    }

    private static FrameworkElement Tile(SaveRow r)
    {
        var cover = Cover(r, 9);
        var check = Glyph("\uE73E", 9);
        check.Foreground = Brushes.White;
        check.HorizontalAlignment = HorizontalAlignment.Center;
        var badge = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Child = check, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6) };
        badge.SetResourceReference(Border.BackgroundProperty, "Good");
        var tile = new Grid { Width = 132, Height = 96, Margin = new Thickness(5), Children = { cover, badge },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Opacity = 0.3 } };
        System.Windows.Automation.AutomationProperties.SetName(tile, $"{r.Name} · à l'abri {SaveBackup.Ago(r.Versions[0].Version.Created)}");
        return tile;
    }

    private Border Card(SaveRow r)
    {
        var cover = Cover(r, 7);
        cover.Width = 40; cover.Height = 54;
        cover.Margin = new Thickness(0, 0, 14, 0);

        var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        name.Inlines.Add(new Run(r.Name) { FontWeight = FontWeights.SemiBold, FontSize = 14 });
        var where = new Run("   " + r.Target.Where) { FontSize = 11.5 };
        where.SetResourceReference(TextElement.ForegroundProperty, "TextDim");
        name.Inlines.Add(where);
        name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        string key = !r.Found && !r.HasVersions ? "TextDim" : r.HasVersions ? "Good" : "Warn";
        var dot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, key);
        var state = new TextBlock { Text = r.StateText, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        state.SetResourceReference(TextBlock.ForegroundProperty, key);
        var stateLine = new DockPanel { Margin = new Thickness(0, 4, 0, 0), Children = { dot, state } };
        DockPanel.SetDock(dot, Dock.Left);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, stateLine } };
        if (r.PlaceText.Length > 0)
        {
            var place = Dim(r.PlaceText, 11);
            place.TextWrapping = TextWrapping.NoWrap;
            place.TextTrimming = TextTrimming.CharacterEllipsis;
            place.Margin = new Thickness(0, 3, 0, 0);
            place.ToolTip = r.PlaceTip;
            text.Children.Add(place);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        bool busy = _busy.Contains(r.Target.Key) || _busy.Contains("*");
        if (r.Found)
        {
            var save = Button("\uE74E", busy ? "En cours…" : "Sauvegarder", "GhostButton", () => Backup(r), out _);
            save.Padding = new Thickness(11, 6, 12, 6); save.FontSize = 12; save.Margin = new Thickness(0, 0, 6, 0); save.IsEnabled = !busy;
            buttons.Children.Add(save);
        }
        if (r.HasVersions)
        {
            var versions = Button(r.Open ? "\uE70E" : "\uE70D", r.VersionsText, "GhostButton", () => { r.Open = !r.Open; Show(); }, out var vl);
            versions.Padding = new Thickness(11, 6, 12, 6); versions.FontSize = 12; versions.Margin = new Thickness(0, 0, 6, 0);
            if (r.Open) { versions.SetResourceReference(BorderBrushProperty, "Accent"); vl.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); }
            buttons.Children.Add(versions);
        }
        buttons.Children.Add(IconBtn("\uE8B7", r.ChooseTip, async () => await Choose(r)));
        if (r.Found) buttons.Children.Add(IconBtn(r.Excluded ? "\uE768" : "\uE769", r.AutoTip, () => Exclude(r), r.Excluded ? "Warn" : null));

        DockPanel.SetDock(cover, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        var top = new DockPanel { Margin = new Thickness(14, 12, 14, 12), Children = { cover, buttons, text } };
        var stack = new StackPanel { Children = { top } };
        if (r.Open && r.HasVersions) stack.Children.Add(Timeline(r));
        var card = new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(0), Margin = new Thickness(0, 0, 0, 8), Child = stack };
        return card;
    }

    /// <summary>Frise des versions : la plus récente en haut, « Remettre en place » sur chacune.</summary>
    private Border Timeline(SaveRow r)
    {
        var list = new StackPanel { Margin = new Thickness(68, 6, 14, 10) };
        for (int i = 0; i < r.Versions.Count; i++)
        {
            var v = r.Versions[i];
            var line = new Border { Width = 2, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, i == 0 ? 18 : 0, 0, i == r.Versions.Count - 1 ? 18 : 0) };
            line.SetResourceReference(Border.BackgroundProperty, "Raise3");
            var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, StrokeThickness = 2, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, i == 0 ? "Accent" : "Raise3");
            dot.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Card");
            var rail = new Grid { Width = 14, Margin = new Thickness(-26, 0, 12, 0), Children = { line, dot } };

            var when = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            when.Inlines.Add(new Run(When(v.Version.Created)));
            var detail = new Run($"   {v.Version.Files} fichier{(v.Version.Files > 1 ? "s" : "")}, {Fmt.Bytes(v.Version.Bytes)} · {v.Version.ReasonText}") { FontSize = 11.5 };
            detail.SetResourceReference(TextElement.ForegroundProperty, "TextDim");
            when.Inlines.Add(detail);
            when.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var restore = Button("\uE81C", "Remettre en place", "GhostButton", () => Restore(v), out _);
            restore.Padding = new Thickness(10, 5, 12, 5); restore.FontSize = 12;
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (i == 0)
            {
                var tagText = new TextBlock { Text = "la plus récente", FontSize = 10, FontWeight = FontWeights.Bold };
                Dimmed(tagText);
                var tag = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Child = tagText };
                tag.SetResourceReference(Border.BackgroundProperty, "Raise2");
                right.Children.Add(tag);
            }
            right.Children.Add(restore);
            DockPanel.SetDock(rail, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            list.Children.Add(new DockPanel { Height = 38, Children = { rail, right, when } });
        }
        var box = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = list };
        box.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return box;
    }

    private static Button IconBtn(string glyph, string tip, Action click, string? color = null)
    {
        var b = new Button { Style = Res<Style>("IconButton"), Content = glyph, FontSize = 13, ToolTip = tip, Margin = new Thickness(2, 0, 0, 0) };
        if (color != null) b.SetResourceReference(ForegroundProperty, color);
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    // ───────────── Actions ─────────────
    private async void Backup(SaveRow row)
    {
        _busy.Add(row.Target.Key);
        Show();
        try
        {
            var result = await Task.Run(() => SaveBackup.Backup(row.Target, "manuel"));
            App.Toast(result.Message, result.Outcome == SaveOutcome.Failed);
        }
        finally { _busy.Remove(row.Target.Key); await RefreshRow(row.Target.Key); }
    }

    private async void SaveAll()
    {
        _busy.Add("*");
        Show();
        int saved = 0, same = 0;
        var failed = new List<string>();
        try
        {
            foreach (var row in _rows.Where(r => r.Found && !r.Excluded).ToList())
            {
                _allText.Text = row.Name.Length > 24 ? row.Name[..24] + "…" : row.Name;
                var r = await Task.Run(() => SaveBackup.Backup(row.Target, "manuel"));
                if (r.Outcome == SaveOutcome.Saved) saved++; else if (r.Outcome == SaveOutcome.Unchanged) same++; else if (r.Outcome == SaveOutcome.Failed) failed.Add(r.Message);
            }
        }
        finally
        {
            _allText.Text = "Tout sauvegarder";
            _busy.Remove("*");
            Show();
        }
        App.Toast($"{saved} jeu{(saved > 1 ? "x" : "")} mis à l'abri, {same} déjà à jour." + (failed.Count > 0 ? Fmt.Agree(failed.Count, $" {failed.Count} échec(s)") + $" : {failed[0]}" : ""), failed.Count > 0);
    }

    private async void Restore(SaveRow.VersionRow v)
    {
        if (!Dialogs.Confirm("Remettre cette sauvegarde en place ?", RestoreWarning(v.Row.Target, v.Version, v.Row.Shared), "Remettre en place")) return;
        var result = await Task.Run(() => SaveBackup.Restore(v.Row.Target, v.Version));
        App.Toast(result.Message, result.Outcome == SaveOutcome.Failed);
    }

    public static string RestoreWarning(SaveTarget t, SaveVersion v, bool shared) =>
        $"{t.Name} reprendra ses sauvegardes du {v.Created:dddd d MMMM à HH:mm}. L'état actuel est d'abord gardé comme une version de plus : vous pourrez revenir en arrière."
        + (shared ? "\n\nAttention : c'est une carte mémoire commune. Les autres jeux qui l'utilisent reviendront aussi à cette date." : "")
        + (t.Game?.Source == GameSource.Steam ? "\n\nSi Steam Cloud signale un conflit au lancement, choisissez les fichiers locaux." : "");

    private async Task Choose(SaveRow row)
    {
        var custom = App.Settings.Saves.Custom;
        if (custom.ContainsKey(row.Target.Key))
        {
            if (!Dialogs.Confirm("Oublier le dossier choisi ?", $"AstraHub reviendra à la recherche automatique pour {row.Name}. Les archives déjà faites sont gardées.", "Oublier")) return;
            custom.Remove(row.Target.Key);
        }
        else
        {
            var dlg = new OpenFolderDialog { Title = $"Dossier des sauvegardes de {row.Name}" };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            if (SaveFinder.TooBroad(dlg.FolderName, row.Target)) { App.Toast("Ce dossier est trop large (dossier partagé ou dossier du jeu) : choisissez celui des sauvegardes.", true); return; }
            custom[row.Target.Key] = new() { dlg.FolderName };
        }
        App.SaveSettings();
        await RefreshRow(row.Target.Key);
    }

    private void Exclude(SaveRow row)
    {
        if (!App.Settings.Saves.Excluded.Remove(row.Target.Key)) App.Settings.Saves.Excluded.Add(row.Target.Key);
        App.SaveSettings();
        Show();
    }

    private async Task ChangeFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Où garder les sauvegardes ? (un autre disque protège aussi d'une panne)", InitialDirectory = Directory.Exists(SaveBackup.Folder) ? SaveBackup.Folder : "" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        App.Settings.Saves.Folder = Path.GetPathRoot(dlg.FolderName) == dlg.FolderName ? Path.Combine(dlg.FolderName, "AstraHub Sauvegardes") : dlg.FolderName;
        App.SaveSettings();
        ShowFolder();
        App.Toast("Les prochaines sauvegardes iront là. Les archives déjà faites restent dans l'ancien dossier.");
        await ScanAsync();
    }

    private void OpenFolder()
    {
        try { Directory.CreateDirectory(SaveBackup.Folder); Admin.OpenInBackground(Admin.Explorer, $"\"{SaveBackup.Folder}\"", null); }
        catch (Exception ex) { App.Toast("Dossier inaccessible : " + ex.Message, true); }
    }
}
