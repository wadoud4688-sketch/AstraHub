using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using Microsoft.Win32;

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
    public string AutoIcon => Excluded ? "" : "";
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

public partial class SavesView : UserControl
{
    private List<SaveRow> _rows = new();
    private bool _loading, _scanning;

    public SavesView()
    {
        InitializeComponent();
        _loading = true;
        AutoToggle.IsChecked = App.Settings.Saves.Auto;
        ListToggle.IsChecked = App.Settings.Saves.UseList;
        foreach (int k in new[] { 3, 5, 10, 20, 50 }) KeepCombo.Items.Add(k);
        KeepCombo.SelectedItem = KeepCombo.Items.Contains(App.Settings.Saves.Keep) ? App.Settings.Saves.Keep : 10;
        FolderText.Text = SaveBackup.Folder;
        FolderText.ToolTip = SaveBackup.Folder;
        _loading = false;
        this.Bind<Action<string>>(h => SaveBackup.Changed += h, h => SaveBackup.Changed -= h, key => Dispatcher.BeginInvoke(async () => await RefreshRow(key)));
        IsVisibleChanged += async (_, _) => { if (IsVisible) await ScanAsync(); };
    }

    /// <summary>Jeux de la bibliothèque (non masqués) et jeux d'émulateurs, avec l'emplacement de leurs sauvegardes.</summary>
    private async Task ScanAsync()
    {
        if (_scanning) return;
        _scanning = true;
        SubText.Text = "Recherche des sauvegardes…";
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
            await Task.Run(() => Parallel.ForEach(rows, new ParallelOptions { MaxDegreeOfParallelism = 4 }, r => { try { r.Read(); } catch (Exception e) { Log.Error("Sauvegardes de " + r.Name, e); } }));
            _rows = rows.OrderByDescending(r => App.Play.LastPlayed(r.Target.Key) ?? DateTime.MinValue).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            Show();
        }
        catch (Exception e) { Log.Error("Onglet Sauvegardes", e); SubText.Text = "Recherche impossible : " + e.Message; }
        finally { _scanning = false; }
    }

    private void Show()
    {
        string q = SearchBox.Text.Trim();
        bool found = FilterFound.IsChecked == true;
        // Un jeu dont les sauvegardes ont disparu mais dont une archive existe reste visible : c'est là qu'on en a besoin.
        var rows = _rows.Where(r => (r.Found || r.HasVersions) == found && (q.Length == 0 || r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToList();
        List.ItemsSource = rows;
        int safe = _rows.Count(r => r.HasVersions), known = _rows.Count(r => r.Found);
        var (_, bytes) = SaveBackup.Totals();
        SubText.Text = known == 0 ? "Aucune sauvegarde trouvée pour l'instant." : $"{known} jeu{(known > 1 ? "x" : "")} avec des sauvegardes, {safe} à l'abri" + (bytes > 0 ? $" · {Fmt.Bytes(bytes)} d'archives" : "");
        EmptyText.Text = found ? "Rien ici." : "Toutes les sauvegardes connues ont été trouvées.";
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RefreshRow(string key)
    {
        if (_rows.FirstOrDefault(r => r.Target.Key == key) is not { } row) return;
        await Task.Run(row.Read);
        row.Notify();
        Show();
    }

    private static SaveRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as SaveRow;

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        row.Idle = false;
        var result = await Task.Run(() => SaveBackup.Backup(row.Target, "manuel"));
        row.Idle = true;
        App.Toast(result.Message, result.Outcome == SaveOutcome.Failed);
    }

    private async void All_Click(object sender, RoutedEventArgs e)
    {
        AllButton.IsEnabled = false;
        int saved = 0, same = 0;
        var failed = new List<string>();
        foreach (var row in _rows.Where(r => r.Found && !r.Excluded).ToList())
        {
            AllText.Text = row.Name.Length > 24 ? row.Name[..24] + "…" : row.Name;
            var r = await Task.Run(() => SaveBackup.Backup(row.Target, "manuel"));
            if (r.Outcome == SaveOutcome.Saved) saved++; else if (r.Outcome == SaveOutcome.Unchanged) same++; else if (r.Outcome == SaveOutcome.Failed) failed.Add(r.Message);
        }
        AllText.Text = "Tout sauvegarder";
        AllButton.IsEnabled = true;
        App.Toast($"{saved} jeu{(saved > 1 ? "x" : "")} mis à l'abri, {same} déjà à jour." + (failed.Count > 0 ? $" {failed.Count} échec(s) : {failed[0]}" : ""), failed.Count > 0);
    }

    private void Versions_Click(object sender, RoutedEventArgs e) { if (RowOf(sender) is { } row) row.Open = !row.Open; }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SaveRow.VersionRow v) return;
        if (!Dialogs.Confirm("Remettre cette sauvegarde en place ?", RestoreWarning(v.Row.Target, v.Version, v.Row.Shared), "Remettre en place")) return;
        var result = await Task.Run(() => SaveBackup.Restore(v.Row.Target, v.Version));
        App.Toast(result.Message, result.Outcome == SaveOutcome.Failed);
    }

    public static string RestoreWarning(SaveTarget t, SaveVersion v, bool shared) =>
        $"{t.Name} reprendra ses sauvegardes du {v.Created:dddd d MMMM à HH:mm}. L'état actuel est d'abord gardé comme une version de plus : vous pourrez revenir en arrière."
        + (shared ? "\n\nAttention : c'est une carte mémoire commune. Les autres jeux qui l'utilisent reviendront aussi à cette date." : "")
        + (t.Game?.Source == GameSource.Steam ? "\n\nSi Steam Cloud signale un conflit au lancement, choisissez les fichiers locaux." : "");

    private async void Choose_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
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

    private void Exclude_Click(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row) return;
        if (!App.Settings.Saves.Excluded.Remove(row.Target.Key)) App.Settings.Saves.Excluded.Add(row.Target.Key);
        App.SaveSettings();
        row.Notify();
    }

    private void Auto_Click(object sender, RoutedEventArgs e) { App.Settings.Saves.Auto = AutoToggle.IsChecked == true; App.SaveSettings(); }

    private async void List_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.Saves.UseList = ListToggle.IsChecked == true;
        App.SaveSettings();
        await ScanAsync();
    }

    private void Keep_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || KeepCombo.SelectedItem is not int k) return;
        App.Settings.Saves.Keep = k;
        App.SaveSettings();
    }

    private async void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Où garder les sauvegardes ? (un autre disque protège aussi d'une panne)", InitialDirectory = Directory.Exists(SaveBackup.Folder) ? SaveBackup.Folder : "" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        App.Settings.Saves.Folder = Path.GetPathRoot(dlg.FolderName) == dlg.FolderName ? Path.Combine(dlg.FolderName, "AstraHub Sauvegardes") : dlg.FolderName;
        App.SaveSettings();
        FolderText.Text = SaveBackup.Folder;
        FolderText.ToolTip = SaveBackup.Folder;
        App.Toast("Les prochaines sauvegardes iront là. Les archives déjà faites restent dans l'ancien dossier.");
        await ScanAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(SaveBackup.Folder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{SaveBackup.Folder}\"") { UseShellExecute = true }); }
        catch (Exception ex) { App.Toast("Dossier inaccessible : " + ex.Message, true); }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => Show();
    private void Filter_Click(object sender, RoutedEventArgs e) => Show();
}
