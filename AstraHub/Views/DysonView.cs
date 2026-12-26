using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;
using Path = System.Windows.Shapes.Path;

namespace AstraHub.Views;

/// <summary>Ligne de la liste des fichiers oubliés.</summary>
public class OldRow : Observable
{
    private bool _checked;
    public required OldFile File { get; init; }
    public bool Checked { get => _checked; set => Set(ref _checked, value); }
    public string Path => File.Path;
    public string Name => File.Name;
    public string Folder => File.Folder;
    public string SizeText => Fmt.Bytes(File.Size);
    public string DateText => "utilisé le " + File.LastUse.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}

/// <summary>
/// Dyson : un bandeau avec l'aspirateur, qui avale pour de vrai les catégories pendant le nettoyage (une étiquette
/// par catégorie trouvée), puis les catégories en lignes colorées, le nettoyage profond, les disques et les fichiers
/// oubliés depuis longtemps.
/// </summary>
public sealed class DysonView : UserControl
{
    private sealed class Row
    {
        public required CleanCategory Category { get; init; }
        public required CheckBox Toggle { get; init; }
        public required TextBlock Size { get; init; }
        public required TextBlock Note { get; init; }
        public required FrameworkElement Root { get; init; }
        public long Bytes;
        public bool Scanned;
    }

    /// <summary>Icône et couleur de chaque catégorie (bandeau, lignes, barre du total).</summary>
    internal static (string Glyph, Color Color) Look(string id) => id switch
    {
        "temp" => ("\uE8A5", Hex("#60A5FA")),
        "browsers" => ("\uE774", Hex("#A78BFA")),
        "apps" => ("\uE71D", Hex("#F472B6")),
        "reports" => ("\uEBE8", Hex("#FB923C")),
        "thumbs" => ("\uEB9F", Hex("#34D399")),
        "update" => ("\uE895", Hex("#22D3EE")),
        "recycle" => ("\uE74D", Hex("#94A3B8")),
        "drivers" => ("\uE950", Hex("#FBBF24")),
        "astra" => ("\uE896", Hex("#818CF8")),
        "logs" => ("\uE9F9", Hex("#A3E635")),
        "shaders" => ("\uE7F4", Hex("#E879F9")),
        "dev" => ("\uE943", Hex("#2DD4BF")),
        "winsxs" => ("\uE770", Hex("#F87171")),
        _ => ("\uE8A5", Hex("#94A3B8")),
    };

    private static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h);

    private readonly MediaHero _hero = new("Dyson");
    private readonly TextBlock _kicker;
    private readonly VacuumStage _stage = new();
    private readonly ProgressBar _progress = new() { Margin = new Thickness(0, -4, 0, 10), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed };
    private readonly Button _main, _rescan;
    private readonly TextBlock _mainText = new() { Text = "Analyser", VerticalAlignment = VerticalAlignment.Center };

    private readonly CheckBox _deep = new();
    private readonly TextBlock _total = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _stack = new() { Height = 8, Margin = new Thickness(0, 6, 0, 8), Visibility = Visibility.Collapsed };
    private readonly StackPanel _categories = new();
    private readonly StackPanel _drives = new();

    private readonly Border _oldCard;
    private readonly ComboBox _months = new() { Width = 112, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _size = new() { Width = 116, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _oldScan;
    private readonly StackPanel _oldList = new();
    private readonly ScrollViewer _oldScroll;
    private readonly DockPanel _oldActions;
    private readonly TextBlock _oldTotal = Dim("", 11.5);
    private readonly Button _oldTrash;

    private readonly Border _reportCard;
    private readonly StackPanel _report = new();
    private readonly Grid _body;

    private readonly List<Row> _rows = new();
    private List<OldRow> _old = new();
    private CancellationTokenSource? _work;
    private bool _analyzed;

    private static DysonOptions Opt => App.Settings.Dyson;

    public DysonView()
    {
        // ── Bandeau ──
        _kicker = (TextBlock)_hero.KickerRow.Children[0];
        _hero.Title.Text = "Prêt à aspirer";
        _hero.Desc.Text = "Lancez l'analyse pour voir ce qui peut être libéré. Rien n'est supprimé avant votre confirmation.";
        _progress.Style = Res<Style>("MiniBar");
        var left = (Panel)_hero.Desc.Parent;
        left.Children.Insert(left.Children.IndexOf(_hero.Desc) + 1, _progress);
        _main = new Button { Style = Res<Style>("PrimaryButton"), Padding = new Thickness(14, 8, 16, 8), Margin = new Thickness(0, 0, 8, 0), Content = Row(VacuumGlyph(15).Tweak(v => v.Margin = new Thickness(0, 0, 8, 0)), _mainText) };
        _main.Click += async (_, _) => await MainAsync();
        _rescan = MediaHero.SmallButton("\uE72C", "Refaire l'analyse", async () => { if (_work == null) await AnalyzeAsync(); }, out _);
        _rescan.Visibility = Visibility.Collapsed;
        _hero.Buttons.Children.Add(_main);
        _hero.Buttons.Children.Add(_rescan);
        _hero.Right.Child = _stage;

        // ── Catégories ──
        _total.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
        foreach (var c in DiskCleaner.Categories) AddRow(c);
        var catHead = Header("Ce qui sera aspiré", null);
        DockPanel.SetDock(_total, Dock.Right);
        catHead.Children.Insert(0, _total);
        var catBody = new StackPanel { Children = { Dim("Jeux, ROM, sauvegardes, documents, photos, mots de passe et cookies ne sont jamais touchés.", 11.5), _stack, _categories } };
        var catCard = Card(catHead, catBody, new Thickness(0, 0, 6, 0));

        // ── Nettoyage profond ──
        _deep.IsChecked = Opt.Deep;
        _deep.Click += (_, _) =>
        {
            if (_work != null) { _deep.IsChecked = Opt.Deep; return; }
            Opt.Deep = _deep.IsChecked == true;
            App.SaveSettings();
            RefreshMode();
        };
        var deepCard = new Border
        {
            Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(6, 0, 0, 12),
            Child = new StackPanel { Children =
            {
                Line("\uE81E", "Nettoyage profond", Switch(_deep, "Nettoyage profond")),
                Dim("Ajoute les installateurs de pilotes, anciennes versions, journaux, caches de shaders et de développement, anciens composants de Windows, et la recherche de vos fichiers non utilisés depuis longtemps.", 11.5)
                    .Tweak(t => t.Margin = new Thickness(38, 2, 0, 0)),
            } },
        };

        // ── Disques ──
        var drivesCard = Card(Header("Disques", null), _drives, new Thickness(6, 0, 0, 12));

        // ── Fichiers oubliés ──
        foreach (int m in new[] { 3, 6, 12, 24 }) _months.Items.Add(new ComboBoxItem { Content = m < 12 ? $"{m} mois" : m == 12 ? "1 an" : "2 ans", Tag = m });
        foreach (int s in new[] { 10, 50, 100, 500, 1024 }) _size.Items.Add(new ComboBoxItem { Content = s < 1024 ? $"{s} Mo et +" : "1 Go et +", Tag = s });
        _months.SelectedItem = _months.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == Opt.Months) ?? _months.Items[1];
        _size.SelectedItem = _size.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == Opt.MinMb) ?? _size.Items[1];
        _oldScan = MediaHero.SmallButton("\uE721", "Chercher", async () => await OldScanAsync(), out _);
        _oldScan.Margin = new Thickness(0);
        var hint = Dim("Cherche dans Téléchargements, Bureau et Vidéos. Rien n'est coché d'avance et les fichiers choisis vont dans la Corbeille : vous pouvez les en ressortir. "
            + "Jamais proposés : jeux, ROM, sauvegardes, clés, dossiers de programmes et de projets, OneDrive, Documents et Images."
            + (DiskCleaner.AccessTracked() ? "" : "\n⚠ Windows n'enregistre pas la date d'ouverture des fichiers sur ce PC : seules les dates de création, de modification et les documents récents sont connus. Vérifiez chaque fichier."), 11);
        hint.Margin = new Thickness(0, 8, 0, 4);
        _oldScroll = new ScrollViewer { Content = _oldList, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        _oldTrash = MediaHero.SmallButton("\uE74D", "Mettre à la Corbeille", async () => await OldTrashAsync(), out _);
        _oldTrash.Margin = new Thickness(0);
        _oldTrash.SetResourceReference(ForegroundProperty, "Bad");
        _oldTrash.IsEnabled = false;
        var all = Link("Tout cocher", () => { foreach (var o in _old) o.Checked = true; ShowOld(); });
        var none = Link("Tout décocher", () => { foreach (var o in _old) o.Checked = false; ShowOld(); });
        DockPanel.SetDock(_oldTrash, Dock.Right);
        _oldActions = new DockPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed, Children = { _oldTrash, new StackPanel { Children = { _oldTotal, Row(all, none) } } } };
        var oldBody = new StackPanel { Children = { new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0), Children = { _months, _size, _oldScan } }, hint, _oldScroll, _oldActions } };
        _oldCard = Card(Header("Vieux fichiers oubliés", null), oldBody, new Thickness(6, 0, 0, 0));

        // ── Rapport ──
        _reportCard = Card(Header("Dernier nettoyage", null), _report, new Thickness(0, 12, 0, 0));
        _reportCard.Visibility = Visibility.Collapsed;

        var side = new StackPanel { Children = { deepCard, drivesCard, _oldCard } };
        _body = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.65, GridUnitType.Star) });
        _body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 330 });
        Grid.SetColumn(side, 1);
        _body.Children.Add(catCard);
        _body.Children.Add(side);

        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _hero, _body, _reportCard } };
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshDrives(); _stage.Active = IsVisible; _stage.Working = _work != null && IsVisible; };
        RefreshDrives();
        RefreshMode();
        ShowChips();
    }

    // ───────────── Construction ─────────────
    /// <summary>L'aspirateur d'AstraHub en petit (même dessin que l'onglet), de la couleur du texte du bouton.</summary>
    private static Viewbox VacuumGlyph(double size)
    {
        var path = new Path { Data = Res<Geometry>("VacuumIcon"), StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        path.SetBinding(Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return new Viewbox { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }

    private static CheckBox Switch(CheckBox c, string name)
    {
        c.Style = Res<Style>("Switch");
        c.VerticalAlignment = VerticalAlignment.Center;
        c.LayoutTransform = new ScaleTransform(0.85, 0.85);
        System.Windows.Automation.AutomationProperties.SetName(c, name);
        return c;
    }

    private static DockPanel Line(string glyph, string title, FrameworkElement right)
    {
        var g = Glyph(glyph, 13.5);
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var icon = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Child = g, Margin = new Thickness(0, 0, 10, 0) };
        icon.SetResourceReference(Border.BackgroundProperty, "AccentWash");
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        var t = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        return new DockPanel { Children = { icon, right, t } };
    }

    private static Button Link(string text, Action click)
    {
        var b = new Button { Style = Res<Style>("GhostButton"), Content = text, FontSize = 11.5, Padding = new Thickness(9, 3, 9, 4), Margin = new Thickness(0, 4, 6, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    private void AddRow(CleanCategory c)
    {
        var (glyph, color) = Look(c.Id);
        var toggle = Switch(new CheckBox { IsChecked = Opt.Checked.TryGetValue(c.Id, out bool on) ? on : c.Default }, c.Name);
        toggle.Margin = new Thickness(12, 0, 0, 0);
        var size = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, MinWidth = 64, TextAlignment = TextAlignment.Right };
        var icon = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(color), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = Glyph(glyph, 15).Tweak(g => { g.Foreground = Brushes.White; g.HorizontalAlignment = HorizontalAlignment.Center; }) };
        var name = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        name.Inlines.Add(new System.Windows.Documents.Run(c.Name));
        if (c.Deep || c.Id == "recycle")
        {
            var tag = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(7, 0, 0, 0),
                Child = new TextBlock { Text = c.Id == "recycle" ? "DÉFINITIF" : "PROFOND", FontSize = 9.5, FontWeight = FontWeights.Bold } };
            tag.SetResourceReference(Border.BackgroundProperty, c.Id == "recycle" ? "WarnWash" : "AccentWash");
            ((TextBlock)tag.Child).SetResourceReference(TextBlock.ForegroundProperty, c.Id == "recycle" ? "Warn" : "Accent");
            name.Inlines.Add(new System.Windows.Documents.InlineUIContainer(tag) { BaselineAlignment = BaselineAlignment.Center });
        }
        var note = new TextBlock { FontSize = 11.2, TextWrapping = TextWrapping.Wrap, Text = c.Note, Visibility = c.Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed, Margin = new Thickness(0, 2, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, Dim(c.Description, 11.2), note } };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(toggle, Dock.Right);
        DockPanel.SetDock(size, Dock.Right);
        var dock = new DockPanel { Children = { icon, toggle, size, text } };
        var root = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 9, 0, 9), Child = dock };
        root.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        toggle.Click += (_, _) => { Opt.Checked[c.Id] = toggle.IsChecked == true; App.SaveSettings(); RefreshTotal(); };
        _categories.Children.Add(root);
        _rows.Add(new Row { Category = c, Toggle = toggle, Size = size, Note = note, Root = root });
    }

    private void RefreshDrives()
    {
        _drives.Children.Clear();
        string system = System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var meta = new List<(string, string?, string?)>();
        foreach (var d in System.IO.DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != System.IO.DriveType.Fixed || !d.IsReady) continue;
                double used = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize;
                string letter = d.Name.TrimEnd('\\');
                var name = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                name.Inlines.Add(new System.Windows.Documents.Run(letter) { FontWeight = FontWeights.SemiBold });
                if (d.VolumeLabel.Length > 0) name.Inlines.Add(new System.Windows.Documents.Run("  " + d.VolumeLabel));
                var free = Dim($"{Fmt.Bytes(d.AvailableFreeSpace)} libres / {Fmt.Bytes(d.TotalSize)}", 11.5);
                free.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(free, Dock.Right);
                var bar = new ProgressBar { Style = Res<Style>("MiniBar"), Value = used, Margin = new Thickness(0, 6, 0, 0) };
                _drives.Children.Add(new StackPanel { Margin = new Thickness(0, _drives.Children.Count > 0 ? 10 : 2, 0, 2), Children = { new DockPanel { Children = { free, name } }, bar } });
                if (string.Equals(d.Name, system, StringComparison.OrdinalIgnoreCase))
                    meta.Add((letter, $"{Fmt.Bytes(d.AvailableFreeSpace)} libres sur {Fmt.Bytes(d.TotalSize)}", $"{used:0} % occupé"));
            }
            catch (Exception e) { Log.Error("Dyson / disque " + d.Name, e); }
        }
        _systemMeta = meta;
        RefreshMeta();
    }

    private List<(string, string?, string?)> _systemMeta = new();

    private void RefreshMeta()
    {
        int n = _rows.Count(r => Shown(r) && r.Toggle.IsChecked == true);
        _hero.SetMeta(_systemMeta.Append(("Catégories cochées", n.ToString(CultureInfo.CurrentCulture), null)));
    }

    private bool Shown(Row r) => Opt.Deep || !r.Category.Deep;
    private IEnumerable<Row> Selected => _rows.Where(r => Shown(r) && r.Toggle.IsChecked == true && (r.Bytes > 0 || r.Category.UnknownSize));

    private void RefreshMode()
    {
        foreach (var r in _rows) r.Root.Visibility = Shown(r) ? Visibility.Visible : Visibility.Collapsed;
        // Pas de trait au-dessus de la première ligne visible.
        bool first = true;
        foreach (var r in _rows.Where(Shown)) { ((Border)r.Root).BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0); first = false; }
        _oldCard.Visibility = Opt.Deep ? Visibility.Visible : Visibility.Collapsed;
        RefreshTotal();
        ShowChips();
    }

    private void RefreshTotal()
    {
        if (_work != null) return;
        var sel = Selected.ToList();
        long total = sel.Sum(r => r.Bytes);
        _total.Text = _analyzed ? Fmt.Bytes(total) : "";
        RefreshStack(sel);
        RefreshMeta();
        _rescan.Visibility = _analyzed ? Visibility.Visible : Visibility.Collapsed;
        if (!_analyzed || _rows.Any(r => Shown(r) && !r.Scanned)) { _mainText.Text = "Analyser"; _main.IsEnabled = true; return; }
        _mainText.Text = total > 0 ? $"Aspirer {Fmt.Bytes(total)}" : "Aspirer";
        _main.IsEnabled = sel.Count > 0;
    }

    /// <summary>Barre du total : un segment coloré par catégorie cochée, à la taille de ce qu'elle libère.</summary>
    private void RefreshStack(List<Row> sel)
    {
        _stack.Children.Clear();
        _stack.ColumnDefinitions.Clear();
        var parts = sel.Where(r => r.Bytes > 0).ToList();
        _stack.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        long total = Math.Max(1, parts.Sum(r => r.Bytes));
        for (int i = 0; i < parts.Count; i++)
        {
            // Une part minuscule reste visible.
            _stack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(parts[i].Bytes, total / 60.0), GridUnitType.Star) });
            var seg = new Border { CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Look(parts[i].Category.Id).Color), Margin = new Thickness(i > 0 ? 1 : 0, 0, i < parts.Count - 1 ? 1 : 0, 0),
                ToolTip = $"{parts[i].Category.Name} : {Fmt.Bytes(parts[i].Bytes)}" };
            Grid.SetColumn(seg, i);
            _stack.Children.Add(seg);
        }
    }

    /// <summary>Étiquettes du bandeau : ce qui a été trouvé (les plus grosses), ou les catégories cochées avant l'analyse.</summary>
    private void ShowChips()
    {
        var shown = _rows.Where(r => Shown(r) && r.Toggle.IsChecked == true);
        var list = _analyzed
            ? shown.Where(r => r.Bytes > 0 || r.Category.UnknownSize).OrderByDescending(r => r.Bytes)
            : shown.AsEnumerable();
        _stage.SetChips(list.Take(8).Select(r => (r.Category.Id, Short(r.Category), _analyzed ? r.Category.UnknownSize ? "?" : Fmt.Bytes(r.Bytes) : "")));
    }

    private static string Short(CleanCategory c) => c.Id switch
    {
        "temp" => "Temporaires",
        "browsers" => "Navigateurs",
        "apps" => "Applications",
        "reports" => "Rapports d'erreur",
        "thumbs" => "Miniatures",
        "update" => "Windows Update",
        "recycle" => "Corbeille",
        "drivers" => "Installateurs",
        "astra" => "Anciennes versions",
        "logs" => "Journaux",
        "shaders" => "Shaders",
        "dev" => "Outils de dév.",
        "winsxs" => "Composants Windows",
        _ => c.Name,
    };

    // ───────────── Analyse et nettoyage ─────────────
    private async Task MainAsync()
    {
        if (_work != null) { _work.Cancel(); _main.IsEnabled = false; return; }
        if (!_analyzed || _rows.Any(r => Shown(r) && !r.Scanned)) await AnalyzeAsync(); else await CleanAsync();
    }

    /// <summary>Travail en cours : boutons, animation et annulation communs à l'analyse, au nettoyage et à la recherche.</summary>
    private async Task Run(string kicker, string title, Func<CancellationToken, Task> work)
    {
        _work = new CancellationTokenSource();
        _kicker.Text = kicker.ToUpperInvariant();
        _hero.Title.Text = title;
        _hero.Desc.Text = "";
        _mainText.Text = "Arrêter";
        _main.IsEnabled = true;
        _rescan.Visibility = Visibility.Collapsed;
        _categories.IsEnabled = _oldCard.IsEnabled = _deep.IsEnabled = false;
        _progress.Value = 0;
        _progress.Visibility = Visibility.Visible;
        _stage.Done = false;
        _stage.Working = IsVisible;
        try { await work(_work.Token); }
        catch (OperationCanceledException) { _kicker.Text = "ARRÊTÉ"; _hero.Title.Text = "Arrêté"; _hero.Desc.Text = "Ce qui était en cours a été interrompu."; }
        catch (Exception ex) { Log.Error("Dyson", ex); _kicker.Text = "ERREUR"; _hero.Title.Text = "Erreur"; _hero.Desc.Text = ex.Message; }
        finally
        {
            _work.Dispose();
            _work = null;
            _categories.IsEnabled = _oldCard.IsEnabled = _deep.IsEnabled = true;
            _progress.Visibility = Visibility.Collapsed;
            _stage.Working = false;
            RefreshDrives();
            RefreshTotal();
        }
    }

    private Task AnalyzeAsync() => Run("Analyse en cours", "Analyse en cours…", async stop =>
    {
        _analyzed = false;
        var rows = _rows.Where(Shown).ToList();
        foreach (var r in rows) r.Scanned = false;
        _stage.SetChips(Array.Empty<(string, string, string)>());
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            _hero.Desc.Text = r.Category.Name;
            _progress.Value = 100.0 * i / rows.Count;
            var (size, count, open) = r.Category.UnknownSize ? (0L, 0, new Dictionary<string, long>()) : await Task.Run(() => DiskCleaner.Scan(r.Category, stop));
            r.Bytes = size;
            r.Scanned = true;
            r.Size.Text = r.Category.UnknownSize ? "taille inconnue" : size == 0 ? open.Count > 0 ? "programme ouvert" : "rien" : Fmt.Bytes(size);
            r.Size.FontWeight = size > 0 ? FontWeights.Bold : FontWeights.Normal;
            r.Root.Opacity = size > 0 || open.Count > 0 || r.Category.UnknownSize ? 1 : 0.55;
            string note = open.Count > 0 ? $"Pour en libérer plus : fermez {string.Join(", ", open.Select(p => $"{p.Key} ({Fmt.Bytes(p.Value)})"))}, puis refaites l'analyse." : "";
            r.Note.Text = string.Join(" ", new[] { r.Category.Note, note }.Where(x => x.Length > 0));
            r.Note.Visibility = r.Note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            // L'étiquette apparaît dans le bandeau dès que la catégorie a quelque chose à aspirer.
            if (r.Toggle.IsChecked == true && size > 0)
                _stage.SetChips(rows.Take(i + 1).Where(x => x.Toggle.IsChecked == true && x.Bytes > 0).OrderByDescending(x => x.Bytes).Take(8)
                    .Select(x => (x.Category.Id, Short(x.Category), Fmt.Bytes(x.Bytes))));
        }
        _analyzed = true;
        long total = Selected.Sum(r => r.Bytes);
        _kicker.Text = "ANALYSE TERMINÉE";
        _hero.Title.Text = total > 0 ? $"{Fmt.Bytes(total)} à aspirer" : "Rien à aspirer";
        _hero.Desc.Text = total > 0 ? "Cochez ou décochez ce que vous voulez, puis lancez l'aspirateur. Rien n'est supprimé avant votre confirmation." : "Les catégories cochées sont déjà propres.";
        ShowChips();
    });

    private async Task CleanAsync()
    {
        var rows = Selected.ToList();
        if (rows.Count == 0) return;
        if (!App.Launcher.RunningPids.IsEmpty) { App.Toast("Un jeu est en cours : lancez le nettoyage après la partie.", true); return; }
        string list = string.Join("\n", rows.Select(r => "• " + r.Category.Name + (r.Category.UnknownSize ? "" : $" — {Fmt.Bytes(r.Bytes)}") + (r.Category.Note.Length > 0 ? $"\n   {r.Category.Note}" : "")));
        if (!Dialogs.Confirm("Lancer l'aspirateur", $"Ces fichiers seront supprimés définitivement (ils ne passent pas par la Corbeille) :\n\n{list}\n\nLes fichiers ouverts par un programme sont laissés.",
                $"Aspirer {Fmt.Bytes(rows.Sum(r => r.Bytes))}", danger: true)) return;

        var report = new List<string>();
        long freed = 0;
        bool stopped = false;
        await Run("Aspiration en cours", "Aspiration en cours…", async stop =>
        {
            long total = Math.Max(1, rows.Sum(r => r.Bytes)), done = 0, last = 0;
            try
            {
                foreach (var r in rows)
                {
                    _hero.Desc.Text = r.Category.Name + (r.Category.UnknownSize ? " : peut durer plusieurs minutes" : "");
                    _stage.Swallow(r.Category.Id);
                    var result = await Task.Run(() => DiskCleaner.Clean(r.Category, bytes =>
                    {
                        long now = Interlocked.Add(ref done, bytes);
                        if (Environment.TickCount64 - last < 80) return;
                        last = Environment.TickCount64;
                        Dispatcher.BeginInvoke(() => { _progress.Value = Math.Min(100, 100.0 * now / total); _hero.Title.Text = $"{Fmt.Bytes(now)} aspirés"; });
                    }, stop));
                    freed += result.Freed;
                    string line = (result.Freed > 0 || result.Files > 0 ? "✓ " : "• ") + $"{r.Category.Name} : {Fmt.Bytes(result.Freed)} libérés";
                    if (result.Files > 0) line += $" ({result.Files:N0} fichiers)";
                    if (result.Skipped > 0) line += $", {result.Skipped:N0} laissés (ouverts ou protégés)";
                    if (result.Message.Length > 0) line += " — " + result.Message;
                    report.Add(line);
                    r.Scanned = false;
                }
            }
            catch (OperationCanceledException) { stopped = true; throw; }
            finally
            {
                foreach (var r in rows) r.Scanned = false;
                Log.Info("Dyson : " + string.Join(" | ", report));
                ShowReport(report);
            }
        });
        if (!stopped) await AnalyzeAsync();   // ce qui reste vraiment
        _kicker.Text = stopped ? "NETTOYAGE ARRÊTÉ" : "NETTOYAGE TERMINÉ";
        _hero.Title.Text = $"{Fmt.Bytes(freed)} libérés";
        _hero.Desc.Text = stopped ? "Nettoyage arrêté avant la fin." : "Terminé. Jeux, ROM, sauvegardes, documents, photos, mots de passe et cookies n'ont pas été touchés. Le détail est en bas de la page.";
        _stage.Done = freed > 0;
        App.Toast($"Dyson : {Fmt.Bytes(freed)} libérés.");
    }

    private void ShowReport(List<string> report)
    {
        _report.Children.Clear();
        foreach (string line in report)
        {
            var t = new TextBlock { Text = line, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) };
            t.SetResourceReference(TextBlock.ForegroundProperty, line.StartsWith('✓') ? "Text" : "TextDim");
            _report.Children.Add(t);
        }
        _reportCard.Visibility = Visibility.Visible;
    }

    // ───────────── Fichiers oubliés ─────────────
    private async Task OldScanAsync()
    {
        if (_work != null) return;
        Opt.Months = (int)((ComboBoxItem)_months.SelectedItem).Tag;
        Opt.MinMb = (int)((ComboBoxItem)_size.SelectedItem).Tag;
        App.SaveSettings();
        var untouchable = DiskCleaner.Untouchable();
        int months = Opt.Months;
        long min = Opt.MinMb * 1048576L;
        await Run("Fichiers oubliés", "Recherche des fichiers oubliés…", async stop =>
        {
            _progress.Value = 100;
            var found = await Task.Run(() => DiskCleaner.FindOld(DiskCleaner.UserFolders(), months, min, untouchable, stop));
            _old = found.Select(f => new OldRow { File = f }).ToList();
            _hero.Title.Text = found.Count == 0 ? "Aucun fichier oublié" : Fmt.Agree(found.Count, $"{found.Count:N0} fichier(s) oublié(s)");
            _hero.Desc.Text = found.Count == 0 ? "Aucun fichier de cette taille n'est resté inutilisé aussi longtemps." : $"{Fmt.Bytes(found.Sum(f => f.Size))} au total. Choisissez ceux à mettre à la Corbeille.";
        });
        ShowOld();
    }

    private void ShowOld()
    {
        _oldList.Children.Clear();
        foreach (var o in _old) _oldList.Children.Add(OldLine(o));
        _oldScroll.Visibility = _oldActions.Visibility = _old.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshOldTotal();
    }

    private FrameworkElement OldLine(OldRow o)
    {
        var check = Switch(new CheckBox { IsChecked = o.Checked }, o.Name);
        check.Margin = new Thickness(0, 0, 10, 0);
        check.Click += (_, _) => { o.Checked = check.IsChecked == true; RefreshOldTotal(); };
        var reveal = new Button { Style = Res<Style>("IconButton"), Content = "\uE8B7", FontSize = 12, Width = 28, Height = 28, ToolTip = "Ouvrir l'emplacement", Margin = new Thickness(8, 0, 0, 0) };
        reveal.Click += (_, _) => Admin.OpenInBackground(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{o.Path}\"", null);
        var size = new TextBlock { Text = o.SizeText, FontWeight = FontWeights.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = o.Name, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = o.Path };
        var where = Dim($"{o.Folder} · {o.DateText}", 11);
        where.TextWrapping = TextWrapping.NoWrap;
        where.TextTrimming = TextTrimming.CharacterEllipsis;
        DockPanel.SetDock(check, Dock.Left);
        DockPanel.SetDock(reveal, Dock.Right);
        DockPanel.SetDock(size, Dock.Right);
        var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 6, 4, 6),
            Child = new DockPanel { Children = { check, reveal, size, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, where } } } } };
        line.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return line;
    }

    private void RefreshOldTotal()
    {
        var picked = _old.Where(o => o.Checked).ToList();
        _oldTotal.Text = picked.Count == 0 ? Fmt.Agree(_old.Count, $"{_old.Count:N0} fichier(s), aucun coché") : Fmt.Agree(picked.Count, $"{picked.Count:N0} coché(s)") + $" sur {_old.Count:N0} — {Fmt.Bytes(picked.Sum(o => o.File.Size))}";
        _oldTrash.IsEnabled = picked.Count > 0;
    }

    private async Task OldTrashAsync()
    {
        if (_work != null) return;
        var picked = _old.Where(o => o.Checked).ToList();
        if (picked.Count == 0) return;
        string names = string.Join("\n", picked.Take(12).Select(o => $"• {o.Name} — {o.SizeText}")) + (picked.Count > 12 ? Fmt.Agree(picked.Count - 12, $"\n… et {picked.Count - 12} autre(s)") : "");
        if (!Dialogs.Confirm("Mettre à la Corbeille", Fmt.Agree(picked.Count, $"{picked.Count} fichier(s)") + $", {Fmt.Bytes(picked.Sum(o => o.File.Size))} :\n\n{names}\n\nLa place sera libérée quand vous viderez la Corbeille.", "Mettre à la Corbeille")) return;
        var moved = new List<OldRow>();
        await Run("Fichiers oubliés", "Déplacement vers la Corbeille…", async stop =>
        {
            for (int i = 0; i < picked.Count; i++)
            {
                stop.ThrowIfCancellationRequested();
                _progress.Value = 100.0 * i / picked.Count;
                _hero.Desc.Text = picked[i].Name;
                var o = picked[i];
                if (await Task.Run(() => DiskCleaner.ToRecycleBin(o.Path))) moved.Add(o);
            }
            _hero.Title.Text = Fmt.Agree(moved.Count, $"{moved.Count} fichier(s) dans la Corbeille");
            _hero.Desc.Text = $"{Fmt.Bytes(moved.Sum(o => o.File.Size))} seront libérés quand la Corbeille sera vidée." + (moved.Count < picked.Count ? Fmt.Agree(picked.Count - moved.Count, $" {picked.Count - moved.Count} fichier(s) laissé(s) (ouverts, protégés ou refusés).") : "");
        });
        if (moved.Count > 0) Log.Info($"Dyson : {moved.Count} fichier(s) oublié(s) mis à la Corbeille ({Fmt.Bytes(moved.Sum(o => o.File.Size))}).");
        _old = _old.Except(moved).ToList();
        foreach (var r in _rows.Where(r => r.Category.Id == "recycle")) r.Scanned = false;
        ShowOld();
        RefreshTotal();
    }

    // ───────────── Bandeau animé ─────────────
    /// <summary>
    /// L'aspirateur et les étiquettes des catégories trouvées. Les étiquettes flottent doucement tant que la page est
    /// affichée ; pendant un travail l'aspirateur se balance et avale des poussières, et chaque catégorie s'envole
    /// dans la buse au moment où elle est vraiment nettoyée.
    /// </summary>
    private sealed class VacuumStage : Grid
    {
        private const double Scale = 6.25, VX = 38, VY = 26, Height0 = 206;
        private static readonly Point Nozzle = new(VX + 19.3 * Scale, VY + 19.6 * Scale);
        private static readonly double[] Col1Y = { 14, 58, 102, 146 }, Col2Y = { 30, 74, 118, 162 };

        private readonly Canvas _canvas = new() { Height = Height0, VerticalAlignment = VerticalAlignment.Center };
        private readonly Canvas _dust = new();
        private readonly Border _vacuum;
        private readonly RotateTransform _turn = new();
        private readonly Rectangle _floor = new() { Height = 1 };
        private readonly Border _done;
        private readonly ScaleTransform _doneScale = new(0, 0);
        private readonly List<(string Id, Border Chip)> _chips = new();
        private readonly Random _random = new();
        private bool _active, _working;

        public VacuumStage()
        {
            ClipToBounds = true;
            var path = new Path { Data = Res<Geometry>("VacuumIcon"), StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            path.SetResourceReference(Shape.StrokeProperty, "AccentGradient");
            _vacuum = new Border { Width = 24 * Scale, Height = 24 * Scale, RenderTransformOrigin = new Point(0.5, 0.92), RenderTransform = _turn,
                Child = new Viewbox { Child = new Canvas { Width = 24, Height = 24, Children = { path } } } };
            Canvas.SetLeft(_vacuum, VX);
            Canvas.SetTop(_vacuum, VY);
            _floor.Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(60, 128, 128, 140), 0.15),
                new GradientStop(Color.FromArgb(60, 128, 128, 140), 0.85), new GradientStop(Colors.Transparent, 1),
            }, 0);
            Canvas.SetLeft(_floor, 24);
            Canvas.SetTop(_floor, 177);
            var check = Glyph("\uE73E", 14);
            check.Foreground = Brushes.White;
            check.HorizontalAlignment = HorizontalAlignment.Center;
            _done = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Child = check, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _doneScale };
            _done.SetResourceReference(Border.BackgroundProperty, "Good");
            Canvas.SetLeft(_done, 150);
            Canvas.SetTop(_done, 30);
            _canvas.Children.Add(_floor);
            _canvas.Children.Add(_vacuum);
            _canvas.Children.Add(_dust);
            _canvas.Children.Add(_done);
            Children.Add(_canvas);
            SizeChanged += (_, _) => Place();
        }

        /// <summary>Page affichée : les étiquettes flottent ; cachée : plus aucune animation.</summary>
        public bool Active
        {
            get => _active;
            set { if (_active == value) return; _active = value; foreach (var (_, chip) in _chips) Float(chip, value); if (!value) Working = false; }
        }

        public bool Working
        {
            get => _working;
            set
            {
                value &= _active || !value;
                if (_working == value) return;
                _working = value;
                foreach (UIElement speck in _dust.Children)
                    foreach (var moved in new[] { Canvas.LeftProperty, Canvas.TopProperty, OpacityProperty }) speck.Loop(moved, null);
                _dust.Children.Clear();
                if (!value) { _turn.Loop(RotateTransform.AngleProperty, null); return; }
                _turn.Loop(RotateTransform.AngleProperty, new DoubleAnimation(-2.5, 2.5, TimeSpan.FromSeconds(0.22))
                    { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
                for (int i = 0; i < 14; i++)
                {
                    double size = 2.5 + _random.NextDouble() * 3;
                    var speck = new Ellipse { Width = size, Height = size, Opacity = 0 };
                    speck.SetResourceReference(Shape.FillProperty, i % 2 == 0 ? "Accent2" : "Accent");
                    _dust.Children.Add(speck);
                    var time = TimeSpan.FromSeconds(0.5 + _random.NextDouble() * 0.3);
                    var begin = TimeSpan.FromSeconds(_random.NextDouble() * 0.8);
                    DoubleAnimation To(double from, double to) => new(from, to, time) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
                    speck.Loop(Canvas.LeftProperty, To(Nozzle.X + 40 + _random.NextDouble() * 260, Nozzle.X));
                    speck.Loop(Canvas.TopProperty, To(Nozzle.Y - 90 + _random.NextDouble() * 110, Nozzle.Y));
                    speck.Loop(OpacityProperty, To(0.9, 0));
                }
            }
        }

        /// <summary>Coche verte : nettoyage terminé avec de la place libérée.</summary>
        public bool Done
        {
            set
            {
                var a = new DoubleAnimation(value ? 1 : 0, TimeSpan.FromMilliseconds(value ? 380 : 120)) { EasingFunction = value ? new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } : null };
                _doneScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                _doneScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            }
        }

        public void SetChips(IEnumerable<(string Id, string Name, string Size)> items)
        {
            foreach (var (_, chip) in _chips) { Float(chip, false); _canvas.Children.Remove(chip); }
            _chips.Clear();
            foreach (var (id, name, size) in items)
            {
                var (glyph, color) = Look(id);
                var icon = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(color), Margin = new Thickness(0, 0, 7, 0),
                    Child = Glyph(glyph, 11).Tweak(g => { g.Foreground = Brushes.White; g.HorizontalAlignment = HorizontalAlignment.Center; }) };
                var text = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                text.Inlines.Add(new System.Windows.Documents.Run(name));
                if (size.Length > 0)
                {
                    var s = new System.Windows.Documents.Run("  " + size) { FontWeight = FontWeights.Normal };
                    s.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextDim");
                    text.Inlines.Add(s);
                }
                var face = new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), Padding = new Thickness(5, 5, 10, 5), RenderTransform = new TranslateTransform(),
                    Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, text } } };
                face.SetResourceReference(Border.BackgroundProperty, "Raise2");
                face.SetResourceReference(Border.BorderBrushProperty, "Stroke");
                var chip = new Border { Child = face, RenderTransformOrigin = new Point(0.5, 0.5) };
                _chips.Add((id, chip));
                _canvas.Children.Insert(0, chip);
                if (_active) Float(chip, true);
            }
            Place();
        }

        /// <summary>Deux colonnes d'étiquettes à droite de l'aspirateur, selon la largeur disponible.</summary>
        private void Place()
        {
            double w = ActualWidth;
            if (w <= 0) return;
            _canvas.Width = w;
            _floor.Width = Math.Max(0, w - 48);
            // Deuxième colonne juste après la plus large étiquette de la première ; tout se décale à gauche s'il manque de la place.
            double w1 = 0, w2 = 0;
            for (int i = 0; i < _chips.Count; i++)
            {
                _chips[i].Chip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (i % 2 == 0) w1 = Math.Max(w1, _chips[i].Chip.DesiredSize.Width); else w2 = Math.Max(w2, _chips[i].Chip.DesiredSize.Width);
            }
            double c1 = Math.Max(VX + 24 * Scale - 10, Math.Min(212, w - 16 - w1 - 12 - w2)), c2 = c1 + w1 + 12;
            for (int i = 0; i < _chips.Count; i++)
            {
                bool second = i % 2 == 1;
                Canvas.SetLeft(_chips[i].Chip, second ? c2 : c1);
                Canvas.SetTop(_chips[i].Chip, (second ? Col2Y : Col1Y)[i / 2]);
            }
        }

        private void Float(Border chip, bool on)
        {
            var move = (TranslateTransform)((Border)chip.Child).RenderTransform;
            if (!on) { move.Loop(TranslateTransform.YProperty, null); return; }
            int i = _chips.FindIndex(c => c.Chip == chip);
            move.Loop(TranslateTransform.YProperty, new DoubleAnimation(-3, 3, TimeSpan.FromSeconds(1.6))
                { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(-0.7 * i), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }

        /// <summary>L'étiquette de la catégorie qu'on nettoie s'envole dans la buse.</summary>
        public void Swallow(string id)
        {
            int i = _chips.FindIndex(c => c.Id == id);
            if (i < 0) return;
            var chip = _chips[i].Chip;
            if (!_active) { chip.Visibility = Visibility.Collapsed; return; }
            chip.UpdateLayout();
            double x = Canvas.GetLeft(chip) + chip.ActualWidth / 2, y = Canvas.GetTop(chip) + chip.ActualHeight / 2;
            var scale = new ScaleTransform();
            var turn = new RotateTransform();
            var move = new TranslateTransform();
            chip.RenderTransform = new TransformGroup { Children = { scale, turn, move } };
            var time = TimeSpan.FromMilliseconds(760);
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation To(double to) => new(to, time) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };
            move.BeginAnimation(TranslateTransform.XProperty, To(Nozzle.X - x));
            move.BeginAnimation(TranslateTransform.YProperty, To(Nozzle.Y - y));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, To(0.08));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, To(0.08));
            turn.BeginAnimation(RotateTransform.AngleProperty, To(-50));
            chip.BeginAnimation(OpacityProperty, To(0));
        }
    }
}
