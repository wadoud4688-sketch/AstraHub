using System.Globalization;
using System.Text;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Réglage de son publié pour un jeu : filtres recopiés du fichier de son auteur, page d'origine, et conseils du même guide.</summary>
/// <param name="Titles">Titres du jeu, tels que les rend <see cref="GameSound.Plain"/>.</param>
/// <param name="Spatial">Son 3D de Windows conseillé : « off » quand le guide demande la stéréo simple, « keep » quand il n'en dit rien.</param>
/// <param name="Advice">À régler dans le jeu, d'après le guide.</param>
/// <param name="Quiet">Le guide conseille aussi de remonter les sons faibles.</param>
public sealed record GamePreset(string Id, string Name, string[] Titles, string Author, string Page, string About, EqFilter[] Filters, string Spatial, string[] Advice, bool Quiet = false)
{
    public bool General => Id == GameSound.GeneralId;
}

/// <summary>Un jeu du PC et le réglage qu'on lui propose.</summary>
public sealed record SoundGame(string Name, string Key, GamePreset Preset, DateTime Last);

/// <summary>
/// Réglages de son par jeu, pour le thème Jeux. AstraHub n'en invente aucun : chaque filtre est celui du fichier Equalizer APO mis en
/// téléchargement libre par l'auteur du guide, valeur pour valeur (relevés le 28 décembre 2026). Un jeu de tir sans réglage à lui reçoit
/// un réglage général, publié lui aussi, et la page le dit.
/// </summary>
public static class GameSound
{
    public const string GeneralId = "fps";
    private const string Dove = "DoveSonic", Guides = "https://dovesonic.com/guides/";

    public static readonly GamePreset[] Presets =
    {
        Of("cs2", "Counter-Strike 2", "counter strike 2", "cs2-audio-settings",
            "Remonte le corps des pas (200 à 300 Hz) et leurs détails, jusque dans les aigus.",
            "PK 4231.6 2.5 6; PK 299 5.1 1.89; PK 900.8 2.1 6; PK 195.2 4.4 1.83; PK 2497 3.3 4.29; PK 694.5 -0.8 2.3; PK 12650 2.8 6", "off", true,
            "Profil sonore « Crisp », ou « Natural » si vous le trouvez trop aigu", "Isolation gauche / droite entre 50 et 80 %", "Correction de perspective activée"),
        Of("tarkov", "Escape from Tarkov", "escape from tarkov", "escape-from-tarkov-audio-settings-eq-guide",
            "Coupe les grondements qui couvrent les pas, puis fait ressortir les détails fins qui aident à trouver d'où ils viennent.",
            "PK 320 3 2.5; PK 1000 1.5 6; PK 1700 3 4; PK 4200 3.5 3; PK 9400 2 4; LS 90 -12 0.87", "off", true,
            "Musique coupée ou très basse", "En raid, casque ComTac 5 ou ComTac 6 : ils retiennent beaucoup de bruit ambiant"),
        Of("valorant", "Valorant", "valorant", "valorant-audio-settings-eq-guide",
            "Enlève les graves profonds et remonte le grain des pas, entre 2 et 6 kHz.",
            "PK 125 4 2.36; PK 720 3 4; PK 2000 3.5 3; PK 4600 5 2.7; PK 6200 2.5 6; LS 55 -12 1.17", "off", true,
            "HRTF activé", "Effets sonores forts, musique basse ou coupée"),
        Of("warzone", "Call of Duty: Warzone", "call of duty warzone|warzone|call of duty", "warzone-audio-settings-eq-guide",
            "Retient les graves des explosions, et rend aux pas leur poids (140 à 300 Hz) et leur netteté.",
            "PK 140 8 2.3; PK 300 4 6; PK 1100 4 5; PK 2850 5 3.2; PK 5800 4.5 4; LS 60 -8 1; PK 230 3.5 6", "off", true,
            "Mixage audio pour casque (« Headphones »)", "Effets à 100, musique à 0"),
        Of("mw4", "Call of Duty: Modern Warfare 4", "call of duty modern warfare 4|modern warfare 4", "modern-warfare-4-audio-settings-eq-guide",
            "Coupe le grondement des tirs lointains, et remonte le poids, le détail et le claquement des pas.",
            "PK 200 4.5 1.6; PK 900 3.5 3; PK 550 1 5; PK 4100 3.5 2; LS 75 -6 1.1", "off", true,
            "Mixage audio « Headphones »", "Effets forts, musique et dialogues bas"),
        Of("bf6", "Battlefield 6", "battlefield 6|battlefield redsec|redsec", "battlefield-6-audio-settings-eq-guide",
            "Dans ce jeu, les pas sont surtout entre 400 et 800 Hz : c'est là qu'il remonte, sans les graves des explosions.",
            "LS 70 -12 0.86; PK 305 1.8 5; PK 500 4 2.07; PK 990 2.6 5; PK 3900 4 2.5; PK 6519.8 1.9 5", "off", true,
            "Système audio « Stéréo » au casque", "Mixage « Par défaut » avec les sons faibles remontés, « Mode nuit » sinon", "Musique basse ou coupée"),
        Of("apex", "Apex Legends", "apex legends", "apex-legends-audio-settings-eq-guide",
            "Moins de grondements, plus de corps pour les pas (200 Hz à 1 kHz) et de détails autour de 3 kHz.",
            "LS 70 -8 0.8; PK 215 6 1.6; PK 425 3 4.5; PK 1000 4 2; PK 9800 -2 6; PK 3800 2 6; PK 2300 3.5 5", "off", true,
            "Mixage audio « Focus »", "Dialogues un peu plus bas que les effets, musique basse ou coupée"),
        Of("siege", "Rainbow Six Siege", "rainbow six siege|rainbow six siege x|tom clancys rainbow six siege|tom clancys rainbow six siege x", "rainbow-six-siege-audio-settings-eq-guide",
            "Renforce le corps des pas, entre 100 et 500 Hz, avec un peu de matière dans les aigus.",
            "PK 145.2 6.1 1.71; PK 253.6 5.4 2; PK 448.9 3.2 3.05; PK 3595.4 1.4 6; PK 7607.1 2.1 5.4", "off", false,
            "Plage dynamique « Basse »", "Musique basse ou coupée"),
        Of("fortnite", "Fortnite", "fortnite", "fortnite-audio-settings-eq-guide",
            "Réglage de départ, très léger : juste un peu moins de graves pour que véhicules et explosions couvrent moins les pas.",
            "PK 100 -3 0.8; PK 250 -1.5 1", "off", false,
            "Casque 3D activé", "Visualisation des effets sonores activée", "Musique basse"),
        Of("pubg", "PUBG: Battlegrounds", "pubg battlegrounds|pubg|playerunknowns battlegrounds", "pubg-audio-settings-eq-guide",
            "Baisse le vent, autour de 450 Hz, et fait ressortir la matière des pas entre 1 et 4 kHz.",
            "PK 150 3 4; PK 450 -2 5.2; PK 1010 3 4.5; PK 1505 2.5 6; PK 2300 4.5 4.5; PK 4100 6 3.5", "off", true,
            "HRTF activé", "Musique basse ou coupée"),
        Of("arc", "ARC Raiders", "arc raiders", "arc-raiders-audio-settings-eq-guide",
            "Remonte le corps des pas (200 à 400 Hz) et leurs détails aigus, pour qu'ils percent le vent et l'ambiance.",
            "PK 222.9 4.2 1.25; PK 379.6 3.6 1.83; PK 6750.4 3.6 3.59; PK 9765.8 3.2 5.87; PK 1174.6 1.3 4.37; PK 4666.1 -1 6", "keep", false,
            "Mode nuit désactivé avec cet égaliseur", "Effets à 100 %, musique basse ou coupée"),
        Of("delta", "Delta Force", "delta force", "delta-force-audio-settings-eq-guide",
            "Coupe le grondement des véhicules et des explosions, puis remonte le poids et les détails des pas.",
            "PK 135 4 2; PK 285 3.5 2.5; PK 3900 4.2 2; PK 1400 4.5 1.75; LS 55.8 -8 1.19", "off", true,
            "Sortie audio « Casque »", "HRTF « Object-based Binaural Audio »", "Effets à 100"),
        Of("breakout", "Arena Breakout: Infinite", "arena breakout infinite|arena breakout", "arena-breakout-audio-settings-eq-guide",
            "Coupe les graves profonds, et donne du poids et de la netteté aux pas de 250 Hz à 4 kHz.",
            "PK 250 4.5 1.76; PK 1050 3 3.5; PK 1800 2.5 3; PK 4000 4.5 1.43; LS 70 -12 0.93", "off", true,
            "Audio spatial du jeu activé", "Effets forts, musique basse ou coupée"),
        Of("wardogs", "WARDOGS", "wardogs", "wardogs-audio-settings-eq-guide",
            "Coupe les graves des explosions, et remonte les pas de 325 Hz à 5 kHz.",
            "PK 325 3.5 2; PK 1300 3 3; PK 2700 3.5 2.8; PK 4900 3.5 3; LS 70 -12 0.89", "off", true,
            "Volume des effets au maximum", "Son spatial 3D du jeu activé"),
        new(GeneralId, "Général pour les jeux de tir", [], "Equalizer APO Guide", "https://equalizerapoguide.com/equalizer-apo-settings/",
            "Moins de graves, et la zone des pas, des vêtements et des rechargements (3 à 7 kHz) remontée.",
            Read("PK 60 -4 0.8; PK 250 -3 1.1; PK 3800 5 1.4; PK 6500 3.5 1.6"), "keep", []),
    };

    private static GamePreset Of(string id, string name, string titles, string page, string about, string filters, string spatial, bool quiet, params string[] advice) =>
        new(id, name, titles.Split('|'), Dove, Guides + page, about, Read(filters), spatial, advice, quiet);

    /// <summary>« LS 70 -8 0.8 » : type, fréquence (Hz), gain (dB) et Q, comme dans le fichier publié.</summary>
    private static EqFilter[] Read(string filters) => filters.Split("; ").Select(f => f.Split(' ')).Select(p =>
        new EqFilter(p[0], double.Parse(p[1], CultureInfo.InvariantCulture), double.Parse(p[2], CultureInfo.InvariantCulture), double.Parse(p[3], CultureInfo.InvariantCulture), "")).ToArray();

    public static GamePreset? Find(string? id) => Presets.FirstOrDefault(p => p.Id == id);
    public static GamePreset General { get; } = Presets.First(p => p.General);

    /// <summary>« Tom Clancy's Rainbow Six® Siege X » → « tom clancys rainbow six siege x ».</summary>
    internal static string Plain(string title)
    {
        var sb = new StringBuilder();
        foreach (char c in title.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (c is not ('\'' or '’' or '™' or '®' or '©') && char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Le réglage publié pour ce jeu-là, d'après son titre entier : « Counter-Strike: Source » n'est pas « Counter-Strike 2 ».</summary>
    public static GamePreset? ForTitle(string title) { string plain = Plain(title); return Presets.FirstOrDefault(p => p.Titles.Contains(plain)); }

    /// <summary>
    /// Jeux de tir et jeux compétitifs du PC : ceux qui ont leur réglage d'abord, puis ceux que Steam range dans les jeux de tir.
    /// Dans chaque groupe, le dernier joué en premier.
    /// </summary>
    public static List<SoundGame> Detect(IEnumerable<Game> games, IReadOnlyDictionary<uint, SteamAppInfo.Entry> sheets, string? riot = null)
    {
        var found = new List<SoundGame>();
        foreach (var g in games)
        {
            if (g.Hidden) continue;
            var preset = ForTitle(g.Name);
            if (preset == null && uint.TryParse(g.SteamAppId, out uint id) && sheets.TryGetValue(id, out var sheet) && sheet is { Type: "game", Shooter: true }) preset = General;
            if (preset != null) found.Add(new SoundGame(g.Name, "pc:" + g.Id, preset, g.LastPlayed));
        }
        // Valorant ne se range dans aucun des lanceurs lus par la bibliothèque : le dossier de Riot dit s'il est installé.
        if (found.All(f => f.Preset.Id != "valorant") && Directory.Exists(Path.Combine(riot ?? RiotFolder, "valorant.live")))
            found.Add(new SoundGame("Valorant", "", Find("valorant")!, default));
        return found.OrderBy(f => f.Preset.General).ThenByDescending(f => f.Last).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string RiotFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "Metadata");

    /// <summary>Lecture du disque : à appeler hors du fil d'interface.</summary>
    public static List<SoundGame> Detect()
    {
        string steam = SteamScanner.FindSteamPath(App.Settings.SteamPath);
        return Detect(App.Library.Snapshot(), steam.Length > 0 ? SteamAppInfo.Read(steam) : new());
    }
}
