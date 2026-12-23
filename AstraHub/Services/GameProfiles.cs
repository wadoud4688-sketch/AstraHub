using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Un réglage graphique d'un jeu. Valeurs par profil : une valeur fixe, ou « *0.4 » (part du réglage d'origine, au moins 1).
/// Pour un nombre, Performance ne dépasse jamais le réglage d'origine et Qualité ne descend jamais dessous.
/// </summary>
public sealed record GameTweak(string Place, string Section, string Key, string Label, string Performance, string Balanced, string Quality, bool Insert = false)
{
    public string Id => Place + "|" + Section + "|" + Key;
    public string For(LaunchProfile p) => p switch { LaunchProfile.Performance => Performance, LaunchProfile.Balanced => Balanced, _ => Quality };
}

/// <summary>Réglage modifié par AstraHub : valeur d'origine (null : absente) et dernière valeur écrite.</summary>
public class SavedTweak
{
    public string Place { get; set; } = "";
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    public string? Original { get; set; }
    public string Written { get; set; } = "";
}

public class GameProfileState
{
    public string Game { get; set; } = "";
    public Dictionary<string, SavedTweak> Keys { get; set; } = new();
    /// <summary>Réglages repris par l'utilisateur dans un profil (profil → réglage → valeur).</summary>
    public Dictionary<string, Dictionary<string, string>> Custom { get; set; } = new();
    /// <summary>Bilan de la dernière partie : réglages gardés par le jeu, sur ceux écrits.</summary>
    public int Kept { get; set; } = -1;
    public int Written { get; set; }
}

/// <summary>
/// Profils de lancement des jeux PC (jamais les émulateurs) : avant le lancement, écrit les réglages graphiques du jeu dans
/// son propre fichier de configuration, et règle le pilote AMD pour la durée de la partie. « Mes réglages » remet tout.
/// Seuls des fichiers de réglages sont touchés : ni le jeu, ni sa mémoire. La résolution n'est jamais changée.
/// </summary>
public static class GameProfiles
{
    public static string? FileOverride { get; set; }
    private static string StateFile => FileOverride ?? Path.Combine(AppPaths.Root, "profils_jeux.json");
    private static string CopyDir => Path.Combine(Path.GetDirectoryName(StateFile)!, "profils_origine");
    private static readonly object Gate = new();
    private static Dictionary<string, GameProfileState>? _states;
    private static Dictionary<string, GameProfileState> States => _states ??= Store.Load<Dictionary<string, GameProfileState>>(StateFile);
    private static void Save() => Store.SaveJournal(StateFile, States);

    public static readonly LaunchProfile[] All = { LaunchProfile.None, LaunchProfile.Performance, LaunchProfile.Balanced, LaunchProfile.Quality };
    public static string Name(LaunchProfile p) => p switch { LaunchProfile.Performance => "Performance", LaunchProfile.Balanced => "Équilibré", LaunchProfile.Quality => "Qualité", _ => "Mes réglages" };
    public static string Icon(LaunchProfile p) => p switch { LaunchProfile.Performance => "\uE945", LaunchProfile.Balanced => "\uE9E9", LaunchProfile.Quality => "\uE734", _ => "\uE77B" };
    public static string Hint(LaunchProfile p) => p switch
    {
        LaunchProfile.Performance => "Le plus d'images par seconde et le moins de latence.",
        LaunchProfile.Balanced => "Bonne image sans les réglages les plus gourmands.",
        LaunchProfile.Quality => "La plus belle image que le jeu propose.",
        _ => "Le jeu et le pilote gardent vos réglages.",
    };

    /// <summary>Jeux PC seulement : ni émulateur, ni jeu d'émulateur.</summary>
    public static bool Allowed(Game g) => !g.Id.StartsWith("emu_") && g.RomPath.Length == 0
        && EmulatorService.Identify(g.ExePath) == null && !App.Settings.Emulators.Any(e => e.ExePath.Equals(g.ExePath, StringComparison.OrdinalIgnoreCase));

    // ───────────── Documents de réglages ─────────────
    public interface IDoc { string? Get(string section, string key); bool Set(string section, string key, string? value); void Save(); }
    /// <summary>Document qui connaît la liste des valeurs permises d'un réglage (de la plus légère à la plus lourde).</summary>
    public interface IValues { List<string>? Values(string section, string key); }

    /// <summary>Essais : travaille sur une copie au lieu de l'emplacement réel.</summary>
    public static Func<string, string>? Redirect { get; set; }

    public static IDoc? Open(string place)
    {
        if (Redirect != null) place = Redirect(place);
        if (place.StartsWith("HKCU\\")) { var k = Registry.CurrentUser.OpenSubKey(place[5..], true); return k == null ? null : new RegDoc(k); }
        if (!File.Exists(place) || (File.GetAttributes(place) & FileAttributes.ReadOnly) != 0) return null;
        if (place.EndsWith(".tldc", StringComparison.OrdinalIgnoreCase)) return NrbfDoc.Load(place);
        if (place.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return SettingsJsonDoc.Load(place);
        return new TextDoc(place);
    }

    /// <summary>Valeurs DWORD ou texte du Registre ; le type d'origine est gardé.</summary>
    private sealed class RegDoc : IDoc
    {
        private readonly RegistryKey _key;
        private readonly Dictionary<string, (object Data, RegistryValueKind Kind)> _pending = new(StringComparer.OrdinalIgnoreCase);
        public RegDoc(RegistryKey key) => _key = key;
        public string? Get(string section, string key) => _key.GetValue(key) is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        public bool Set(string section, string key, string? value)
        {
            if (_key.GetValue(key) == null) return false;   // jamais de valeur inventée
            var kind = _key.GetValueKind(key);
            if (kind == RegistryValueKind.DWord && int.TryParse(value, out int n)) _pending[key] = (n, kind);
            else if (kind == RegistryValueKind.String && value != null) _pending[key] = (value, kind);
            else return false;
            return true;
        }
        public void Save()
        {
            using (_key)
                foreach (var (key, entry) in _pending) _key.SetValue(key, entry.Data, entry.Kind);
        }
    }

    /// <summary>
    /// Réglages enregistrés par un jeu .NET / Unity au format binaire de .NET (BinaryFormatter) : seules les valeurs simples
    /// (nombres, cases à cocher) de l'objet principal sont lues et réécrites à leur place, tout le reste est gardé à l'octet près.
    /// Un fichier d'une autre forme n'est pas touché.
    /// </summary>
    private sealed class NrbfDoc : IDoc
    {
        private readonly string _path;
        private readonly byte[] _data;
        private readonly Dictionary<string, (int Offset, byte Type)> _fields = new();
        private bool _changed;
        private NrbfDoc(string path, byte[] data) { _path = path; _data = data; }

        public static NrbfDoc? Load(string path)
        {
            try
            {
                var doc = new NrbfDoc(path, File.ReadAllBytes(path));
                return doc.Parse() ? doc : null;
            }
            catch (Exception e) { Log.Error("Lecture de " + Path.GetFileName(path), e); return null; }
        }

        private static readonly Dictionary<byte, int> Sizes = new() { [1] = 1, [2] = 1, [6] = 8, [7] = 2, [8] = 4, [9] = 8, [10] = 1, [11] = 4, [14] = 2, [15] = 4, [16] = 8 };

        private bool Parse()
        {
            byte[] d = _data; int p = 0;
            int I32() { int v = BitConverter.ToInt32(d, p); p += 4; return v; }
            string Str()
            {
                int n = 0, shift = 0; byte b;
                do { b = d[p++]; n |= (b & 0x7F) << shift; shift += 7; } while (b >= 0x80 && shift < 35);
                string v = Encoding.UTF8.GetString(d, p, n); p += n; return v;
            }
            // En-tête, bibliothèques, puis le premier objet : la classe des réglages.
            while (true)
            {
                byte t = d[p++];
                if (t == 0x00) p += 16;
                else if (t == 0x0C) { I32(); Str(); }
                else if (t == 0x05) break;
                else return false;
            }
            I32(); Str();
            int count = I32();
            if (count <= 0 || count > 4096) return false;
            var names = new string[count];
            for (int i = 0; i < count; i++) names[i] = Str();
            var kinds = new byte[count]; var prim = new byte[count];
            for (int i = 0; i < count; i++) kinds[i] = d[p++];
            for (int i = 0; i < count; i++)
                switch (kinds[i])
                {
                    case 0: case 7: prim[i] = d[p++]; break;
                    case 3: Str(); break;
                    case 4: Str(); I32(); break;
                }
            I32();
            int nulls = 0;
            for (int i = 0; i < count; i++)
            {
                if (nulls > 0) { nulls--; continue; }
                if (kinds[i] == 0)
                {
                    if (!Sizes.TryGetValue(prim[i], out int size)) return _fields.Count > 0;   // type non géré : on s'arrête là
                    _fields[names[i]] = (p, prim[i]);
                    p += size;
                    continue;
                }
                byte r = d[p++];
                if (r == 0x06) { I32(); Str(); }
                else if (r == 0x09) I32();
                else if (r == 0x0A) { }
                else if (r == 0x0D) nulls = d[p++] - 1;
                else if (r == 0x0E) nulls = I32() - 1;
                else return _fields.Count > 0;   // objet décrit en ligne : les valeurs déjà repérées restent sûres
            }
            return _fields.Count > 0;
        }

        public string? Get(string section, string key)
        {
            if (!_fields.TryGetValue(key, out var f)) return null;
            return f.Type switch
            {
                1 => _data[f.Offset] != 0 ? "1" : "0",
                11 => BitConverter.ToSingle(_data, f.Offset).ToString("R", CultureInfo.InvariantCulture),
                6 => BitConverter.ToDouble(_data, f.Offset).ToString("R", CultureInfo.InvariantCulture),
                8 => BitConverter.ToInt32(_data, f.Offset).ToString(CultureInfo.InvariantCulture),
                15 => BitConverter.ToUInt32(_data, f.Offset).ToString(CultureInfo.InvariantCulture),
                2 => _data[f.Offset].ToString(CultureInfo.InvariantCulture),
                _ => null,
            };
        }

        public bool Set(string section, string key, string? value)
        {
            if (value == null || !_fields.TryGetValue(key, out var f) || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return false;
            byte[] bytes = f.Type switch
            {
                1 => new[] { (byte)(v != 0 ? 1 : 0) },
                11 => BitConverter.GetBytes((float)v),
                6 => BitConverter.GetBytes(v),
                8 => BitConverter.GetBytes((int)Math.Round(v)),
                15 => BitConverter.GetBytes((uint)Math.Max(0, Math.Round(v))),
                2 => new[] { (byte)Math.Clamp(Math.Round(v), 0, 255) },
                _ => Array.Empty<byte>(),
            };
            if (bytes.Length == 0) return false;
            bytes.CopyTo(_data, f.Offset);
            _changed = true;
            return true;
        }

        public void Save() { if (_changed) File.WriteAllBytes(_path, _data); }
    }

    /// <summary>
    /// Fichier texte : INI (« clé=valeur » par section), cs2_video.txt (« "clé" "valeur" ») ou élément d'une liste Unreal
    /// (clé « Liste#Nom »). Encodage, fins de ligne et tout le reste du fichier sont conservés à l'octet près.
    /// </summary>
    private sealed class TextDoc : IDoc
    {
        private readonly string _path, _newline;
        private readonly Encoding _encoding;
        private readonly byte[] _bom;
        private readonly List<string> _lines;
        private readonly bool _quoted;
        private bool _changed;

        public TextDoc(string path)
        {
            _path = path;
            byte[] data = File.ReadAllBytes(path);
            (_encoding, _bom) = data is [0xFF, 0xFE, ..] ? (Encoding.Unicode, new byte[] { 0xFF, 0xFE }) : data is [0xEF, 0xBB, 0xBF, ..] ? (new UTF8Encoding(false), new byte[] { 0xEF, 0xBB, 0xBF }) : (Encoding.Latin1, Array.Empty<byte>());
            string text = _encoding.GetString(data, _bom.Length, data.Length - _bom.Length);   // Latin1 : chaque octet est rendu tel quel
            _newline = text.Contains("\r\n") ? "\r\n" : "\n";
            _lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            _quoted = path.EndsWith("cs2_video.txt", StringComparison.OrdinalIgnoreCase);
        }

        private (int Start, int End) Section(string name)
        {
            if (name.Length == 0) return (0, _lines.Count);
            int s = _lines.FindIndex(l => l.Trim().Equals("[" + name + "]", StringComparison.OrdinalIgnoreCase));
            if (s < 0) return (-1, -1);
            int e = _lines.FindIndex(s + 1, l => l.StartsWith('['));
            return (s + 1, e < 0 ? _lines.Count : e);
        }

        private int Find(string section, string key, out Match match)
        {
            match = Match.Empty;
            var (s, e) = Section(section);
            if (s < 0) return -1;
            string pattern = _quoted ? "^(\\s*\"" + Regex.Escape(key) + "\"\\s+\")([^\"]*)(\".*)$" : "^(\\s*" + Regex.Escape(key) + "\\s*=\\s*)(.*?)(\\s*)$";
            for (int i = s; i < e; i++) { var m = Regex.Match(_lines[i], pattern); if (m.Success) { match = m; return i; } }
            return -1;
        }

        private static string ItemPattern(string item) => "(\\(\"" + Regex.Escape(item) + "\",\\s*\")([^\"]*)(\"\\))";

        public string? Get(string section, string key)
        {
            int hash = key.IndexOf('#');
            if (Find(section, hash < 0 ? key : key[..hash], out var m) < 0) return null;
            if (hash < 0) return m.Groups[2].Value;
            var item = Regex.Match(m.Groups[2].Value, ItemPattern(key[(hash + 1)..]));
            return item.Success ? item.Groups[2].Value : null;
        }

        public bool Set(string section, string key, string? value)
        {
            int hash = key.IndexOf('#');
            int at = Find(section, hash < 0 ? key : key[..hash], out var m);
            if (hash >= 0)
            {
                if (at < 0 || value == null) return false;
                string list = Regex.Replace(m.Groups[2].Value, ItemPattern(key[(hash + 1)..]), x => x.Groups[1].Value + value + x.Groups[3].Value);
                _lines[at] = m.Groups[1].Value + list + m.Groups[3].Value;
            }
            else if (at >= 0 && value == null) _lines.RemoveAt(at);
            else if (at >= 0) _lines[at] = m.Groups[1].Value + value + m.Groups[3].Value;
            else if (value == null) return false;
            else
            {
                if (_quoted) return false;
                var (s, e) = Section(section);
                if (s < 0)
                {
                    if (_lines.Count > 0 && _lines[^1].Length > 0) _lines.Add("");
                    _lines.Add("[" + section + "]");
                    _lines.Add(key + "=" + value);
                    _lines.Add("");
                }
                else
                {
                    while (e > s && _lines[e - 1].Trim().Length == 0) e--;
                    _lines.Insert(e, key + "=" + value);
                }
            }
            _changed = true;
            return true;
        }

        public void Save()
        {
            if (!_changed) return;
            byte[] body = _encoding.GetBytes(string.Join(_newline, _lines));
            byte[] data = _bom.Concat(body).ToArray();
            string tmp = _path + ".astrahub";
            File.WriteAllBytes(tmp, data);
            try { File.Move(tmp, _path, true); }
            catch (Exception) { File.WriteAllBytes(_path, data); try { File.Delete(tmp); } catch { } }
        }
    }

    /// <summary>
    /// Réglages en JSON à la façon de CD Projekt RED (UserSettings.json de Cyberpunk 2077) : groupes « group_name »
    /// (section) et réglages « name » (clé), avec leur liste de valeurs permises (« values ») et leur position (« index »),
    /// tenues ensemble. Le reste du fichier est réécrit tel quel : nombres d'origine, indentation de 4, fins de ligne d'origine.
    /// </summary>
    private sealed class SettingsJsonDoc : IDoc, IValues
    {
        private readonly string _path, _newline;
        private readonly JsonNode _root;
        private bool _changed;

        private SettingsJsonDoc(string path, JsonNode root, string newline) { _path = path; _root = root; _newline = newline; }

        public static SettingsJsonDoc? Load(string path)
        {
            try
            {
                string text = File.ReadAllText(path);
                var root = JsonNode.Parse(text);
                return root?["data"] is JsonArray ? new SettingsJsonDoc(path, root, text.Contains("\r\n") ? "\r\n" : "\n") : null;
            }
            catch (Exception e) { Log.Error("Réglages " + path, e); return null; }
        }

        private JsonObject? Find(string group, string name) =>
            (_root["data"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(g => (string?)g["group_name"] == group)?["options"] is JsonArray options
                ? options.OfType<JsonObject>().FirstOrDefault(o => (string?)o["name"] == name) : null;

        private static string Text(JsonNode? v) => v?.GetValueKind() switch
        {
            JsonValueKind.String => v.GetValue<string>(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            null => "",
            _ => v.ToJsonString(),
        };

        public string? Get(string section, string key) => Find(section, key) is { } o && o.ContainsKey("value") ? Text(o["value"]) : null;

        public List<string>? Values(string section, string key) => Find(section, key)?["values"] is JsonArray a ? a.Select(Text).ToList() : null;

        public bool Set(string section, string key, string? value)
        {
            if (value == null || Find(section, key) is not { } o || o["value"] is not JsonNode current) return false;
            JsonNode? next;
            if (o["values"] is JsonArray values)
            {
                int i = values.Select(Text).ToList().IndexOf(value);
                if (i < 0) return false;
                next = values[i]?.DeepClone();
                if (o.ContainsKey("index")) o["index"] = i;
            }
            else next = current.GetValueKind() switch
            {
                JsonValueKind.True or JsonValueKind.False => value is "true" or "false" ? JsonValue.Create(value == "true") : null,
                JsonValueKind.Number => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? JsonNode.Parse(value) : null,
                _ => JsonValue.Create(value),
            };
            if (next == null) return false;
            o["value"] = next;
            _changed = true;
            return true;
        }

        public void Save()
        {
            if (!_changed) return;
            var buffer = new ArrayBufferWriter<byte>();
            using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, IndentSize = 4, NewLine = _newline, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                _root.WriteTo(w);
            byte[] data = buffer.WrittenSpan.ToArray();
            string tmp = _path + ".astrahub";
            File.WriteAllBytes(tmp, data);
            try { File.Move(tmp, _path, true); }
            catch (Exception) { File.WriteAllBytes(_path, data); try { File.Delete(tmp); } catch { } }
        }
    }

    /// <summary>Valeurs permises d'un réglage, d'après son fichier (null si le format ne les donne pas).</summary>
    public static List<string>? ValuesOf(string place, string section, string key) => Open(place) is IValues v ? v.Values(section, key) : null;

    // ───────────── Réglages connus de chaque jeu ─────────────
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>Réglages modifiables de ce jeu, et d'où ils viennent (vide : AstraHub ne connaît pas ce jeu).</summary>
    public static (List<GameTweak> Tweaks, string Source) TweaksFor(Game g)
    {
        try
        {
            if (g.SteamAppId == "730") return (Cs2(), "Counter-Strike 2");
            string name = SaveFinder.Norm(g.Name);
            if (g.SteamAppId == "292030" || name.StartsWith("thewitcher3") || g.ExePath.EndsWith("\\witcher3.exe", StringComparison.OrdinalIgnoreCase)) return (Witcher3(), "The Witcher 3");
            if (g.SteamAppId == "1716740" || name == "starfield") return (Starfield(), "Starfield");
            if (name.StartsWith("assassinscreedshadows")) return (Shadows(), "Assassin's Creed Shadows");
            if (name.StartsWith("007firstlight")) return (FirstLight(), "007 First Light");
            if (g.SteamAppId == "1017180" || name == "thelongdrive") return (LongDrive(), "The Long Drive");
            var unreal = Unreal(g);
            return unreal.Count > 0 ? (unreal, "moteur Unreal") : (new(), "");
        }
        catch (Exception e) { Log.Error("Réglages de " + g.Name, e); return (new(), ""); }
    }

    private static IEnumerable<GameTweak> Existing(string place, IEnumerable<GameTweak> tweaks) =>
        Open(place) is { } doc ? tweaks.Where(t => t.Insert || doc.Get(t.Section, t.Key) != null).ToList() : Enumerable.Empty<GameTweak>();

    private static List<GameTweak> Cs2()
    {
        string steam = SteamScanner.FindSteamPath(App.Settings.SteamPath);
        if (steam.Length == 0) return new();
        return SaveFinder.Glob(Path.Combine(steam.Replace('/', '\\'), "userdata", "*", "730", "local", "cfg", "cs2_video.txt")).SelectMany(f => Existing(f, new[]
        {
            new GameTweak(f, "", "setting.shaderquality", "Détail des shaders", "0", "1", "1"),
            new GameTweak(f, "", "setting.r_texturefilteringquality", "Filtrage des textures", "2", "3", "5"),
            new GameTweak(f, "", "setting.msaa_samples", "Anticrénelage MSAA", "2", "4", "8"),
            new GameTweak(f, "", "setting.videocfg_shadow_quality", "Ombres", "1", "2", "3"),
            new GameTweak(f, "", "setting.videocfg_texture_detail", "Textures", "1", "2", "2"),
            new GameTweak(f, "", "setting.videocfg_particle_detail", "Particules", "0", "1", "3"),
            new GameTweak(f, "", "setting.videocfg_ao_detail", "Occlusion ambiante", "0", "2", "3"),
        })).ToList();
    }

    private static List<GameTweak> Witcher3()
    {
        string dir = Path.Combine(Documents, "The Witcher 3");
        return new[] { "dx12user.settings", "user.settings" }.Select(f => Path.Combine(dir, f)).SelectMany(f => Existing(f, new[]
        {
            new GameTweak(f, "Rendering/RT", "EnableRT", "Ray tracing", "false", "false", "true"),
            new GameTweak(f, "PostProcess", "GTAOQuality", "Occlusion ambiante", "0", "1", "2"),
            new GameTweak(f, "Rendering", "SSREnabled", "Reflets écran", "false", "true", "true"),
            new GameTweak(f, "Rendering", "HairWorksLevel", "HairWorks", "0", "0", "2"),
            new GameTweak(f, "Rendering", "GrassDensity", "Densité de l'herbe", "1800", "3000", "6000"),
            new GameTweak(f, "Rendering", "CascadeShadowmapSize", "Finesse des ombres", "2048", "3072", "4096"),
            new GameTweak(f, "Rendering/SpeedTree", "GrassDistanceScale", "Distance de l'herbe", "1", "1.5", "2.5"),
            new GameTweak(f, "Rendering/SpeedTree", "FoliageDistanceScale", "Distance du feuillage", "0.68", "1", "1.8"),
        })).ToList();
    }

    private static List<GameTweak> Starfield()
    {
        string f = Path.Combine(Documents, "My Games", "Starfield", "StarfieldPrefs.ini");
        return Existing(f, new[]
        {
            new GameTweak(f, "Display", "fRenderResolutionScaleFactor", "Résolution interne", "0.6200", "0.7700", "1.0000"),
            new GameTweak(f, "Display", "fMaxAnisotropy", "Filtrage des textures", "4.0000", "8.0000", "16.0000"),
        }).ToList();
    }

    private static GameTweak Part(string place, string section, string key, string label) => new(place, section, key, label, "*0.4", "*0.7", "*1");

    private static List<GameTweak> Shadows()
    {
        string f = Path.Combine(Documents, "Assassin's Creed Shadows", "ACShadows.ini");
        // Réglages personnalisés seulement : avec un préréglage du jeu, cette section n'est pas lue.
        if (Open(f) is not { } doc || doc.Get("Scalability", "Profile") != "pc_custom") return new();
        return Existing(f, new[]
        {
            ("character_hairstrands", "Cheveux"), ("character_quality", "Personnages"), ("effects_particlequality", "Particules"), ("effects_waterquality", "Eau"),
            ("geometry_drawingdistance", "Distance d'affichage"), ("geometry_loadingdistance", "Distance de chargement"), ("lighting_lightquality", "Éclairage"),
            ("lighting_screenspaceeffects", "Effets d'écran"), ("lighting_shadowquality", "Ombres"), ("terrain_quality", "Terrain"), ("terrain_scatterdensity", "Végétation"),
            ("textures_texturequality", "Textures"), ("volumetriceffects_fogquality", "Brouillard"), ("volumetriceffects_cloudquality", "Nuages"),
        }.Select(x => Part(f, "Scalability_Custom", x.Item1, x.Item2))).ToList();
    }

    private static List<GameTweak> FirstLight()
    {
        const string k = "HKCU\\Software\\IO Interactive\\007 First Light";
        return Existing(k, new[]
        {
            ("ShadowQuality", "Ombres"), ("SSRQuality", "Reflets écran"), ("MirrorQuality", "Miroirs"), ("LevelOfDetail", "Niveau de détail"), ("ReflectionQuality", "Reflets"),
            ("TerrainQuality", "Terrain"), ("VolumetricFogQuality", "Brouillard"), ("VolumetricEffectsQuality", "Effets volumétriques"), ("GlobalIlluminationQuality", "Éclairage global"),
        }.Select(x => Part(k, "", x.Item1, x.Item2))).ToList();
    }

    /// <summary>The Long Drive : Documents\TheLongDrive\settings.tldc (format binaire .NET).</summary>
    private static List<GameTweak> LongDrive()
    {
        string f = Path.Combine(Documents, "TheLongDrive", "settings.tldc");
        GameTweak On(string key, string label) => new(f, "", key, label, "0", "1", "1");
        return Existing(f, new[]
        {
            new GameTweak(f, "", "FDrawDistance", "Distance d'affichage", "10000", "17500", "25000"),
            new GameTweak(f, "", "FMirrorDrawDistance", "Distance dans les rétroviseurs", "2500", "5000", "10000"),
            new GameTweak(f, "", "IAnisotropic", "Filtrage des textures", "1", "1", "2"),
            On("BAntialiasing", "Anticrénelage"), On("BPostProcessing", "Post-traitement"), On("BReflection", "Reflets"), On("BGrass", "Herbe"),
            On("BFarTerrain", "Terrain lointain"), On("BHeatHaze", "Brume de chaleur"), On("BCloudShadow", "Ombres des nuages"),
        }).ToList();
    }

    /// <summary>GameUserSettings.ini d'un jeu Unreal, d'après le nom de son projet.</summary>
    public static string? UnrealSettings(Game g)
    {
        if (!ProcessUtil.IsSafeGameDir(g.InstallDir) || !Directory.Exists(g.InstallDir)) return null;
        string[] Dirs(string d) { try { return Directory.GetDirectories(d); } catch { return Array.Empty<string>(); } }
        var files = new List<string>();
        foreach (string root in new[] { g.InstallDir }.Concat(Dirs(g.InstallDir)))
            foreach (string project in Dirs(root))
            {
                string name = Path.GetFileName(project);
                if (name.Equals("Engine", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(Path.Combine(project, "Content", "Paks")) && !Directory.Exists(Path.Combine(project, "Binaries", "Win64"))) continue;
                foreach (string saved in new[] { Path.Combine(Local, name), project, Path.Combine(Documents, "My Games", name), Path.Combine(Documents, "My Games", Path.GetFileName(g.InstallDir.TrimEnd('\\'))) })
                    files.AddRange(SaveFinder.Glob(Path.Combine(saved, "Saved", "Config", "Win*", "GameUserSettings.ini")));
            }
        return files.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    private static List<GameTweak> Unreal(Game g)
    {
        if (UnrealSettings(g) is not string f) return new();
        GameTweak Sg(string key, string label, string p, string b) => new(f, "ScalabilityGroups", "sg." + key, label, p, b, "3", true);
        var list = new List<GameTweak>
        {
            Sg("ViewDistanceQuality", "Distance d'affichage", "1", "2"), Sg("AntiAliasingQuality", "Anticrénelage", "2", "3"), Sg("ShadowQuality", "Ombres", "1", "2"),
            Sg("GlobalIlluminationQuality", "Éclairage global", "1", "2"), Sg("ReflectionQuality", "Reflets", "1", "2"), Sg("PostProcessQuality", "Post-traitement", "1", "2"),
            Sg("TextureQuality", "Textures", "2", "3"), Sg("EffectsQuality", "Effets", "1", "2"), Sg("FoliageQuality", "Végétation", "1", "2"), Sg("ShadingQuality", "Ombrage", "1", "2"),
        };
        // Borderlands 4 : mise à l'échelle et textures ont leur propre liste.
        const string oak = "/Script/OakGame.OakUIGameUserSettings";
        list.Add(new(f, oak, "GraphicsSettings#Upscaling", "Mise à l'échelle", "Performance", "Balanced", "Quality"));
        var tweaks = Existing(f, list).ToList();
        // Module AutoSettings (UserSettings.ini à côté, section [Settings]) : le jeu y garde ses propres valeurs sg.* et les
        // réimpose au démarrage, par-dessus GameUserSettings.ini. Ces réglages-là s'écrivent donc dans UserSettings.ini.
        string auto = Path.Combine(Path.GetDirectoryName(f)!, "UserSettings.ini");
        if (File.Exists(Redirect?.Invoke(auto) ?? auto) && Open(auto) is { } own)
            tweaks = tweaks.Select(t => t.Section == "ScalabilityGroups" && own.Get("Settings", t.Key) != null ? t with { Place = auto, Section = "Settings", Insert = false } : t).ToList();
        return tweaks;
    }

    // ───────────── Valeurs ─────────────
    private static bool Number(string? s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    public static string Resolve(GameTweak t, LaunchProfile p, string? original)
    {
        string value = t.For(p);
        if (value.StartsWith('*'))
        {
            if (!Number(original, out double o) || !Number(value[1..], out double part)) return original ?? "";
            return part >= 1 || o <= 1 ? original! : Math.Max(1, Math.Round(o * part)).ToString("0", CultureInfo.InvariantCulture);
        }
        if (Number(value, out double v) && Number(original, out double orig))
        {
            if (p == LaunchProfile.Performance && orig < v || p == LaunchProfile.Quality && orig > v) return original!;
        }
        return value;
    }

    // ───────────── Appliquer / remettre ─────────────
    public sealed record Report(int Written, int Total, string Message, List<string>? Changed = null);

    /// <summary>Écrit les réglages du profil du jeu (ou remet ceux d'origine). Jeu fermé.</summary>
    public static Report Apply(Game g, LaunchProfile p)
    {
        if (p != LaunchProfile.None && Allowed(g)) Labo.BeforeProfile(g);   // un essai du Labo en cours est d'abord remis
        lock (Gate)
        {
            if (!Allowed(g)) return new(0, 0, "Profils réservés aux jeux PC.");
            if (p == LaunchProfile.None) return Restore(g);
            var (tweaks, _) = TweaksFor(g);
            if (tweaks.Count == 0) return new(0, 0, "");
            States.TryGetValue(g.Id, out var state);
            state ??= States[g.Id] = new GameProfileState();
            state.Game = g.Name;
            state.Custom.TryGetValue(p.ToString(), out var custom);
            int written = 0, failed = 0;
            var changed = new List<string>();
            foreach (var group in tweaks.GroupBy(t => t.Place))
            {
                try
                {
                    if (Open(group.Key) is not { } doc) { failed += group.Count(); continue; }
                    KeepCopy(g, group.Key);
                    var done = new List<(GameTweak T, string? Original, string Value)>();
                    foreach (var t in group)
                    {
                        string? current = doc.Get(t.Section, t.Key);
                        if (current == null && !t.Insert) continue;
                        string? original = state.Keys.TryGetValue(t.Id, out var saved) ? saved.Original : current;
                        string value = custom != null && custom.TryGetValue(t.Id, out string? mine) ? mine : Resolve(t, p, original);
                        if (value.Length == 0 || current != value && !doc.Set(t.Section, t.Key, value)) { failed++; continue; }
                        if (current != value && !changed.Contains(t.Label)) changed.Add(t.Label);
                        done.Add((t, original, value));
                    }
                    // L'état d'origine est enregistré avant d'écrire : une coupure ne le fait pas perdre.
                    foreach (var (t, original, value) in done)
                        state.Keys[t.Id] = new SavedTweak { Place = t.Place, Section = t.Section, Key = t.Key, Original = original, Written = value };
                    Save();
                    doc.Save();
                    written += done.Count;
                }
                catch (Exception e) { Log.Error($"Profil de {g.Name} ({group.Key})", e); failed += group.Count(); }
            }
            state.Written = written;
            state.Kept = -1;
            Save();
            Log.Info($"Profil {Name(p)} de {g.Name} : " + (changed.Count > 0 ? $"{changed.Count} réglage(s) changé(s) ({string.Join(", ", changed)})" : "réglages déjà à ce niveau") + (failed > 0 ? $", {failed} refusé(s)" : "") + ".");
            return new(written, tweaks.Count, failed == 0 ? "" : failed == 1 ? $"1 réglage de {g.Name} n'a pas pu être écrit." : $"{failed} réglages de {g.Name} n'ont pas pu être écrits.", changed);
        }
    }

    /// <summary>Remet les réglages d'origine. Un réglage changé depuis dans le jeu par l'utilisateur est laissé tel quel.</summary>
    public static Report Restore(Game g)
    {
        lock (Gate)
        {
            if (!States.TryGetValue(g.Id, out var state) || state.Keys.Count == 0) return new(0, 0, "");
            int restored = 0, total = state.Keys.Count;
            foreach (var group in state.Keys.Values.GroupBy(k => k.Place).ToList())
            {
                try
                {
                    if (Open(group.Key) is { } doc)
                    {
                        foreach (var k in group)
                            if (doc.Get(k.Section, k.Key) == k.Written && k.Original != k.Written && doc.Set(k.Section, k.Key, k.Original)) restored++;
                        doc.Save();
                    }
                    else if (group.Key.StartsWith("HKCU\\") || File.Exists(group.Key)) continue;   // illisible pour l'instant : on réessaiera
                    foreach (var k in group) state.Keys.Remove(k.Place + "|" + k.Section + "|" + k.Key);
                }
                catch (Exception e) { Log.Error("Réglages d'origine de " + g.Name, e); }
            }
            state.Written = 0;
            state.Kept = -1;
            Save();
            if (restored > 0) Log.Info($"Réglages d'origine de {g.Name} remis ({restored}).");
            return new(restored, total, "");
        }
    }

    /// <summary>Copie unique du fichier d'origine, en plus du suivi réglage par réglage.</summary>
    private static void KeepCopy(Game g, string place)
    {
        if (place.StartsWith("HKCU\\")) return;
        Directory.CreateDirectory(CopyDir);
        string copy = Path.Combine(CopyDir, Fmt.ShortHash(place) + "_" + Path.GetFileName(place));
        if (!File.Exists(copy)) File.Copy(place, copy);
    }

    /// <summary>Après la partie : combien de réglages le jeu a-t-il gardés ? (un jeu peut réécrire les siens)</summary>
    private static void Check(Game g)
    {
        lock (Gate)
        {
            if (!States.TryGetValue(g.Id, out var state) || state.Keys.Count == 0) return;
            try
            {
                state.Kept = state.Keys.Values.GroupBy(k => k.Place).Sum(x => Open(x.Key) is { } doc ? x.Count(k => doc.Get(k.Section, k.Key) == k.Written) : 0);
                state.Written = state.Keys.Count;
                Save();
            }
            catch (Exception e) { Log.Error("Vérification du profil de " + g.Name, e); }
        }
    }

    /// <summary>Reprend dans un profil les réglages actuels du jeu (faits dans son propre menu).</summary>
    public static int Capture(Game g, LaunchProfile p)
    {
        lock (Gate)
        {
            if (p == LaunchProfile.None) return 0;
            if (!States.TryGetValue(g.Id, out var state)) state = States[g.Id] = new GameProfileState { Game = g.Name };
            var values = new Dictionary<string, string>();
            foreach (var group in TweaksFor(g).Tweaks.GroupBy(t => t.Place))
                if (Open(group.Key) is { } doc)
                    foreach (var t in group) if (doc.Get(t.Section, t.Key) is { } v) values[t.Id] = v;
            state.Custom[p.ToString()] = values;
            Save();
            return values.Count;
        }
    }

    public static bool IsCustom(Game g, LaunchProfile p) { lock (Gate) return States.TryGetValue(g.Id, out var s) && s.Custom.ContainsKey(p.ToString()); }
    public static void Forget(Game g, LaunchProfile p) { lock (Gate) { if (States.TryGetValue(g.Id, out var s) && s.Custom.Remove(p.ToString())) Save(); } }

    /// <summary>Ce que fait le profil pour ce jeu, réglage par réglage (affichage).</summary>
    public static List<(string Label, string Value)> Preview(Game g, LaunchProfile p)
    {
        var list = new List<(string, string)>();
        if (p == LaunchProfile.None) return list;
        lock (Gate)
        {
            States.TryGetValue(g.Id, out var state);
            Dictionary<string, string>? custom = null;
            state?.Custom.TryGetValue(p.ToString(), out custom);
            foreach (var group in TweaksFor(g).Tweaks.GroupBy(t => t.Place))
            {
                if (Open(group.Key) is not { } doc) continue;
                foreach (var t in group)
                {
                    string? original = state != null && state.Keys.TryGetValue(t.Id, out var saved) ? saved.Original : doc.Get(t.Section, t.Key);
                    string value = custom != null && custom.TryGetValue(t.Id, out string? mine) ? mine : Resolve(t, p, original);
                    if (list.Any(x => x.Item1 == t.Label)) continue;
                    list.Add((t.Label, original == null || original == value ? value : $"{original} → {value}"));
                }
            }
        }
        return list.Select(x => (x.Item1, x.Item2.Replace("false", "non").Replace("true", "oui"))).ToList();
    }

    public static string Summary(Game g)
    {
        var (tweaks, source) = TweaksFor(g);
        string game = tweaks.Count > 0 ? $"{tweaks.Select(t => t.Label).Distinct().Count()} réglages du jeu ({source})" : "réglages du jeu inconnus d'AstraHub";
        string amd = Amd.Available ? "pilote AMD pendant la partie" : "pas de pilote AMD";
        string kept = "";
        lock (Gate) if (States.TryGetValue(g.Id, out var s) && s.Kept >= 0 && s.Written > 0) kept = s.Kept == s.Written ? " · dernière partie : tout gardé par le jeu" : $" · dernière partie : le jeu a gardé {s.Kept} réglages sur {s.Written}";
        return game + " + " + amd + kept;
    }

    // ───────────── Lancement ─────────────
    /// <summary>Avant le lancement. <paramref name="tracked"/> : la fin de partie sera vue (sinon le pilote n'est pas touché).</summary>
    public static string Prepare(Game g, bool tracked)
    {
        if (!Allowed(g)) return "";
        var p = g.Settings.Profile;
        string running = SaveBackup.RunningName(SaveTarget.Of(g)) ?? "";
        var report = running.Length > 0 ? new Report(0, 0, "") : Apply(g, p);
        if (p == LaunchProfile.None) return "";
        int amd = tracked ? AmdProfile.Apply(g.Id, p) : 0;
        if (report.Message.Length > 0) return report.Message;
        // Ce qui a vraiment changé, pour que l'effet du profil se voie.
        string game = running.Length > 0 ? "jeu déjà ouvert, ses réglages ne changent qu'au prochain lancement"
            : report.Total == 0 ? $"réglages de {g.Name} inconnus d'AstraHub"
            : report.Changed is { Count: > 0 } c ? string.Join(", ", c.Take(4)) + (c.Count > 4 ? Fmt.Agree(c.Count - 4, $" et {c.Count - 4} autre(s)") : "")
            : "réglages du jeu déjà à ce niveau";
        string driver = !tracked || !Amd.Available ? "" : AmdProfile.LastChanges.Count > 0 ? " · AMD : " + string.Join(", ", AmdProfile.LastChanges) : amd > 0 ? " · pilote AMD déjà réglé ainsi" : "";
        return $"Profil {Name(p)} : {game}{driver}.";
    }

    public static void After(Game g)
    {
        if (!Allowed(g)) return;
        AmdProfile.Restore(g.Id);
        Check(g);
    }

    /// <summary>Change le profil d'un jeu ; « Mes réglages » remet tout de suite ceux d'origine si le jeu est fermé.</summary>
    public static void Select(Game g, LaunchProfile p)
    {
        g.Settings.Profile = p;
        g.NotifyProfile();
        App.Library.Save();
        if (p == LaunchProfile.None)
            _ = Task.Run(() => { try { if (SaveBackup.RunningName(SaveTarget.Of(g)) == null) Restore(g); } catch (Exception e) { Log.Error("Retour aux réglages d'origine", e); } });
    }

    public static LaunchProfile Next(LaunchProfile p) => All[((int)p + 1) % All.Length];
}

/// <summary>
/// Partie « pilote » d'un profil : réglages Radeon appliqués avant le lancement et remis à la fermeture du jeu (ou au prochain
/// démarrage après une coupure). ADLX n'offre pas d'accès aux profils par jeu d'Adrenalin : AstraHub règle donc le profil
/// global pendant la partie seulement. Un profil créé dans Adrenalin pour ce jeu reste prioritaire.
/// </summary>
public static class AmdProfile
{
    public class State
    {
        public string Game { get; set; } = "";
        public List<AmdBackup> Values { get; set; } = new();
    }

    public static string? FileOverride { get; set; }
    private static string StateFile => FileOverride ?? Path.Combine(AppPaths.Root, "amd_profil_state.json");
    private static readonly object Gate = new();

    /// <summary>Réglages gérés par le mode Latency : laissés tranquilles tant qu'il est actif.</summary>
    private static readonly AmdSetting[] LatencyOwned = { AmdSetting.AntiLag, AmdSetting.Chill, AmdSetting.VSyncMode, AmdSetting.EnhancedSync };

    public static List<(AmdSetting Setting, int Value, string Label)> Values(LaunchProfile p) => p switch
    {
        LaunchProfile.Performance => new()
        {
            (AmdSetting.AntiLag, 1, "Anti-Lag activé"), (AmdSetting.Chill, 0, "Chill désactivé"), (AmdSetting.VSyncMode, 0, "Synchro verticale toujours désactivée"), (AmdSetting.EnhancedSync, 0, "Enhanced Sync désactivé"),
            (AmdSetting.ImageSharpening, 0, "Netteté Radeon désactivée"), (AmdSetting.AnisotropicOn, 0, "Filtrage laissé au jeu"), (AmdSetting.TessellationMode, 2, "Tessellation limitée à 8×"), (AmdSetting.TessellationLevel, 8, ""),
        },
        LaunchProfile.Balanced => new()
        {
            (AmdSetting.AntiLag, 1, "Anti-Lag activé"), (AmdSetting.Chill, 0, "Chill désactivé"), (AmdSetting.VSyncMode, 1, "Synchro verticale au choix du jeu"), (AmdSetting.EnhancedSync, 0, "Enhanced Sync désactivé"),
            (AmdSetting.ImageSharpening, 0, "Netteté Radeon désactivée"), (AmdSetting.AnisotropicOn, 0, "Filtrage laissé au jeu"), (AmdSetting.TessellationMode, 0, "Tessellation optimisée AMD"),
        },
        LaunchProfile.Quality => new()
        {
            (AmdSetting.AntiLag, 1, "Anti-Lag activé"), (AmdSetting.Chill, 0, "Chill désactivé"), (AmdSetting.VSyncMode, 1, "Synchro verticale au choix du jeu"), (AmdSetting.EnhancedSync, 0, "Enhanced Sync désactivé"),
            (AmdSetting.ImageSharpening, 1, "Netteté Radeon (30 % si elle était coupée)"), (AmdSetting.Sharpness, 30, ""), (AmdSetting.AnisotropicOn, 1, "Filtrage anisotrope 16×"), (AmdSetting.AnisotropicLevel, 16, ""), (AmdSetting.TessellationMode, 1, "Tessellation complète"),
        },
        _ => new(),
    };

    public static int Apply(string gameId, LaunchProfile p)
    {
        lock (Gate)
        {
            RestoreCore();
            LastChanges = new();
            if (!Amd.Available) return 0;
            var state = new State { Game = gameId };
            int done = 0;
            // Netteté Radeon déjà activée par l'utilisateur (lue avant tout changement) : son intensité est gardée.
            var risOn = Amd.Read(AmdSetting.ImageSharpening).Where(x => x.Value == 1).Select(x => x.Key).ToHashSet();
            var changed = new List<string>();
            foreach (var (setting, value, label) in Values(p))
            {
                if (App.Latency.IsActive && LatencyOwned.Contains(setting)) continue;
                foreach (var v in Amd.Read(setting))
                {
                    if (setting == AmdSetting.Sharpness && risOn.Contains(v.Key)) continue;
                    if (v.Value == value) { done++; continue; }
                    var backup = new AmdBackup { Setting = setting, Key = v.Key, Target = v.Target, Value = v.Value };
                    // Niveau illisible tant que la fonction était coupée : rien à remettre, l'interrupteur suffit.
                    bool keep = !(setting is AmdSetting.AnisotropicLevel or AmdSetting.TessellationLevel && v.Value <= 0);
                    if (keep) { state.Values.Add(backup); Store.SaveJournal(StateFile, state); }   // avant d'écrire : rien n'est perdu en cas de coupure
                    if (Amd.Write(setting, value, v.Key) > 0) { done++; if (label.Length > 0 && !changed.Contains(label)) changed.Add(label); }
                    else if (keep) { state.Values.Remove(backup); Store.SaveJournal(StateFile, state); }
                }
            }
            LastChanges = changed;
            if (changed.Count > 0) Log.Info($"Profil {GameProfiles.Name(p)} : pilote AMD réglé pour la partie ({string.Join(", ", changed)}).");
            return done;
        }
    }

    /// <summary>Réglages du pilote réellement changés au dernier lancement (affichés à l'utilisateur).</summary>
    public static List<string> LastChanges { get; private set; } = new();

    public static void Restore(string gameId)
    {
        lock (Gate)
        {
            if (!File.Exists(StateFile)) return;
            if (Store.Load<State>(StateFile).Game == gameId) RestoreCore();
        }
    }

    /// <summary>Démarrage après une coupure, ou fermeture d'AstraHub.</summary>
    public static void RestoreAny() { lock (Gate) RestoreCore(); }

    private static void RestoreCore()
    {
        if (!File.Exists(StateFile)) return;
        if (!Amd.Available) return;
        foreach (var b in Enumerable.Reverse(Store.Load<State>(StateFile).Values))
            if (!(App.Latency.IsActive && LatencyOwned.Contains(b.Setting))) Amd.Write(b.Setting, b.Value, b.Key);
        try { File.Delete(StateFile); } catch { }
    }
}
