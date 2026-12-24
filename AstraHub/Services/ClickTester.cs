using System.Diagnostics;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Du clic à l'écran, dans un vrai jeu : l'utilisateur clique, AstraHub note l'heure du clic (<see cref="ClickWatch"/>) puis
/// celle de la première image qui réagit (<see cref="ScreenWatch"/>). Aucun clic n'est simulé et rien n'est écrit dans le jeu.
/// Le délai compte tout ce que l'ordinateur ajoute : attente du jeu, calcul de l'image, file, génération d'images du jeu.
/// Il ne compte ni la souris elle-même, ni le temps de réaction de la dalle.
/// </summary>
internal static class ClickTester
{
    private const int Countdown = 10, CalmSeconds = 12, MostSeconds = 75, SilentSeconds = 15;

    private static CancellationTokenSource? _run;
    public static bool Running => _run != null;
    /// <summary>Où en est le test, ou ce qu'a donné le dernier.</summary>
    public static string Status { get; private set; } = "";
    /// <summary>Appelé depuis n'importe quel fil.</summary>
    public static event Action? Changed;

    private static void Say(string text)
    {
        if (Status == text) return;
        Status = text;
        Changed?.Invoke();
    }

    public static void Cancel() => _run?.Cancel();

    /// <summary>À appeler depuis le fil de l'interface.</summary>
    public static async Task RunAsync()
    {
        if (_run != null) return;
        if (App.Perf.Problem.Length > 0) { Say(App.Perf.Problem); return; }
        var run = _run = new CancellationTokenSource();
        try
        {
            CouchBoost.Exact(true);   // réduit derrière le jeu, AstraHub serait ralenti par Windows et la mesure avec lui
            var (test, text) = await Task.Run(() => Measure(run.Token));
            if (test != null)
            {
                var list = App.Settings.Stats.Clicks;
                list.RemoveAll(t => t.Method != ClickTest.Current);
                list.Add(test);
                if (list.Count > 40) list.RemoveRange(0, list.Count - 40);
                App.SaveSettings();
                text = Sentence(test) + " " + Compare(test, list);
            }
            Say(text.Trim());
            App.Tray.Notify("Du clic à l'écran", text.Trim());
        }
        catch (OperationCanceledException) { Say("Test arrêté."); }
        catch (Exception e) { Say("Test interrompu : " + e.Message); Log.Error("Du clic à l'écran", e); }
        finally { CouchBoost.Exact(false); _run = null; run.Dispose(); Changed?.Invoke(); }
    }

    private static async Task<(ClickTest? Test, string Text)> Measure(CancellationToken ct)
    {
        for (int i = Countdown; i > 0; i--) { Say($"Retournez dans le jeu : début dans {i} s…"); await Task.Delay(1000, ct); }
        // D'abord sans la capture : la mesure habituelle, et le mode d'affichage normal du jeu.
        var calm = await App.Perf.MeasureAsync(CalmSeconds, s => Say($"Restez dans le jeu sans cliquer : {s}/{CalmSeconds} s"), ct);
        ct.ThrowIfCancellationRequested();
        if (calm == null && App.Perf.Problem.Length > 0) return (null, App.Perf.Problem);
        if (calm == null || calm.MeasuredPid == Environment.ProcessId) return (null, "Aucun jeu n'affichait d'images : lancez une partie, puis recommencez.");
        int pid = calm.MeasuredPid;
        if (ProcessUtil.ForegroundPid() != pid) return (null, "Le jeu n'était plus devant : recommencez et restez dans la partie.");
        string process = "";
        try { using var p = Process.GetProcessById(pid); process = p.ProcessName; } catch { }

        long freq = Stopwatch.Frequency;
        var series = new ClickLatency.Collector(freq);
        using var screen = new ScreenWatch(Screens.DeviceOf(Native.GetForegroundWindow()));
        if (screen.Error.Length > 0) return (null, $"Test impossible : {screen.Error}.");
        using var mouse = new ClickWatch();
        if (mouse.Error.Length > 0) return (null, $"Test impossible : {mouse.Error}.");
        screen.Seen += series.Seen;
        mouse.Moved += series.Moved;
        mouse.Clicked += (t, window) => { if (ProcessUtil.PidOf(window) == pid) series.Clicked(t); };

        screen.Start();
        long began = Stopwatch.GetTimestamp();
        UiSounds.Cue(end: false);
        using var link = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var measuring = App.Perf.MeasureAsync(15, null, link.Token);
        double Elapsed() => (Stopwatch.GetTimestamp() - began) / (double)freq;
        Say($"Cliquez une fois par seconde, souris immobile : 0/{ClickLatency.Wanted}");
        while (series.Kept.Count < ClickLatency.Wanted && Elapsed() < MostSeconds && screen.Error.Length == 0)
        {
            await Task.Delay(40, ct);
            if (series.Received == 0 && Elapsed() > SilentSeconds) break;
            if (!series.Next(Stopwatch.GetTimestamp())) continue;
            Say($"Cliquez une fois par seconde, souris immobile : {series.Kept.Count}/{ClickLatency.Wanted}"
                + (series.Dropped > 0 ? Fmt.Agree(series.Dropped, $" · {series.Dropped} écarté(s)") : ""));
        }
        double lasted = Elapsed();
        UiSounds.Cue(end: true);
        if (!measuring.IsCompleted) link.Cancel();
        var during = await measuring;
        ct.ThrowIfCancellationRequested();

        var answer = ClickLatency.Resolve(series.Kept, lasted * 1000 / Math.Max(1, series.Images));
        var sum = ClickLatency.Sum(answer.Delays);
        Log.Info($"Du clic à l'écran ({process}) : {sum.Ms:0.0} ms ± {sum.Margin:0.0}, {sum.Count} clics gardés sur {series.Received} ({series.Kept.Count} avec réaction, {(answer.Partial ? "première réaction trop rarement vue" : $"{answer.First} pavés en premier")} [{answer.Trace}], souris bougée {series.Shaken}, image agitée {series.Moving}, sans réaction {series.Nothing}, sans image {series.Blind}{(double.IsNaN(mouse.Late) ? "" : $", message de souris {mouse.Late:0.0} ms après le bouton")}), "
            + $"{series.Images / lasted:0} images vues par seconde ({series.Grouped} groupées), {calm.Fps:0} → {during?.Fps ?? 0:0} FPS, {calm.LatencyMs:0.0} → {during?.LatencyMs ?? 0:0.0} ms, {calm.Display} → {during?.Display ?? "?"}"
            + (sum.Count > 0 ? ", délais " + string.Join(" ", answer.Delays.Select(d => $"{d:0}")) : ""));
        if (screen.Error.Length > 0) return (null, $"Test interrompu : {screen.Error}.");
        if (!sum.Reliable) return (null, Why(series.Kept.Count, series.Received, series.Shaken, series.Moving, series.Nothing, series.Blind));

        var play = App.Play.Running().FirstOrDefault(r => r.Pids.Contains(pid));
        if (play.Key == null && App.Play.Running() is [var only]) play = only;   // jeu ouvert par un lanceur : autre processus, même partie
        var config = GameConfig.Read(play.Key ?? "");
        return (new ClickTest
        {
            Method = ClickTest.Current, Key = play.Key ?? process, Game = play.Name ?? process, Date = DateTime.Now,
            Ms = Math.Round(sum.Ms, 1), Margin = Math.Round(sum.Margin, 1), Clicks = sum.Count,
            Fps = Math.Round(calm.Fps), UsualMs = Math.Round(calm.LatencyMs, 1), Latency = App.Latency.IsActive,
            FrameGen = config.FrameGenOn, Settings = config.Settings, Display = calm.Display,
            Recomposed = during?.Display.StartsWith("Composée") == true && !calm.Display.StartsWith("Composée"),
        }, "");
    }

    /// <summary>Pourquoi le test n'a rien donné, et quoi changer.</summary>
    internal static string Why(int kept, int received, int shaken, int moving, int nothing, int blind)
    {
        if (received == 0) return "Aucun clic reçu. Si le jeu est lancé en administrateur, ouvrez AstraHub en administrateur aussi.";
        if (kept >= ClickLatency.Enough) return "Le jeu ne réagit pas toujours au même moment : aucun chiffre sûr à annoncer. Choisissez une action immédiate et toujours pareille, comme un tir de pistolet, puis recommencez.";
        int most = Math.Max(Math.Max(shaken, moving), Math.Max(nothing, blind));
        string start = Fmt.Agree(kept, $"Pas assez de clics exploitables ({kept} gardé(s) sur {received}). ");
        if (most == 0) return start + $"Il en faut au moins {ClickLatency.Enough}, un par seconde.";
        return start + (most == blind ? "Windows ne montrait pas assez d'images de ce jeu."
            : most == nothing ? "L'image ne réagissait pas assez vite au clic : prenez une action immédiate, comme un tir."
            : most == moving ? "L'image bougeait déjà : arrêtez-vous dans un endroit calme et laissez une seconde entre deux clics."
            : "La souris bougeait pendant le clic : posez-la bien à plat et cliquez du bout du doigt.");
    }

    internal static string Sentence(ClickTest t) => $"{t.Ms:0.0} ms du clic à l'écran (± {t.Margin:0.0}, {t.Clicks} clics)."
        + (t.UsualMs > 0 ? $" La mesure habituelle n'en voit que {t.UsualMs:0.0}." : "")
        + (t.Recomposed ? " La capture a ajouté une étape de Windows dans ce jeu : comparez seulement ces tests entre eux." : "")
        + (Driver(t) ? " Les images ajoutées par le pilote (AFMF) ne sont pas vues : le vrai délai est plus long." : "");

    /// <summary>Tests faits avec la méthode actuelle : ceux d'une méthode corrigée depuis ne sont ni montrés ni comparés.</summary>
    private static IEnumerable<ClickTest> Valid(IEnumerable<ClickTest> all) => all.Where(t => t.Method == ClickTest.Current);

    private static bool Generated(ClickTest t) => !string.IsNullOrEmpty(t.FrameGen);
    private static bool Composed(ClickTest t) => t.Display?.StartsWith("Composée") == true;
    private static bool Driver(ClickTest t) => t.FrameGen?.Contains("AFMF", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Conditions du test, en clair.</summary>
    internal static string Facts(ClickTest t) => string.Join(" · ", new[]
    {
        $"{t.Fps:0} FPS", Generated(t) ? "génération d'images" : t.FrameGen == "" ? "sans génération d'images" : "", t.Latency ? "Latency activé" : "Latency coupé", $"{t.Date:dd/MM HH:mm}",
    }.Where(f => f.Length > 0));

    /// <summary>
    /// Comparaison avec un autre test du même jeu : d'abord le dernier où seul le mode Latency change
    /// (c'est lui que le test sert à juger), sinon un test plus ancien avec d'autres réglages graphiques, sinon un autre état,
    /// sinon le précédent. L'écart n'est annoncé que s'il dépasse les marges des deux tests.
    /// </summary>
    internal static string Compare(ClickTest t, IEnumerable<ClickTest> all)
    {
        var others = Valid(all).Where(o => o != t && o.Key == t.Key).OrderByDescending(o => o.Date).ToList();
        bool Other(ClickTest o) => Generated(o) != Generated(t) || o.Latency != t.Latency;
        bool Tuned(ClickTest o) => o.Date < t.Date && !Other(o) && GameConfig.Differs(o.Settings, t.Settings);
        bool OnlyLatency(ClickTest o) => o.Latency != t.Latency && Generated(o) == Generated(t) && !GameConfig.Differs(o.Settings, t.Settings);
        if ((others.FirstOrDefault(OnlyLatency) ?? others.FirstOrDefault(Tuned) ?? others.FirstOrDefault(Other) ?? others.FirstOrDefault(o => o.Date < t.Date)) is not { } last)
            return $"Refaites le test avec Latency {(t.Latency ? "coupé" : "activé")}, sans rien changer dans le jeu, pour voir ce qu'il vous fait gagner.";
        var what = new List<string>();
        if (Generated(last) != Generated(t)) what.Add(Generated(last) ? "avec la génération d'images" : "sans la génération d'images");
        if (last.Latency != t.Latency) what.Add(last.Latency ? "avec Latency" : "sans Latency");
        if (what.Count == 0) what.Add(GameConfig.Differs(last.Settings, t.Settings) ? "autres réglages du jeu" : "mêmes réglages");
        string which = $"le test du {last.Date:dd/MM à HH:mm} ({string.Join(", ", what)})";
        string fps = Math.Abs(t.Fps - last.Fps) >= Math.Max(3, last.Fps * 0.03) ? $", et {Math.Abs(t.Fps - last.Fps):0} FPS de {(t.Fps > last.Fps ? "plus" : "moins")}" : "";
        // Une image recomposée par Windows arrive plus tard : l'écart ne vient alors pas seulement du réglage changé.
        string path = Composed(t) != Composed(last) && t.Display != null && last.Display != null
            ? $" Windows recomposait l'image pendant {(Composed(t) ? "ce test" : "l'autre")}, ce qui l'a rallongé." : "";
        return (ClickLatency.Gap(t.Ms, t.Margin, last.Ms, last.Margin) is double gap
            ? $"{Math.Abs(gap):0.0} ms de {(gap < 0 ? "moins" : "plus")} que {which}{fps}." : $"Pas d'écart sûr avec {which}{fps}.") + path;
    }

    /// <summary>Dernier test de chaque jeu dans chaque état (génération d'images, Latency), le plus récent d'abord.</summary>
    internal static List<ClickTest> Latest(IEnumerable<ClickTest> all, int count) => Valid(all)
        .GroupBy(t => (t.Key, Generated(t), t.Latency)).Select(g => g.MaxBy(t => t.Date)!).OrderByDescending(t => t.Date).Take(count).ToList();
}
