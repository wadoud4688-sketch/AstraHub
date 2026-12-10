using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Empreinte des réglages graphiques d'un jeu, pour que le comparatif Super Boost / Latency ne compare que des parties
/// jouées avec les mêmes réglages : passer le jeu en « bas » ou activer la génération d'images change les FPS bien plus
/// qu'un réglage de Windows. Lecture seule : fichiers de réglages du jeu (liste publique tirée de PCGamingWiki, dossiers
/// Unreal, registre Unity) et génération d'images du pilote AMD (Fluid Motion Frames).
/// </summary>
public static class GameConfig
{
    /// <summary>
    /// Settings : empreinte des réglages graphiques (null : aucun réglage trouvé). FrameGen : empreinte de la génération
    /// d'images, réglages du jeu et AFMF (null : inconnue). Entries / Files : réglages et fichiers lus.
    /// </summary>
    /// <summary>FrameGenOn : génération d'images activée, en clair (« dans le jeu (FSR3) », « AFMF du pilote ») ; « » : coupée ; null : inconnue.</summary>
    public sealed record Print(string? Settings, string? FrameGen, int Entries, int Files, string? FrameGenOn = null);

    /// <summary>Deux empreintes connues et différentes.</summary>
    public static bool Differs(string? a, string? b) => a != null && b != null && a != b;

    // Réglages retenus : ce qui change les performances ou l'image (recherche dans le nom du réglage et de sa section).
    private static readonly string[] Graphic =
    {
        "graphic", "video", "visual", "display", "render", "viewport", "resolution", "width", "height", "quality", "preset", "detail",
        "window", "fullscreen", "borderless", "vsync", "v-sync", "sync", "fps", "frame", "refresh", "hz", "dlss", "dlaa", "fsr", "xess",
        "upscal", "sharpen", "scal", "shadow", "texture", "ray", "pathtrac", "lighting", "illumination", "reflection", "ambient",
        "occlusion", "ssao", "hbao", "ssr", "fog", "cloud", "volumetric", "lod", "foliage", "grass", "vegetation", "tessellation",
        "anisotrop", "antialias", "anti-alias", "anti_alias", "taa", "msaa", "smaa", "fxaa", "blur", "dof", "depthoffield",
        "depth_of_field", "bloom", "effect", "postprocess", "post_process", "particle", "mesh", "distance", "draw", "hdr", "reflex",
        "antilag", "anti_lag", "latency", "gpu", "directx", "dx11", "dx12", "vulkan", "fov", "fieldofview", "field_of_view",
    };
    // Réglages écartés : son, commandes, interface, et valeurs qui changent seules (position de fenêtre, dates, tests automatiques).
    private static readonly string[] Ignored =
    {
        "volume", "sound", "audio", "music", "voice", "subtitle", "language", "sensitivity", "mouse", "controller", "gamepad",
        "vibration", "keybind", "binding", "crosshair", "hud", "brightness", "gamma", "windowpos", "position", "posx", "posy",
        "pos_x", "pos_y", "last", "timestamp", "playtime", "benchmark", "crash", "session", "launch", "uuid", "guid", "version", "seed",
    };
    private static readonly Regex FrameGenKey = new(@"frame.?gen|frame.?interp|dlss.?g(?![a-z])|multi.?frame|fluid.?motion|smooth.?motion|afmf|(?<![a-z])fg(?![a-z])", RegexOptions.Compiled);
    // Fichiers d'un dossier de réglages : extensions de réglages, ou fichiers texte au nom parlant.
    private static readonly string[] ConfigExt = { ".ini", ".cfg", ".vcfg", ".conf", ".config", ".settings", ".prefs", ".properties", ".lsx" };
    private static readonly string[] TextExt = { ".json", ".xml", ".txt", ".yaml", ".yml", ".vdf", ".lua", "" };
    private static readonly string[] ConfigName = { "setting", "config", "option", "pref", "video", "graphic", "display", "engine", "scalab", "render", "system", "user", "quality" };
    private static readonly string[] SkipName = { "log", "crash", "save", "slot", "cache", "backup", ".bak", "shader", "achievement", "telemetry", "analytics", "history", "report", "dump" };
    private const int MaxFiles = 120, MaxFileBytes = 1 << 20, MaxScanned = 3000;
    private const long MaxBytes = 8L << 20;

    /// <summary>Empreinte du jeu d'une partie (« pc:… ») et de la génération d'images du pilote.</summary>
    public static Print Read(string sessionKey)
    {
        Game? game = null;
        try
        {
            if (sessionKey.StartsWith("pc:"))
                game = App.Library.Games.ToList().FirstOrDefault(g => "pc:" + g.Id == sessionKey);
        }
        catch (Exception e) { Log.Error("Réglages du jeu " + sessionKey, e); }
        bool? afmf = null;
        try { afmf = Amd.FluidMotionFrames(); } catch { }
        return Compute(game, afmf);
    }

    public static Print Compute(Game? game, bool? afmf)
    {
        var entries = new List<string>();
        var frameGen = new List<string>();
        int files = 0;
        if (game != null)
        {
            try { files = Collect(game, entries, frameGen); }
            catch (Exception e) { Log.Error("Réglages du jeu " + game.Name, e); }
        }
        if (afmf is bool on) frameGen.Add("pilote:afmf=" + (on ? 1 : 0));
        string? settings = entries.Count == 0 ? null : Hash(entries.Concat(afmf is bool a ? new[] { "pilote:afmf=" + (a ? 1 : 0) } : Array.Empty<string>()));
        return new Print(settings, frameGen.Count == 0 ? null : Hash(frameGen), entries.Count, files, FrameGenText(frameGen));
    }

    private static readonly Regex FrameGenName = new(@"^(fsr|dlss|xess|afmf|amd|nvidia|intel|lossless|[2-8]x)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // Réglages voisins de la génération d'images qui ne disent pas si elle est activée (netteté, images visées, interface…).
    private static readonly Regex FrameGenDetail = new(@"sharp|target|fps|limit|ui|hud|scale|quality|preset|unsupported|supported|available|backend", RegexOptions.Compiled);

    /// <summary>
    /// Génération d'images en clair d'après les lignes « fichier:clé=valeur » : « dans le jeu (FSR3) », « AFMF du pilote »,
    /// les deux, « » si tout est coupé, null si aucune ligne.
    /// </summary>
    public static string? FrameGenText(IReadOnlyCollection<string> lines)
    {
        if (lines.Count == 0) return null;
        bool driver = false, game = false;
        string? name = null;
        foreach (string line in lines)
        {
            int colon = line.IndexOf(':'), eq = colon < 0 ? -1 : line.IndexOf('=', colon + 1);
            if (eq < 0) continue;
            string key = line[(colon + 1)..eq], value = line[(eq + 1)..].Trim().Trim('"');
            string v = value.ToLowerInvariant();
            if (line.StartsWith("pilote:afmf=")) { driver |= v == "1"; continue; }
            string leaf = key[(key.LastIndexOfAny(new[] { '/', '.', '@', '\\' }) + 1)..];   // nom du réglage, sans sa section
            if (FrameGenDetail.IsMatch(leaf.ToLowerInvariant())) continue;
            if (v is "true" or "1" or "on" or "yes" or "enabled" or "enable") game = true;
            else if (FrameGenName.IsMatch(v)) { game = true; name ??= value; }
        }
        var parts = new List<string>();
        if (game) parts.Add(name != null ? $"dans le jeu ({name})" : "dans le jeu");
        if (driver) parts.Add("AFMF du pilote");
        return string.Join(" + ", parts);
    }

    /// <summary>
    /// HDR choisi dans les réglages du jeu lui-même : vrai / faux, null si ses fichiers n'en disent rien. Lecture seule.
    /// </summary>
    public static bool? HdrSetting(Game game)
    {
        var entries = new List<string>();
        try { Collect(game, entries, new List<string>()); }
        catch (Exception e) { Log.Error("Réglages du jeu " + game.Name, e); return null; }
        return HdrFromEntries(entries);
    }

    // Réglages voisins du HDR qui ne disent pas s'il est activé (luminosité, étalonnage, HDR10+…).
    private static readonly Regex HdrDetail = new(@"10.?plus|nits|paper|white|peak|lumin|calib|contrast|satur|tone|mid|max|min|scale|bright|gamma|ui|hud|range|black|exposure|level|curve", RegexOptions.Compiled);

    /// <summary>Lignes « fichier:clé=valeur » : une clé HDR activée l'emporte ; sinon une clé coupée ; sinon inconnu.</summary>
    public static bool? HdrFromEntries(IEnumerable<string> entries)
    {
        bool on = false, off = false;
        foreach (string line in entries)
        {
            int colon = line.IndexOf(':'), eq = colon < 0 ? -1 : line.IndexOf('=', colon + 1);
            if (eq < 0) continue;
            string key = line[(colon + 1)..eq].ToLowerInvariant();
            if (!key.Contains("hdr") || HdrDetail.IsMatch(key)) continue;
            string value = line[(eq + 1)..].Trim().Trim('"', '\'').ToLowerInvariant();
            if (value is "true" or "1" or "on" or "yes" or "enabled" or "enable" or "hdr" || value.Contains("hdr10") || value.Contains("scrgb") || value is "pq" or "hdr_pq") on = true;
            else if (value is "false" or "0" or "off" or "no" or "disabled" or "disable" or "none" or "sdr") off = true;
        }
        return on ? true : off ? false : null;
    }

    private static string Hash(IEnumerable<string> lines) => Fmt.ShortHash(string.Join("\n", lines.OrderBy(l => l, StringComparer.Ordinal)));

    // ───────────── Où le jeu range ses réglages ─────────────
    private static int Collect(Game g, List<string> entries, List<string> frameGen)
    {
        var target = SaveTarget.Of(g);
        var picked = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int scanned = 0;
        void AddDir(string dir)
        {
            if (!Directory.Exists(dir) || SaveFinder.TooBroad(dir, target)) return;
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (string f in Directory.EnumerateFiles(dir, "*", options))
            {
                if (++scanned > MaxScanned) return;
                if (IsConfigFile(f)) picked.Add(f);
            }
        }
        // Liste publique : fichier précis (toujours lu) ou dossier (fichiers de réglages seulement).
        foreach (string template in SaveFinder.ConfigTemplates(g))
            foreach (string p in SaveFinder.Resolve(template, g))
            {
                if (File.Exists(p)) { if (!SkipName.Any(Path.GetFileName(p).ToLowerInvariant().Contains)) picked.Add(p); }
                else AddDir(p);
            }
        // Unreal : Saved\Config\Windows… du projet, dans AppData\Local ou à côté du jeu.
        foreach (string project in UnrealProjects(g))
            foreach (string root in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Path.GetFileName(project)), project })
                foreach (string platform in new[] { "Windows", "WindowsNoEditor", "WindowsClient", "WinGDK" })
                    AddDir(Path.Combine(root, "Saved", "Config", platform));

        long bytes = 0;
        int read = 0;
        foreach (string f in picked.Take(MaxFiles))
        {
            string? text = ReadText(f, ref bytes);
            if (text == null) continue;
            read++;
            Parse(Path.GetFileName(f).ToLowerInvariant(), text, entries, frameGen);
        }
        // Unity : réglages d'écran et de qualité dans le registre (HKCU\Software\éditeur\produit).
        foreach (var (company, product) in UnityProducts(g))
            if (ReadUnity(company, product, entries, frameGen)) read++;
        return read;
    }

    public static bool IsConfigFile(string path)
    {
        string name = Path.GetFileName(path).ToLowerInvariant();
        if (SkipName.Any(name.Contains)) return false;
        string ext = Path.GetExtension(name);
        return ConfigExt.Contains(ext) || TextExt.Contains(ext) && ConfigName.Any(name.Contains);
    }

    private static IEnumerable<string> UnrealProjects(Game g)
    {
        string install = g.InstallDir;
        if (!ProcessUtil.IsSafeGameDir(install) || !Directory.Exists(install)) yield break;
        string[] Dirs(string d) { try { return Directory.GetDirectories(d); } catch { return Array.Empty<string>(); } }
        foreach (string root in new[] { install }.Concat(Dirs(install)))
            foreach (string project in Dirs(root))
            {
                if (Path.GetFileName(project).Equals("Engine", StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(Path.Combine(project, "Binaries", "Win64")) || Directory.Exists(Path.Combine(project, "Binaries", "WinGDK")) || Directory.Exists(Path.Combine(project, "Content", "Paks")))
                    yield return project;
            }
    }

    private static IEnumerable<(string Company, string Product)> UnityProducts(Game g)
    {
        string install = g.InstallDir;
        if (!ProcessUtil.IsSafeGameDir(install) || !Directory.Exists(install)) yield break;
        string[] data;
        try { data = Directory.GetDirectories(install, "*_Data"); } catch { yield break; }
        foreach (string d in data)
        {
            string[] info;
            try { info = File.ReadAllLines(Path.Combine(d, "app.info")); } catch { continue; }
            if (info.Length >= 2 && info[0].Trim().Length > 0 && info[1].Trim().Length > 0) yield return (info[0].Trim(), info[1].Trim());
        }
    }

    private static bool ReadUnity(string company, string product, List<string> entries, List<string> frameGen)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\{company}\{product}");
            if (key == null) return false;
            foreach (string name in key.GetValueNames().Order(StringComparer.Ordinal))
            {
                // Les noms Unity finissent par « _h » et un hachage : on garde le nom lisible.
                string clean = Regex.Replace(name, @"_h\d+$", "");
                string value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
                {
                    byte[] b => b.Length > 0 && b[^1] == 0 && b[..^1].All(c => c >= 0x20) ? Encoding.UTF8.GetString(b, 0, b.Length - 1) : Convert.ToHexString(b.Take(64).ToArray()),
                    null => "",
                    var o => Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture) ?? "",
                };
                Add("unity", clean, value, entries, frameGen);
            }
            return true;
        }
        catch (Exception e) { Log.Error("Réglages Unity " + product, e); return false; }
    }

    private static string? ReadText(string path, ref long total)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > MaxFileBytes || total + fs.Length > MaxBytes) return null;
            var bytes = new byte[fs.Length];
            int n = 0;
            while (n < bytes.Length && fs.Read(bytes, n, bytes.Length - n) is int r and > 0) n += r;
            total += n;
            bool unicode = n >= 2 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF);
            if (!unicode && Array.IndexOf(bytes, (byte)0, 0, Math.Min(n, 4096)) >= 0) return null;   // fichier binaire
            using var reader = new StreamReader(new MemoryStream(bytes, 0, n), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch { return null; }
    }

    // ───────────── Lecture des réglages ─────────────
    /// <summary>Réglages graphiques d'un fichier (JSON, XML, INI ou « clé valeur »), ajoutés sous la forme « fichier:clé=valeur ».</summary>
    public static void Parse(string label, string text, List<string> entries, List<string> frameGen)
    {
        string t = text.TrimStart('﻿', ' ', '\t', '\r', '\n');
        if (t.Length == 0) return;
        if (t[0] == '{' || t[0] == '[' && label.EndsWith(".json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(t, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 64 });
                WalkJson(doc.RootElement, "", label, entries, frameGen);
                return;
            }
            catch (JsonException) { }
        }
        if (t[0] == '<')
        {
            try
            {
                using var reader = XmlReader.Create(new StringReader(t), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var root = XDocument.Load(reader).Root;
                if (root != null) WalkXml(root, "", label, entries, frameGen);
                return;
            }
            catch (XmlException) { }
        }
        string section = "";
        foreach (string raw in t.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#' || line.StartsWith("//")) continue;
            if (line[0] == '[' && line[^1] == ']') { section = line[1..^1]; continue; }
            string key, value;
            int eq = line.IndexOf('=');
            if (line[0] == '"')
            {
                int end = line.IndexOf('"', 1);
                if (end < 0) continue;
                key = line[1..end]; value = line[(end + 1)..];
            }
            else if (eq > 0) { key = line[..eq]; value = line[(eq + 1)..]; }
            else
            {
                int sp = line.IndexOfAny(new[] { ' ', '\t' });
                if (sp < 0) continue;
                key = line[..sp]; value = line[sp..];
            }
            Add(label, section + "/" + key.Trim(), value.Trim().Trim('"', ';', ',').Trim(), entries, frameGen);
        }
    }

    private static void WalkJson(JsonElement e, string path, string label, List<string> entries, List<string> frameGen)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                // Réglage nommé ({ "name": …, "value": … }) ; groupe nommé ({ "group_name": …, "options": [...] }).
                if (e.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && e.TryGetProperty("value", out var v)
                    && v.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                {
                    Add(label, path + "/" + n.GetString(), Scalar(v), entries, frameGen);
                    return;
                }
                string? group = e.TryGetProperty("group_name", out var gn) && gn.ValueKind == JsonValueKind.String ? gn.GetString() : null;
                foreach (var p in e.EnumerateObject())
                {
                    if (group != null && p.Name == "group_name") continue;
                    WalkJson(p.Value, path + "/" + (group ?? p.Name), label, entries, frameGen);
                }
                break;
            case JsonValueKind.Array:
                int i = 0;
                foreach (var item in e.EnumerateArray())
                {
                    WalkJson(item, item.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? path : $"{path}[{i}]", label, entries, frameGen);
                    i++;
                }
                break;
            default:
                Add(label, path, Scalar(e), entries, frameGen);
                break;
        }
    }

    private static string Scalar(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString() ?? "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => e.GetRawText(),
    };

    private static void WalkXml(XElement el, string path, string label, List<string> entries, List<string> frameGen)
    {
        string p = path + "/" + el.Name.LocalName;
        foreach (var a in el.Attributes()) Add(label, p + "@" + a.Name.LocalName, a.Value, entries, frameGen);
        if (!el.HasElements) { if (el.Value.Trim() is { Length: > 0 } v) Add(label, p, v, entries, frameGen); }
        else foreach (var c in el.Elements()) WalkXml(c, p, label, entries, frameGen);
    }

    private static void Add(string label, string key, string value, List<string> entries, List<string> frameGen)
    {
        string k = key.ToLowerInvariant();
        bool fg = FrameGenKey.IsMatch(k);
        if (!fg && (!Graphic.Any(k.Contains) || Ignored.Any(k.Contains))) return;
        if (value.Length > 80) value = value[..80];
        string line = label + ":" + key + "=" + value;
        entries.Add(line);
        if (fg) frameGen.Add(line);
    }
}
