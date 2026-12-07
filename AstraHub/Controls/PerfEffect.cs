using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Controls;

/// <summary>
/// Effet mesuré du Super Boost ou de Latency : ce que le mode change vraiment, en FPS, 1 % low et latence (ms).
/// Deux sources : les parties du journal (même jeu, avec et sans le mode, comparées automatiquement), et un test
/// précis à la demande (même scène, 40 s sans puis 40 s avec, le mode remis comme avant ensuite).
/// </summary>
public sealed class PerfEffect
{
    public sealed record Pair(string Name, PerfReport Off, PerfReport On);

    /// <summary>Comparaisons (le test précis en premier) et nombre de parties mesurées avec et sans le mode.</summary>
    public sealed record Summary(List<Pair> Pairs, PerfTest? Test, int With, int Without, PerfReport? AllWith)
    {
        public double? FpsGain => Pairs.Count == 0 ? null : Pairs.Average(p => Pct(p.On.Fps, p.Off.Fps));
        public double? LowGain => Pairs.Count == 0 ? null : Pairs.Average(p => Pct(p.On.Low1, p.Off.Low1));
        public double? LatencyDelta => Pairs.Where(p => p.Off.LatencyMs > 0 && p.On.LatencyMs > 0).Select(p => p.On.LatencyMs - p.Off.LatencyMs) is var l && l.Any() ? l.Average() : null;
    }

    private readonly string _key, _name;
    private readonly Func<PerfReport, bool> _flag;
    private readonly Func<bool> _isOn;
    private readonly Func<bool, Task> _set;
    private CancellationTokenSource? _run;

    /// <param name="key">« boost » ou « latency ».</param>
    /// <param name="name">Nom affiché : « Super Boost », « mode Latency ».</param>
    /// <param name="flag">Le mode était-il actif pendant cette partie ?</param>
    /// <param name="set">Active (true) ou désactive (false) le mode.</param>
    public PerfEffect(string key, string name, Func<PerfReport, bool> flag, Func<bool> isOn, Func<bool, Task> set)
    {
        _key = key; _name = name; _flag = flag; _isOn = isOn; _set = set;
    }

    public bool Running => _run != null;
    public void Cancel() => _run?.Cancel();

    public static double Pct(double now, double before) => before > 0 ? (now - before) / before * 100 : 0;
    public static string Signed(double v, string unit, int dec = 0) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString(dec == 0 ? "0" : "0.0") + " " + unit;

    public Summary Compute()
    {
        var pairs = new List<Pair>();
        var test = App.Settings.Stats.Tests.LastOrDefault(t => t.What == _key);
        if (test is { Off: not null, On: not null }) pairs.Add(new Pair($"Test du {test.Date:d MMM à HH:mm} · {test.Game}", test.Off, test.On));
        else test = null;

        // Parties du journal : par jeu, moyenne pondérée par la durée mesurée, avec et sans le mode.
        var measured = App.Play.Sessions.Where(s => s.Perf is { Minutes: >= 3 }).ToList();
        pairs.AddRange(measured.GroupBy(s => s.Key)
            .Select(g => (Name: g.Last().Name, Off: Avg(g.Where(s => !_flag(s.Perf!)).Select(s => s.Perf!)), On: Avg(g.Where(s => _flag(s.Perf!)).Select(s => s.Perf!)), Last: g.Max(s => s.Start)))
            .Where(g => g.Off != null && g.On != null).OrderByDescending(g => g.Last).Take(4)
            .Select(g => new Pair(g.Name, g.Off!, g.On!)));
        int with = measured.Count(s => _flag(s.Perf!));
        return new Summary(pairs, test, with, measured.Count - with, Avg(measured.Where(s => _flag(s.Perf!)).Select(s => s.Perf!)));
    }

    private static PerfReport? Avg(IEnumerable<PerfReport> list)
    {
        PerfReport? acc = null;
        foreach (var p in list) acc = PerfReport.Merge(acc, p);
        return acc;
    }

    /// <summary>Test précis : 40 s dans l'état « sans », bascule, 40 s « avec », puis le mode est remis comme avant.</summary>
    /// <returns>false si le test n'a pas démarré.</returns>
    public async Task<bool> RunTest(Action<string> status)
    {
        if (_run != null) return false;
        if (App.Perf.Problem.Length > 0) { status(App.Perf.Problem); return false; }
        if (!Dialogs.Confirm($"Test précis du {_name}",
            $"Lancez le test, puis revenez dans votre jeu et jouez normalement au même endroit pendant environ 2 minutes : " +
            $"40 s sans le {_name}, puis 40 s avec. Le {_name} est ensuite remis comme avant. " +
            (_key == "latency" ? "L'écran peut clignoter une fois si le mode change sa fréquence." : "Des applications de fond peuvent être mises en pause pendant la phase « avec »."),
            "Lancer le test")) return false;
        bool before = _isOn();
        _run = new CancellationTokenSource();
        var ct = _run.Token;
        var ui = System.Windows.Application.Current.Dispatcher;
        void Say(string s) => ui.BeginInvoke(() => status(s));
        string game = "";
        try
        {
            if (before) { status($"Désactivation du {_name}…"); await _set(false); }
            for (int i = 10; i > 0; i--) { status($"Retournez dans le jeu : début de la mesure dans {i} s…"); await Task.Delay(1000, ct); }
            var off = await App.Perf.MeasureAsync(40, s => Say($"Mesure sans le {_name} : {s}/40 s"), ct);
            if (off == null) { status(ct.IsCancellationRequested ? "Test arrêté." : "Aucun jeu n'affichait d'images : lancez une partie, puis recommencez."); return true; }
            try { game = App.Perf.Last?.Pid is int pid and > 0 ? System.Diagnostics.Process.GetProcessById(pid).ProcessName : ""; } catch { }
            status($"Activation du {_name}…");
            await _set(true);
            await Task.Delay(4000, ct);   // le temps que les réglages prennent effet
            var on = await App.Perf.MeasureAsync(40, s => Say($"Mesure avec le {_name} : {s}/40 s"), ct);
            if (on == null) { status(ct.IsCancellationRequested ? "Test arrêté." : "Le jeu n'affichait plus d'images : test incomplet."); return true; }
            var tests = App.Settings.Stats.Tests;
            tests.Add(new PerfTest { What = _key, Game = game.Length > 0 ? game : "Jeu", Date = DateTime.Now, Off = off, On = on });
            if (tests.Count > 20) tests.RemoveRange(0, tests.Count - 20);
            App.SaveSettings();
            Log.Info($"Test {_name} ({game}) : {off.Fps:0} → {on.Fps:0} FPS, 1 % low {off.Low1:0} → {on.Low1:0}, latence {off.LatencyMs:0.0} → {on.LatencyMs:0.0} ms");
            status($"Test terminé : {off.Fps:0} → {on.Fps:0} FPS" + (off.LatencyMs > 0 && on.LatencyMs > 0 ? $", latence {off.LatencyMs:0.0} → {on.LatencyMs:0.0} ms." : "."));
            App.Tray.Notify($"Test du {_name}", $"{off.Fps:0} → {on.Fps:0} FPS" + (off.LatencyMs > 0 && on.LatencyMs > 0 ? $", latence {off.LatencyMs:0.0} → {on.LatencyMs:0.0} ms" : ""));
        }
        catch (OperationCanceledException) { status("Test arrêté."); }
        catch (Exception e) { status("Test interrompu : " + e.Message); Log.Error("Test " + _name, e); }
        finally
        {
            // Le mode est remis exactement comme avant le test.
            try { if (_isOn() != before) await _set(before); } catch (Exception e) { Log.Error("Test / remise en état", e); }
            _run.Dispose(); _run = null;
        }
        return true;
    }
}
