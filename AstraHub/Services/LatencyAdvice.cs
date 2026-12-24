using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Où part la latence d'un jeu, et ce que Latency peut y faire depuis Windows et le pilote : jamais un réglage du jeu. Une image terminée attend son tour avant d'arriver à l'écran : la latence
/// mesurée, rapportée au temps d'une image, dit combien d'images font la queue. Autour d'une seule, il n'y a plus d'attente à
/// retirer et seules plus d'images par seconde font encore baisser les millisecondes.
/// </summary>
internal static class LatencyAdvice
{
    internal enum Case { Unknown, Clear, Composed, VSync, Queue, Hidden }

    /// <summary>Images ajoutées par le jeu lui-même : Windows les compte comme de vraies images.</summary>
    internal static bool Generated(string? frameGen) => frameGen?.Contains("dans le jeu") == true;

    /// <summary>
    /// Images en attente à partir desquelles la file compte. Mesuré sur RX 7900 XT : 1,05 à 1,35 sans file (Cyberpunk 2077,
    /// Diablo IV, Path of Exile 2), 1,65 à 2,7 avec la synchronisation verticale du jeu.
    /// </summary>
    internal const double Waiting = 1.6, Empty = 1.1;

    internal sealed record Result(Case Case, double Queue, double Saving, string Title, string Advice);

    internal static Result For(double ms, double fps, string? mode, bool latencyOn, string? frameGen = null)
    {
        if (!(ms > 0) || !(fps > 0)) return new(Case.Unknown, 0, 0, "Latence non mesurable", "Ce mode d’affichage ne laisse pas voir le moment où l’image arrive à l’écran.");
        double queue = ms * fps / 1000, saving = Math.Max(0, (queue - Empty) * 1000 / fps);
        string gain = $" Environ {saving:0.#} ms à gagner.";
        if (mode?.StartsWith("Composée") == true)
            return new(Case.Composed, queue, saving, "Image recomposée par Windows",
                "Windows ajoute une étape avant l’écran. Fermez ce qui s’affiche par-dessus le jeu.");
        if (queue >= Waiting && mode == "VSync")
            return new(Case.VSync, queue, saving, $"{queue:0.0} images en attente",
                latencyOn ? "La synchronisation verticale du jeu garde la main sur le pilote." : "La synchronisation verticale du jeu les retient. Activez Latency, qui la coupe dans le pilote." + gain);
        if (queue >= Waiting)
            return new(Case.Queue, queue, saving, $"{queue:0.0} images en attente",
                latencyOn ? "Anti-Lag ne suffit pas dans ce jeu : la carte graphique est à sa limite." : "Activez Latency : Anti-Lag retient le processeur pour vider cette file." + gain);
        if (Generated(frameGen))
            return new(Case.Hidden, 0, 0, "File du jeu non visible",
                "La génération d’images la cache à Windows. Le test « Du clic à l’écran » donne le vrai délai.");
        return new(Case.Clear, queue, 0, "Aucune attente",
            "Rien à retirer : seules plus d’images par seconde feront encore baisser la latence.");
    }

    internal sealed record Row(string Name, DateTime When, PerfReport Perf, Result Result);

    /// <summary>Dernière partie mesurée de chaque jeu, la plus récente d'abord.</summary>
    internal static List<Row> Games(IEnumerable<PlaySession> sessions, int count) => sessions
        .Where(s => s.Perf is { Minutes: >= 3, Fps: > 0, LatencyMs: > 0 }).GroupBy(s => s.Key)
        .Select(g => g.MaxBy(s => s.Start)!).OrderByDescending(s => s.Start).Take(count)
        .Select(s => new Row(s.Name, s.Start, s.Perf!, For(s.Perf!.LatencyMs, s.Perf.Fps, s.Perf.Display, s.Perf.Latency, s.Perf.FrameGenOn))).ToList();
}
