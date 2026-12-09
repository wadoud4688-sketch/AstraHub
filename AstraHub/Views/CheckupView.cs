using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Contrôle technique du PC (hub Entretien) : une quarantaine de points, de l'écran au registre de Windows et aux journaux
/// des 30 derniers jours, regroupés par famille. Tout est lu sans rien modifier ; une correction ne se fait que sur un clic,
/// et celles qui passent par le registre s'annulent d'un clic (valeurs d'origine gardées).
/// </summary>
public sealed class CheckupView : UserControl
{
    private readonly MediaHero _hero = new("Entretien");
    private readonly StackPanel _rows = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly Button _run;
    private readonly TextBlock _runText;
    private readonly ToggleButton _onlyIssues;
    private readonly TextBlock _score = new() { FontSize = 44, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Text = "…" };
    private readonly TextBlock _scoreSub = Dim("contrôle en cours", 12).Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; });
    private readonly HashSet<string> _open = new();
    private List<CheckResult> _results = new();
    private bool _busy;
    private DateTime _last;

    public CheckupView()
    {
        _hero.Title.Text = "Contrôle technique";
        _hero.Desc.Text = "Près de 70 points, du matériel jusqu'au registre de Windows, pour jouer comme pour travailler. Tout est lu sans rien modifier : une correction ne se fait que sur votre clic.";
        _run = Button("", "Relancer le contrôle", "PrimaryButton", async () => await RunAsync(), out _runText);
        _run.Padding = new Thickness(14, 8, 16, 8);
        _onlyIssues = new ToggleButton { Content = "Seulement les points à revoir", Style = Res<Style>("Chip"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _onlyIssues.Click += (_, _) => Show(_results);
        _hero.Buttons.Children.Add(_run);
        _hero.Buttons.Children.Add(_onlyIssues);
        _score.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _hero.Right.Child = new Grid { Children = { new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 28, 0),
            Children = { _score, _scoreSub } } } };

        var foot = Dim("AstraHub ne touche jamais au BIOS ni au matériel : pour EXPO / XMP, Secure Boot, le câble de l'écran ou le port de la carte graphique, la marche à suivre est indiquée. "
            + "Les corrections du registre gardent les valeurs d'origine et s'annulent ici même.", 11.2);
        foot.Margin = new Thickness(2, 2, 0, 0);
        var page = new StackPanel { Margin = new Thickness(0, 0, 10, 16), Children = { _hero, _rows, foot } };
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        IsVisibleChanged += async (_, _) => { if (IsVisible && DateTime.Now - _last > TimeSpan.FromMinutes(2)) await RunAsync(); };
    }

    public async Task RunAsync()
    {
        if (_busy) return;
        _busy = true;
        _run.IsEnabled = false;
        _runText.Text = "Contrôle en cours…";
        try
        {
            var games = App.Library.Games.ToList();
            bool boost = App.Boost.IsActive;
            // Température du processeur : module AMD lancé le temps du contrôle s'il ne tournait pas déjà (jeu, incrustation).
            double? cpuTemp = null;
            string cpuStatus = "";
            try
            {
                bool wasRunning = CpuTemp.Running;
                if (!wasRunning) CpuTemp.Start();
                for (int i = 0; i < 40 && CpuTemp.Running && CpuTemp.Value == null; i++) await Task.Delay(100);
                cpuTemp = CpuTemp.Value;
                cpuStatus = CpuTemp.Status;
                if (!wasRunning && CpuTemp.Running) CpuTemp.Stop();
            }
            catch (Exception e) { Log.Error("Contrôle / température du processeur", e); }
            string playing = App.Play.Current;
            var results = await Task.Run(() => Checkup.Run(games, boost, cpuTemp, cpuStatus, playing));
            _last = DateTime.Now;
            Show(results);
        }
        catch (Exception e) { Log.Error("Contrôle technique", e); }
        finally
        {
            _busy = false;
            _run.IsEnabled = true;
            _runText.Text = "Relancer le contrôle";
        }
    }

    public void Show(List<CheckResult> results)
    {
        _results = results;
        _hero.Desc.Text = $"{results.Count} points, du matériel jusqu'au registre de Windows, pour jouer comme pour travailler. Tout est lu sans rien modifier : une correction ne se fait que sur votre clic.";
        int issues = results.Count(r => r.Level > 0), checkedCount = results.Count(r => r.Level >= 0);
        _score.Text = $"{results.Count(r => r.Level == 0)}/{checkedCount}";
        _score.SetResourceReference(TextBlock.ForegroundProperty, issues == 0 ? "Good" : results.Any(r => r.Level == 2) ? "Bad" : "Warn");
        int bad = results.Count(r => r.Level == 2);
        _scoreSub.Text = issues == 0 ? "tout est en ordre" : (issues == 1 ? "1 point à revoir" : $"{issues} points à revoir") + (bad > 0 ? $"\ndont {bad} problème{(bad > 1 ? "s" : "")}" : "");
        _hero.SetMeta(new (string, string?, string?)[] { ("Contrôlé à", (_last == default ? DateTime.Now : _last).ToString("HH:mm"), null), ("Points", results.Count.ToString(), null) });
        _rows.Children.Clear();
        bool only = _onlyIssues.IsChecked == true;
        var order = Checkup.Categories.ToList();
        foreach (var group in results.GroupBy(r => r.Category).OrderBy(g => order.IndexOf(g.Key) is int i && i >= 0 ? i : 99))
        {
            var shown = group.Where(r => !only || r.Level > 0).OrderBy(r => r.Level switch { 2 => 0, 1 => 1, 0 => 2, _ => 3 }).ToList();
            if (shown.Count == 0) continue;
            _rows.Children.Add(Section(group.Key, group.ToList()));
            foreach (var r in shown) _rows.Children.Add(Row(r));
        }
        if (_rows.Children.Count == 0)
        {
            var none = Dim("Aucun point à revoir : tout est en ordre.", 13);
            none.Margin = new Thickness(4, 10, 0, 16);
            _rows.Children.Add(none);
        }
    }

    /// <summary>Titre d'une famille, avec son bilan.</summary>
    private static DockPanel Section(string name, List<CheckResult> items)
    {
        int bad = items.Count(r => r.Level == 2), warn = items.Count(r => r.Level == 1), ok = items.Count(r => r.Level == 0);
        string key = bad > 0 ? "Bad" : warn > 0 ? "Warn" : "Good";
        string text = bad + warn == 0 ? (ok > 0 ? "tout est en ordre" : "rien à vérifier") : string.Join(" · ", new[]
            { bad > 0 ? $"{bad} problème{(bad > 1 ? "s" : "")}" : "", warn > 0 ? $"{warn} à revoir" : "" }.Where(s => s.Length > 0));
        var summary = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom };
        summary.SetResourceReference(TextBlock.ForegroundProperty, key);
        var title = new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.Bold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var head = new DockPanel { Margin = new Thickness(2, 12, 4, 8), LastChildFill = false };
        DockPanel.SetDock(summary, Dock.Right);
        head.Children.Add(summary);
        head.Children.Add(title);
        return head;
    }

    private Border Row(CheckResult r)
    {
        string key = r.Level switch { 0 => "Good", 1 => "Warn", 2 => "Bad", _ => "TextDim" };
        string pill = r.Level switch { 0 => "EN ORDRE", 1 => "À REVOIR", 2 => "PROBLÈME", _ => r.Value is "—" or "Admin requis" ? "NON VÉRIFIABLE" : "SANS OBJET" };
        bool open = r.Level > 0 || _open.Contains(r.Id);

        var dot = new Ellipse { Width = 34, Height = 34, Opacity = 0.16 };
        dot.SetResourceReference(Shape.FillProperty, key);
        var glyph = Glyph(r.Glyph, 15);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.SetResourceReference(TextBlock.ForegroundProperty, key);
        var icon = new Grid { Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0), Children = { dot, glyph } };

        var title = new TextBlock { Text = r.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var value = new TextBlock { Text = r.Value, FontSize = 12.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        value.SetResourceReference(TextBlock.ForegroundProperty, r.Level < 0 ? "TextDim" : r.Level == 0 ? "Text" : key);
        var pillText = new TextBlock { Text = pill, FontSize = 9.5, FontWeight = FontWeights.Bold };
        pillText.SetResourceReference(TextBlock.ForegroundProperty, key);
        var pillBox = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = pillText };
        pillBox.SetResourceReference(Border.BackgroundProperty, "Raise2");
        var chevron = Glyph(open ? "" : "", 10);
        chevron.Margin = new Thickness(10, 0, 0, 0);
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var head = new DockPanel { MinHeight = 34 };
        foreach (var e in new UIElement[] { chevron, pillBox, value }) { DockPanel.SetDock(e, Dock.Right); head.Children.Add(e); }
        head.Children.Add(title);

        var detail = Dim(r.Detail, 12);
        detail.Margin = new Thickness(0, 2, 0, 0);
        detail.LineHeight = 18;
        var more = new StackPanel { Children = { detail }, Visibility = open ? Visibility.Visible : Visibility.Collapsed };
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (r.Fix != null && r.Apply != null) buttons.Children.Add(Action("", r.Fix, r.Apply));
        if (r.UndoLabel != null && r.Undo != null) buttons.Children.Add(Action("", r.UndoLabel, r.Undo));
        if (buttons.Children.Count > 0) more.Children.Add(buttons);

        var body = new StackPanel { Children = { head, more } };
        var row = new DockPanel { Children = { icon, body } };
        DockPanel.SetDock(icon, Dock.Left);
        var card = new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(14, 10, 16, 10), Margin = new Thickness(0, 0, 0, 8), Child = row, Cursor = Cursors.Hand };
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindButton(d)) return;
            bool show = more.Visibility != Visibility.Visible;
            more.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            chevron.Text = show ? "" : "";
            if (show) _open.Add(r.Id); else _open.Remove(r.Id);
        };
        return card;
    }

    private static bool FindButton(DependencyObject d)
    {
        for (var x = d; x != null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is ButtonBase) return true;
        return false;
    }

    private Button Action(string glyph, string text, Func<string> act)
    {
        Button? b = null;
        b = MediaHero.SmallButton(glyph, text, async () =>
        {
            b!.IsEnabled = false;
            string message;
            try { message = await Task.Run(act); }
            catch (Exception e) { Log.Error("Contrôle / " + text, e); message = "Échec : " + e.Message; }
            App.Toast(message);
            await RunAsync();
        }, out _);
        b.Margin = new Thickness(0, 0, 8, 0);
        return b;
    }
}
