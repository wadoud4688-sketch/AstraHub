using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Path = System.IO.Path;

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
    public string DateText => "utilisé le " + File.LastUse.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
}

public partial class DysonView : UserControl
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

    private readonly List<Row> _rows = new();
    private List<OldRow> _old = new();
    private CancellationTokenSource? _work;
    private bool _analyzed, _animating;

    private static DysonOptions Opt => App.Settings.Dyson;

    public DysonView()
    {
        InitializeComponent();
        foreach (int m in new[] { 3, 6, 12, 24 }) MonthsCombo.Items.Add(new ComboBoxItem { Content = m < 12 ? $"{m} mois" : m == 12 ? "1 an" : "2 ans", Tag = m });
        foreach (int s in new[] { 10, 50, 100, 500, 1024 }) SizeCombo.Items.Add(new ComboBoxItem { Content = s < 1024 ? $"{s} Mo et +" : "1 Go et +", Tag = s });
        MonthsCombo.SelectedItem = MonthsCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == Opt.Months) ?? MonthsCombo.Items[1];
        SizeCombo.SelectedItem = SizeCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == Opt.MinMb) ?? SizeCombo.Items[1];
        DeepToggle.IsChecked = Opt.Deep;
        foreach (var c in DiskCleaner.Categories) AddRow(c);
        OldHint.Text = "Cherche dans Téléchargements, Bureau et Vidéos. Rien n'est coché d'avance et les fichiers choisis vont dans la Corbeille : vous pouvez les en ressortir. "
            + "Jamais proposés : jeux, ROM, sauvegardes, clés, dossiers de programmes et de projets, OneDrive, Documents et Images."
            + (DiskCleaner.AccessTracked() ? "" : "\n⚠ Windows n'enregistre pas la date d'ouverture des fichiers sur ce PC : seules les dates de création, de modification et les documents récents sont connus. Vérifiez chaque fichier.");
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshDrives(); else Animate(false); };
        RefreshDrives();
        RefreshMode();
    }

    // ───────────── Construction ─────────────
    private void AddRow(CleanCategory c)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = Opt.Checked.TryGetValue(c.Id, out bool on) ? on : c.Default, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        System.Windows.Automation.AutomationProperties.SetName(toggle, c.Name);
        DockPanel.SetDock(toggle, Dock.Left);
        var size = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Text = "" };
        DockPanel.SetDock(size, Dock.Right);
        var note = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Warn"), Text = c.Note, Visibility = c.Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = c.Name, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = c.Description, Style = (Style)FindResource("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(note);
        var row = new DockPanel { Margin = new Thickness(0, 9, 0, 9) };
        row.Children.Add(toggle);
        row.Children.Add(size);
        row.Children.Add(text);
        toggle.Click += (_, _) => { Opt.Checked[c.Id] = toggle.IsChecked == true; App.SaveSettings(); RefreshTotal(); };
        CategoriesPanel.Children.Add(row);
        _rows.Add(new Row { Category = c, Toggle = toggle, Size = size, Note = note, Root = row });
    }

    private void RefreshDrives()
    {
        DrivesGrid.Children.Clear();
        foreach (var d in System.IO.DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != System.IO.DriveType.Fixed || !d.IsReady) continue;
                double used = 100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize;
                var bar = new ProgressBar { Style = (Style)FindResource("MiniBar"), Value = used, Margin = new Thickness(0, 10, 0, 0) };
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock { Text = $"Disque {d.Name.TrimEnd('\\')}" + (d.VolumeLabel.Length > 0 ? $"  ·  {d.VolumeLabel}" : ""), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                panel.Children.Add(new TextBlock { Text = $"{Fmt.Bytes(d.AvailableFreeSpace)} libres sur {Fmt.Bytes(d.TotalSize)}", Style = (Style)FindResource("Dim"), FontSize = 11.5 });
                panel.Children.Add(bar);
                DrivesGrid.Children.Add(new Border { Style = (Style)FindResource("CardBorder"), Margin = new Thickness(6, 0, 6, 0), Child = panel });
            }
            catch (Exception e) { Log.Error("Dyson / disque " + d.Name, e); }
        }
    }

    private bool Shown(Row r) => Opt.Deep || !r.Category.Deep;
    private IEnumerable<Row> Selected => _rows.Where(r => Shown(r) && r.Toggle.IsChecked == true && (r.Bytes > 0 || r.Category.UnknownSize));

    private void RefreshMode()
    {
        foreach (var r in _rows) r.Root.Visibility = Shown(r) ? Visibility.Visible : Visibility.Collapsed;
        OldCard.Visibility = Opt.Deep ? Visibility.Visible : Visibility.Collapsed;
        RefreshTotal();
    }

    private void RefreshTotal()
    {
        if (_work != null) return;
        long total = Selected.Sum(r => r.Bytes);
        bool any = Selected.Any();
        TotalText.Text = _analyzed ? Fmt.Bytes(total) : "";
        RescanButton.Visibility = _analyzed ? Visibility.Visible : Visibility.Collapsed;
        if (!_analyzed || _rows.Any(r => Shown(r) && !r.Scanned)) { MainButton.Content = "Analyser"; MainButton.IsEnabled = true; return; }
        MainButton.Content = total > 0 ? $"Aspirer {Fmt.Bytes(total)}" : "Aspirer";
        MainButton.IsEnabled = any;
    }

    // ───────────── Analyse et nettoyage ─────────────
    private async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (_work != null) { _work.Cancel(); MainButton.IsEnabled = false; return; }
        if (!_analyzed || _rows.Any(r => Shown(r) && !r.Scanned)) await AnalyzeAsync(); else await CleanAsync();
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e) { if (_work == null) await AnalyzeAsync(); }

    private void Deep_Click(object sender, RoutedEventArgs e)
    {
        if (_work != null) { DeepToggle.IsChecked = Opt.Deep; return; }
        Opt.Deep = DeepToggle.IsChecked == true;
        App.SaveSettings();
        RefreshMode();
    }

    /// <summary>Travail en cours : boutons, animation et annulation communs à l'analyse, au nettoyage et à la recherche.</summary>
    private async Task Run(string title, Func<CancellationToken, Task> work)
    {
        _work = new CancellationTokenSource();
        StateTitle.Text = title;
        StateSub.Text = "";
        MainButton.Content = "Arrêter";
        MainButton.IsEnabled = true;
        RescanButton.Visibility = Visibility.Collapsed;
        CategoriesPanel.IsEnabled = OldCard.IsEnabled = DeepToggle.IsEnabled = false;
        Progress.Value = 0;
        Progress.Visibility = Visibility.Visible;
        Animate(true);
        try { await work(_work.Token); }
        catch (OperationCanceledException) { StateTitle.Text = "Arrêté"; StateSub.Text = "Ce qui était en cours a été interrompu."; }
        catch (Exception ex) { Log.Error("Dyson", ex); StateTitle.Text = "Erreur"; StateSub.Text = ex.Message; }
        finally
        {
            _work.Dispose();
            _work = null;
            CategoriesPanel.IsEnabled = OldCard.IsEnabled = DeepToggle.IsEnabled = true;
            Progress.Visibility = Visibility.Hidden;
            Animate(false);
            RefreshDrives();
            RefreshTotal();
        }
    }

    private Task AnalyzeAsync() => Run("Analyse en cours…", async stop =>
    {
        var rows = _rows.Where(Shown).ToList();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            StateSub.Text = r.Category.Name;
            Progress.Value = 100.0 * i / rows.Count;
            var (size, count, open) = r.Category.UnknownSize ? (0L, 0, new Dictionary<string, long>()) : await Task.Run(() => DiskCleaner.Scan(r.Category, stop));
            r.Bytes = size;
            r.Scanned = true;
            r.Size.Text = r.Category.UnknownSize ? "taille inconnue" : size == 0 ? open.Count > 0 ? "programme ouvert" : "rien" : Fmt.Bytes(size);
            r.Root.Opacity = size > 0 || open.Count > 0 || r.Category.UnknownSize ? 1 : 0.55;
            string note = open.Count > 0 ? $"Pour en libérer plus : fermez {string.Join(", ", open.Select(p => $"{p.Key} ({Fmt.Bytes(p.Value)})"))}, puis refaites l'analyse." : "";
            r.Note.Text = string.Join(" ", new[] { r.Category.Note, note }.Where(x => x.Length > 0));
            r.Note.Visibility = r.Note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        _analyzed = true;
        long total = Selected.Sum(r => r.Bytes);
        StateTitle.Text = total > 0 ? $"{Fmt.Bytes(total)} à aspirer" : "Rien à aspirer";
        StateSub.Text = total > 0 ? "Cochez ou décochez ce que vous voulez, puis lancez l'aspirateur." : "Les catégories cochées sont déjà propres.";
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
        await Run("Aspiration en cours…", async stop =>
        {
            long total = Math.Max(1, rows.Sum(r => r.Bytes)), done = 0, last = 0;
            try
            {
                foreach (var r in rows)
                {
                    StateSub.Text = r.Category.Name + (r.Category.UnknownSize ? " : peut durer plusieurs minutes" : "");
                    var result = await Task.Run(() => DiskCleaner.Clean(r.Category, bytes =>
                    {
                        long now = Interlocked.Add(ref done, bytes);
                        if (Environment.TickCount64 - last < 80) return;
                        last = Environment.TickCount64;
                        Dispatcher.BeginInvoke(() => { Progress.Value = Math.Min(100, 100.0 * now / total); StateTitle.Text = $"{Fmt.Bytes(now)} aspirés"; });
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
            finally
            {
                foreach (var r in rows) r.Scanned = false;
                Log.Info("Dyson : " + string.Join(" | ", report));
                ReportList.ItemsSource = report;
                ReportCard.Visibility = Visibility.Visible;
            }
        });
        bool stopped = StateTitle.Text == "Arrêté";
        if (!stopped) await AnalyzeAsync();   // ce qui reste vraiment
        StateTitle.Text = $"{Fmt.Bytes(freed)} libérés";
        StateSub.Text = stopped ? "Nettoyage arrêté avant la fin." : "Terminé. Le détail est en bas de la page.";
        App.Toast($"Dyson : {Fmt.Bytes(freed)} libérés.");
    }

    // ───────────── Fichiers oubliés ─────────────
    private async void OldScan_Click(object sender, RoutedEventArgs e)
    {
        if (_work != null) return;
        Opt.Months = (int)((ComboBoxItem)MonthsCombo.SelectedItem).Tag;
        Opt.MinMb = (int)((ComboBoxItem)SizeCombo.SelectedItem).Tag;
        App.SaveSettings();
        var untouchable = DiskCleaner.Untouchable();
        int months = Opt.Months;
        long min = Opt.MinMb * 1048576L;
        await Run("Recherche des fichiers oubliés…", async stop =>
        {
            Progress.Value = 100;
            var found = await Task.Run(() => DiskCleaner.FindOld(DiskCleaner.UserFolders(), months, min, untouchable, stop));
            _old = found.Select(f => new OldRow { File = f }).ToList();
            StateTitle.Text = found.Count == 0 ? "Aucun fichier oublié" : $"{found.Count:N0} fichier(s) oublié(s)";
            StateSub.Text = found.Count == 0 ? "Aucun fichier de cette taille n'est resté inutilisé aussi longtemps." : $"{Fmt.Bytes(found.Sum(f => f.Size))} au total. Choisissez ceux à mettre à la Corbeille.";
        });
        ShowOld();
    }

    private void ShowOld()
    {
        OldList.ItemsSource = null;
        OldList.ItemsSource = _old;
        OldList.Visibility = OldActions.Visibility = _old.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshOldTotal();
    }

    private void RefreshOldTotal()
    {
        var picked = _old.Where(o => o.Checked).ToList();
        OldTotal.Text = picked.Count == 0 ? $"{_old.Count:N0} fichier(s), aucun coché" : $"{picked.Count:N0} coché(s) sur {_old.Count:N0} — {Fmt.Bytes(picked.Sum(o => o.File.Size))}";
        OldTrashButton.IsEnabled = picked.Count > 0;
    }

    private void OldItem_Click(object sender, RoutedEventArgs e) => RefreshOldTotal();
    private void OldAll_Click(object sender, RoutedEventArgs e) { foreach (var o in _old) o.Checked = true; RefreshOldTotal(); }
    private void OldNone_Click(object sender, RoutedEventArgs e) { foreach (var o in _old) o.Checked = false; RefreshOldTotal(); }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is OldRow o)
            Admin.OpenInBackground(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{o.Path}\"", null);
    }

    private async void OldTrash_Click(object sender, RoutedEventArgs e)
    {
        if (_work != null) return;
        var picked = _old.Where(o => o.Checked).ToList();
        if (picked.Count == 0) return;
        string names = string.Join("\n", picked.Take(12).Select(o => $"• {o.Name} — {o.SizeText}")) + (picked.Count > 12 ? $"\n… et {picked.Count - 12} autre(s)" : "");
        if (!Dialogs.Confirm("Mettre à la Corbeille", $"{picked.Count} fichier(s), {Fmt.Bytes(picked.Sum(o => o.File.Size))} :\n\n{names}\n\nLa place sera libérée quand vous viderez la Corbeille.", "Mettre à la Corbeille")) return;
        var moved = new List<OldRow>();
        await Run("Déplacement vers la Corbeille…", async stop =>
        {
            for (int i = 0; i < picked.Count; i++)
            {
                stop.ThrowIfCancellationRequested();
                Progress.Value = 100.0 * i / picked.Count;
                StateSub.Text = picked[i].Name;
                var o = picked[i];
                if (await Task.Run(() => DiskCleaner.ToRecycleBin(o.Path))) moved.Add(o);
            }
            StateTitle.Text = $"{moved.Count} fichier(s) dans la Corbeille";
            StateSub.Text = $"{Fmt.Bytes(moved.Sum(o => o.File.Size))} seront libérés quand la Corbeille sera vidée." + (moved.Count < picked.Count ? $" {picked.Count - moved.Count} fichier(s) laissé(s) (ouverts, protégés ou refusés)." : "");
        });
        if (moved.Count > 0) Log.Info($"Dyson : {moved.Count} fichier(s) oublié(s) mis à la Corbeille ({Fmt.Bytes(moved.Sum(o => o.File.Size))}).");
        _old = _old.Except(moved).ToList();
        foreach (var r in _rows.Where(r => r.Category.Id == "recycle")) r.Scanned = false;
        ShowOld();
        RefreshTotal();
    }

    // ───────────── Animation ─────────────
    /// <summary>L'aspirateur se balance et avale des poussières, seulement pendant un travail et l'onglet affiché.</summary>
    private void Animate(bool on)
    {
        on &= IsVisible;
        if (on == _animating) return;
        _animating = on;
        var turn = (RotateTransform)Vacuum.RenderTransform;
        Dust.Children.Clear();
        if (!on) { turn.BeginAnimation(RotateTransform.AngleProperty, null); return; }
        turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-3, 3, TimeSpan.FromSeconds(0.45))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
        var random = new Random();
        for (int i = 0; i < 9; i++)
        {
            double size = 2.5 + random.NextDouble() * 3.5;
            var speck = new Ellipse { Width = size, Height = size, Opacity = 0 };
            speck.SetResourceReference(Shape.FillProperty, i % 2 == 0 ? "Accent2" : "Accent");
            Dust.Children.Add(speck);
            var time = TimeSpan.FromSeconds(0.8 + random.NextDouble() * 0.6);
            var begin = TimeSpan.FromSeconds(random.NextDouble() * 1.2);
            DoubleAnimation To(double from, double to) => new(from, to, time) { BeginTime = begin, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            speck.BeginAnimation(Canvas.LeftProperty, To(96 + random.NextDouble() * 30, 74));
            speck.BeginAnimation(Canvas.TopProperty, To(48 + random.NextDouble() * 36, 74));
            speck.BeginAnimation(OpacityProperty, To(1, 0.15));
        }
    }
}
