using System.Text.RegularExpressions;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Latence complète, du clic à l'écran, estimée pendant les parties. Windows ne montre que la fin du trajet d'une image
/// (<see cref="Core.FrameTrace.Stats.LatencyMs"/>). Il manque l'attente du clic avant l'image suivante du jeu et, avec la
/// génération d'images du jeu, presque tout : chaque image ajoutée passe alors pour une vraie, et 50 ms en paraissent 9.
/// L'estimation est recalée sur les tests « Du clic à l'écran » du même jeu, quand il y en a.
/// </summary>
internal static class FullLatency
{
    /// <summary>
    /// Vraies images entre le clic et l'écran avec la génération d'images du jeu. Mesuré le 24/12/2026 dans Cyberpunk 2077
    /// (RX 7900 XT, trois tests) : 3,33 à 131 FPS affichés, 3,31 à 147, 3,13 à 125.
    /// </summary>
    internal const double RealImages = 3.25;

    /// <summary>En dessous, une image arrive à l'écran presque aussitôt après la précédente : images générées, ou jeu sans aucune file.</summary>
    private const double Doubtful = 1.22;

    private static readonly Regex Multiple = new(@"([2-8])\s*x|x\s*([2-8])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Images affichées pour une vraie (2, sauf si le réglage du jeu dit autre chose).</summary>
    private static int PerReal(string frameGen) => Multiple.Match(frameGen) is { Success: true } m ? int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : 2;

    /// <summary>Estimation en millisecondes ; 0 : impossible.</summary>
    /// <param name="seen">Latence vue par Windows (ms) ; 0 ou NaN : non mesurable.</param>
    /// <param name="frameGen">Génération d'images en clair ; vide : coupée ; null : inconnue.</param>
    internal static double Model(double seen, double fps, string? frameGen)
    {
        if (!(fps > 0)) return 0;
        double image = 1000 / fps;
        if (LatencyAdvice.Generated(frameGen)) return RealImages * PerReal(frameGen!) * image;
        if (!(seen > 0) || frameGen == null && seen < image * Doubtful) return 0;
        // Un clic tombe n'importe quand entre deux images du jeu : une demi-image d'attente en moyenne.
        // Les images ajoutées par le pilote ou un programme extérieur retiennent encore la vraie d'une demi-image.
        return seen + image * (string.IsNullOrEmpty(frameGen) ? 0.5 : 1);
    }

    /// <summary>Écart entre les derniers tests « Du clic à l'écran » de ce jeu et l'estimation, dans le même état (1 : aucun test).</summary>
    internal static double Scale(IEnumerable<ClickTest>? tests, string? key, string? frameGen)
    {
        if (tests == null || string.IsNullOrEmpty(key)) return 1;
        var ratios = tests.Where(t => t.Method == ClickTest.Current && t.Key == key && t.Ms > 0 && Kind(t.FrameGen) == Kind(frameGen)).OrderByDescending(t => t.Date).Take(3)
            .Select(t => (t.Ms, Seen: Model(t.UsualMs, t.Fps, t.FrameGen))).Where(t => t.Seen > 0).Select(t => t.Ms / t.Seen).ToList();
        return ratios.Count == 0 ? 1 : Math.Clamp(ratios.Average(), 0.5, 2);
    }

    private static int Kind(string? frameGen) => LatencyAdvice.Generated(frameGen) ? 2 : string.IsNullOrEmpty(frameGen) ? 0 : 1;

    internal static double Estimate(double seen, double fps, string? frameGen, string? key) =>
        Model(seen, fps, frameGen) is > 0 and var ms ? ms * Scale(App.Settings?.Stats.Clicks, key, frameGen) : 0;

    internal static string Text(double ms) => ms > 0 ? $"≈ {ms:0} ms" : "—";
}
