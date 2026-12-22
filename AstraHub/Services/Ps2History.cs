using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Les tours du démarrage PlayStation 2 : une par jeu déjà lancé, qui grandit à chaque lancement. La console les tient sur sa carte
/// mémoire ; AstraHub applique les mêmes règles aux parties PlayStation 2 qu'il connaît. Aucune partie : aucune tour, comme une console neuve.
/// </summary>
internal static class Ps2History
{
    private const string Prefix = "ps2:";
    /// <summary>La console ne compte pas plus loin.</summary>
    private const int Most = 127;

    /// <summary>Jeux PlayStation 2 lancés depuis AstraHub, avec leur nombre de parties connues et la date de la dernière.</summary>
    internal static List<(string Key, int Launches, DateTime Last)> Known(Models.AppSettings settings, IEnumerable<PlaySession> sessions)
    {
        var games = new Dictionary<string, (int Launches, DateTime Last)>();
        void Add(string key, int launches, DateTime last)
        {
            if (!key.StartsWith(Prefix, StringComparison.Ordinal) || launches <= 0) return;
            var known = games.GetValueOrDefault(key);
            games[key] = (Math.Max(known.Launches, launches), last > known.Last ? last : known.Last);
        }
        foreach (var (key, play) in settings.RomPlays) Add(key, 1, play.Last);
        foreach (var track in settings.Emu.Tracks.Where(t => t.Key.LastIndexOf('|') > 0).GroupBy(t => t.Key[..t.Key.LastIndexOf('|')]))
            Add(track.Key, track.Sum(t => t.Value.Ok), track.Max(t => t.Value.Last));
        foreach (var game in sessions.Where(s => s.Key.StartsWith("emu:" + Prefix, StringComparison.Ordinal)).GroupBy(s => s.Key["emu:".Length..]))
            Add(game.Key, game.Count(), game.Max(s => s.Start));
        return games.Select(g => (g.Key, g.Value.Launches, g.Value.Last)).ToList();
    }

    /// <summary>Les 21 emplacements de la console. Elle tire les places au sort ; ici le tirage dépend du jeu, pour que chacun garde la sienne.</summary>
    internal static Ps2BootStage.Played[] Slots(List<(string Key, int Launches, DateTime Last)> games)
    {
        var slots = new Ps2BootStage.Played[Ps2Opening.Slots];
        foreach (var (key, launches, _) in games.OrderByDescending(g => g.Last).Take(slots.Length).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            uint draw = Draw(key);
            int slot = (int)(draw % slots.Length);
            while (slots[slot].Launches > 0) slot = (slot + 1) % slots.Length;
            // Une tour pour commencer ; une autre au 14e lancement, puis tous les dix, tant que ses six cases ne sont pas prises.
            int count = Math.Min(launches, Most), towers = 1, current = 0;
            for (int at = 14; at <= count && towers != (1 << Ps2Opening.Towers) - 1; at += 10)
            {
                draw = draw * 1664525 + 1013904223;
                current = (int)((draw >> 16) % Ps2Opening.Towers);
                while ((towers >> current & 1) != 0) current = (current + 1) % Ps2Opening.Towers;
                towers |= 1 << current;
            }
            slots[slot] = new(count, towers, current);
        }
        return slots;
    }

    /// <summary>Toujours le même nombre pour le même jeu, d'une ouverture d'AstraHub à l'autre.</summary>
    private static uint Draw(string key)
    {
        uint hash = 2166136261;
        foreach (char c in key) hash = (hash ^ c) * 16777619;
        return hash;
    }
}
