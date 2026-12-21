using System.Globalization;
using System.Text.Json;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Réglage en cours d'essai dans le Labo, et ce qui sert à le juger.</summary>
public class LaboTrial
{
    public string Place { get; set; } = "";
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>Valeur d'avant l'essai (remise si l'essai échoue) et valeur écrite.</summary>
    public string Original { get; set; } = "";
    public string Written { get; set; } = "";
    /// <summary>Les deux valeurs telles qu'affichées (« niveau 4 », « 2 (Équilibré) ») ; null pour les essais d'avant la 2.20.</summary>
    public string? OriginalText { get; set; }
    public string? WrittenText { get; set; }
    /// <summary>Vrai : essai d'une qualité plus haute (le PC a de la marge).</summary>
    public bool Raise { get; set; }
    public DateTime Applied { get; set; }
    /// <summary>Empreinte des réglages du jeu juste après l'écriture : une partie jouée avec d'autres réglages ne compte pas.</summary>
    public string? Expected { get; set; }
    /// <summary>Référence : parties jouées avec les réglages d'avant, dans les mêmes conditions.</summary>
    public PerfReport Baseline { get; set; } = new();
    public double BaselineMinutes { get; set; }
    public int BaselineSessions { get; set; }
    /// <summary>Écart habituel entre deux parties de référence (%) : en dessous, une différence ne veut rien dire.</summary>
    public double Noise { get; set; }
    /// <summary>Cumul des parties d'essai comparables.</summary>
    public PerfReport? Test { get; set; }
    public double TestMinutes { get; set; }
    public int TestSessions { get; set; }
    public DateTime? LastSession { get; set; }
    public int FpsWins { get; set; }
    public int LowWins { get; set; }
    internal double Progress => Math.Clamp(Math.Min(TestMinutes / Labo.MinMinutes, TestSessions / 2d), 0, 1);
    /// <summary>Parties écartées et pourquoi (« 10 déc. : génération d'images différente »).</summary>
    public List<string> Ignored { get; set; } = new();
    public int Resets { get; set; }
    /// <summary>Restauration à terminer après un verdict ou une annulation.</summary>
    public bool PendingRestore { get; set; }
    public string? RestoreReason { get; set; }
    public double? PendingFpsGain { get; set; }
    public double? PendingLowGain { get; set; }
    public bool CancelRequested { get; set; }

    internal void Ignore(string reason)
    {
        Ignored.Add(reason);
        if (Ignored.Count > 12) Ignored.RemoveRange(0, Ignored.Count - 12);
    }

    /// <summary>Valeur lisible : celle de l'essai si c'est l'une des deux, sinon la valeur telle quelle.</summary>
    public string Text(string value) =>
        value == Original && OriginalText != null ? OriginalText : value == Written && WrittenText != null ? WrittenText : Labo.Show(Section, value);
}

/// <summary>Résultat d'un essai.</summary>
public class LaboResult
{
    public DateTime When { get; set; }
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string? FromText { get; set; }
    public string? ToText { get; set; }
    public bool Raise { get; set; }
    /// <summary>« gardé », « remis », « annulé ».</summary>
    public string Verdict { get; set; } = "";
    public double? FpsGain { get; set; }
    public double? LowGain { get; set; }
    public int Sessions { get; set; }
    public double BeforeFps { get; set; }
    public double AfterFps { get; set; }
    public double BeforeLow { get; set; }
    public double AfterLow { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>Alerte : performances changées après une mise à jour (pilote, Windows, jeu), à réglages et conditions égaux.</summary>
public class LaboAlert
{
    public DateTime When { get; set; }
    public string Key { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Bad { get; set; }
}

/// <summary>Labo d'un jeu : objectif, essai en cours, historique, dernière alerte.</summary>
public class LaboGame
{
    public string Game { get; set; } = "";
    /// <summary>Images par seconde visées (0 : pas encore choisi).</summary>
    public int Target { get; set; }
    public LaboTrial? Trial { get; set; }
    public List<LaboResult> History { get; set; } = new();
    public LaboAlert? Alert { get; set; }
    /// <summary>Alerte fermée par l'utilisateur (sa clé) : pas reproposée tant que rien de nouveau n'arrive.</summary>
    public string? AlertSeen { get; set; }
}

public enum KnobKind { Gpu, Cpu, Vram }

/// <summary>Réglage du jeu que le Labo sait changer : ses valeurs de la plus légère à la plus lourde, et la valeur actuelle.</summary>
public sealed record Knob(string Place, string Section, string Key, string Label, IReadOnlyList<string> Steps, int Index, int Weight, KnobKind Kind,
    IReadOnlyDictionary<string, string>? Names = null)
{
    public string Id => Place + "|" + Section + "|" + Key;
    public string Current => Steps[Index];
}

/// <summary>
/// Labo de réglages par jeu (jeux PC seulement) : AstraHub mesure chaque partie, propose de changer UN réglage du jeu à la
/// fois pour atteindre l'objectif d'images par seconde, l'écrit dans le fichier de réglages du jeu (jeu fermé, valeur
/// d'origine gardée), puis compare les parties suivantes aux parties d'avant. Pire ou sans effet : le réglage d'origine est
/// remis tout seul. Une partie n'est comparée que si rien d'autre n'a changé : génération d'images (jeu, AFMF, Lossless
/// Scaling), mode d'affichage, Super Boost, Latency, pilote, Windows, version du jeu, charge du PC, chauffe, écran,
/// batterie. Le Labo signale aussi une baisse après une mise à jour du pilote, de Windows ou du jeu.
/// </summary>
public static class Labo
{
    public static string? FileOverride { get; set; }
    private static string StateFile => FileOverride ?? Path.Combine(AppPaths.Root, "labo.json");
    private static string CopyDir => Path.Combine(Path.GetDirectoryName(StateFile)!, "labo_origine");
    private static readonly object Gate = new();
    private static Dictionary<string, LaboGame>? _states;
    private static Dictionary<string, LaboGame> States => _states ??= Store.Load<Dictionary<string, LaboGame>>(StateFile);
    private static void Save() => Store.Save(StateFile, States);

    /// <summary>Un jeu du Labo a changé (identifiant du jeu).</summary>
    public static event Action<string>? Changed;
    /// <summary>Notification (titre, texte) ; null dans les essais.</summary>
    public static Action<string, string>? Notify { get; set; }
    /// <summary>Empreinte des réglages d'un jeu (remplaçable dans les essais).</summary>
    public static Func<Game, GameConfig.Print?> ReadPrint { get; set; } = g => GameConfig.Read("pc:" + g.Id);

    /// <summary>Minutes de jeu comparables nécessaires pour la référence et pour juger un essai.</summary>
    public const double MinMinutes = 8;
    /// <summary>Au-delà de cet écart habituel entre parties (%), un réglage ne peut pas être jugé sur des parties libres.</summary>
    public const double MaxNoise = 20;

    // ───────────── État ─────────────
    /// <summary>Copie de l'état du Labo pour ce jeu (jamais null).</summary>
    public static LaboGame StateOf(Game g)
    {
        lock (Gate)
        {
            if (!States.TryGetValue(g.Id, out var st)) return new LaboGame { Game = g.Name };
            return JsonSerializer.Deserialize<LaboGame>(JsonSerializer.Serialize(st))!;
        }
    }

    private static LaboGame Edit(Game g)
    {
        if (!States.TryGetValue(g.Id, out var st)) States[g.Id] = st = new LaboGame();
        st.Game = g.Name;
        return st;
    }

    /// <summary>Ferme l'alerte affichée.</summary>
    public static void DismissAlert(Game g)
    {
        lock (Gate) { var st = Edit(g); st.AlertSeen = st.Alert?.Key; st.Alert = null; Save(); }
        Changed?.Invoke(g.Id);
    }

    public static void SetTarget(Game g, int fps)
    {
        lock (Gate) { Edit(g).Target = Math.Clamp(fps, 0, 1000); Save(); }
        Changed?.Invoke(g.Id);
    }

    // ───────────── Réglages que le Labo sait changer ─────────────
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static bool IsCyberpunk(Game g) => g.SteamAppId == "1091500" || SaveFinder.Norm(g.Name).StartsWith("cyberpunk2077")
        || g.ExePath.EndsWith("\\Cyberpunk2077.exe", StringComparison.OrdinalIgnoreCase);

    public static string CyberpunkFile => Path.Combine(Local, "CD Projekt Red", "Cyberpunk 2077", "UserSettings.json");

    /// <summary>Réglages que le Labo peut essayer sur ce jeu (vide : jeu inconnu, émulation, préréglage du jeu actif).</summary>
    public static List<Knob> Knobs(Game g)
    {
        var list = new List<Knob>();
        if (!GameProfiles.Allowed(g)) return list;
        try
        {
            if (IsCyberpunk(g)) list.AddRange(Cyberpunk(CyberpunkFile));
            else
            {
                var st = StateOf(g);
                var tweaks = ActiveFile(g, GameProfiles.TweaksFor(g).Tweaks);
                foreach (var group in tweaks.GroupBy(t => t.Place))
                {
                    if (GameProfiles.Open(group.Key) is not { } doc) continue;
                    foreach (var t in group)
                    {
                        // Plus haut niveau déjà vu par le Labo (pour pouvoir remonter un réglage relatif baissé).
                        int top = st.History.Where(h => h.Id == t.Id).SelectMany(h => new[] { h.From, h.To })
                            .Concat(st.Trial is { } tr && tr.Place + "|" + tr.Section + "|" + tr.Key == t.Id ? new[] { tr.Original } : Array.Empty<string>())
                            .Select(v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0).DefaultIfEmpty(0).Max();
                        if (FromTweak(t, doc.Get(t.Section, t.Key), top) is { } k) list.Add(k);
                    }
                }
            }
        }
        catch (Exception e) { Log.Error("Labo / réglages de " + g.Name, e); }
        return list;
    }

    /// <summary>
    /// Plusieurs fichiers de réglages avec les mêmes clés (un par compte Steam pour Counter-Strike 2, DirectX 11 et 12 pour
    /// The Witcher 3) : seul celui que le jeu lit est gardé, sinon l'essai changerait un fichier sans effet. The Witcher 3 :
    /// d'après la version lancée (dossier x64_dx12) ; sinon le fichier écrit le plus récemment par le jeu.
    /// </summary>
    public static List<GameTweak> ActiveFile(Game g, IReadOnlyList<GameTweak> tweaks)
    {
        var files = tweaks.Select(t => t.Place).Where(p => !p.StartsWith("HKCU\\")).Distinct().ToList();
        if (files.Count < 2) return tweaks.ToList();
        var keys = tweaks.GroupBy(t => t.Place).ToDictionary(x => x.Key, x => x.Select(t => t.Section + "|" + t.Key).ToHashSet());
        var twins = files.Where(f => files.Any(o => o != f && keys[o].Overlaps(keys[f]))).ToList();
        if (twins.Count < 2) return tweaks.ToList();
        string? keep = null;
        if (twins.All(f => Path.GetFileName(f) is "dx12user.settings" or "user.settings"))
        {
            bool dx12 = g.ExePath.Contains("\\x64_dx12\\", StringComparison.OrdinalIgnoreCase);
            keep = twins.FirstOrDefault(f => Path.GetFileName(f) == (dx12 ? "dx12user.settings" : "user.settings"));
        }
        keep ??= twins.OrderByDescending(f => { try { return File.GetLastWriteTimeUtc(Real(f)); } catch { return DateTime.MinValue; } }).First();
        return tweaks.Where(t => !twins.Contains(t.Place) || t.Place == keep).ToList();
    }

    private static readonly (string Group, string Name, string Label, int Weight, KnobKind Kind)[] CyberpunkKnobs =
    {
        ("/graphics/raytracing", "RayTracedLighting", "Éclairage en ray tracing", 10, KnobKind.Gpu),
        ("/graphics/raytracing", "RayTracedReflections", "Reflets en ray tracing", 9, KnobKind.Gpu),
        ("/graphics/raytracing", "RayTracedSunShadows", "Ombres du soleil en ray tracing", 6, KnobKind.Gpu),
        ("/graphics/raytracing", "RayTracedLocalShadows", "Ombres locales en ray tracing", 6, KnobKind.Gpu),
        ("/graphics/advanced", "ScreenSpaceReflectionsQuality", "Reflets écran", 8, KnobKind.Gpu),
        ("/graphics/advanced", "VolumetricFogResolution", "Brouillard volumétrique", 7, KnobKind.Gpu),
        ("/graphics/advanced", "VolumetricCloudsQuality", "Nuages volumétriques", 6, KnobKind.Gpu),
        ("/graphics/advanced", "CascadedShadowsResolution", "Finesse des ombres", 5, KnobKind.Gpu),
        ("/graphics/advanced", "LocalShadowsQuality", "Ombres locales", 5, KnobKind.Gpu),
        ("/graphics/advanced", "AmbientOcclusion", "Occlusion ambiante", 5, KnobKind.Gpu),
        ("/graphics/advanced", "CascadedShadowsRange", "Portée des ombres", 4, KnobKind.Gpu),
        ("/graphics/advanced", "LODPreset", "Niveau de détail", 4, KnobKind.Cpu),
        ("/graphics/advanced", "DistantShadowsResolution", "Ombres lointaines", 3, KnobKind.Gpu),
        ("/graphics/advanced", "SubsurfaceScatteringQuality", "Rendu de la peau", 3, KnobKind.Gpu),
        ("/graphics/advanced", "ShadowMeshQuality", "Maillage des ombres", 3, KnobKind.Gpu),
        ("/graphics/advanced", "MirrorQuality", "Miroirs", 3, KnobKind.Gpu),
        ("/graphics/advanced", "MaxDynamicDecals", "Impacts et traces", 2, KnobKind.Gpu),
        ("/graphics/presets", "TextureQuality", "Textures", 3, KnobKind.Vram),
    };

    /// <summary>
    /// Cyberpunk 2077 : réglages du fichier UserSettings.json, seulement en préréglage « Personnalisé » (sinon le jeu
    /// applique son préréglage). Les reflets écran ne sont pas proposés quand les reflets en ray tracing les remplacent, ni
    /// le ray tracing quand il est coupé ou remplacé par le path tracing.
    /// </summary>
    public static List<Knob> Cyberpunk(string file)
    {
        var list = new List<Knob>();
        if (GameProfiles.Open(file) is not { } doc || doc is not GameProfiles.IValues values) return list;
        if (doc.Get("/graphics/presets", "QuickPresets") != "Custom") return list;
        bool rt = doc.Get("/graphics/raytracing", "RayTracing") == "true";
        bool pt = doc.Get("/graphics/raytracing", "RayTracedPathTracing") == "true";
        bool rtReflections = rt && doc.Get("/graphics/raytracing", "RayTracedReflections") == "true";
        foreach (var (group, name, label, weight, kind) in CyberpunkKnobs)
        {
            if (group == "/graphics/raytracing" && (!rt || pt)) continue;
            if (name == "ScreenSpaceReflectionsQuality" && rtReflections) continue;
            if (doc.Get(group, name) is not { } current) continue;
            var steps = values.Values(group, name) ?? (current is "true" or "false" ? new List<string> { "false", "true" } : null);
            if (steps == null || steps.Count < 2 || steps.Any(s => s.Length == 0)) continue;
            int index = steps.IndexOf(current);
            if (index < 0) continue;
            list.Add(new Knob(file, group, name, label, steps, index, weight, kind));
        }
        return list;
    }

    private static readonly string[] UnrealLevels = { "0", "1", "2", "3", "4" };

    /// <summary>
    /// Réglage d'un profil de lancement vu par le Labo : valeurs Performance → Équilibré → Qualité (de la plus légère à la
    /// plus lourde), niveaux 0 à 4 pour Unreal. La valeur actuelle doit en faire partie (ou être un nombre qu'on sait placer).
    /// Réglages relatifs (niveaux d'un jeu dont on ne connaît pas le maximum : 007 First Light, Assassin's Creed Shadows) :
    /// niveaux entiers de 1 à la valeur actuelle, ou au plus haut niveau déjà vu par le Labo (<paramref name="top"/>).
    /// </summary>
    public static Knob? FromTweak(GameTweak t, string? current, int top = 0)
    {
        if (current == null) return null;
        var (weight, kind) = Rank(t.Label);
        if (t.Performance.StartsWith('*'))
        {
            if (!int.TryParse(current, NumberStyles.None, CultureInfo.InvariantCulture, out int level) || level < 1 || level > 20) return null;
            int high = Math.Clamp(Math.Max(level, top), level, 20);
            if (high < 2) return null;
            var levels = Enumerable.Range(1, high).Select(v => v.ToString(CultureInfo.InvariantCulture)).ToList();
            return new Knob(t.Place, t.Section, t.Key, t.Label, levels, level - 1, weight, kind, levels.ToDictionary(v => v, v => "niveau " + v));
        }
        bool unreal = t.Key.StartsWith("sg.", StringComparison.OrdinalIgnoreCase);
        List<string> steps = unreal ? UnrealLevels.ToList() : new[] { t.Performance, t.Balanced, t.Quality }.Distinct().ToList();
        if (steps.Count < 2) return null;
        int index = steps.IndexOf(current);
        if (index < 0 && Num(current) is double c && steps.All(s => Num(s) != null))
        {
            index = steps.Count(s => Num(s) < c);
            steps.Insert(index, current);
        }
        if (index < 0) return null;
        return new Knob(t.Place, t.Section, t.Key, t.Label, steps, index, weight, kind,
            unreal ? steps.ToDictionary(v => v, v => Show("ScalabilityGroups", v)) : Names(t, steps));
    }

    /// <summary>
    /// Noms des valeurs d'un réglage de profil : oui/non (clés « BNom » ou 0/1 d'un interrupteur), sinon le nombre suivi du
    /// profil qui l'utilise (« 2 (Équilibré) ») pour s'y retrouver. Null : les noms par défaut suffisent.
    /// </summary>
    private static Dictionary<string, string>? Names(GameTweak t, List<string> steps)
    {
        if (steps.Any(v => Num(v) == null)) return null;
        bool toggle = steps.Count == 2 && steps.Contains("0") && steps.Contains("1") && t.Key.Length > 1 && t.Key[0] == 'B' && char.IsUpper(t.Key[1]);
        if (toggle) return new() { ["0"] = "Désactivé", ["1"] = "Activé" };
        var names = steps.ToDictionary(v => v, v => v);
        foreach (var (value, profile) in new[] { (t.Performance, "Performance"), (t.Balanced, "Équilibré"), (t.Quality, "Qualité") })
            if (names.ContainsKey(value)) names[value] = $"{value} ({profile})";
        return names;
    }

    private static double? Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;

    /// <summary>Poids probable d'un réglage (10 : très lourd) et ce qu'il charge, d'après son nom.</summary>
    public static (int Weight, KnobKind Kind) Rank(string label)
    {
        string l = label.ToLowerInvariant();
        if (l.Contains("ray")) return (10, KnobKind.Gpu);
        if (l.Contains("résolution")) return (9, KnobKind.Gpu);
        if (l.Contains("hairworks")) return (7, KnobKind.Gpu);
        if (l.Contains("ombre") || l.Contains("éclairage") || l.Contains("brouillard") || l.Contains("nuage") || l.Contains("volum")) return (6, KnobKind.Gpu);
        if (l.Contains("reflet")) return (5, KnobKind.Gpu);
        if (l.Contains("occlusion") || l.Contains("végétation") || l.Contains("herbe") || l.Contains("feuillage") || l.Contains("terrain")) return (4, KnobKind.Gpu);
        if (l.Contains("distance") || l.Contains("détail") || l.Contains("chargement") || l.Contains("personnages") || l.Contains("foule")) return (3, KnobKind.Cpu);
        if (l.Contains("texture")) return (3, KnobKind.Vram);
        if (l.Contains("filtrage")) return (1, KnobKind.Gpu);
        return (2, KnobKind.Gpu);
    }

    /// <summary>Valeur lisible : « Élevé », « Activé », « Épique »…</summary>
    public static string Show(Knob k, string value) => k.Names != null && k.Names.TryGetValue(value, out var name) ? name : Show(k.Section, value);

    public static string Show(string section, string value)
    {
        if (section == "ScalabilityGroups")
            return value switch { "0" => "Bas", "1" => "Moyen", "2" => "Élevé", "3" => "Épique", "4" => "Cinématique", _ => value };
        return value switch
        {
            "true" => "Activé", "false" => "Désactivé", "Off" => "Désactivé", "Low" => "Bas", "Medium" => "Moyen", "High" => "Élevé",
            "Ultra" => "Ultra", "Insane" => "Extrême", "Psycho" => "Psycho", "Performance" => "Performance", "Balanced" => "Équilibré", "Quality" => "Qualité",
            _ => value,
        };
    }

    // ───────────── Comparaisons honnêtes ─────────────
    private static bool Known(string? a, string? b) => a != null && b != null;

    /// <summary>
    /// Ce qui diffère entre deux parties, hors réglage testé, et rendrait la comparaison trompeuse. Vide : comparables.
    /// <paramref name="env"/> : compter aussi les mises à jour (pilote, Windows, jeu).
    /// </summary>
    public static List<string> Differences(PerfReport a, PerfReport b, bool env = true)
    {
        var why = new List<string>();
        if (a.Power.OtherCard(b.Power))
            why.Add("cartes graphiques différentes ou multiples");
        else if (a.Power.Changed || b.Power.Changed || a.Power.Conflicts(b.Power))
            why.Add("réglage de limite de puissance AMD différent");
        if (GameConfig.Differs(a.FrameGen, b.FrameGen) || a.FrameGenOn != null && b.FrameGenOn != null && a.FrameGenOn != b.FrameGenOn)
            why.Add($"génération d'images différente ({FrameGenShort(a.FrameGenOn)} / {FrameGenShort(b.FrameGenOn)})");
        if (a.Display.Length > 0 && b.Display.Length > 0 && a.Display != b.Display) why.Add($"mode d'affichage différent ({a.Display.ToLowerInvariant()} / {b.Display.ToLowerInvariant()})");
        if (a.AdaptiveNote != null || b.AdaptiveNote != null) why.Add("Essais adaptatifs pendant la partie");
        if (a.Boost != b.Boost) why.Add("Super Boost actif dans une seule des parties");
        if (a.Latency != b.Latency) why.Add("mode Latency actif dans une seule des parties");
        if (a.Hz > 0 && b.Hz > 0 && a.Hz != b.Hz) why.Add($"fréquence de l'écran différente ({a.Hz} / {b.Hz} Hz)");
        if (a.Battery != b.Battery) why.Add("PC sur batterie dans une seule des parties");
        if (a.OtherCpu is double ca && b.OtherCpu is double cb && Math.Abs(ca - cb) > 8) why.Add($"PC plus chargé dans une des parties (autres programmes : {ca:0} % / {cb:0} % du processeur)");
        if (a.OtherDisk is double da && b.OtherDisk is double db && Math.Abs(da - db) > 25) why.Add("disque occupé par d'autres programmes dans une des parties");
        if (a.Signals == default || b.Signals == default)
        {
            if (a.Throttled != b.Throttled) why.Add("signal de température ou de limite CPU dans une seule partie");
        }
        else
        {
            if (a.Signals.HeatSustained(a.Minutes) != b.Signals.HeatSustained(b.Minutes))
                why.Add("température élevée durablement observée dans une seule partie");
            if (a.Signals.Limit.Sustained(a.Minutes) != b.Signals.Limit.Sustained(b.Minutes))
                why.Add("limite CPU durablement observée dans une seule partie");
            if (a.Throttled != b.Throttled && !a.Signals.HeatSustained(a.Minutes) && !b.Signals.HeatSustained(b.Minutes)
                && !a.Signals.Limit.Sustained(a.Minutes) && !b.Signals.Limit.Sustained(b.Minutes))
                why.Add("cumul des alertes de température et de limite CPU différent");
        }
        if (env)
        {
            if (Known(a.Driver, b.Driver) && a.Driver != b.Driver) why.Add("pilote graphique mis à jour entre les deux");
            if (Known(a.Os, b.Os) && a.Os != b.Os) why.Add("Windows mis à jour entre les deux");
            if (Known(a.Build, b.Build) && a.Build != b.Build) why.Add("jeu mis à jour entre les deux");
        }
        return why;
    }

    public static string FrameGenShort(string? fg) => fg == null ? "inconnue" : fg.Length == 0 ? "coupée" : fg;

    public static double Pct(double now, double before) => before > 0 ? (now - before) / before * 100 : 0;

    /// <summary>Parties de référence : les plus récentes, jouées avec les mêmes réglages et dans les mêmes conditions.</summary>
    public sealed record Reference(PerfReport Perf, int Sessions, double Minutes, double Noise, bool NoiseKnown, string? Settings);

    /// <summary>
    /// Référence d'un jeu (parties de ce jeu, de la plus ancienne à la plus récente) : la dernière partie mesurée avec les
    /// réglages actuels (au moins 3 min, réglages inchangés en cours de partie, conditions relevées), et celles d'avant
    /// jouées avec les mêmes réglages et dans les mêmes conditions (au plus 6). Null et la raison s'il n'y en a pas assez.
    /// </summary>
    public static (Reference? Ref, string Why) Baseline(IReadOnlyList<PlaySession> sessions, string? settingsNow)
    {
        // Seules les parties dont les conditions ont été relevées (depuis la 2.17) servent : sans elles, impossible de dire
        // si la génération d'images ou la charge du PC ont changé d'une partie à l'autre.
        var measured = sessions.Where(s => s.Perf is { Fps: > 0, Minutes: >= 3 } && !s.Perf.SettingsChanged && HasContext(s.Perf)).OrderBy(s => s.Start).ToList();
        if (measured.Count == 0)
            return (null, sessions.Any(s => s.Perf is { Fps: > 0, Minutes: >= 3 })
                ? $"Vos anciennes parties ne disent pas si la génération d'images ou la charge du PC ont changé : jouez au moins {MinMinutes:0} minutes avec vos réglages actuels pour une référence fiable."
                : $"Jouez au moins {MinMinutes:0} minutes avec vos réglages actuels : le Labo s'en sert de référence.");
        // Dernière partie jouée avec les réglages actuels (après un essai remis : celles d'avant l'essai).
        int anchor = measured.FindLastIndex(s => settingsNow == null || s.Perf!.Settings == null || s.Perf.Settings == settingsNow);
        if (anchor < 0)
            return (null, $"Vos réglages ont changé depuis la dernière partie : jouez-en une d'au moins {MinMinutes:0} minutes avec les nouveaux pour servir de référence.");
        var last = measured[anchor].Perf!;
        if (last.Power.Mixed || last.Power.Changed)
            return (null, "Carte graphique ou limite de puissance différente pendant le suivi. Rejouez avec la même carte et le même réglage de puissance.");
        var group = new List<PerfReport> { last };
        // Parties d'avant, sur 60 jours : celles jouées dans d'autres conditions (génération d'images, pilote…) sont sautées.
        for (int i = anchor - 1; i >= 0 && group.Count < 6 && (measured[anchor].Start - measured[i].Start).TotalDays <= 60; i--)
        {
            var p = measured[i].Perf!;
            if (p.Settings != last.Settings || Differences(last, p).Count > 0 ||
                group.Any(member => member.Power.Conflicts(p.Power) || member.Power.OtherCard(p.Power))) continue;
            group.Add(p);
        }
        double minutes = group.Sum(p => p.Minutes);
        if (minutes < MinMinutes)
            return (null, $"Encore {Math.Ceiling(MinMinutes - minutes):0} min de jeu avec ces réglages pour avoir une référence fiable ({minutes:0} min mesurées).");
        PerfReport? avg = null;
        foreach (var p in group) avg = PerfReport.Merge(avg, p);
        var longEnough = group.Where(p => p.Minutes >= 4).ToList();
        bool known = longEnough.Count >= 2;
        double noise = known ? Math.Max(4, longEnough.Max(p => Math.Abs(Pct(p.Fps, avg!.Fps)))) : 6;
        return (new Reference(avg!, group.Count, minutes, Math.Round(noise, 1), known, last.Settings), "");
    }

    /// <summary>Partie mesurée avec ses conditions (génération d'images, pilote, Windows, charge du PC).</summary>
    public static bool HasContext(PerfReport p) => p.FrameGenOn != null || p.Os != null || p.Driver != null || p.OtherCpu != null;

    /// <summary>Objectif atteint : images/s moyennes au moins à l'objectif (à 3 % près) et 1 % low à au moins 70 % de l'objectif.</summary>
    public static bool Met(PerfReport p, int target) => target > 0 && p.Fps >= target * 0.97 && p.Low1 >= target * 0.7;

    /// <summary>Large marge : 20 % d'images en plus et un 1 % low au-dessus de 85 % de l'objectif.</summary>
    public static bool Margin(PerfReport p, int target) => target > 0 && p.Fps >= target * 1.2 && p.Low1 >= target * 0.85;

    // ───────────── Proposition ─────────────
    public sealed record Proposal(Knob Knob, int To, bool Raise, string Why)
    {
        public string From => Knob.Current;
        public string ToValue => Knob.Steps[To];
    }

    /// <summary>
    /// Sous l'objectif, privilégier la mémoire vidéo en cas d'incident, puis le composant chargé.
    /// Sans diagnostic fiable, laisser l'utilisateur explorer un essai. Avec une large marge, un cran plus beau (en
    /// commençant par défaire ce que le Labo avait baissé). Un réglage déjà essayé sans succès n'est pas reproposé avant
    /// 60 jours. Null et la raison sinon.
    /// </summary>
    public static (Proposal? Proposal, string Why) Propose(LaboGame st, IReadOnlyList<Knob> knobs, Reference r, bool explore = false)
    {
        if (st.Target <= 0) return (null, "Choisissez votre objectif d'images par seconde.");
        if (knobs.Count == 0) return (null, "Aucun réglage connu à essayer sur ce jeu.");
        if (r.Noise > MaxNoise)
            return (null, $"Vos parties varient trop entre elles (±{r.Noise:0} %) pour juger un réglage : jouez plutôt au même endroit, ou utilisez le test précis du Super Boost.");
        var p = r.Perf;
        string level = $"{p.Fps:0} images/s, 1 % low {p.Low1:0}";
        bool Recent(Knob k, int to) => st.History.Any(h => h.Id == k.Id && h.To == k.Steps[to] && h.Verdict != "gardé" && (DateTime.Now - h.When).TotalDays < 60);
        bool vram = p.Pressure.Video.Samples > 0 ? p.Pressure.Video.Associated :
            p.Incidents?.Any(i => i.Cause == "vram") == true || p.StutterCauses?.ContainsKey("vram") == true;
        if (!Met(p, st.Target))
        {
            bool covered = p.Load.Covers(r.Minutes);
            bool cpuPressure = covered && p.Load.CpuPressure;
            bool gpuPressure = covered && p.Load.GpuPressure;
            bool Preferred(Knob k) => cpuPressure ? k.Kind == KnobKind.Cpu :
                gpuPressure ? k.Kind == KnobKind.Gpu : k.Kind != KnobKind.Cpu;
            var pick = knobs.Where(k => k.Index > 0 && !Recent(k, k.Index - 1))
                .OrderByDescending(k => vram && k.Kind == KnobKind.Vram)
                .ThenByDescending(Preferred)
                .ThenByDescending(k => k.Weight).FirstOrDefault();
            if (pick == null) return (null, $"Objectif non atteint ({level}), et tous les réglages connus sont déjà au plus léger ou ont déjà été essayés.");
            bool tryVram = vram && pick.Kind == KnobKind.Vram;
            if (!tryVram)
            {
                if (explore && !cpuPressure && !gpuPressure)
                    return (new Proposal(pick, pick.Index - 1, false,
                        "Essai exploratoire sans diagnostic matériel concluant. Comparez les mêmes scènes avant et après."), "");
                if (!covered)
                    return (null, $"Objectif non atteint ({level}). Les mesures CPU et GPU sont insuffisantes pour choisir un réglage. Vérifiez les capteurs puis rejouez avec les mesures activées.");
                if (cpuPressure && pick.Kind != KnobKind.Cpu)
                    return (null, $"Objectif non atteint ({level}). Charge CPU élevée avec une marge GPU. Vérifiez les tâches en arrière-plan et la limite de FPS.");
                if (gpuPressure && pick.Kind != KnobKind.Gpu)
                    return (null, $"Objectif non atteint ({level}). GPU très chargé. Aucun réglage GPU disponible à tester. Comparez la même scène avec une résolution de rendu réduite.");
                if (!cpuPressure && !gpuPressure)
                    return (null, $"Objectif non atteint ({level}). La charge système ne permet pas de trancher. Vérifiez la limite de FPS et la synchronisation verticale avant de réduire la qualité.");
            }
            string why = $"Objectif de {st.Target} images/s non atteint ({level}). "
                + (tryVram ? "Des saccades ont coïncidé avec une forte occupation de la mémoire vidéo. Comparez la même scène avant et après."
                    : cpuPressure ? "Charge CPU élevée avec une marge GPU. Vérifiez les tâches en arrière-plan avant cet essai."
                    : "GPU très chargé. Comparez la même scène en gardant les mêmes applications ouvertes.");
            return (new Proposal(pick, pick.Index - 1, false, why), "");
        }
        if (!Margin(p, st.Target)) return (null, $"Objectif atteint ({level}) : rien à changer.");
        // De la marge : d'abord remonter ce que le Labo a baissé, puis le réglage le moins coûteux.
        var undo = st.History.Where(h => h.Verdict == "gardé" && !h.Raise).OrderByDescending(h => h.When)
            .Select(h => knobs.FirstOrDefault(k => k.Id == h.Id && k.Current == h.To)).FirstOrDefault(k => k != null && k.Index < k.Steps.Count - 1 && !Recent(k, k.Index + 1));
        var up = undo ?? knobs.Where(k => k.Index < k.Steps.Count - 1 && !Recent(k, k.Index + 1) && !(vram && k.Kind == KnobKind.Vram))
            .OrderBy(k => k.Weight).FirstOrDefault();
        if (up == null) return (null, $"Objectif largement atteint ({level}) : le Labo ne connaît pas de cran plus beau pour les réglages de ce jeu.");
        return (new Proposal(up, up.Index + 1, true, $"Objectif largement atteint ({level}) : de la marge pour une plus belle image."), "");
    }

    // ───────────── Essai ─────────────
    /// <summary>Écrit le réglage proposé (jeu fermé, aucun profil de lancement). Message d'erreur, ou vide si l'essai a commencé.</summary>
    public static string Apply(Game g, Proposal p, Reference r)
    {
        if (g.IsRunning) return "Fermez le jeu pour lancer l'essai.";
        if (g.Settings.Profile != LaunchProfile.None) return "Le Labo travaille sur vos propres réglages : choisissez « Mes réglages » comme profil de lancement.";
        lock (Gate)
        {
            var st = Edit(g);
            if (st.Trial != null) return "Un essai est déjà en cours.";
            var k = p.Knob;
            try
            {
                if (GameProfiles.Open(k.Place) is not { } doc) return "Fichier de réglages du jeu introuvable ou en lecture seule.";
                string? current = doc.Get(k.Section, k.Key);
                if (current != k.Current) return "Ce réglage a changé depuis : rouvrez la fiche du jeu.";
                KeepCopy(k.Place);
                // L'essai est enregistré avant d'écrire : une coupure ne fait pas perdre la valeur d'origine.
                st.Trial = new LaboTrial
                {
                    Place = k.Place, Section = k.Section, Key = k.Key, Label = k.Label, Original = current, Written = p.ToValue, Raise = p.Raise,
                    OriginalText = Show(k, current), WrittenText = Show(k, p.ToValue),
                    Applied = DateTime.Now, Baseline = r.Perf, BaselineMinutes = r.Minutes, BaselineSessions = r.Sessions, Noise = r.Noise,
                };
                Store.SaveJournal(StateFile, States);
                if (!doc.Set(k.Section, k.Key, p.ToValue)) { st.Trial = null; Save(); return "Le fichier de réglages du jeu a refusé la valeur."; }
                doc.Save();
                try { st.Trial.Expected = ReadPrint(g)?.Settings; } catch (Exception e) { Log.Error("Labo / empreinte après écriture", e); }
                Save();
                Log.Info($"Labo : essai sur {g.Name}, {k.Label} {Show(k, k.Current)} → {Show(k, p.ToValue)}.");
            }
            catch (Exception e)
            {
                Log.Error("Labo / essai sur " + g.Name, e);
                if (st.Trial is { } t && !TryRestore(t)) t.PendingRestore = true; else st.Trial = null;
                Save();
                return "L'essai n'a pas pu être écrit : " + e.Message;
            }
        }
        Changed?.Invoke(g.Id);
        return "";
    }

    /// <summary>Arrête l'essai et remet la valeur d'origine (si le jeu ne l'a pas déjà changée). Message, vide si tout va bien.</summary>
    public static string Cancel(Game g, string why = "annulé à la main")
    {
        if (g.IsRunning) return "Fermez le jeu pour remettre le réglage.";
        string? status;
        lock (Gate)
        {
            if (!States.TryGetValue(g.Id, out var st) || st.Trial is not { } t) return "";
            status = CancelOrRetry(st, t, why);
            Save();
        }
        Changed?.Invoke(g.Id);
        if (status == null) return "Réglage inaccessible. Le Labo réessaiera à la prochaine occasion.";
        Log.Info($"Labo : {g.Name} · {status}");
        return "";
    }

    /// <summary>
    /// Restauration en attente alors que le réglage est introuvable : fichier du jeu supprimé, ou clé retirée d'un fichier
    /// lisible. Le Labo continue de réessayer (la clé peut revenir avec la valeur de l'essai) ; l'utilisateur peut alors
    /// terminer l'essai lui-même. Un fichier en lecture seule n'en fait pas partie : il suffit de le rendre modifiable.
    /// </summary>
    internal static bool Unreachable(LaboTrial t)
    {
        if (!t.PendingRestore || string.IsNullOrWhiteSpace(t.Place)) return false;
        try
        {
            string path = Real(t.Place);
            if (path.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase))
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path[5..], false);
                return key == null || !key.GetValueNames().Contains(t.Key, StringComparer.OrdinalIgnoreCase);
            }
            // File.Exists renvoie aussi faux en cas de refus d’accès. Seule une absence confirmée autorise l’abandon.
            try { _ = File.GetAttributes(path); }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            return GameProfiles.Open(t.Place) is { } doc && doc.Get(t.Section, t.Key) == null;
        }
        catch { return false; }
    }

    /// <summary>Termine, à la demande de l'utilisateur, un essai dont le réglage a disparu. Rien n'est écrit dans le jeu.</summary>
    public static string Abandon(Game g)
    {
        if (g.IsRunning) return "Fermez le jeu pour terminer l'essai.";
        lock (Gate)
        {
            if (!States.TryGetValue(g.Id, out var st) || st.Trial is not { } t) return "";
            if (!Unreachable(t)) return "Le réglage est de nouveau accessible : utilisez « Réessayer la restauration ».";
            string note = (t.RestoreReason is { Length: > 0 } reason ? reason + " · " : "") + "Abandonné à la main : réglage introuvable, rien n'a été modifié.";
            End(st, t, "annulé", t.PendingFpsGain, t.PendingLowGain, note);
            Save();
        }
        Changed?.Invoke(g.Id);
        Log.Info($"Labo : {g.Name} · essai abandonné, réglage introuvable dans les fichiers du jeu.");
        return "";
    }

    internal static string? CancelOrRetry(LaboGame st, LaboTrial t, string why)
    {
        if (!t.PendingRestore)
        {
            t.PendingRestore = true;
            t.CancelRequested = true;
            t.RestoreReason = why;
        }
        return RetryRestore(st, t);
    }

    private static string? Current(LaboTrial t)
    {
        try { return GameProfiles.Open(t.Place)?.Get(t.Section, t.Key); } catch { return null; }
    }

    /// <summary>Remet la valeur d'origine si le fichier contient encore celle de l'essai. Vrai si c'est fait (ou rien à faire).</summary>
    private static bool TryRestore(LaboTrial t)
    {
        try
        {
            if (GameProfiles.Open(t.Place) is not { } doc) return false;
            if (doc.Get(t.Section, t.Key) is not string value) return false;
            if (value != t.Written) return true;   // changé depuis par le jeu ou par vous : on n'y touche pas
            if (!doc.Set(t.Section, t.Key, t.Original)) return false;
            doc.Save();
            return Current(t) == t.Original;
        }
        catch (Exception e) { Log.Error("Labo / remise du réglage " + t.Label, e); return false; }
    }

    private static void End(LaboGame st, LaboTrial t, string verdict, double? fps, double? low, string note)
    {
        st.History.Add(new LaboResult
        {
            When = DateTime.Now, Id = t.Place + "|" + t.Section + "|" + t.Key, Label = t.Label, From = t.Original, To = t.Written, Raise = t.Raise,
            FromText = t.Text(t.Original), ToText = t.Text(t.Written),
            Verdict = verdict, FpsGain = fps is double f ? Math.Round(f, 1) : null, LowGain = low is double l ? Math.Round(l, 1) : null, Note = note,
            Sessions = t.TestSessions, BeforeFps = t.Baseline.Fps, BeforeLow = t.Baseline.Low1,
            AfterFps = t.Test?.Fps ?? 0, AfterLow = t.Test?.Low1 ?? 0,
        });
        if (st.History.Count > 30) st.History.RemoveRange(0, st.History.Count - 30);
        st.Trial = null;
    }

    /// <summary>Emplacement réellement ouvert (les essais travaillent sur une copie).</summary>
    private static string Real(string place) => GameProfiles.Redirect?.Invoke(place) ?? place;

    /// <summary>Copie du fichier de réglages d'origine, la toute première fois que le Labo y touche.</summary>
    private static void KeepCopy(string place)
    {
        if (place.StartsWith("HKCU\\")) return;
        Directory.CreateDirectory(CopyDir);
        string copy = Path.Combine(CopyDir, Fmt.ShortHash(place) + "_" + Path.GetFileName(place));
        if (!File.Exists(copy)) File.Copy(Real(place), copy);
    }

    // ───────────── Après chaque partie ─────────────
    /// <summary>Branche le Labo sur la fin des parties et finit les remises en attente.</summary>
    public static void Attach()
    {
        Notify = (title, text) => { try { App.Tray.Notify(title, text); } catch { } };
        App.Play.Ended += (key, _) => Task.Run(() =>
        {
            try { OnEnded(key, App.Library.Snapshot().ToList(), App.Play.Sessions); }
            catch (Exception e) { Log.Error("Labo / fin de partie", e); }
        });
        Task.Run(() =>
        {
            try
            {
                var games = App.Library.Snapshot();
                lock (Gate)
                    foreach (var (id, st) in States)
                        if (st.Trial is { PendingRestore: true } t && games.FirstOrDefault(x => x.Id == id) is { IsRunning: false } && RetryRestore(st, t) != null)
                            Save();
            }
            catch (Exception e) { Log.Error("Labo / remises en attente", e); }
        });
    }

    /// <summary>Une partie vient de finir : juge l'essai en cours de ce jeu et cherche une baisse après une mise à jour.</summary>
    public static void OnEnded(string key, IReadOnlyList<Game> games, IReadOnlyList<PlaySession> all)
    {
        if (!key.StartsWith("pc:")) return;
        var g = games.FirstOrDefault(x => "pc:" + x.Id == key);
        if (g == null || !GameProfiles.Allowed(g)) return;
        var sessions = all.Where(s => s.Key == key).OrderBy(s => s.Start).ToList();
        string? message = null;
        lock (Gate)
        {
            if (States.TryGetValue(g.Id, out var st) && st.Trial is { } t && sessions.LastOrDefault() is { } last)
                message = Judge(g, st, t, last);
            if (Regression(g, sessions) is { } alert)
            {
                var s2 = Edit(g);
                bool fresh = s2.Alert?.Key != alert.Key;
                if (alert.Key != s2.AlertSeen)
                {
                    s2.Alert = alert;
                    if (fresh && alert.Bad) Notify?.Invoke("Labo · " + g.Name, alert.Text);
                }
            }
            Save();
        }
        if (message != null) Notify?.Invoke("Labo · " + g.Name, message);
        Changed?.Invoke(g.Id);
    }

    private static string? RetryRestore(LaboGame st, LaboTrial t)
    {
        if (!TryRestore(t) || Current(t) is not string value) return null;
        bool restored = value == t.Original;
        if (!restored && value == t.Written) return null;
        string status = restored ? "Réglage d’origine vérifié." : "Changement externe conservé.";
        string note = t.RestoreReason is { Length: > 0 } reason ? $"{reason} · {status}" : status;
        End(st, t, restored && !t.CancelRequested ? "remis" : "annulé", t.PendingFpsGain, t.PendingLowGain, note);
        return $"{t.Label} · {note}";
    }

    /// <summary>Juge l'essai avec la partie qui vient de finir. Message à notifier quand l'essai se termine, sinon null.</summary>
    internal static string? Judge(Game g, LaboGame st, LaboTrial t, PlaySession s)
    {
        if (t.PendingRestore) return RetryRestore(st, t);
        if (s.Start < t.Applied || s.Start <= t.LastSession || s.Perf is not { Fps: > 0 } p) return null;
        t.LastSession = s.Start;
        string day = s.Start.ToString("d MMM HH:mm", CultureInfo.GetCultureInfo("fr-FR"));
        if (p.Minutes < 3) { t.Ignore($"{day} : partie trop courte ({p.Minutes:0.#} min)"); return null; }
        string? now = Current(t);
        string Label(string v) => t.Text(v);
        if (now == null) { t.Ignore($"{day} : fichier de réglages du jeu illisible"); return null; }
        if (now != t.Written)
        {
            End(st, t, "annulé", null, null, $"le jeu affiche maintenant « {Label(now)} » : changé dans le jeu ou remis par le jeu lui-même");
            Log.Info($"Labo : essai arrêté sur {g.Name}, {t.Label} n'est plus à la valeur essayée.");
            return $"Essai « {t.Label} » arrêté : le réglage a été changé dans le jeu.";
        }
        if (p.SettingsChanged) { t.Ignore($"{day} : réglages changés pendant la partie"); return null; }
        if (t.Expected != null && p.Settings != null && p.Settings != t.Expected)
        {
            t.PendingRestore = true;
            t.RestoreReason = "D’autres réglages ont changé pendant l’essai.";
            return RetryRestore(st, t) ?? $"{t.Label} · {t.RestoreReason} Restauration en attente.";
        }
        var diffs = Differences(t.Baseline, p);
        if (t.Expected != null && p.Settings == null) diffs.Add("réglages de la partie non vérifiés");
        if (p.Low1 <= 0) diffs.Add("1 % low indisponible");
        if (t.Test is { } previous && (previous.Power.OtherCard(p.Power) || previous.Power.Changed ||
            previous.Power.Conflicts(p.Power)))
            diffs.Add("carte graphique ou limite AMD différente des premières mesures de l’essai");
        if (diffs.Count > 0) { t.Ignore($"{day} : " + string.Join(", ", diffs)); return null; }

        double n = Math.Max(4, t.Noise);
        double sessionFps = Pct(p.Fps, t.Baseline.Fps);
        double sessionLow = Pct(p.Low1, t.Baseline.Low1);
        if (Math.Abs(sessionFps) > 60)
        {
            t.Ignore($"{day} · écart de {sessionFps:+0;−0} % trop élevé pour isoler l’effet du réglage");
            if (++t.Resets < 3) return null;
            t.PendingRestore = true;
            t.RestoreReason = "Trois écarts extrêmes.";
            return RetryRestore(st, t) ?? "Trois écarts extrêmes. Restauration en attente.";
        }
        if (sessionFps >= n && sessionLow > -1.5 * n) t.FpsWins++;
        if (sessionLow >= 1.5 * n && sessionFps > -n / 2) t.LowWins++;
        t.Test = PerfReport.Merge(t.Test, p);
        t.TestMinutes += p.Minutes;
        t.TestSessions++;
        if (t.Progress < 1) return null;

        var test = t.Test!;
        double fps = Pct(test.Fps, t.Baseline.Fps), low = Pct(test.Low1, t.Baseline.Low1);
        string gains = $"{fps:+0;−0} % d'images/s, 1 % low {low:+0;−0} %";
        string note;
        bool keep;
        if (t.Baseline.Low1 <= 0 || low <= -1.5 * n || fps <= -n)
        {
            keep = false;
            note = t.Baseline.Low1 <= 0 ? "1 % low de référence indisponible" :
                low <= -1.5 * n ? "baisse du 1 % low" : "baisse des FPS moyens";
        }
        else if (!t.Raise)
        {
            keep = fps >= n && t.FpsWins >= 2 || low >= 1.5 * n && fps > -n / 2 && t.LowWins >= 2;
            note = keep ? "gain confirmé sur plusieurs parties" : fps >= n || low >= 1.5 * n
                ? "gain non confirmé sur plusieurs parties" : $"gain sous le seuil de comparaison (FPS ±{n:0.#} %, 1 % low ±{1.5*n:0.#} %)";
        }
        else
        {
            bool worse = st.Target > 0 && !Met(test, st.Target);
            keep = !worse;
            note = keep ? "plus belle image sans perte mesurable" : st.Target > 0 && !Met(test, st.Target) ? "l'objectif n'est plus atteint" : "trop coûteux";
        }
        string from = Label(t.Original), to = Label(t.Written);
        if (!keep)
        {
            t.PendingRestore = true;
            t.RestoreReason = note;
            t.PendingFpsGain = fps;
            t.PendingLowGain = low;
            string status = RetryRestore(st, t) ?? $"{t.Label} · {note}. Restauration en attente.";
            Log.Info($"Labo : {g.Name}, {gains} · {status}");
            return $"{gains} · {status}";
        }
        End(st, t, "gardé", fps, low, note);
        Log.Info($"Labo : {g.Name}, {t.Label} {from} → {to} : {gains} → gardé ({note}).");
        return $"{t.Label} {from} → {to} : {gains}. Réglage gardé ({note}).";
    }

    // ───────────── Baisse après une mise à jour ─────────────
    /// <summary>
    /// Compare les parties jouées depuis une mise à jour du pilote, de Windows ou du jeu à celles d'avant, à réglages et
    /// conditions égaux. Alerte si l'écart dépasse 10 % et l'écart habituel entre parties ; null sinon.
    /// </summary>
    public static LaboAlert? Regression(Game g, IReadOnlyList<PlaySession> sessions)
    {
        var measured = sessions.Where(s => s.Perf is { Fps: > 0, Minutes: >= 5 } && !s.Perf.SettingsChanged).OrderBy(s => s.Start).ToList();
        if (measured.Count < 3) return null;
        var last = measured[^1].Perf!;
        string Env(PerfReport p) => $"{p.Driver}|{p.Os}|{p.Build}";
        bool Same(PerfReport p) => p.Settings == last.Settings && Differences(last, p, env: false).Count == 0;
        // Parties d'après (même environnement que la dernière) et d'avant (environnement connu et différent).
        var after = new List<PerfReport>();
        int i = measured.Count - 1;
        for (; i >= 0 && Env(measured[i].Perf!) == Env(last); i--) if (Same(measured[i].Perf!)) after.Add(measured[i].Perf!);
        if (i < 0) return null;
        var prev = measured[i].Perf!;
        if (prev.Driver == null && prev.Os == null && prev.Build == null || last.Driver == null && last.Os == null && last.Build == null) return null;
        var before = new List<PerfReport>();
        for (; i >= 0 && before.Count < 5 && Env(measured[i].Perf!) == Env(prev); i--) if (Same(measured[i].Perf!)) before.Add(measured[i].Perf!);
        if (before.Count < 2 || before.Sum(p => p.Minutes) < 15 || after.Count == 0) return null;
        PerfReport? b = null, a = null;
        foreach (var p in before) b = PerfReport.Merge(b, p);
        foreach (var p in after) a = PerfReport.Merge(a, p);
        if (a!.Power.Merge(b!.Power) is { Mixed: true } or { Changed: true }) return null;
        double noise = Math.Max(5, before.Where(p => p.Minutes >= 4).Select(p => Math.Abs(Pct(p.Fps, b!.Fps))).DefaultIfEmpty(5).Max());
        double delta = Pct(a!.Fps, b!.Fps);
        if (Math.Abs(delta) < Math.Max(10, noise + 5)) return null;
        var what = new List<string>();
        if (Known(prev.Driver, last.Driver) && prev.Driver != last.Driver)
        {
            string from = DriverVersion(prev.Driver!), to = DriverVersion(last.Driver!);
            if (from.StartsWith("Adrenalin ") && to.StartsWith("Adrenalin ")) to = to[10..];
            what.Add($"la mise à jour du pilote graphique ({from} → {to})");
        }
        if (Known(prev.Os, last.Os) && prev.Os != last.Os) what.Add($"la mise à jour de Windows ({prev.Os} → {last.Os})");
        if (Known(prev.Build, last.Build) && prev.Build != last.Build) what.Add("la mise à jour du jeu");
        if (what.Count == 0) return null;
        bool bad = delta < 0;
        string text = $"Depuis {string.Join(" et ", what)}, {g.Name} tourne à {a.Fps:0} images/s au lieu de {b.Fps:0} ({delta:+0;−0} %), "
            + $"à réglages et conditions égaux ({after.Count} partie{(after.Count > 1 ? "s" : "")} depuis, {before.Count} avant)."
            + (after.Count == 1 ? " À confirmer sur une autre partie." : "");
        return new LaboAlert { When = DateTime.Now, Key = Env(prev) + ">" + Env(last), Text = text, Bad = bad };
    }

    /// <summary>Version du pilote seule : « Adrenalin 26.11.2 », « 581.57 ».</summary>
    public static string DriverVersion(string driver) => driver.Contains(" · ") ? driver[(driver.LastIndexOf(" · ") + 3)..] : driver;

    /// <summary>Un profil de lancement va écrire les réglages du jeu : l'essai en cours est arrêté et sa valeur remise d'abord.</summary>
    public static void BeforeProfile(Game g)
    {
        bool trial;
        lock (Gate) trial = States.TryGetValue(g.Id, out var st) && st.Trial != null;
        if (trial) Cancel(g, "profil de lancement choisi");
    }
}
