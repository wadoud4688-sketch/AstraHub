using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

public record AudioTheme(string Id, string Name, string Icon, string Description, AudioValues Values, EqFilter[]? Signature = null)
{
    public EqFilter[] Filters => Signature ?? Array.Empty<EqFilter>();
}

/// <summary>
/// Equalizer APO (gratuit, open source), pour qui l'a déjà : AstraHub y écrit son propre fichier de réglages, inclus dans la
/// configuration existante sans la modifier. Il n'agit que sur les sorties choisies à son installation
/// (<see cref="SoundEngine.HasEqualizerApo"/>) ; ailleurs, et pour l'amplificateur, c'est le moteur d'AstraHub (<see cref="SoundEngine"/>).
/// </summary>
public static class EqualizerApo
{
    public const string Website = "https://sourceforge.net/projects/equalizerapo/";
    public const string FileName = "astrahub.txt";
    private const string IncludeLine = "Include: " + FileName;
    public static readonly int[] Frequencies = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

    /// <summary>Dossier de configuration imposé (tests). Sinon lu dans le registre d'Equalizer APO.</summary>
    public static string? ConfigDirOverride { get; set; }

    public static string? ConfigDir
    {
        get
        {
            if (ConfigDirOverride != null) return Directory.Exists(ConfigDirOverride) ? ConfigDirOverride : null;
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = root.OpenSubKey(@"SOFTWARE\EqualizerAPO");
                if (key?.GetValue("ConfigPath") is string path && Directory.Exists(path)) return path;
                if (key?.GetValue("InstallPath") is string install && Directory.Exists(Path.Combine(install, "config"))) return Path.Combine(install, "config");
            }
            catch { }
            return null;
        }
    }

    public static bool Installed => ConfigDir != null;

    /// <summary>Vrai si la configuration d'Equalizer APO inclut le fichier d'AstraHub.</summary>
    public static bool IsHooked
    {
        get
        {
            try
            {
                string? dir = ConfigDir;
                return dir != null && File.Exists(Path.Combine(dir, "config.txt"))
                    && File.ReadAllLines(Path.Combine(dir, "config.txt")).Any(l => l.Trim().Equals(IncludeLine, StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// Vrai si la configuration d'exemple livrée avec Equalizer APO est encore active : elle ajoute son propre
    /// préampli de -6 dB et des filtres de démonstration par-dessus les réglages d'AstraHub.
    /// </summary>
    public static bool HasExample
    {
        get
        {
            try
            {
                string? dir = ConfigDir;
                return dir != null && File.Exists(Path.Combine(dir, "config.txt"))
                    && File.ReadAllLines(Path.Combine(dir, "config.txt")).Any(l => l.Trim().Equals("Include: example.txt", StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }
    }

    /// <summary>Met en commentaire les deux lignes d'exemple (préampli de -6 dB et inclusion). Une copie de config.txt est gardée à côté.</summary>
    public static (bool ok, string message) DisableExample()
    {
        string? dir = ConfigDir;
        if (dir == null) return (false, "Equalizer APO n'est pas installé.");
        try
        {
            string config = Path.Combine(dir, "config.txt"), backup = Path.Combine(dir, "config.avant-astrahub.txt");
            if (!File.Exists(backup)) File.Copy(config, backup);
            var lines = File.ReadAllText(config).Replace("\r\n", "\n").Split('\n').ToList();
            int include = lines.FindIndex(l => l.Trim().Equals("Include: example.txt", StringComparison.OrdinalIgnoreCase));
            if (include < 0) return (true, "La configuration d'exemple est déjà désactivée.");
            lines[include] = "# " + lines[include].Trim() + "   (désactivé par AstraHub)";
            // Le préampli d'origine de -6 dB n'est neutralisé que s'il précède directement l'exemple, comme à l'installation.
            if (include > 0 && Regex.IsMatch(lines[include - 1].Trim(), @"^Preamp:\s*-6(\.0+)?\s*dB$", RegexOptions.IgnoreCase))
                lines[include - 1] = "# " + lines[include - 1].Trim() + "   (désactivé par AstraHub)";
            File.WriteAllText(config, string.Join("\r\n", lines), new UTF8Encoding(false));
            return (true, "Configuration d'exemple désactivée (copie : config.avant-astrahub.txt).");
        }
        catch (UnauthorizedAccessException) { return (false, "Écriture refusée dans le dossier d'Equalizer APO (droits administrateur requis)."); }
        catch (Exception e) { Log.Error("Equalizer APO", e); return (false, "Égaliseur : " + e.Message); }
    }

    public static string BuildFile(double[] bands, double preamp, IReadOnlyList<EqFilter>? filters = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("# Fichier géré par AstraHub : il est réécrit à chaque changement de thème ou de curseur.\r\n");
        sb.Append("Preamp: ").Append(preamp.ToString("0.0", inv)).Append(" dB\r\n");
        foreach (var f in (filters ?? Array.Empty<EqFilter>()).Concat(EqCurve.BandFilters(bands))) if (f.Gain != 0) sb.Append(f.ToApo()).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>Écrit les réglages et s'assure qu'ils sont inclus dans config.txt (dont le reste n'est pas touché).</summary>
    /// <param name="preamp">Préampli choisi par l'utilisateur ; la compensation anti-saturation s'y ajoute.</param>
    public static (bool ok, string message) Apply(double[] bands, double preamp, IReadOnlyList<EqFilter>? filters = null)
    {
        string? dir = ConfigDir;
        if (dir == null) return (false, "Equalizer APO n'est pas installé.");
        try
        {
            filters ??= Array.Empty<EqFilter>();
            double total = Math.Round(preamp + EqCurve.AutoPreamp(bands, filters), 1);
            File.WriteAllText(Path.Combine(dir, FileName), BuildFile(bands, total, filters), new UTF8Encoding(false));
            string config = Path.Combine(dir, "config.txt");
            if (!IsHooked)
            {
                string existing = File.Exists(config) ? File.ReadAllText(config) : "";
                string separator = existing.Length == 0 || existing.EndsWith('\n') ? "" : "\r\n";
                File.AppendAllText(config, separator + IncludeLine + "\r\n");
            }
            return (true, "Égaliseur appliqué.");
        }
        catch (UnauthorizedAccessException) { return (false, "Écriture refusée dans le dossier d'Equalizer APO (droits administrateur requis)."); }
        catch (Exception e) { Log.Error("Equalizer APO", e); return (false, "Égaliseur : " + e.Message); }
    }

    /// <summary>Retire la ligne d'inclusion et le fichier d'AstraHub : la configuration redevient celle d'avant.</summary>
    public static (bool ok, string message) Remove()
    {
        string? dir = ConfigDir;
        if (dir == null) return (true, "");
        try
        {
            string config = Path.Combine(dir, "config.txt");
            if (File.Exists(config))
            {
                string text = File.ReadAllText(config);
                var kept = text.Replace("\r\n", "\n").Split('\n').Where(l => !l.Trim().Equals(IncludeLine, StringComparison.OrdinalIgnoreCase)).ToList();
                string result = string.Join("\r\n", kept);
                if (result != text.Replace("\r\n", "\n").Replace("\n", "\r\n")) File.WriteAllText(config, result, new UTF8Encoding(false));
            }
            string file = Path.Combine(dir, FileName);
            if (File.Exists(file)) File.Delete(file);
            return (true, "Égaliseur retiré.");
        }
        catch (UnauthorizedAccessException) { return (false, "Écriture refusée dans le dossier d'Equalizer APO (droits administrateur requis)."); }
        catch (Exception e) { Log.Error("Equalizer APO", e); return (false, "Égaliseur : " + e.Message); }
    }
}

/// <summary>
/// Thèmes sonores (onglet « Dolby Atmos ») : une courbe d'égalisation et un mode de son spatial par usage.
/// Le son spatial Dolby Atmos lui-même est fourni par l'application Dolby Access et sa licence ; AstraHub
/// l'active quand Windows l'accepte, sinon il prend le meilleur format disponible.
/// </summary>
public class AudioService
{
    public const string SpatialOff = "{00000000-0000-0000-0000-000000000000}";

    public static readonly AudioTheme[] Themes =
    {
        new("defaut", "Défaut", "", "Son d'origine : rien n'est changé, et le son 3D reste tel que vous l'aviez réglé.",
            new AudioValues()),
        new("musique", "Musique", "", "Courbe en V classique : graves pleins et percutants, aigus brillants, médiums naturels, stéréo pure sans effet 3D.",
            new AudioValues { Spatial = "off" }, new EqFilter[]
            {
                new("LSC", 105, 5, 0.71, "graves"),
                new("PK", 50, 2, 1.0, "percussion"),
                new("PK", 250, -1.5, 1.0, "chaleur maîtrisée"),
                new("PK", 2800, -1.5, 1.5, "moins de fatigue"),
                new("HSC", 9000, 4, 0.71, "brillance"),
            }),
        new("jeux", "Jeux", "", "Pas, tirs et rechargements mis en avant, grondements et explosions atténués pour qu'ils ne masquent plus rien, son 3D pour situer les ennemis.",
            new AudioValues { Spatial = "auto" }, new EqFilter[]
            {
                new("LSC", 120, -7, 0.71, "grondements, explosions"),
                new("PK", 300, -3, 1.0, "son étouffé"),
                new("PK", 2500, 6, 1.2, "pas"),
                new("PK", 4500, 5, 1.4, "tirs, rechargements"),
                new("PK", 7500, 2, 2.0, "détails"),
                new("HSC", 12000, -2, 0.71, "souffle"),
            }),
        new("film", "Film", "", "Explosions et effets amples, dialogues nets et intelligibles, ambiances aérées, son 3D activé.",
            new AudioValues { Spatial = "auto" }, new EqFilter[]
            {
                new("LSC", 80, 6, 0.71, "explosions, effets"),
                new("PK", 300, -2.5, 1.0, "son étouffé"),
                new("PK", 2000, 4, 1.0, "dialogues"),
                new("PK", 5000, 1.5, 2.0, "présence"),
                new("HSC", 12000, 2, 0.71, "ambiances"),
            }),
        new(CustomId, "Personnalisé", "", "Votre propre réglage : courbe libre et son 3D de votre choix, gardés d'une session à l'autre.",
            new AudioValues()),
    };

    public const string CustomId = "perso";

    public const string GamesId = "jeux";

    /// <summary>Réglage publié pour un jeu, choisi dans le thème Jeux ; null : le thème lui-même.</summary>
    public static GamePreset? PresetOf(string themeId) => themeId == GamesId ? GameSound.Find(Opt.Game) : null;
    /// <summary>Le thème, et le jeu quand un réglage lui est dédié : « Jeux · Escape from Tarkov ».</summary>
    public static string NameOf(string themeId) => Theme(themeId).Name + (PresetOf(themeId) is { } p ? " · " + (p.General ? "jeux de tir" : p.Name) : "");
    /// <summary>Les retouches d'un réglage de jeu ne touchent jamais celles du thème Jeux.</summary>
    private static string Slot(string id) => PresetOf(id) is { } p ? id + ":" + p.Id : id;

    /// <summary>Filtres du thème (ou du jeu choisi), à l'intensité choisie.</summary>
    public static EqFilter[] SignatureOf(string themeId, int intensity) =>
        (PresetOf(themeId)?.Filters ?? Theme(themeId).Filters).Select(f => f.Scaled(Math.Clamp(intensity, 0, 200) / 100.0)).ToArray();

    private readonly object _gate = new();
    private AudioValues? _pending;
    private bool _working;

    private static AudioOptions Opt => App.Settings.Audio;
    public event Action? Changed;
    public List<string> LastReport { get; private set; } = new();

    public static AudioTheme Theme(string id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];
    public bool IsCustom(string id) => Opt.Custom.ContainsKey(Slot(id));
    public AudioValues ValuesOf(string id) => Opt.Custom.TryGetValue(Slot(id), out var v) ? v.Clone() : PresetOf(id) is { } p ? new AudioValues { Spatial = p.Spatial } : Theme(id).Values.Clone();
    public void ResetTheme(string id) => Opt.Custom.Remove(Slot(id));
    /// <summary>Garde les retouches du thème en cours.</summary>
    public void Keep(AudioValues values) => Opt.Custom[Slot(Theme(Opt.Active).Id)] = values.Clone();

    /// <summary>Applique au thème Jeux un réglage publié, tel quel ; vide : retour au thème d'origine.</summary>
    public List<string> UseGame(string presetId)
    {
        Opt.Game = GameSound.Find(presetId)?.Id ?? "";
        return Apply(GamesId);
    }

    public static bool IsOff(string formatId) => string.IsNullOrEmpty(formatId) || formatId.Equals(SpatialOff, StringComparison.OrdinalIgnoreCase);

    public List<string> Apply(string id)
    {
        Opt.Active = Theme(id).Id;
        var report = ApplyValues(ValuesOf(Opt.Active), withSpatial: true);
        Changed?.Invoke();
        return report;
    }

    /// <summary>Pendant le déplacement d'un curseur : seul l'égaliseur est réécrit, et seule la dernière valeur compte.</summary>
    public void Preview(AudioValues values)
    {
        lock (_gate)
        {
            _pending = values.Clone();
            if (_working) return;
            _working = true;
        }
        Task.Run(() =>
        {
            while (true)
            {
                AudioValues? next;
                lock (_gate) { next = _pending; _pending = null; if (next == null) { _working = false; return; } }
                try { ApplyValues(next, withSpatial: false); } catch (Exception e) { Log.Error("Aperçu audio", e); }
            }
        });
    }

    public List<string> ApplyValues(AudioValues v, bool withSpatial)
    {
        var report = new List<string>();
        lock (_gate)
        {
            // 1) Égaliseur
            report.Add(ApplyEq(v));

            // 2) Son spatial de la sortie par défaut
            if (withSpatial)
            {
                var spatial = Audio.GetSpatial();
                if (!spatial.Supported) { if (v.Spatial != "keep") report.Add("• son spatial non pris en charge par cette sortie"); }
                else
                {
                    Opt.OriginalSpatial ??= IsOff(spatial.Active) ? SpatialOff : spatial.Active;   // noté avant le premier changement
                    // Ordre de préférence pour « auto » : Dolby Atmos, puis DTS, puis Windows Sonic.
                    var wanted = v.Spatial switch
                    {
                        "keep" => new List<string> { Opt.OriginalSpatial },
                        "off" => new List<string> { SpatialOff },
                        "auto" => spatial.Formats.Select(f => f.Id).ToList(),
                        _ => new List<string> { v.Spatial }
                    };
                    string current = IsOff(spatial.Active) ? SpatialOff : spatial.Active;
                    bool restored = false;
                    if (wanted.Count > 0 && wanted[0].Equals(current, StringComparison.OrdinalIgnoreCase)) { report.Add("• son spatial déjà réglé : " + SpatialName(current, spatial.Formats)); restored = true; }
                    else
                    {
                        string applied = "", reasons = "";
                        foreach (string format in wanted)
                        {
                            if (format.Equals(current, StringComparison.OrdinalIgnoreCase)) { applied = format; break; }
                            string error = Audio.SetSpatial(format);
                            if (error == "") { applied = format; break; }
                            reasons += $" {SpatialName(format, spatial.Formats)} : {error}";
                        }
                        if (applied != "") report.Add("✓ son spatial : " + SpatialName(applied, spatial.Formats) + (reasons.Length > 0 ? $" (refusés —{reasons})" : ""));
                        else report.Add("✗ son spatial inchangé —" + reasons);
                        restored = applied.Length > 0 && applied.Equals(wanted[0], StringComparison.OrdinalIgnoreCase);
                    }
                    // Réglage d'origine remis : il est oublié. Le prochain changement notera celui du moment (vous avez pu
                    // en choisir un autre dans Windows entre-temps), au lieu de ramener un réglage vieux de plusieurs mois.
                    if (v.Spatial == "keep" && restored) Opt.OriginalSpatial = null;
                }
            }
            LastReport = report;
        }
        return report;
    }

    // ───────────── Moteur ─────────────
    /// <summary>Qui agit vraiment sur le son de la sortie par défaut.</summary>
    public enum Motor { None, Astra, EqualizerApo }

    public static Motor MotorOf(string? deviceId) =>
        SoundEngine.LinkOf(deviceId) == SoundEngine.Link.Ours ? Motor.Astra
        : EqualizerApo.Installed && SoundEngine.HasEqualizerApo(deviceId) ? Motor.EqualizerApo : Motor.None;

    /// <summary>Envoie le thème aux sorties branchées, chacune avec son amplificateur. Rend une ligne de compte rendu.</summary>
    private static string ApplyEq(AudioValues v)
    {
        var filters = SignatureOf(Opt.Active, v.Intensity);
        var plugged = SoundEngine.Plugged();
        var refused = plugged.Where(key => SoundEngine.Write(key, SettingsFor(v, filters, key)) == 0).ToList();
        string apo = "";
        if (EqualizerApo.Installed)
        {
            // Jamais les deux moteurs à la suite sur une même sortie : le thème y serait appliqué deux fois.
            if (plugged.Any(SoundEngine.HasEqualizerApo)) { if (EqualizerApo.IsHooked) EqualizerApo.Remove(); }
            else if (EqualizerApo.Apply(v.Bands, v.Preamp, filters) is (false, var why)) apo = why;
        }
        string? current = Audio.DefaultOutput();
        return MotorOf(current) switch
        {
            Motor.Astra => SoundEngine.KeyOf(current) is { } key && refused.Contains(key) ? "✗ Réglage refusé par Windows : relancez AstraHub en administrateur." : "✓ Égaliseur appliqué par AstraHub.",
            Motor.EqualizerApo => apo.Length > 0 ? "✗ " + apo : "✓ Égaliseur appliqué par Equalizer APO.",
            _ => "• égaliseur sans effet : AstraHub n'est pas branché sur cette sortie"
        };
    }

    /// <summary>Force du volume régulier pour chaque choix (d'origine, sons faibles remontés, nuit).</summary>
    private static readonly double[] Levels = { 0, 0.5, 1 };

    internal static SoundSettings SettingsFor(AudioValues v, IReadOnlyList<EqFilter> filters, string key)
    {
        var o = Opt.Output(key);
        return new SoundSettings(20 * Math.Log10(Math.Clamp(o.Boost, 100, SoundOutput.MaxBoost) / 100.0), v.Preamp + EqCurve.LoudnessPreamp(v.Bands, filters),
            Levels[Math.Clamp(o.Level, 0, Levels.Length - 1)], filters.Concat(EqCurve.BandFilters(v.Bands)).ToArray());
    }

    /// <summary>Amplificateur ou sons faibles changés : le réglage part tout de suite vers cette sortie, sans couper le son.</summary>
    public uint SendOutput(string deviceId)
    {
        if (SoundEngine.KeyOf(deviceId) is not { } key) return 0;
        lock (_gate) return SoundEngine.Write(key, SettingsFor(ValuesOf(Opt.Active), SignatureOf(Opt.Active, ValuesOf(Opt.Active).Intensity), key));
    }

    private readonly object _sendGate = new();
    private string? _sendTo;
    private bool _sending;

    /// <summary>Pendant le déplacement du curseur : envoyé hors du fil d'interface, et seule la dernière valeur compte.</summary>
    public void PreviewOutput(string deviceId)
    {
        lock (_sendGate) { _sendTo = deviceId; if (_sending) return; _sending = true; }
        Task.Run(() =>
        {
            while (true)
            {
                string? to;
                lock (_sendGate) { to = _sendTo; _sendTo = null; if (to == null) { _sending = false; return; } }
                try { SendOutput(to); } catch (Exception e) { Log.Error("Amplificateur", e); }
            }
        });
    }

    /// <summary>Au démarrage : chaque sortie branchée retrouve son réglage, même après une comparaison interrompue.</summary>
    public void Resume()
    {
        SoundEngine.Refresh();
        lock (_gate) if (SoundEngine.Plugged().Count > 0) ApplyEq(ValuesOf(Opt.Active));
    }

    /// <summary>
    /// Branche AstraHub sur la sortie par défaut, relance le son de Windows, puis vérifie que le son y passe vraiment. Sinon, essaie
    /// les autres places de la chaîne ; et si aucune ne marche, remet tout comme avant. Quelques secondes, hors du fil d'interface.
    /// </summary>
    public (bool Ok, string Message) Connect(string deviceId, Action<string>? step = null)
    {
        try
        {
            string why = "";
            foreach (var place in new[] { SoundEngine.Place.End, SoundEngine.Place.Mode, SoundEngine.Place.Stream })
            {
                step?.Invoke("Branchement…");
                var (ok, message) = SoundEngine.Plug(deviceId, place);
                if (!ok) return (false, message);
                lock (_gate) ApplyEq(ValuesOf(Opt.Active));   // autres sorties, et Equalizer APO retiré s'il agit sur la même
                uint number = SendOutput(deviceId);
                step?.Invoke("Windows relance le son…");
                if (!SoundEngine.RestartAudio()) return (true, "Branché. Windows n'a pas voulu relancer le son : redémarrez le PC pour que ce soit actif.");
                step?.Invoke("Vérification…");
                if (SoundEngine.Proof(deviceId, number, out why))
                {
                    Log.Info("Le son passe par AstraHub.");
                    return (true, "AstraHub agit maintenant sur cette sortie.");
                }
            }
            step?.Invoke("Remise comme avant…");
            SoundEngine.Unplug(deviceId);
            lock (_gate) ApplyEq(ValuesOf(Opt.Active));
            SoundEngine.RestartAudio();
            return (false, $"Pas branché : {why}. Tout est remis comme avant.");
        }
        finally { Changed?.Invoke(); }
    }

    public (bool Ok, string Message) Disconnect(string deviceId)
    {
        try
        {
            var (ok, message) = SoundEngine.Unplug(deviceId);
            if (!ok) return (false, message);
            lock (_gate) ApplyEq(ValuesOf(Opt.Active));
            return SoundEngine.RestartAudio() ? (true, "Débranché : cette sortie a retrouvé ses effets d'origine.") : (true, "Débranché. Ce sera effectif au prochain démarrage du PC.");
        }
        finally { Changed?.Invoke(); }
    }

    /// <summary>Le son d'origine, le temps d'une comparaison. <see cref="SendOutput"/> remet le réglage.</summary>
    public uint SendOriginal(string deviceId)
    {
        if (SoundEngine.KeyOf(deviceId) is not { } key) return 0;
        lock (_gate) return SoundEngine.Write(key, SoundSettings.Off);
    }

    public static string SpatialName(string id, IEnumerable<SpatialFormat> formats) =>
        IsOff(id) ? "désactivé" : formats.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Name ?? "format " + id;
}
