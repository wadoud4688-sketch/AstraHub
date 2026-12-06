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
/// Moteur d'égalisation. Windows n'a pas d'égaliseur système : AstraHub pilote Equalizer APO (gratuit, open
/// source) quand il est installé, en écrivant son propre fichier de réglages, inclus dans la configuration
/// existante sans la modifier. Equalizer APO relit ses fichiers dès qu'ils changent : l'effet est immédiat.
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
        foreach (var f in filters ?? Array.Empty<EqFilter>()) if (f.Gain != 0) sb.Append(f.ToApo()).Append("\r\n");
        sb.Append("GraphicEQ: ").Append(string.Join("; ", Frequencies.Select((f, i) => $"{f} {(i < bands.Length ? bands[i] : 0).ToString("0.0", inv)}"))).Append("\r\n");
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
        new("defaut", "Défaut", "", "Son d'origine : égaliseur à plat, son spatial tel que vous l'aviez réglé.",
            new AudioValues()),
        new("musique", "Musique", "", "Courbe en V classique : graves pleins et percutants, aigus brillants, médiums naturels, stéréo pure sans effet spatial.",
            new AudioValues { Spatial = "off" }, new EqFilter[]
            {
                new("LSC", 105, 5, 0.71, "graves"),
                new("PK", 50, 2, 1.0, "percussion"),
                new("PK", 250, -1.5, 1.0, "chaleur maîtrisée"),
                new("PK", 2800, -1.5, 1.5, "moins de fatigue"),
                new("HSC", 9000, 4, 0.71, "brillance"),
            }),
        new("jeux", "Jeux", "", "Pas, tirs et rechargements mis en avant, grondements et explosions atténués pour qu'ils ne masquent plus rien, son spatial pour situer les ennemis.",
            new AudioValues { Spatial = "auto" }, new EqFilter[]
            {
                new("LSC", 120, -7, 0.71, "grondements, explosions"),
                new("PK", 300, -3, 1.0, "son étouffé"),
                new("PK", 2500, 6, 1.2, "pas"),
                new("PK", 4500, 5, 1.4, "tirs, rechargements"),
                new("PK", 7500, 2, 2.0, "détails"),
                new("HSC", 12000, -2, 0.71, "souffle"),
            }),
        new("film", "Film", "", "Explosions et effets amples, dialogues nets et intelligibles, ambiances aérées, son spatial activé.",
            new AudioValues { Spatial = "auto" }, new EqFilter[]
            {
                new("LSC", 80, 6, 0.71, "explosions, effets"),
                new("PK", 300, -2.5, 1.0, "son étouffé"),
                new("PK", 2000, 4, 1.0, "dialogues"),
                new("PK", 5000, 1.5, 2.0, "présence"),
                new("HSC", 12000, 2, 0.71, "ambiances"),
            }),
        new(CustomId, "Personnalisé", "", "Votre propre réglage : courbe d'égalisation libre et son spatial de votre choix, gardés d'une session à l'autre.",
            new AudioValues()),
    };

    public const string CustomId = "perso";

    /// <summary>Filtres du thème, à l'intensité choisie.</summary>
    public static EqFilter[] SignatureOf(string themeId, int intensity) =>
        Theme(themeId).Filters.Select(f => f.Scaled(Math.Clamp(intensity, 0, 200) / 100.0)).ToArray();

    private readonly object _gate = new();
    private AudioValues? _pending;
    private bool _working;

    private static AudioOptions Opt => App.Settings.Audio;
    public event Action? Changed;
    public List<string> LastReport { get; private set; } = new();

    public static AudioTheme Theme(string id) => Themes.FirstOrDefault(t => t.Id == id) ?? Themes[0];
    public bool IsCustom(string id) => Opt.Custom.ContainsKey(id);
    public AudioValues ValuesOf(string id) => (Opt.Custom.TryGetValue(id, out var v) ? v : Theme(id).Values).Clone();
    public void ResetTheme(string id) => Opt.Custom.Remove(id);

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
            if (!EqualizerApo.Installed) report.Add("• égaliseur non appliqué : Equalizer APO n'est pas installé sur ce PC");
            else
            {
                var (ok, message) = EqualizerApo.Apply(v.Bands, v.Preamp, SignatureOf(Opt.Active, v.Intensity));
                report.Add((ok ? "✓ " : "✗ ") + message);
            }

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

    public static string SpatialName(string id, IEnumerable<SpatialFormat> formats) =>
        IsOff(id) ? "désactivé" : formats.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Name ?? "format " + id;
}
