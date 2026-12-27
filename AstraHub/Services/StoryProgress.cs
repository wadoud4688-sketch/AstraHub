using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AstraHub.Services;

/// <summary>
/// Où en est l'histoire d'un jeu : étapes finies et étapes en tout, comptées dans ses sauvegardes ou dans ses succès. Pour un jeu
/// solo qui ne dit rien de son histoire, ce sont ses succès eux-mêmes, montrés pour ce qu'ils sont : « 5/21 », jamais un pourcentage.
/// </summary>
/// <param name="Weight">Part finie selon la durée réelle des étapes, de 0 à 1 ; négatif : elles comptent toutes autant.</param>
/// <param name="Now">Nom du chapitre ou de la mission en cours ; vide si le jeu ne le donne pas.</param>
/// <param name="Trophies">Ce sont tous les succès du jeu, pas son histoire.</param>
/// <param name="Started">Jeu solo déjà joué : la barre se montre dès le début, vide.</param>
public sealed record Story(int Done, int Total, string Unit = "étape", string Now = "", bool Whole = true, bool FromSaves = false, double Weight = -1, bool Trophies = false, bool Started = false)
{
    public bool Shown => Total > 0 && (Done > 0 || Started);
    public double Share => Total > 0 ? Math.Clamp(Weight >= 0 ? Weight : (double)Done / Total, 0, 1) : 0;
    /// <summary>L'histoire entière est finie. Une suite de chapitres trouvée toute seule ne suffit pas pour le dire.</summary>
    public bool Finished => Whole && !Trophies && Total > 0 && Done >= Total;
    /// <summary>Part finie, en pour cent : 100 seulement quand toutes les étapes sont faites.</summary>
    public int Percent => Done >= Total ? 100 : Math.Min(99, (int)Math.Round(Share * 100));
    /// <summary>« 43 % » sous une pochette, « 5/21 » pour des succès ; rien tant que le jeu n'est pas commencé.</summary>
    public string Short => !Shown ? "" : Trophies ? $"{Done}/{Total}" : $"{Percent} %";
    /// <summary>« 43 % », « Histoire terminée », ou « 5 succès sur 21 ».</summary>
    public string Text => Trophies ? $"{Done} succès sur {Total}" : Finished ? "Histoire terminée" : $"{Percent} %";
    /// <summary>D'où vient le pourcentage : « 6 étapes sur 14 ».</summary>
    public string Detail => $"{Done} {Unit}{(Done > 1 && !Unit.EndsWith('s') ? "s" : "")} sur {Total}{(Weight >= 0 ? ", selon leur durée" : "")}";
}

/// <summary>Un succès vu par la progression : son nom interne, son texte anglais, s'il est débloqué, et si Steam cache son texte.</summary>
internal readonly record struct StoryStep(string Id, string Text, bool Won, bool Hidden = false);

/// <summary>Ce qu'une sauvegarde de Cyberpunk 2077 dit d'elle-même (fichier « metadata » posé à côté).</summary>
internal sealed record CyberSave(string Playthrough, DateTime When, string[] Finished, string Tracked, bool End, bool Extension = false);

/// <summary>
/// Progression de l'histoire, sans jamais l'estimer : missions principales finies pour Cyberpunk 2077, succès d'histoire pour les
/// jeux dont la liste a été vérifiée (<see cref="StoryLists"/>), sinon chapitres, actes ou épisodes numérotés qui se suivent. Rien de sûr : null.
/// </summary>
internal static class StoryRules
{
    /// <summary>Plus petit nombre d'étapes qui mérite une barre.</summary>
    internal const int MinSteps = 3;

    // ───────────── Cyberpunk 2077 ─────────────
    // Ordre et numéros lus dans les fichiers du jeu (prologue, acte 1, épilogue). Le grand final et l'épilogue dépendent des choix :
    // un seul chemin compte. La fin de Phantom Liberty (q307) termine aussi l'histoire.
    // Minutes : moyenne de trois parties complètes filmées. À poids égal, le prologue, court, comptait pour plus du tiers.
    private static readonly (string Quest, double Minutes)[] CyberSteps =
        [("q000", 30), ("q001", 46), ("q003", 25), ("q004", 35), ("q005", 64), ("q101", 50), ("q103", 49), ("q104", 52), ("q105", 77), ("q108", 38), ("q110", 44), ("q112", 84),
         ("q113|q114|q115", 71), ("q201|q202|q203|q204|q307", 27)];
    /// <summary>Phantom Liberty, comptée seulement si la sauvegarde dit qu'elle est installée.</summary>
    private static readonly (string Quest, double Minutes)[] LibertySteps = [("q301", 94), ("q302", 40), ("q303", 98), ("q304", 88), ("q305|q306", 60)];

    /// <summary>Titres des missions, comme dans le jeu en français. Seule celle que le joueur suit est affichée.</summary>
    private static readonly Dictionary<string, string> CyberTitles = new()
    {
        ["q000_tutorial"] = "C'est en forgeant…", ["q001_intro"] = "Le sauvetage", ["q001_01_victor"] = "Le charcudoc", ["q001_02_dex"] = "Le rendez-vous",
        ["q003_maelstrom"] = "La collecte", ["q004_braindance"] = "Le renseignement", ["q005_heist"] = "Le casse",
        ["q101_01_firestorm"] = "Love Like Fire", ["q101_resurrection"] = "Playing for Time", ["q103_warhead"] = "Ghost Town",
        ["q104_01_sabotage"] = "Lightning Breaks", ["q104_02_av_chase"] = "Life During Wartime", ["q105_dollhouse"] = "Automatic Love",
        ["q105_02_jigjig"] = "The Space in Between", ["q105_03_braindance_studio"] = "Disasterpiece", ["q105_04_judys"] = "Double Life",
        ["q108_johnny"] = "Never Fade Away", ["q110_01_voodooboys"] = "M'ap Tann Pèlen", ["q110_voodoo"] = "I Walk the Line", ["q110_03_cyberspace"] = "Transmission",
        ["q112_01_old_friend"] = "Down on the Street", ["q112_02_industrial_park"] = "Gimme Danger", ["q112_03_dashi_parade"] = "Play It Safe", ["q112_04_hideout"] = "Search and Destroy",
        ["02_sickness"] = "Nocturne Op55N1", ["q113_rescuing_hanako"] = "Last Caress", ["q113_corpo"] = "Totalimmortal", ["q114_01_nomad_initiation"] = "We Gotta Live Together",
        ["q114_02_maglev_line_assault"] = "Forward to Death", ["q114_03_attack_on_arasaka_tower"] = "Belly of the Beast", ["q115_afterlife"] = "For Whom the Bell Tolls",
        ["q115_rogues_last_flight"] = "Knockin' on Heaven's Door", ["q116_cyberspace"] = "Changes", ["q201_heir"] = "Where is My Mind?",
        ["q202_nomads"] = "All Along the Watchtower", ["q203_legend"] = "Path of Glory", ["q204_reborn"] = "New Dawn Fades",
        // Phantom Liberty
        ["q300_phantom_liberty"] = "Phantom Liberty", ["q301_crash"] = "Dog Eat Dog", ["q301_finding_myers"] = "Hole in the Sky", ["q301_q302_rescue_myers"] = "Spider and the Fly",
        ["q302_reed"] = "Lucretia My Reflection", ["q303_baron"] = "The Damned", ["q303_hands"] = "Get It Together", ["q303_songbird"] = "You Know My Name",
        ["q304_stadium"] = "Birds with Broken Wings", ["q304_netrunners"] = "I've Seen That Face Before", ["q304_deal"] = "Firestarter",
        ["q305_prison_convoy"] = "Black Steel In The Hour of Chaos", ["q305_bunker"] = "Somewhat Damaged", ["q305_border_crossing"] = "Leave in Silence", ["q305_reed_epilogue"] = "Four Score and Seven",
        ["q305_postcontent"] = "This Corrosion", ["q306_devils_bargain"] = "The Killing Moon", ["q306_somi_epilogue"] = "Unfinished Sympathy", ["q306_reed_epilogue"] = "Through Pain to Heaven",
        ["q306_postcontent"] = "From Her to Eternity", ["q307_before_tomorrow"] = "Who Wants to Live Forever", ["q307_tomorrow"] = "Things Done Changed",
    };

    /// <summary>Lit le fichier « metadata.9.json » d'une sauvegarde ; null s'il est coupé ou d'une autre forme.</summary>
    internal static CyberSave? ReadCyber(string json, DateTime written)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("Data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("metadata", out var m) || m.ValueKind != JsonValueKind.Object) return null;
            string Get(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (Get("playthroughID") is not { Length: > 0 } play) return null;
            // L'heure écrite par le jeu : celle du fichier change quand Steam rapatrie les sauvegardes.
            if (DateTime.TryParseExact(Get("timestampString"), "H:mm:ss, d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) written = at;
            return new(play, written, Get("finishedQuests").Split(' ', StringSplitOptions.RemoveEmptyEntries), Get("trackedQuestEntry"),
                m.TryGetProperty("isEndGameSave", out var end) && end.ValueKind == JsonValueKind.True,
                m.TryGetProperty("additionalContentIds", out var more) && more.ValueKind == JsonValueKind.Array && more.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == "EP1"));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Progression de la partie sauvegardée en dernier. Toutes ses sauvegardes comptent : après la fin, le jeu fait repartir
    /// d'avant le point de non-retour, et l'histoire reste finie.
    /// </summary>
    internal static Story? Cyber(IReadOnlyCollection<CyberSave> saves)
    {
        if (saves.Count == 0) return null;
        var last = saves.MaxBy(s => s.When)!;
        var mine = saves.Where(s => s.Playthrough == last.Playthrough).ToList();
        var done = mine.SelectMany(s => s.Finished).ToHashSet();
        string now = last.Tracked.Split('/').Select(p => CyberTitles.GetValueOrDefault(p)).FirstOrDefault(t => t != null) ?? "";
        // La fin du jeu termine l'histoire, extension comprise ou non.
        bool Passed(string step) => step.Split('|').Any(done.Contains);
        bool ended = mine.Any(s => s.End) || Passed(CyberSteps[^1].Quest);
        var steps = last.Extension ? CyberSteps.Concat(LibertySteps).ToArray() : CyberSteps;
        var passed = steps.Where(s => ended || Passed(s.Quest)).ToList();
        return new(passed.Count, steps.Length, Now: now, FromSaves: true, Weight: passed.Sum(s => s.Minutes) / steps.Sum(s => s.Minutes));
    }

    // ───────────── Succès Steam ─────────────
    // Le texte entier doit être « Complete Act 2. » ou « Finish Episode 1: Chrysalis » : une condition en plus (difficulté, sans mourir…) l'écarte.
    // Les niveaux n'en sont pas : « Complete Level 3 » parle aussi bien du joueur que d'une salle d'essai.
    private const string Start = @"\A(?:(?:you(?:['’]ve|\s+have)?|successfully)\s+)?(?:complete|completed|finish|finished|beat|clear|cleared)\s+",
        Ending = @"(?:\s+on\s+any\s+difficulty(?:\s+(?:level|setting|mode))?)?[.!]?\z";
    private const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture;
    private static readonly string[] Words = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty"];
    private static readonly Regex Numbered = new(Start + @"(?:season\s+(?<s>\d{1,2}),?\s+)?(?<u>chapter|act|episode|mission|world)\s+(?<n>\d{1,2}|[ivx]{1,5}|" + string.Join('|', Words) + @")(?:(?::|\s+(?=[""“]))\s*(?<t>[^.!:]{1,60}?))?" + Ending, Loose);
    /// <summary>Ce qui vient avant le premier chapitre, ou après le dernier.</summary>
    private static readonly Regex Edge = new(Start + @"the\s+(?<e>prologue|epilogue|final\s+chapter|last\s+chapter)" + Ending, Loose);
    private const int Last = 1000;

    internal static Story? Achievements(string appId, IReadOnlyCollection<StoryStep> list)
    {
        if (list.Count == 0) return null;
        if (StoryLists.Steps.TryGetValue(appId, out string? line))
        {
            string[] steps = line.Split(' ');
            var state = list.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.Any(a => a.Won));
            // Une étape absente : le jeu a changé sa liste, le compte serait faux.
            if (steps.Any(s => !s.Split('|').All(state.ContainsKey))) return null;
            return Count(steps, state.GetValueOrDefault, StoryLists.Lengths.GetValueOrDefault(appId), StoryLists.Names.GetValueOrDefault(appId));
        }

        var found = new Dictionary<(int Season, int Number), (bool Won, string Title)>();
        string unit = "";
        foreach (var a in list)
        {
            string text = a.Text.Trim();
            if (Edge.Match(text) is { Success: true } edge)
            {
                string e = edge.Groups["e"].Value.ToLowerInvariant();
                bool first = e == "prologue";
                if (!found.TryAdd(first ? (0, 0) : (Last, 0), (a.Won, first ? "Prologue" : e == "epilogue" ? "Épilogue" : "Dernier chapitre"))) return null;
                continue;
            }
            if (Numbered.Match(text) is not { Success: true } m) continue;
            string u = m.Groups["u"].Value.ToLowerInvariant();
            if (unit.Length > 0 && u != unit) return null;   // des actes et des chapitres : impossible de savoir lesquels font l'histoire
            unit = u;
            int season = m.Groups["s"].Success ? int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : 0;
            int number = Number(m.Groups["n"].Value);
            if (number < 1 || !found.TryAdd((season, number), (a.Won, a.Hidden ? "" : m.Groups["t"].Value.Trim(' ', '"', '“', '”')))) return null;
        }
        if (found.Count < MinSteps) return null;
        var seasons = found.Keys.Where(k => k.Number > 0).GroupBy(k => k.Season).OrderBy(g => g.Key).ToList();
        if (seasons.Sum(s => s.Count()) < 2) return null;   // un prologue et un épilogue ne disent rien de ce qu'il y a entre les deux
        bool one = seasons is [{ Key: 0 }];
        for (int i = 0; i < seasons.Count; i++)
            if ((!one && seasons[i].Key != i + 1) || !seasons[i].Select(k => k.Number).Order().SequenceEqual(Enumerable.Range(1, seasons[i].Count()))) return null;
        unit = unit switch { "act" => "acte", "episode" => "épisode", "mission" => "mission", "world" => "monde", _ => "chapitre" };
        // Chapitre en cours : celui qui suit le dernier fini (un épisode bonus sauté ne compte pas).
        var order = found.OrderBy(f => f.Key).ToList();
        int next = order.FindLastIndex(f => f.Value.Won) + 1;
        string now = "";
        if (next < order.Count)
        {
            var (key, value) = order[next];
            now = key.Number == 0 ? value.Title
                : (key.Season > 0 ? $"Saison {key.Season}, {unit}" : char.ToUpper(unit[0]) + unit[1..]) + $" {key.Number}" + (value.Title.Length > 0 ? " : " + value.Title : "");
        }
        return new(order.Count(f => f.Value.Won), order.Count, unit, now, Whole: StoryLists.Whole.Contains(appId) || found.ContainsKey((Last, 0)));
    }

    /// <summary>Les succès d'un jeu, quand rien n'y suit l'histoire. Trop peu de succès : rien à montrer.</summary>
    internal static Story? Trophies(IReadOnlyCollection<StoryStep> list) => list.Count < MinSteps ? null : new(list.Count(a => a.Won), list.Count, "succès", Whole: false, Trophies: true);

    /// <summary>Étapes faites ; « a|b » : l'une ou l'autre. La dernière faite, tout l'est.</summary>
    private static Story Count(string[] steps, Func<string, bool> done, double[]? minutes, string[]? names)
    {
        bool Passed(string step) => step.Split('|').Any(done);
        bool ended = Passed(steps[^1]);
        var passed = Enumerable.Range(0, steps.Length).Where(i => ended || Passed(steps[i])).ToList();
        int next = passed.Count > 0 ? passed[^1] + 1 : 0;
        return new(passed.Count, steps.Length, Now: names != null && next < names.Length ? names[next] : "", Weight: minutes == null ? -1 : passed.Sum(i => minutes[i]) / minutes.Sum());
    }

    private static int Number(string text)
    {
        if (char.IsAsciiDigit(text[0])) return int.Parse(text, CultureInfo.InvariantCulture);
        int word = Array.FindIndex(Words, w => w.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (word >= 0) return word + 1;
        int total = 0, before = 0;
        foreach (char c in text.ToLowerInvariant().Reverse())
        {
            int v = c switch { 'i' => 1, 'v' => 5, _ => 10 };
            total += v < before ? -v : v;
            before = Math.Max(before, v);
        }
        return total;
    }
}
