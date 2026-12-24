using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Controls;

/// <summary>
/// Effet mesuré du Super Boost ou de Latency : ce que le mode change vraiment, en FPS, 1 % low et latence (ms).
/// Deux sources : les parties du journal (même jeu, avec et sans le mode, mêmes réglages graphiques et même génération
/// d'images, comparées automatiquement), et un test précis à la demande (même scène, 40 s sans puis 40 s avec, le mode
/// remis comme avant ensuite).
/// </summary>
public sealed class PerfEffect
{
    /// <param name="Checked">Mêmes réglages du jeu vérifiés (empreinte connue des deux côtés, ou test précis).</param>
    public sealed record Pair(string Name, PerfReport Off, PerfReport On, bool Checked = false);

    /// <summary>Jeu joué avec et sans le mode dont les parties ne sont pas comparables, et pourquoi (texte court).</summary>
    public sealed record Skip(string Name, string Why);

    /// <summary>Comparaisons (le test précis en premier), jeux écartés et nombre de parties mesurées avec et sans le mode.</summary>
    public sealed record Summary(List<Pair> Pairs, PerfTest? Test, int With, int Without, PerfReport? AllWith, List<Skip> Skipped)
    {
        internal PlaySession? Latest { get; init; }
        public double? FpsGain => Pairs.Count == 0 ? null : Pairs.Average(p => Pct(p.On.Fps, p.Off.Fps));
        public double? LowGain => Pairs.Count == 0 ? null : Pairs.Average(p => Pct(p.On.Low1, p.Off.Low1));
        /// <summary>Écart de latence trop petit pour être sûr : une partie n'est jamais jouée deux fois pareil, et un vrai test au clic varie déjà de 3 ms.</summary>
        internal static bool Unsure(double delta) => Math.Abs(delta) < 3;
        public double? LatencyDelta => Pairs.Where(p => p.Off.FullMs > 0 && p.On.FullMs > 0).Select(p => p.On.FullMs - p.Off.FullMs) is var l && l.Any() ? l.Average() : null;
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
        if (test is { Off: not null, On: not null }) pairs.Add(new Pair($"Test du {test.Date:d MMM à HH:mm} · {test.Game}", test.Off, test.On, Checked: true));
        else test = null;

        // Parties du journal : par jeu et par réglages, moyenne pondérée par la durée mesurée, avec et sans le mode.
        var measured = App.Play.Sessions.Where(s => s.Perf is { Minutes: >= 3 }).ToList();
        var latest = measured.Where(s => s.Perf!.Fps > 0).MaxBy(s => s.Start);
        measured.RemoveAll(s => s.Perf!.AdaptiveNote != null);
        var found = new List<(Pair Pair, DateTime Last)>();
        var skipped = new List<Skip>();
        foreach (var game in measured.GroupBy(s => s.Key))
        {
            string name = game.Last().Name;
            var (pair, why, last) = Compare(name, game.ToList(), _flag, _name);
            if (pair != null) found.Add((pair, last));
            else if (why != null) skipped.Add(new Skip(name, why));
        }
        pairs.AddRange(found.OrderByDescending(f => f.Last).Take(4).Select(f => f.Pair));
        int with = measured.Count(s => _flag(s.Perf!));
        return new Summary(pairs, test, with, measured.Count - with, Avg(measured.Where(s => _flag(s.Perf!)).Select(s => s.Perf!)), skipped)
            { Latest = latest };
    }

    /// <summary>
    /// Écart d'images/s au-delà duquel le journal ne l'attribue pas au mode : les réglages de Windows changent les FPS de
    /// quelques %, un réglage graphique, la génération d'images ou une autre scène bien plus. Le test précis tranche.
    /// </summary>
    public const double MaxGain = 25;

    /// <summary>
    /// Parties d'un même jeu avec et sans le mode, comparées seulement entre parties jouées avec les mêmes réglages
    /// graphiques et la même génération d'images (une partie dont les réglages ont changé en cours de route n'est jamais
    /// comparée). Renvoie la comparaison la plus récente, sinon la raison de l'écarter (null : rien à comparer).
    /// </summary>
    /// <param name="mode">« Super Boost », « mode Latency » (pour la raison).</param>
    public static (Pair? Pair, string? Why, DateTime Last) Compare(string name, IReadOnlyCollection<PlaySession> sessions, Func<PerfReport, bool> flag, string mode)
    {
        var all = sessions.Where(s => s.Perf is { AdaptiveNote: null }).ToList();
        if (!all.Any(s => flag(s.Perf!)) || all.All(s => flag(s.Perf!))) return (null, null, default);
        var usable = all.Where(s => !s.Perf!.SettingsChanged).ToList();
        Pair? best = null;
        DateTime last = default;
        string? why = null;
        // Réglages inconnus (« ? ») : seulement entre eux, pour les anciennes parties et les jeux sans fichier de réglages trouvé.
        foreach (var group in usable.GroupBy(s => (s.Perf!.Settings ?? "?") + "|" + (s.Perf!.FrameGen ?? "?")))
        {
            var off = Avg(group.Where(s => !flag(s.Perf!)).Select(s => s.Perf!));
            var on = Avg(group.Where(s => flag(s.Perf!)).Select(s => s.Perf!));
            if (off == null || on == null) continue;
            double gain = Pct(on.Fps, off.Fps);
            if (Math.Abs(gain) > MaxGain) { why ??= $"écart de {Signed(gain, "%")}, trop grand pour le {mode}"; continue; }
            var when = group.Max(s => s.Start);
            if (best == null || when > last) { best = new Pair(name, off, on, Checked: !group.Key.StartsWith("?|")); last = when; }
        }
        if (best != null) return (best, null, last);
        if (why != null) return (null, why, default);
        // Avec et sans le mode, mais jamais avec les mêmes réglages.
        var with = usable.Where(s => flag(s.Perf!)).Select(s => s.Perf!).ToList();
        var without = usable.Where(s => !flag(s.Perf!)).Select(s => s.Perf!).ToList();
        bool Changed(Func<PerfReport, string?> f) => with.Any(a => without.Any(b => GameConfig.Differs(f(a), f(b))));
        why = with.Count == 0 || without.Count == 0 ? "réglages changés en cours de partie"
            : Changed(p => p.FrameGen) ? "génération d'images différente"
            : Changed(p => p.Settings) ? "réglages graphiques différents"
            : "réglages des anciennes parties inconnus";
        return (null, why, default);
    }

    /// <summary>Explication des comparaisons écartées (infobulle), vide s'il n'y en a pas.</summary>
    public string Explain(Summary sum) => sum.Skipped.Count == 0 ? "" :
        $"Les parties jouées avec d'autres réglages graphiques ou une autre génération d'images ne sont pas comparées : l'écart viendrait du jeu, pas du {_name}. " +
        "Le test précis mesure les deux au même endroit, avec les mêmes réglages.\n" + string.Join("\n", sum.Skipped.Select(s => $"{s.Name} : {s.Why}"));

    /// <summary>Ce que valent les comparaisons du journal (infobulle).</summary>
    public static string Trust(Summary sum) => sum.Pairs.Count == 0 ? "" : sum.Pairs.All(p => p.Checked)
        ? "Mêmes réglages graphiques et même génération d'images vérifiés."
        : $"Réglages du jeu non vérifiables pour une partie des comparaisons (jeu sans fichier de réglages trouvé, ou parties d'avant la 2.13) : les écarts de plus de {MaxGain:0} % sont écartés.";

    private static PerfReport? Avg(IEnumerable<PerfReport> list)
    {
        PerfReport? acc = null;
        foreach (var p in list) acc = PerfReport.Merge(acc, p);
        return acc;
    }

    // ───────────── Verdict du test précis ─────────────
    /// <summary>Écarts sous lesquels deux mesures de 40 s ne se distinguent pas (variation normale d'une même scène).</summary>
    public const double SameFps = 1.5, SameLatency = 0.3;

    /// <summary>
    /// Explication honnête du test : ce qui limitait le jeu pendant la phase « sans » (charge de la carte graphique),
    /// ce qui a changé, et pourquoi le mode pouvait ou non gagner quelque chose.
    /// </summary>
    /// <param name="key">« boost » ou « latency ».</param>
    /// <param name="cap">Latency : limite d'images posée à la fin du test (null : aucune).</param>
    /// <param name="note">État de la limite d'images du mode Latency.</param>
    public static string Verdict(string key, PerfReport off, PerfReport on, int? cap, string? note)
    {
        double dFps = Pct(on.Fps, off.Fps);
        double before = off.FullMs, after = on.FullMs;
        bool latKnown = before > 0 && after > 0;
        double dLat = latKnown ? after - before : 0;
        // L'estimation suit les images par seconde : un écart plus petit que leur variation normale ne compte pas.
        bool sameFps = Math.Abs(dFps) < SameFps, sameLat = !latKnown || Math.Abs(dLat) < Math.Max(SameLatency, before * SameFps / 100);
        string measured = (sameFps ? "Images identiques" : $"Images {Signed(dFps, "%", 1)}")
            + (latKnown ? (sameLat ? ", latence identique" : $", latence {Signed(dLat, "ms", 1)}") : "")
            + (sameFps && sameLat ? " (écarts dans la variation normale d'une même scène)." : ".");
        if (key == "boost")
        {
            string low = off.Low1 > 0 && on.Low1 > 0 ? $" 1 % low {Signed(Pct(on.Low1, off.Low1), "%", 1)}." : "";
            string context = off.GpuAvg is >= 95
                ? " GPU très chargé sans boost. Libérer du CPU peut avoir peu d’effet sur la moyenne."
                : " Rejouez la même scène pour vérifier si cet écart se répète.";
            return measured + low + context;
        }
        if (off.GpuAvg is not double gpu) return measured + " Charge de la carte graphique inconnue : impossible de dire ce qui limitait le jeu.";
        bool gpuBound = gpu >= 95, cpuBound = gpu < 85;
        string limit = gpuBound ? $"Le jeu est limité par la carte graphique ({gpu:0} %)"
            : cpuBound ? $"Le jeu est limité par le processeur, le moteur du jeu ou une limite d'images (carte graphique à {gpu:0} %)"
            : $"La carte graphique est presque saturée ({gpu:0} %)";
        string why = cap is int fps ? $" : limite de {fps} FPS posée par AstraHub, la file d'images d'une carte saturée est retirée."
            + (latKnown && dLat < -SameLatency ? "" : " Cette estimation ne voit pas tout le délai retiré : le test « Du clic à l'écran » le mesure.")
            : gpuBound ? (string.IsNullOrEmpty(note) ? " : Latency intelligent est coupé, rien ne retire la file d'images." : $" : {note}.")
            : cpuBound ? " : la carte n'est pas saturée, il n'y a pas de file d'images à retirer. La latence est déjà au plus bas que le jeu permet ; le mode ne peut gagner que des dixièmes de milliseconde."
            : " : la carte n'a pas saturé assez longtemps pour qu'une limite soit utile.";
        return measured + " " + limit + why;
    }

    internal static bool Comparable(PerfReport off, PerfReport on) =>
        off.MeasuredPid > 0 && off.MeasuredPid == on.MeasuredPid && !off.Boost && on.Boost &&
        off.Minutes * 60 >= 35 && on.Minutes * 60 >= 35 && off.Latency == on.Latency;

    /// <summary>Test précis : 40 s dans l'état « sans », bascule, 40 s « avec », puis le mode est remis comme avant.</summary>
    /// <returns>false si le test n'a pas démarré.</returns>
    public async Task<bool> RunTest(Action<string> status)
    {
        if (_run != null) return false;
        if (_key == "boost" && App.Boost.NeedsRestore && !_isOn())
        { status("Terminez la restauration du Super Boost avant le test."); return false; }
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
            if (_key == "boost" && (off.Boost || App.Boost.NeedsRestore || off.Minutes * 60 < 35))
            { status("Mesure sans boost incomplète ou restauration en attente. Test écarté."); return true; }
            try { using var process = System.Diagnostics.Process.GetProcessById(off.MeasuredPid); game = process.ProcessName; } catch { }
            status($"Activation du {_name}…");
            await _set(true);
            if (_key == "boost" && !_isOn()) { status("Super Boost non activé. Test écarté."); return true; }
            // Le temps que les réglages prennent effet ; en Latency, que la limite d'images se pose et que la carte se stabilise.
            await Task.Delay(_key == "latency" ? 10000 : 4000, ct);
            // Avec la génération d'images, la limite est d'abord vérifiée dans le jeu (jusqu'à une dizaine de secondes) :
            // la mesure « avec » commence une fois la limite gardée ou retirée.
            for (int i = 0; i < 20 && _key == "latency" && App.GameBoost.Cap.Checking; i++)
            {
                Say($"Vérification de la limite d'images avec la génération d'images…");
                await Task.Delay(1000, ct);
            }
            var on =await App.Perf.MeasureAsync(40, s => Say($"Mesure avec le {_name} : {s}/40 s"), ct);
            if (on == null) { status(ct.IsCancellationRequested ? "Test arrêté." : "Le jeu n'affichait plus d'images : test incomplet."); return true; }
            if (_key == "boost" && !Comparable(off, on))
            { status("Test écarté. Gardez le même jeu et le même mode Latency pendant les deux mesures de 40 s."); return true; }
            string verdict = _key == "latency" ? Verdict(_key, off, on, App.GameBoost.Cap.Cap, App.GameBoost.Cap.Status) : Verdict(_key, off, on, null, null);
            var tests = App.Settings.Stats.Tests;
            tests.Add(new PerfTest { What = _key, Game = game.Length > 0 ? game : "Jeu", Date = DateTime.Now, Off = off, On = on, Verdict = verdict });
            if (tests.Count > 20) tests.RemoveRange(0, tests.Count - 20);
            App.SaveSettings();
            Log.Info($"Test {_name} ({game}) : {off.Fps:0} → {on.Fps:0} FPS, 1 % low {off.Low1:0} → {on.Low1:0}, latence {off.FullMs:0.0} → {on.FullMs:0.0} ms ({off.LatencyMs:0.0} → {on.LatencyMs:0.0} vus par Windows). {verdict}");
            status($"Test terminé : {off.Fps:0} → {on.Fps:0} FPS" + (off.FullMs > 0 && on.FullMs > 0 ? $", latence ≈ {off.FullMs:0} → {on.FullMs:0} ms." : ".") + " " + verdict);
            App.Tray.Notify($"Test du {_name}", $"{off.Fps:0} → {on.Fps:0} FPS" + (off.FullMs > 0 && on.FullMs > 0 ? $", latence ≈ {off.FullMs:0} → {on.FullMs:0} ms" : ""));
        }
        catch (OperationCanceledException) { status("Test arrêté."); }
        catch (Exception e) { status("Test interrompu : " + e.Message); Log.Error("Test " + _name, e); }
        finally
        {
            // Le mode est remis exactement comme avant le test.
            try { if (_isOn() != before || (_key == "boost" && !before && App.Boost.NeedsRestore)) await _set(before); } catch (Exception e) { Log.Error("Test / remise en état", e); }
            _run.Dispose(); _run = null;
        }
        return true;
    }
}
