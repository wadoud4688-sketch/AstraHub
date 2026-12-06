using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Controls;

/// <summary>
/// Carte « Effet mesuré » des pages Super Boost et Latency : ce que le mode change vraiment, en FPS, 1 % low et
/// latence (ms). Deux sources : les parties du journal (même jeu, avec et sans le mode, comparées automatiquement),
/// et un test précis à la demande (même scène, 40 s sans puis 40 s avec, le mode remis comme avant ensuite).
/// </summary>
public sealed class PerfCompare : Border
{
    private readonly string _key, _name;
    private readonly Func<PerfReport, bool> _flag;
    private readonly Func<bool> _isOn;
    private readonly Func<bool, Task> _set;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _head = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBlock _status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _test, _cancel;
    private CancellationTokenSource? _run;

    /// <param name="key">« boost » ou « latency ».</param>
    /// <param name="name">Nom affiché : « Super Boost », « mode Latency ».</param>
    /// <param name="flag">Le mode était-il actif pendant cette partie ?</param>
    /// <param name="set">Active (true) ou désactive (false) le mode.</param>
    public PerfCompare(string key, string name, Func<PerfReport, bool> flag, Func<bool> isOn, Func<bool, Task> set)
    {
        _key = key; _name = name; _flag = flag; _isOn = isOn; _set = set;
        Style = (Style)Application.Current.FindResource("CardBorder");
        TextElement.SetForeground(this, Res("Text"));
        Margin = new Thickness(0, 16, 0, 0);
        _test = new Button { Content = "Test précis (≈ 2 min)", Style = (Style)Application.Current.FindResource("GhostButton"), Padding = new Thickness(12, 5, 12, 5), HorizontalAlignment = HorizontalAlignment.Left };
        _cancel = new Button { Content = "Arrêter", Style = (Style)Application.Current.FindResource("GhostButton"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        _test.Click += async (_, _) => await RunTest();
        _cancel.Click += (_, _) => _run?.Cancel();

        var title = new TextBlock { Text = $"Effet mesuré du {name}", Style = (Style)Application.Current.FindResource("H2") };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(_test);
        buttons.Children.Add(_cancel);
        var stack = new StackPanel();
        stack.Children.Add(title);
        stack.Children.Add(_head);
        stack.Children.Add(_rows);
        stack.Children.Add(buttons);
        stack.Children.Add(_status);
        Child = stack;
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
        // Abonné seulement à l'écran : les pages sont recréées à chaque changement de thème, l'ancienne ne doit pas rester en mémoire.
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(() => { if (IsVisible) Refresh(); }));
    }

    private static Brush Res(string k) => (Brush)Application.Current.FindResource(k);

    public void Refresh()
    {
        _rows.Children.Clear();
        // Dernier test précis.
        var test = App.Settings.Stats.Tests.LastOrDefault(t => t.What == _key);
        if (test is { Off: not null, On: not null })
            _rows.Children.Add(Row($"Test du {test.Date:d MMM à HH:mm} · {test.Game}", test.Off, test.On, highlight: true));

        // Parties du journal : par jeu, moyenne pondérée par la durée mesurée, avec et sans le mode.
        var games = App.Play.Sessions.Where(s => s.Perf is { Minutes: >= 3 }).GroupBy(s => s.Key)
            .Select(g => (Name: g.Last().Name, Off: Avg(g.Where(s => !_flag(s.Perf!)).Select(s => s.Perf!)), On: Avg(g.Where(s => _flag(s.Perf!)).Select(s => s.Perf!)), Last: g.Max(s => s.Start)))
            .Where(g => g.Off != null && g.On != null).OrderByDescending(g => g.Last).Take(4).ToList();
        foreach (var g in games) _rows.Children.Add(Row(g.Name, g.Off!, g.On!, highlight: false));

        if (games.Count == 0 && test == null)
            _head.Text = $"Jouez une partie avec et une sans le {_name} : AstraHub compare tout seul les FPS, le 1 % low et la latence du même jeu. " +
                         "Ou lancez le test précis pendant une partie.";
        else
        {
            var all = games.Select(g => (g.Off!, g.On!)).ToList();
            if (test is { Off: not null, On: not null }) all.Insert(0, (test.Off, test.On));
            double fps = all.Average(p => Pct(p.Item2.Fps, p.Item1.Fps));
            var lat = all.Where(p => p.Item1.LatencyMs > 0 && p.Item2.LatencyMs > 0).Select(p => p.Item2.LatencyMs - p.Item1.LatencyMs).ToList();
            _head.Text = $"En moyenne avec le {_name} : {Signed(fps, "%")} de FPS" + (lat.Count > 0 ? $", {Signed(lat.Average(), "ms", 1)} de latence." : ".");
        }
        _head.Foreground = Res("TextDim");
    }

    private static PerfReport? Avg(IEnumerable<PerfReport> list)
    {
        PerfReport? acc = null;
        foreach (var p in list) acc = PerfReport.Merge(acc, p);
        return acc;
    }

    private static double Pct(double now, double before) => before > 0 ? (now - before) / before * 100 : 0;
    private static string Signed(double v, string unit, int dec = 0) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString(dec == 0 ? "0" : "0.0") + " " + unit;

    private UIElement Row(string title, PerfReport off, PerfReport on, bool highlight)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        var name = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4), Foreground = Res(highlight ? "Accent2" : "Text") };
        Grid.SetColumnSpan(name, 3);
        grid.Children.Add(name);
        void Cell(int col, string label, string before, string after, string delta, bool good)
        {
            var c = new StackPanel();
            c.Children.Add(new TextBlock { Text = label, FontSize = 10.5, Foreground = Res("TextDim") });
            c.Children.Add(new TextBlock { Text = $"{before} → {after}", FontWeight = FontWeights.SemiBold });
            c.Children.Add(new TextBlock { Text = delta, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Res(delta == "=" ? "TextDim" : good ? "Good" : "Bad") });
            Grid.SetRow(c, 1); Grid.SetColumn(c, col);
            grid.Children.Add(c);
        }
        double f = Pct(on.Fps, off.Fps), l1 = Pct(on.Low1, off.Low1);
        Cell(0, "FPS moyens", $"{off.Fps:0}", $"{on.Fps:0}", Math.Abs(f) < 1 ? "=" : Signed(f, "%"), f > 0);
        Cell(1, "1 % low", $"{off.Low1:0}", $"{on.Low1:0}", Math.Abs(l1) < 1 ? "=" : Signed(l1, "%"), l1 > 0);
        if (off.LatencyMs > 0 && on.LatencyMs > 0)
        {
            double d = on.LatencyMs - off.LatencyMs;
            Cell(2, "Latence", $"{off.LatencyMs:0.0}", $"{on.LatencyMs:0.0} ms", Math.Abs(d) < 0.1 ? "=" : Signed(d, "ms", 1), d < 0);
        }
        else Cell(2, "Latence", "—", "—", "non mesurable ici", true);
        return grid;
    }

    /// <summary>Test précis : 40 s dans l'état « sans », bascule, 40 s « avec », puis le mode est remis comme avant.</summary>
    private async Task RunTest()
    {
        if (_run != null) return;
        if (App.Perf.Problem.Length > 0) { _status.Text = App.Perf.Problem; return; }
        if (!Dialogs.Confirm($"Test précis du {_name}",
            $"Lancez le test, puis revenez dans votre jeu et jouez normalement au même endroit pendant environ 2 minutes : " +
            $"40 s sans le {_name}, puis 40 s avec. Le {_name} est ensuite remis comme avant. " +
            (_key == "latency" ? "L'écran peut clignoter une fois si le mode change sa fréquence." : "Des applications de fond peuvent être mises en pause pendant la phase « avec »."),
            "Lancer le test")) return;
        bool before = _isOn();
        _run = new CancellationTokenSource();
        var ct = _run.Token;
        _test.IsEnabled = false; _cancel.Visibility = Visibility.Visible;
        string game = "";
        try
        {
            if (before) { _status.Text = $"Désactivation du {_name}…"; await _set(false); }
            for (int i = 10; i > 0; i--) { _status.Text = $"Retournez dans le jeu : début de la mesure dans {i} s…"; await Task.Delay(1000, ct); }
            var off = await App.Perf.MeasureAsync(40, s => Dispatcher.BeginInvoke(() => _status.Text = $"Mesure sans le {_name} : {s}/40 s"), ct);
            if (off == null) { _status.Text = ct.IsCancellationRequested ? "Test arrêté." : "Aucun jeu n'affichait d'images : lancez une partie, puis recommencez."; return; }
            try { game = App.Perf.Last?.Pid is int pid and > 0 ? System.Diagnostics.Process.GetProcessById(pid).ProcessName : ""; } catch { }
            _status.Text = $"Activation du {_name}…";
            await _set(true);
            await Task.Delay(4000, ct);   // le temps que les réglages prennent effet
            var on = await App.Perf.MeasureAsync(40, s => Dispatcher.BeginInvoke(() => _status.Text = $"Mesure avec le {_name} : {s}/40 s"), ct);
            if (on == null) { _status.Text = ct.IsCancellationRequested ? "Test arrêté." : "Le jeu n'affichait plus d'images : test incomplet."; return; }
            var tests = App.Settings.Stats.Tests;
            tests.Add(new PerfTest { What = _key, Game = game.Length > 0 ? game : "Jeu", Date = DateTime.Now, Off = off, On = on });
            if (tests.Count > 20) tests.RemoveRange(0, tests.Count - 20);
            App.SaveSettings();
            Log.Info($"Test {_name} ({game}) : {off.Fps:0} → {on.Fps:0} FPS, 1 % low {off.Low1:0} → {on.Low1:0}, latence {off.LatencyMs:0.0} → {on.LatencyMs:0.0} ms");
            _status.Text = "Test terminé.";
            App.Tray.Notify($"Test du {_name}", $"{off.Fps:0} → {on.Fps:0} FPS" + (off.LatencyMs > 0 && on.LatencyMs > 0 ? $", latence {off.LatencyMs:0.0} → {on.LatencyMs:0.0} ms" : ""));
        }
        catch (OperationCanceledException) { _status.Text = "Test arrêté."; }
        catch (Exception e) { _status.Text = "Test interrompu : " + e.Message; Log.Error("Test " + _name, e); }
        finally
        {
            // Le mode est remis exactement comme avant le test.
            try { if (_isOn() != before) await _set(before); } catch (Exception e) { Log.Error("Test / remise en état", e); }
            _run.Dispose(); _run = null;
            _test.IsEnabled = true; _cancel.Visibility = Visibility.Collapsed;
            Refresh();
        }
    }
}
