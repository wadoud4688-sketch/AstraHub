using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AstraHubMac.Services;
using static AstraHubMac.Ui.Kit;

namespace AstraHubMac.Ui;

/// <summary>Page défilante avec titre et sous-titre.</summary>
public abstract class PageBase : UserControl
{
    protected readonly StackPanel Body = new() { Spacing = 16, Margin = new Thickness(0, 0, 12, 20) };
    protected PageBase(string title, string subtitle)
    {
        var head = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 4) };
        head.Children.Add(H1(title));
        head.Children.Add(Dim(subtitle));
        Body.Children.Add(head);
        Content = new ScrollViewer { Content = Body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }
    protected static void Toast(string text) => App.Toast(text);
    protected static Grid Columns(params Control[] items)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", items.Select(_ => "*"))) };
        for (int i = 0; i < items.Length; i++) { items[i].Margin = new Thickness(i == 0 ? 0 : 8, 0, i == items.Length - 1 ? 0 : 8, 0); Grid.SetColumn(items[i], i); g.Children.Add(items[i]); }
        return g;
    }
}

// ═════════════════ Accueil ═════════════════
public class HomePage : PageBase
{
    private readonly (Gauge Gauge, TextBlock Value, Spark Spark)[] _meters = new (Gauge, TextBlock, Spark)[3];
    private readonly TextBlock _ramDetail = Dim(""), _disk = T("—", 24, FontWeight.SemiBold), _diskSub = Dim("", 12), _power = Dim("Mesure à la demande : macOS demande votre mot de passe.", 12);
    private readonly Control _diskBarHost = new ContentControl();
    private readonly TextBlock _cpuW = T("—", 22, FontWeight.SemiBold), _gpuW = T("—", 22, FontWeight.SemiBold), _aneW = T("—", 22, FontWeight.SemiBold);

    public HomePage() : base("Tableau de bord", $"{(App.Sys.Model.Length > 0 ? App.Sys.Model + " · " : "")}{App.Sys.CpuName} · {App.Sys.Cores} cœurs" + (App.Sys.GpuName.Length > 0 ? " · " + App.Sys.GpuName : ""))
    {
        var cards = new List<Control>();
        string[] titles = { "PROCESSEUR", "MÉMOIRE", "CARTE GRAPHIQUE" };
        IBrush[] strokes = { AccentGradient, Gradient(Warn, Color.Parse("#F97316")), Gradient(Accent2, Good) };
        for (int i = 0; i < 3; i++)
        {
            var gauge = new Gauge { Width = 124, Height = 124, Stroke = strokes[i] };
            var value = new TextBlock { Text = "0", FontSize = 28, FontWeight = FontWeight.Bold, Foreground = B(Text), HorizontalAlignment = HorizontalAlignment.Center };
            var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            center.Children.Add(value); center.Children.Add(new TextBlock { Text = "%", FontSize = 12, Foreground = B(Muted), HorizontalAlignment = HorizontalAlignment.Center });
            var dial = new Grid { Width = 124, Height = 124 };
            dial.Children.Add(gauge); dial.Children.Add(center);
            var spark = new Spark { Height = 36, Stroke = strokes[i] };
            var right = new StackPanel { Spacing = 6, Margin = new Thickness(16, 6, 0, 0) };
            right.Children.Add(Label(titles[i]));
            right.Children.Add(i == 1 ? _ramDetail : Dim(i == 0 ? $"{App.Sys.Cores} cœurs" : App.Sys.GpuName, 12));
            right.Children.Add(spark);
            var row = new DockPanel();
            DockPanel.SetDock(dial, Dock.Left);
            row.Children.Add(dial); row.Children.Add(right);
            cards.Add(CardBox(row, 18));
            _meters[i] = (gauge, value, spark);
        }
        Body.Children.Add(Columns(cards.ToArray()));

        var disk = new StackPanel { Spacing = 6 };
        disk.Children.Add(Label("Disque de démarrage"));
        disk.Children.Add(_disk); disk.Children.Add(_diskBarHost); disk.Children.Add(_diskSub);
        var power = new StackPanel { Spacing = 8 };
        var powerHead = new DockPanel();
        var measure = Ghost("Mesurer", Measure, Download);
        DockPanel.SetDock(measure, Dock.Right);
        powerHead.Children.Add(measure);
        powerHead.Children.Add(Label("Consommation (mesurée par macOS)"));
        power.Children.Add(powerHead);
        var watts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 34 };
        foreach (var (l, v) in new[] { ("Processeur", _cpuW), ("Carte graphique", _gpuW), ("Moteur neuronal", _aneW) })
        { var s = new StackPanel(); s.Children.Add(Dim(l, 11.5)); s.Children.Add(v); watts.Children.Add(s); }
        power.Children.Add(watts);
        power.Children.Add(_power);
        Body.Children.Add(Columns(CardBox(disk), CardBox(power)));

        App.Sys.Updated += s => Dispatcher.UIThread.Post(() => Show(s));
        Show(App.Sys.Last);
    }

    private void Show(MacSystem.Snapshot s)
    {
        double[] values = { s.Cpu, s.RamPercent, s.Gpu ?? 0 };
        for (int i = 0; i < 3; i++)
        {
            _meters[i].Gauge.Value = values[i];
            _meters[i].Value.Text = i == 2 && s.Gpu == null ? "—" : $"{values[i]:0}";
            _meters[i].Spark.Push(values[i]);
        }
        _ramDetail.Text = s.RamTotal > 0 ? $"{Fmt.Bytes(s.RamUsed)} sur {Fmt.Bytes(s.RamTotal)}" : "";
        _disk.Text = $"{s.DiskPercent:0} %";
        ((ContentControl)_diskBarHost).Content = Bar(s.DiskPercent / 100);
        _diskSub.Text = $"{Fmt.Bytes(s.DiskFree)} libres sur {Fmt.Bytes(s.DiskTotal)}";
    }

    private async void Measure()
    {
        _power.Text = "Mesure en cours (1 seconde)…";
        var r = await Task.Run(MacPower.Measure);
        if (r == null) { _power.Text = "Mesure annulée ou indisponible."; return; }
        string W(double? w) => w is double v ? $"{v:0.0} W" : "—";
        _cpuW.Text = W(r.Cpu ?? r.Package); _gpuW.Text = W(r.Gpu); _aneW.Text = W(r.Ane);
        _power.Text = $"Mesuré à {DateTime.Now:HH:mm:ss}. Écran et autres composants non compris.";
    }
}

// ═════════════════ Jeux ═════════════════
public class GamesPage : PageBase, IRefresh
{
    private string _tab = "library";
    private readonly ContentControl _tabHost = new();
    private readonly ContentControl _segHost = new();
    private readonly WrapPanel _grid = new();
    private readonly TextBox _search = new() { Watermark = "Rechercher un jeu…", Width = 260 };
    private readonly TextBlock _count = Dim("", 12);

    public GamesPage() : base("Jeux", "Steam, les jeux de vos dossiers Applications, votre temps de jeu et vos mods.")
    {
        Body.Children.Add(_segHost);
        Body.Children.Add(_tabHost);
        _search.TextChanged += (_, _) => Fill();
        App.LibraryChanged += () => Dispatcher.UIThread.Post(Refresh);
        Refresh();
    }

    public void ShowTab(string tab) { _tab = tab; Refresh(); }

    public void Refresh()
    {
        _segHost.Content = Segments(new[] { ("library", GridIcon, "Bibliothèque"), ("journal", Clock, "Journal"), ("mods", Puzzle, "Mods") }, _tab, t => { _tab = t; Refresh(); });
        _tabHost.Content = _tab == "library" ? Library() : _tab == "mods" ? Mods() : Journal();
    }

    private Control? _libraryView;

    /// <summary>Vue construite une fois (recherche et grille gardent leur place) ; seule la grille est remplie à nouveau.</summary>
    private Control Library()
    {
        Fill();
        return _libraryView ??= BuildLibrary();
    }

    private Control BuildLibrary()
    {
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(_search);
        buttons.Children.Add(Ghost("Actualiser", () => _ = App.ScanLibraryAsync()));
        buttons.Children.Add(Primary("Ajouter un jeu", AddGame));
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(_count);
        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(bar);
        stack.Children.Add(_grid);
        return stack;
    }

    private void Fill()
    {
        _grid.Children.Clear();
        string q = _search.Text?.Trim() ?? "";
        var games = App.Games.Where(g => q.Length == 0 || g.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _count.Text = App.Scanning ? "Analyse de Steam et des Applications…" : $"{App.Games.Count} jeu(x) · {App.Games.Count(g => g.IsSteam)} Steam";
        foreach (var g in games) _grid.Children.Add(Card(g));
    }

    private Control Card(Game g)
    {
        var cover = new Border { Width = 156, Height = 234, CornerRadius = new CornerRadius(14), ClipToBounds = true, Background = Gradient(Color.Parse("#1D1B3A"), Color.Parse("#12151F")), BorderBrush = B(Stroke), BorderThickness = new Thickness(1) };
        if (g.CoverPath.Length > 0 && File.Exists(g.CoverPath))
        {
            try
            {
                using var s = File.OpenRead(g.CoverPath);
                var bmp = Bitmap.DecodeToWidth(s, 320);
                bool icon = !g.IsSteam;
                cover.Child = new Image { Source = bmp, Stretch = icon ? Stretch.Uniform : Stretch.UniformToFill, Width = icon ? 96 : double.NaN, Height = icon ? 96 : double.NaN };
            }
            catch { }
        }
        cover.Child ??= new TextBlock { Text = g.Name, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = B(Text), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12) };
        var stack = new StackPanel { Width = 156, Spacing = 7 };
        stack.Children.Add(cover);
        stack.Children.Add(new TextBlock { Text = g.Name, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = B(Text), TextTrimming = TextTrimming.CharacterEllipsis });
        double total = App.Journal.Total(g.Id);
        stack.Children.Add(new TextBlock { Text = (g.IsSteam ? "STEAM" : "MAC") + (total >= 1 ? " · " + MacJournal.Duration(total) : ""), FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = B(Accent2) });
        var card = Clickable(stack, () => { if (MacLibrary.Launch(g)) Toast($"Lancement de {g.Name}…"); else Toast($"{g.Name} n'a pas pu être lancé."); });
        card.Margin = new Thickness(0, 0, 18, 18);
        ToolTip.SetTip(card, "Cliquer pour jouer");
        return card;
    }

    private async void AddGame()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choisir l'application du jeu (.app)" });
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        var g = MacLibrary.AppGame(path) ?? new Game { Id = "app_" + Fmt.ShortHash(path), Name = Path.GetFileNameWithoutExtension(path), InstallDir = path, LaunchPath = path };
        App.Settings.ManualGames.RemoveAll(x => x.Id == g.Id);
        App.Settings.ManualGames.Add(g);
        App.SaveSettings();
        await App.ScanLibraryAsync();
        Toast($"{g.Name} ajouté à la bibliothèque.");
    }

    // ───── Mods ─────
    private string _modGame = "";

    private Control Mods()
    {
        var stack = new StackPanel { Spacing = 16 };
        var games = App.Games.OrderBy(g => g.Name).ToList();
        if (games.Count == 0) { stack.Children.Add(CardBox(Dim("Aucun jeu dans la bibliothèque pour l'instant."))); return stack; }
        var game = games.FirstOrDefault(g => g.Id == _modGame) ?? games[0];
        _modGame = game.Id;
        var mods = new MacMods(game);

        var pick = new ComboBox { ItemsSource = games.Select(g => g.Name).ToList(), SelectedIndex = games.IndexOf(game), Width = 300 };
        pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex >= 0 && games[pick.SelectedIndex].Id != _modGame) { _modGame = games[pick.SelectedIndex].Id; Refresh(); } };
        var target = new TextBox { Watermark = "Sous-dossier du jeu (vide : dossier du jeu)", Width = 300, Text = game.InstallDir.EndsWith(".app") ? "Contents/Resources" : "" };
        var head = new StackPanel { Spacing = 10 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        top.Children.Add(pick);
        top.Children.Add(Ghost("Ouvrir le dossier du jeu", () => Launcher.Start(Launcher.RevealFolder(game.InstallDir))));
        head.Children.Add(top);
        head.Children.Add(Dim(game.InstallDir, 11.5));
        var add = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        add.Children.Add(target);
        add.Children.Add(Primary("Ajouter un .zip", () => AddMod(mods, target.Text ?? "", true)));
        add.Children.Add(Ghost("Ajouter un dossier", () => AddMod(mods, target.Text ?? "", false)));
        head.Children.Add(add);
        stack.Children.Add(CardBox(head));

        var list = new StackPanel { Spacing = 12 };
        list.Children.Add(H2($"Mods de {game.Name}"));
        if (mods.State.Mods.Count == 0) list.Children.Add(Dim("Aucun mod. Ajoutez une archive .zip ou un dossier : AstraHub le range à part et ne touche au jeu qu'à l'activation."));
        foreach (var m in mods.State.Mods.ToList())
        {
            var row = new DockPanel();
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            right.Children.Add(Switch(m.Enabled, on =>
            {
                try { if (on) mods.Enable(m); else mods.Disable(m); Toast(on ? $"{m.Name} activé." : $"{m.Name} désactivé : fichiers d'origine remis."); }
                catch (Exception e) { Log.Error("Mods", e); Toast("Mod non appliqué : " + e.Message); }
                Refresh();
            }));
            right.Children.Add(Ghost("Retirer", () => { mods.Remove(m); Toast($"{m.Name} retiré."); Refresh(); }));
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var left = new StackPanel();
            left.Children.Add(T(m.Name, 13.5, FontWeight.SemiBold));
            left.Children.Add(Dim($"{m.Files} fichier(s) · {Fmt.Bytes(m.Bytes)} · vers {(m.Target.Length > 0 ? m.Target : "dossier du jeu")}", 11.5));
            row.Children.Add(left);
            list.Children.Add(row);
        }
        stack.Children.Add(CardBox(list));
        stack.Children.Add(Dim("Chaque fichier d'origine remplacé est gardé et remis à la désactivation. Sur Mac, modifier l'intérieur d'une application (.app) peut casser sa signature : si le jeu refuse de s'ouvrir, désactivez le mod pour le remettre exactement comme avant. Une mise à jour Steam peut aussi écraser un mod actif.", 12));
        return stack;
    }

    private async void AddMod(MacMods mods, string target, bool zip)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        string? path;
        if (zip)
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choisir l'archive du mod", FileTypeFilter = new[] { new FilePickerFileType("Archive zip") { Patterns = new[] { "*.zip" } } } });
            path = files.FirstOrDefault()?.TryGetLocalPath();
        }
        else
        {
            var dirs = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choisir le dossier du mod" });
            path = dirs.FirstOrDefault()?.TryGetLocalPath();
        }
        if (path == null) return;
        try
        {
            string name = Path.GetFileNameWithoutExtension(path.TrimEnd('/'));
            var m = zip ? await Task.Run(() => mods.AddZip(path, name, target)) : await Task.Run(() => mods.AddFolder(path, name, target));
            Toast($"{m.Name} ajouté ({m.Files} fichier(s)). Activez-le pour l'installer dans le jeu.");
        }
        catch (Exception e) { Log.Error("Mods", e); Toast("Mod non ajouté : " + e.Message); }
        Refresh();
    }

    private Control Journal()
    {
        var s = App.Journal.Sessions;
        var monday = DateTime.Today.AddDays(-(((int)DateTime.Today.DayOfWeek + 6) % 7));
        double week = s.Where(x => x.Start >= monday).Sum(x => x.Minutes), month = s.Where(x => x.Start >= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)).Sum(x => x.Minutes);
        var top = s.Where(x => x.Start >= DateTime.Today.AddDays(-29)).GroupBy(x => x.Key).Select(g => (g.Last().Name, Minutes: g.Sum(x => x.Minutes))).OrderByDescending(x => x.Minutes).Take(8).ToList();
        Control Stat(string label, string value, string sub)
        {
            var st = new StackPanel { Spacing = 4 };
            st.Children.Add(Label(label)); st.Children.Add(T(value, 26, FontWeight.SemiBold)); st.Children.Add(Dim(sub, 11.5));
            return CardBox(st, 18);
        }
        var list = new StackPanel { Spacing = 12 };
        list.Children.Add(H2("Les plus joués (30 jours)"));
        if (top.Count == 0) list.Children.Add(Dim("Vos prochaines parties apparaîtront ici : AstraHub note le temps passé dans chaque jeu de la bibliothèque, lancé d'ici ou non."));
        foreach (var (name, minutes) in top)
        {
            var row = new DockPanel();
            var time = T(MacJournal.Duration(minutes), 13, FontWeight.SemiBold);
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);
            var left = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 16, 0) };
            left.Children.Add(T(name, 13, FontWeight.SemiBold));
            left.Children.Add(Bar(minutes / top[0].Minutes));
            row.Children.Add(left);
            list.Children.Add(row);
        }
        var recent = new StackPanel { Spacing = 10 };
        recent.Children.Add(H2("Dernières parties"));
        foreach (var x in s.OrderByDescending(x => x.Start).Take(10))
        {
            var row = new DockPanel();
            var time = T(MacJournal.Duration(x.Minutes), 13, FontWeight.SemiBold);
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);
            var left = new StackPanel();
            left.Children.Add(T(x.Name, 13, FontWeight.SemiBold));
            left.Children.Add(Dim(x.Start.ToString("ddd d MMM à HH:mm"), 11.5));
            row.Children.Add(left);
            recent.Children.Add(row);
        }
        var stack = new StackPanel { Spacing = 16 };
        stack.Children.Add(Columns(Stat("Cette semaine", MacJournal.Duration(week), "temps de jeu"), Stat("Ce mois-ci", MacJournal.Duration(month), $"{s.Count(x => x.Start.Month == DateTime.Today.Month)} parties"), Stat("En cours", App.Journal.Current.Length > 0 ? App.Journal.Current : "—", "jeu détecté")));
        stack.Children.Add(Columns(CardBox(list), CardBox(recent)));
        return stack;
    }
}

// ═════════════════ Performances ═════════════════
public class PerfPage : PageBase, IRefresh
{
    public static string Open { get; set; } = "boost";
    private readonly ContentControl _host = new(), _seg = new();
    private bool _awdl = true;

    public PerfPage() : base("Performances", "Ce qui freine les jeux autour d'eux. Le Mode Jeu de macOS donne déjà la priorité au jeu en plein écran : AstraHub s'occupe du reste. Tout est remis à la désactivation.")
    {
        Body.Children.Add(_seg);
        Body.Children.Add(_host);
        MacModes.Changed += () => Dispatcher.UIThread.Post(Refresh);
        Refresh();
    }

    public void Refresh()
    {
        _seg.Content = Segments(new[] { ("boost", Bolt, "Super Boost"), ("latency", Target, "Latency") }, Open, k => { Open = k; Refresh(); });
        _host.Content = Open == "boost" ? Boost() : Latency();
    }

    private Control Hero(string icon, string title, bool on, string state, Action<bool> toggle, IBrush brush)
    {
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(17), Background = on ? brush : B(CardAlt), Child = Icon(icon, 24, on ? Brushes.White : B(Muted)) };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Spacing = 3 };
        texts.Children.Add(H2(title)); texts.Children.Add(T(state, 13, FontWeight.SemiBold, on ? B(Good) : B(Muted)));
        var sw = Switch(on, toggle);
        var row = new DockPanel();
        DockPanel.SetDock(tile, Dock.Left); DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(tile); row.Children.Add(sw); row.Children.Add(texts);
        return CardBox(row);
    }

    private static Control Steps(string title, IEnumerable<string> steps)
    {
        var s = new StackPanel { Spacing = 10 };
        s.Children.Add(H2(title));
        foreach (string step in steps)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = AccentGradient, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(T(step, 13));
            s.Children.Add(row);
        }
        return CardBox(s);
    }

    private Control Boost()
    {
        var st = MacModes.State;
        var s = new StackPanel { Spacing = 16 };
        s.Children.Add(Hero(Bolt, "Super Boost", st.BoostOn, st.BoostOn ? $"Actif depuis {st.BoostSince:HH:mm}" : "Désactivé", async on =>
        {
            Toast(on ? "macOS va demander votre mot de passe…" : "Remise des réglages d'origine…");
            Toast(await Task.Run(() => on ? MacModes.EnableBoost() : MacModes.DisableBoost()));
        }, AccentGradient));
        s.Children.Add(Steps("Ce que fait le Super Boost", Platform.Mac ? MacModes.BoostSteps() : new() { "Mode Économie d'énergie coupé", "Mode Haute puissance (Mac qui le proposent)", "Spotlight en pause", "Mémoire inactive libérée", "Applications de synchronisation fermées puis rouvertes" }));
        s.Children.Add(Dim("Non disponible sur Mac, par choix d'Apple : réglages du pilote graphique (pas d'équivalent d'Adrenalin), priorité forcée des jeux (le Mode Jeu de macOS la gère seul).", 12));
        return s;
    }

    private Control Latency()
    {
        var st = MacModes.State;
        var s = new StackPanel { Spacing = 16 };
        s.Children.Add(Hero(Target, "Latency", st.LatencyOn, st.LatencyOn ? $"Actif depuis {st.LatencySince:HH:mm}" : "Désactivé", async on =>
        {
            Toast(await Task.Run(() => on ? MacModes.EnableLatency(_awdl) : MacModes.DisableLatency()));
        }, Gradient(Accent2, Good)));
        var awdl = new DockPanel();
        var sw = Switch(_awdl, v => _awdl = v);
        sw.IsEnabled = !st.LatencyOn;
        DockPanel.SetDock(sw, Dock.Right);
        awdl.Children.Add(sw);
        var texts = new StackPanel { Spacing = 3 };
        texts.Children.Add(T("Couper AWDL pendant le mode Latency", 13, FontWeight.SemiBold));
        texts.Children.Add(Dim("Le Wi-Fi du Mac s'interrompt régulièrement pour AirDrop, AirPlay et Sidecar : des pics de latence en jeu. Coupé, ces trois services ne marchent plus jusqu'à la désactivation.", 12));
        awdl.Children.Add(texts);
        s.Children.Add(CardBox(awdl));
        s.Children.Add(Steps("Ce que fait Latency", new[] { "Accusés de réception TCP envoyés tout de suite (jeux en ligne en TCP)", "Accélération de la souris coupée : mouvement 1:1 (à la prochaine ouverture de session)", "AWDL coupé si l'option est choisie" }));
        return s;
    }
}

// ═════════════════ Image ═════════════════
/// <summary>« Image et son » : Dolby Vision (profils d'écran) et Dolby Atmos (sortie audio), comme sur Windows.</summary>
public class MediaPage : PageBase, IRefresh
{
    public static string Open = "vision";
    private readonly ContentControl _seg = new(), _host = new();
    public MediaPage() : base("Image et son", "Dolby Vision règle l'image de vos écrans, Dolby Atmos la sortie audio du Mac.")
    {
        Body.Children.Add(_seg);
        Body.Children.Add(_host);
        Refresh();
    }

    public void Refresh()
    {
        _seg.Content = Segments(new[] { ("vision", Screen, "Dolby Vision"), ("atmos", Speaker, "Dolby Atmos") }, Open, k => { Open = k; Refresh(); });
        _host.Content = Open == "vision" ? Vision() : Atmos();
    }

    // ───── Dolby Vision ─────
    private static IBrush Preview(PictureValues v)
    {
        var t = MacPicture.Table(v);
        Color At(double x) { int i = (int)(x * 255); return Color.FromRgb((byte)(t[0][i] * 255), (byte)(t[1][i] * 255), (byte)(t[2][i] * 255)); }
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(At(0.02), 0), new GradientStop(At(0.2), 0.3), new GradientStop(At(0.55), 0.65), new GradientStop(At(0.97), 1) },
        };
    }

    private Control Vision()
    {
        var stack = new StackPanel { Spacing = 16 };
        var cards = new WrapPanel();
        foreach (var p in MacPicture.Profiles)
        {
            bool on = MacModes.State.Picture == p.Id;
            var s = new StackPanel { Spacing = 8, Width = 190 };
            s.Children.Add(new Border { Height = 60, CornerRadius = new CornerRadius(10), Background = Preview(MacModes.Values(p.Id)) });
            s.Children.Add(H2(p.Name)); s.Children.Add(Dim(p.Description, 12));
            var card = Clickable(CardBox(s, 16), () => { Toast(MacModes.ApplyPicture(p.Id) ? $"Profil {p.Name} appliqué." : "Profil non appliqué (macOS uniquement)."); Refresh(); });
            if (on && card.Child is Border b) { b.BorderBrush = B(Accent); b.BorderThickness = new Thickness(2); }
            card.Margin = new Thickness(0, 0, 14, 14);
            cards.Children.Add(card);
        }
        stack.Children.Add(cards);

        // Réglage personnalisé : appliqué en direct sur l'écran.
        var custom = MacModes.State.Custom.Clone();
        var sliders = new StackPanel { Spacing = 10 };
        sliders.Children.Add(H2("Personnalisé"));
        sliders.Children.Add(Dim("Bougez les curseurs : l'écran change en direct et le profil Personnalisé est choisi.", 12));
        void Row(string name, int min, int max, Func<int> get, Action<int> set, Func<int, string> show)
        {
            var value = T(show(get()), 12.5, FontWeight.SemiBold);
            var slider = new Slider { Minimum = min, Maximum = max, Value = get(), Width = 420, Margin = new Thickness(16, 0) };
            slider.ValueChanged += (_, e) =>
            {
                set((int)Math.Round(e.NewValue));
                value.Text = show(get());
                MacModes.SaveCustom(custom);
                MacModes.ApplyPicture("perso");
            };
            var row = new DockPanel();
            var label = T(name, 13); label.Width = 120; label.VerticalAlignment = VerticalAlignment.Center;
            value.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label); row.Children.Add(slider); row.Children.Add(value);
            sliders.Children.Add(row);
        }
        Row("Luminosité", -30, 30, () => custom.Brightness, v => custom.Brightness = v, v => (v > 0 ? "+" : "") + v);
        Row("Contraste", 70, 130, () => custom.Contrast, v => custom.Contrast = v, v => v + " %");
        Row("Gamma", 70, 140, () => custom.Gamma, v => custom.Gamma = v, v => (v / 100.0).ToString("0.00"));
        Row("Ombres", 0, 60, () => custom.Shadows, v => custom.Shadows = v, v => "+" + v);
        Row("Température", 4000, 9000, () => custom.Temperature, v => custom.Temperature = v / 100 * 100, v => v + " K");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(Ghost("Remettre à zéro", () => { MacModes.SaveCustom(new PictureValues()); if (MacModes.State.Picture == "perso") MacModes.ApplyPicture("perso"); Refresh(); }));
        sliders.Children.Add(buttons);
        stack.Children.Add(CardBox(sliders));
        stack.Children.Add(Dim("Les profils restent actifs tant qu'AstraHub est ouvert, même fenêtre fermée (icône dans la barre des menus) ; macOS remet l'image d'origine quand AstraHub quitte. Non disponible sur Mac : saturation et HDR (le pilote graphique n'est pas ouvert aux applications).", 12));
        return stack;
    }

    // ───── Dolby Atmos ─────
    private Control Atmos()
    {
        var stack = new StackPanel { Spacing = 16 };
        var outs = MacAudio.Outputs();
        if (outs.Count == 0) { stack.Children.Add(CardBox(Dim("Aucune sortie audio trouvée."))); return stack; }
        uint current = MacAudio.DefaultOutput();
        var dev = outs.FirstOrDefault(o => o.Id == current) ?? outs[0];

        var list = new WrapPanel();
        foreach (var o in outs)
        {
            bool on = o.Id == current;
            var s = new StackPanel { Spacing = 6, Width = 210 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            head.Children.Add(Tile(Speaker, 34));
            head.Children.Add(new TextBlock { Text = o.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = B(Text), TextWrapping = TextWrapping.Wrap, Width = 160, VerticalAlignment = VerticalAlignment.Center });
            s.Children.Add(head);
            s.Children.Add(Dim($"{(o.Transport.Length > 0 ? o.Transport + " · " : "")}{o.Rate / 1000:0.#} kHz{(on ? " · active" : "")}", 12));
            var card = Clickable(CardBox(s, 14), () => { Toast(MacAudio.SetDefaultOutput(o.Id) ? $"Son envoyé vers {o.Name}." : "Sortie non changée."); Refresh(); });
            if (on && card.Child is Border b) { b.BorderBrush = B(Accent); b.BorderThickness = new Thickness(2); }
            card.Margin = new Thickness(0, 0, 14, 14);
            list.Children.Add(card);
        }
        var outBox = new StackPanel { Spacing = 10 };
        outBox.Children.Add(H2("Sortie audio"));
        outBox.Children.Add(list);
        stack.Children.Add(outBox);

        var settings = new StackPanel { Spacing = 14 };
        settings.Children.Add(H2(dev.Name));
        if (dev.Rates.Length > 1)
        {
            settings.Children.Add(Label("Qualité (fréquence d'échantillonnage)"));
            settings.Children.Add(Segments(dev.Rates.Select(r => (r.ToString(), Speaker, $"{r / 1000:0.#} kHz")).ToList(), dev.Rate.ToString(), k =>
            {
                Toast(MacAudio.SetRate(dev.Id, double.Parse(k)) ? $"{dev.Name} : {double.Parse(k) / 1000:0.#} kHz." : "Fréquence refusée par l'appareil.");
                Refresh();
            }));
            settings.Children.Add(Dim("48 kHz convient aux jeux et films ; plus haut sert surtout à la musique haute résolution, sans rien changer pour un jeu.", 11.5));
        }
        void SliderRow(string name, float? value, Action<float> set, Func<float, string> show)
        {
            if (value is not float v) return;
            var text = T(show(v), 12.5, FontWeight.SemiBold);
            var slider = new Slider { Minimum = 0, Maximum = 100, Value = v * 100, Width = 420, Margin = new Thickness(16, 0) };
            slider.ValueChanged += (_, e) => { float x = (float)(e.NewValue / 100); set(x); text.Text = show(x); };
            var row = new DockPanel();
            var label = T(name, 13); label.Width = 120; label.VerticalAlignment = VerticalAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label); row.Children.Add(slider); row.Children.Add(text);
            settings.Children.Add(row);
        }
        SliderRow("Volume", MacAudio.Volume(dev.Id), x => MacAudio.SetVolume(dev.Id, x), x => $"{x * 100:0} %");
        SliderRow("Balance", MacAudio.Balance(dev.Id), x => MacAudio.SetBalance(dev.Id, x), x => Math.Abs(x - 0.5) < 0.02 ? "centre" : x < 0.5 ? $"gauche {(0.5 - x) * 200:0} %" : $"droite {(x - 0.5) * 200:0} %");
        if (MacAudio.Muted(dev.Id) is bool muted)
        {
            var row = new DockPanel();
            var sw = Switch(muted, on => MacAudio.SetMuted(dev.Id, on));
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            row.Children.Add(T("Sourdine", 13));
            settings.Children.Add(row);
        }
        stack.Children.Add(CardBox(settings));
        stack.Children.Add(Dim("Sur Mac, l'égaliseur et le son spatial du système ne sont pas ouverts aux applications (il faudrait installer un pilote audio). Le son spatial des AirPods et des Mac récents se règle dans le Centre de contrôle › Son.", 12));
        return stack;
    }
}

// ═════════════════ Entretien ═════════════════
public class CarePage : PageBase, IRefresh
{
    private string _tab = "clean";
    private readonly ContentControl _seg = new(), _host = new();
    private List<MacCleaner.Measured> _measured = new();
    private readonly HashSet<string> _checked = MacCleaner.Categories.Where(c => c.Default).Select(c => c.Id).ToHashSet();
    private NetLink? _link;
    private List<DnsScore> _scores = new();

    public CarePage() : base("Entretien", "De la place sur le disque, et une connexion plus rapide.")
    {
        Body.Children.Add(_seg);
        Body.Children.Add(_host);
        Refresh();
    }

    public void Refresh()
    {
        _seg.Content = Segments(new[] { ("clean", Broom, "Nettoyage"), ("network", Wifi, "Réseau") }, _tab, t => { _tab = t; Refresh(); });
        _host.Content = _tab == "clean" ? Clean() : Network();
    }

    private Control Clean()
    {
        var list = new StackPanel { Spacing = 10 };
        var head = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(Ghost("Analyser", async () => { _measured = await Task.Run(() => MacCleaner.Categories.Select(MacCleaner.Measure).ToList()); Refresh(); }));
        buttons.Children.Add(Primary("Nettoyer", async () =>
        {
            long freed = 0;
            foreach (var c in MacCleaner.Categories.Where(c => _checked.Contains(c.Id))) freed += (await Task.Run(() => MacCleaner.Clean(c))).Freed;
            Toast($"{Fmt.Bytes(freed)} libérés.");
            _measured = await Task.Run(() => MacCleaner.Categories.Select(MacCleaner.Measure).ToList());
            Refresh();
        }, Broom));
        DockPanel.SetDock(buttons, Dock.Right);
        head.Children.Add(buttons);
        long total = _measured.Where(m => _checked.Contains(m.Category.Id)).Sum(m => m.Bytes);
        head.Children.Add(H2(_measured.Count == 0 ? "Prêt à analyser" : $"{Fmt.Bytes(total)} à libérer"));
        list.Children.Add(head);
        foreach (var c in MacCleaner.Categories)
        {
            var m = _measured.FirstOrDefault(x => x.Category.Id == c.Id);
            var row = new DockPanel();
            var sw = Switch(_checked.Contains(c.Id), on => { if (on) _checked.Add(c.Id); else _checked.Remove(c.Id); });
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            var size = T(m == null ? "" : m.Denied ? "accès refusé" : Fmt.Bytes(m.Bytes), 13, FontWeight.SemiBold);
            size.Margin = new Thickness(0, 0, 16, 0); size.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            var texts = new StackPanel();
            texts.Children.Add(T(c.Name, 13, FontWeight.SemiBold)); texts.Children.Add(Dim(c.Description, 12));
            row.Children.Add(texts);
            list.Children.Add(new Border { Background = B(CardAlt), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Child = row });
        }
        list.Children.Add(Dim("« Accès refusé » : macOS protège ce dossier. Réglages Système › Confidentialité et sécurité › Accès complet au disque › AstraHub.", 12));
        return CardBox(list);
    }

    private Control Network()
    {
        var s = new StackPanel { Spacing = 16 };
        _link ??= Platform.Mac ? MacNetwork.Active() : null;
        var connection = new StackPanel { Spacing = 10 };
        var head = new DockPanel();
        var test = Primary("Tester la connexion", TestAsync);
        DockPanel.SetDock(test, Dock.Right);
        head.Children.Add(test);
        var tile = Tile(_link?.Wifi == true ? Wifi : Screen, 46);
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.Add(tile);
        var names = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(H2(_link == null ? "Connexion" : _link.Service));
        names.Children.Add(Dim(_link == null ? "Connexion non lue (macOS uniquement)." : $"{_link.Address} → box {_link.Gateway} · DNS {string.Join(", ", _link.Dns.Take(2))}", 12));
        head.Children.Add(names);
        connection.Children.Add(head);
        connection.Children.Add(_testResult);
        s.Children.Add(CardBox(connection));

        var dns = new StackPanel { Spacing = 8 };
        var dnsHead = new DockPanel();
        var dnsButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (MacNetwork.HasBackup) dnsButtons.Children.Add(Ghost("Remettre mes DNS", async () => { Toast(await Task.Run(MacNetwork.RestoreDns)); _link = null; Refresh(); }));
        dnsButtons.Children.Add(Primary("Comparer les DNS", BenchAsync));
        DockPanel.SetDock(dnsButtons, Dock.Right);
        dnsHead.Children.Add(dnsButtons);
        dnsHead.Children.Add(H2("DNS"));
        dns.Children.Add(dnsHead);
        double worst = _scores.Where(x => x.Failed < x.Total).Select(x => (x.Median + x.Fresh) / 2).DefaultIfEmpty(1).Max();
        foreach (var sc in _scores)
        {
            bool best = sc == _scores[0];
            var row = new DockPanel();
            if (sc.Provider.Id != "actuel")
            {
                var use = Ghost("Utiliser", async () => { if (_link != null) { Toast(await Task.Run(() => MacNetwork.SetDns(_link, sc.Provider))); _link = null; Refresh(); } });
                DockPanel.SetDock(use, Dock.Right); row.Children.Add(use);
            }
            var ms = T(sc.Failed == sc.Total ? "aucune réponse" : $"{(sc.Median + sc.Fresh) / 2:0} ms", 13, FontWeight.SemiBold);
            ms.Width = 90; ms.TextAlignment = TextAlignment.Right; ms.Margin = new Thickness(0, 0, 14, 0); ms.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(ms, Dock.Right); row.Children.Add(ms);
            var bar = Bar(sc.Failed == sc.Total ? 0 : (sc.Median + sc.Fresh) / 2 / worst, 150, best ? AccentGradient : B(Color.Parse("#4A5475")));
            bar.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(bar, Dock.Right); row.Children.Add(bar);
            var texts = new StackPanel();
            texts.Children.Add(T(sc.Provider.Name + (best ? "   · LE PLUS RAPIDE ICI" : ""), 13, FontWeight.SemiBold));
            texts.Children.Add(Dim($"{sc.Provider.Note} · sites courants {sc.Median:0} ms, nouveaux {sc.Fresh:0} ms", 11.5));
            row.Children.Add(texts);
            dns.Children.Add(new Border { Background = B(CardAlt), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10), Child = row });
        }
        dns.Children.Add(Dim("Un DNS rapide accélère l'ouverture des pages, des boutiques et la connexion aux serveurs, pas le ping en partie. Le plus rapide est mesuré depuis chez vous.", 12));
        s.Children.Add(CardBox(dns));
        var flush = Ghost("Vider le cache DNS", async () => Toast(await Task.Run(MacNetwork.FlushDns)));
        s.Children.Add(flush);
        return s;
    }

    private readonly TextBlock _testResult = Dim("", 13);

    private async void TestAsync()
    {
        if (_link == null) return;
        _testResult.Text = "Test en cours…";
        var local = MacNetwork.PingAsync(_link.Gateway);
        var net = MacNetwork.PingAsync("1.1.1.1");
        await Task.WhenAll(local, net);
        string F(PingResult r) => r.Lost == r.Sent ? "pas de réponse" : $"{r.Average:0} ms (variation {r.Jitter:0.#} ms, perte {r.LossPercent:0} %)";
        _testResult.Text = $"Jusqu'à la box : {F(local.Result)}\nJusqu'à Internet : {F(net.Result)}"
            + (local.Result.Jitter > 5 || local.Result.LossPercent > 1 ? "\n⚠ Instable entre le Mac et la box : rapprochez-vous, passez en 5 GHz, ou coupez AWDL (mode Latency)." : "\n✓ Connexion propre.");
    }

    private async void BenchAsync()
    {
        if (_link == null) { Toast("Connexion non lue."); return; }
        Toast("Mesure des DNS…");
        _scores = await MacNetwork.BenchmarkAsync(_link.Dns);
        Refresh();
    }
}

// ═════════════════ Paramètres ═════════════════
public class SettingsPage : PageBase, IRefresh
{
    private readonly TextBlock _state = Dim("", 12);
    private MacUpdate.Info? _found;

    public SettingsPage() : base("Paramètres", "Mises à jour, données et informations.")
    {
        var update = new DockPanel();
        var check = Primary("Rechercher une mise à jour", CheckAsync, Download);
        DockPanel.SetDock(check, Dock.Right);
        update.Children.Add(check);
        var tile = Tile(Download, 44);
        DockPanel.SetDock(tile, Dock.Left);
        update.Children.Add(tile);
        var texts = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(H2("Mises à jour"));
        texts.Children.Add(_state);
        update.Children.Add(texts);
        Body.Children.Add(CardBox(update));

        var auto = new DockPanel();
        var sw = Switch(App.Settings.AutoUpdate, v => { App.Settings.AutoUpdate = v; App.SaveSettings(); });
        DockPanel.SetDock(sw, Dock.Right);
        auto.Children.Add(sw);
        var autoTexts = new StackPanel();
        autoTexts.Children.Add(T("Installer les mises à jour automatiquement", 13, FontWeight.SemiBold));
        autoTexts.Children.Add(Dim("Recherche au démarrage. AstraHub télécharge l'image disque, vérifie son empreinte, se remplace et se rouvre.", 12));
        auto.Children.Add(autoTexts);
        Body.Children.Add(CardBox(auto));

        var about = new StackPanel { Spacing = 8 };
        about.Children.Add(H2("À propos"));
        about.Children.Add(Dim($"AstraHub pour Mac {Platform.Version} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {MacUpdate.Arch}", 12));
        about.Children.Add(Dim("Données : " + AppPaths.Root, 12));
        about.Children.Add(Ghost("Ouvrir le dossier des données", () => Launcher.Start(Launcher.RevealFolder(AppPaths.Root))));
        Body.Children.Add(CardBox(about));
        Refresh();
    }

    public void Refresh() => _state.Text = _found != null ? $"Version {_found.Label} disponible." : $"Version {Platform.Version}";

    private async void CheckAsync()
    {
        if (_found != null) { await App.InstallUpdateAsync(_found); return; }
        _state.Text = "Recherche…";
        try { _found = await MacUpdate.CheckAsync(); }
        catch { _state.Text = "Recherche impossible : pas de connexion à GitHub."; return; }
        _state.Text = _found == null ? $"AstraHub est à jour ({Platform.Version})." : $"Version {_found.Label} disponible : cliquez de nouveau pour l'installer.";
    }
}
