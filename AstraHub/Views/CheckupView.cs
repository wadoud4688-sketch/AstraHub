using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Contrôle technique du PC (hub Entretien) : cinq points lus sans rien modifier — écran sur la bonne prise, fréquence,
/// mémoire à sa vitesse prévue, liaison PCIe de la carte graphique, santé des disques — avec la marche à suivre.
/// </summary>
public sealed class CheckupView : UserControl
{
    private readonly MediaHero _hero = new("Entretien");
    private readonly StackPanel _rows = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly Button _run;
    private readonly TextBlock _runText;
    private readonly TextBlock _score = new() { FontSize = 44, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Text = "…" };
    private readonly TextBlock _scoreSub = Dim("contrôle en cours", 12).Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; });
    private bool _busy;
    private DateTime _last;

    public CheckupView()
    {
        _hero.Title.Text = "Contrôle technique";
        _hero.Desc.Text = "Cinq réglages qui coûtent souvent des images sans qu'on le voie. Tout est lu sans rien modifier : une correction ne se fait que sur votre clic.";
        _run = Button("", "Relancer le contrôle", "PrimaryButton", async () => await RunAsync(), out _runText);
        _run.Padding = new Thickness(14, 8, 16, 8);
        _hero.Buttons.Children.Add(_run);
        _score.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        _hero.Right.Child = new Grid { Children = { new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 28, 0),
            Children = { _score, _scoreSub } } } };

        var foot = Dim("AstraHub ne touche jamais au BIOS ni au matériel : pour EXPO / XMP, le câble de l'écran ou le port de la carte graphique, la marche à suivre est indiquée.", 11.2);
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
            var results = await Task.Run(Checkup.Run);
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
        int issues = results.Count(r => r.Level > 0), checkedCount = results.Count(r => r.Level >= 0);
        _score.Text = $"{results.Count(r => r.Level == 0)}/{checkedCount}";
        _score.SetResourceReference(TextBlock.ForegroundProperty, issues == 0 ? "Good" : results.Any(r => r.Level == 2) ? "Bad" : "Warn");
        _scoreSub.Text = issues == 0 ? "tout est en ordre" : issues == 1 ? "1 point à revoir" : $"{issues} points à revoir";
        _hero.SetMeta(new (string, string?, string?)[] { ("Contrôlé à", DateTime.Now.ToString("HH:mm"), null) });
        _rows.Children.Clear();
        // Problèmes d'abord, puis points à revoir, en ordre, sans objet.
        foreach (var r in results.OrderBy(r => r.Level switch { 2 => 0, 1 => 1, 0 => 2, _ => 3 }))
            _rows.Children.Add(Row(r));
    }

    private Border Row(CheckResult r)
    {
        string key = r.Level switch { 0 => "Good", 1 => "Warn", 2 => "Bad", _ => "TextDim" };
        string pill = r.Level switch { 0 => "EN ORDRE", 1 => "À REVOIR", 2 => "PROBLÈME", _ => r.Value == "—" ? "NON VÉRIFIABLE" : "SANS OBJET" };

        var dot = new Ellipse { Width = 40, Height = 40, Opacity = 0.16 };
        dot.SetResourceReference(Shape.FillProperty, key);
        var glyph = Glyph(r.Glyph, 17);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.SetResourceReference(TextBlock.ForegroundProperty, key);
        var icon = new Grid { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 14, 0), Children = { dot, glyph } };

        var title = new TextBlock { Text = r.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var value = new TextBlock { Text = r.Value, FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        value.SetResourceReference(TextBlock.ForegroundProperty, r.Level < 0 ? "TextDim" : r.Level == 0 ? "Text" : key);
        var pillText = new TextBlock { Text = pill, FontSize = 10, FontWeight = FontWeights.Bold };
        pillText.SetResourceReference(TextBlock.ForegroundProperty, key);
        var pillBox = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = pillText };
        pillBox.SetResourceReference(Border.BackgroundProperty, "Raise2");
        var head = new DockPanel();
        DockPanel.SetDock(pillBox, Dock.Right);
        DockPanel.SetDock(value, Dock.Right);
        head.Children.Add(pillBox);
        head.Children.Add(value);
        head.Children.Add(title);

        var detail = Dim(r.Detail, 12);
        detail.Margin = new Thickness(0, 5, 0, 0);
        detail.LineHeight = 18;
        var body = new StackPanel { Children = { head, detail } };
        if (r.Fix != null && r.Apply != null)
        {
            Button? fix = null;
            fix = MediaHero.SmallButton("", r.Fix, async () =>
            {
                fix!.IsEnabled = false;
                string message = await Task.Run(r.Apply);
                App.Toast(message);
                await RunAsync();
            }, out _);
            fix.HorizontalAlignment = HorizontalAlignment.Left;
            fix.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(fix);
        }
        var row = new DockPanel { Children = { icon, body } };
        DockPanel.SetDock(icon, Dock.Left);
        return new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 10), Child = row };
    }
}
