using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Manette du joueur 1, vérifiée juste avant de lancer un émulateur : la manette branchée (DualSense, DualShock 4 ou Xbox)
/// est celle que l'émulateur utilisera.
/// <list type="bullet">
/// <item>PCSX2 : liaison SDL commune aux trois (voir <see cref="Pcsx2Pad"/>).</item>
/// <item>RPCS3 : un pilote par type de manette (« DualSense », « DualShock 4 », « XInput »). Si la manette prévue n'est
/// pas branchée, le joueur 1 passe sur celle qui l'est : vos propres réglages pour ce type s'ils ont déjà existé (gardés
/// par AstraHub à chaque changement), sinon vos réglages traduits bouton par bouton (Croix ↔ A…), et les valeurs de
/// départ de RPCS3 pour les zones mortes. Le pilote SDL (toutes les manettes) et les appareils spéciaux ne sont pas touchés.</item>
/// <item>Eden et ses dérivés : chaque liaison vise une manette précise (identifiant SDL). AstraHub garde la liaison de
/// chaque manette faite dans Eden et la remet quand c'est cette manette qui est branchée. Une manette jamais liée dans
/// Eden ne peut pas être devinée sans risque : il faut la lier une fois dans Eden.</item>
/// </list>
/// Rien n'est écrit pendant que l'émulateur tourne (il réécrirait son fichier en se fermant).
/// </summary>
public static class EmuPads
{
    public record Result(bool Changed, string Message);

    /// <summary>Fichier d'état propre aux tests.</summary>
    public static string? StateFileOverride { get; set; }
    private static string StateFile => StateFileOverride ?? Path.Combine(AppPaths.Root, "manettes.json");
    private static readonly object Gate = new();

    public static Result Ensure(Emulator e) => Ensure(e, Controllers.Connected());

    public static Result Ensure(Emulator e, IReadOnlyList<PadInfo> pads)
    {
        string family = EmuImport.FamilyOf(e);
        if (family == "pcsx2") { var p = Pcsx2Pad.Ensure(e); return new(p.Changed, p.Message); }
        if (family is not ("rpcs3" or "yuzu")) return new(false, "");
        if (pads.Count == 0) return new(false, "aucune manette branchée");
        if (Running(e.ExePath)) return new(false, e.Name + " déjà ouvert");
        try
        {
            if (family == "rpcs3")
            {
                var changed = Rpcs3Files(e).Select(f => Rpcs3File(f, pads)).Where(r => r.Changed).ToList();
                return changed.Count > 0 ? changed[0] : new(false, "manette déjà la bonne dans RPCS3");
            }
            string? dir = EmuTuning.YuzuConfigDir(e);
            return dir == null ? new(false, $"configuration de {e.Name} introuvable") : EdenFile(Path.Combine(dir, "qt-config.ini"), e.Name, pads);
        }
        catch (Exception ex)
        {
            Log.Error("Manette de " + e.Name, ex);
            return new(false, "Manette non vérifiée : " + ex.Message);
        }
    }

    private static bool Running(string exe)
    {
        var list = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
        foreach (var p in list) p.Dispose();
        return list.Length > 0;
    }

    // ───────────── Fichiers texte : encodage et fins de ligne gardés ─────────────
    private sealed record TextFile(List<string> Lines, string NewLine, bool Bom, bool EndsWithNewLine);

    private static TextFile ReadText(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        bool bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
        string text = new UTF8Encoding(false).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0));
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        bool ends = text.EndsWith('\n');
        if (ends) lines.RemoveAt(lines.Count - 1);
        return new(lines, text.Contains("\r\n") ? "\r\n" : "\n", bom, ends);
    }

    private static void WriteText(string path, TextFile t)
    {
        byte[] bytes = new UTF8Encoding(t.Bom).GetPreamble().Concat(new UTF8Encoding(false).GetBytes(string.Join(t.NewLine, t.Lines) + (t.EndsWithNewLine ? t.NewLine : ""))).ToArray();
        string tmp = path + ".astrahub-tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, true);   // jamais de fichier à moitié écrit
    }

    private static Dictionary<string, List<string>> LoadState() => Store.Load<Dictionary<string, List<string>>>(StateFile);

    // ═════════════ RPCS3 ═════════════
    /// <summary>Configurations de manettes actives : la générale et celles propres à un jeu (active_input_configurations.yml).</summary>
    public static List<string> Rpcs3Files(Emulator e)
    {
        string root = Path.Combine(Path.GetDirectoryName(e.ExePath) ?? "", "config", "input_configs");
        var files = new List<string>();
        string active = Path.Combine(root, "active_input_configurations.yml");
        if (File.Exists(active))
            foreach (string line in File.ReadAllLines(active))
                if (Regex.Match(line, @"^\s{2,}([^:]+):\s*(.+)$") is { Success: true } m)
                    files.Add(Path.Combine(root, m.Groups[1].Value.Trim(), Unquote(m.Groups[2].Value.Trim()) + ".yml"));
        if (files.Count == 0) files.Add(Path.Combine(root, "global", "Default.yml"));
        return files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Unquote(string v) => v.Length >= 2 && v[0] == '"' && v[^1] == '"' ? v[1..^1] : v;
    private static string Quote(string v) => v.Length == 0 || v is "Null" or "true" or "false" || Regex.IsMatch(v, @"[^A-Za-z0-9 +\-]") ? "\"" + v + "\"" : v;

    /// <summary>Touches de la manette émulée dont la valeur est un bouton (ou une combinaison « A&amp;B,C »).</summary>
    private static readonly string[] ButtonKeys =
    {
        "Left Stick Left", "Left Stick Down", "Left Stick Right", "Left Stick Up", "Right Stick Left", "Right Stick Down", "Right Stick Right", "Right Stick Up",
        "Start", "Select", "PS Button", "Square", "Cross", "Circle", "Triangle", "Left", "Down", "Right", "Up", "R1", "R2", "R3", "L1", "L2", "L3",
        "IR Nose", "IR Tail", "IR Left", "IR Right", "Tilt Left", "Tilt Right", "Orientation Reset Button", "Pressure Intensity Button", "Analog Limiter Button",
    };

    /// <summary>Valeurs de départ de RPCS3 (init_config de dualsense_pad_handler, ds4_pad_handler et xinput_pad_handler).</summary>
    private static Dictionary<string, string> Defaults(string handler)
    {
        bool x = handler == "XInput";
        var d = new Dictionary<string, string>
        {
            ["Left Stick Left"] = "LS X-", ["Left Stick Down"] = "LS Y-", ["Left Stick Right"] = "LS X+", ["Left Stick Up"] = "LS Y+",
            ["Right Stick Left"] = "RS X-", ["Right Stick Down"] = "RS Y-", ["Right Stick Right"] = "RS X+", ["Right Stick Up"] = "RS Y+",
            ["Start"] = x ? "Start" : "Options", ["Select"] = x ? "Back" : "Share", ["PS Button"] = x ? "Guide" : "PS Button",
            ["Square"] = x ? "X" : "Square", ["Cross"] = x ? "A" : "Cross", ["Circle"] = x ? "B" : "Circle", ["Triangle"] = x ? "Y" : "Triangle",
            ["Left"] = "Left", ["Down"] = "Down", ["Right"] = "Right", ["Up"] = "Up",
            ["R1"] = x ? "RB" : "R1", ["R2"] = x ? "RT" : "R2", ["R3"] = x ? "RS" : "R3", ["L1"] = x ? "LB" : "L1", ["L2"] = x ? "LT" : "L2", ["L3"] = x ? "LS" : "L3",
        };
        foreach (var k in ButtonKeys) d.TryAdd(k, "");
        return d;
    }

    /// <summary>Zones mortes et seuils de départ : DualSense / DualShock 4 (sticks sur 255) et XInput (sticks sur 32767, constantes du SDK XInput).</summary>
    private static readonly string[] NumberKeys = { "Left Stick Deadzone", "Right Stick Deadzone", "Left Stick Anti-Deadzone", "Right Stick Anti-Deadzone", "Left Trigger Threshold", "Right Trigger Threshold" };
    private static int[] NumberDefaults(string handler) => handler == "XInput" ? new[] { 7849, 8689, 4259, 4259, 30, 30 } : new[] { 40, 40, 33, 33, 0, 0 };
    private static int StickMax(string handler) => handler == "XInput" ? 32767 : 255;

    private static readonly Dictionary<string, string> PsToXbox = new()
    {
        ["Cross"] = "A", ["Circle"] = "B", ["Square"] = "X", ["Triangle"] = "Y", ["Options"] = "Start", ["Share"] = "Back", ["PS Button"] = "Guide",
        ["L1"] = "LB", ["R1"] = "RB", ["L2"] = "LT", ["R2"] = "RT", ["L3"] = "LS", ["R3"] = "RS",
    };
    private static readonly HashSet<string> Shared = new() { "Left", "Right", "Up", "Down", "LS X-", "LS X+", "LS Y+", "LS Y-", "RS X-", "RS X+", "RS Y+", "RS Y-" };
    private static readonly HashSet<string> PsNames = new() { "Triangle", "Circle", "Cross", "Square", "R1", "R2", "R3", "Options", "Share", "PS Button", "L1", "L2", "L3", "Touch Pad", "Touch Left", "Touch Right", "Touch Up", "Touch Down" };

    /// <summary>Un bouton d'un pilote vers un autre ; null s'il n'a pas d'équivalent (micro, pavé tactile vers Xbox…).</summary>
    public static string? TranslateButton(string token, string from, string to)
    {
        if (Shared.Contains(token)) return token;
        bool fromX = from == "XInput", toX = to == "XInput";
        if (!fromX && !toX) return PsNames.Contains(token) || to == "DualSense" && token == "Mic" ? token : null;
        if (fromX && toX) return token;
        if (!fromX) return PsToXbox.GetValueOrDefault(token);
        if (token is "LT+" or "RT+") token = token[..2];
        return PsToXbox.FirstOrDefault(p => p.Value == token).Key;
    }

    /// <summary>Valeur « A&amp;B,C » (combinaisons séparées par des virgules) traduite ; une combinaison incomplète est retirée.</summary>
    public static string TranslateValue(string value, string from, string to) =>
        string.Join(",", value.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(combo => combo.Split('&').Select(t => TranslateButton(t.Trim(), from, to)).ToList())
            .Where(c => c.All(t => t != null))
            .Select(c => string.Join("&", c)));

    private static bool Serves(string handler, PadKind kind) => handler switch
    {
        "DualSense" => kind == PadKind.DualSense,
        "DualShock 4" => kind == PadKind.DualShock4,
        "XInput" => kind == PadKind.Xbox,
        _ => false,
    };

    private static string HandlerFor(PadKind kind) => kind switch { PadKind.DualSense => "DualSense", PadKind.DualShock4 => "DualShock 4", _ => "XInput" };

    private static string DeviceFor(PadInfo pad) => pad.Kind switch
    {
        PadKind.DualSense => $"DualSense Pad #{pad.Slot + 1}",
        PadKind.DualShock4 => $"DS4 Pad #{pad.Slot + 1}",
        _ => $"XInput Pad #{pad.Slot + 1}",   // xinput_pad_handler : numéro = emplacement XInput + 1
    };

    /// <summary>Vérifie le joueur 1 d'un fichier de manettes de RPCS3 et le passe sur la manette branchée si besoin.</summary>
    public static Result Rpcs3File(string file, IReadOnlyList<PadInfo> pads)
    {
        lock (Gate)
        {
            var t = ReadText(file);
            var lines = t.Lines;
            int start = lines.FindIndex(l => l.TrimEnd() == "Player 1 Input:");
            if (start < 0) return new(false, "joueur 1 absent");
            int end = start + 1;
            while (end < lines.Count && (lines[end].Length == 0 || lines[end].StartsWith(' '))) end++;
            int hi = Find(lines, start, end, "  Handler:"), di = Find(lines, start, end, "  Device:");
            if (hi < 0 || di < 0) return new(false, "joueur 1 illisible");
            string handler = Unquote(lines[hi][(lines[hi].IndexOf(':') + 1)..].Trim());
            string device = Unquote(lines[di][(lines[di].IndexOf(':') + 1)..].Trim());
            // Pilote SDL (toutes les manettes), volant, PS Move, clavier/souris choisis à part : votre choix, gardé.
            if (handler is not ("DualSense" or "DualShock 4" or "XInput" or "Null")) return new(false, $"pilote {handler} gardé");

            // Manette du bon type branchée : seul le numéro est corrigé s'il vise une manette absente.
            var same = pads.Where(p => Serves(handler, p.Kind)).ToList();
            if (same.Count > 0)
            {
                if (same.Any(p => DeviceFor(p) == device)) return new(false, "manette déjà la bonne");
                lines[di] = "  Device: " + Quote(DeviceFor(same[0]));
                WriteText(file, t);
                Log.Info($"RPCS3 : joueur 1 sur {DeviceFor(same[0])} (au lieu de {device}) — {file}");
                return new(true, $"RPCS3 : manette du joueur 1 retrouvée ({same[0].Name}).");
            }

            var pad = pads.OrderBy(p => p.Kind).First();   // DualSense, puis DualShock 4, puis Xbox
            string target = HandlerFor(pad.Kind);
            var state = LoadState();
            var block = lines.GetRange(start, end - start);
            // Réglages actuels gardés pour leur type de manette : ils reviendront avec elle.
            if (handler != "Null") state[$"rpcs3|{file}|{handler}"] = block;
            List<string> next;
            if (state.TryGetValue($"rpcs3|{file}|{target}", out var saved) && saved.Count > 3 && saved[0] == block[0]) next = saved.ToList();
            else next = Translate(block, handler, target);
            int nh = Find(next, 0, next.Count, "  Handler:"), nd = Find(next, 0, next.Count, "  Device:");
            next[nh] = "  Handler: " + Quote(target);
            next[nd] = "  Device: " + Quote(DeviceFor(pad));
            if (!Store.Save(StateFile, state)) return new(false, "état des manettes impossible à enregistrer");
            lines.RemoveRange(start, end - start);
            lines.InsertRange(start, next);
            WriteText(file, t);
            Log.Info($"RPCS3 : joueur 1 passé de {handler} ({device}) à {target} ({DeviceFor(pad)}) — {file}");
            return new(true, $"RPCS3 : joueur 1 sur votre {pad.Name} (la manette prévue n'est pas branchée).");
        }
    }

    private static int Find(List<string> lines, int start, int end, string prefix)
    {
        for (int i = start; i < end; i++) if (lines[i].StartsWith(prefix, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>Bloc du joueur 1 traduit d'un pilote à l'autre (depuis « Null » : valeurs de départ de RPCS3).</summary>
    private static List<string> Translate(List<string> block, string from, string to)
    {
        var defaults = Defaults(to);
        int[] fromNumbers = NumberDefaults(from), toNumbers = NumberDefaults(to);
        var result = new List<string>(block.Count);
        bool inMotion = false;
        foreach (string line in block)
        {
            var m = Regex.Match(line, @"^(    )([^:]+):\s*(.*)$");
            if (!m.Success)
            {
                // « Axis » d'un capteur de mouvement : propre au pilote, vidé en changeant de famille de manette.
                if (inMotion && Regex.IsMatch(line, @"^      Axis:"))
                {
                    string axis = Unquote(line[(line.IndexOf(':') + 1)..].Trim());
                    bool keep = from != "Null" && (from == "XInput") == (to == "XInput");
                    result.Add("      Axis: " + Quote(keep ? axis : ""));
                }
                else result.Add(line);
                continue;
            }
            string key = m.Groups[2].Value, value = Unquote(m.Groups[3].Value.Trim());
            inMotion = key.StartsWith("Motion Sensor ");
            if (ButtonKeys.Contains(key))
            {
                string v = from == "Null" ? defaults[key] : TranslateValue(value, from, to);
                if (from != "Null" && v.Length == 0 && value.Length > 0) v = defaults[key];   // rien d'équivalent : bouton de départ
                result.Add("    " + key + ": " + Quote(v));
            }
            else if (Array.IndexOf(NumberKeys, key) is int i and >= 0 && int.TryParse(value, out int n))
            {
                // Valeur de départ → valeur de départ du nouveau pilote ; valeur à vous → même proportion (sticks) ou même seuil (gâchettes).
                int v = from == "Null" || n == fromNumbers[i] ? toNumbers[i] : i < 4 ? (int)Math.Round(n * (double)StickMax(to) / StickMax(from)) : n;
                result.Add("    " + key + ": " + v);
            }
            else result.Add(line);
        }
        return result;
    }

    // ═════════════ Eden et dérivés ═════════════
    private static readonly Regex EdenBinding = new(@"^(player_0_(?:button_\w+|lstick|rstick|motion\w+)(?:\\default)?)=", RegexOptions.Compiled);

    /// <summary>
    /// Identifiant SDL d'une liaison Eden (32 chiffres hexadécimaux, octets du GUID SDL, contrôle du nom à zéro) :
    /// octets 4-5 fabricant, 8-9 produit, 14 pilote SDL (« x » XInput, « h » HIDAPI…). Branchée ou non.
    /// </summary>
    public static bool? GuidConnected(string guid, IReadOnlyList<PadInfo> pads)
    {
        if (guid.Length != 32) return null;
        byte[] b = Convert.FromHexString(guid);
        int vendor = b[4] | b[5] << 8, product = b[8] | b[9] << 8;
        if (b[14] == (byte)'x' || vendor == 0x045E) return pads.Any(p => p.Kind == PadKind.Xbox);
        if (vendor == 0x054C) return pads.Any(p => p.Vendor == vendor && p.Product == product);
        return null;   // autre manette (Switch, 8BitDo…) : on ne sait pas la voir, on n'y touche pas
    }

    /// <summary>Vérifie le joueur 1 d'Eden (qt-config.ini) et remet la liaison faite dans Eden pour la manette branchée.</summary>
    public static Result EdenFile(string file, string name, IReadOnlyList<PadInfo> pads)
    {
        if (!File.Exists(file)) return new(false, $"configuration de {name} introuvable");
        lock (Gate)
        {
            var t = ReadText(file);
            var lines = t.Lines;
            var idx = Enumerable.Range(0, lines.Count).Where(i => EdenBinding.IsMatch(lines[i])).ToList();
            if (idx.Count == 0) return new(false, "joueur 1 absent");
            string? bound = idx.SelectMany(i => Regex.Matches(lines[i], @"engine:sdl[^""]*?guid:([0-9a-f]{32})").Select(m => m.Groups[1].Value))
                .GroupBy(g => g).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            var state = LoadState();
            string prefix = $"eden|{file}|";
            if (bound != null && GuidConnected(bound, pads) is bool connected)
            {
                state[prefix + bound] = idx.Select(i => lines[i]).ToList();   // liaison faite dans Eden pour cette manette : gardée
                if (connected) { Store.Save(StateFile, state); return new(false, "manette déjà la bonne"); }
            }
            else if (bound != null) return new(false, "manette liée inconnue d'AstraHub : gardée");
            var other = state.Where(s => s.Key.StartsWith(prefix) && s.Key[prefix.Length..] != bound && GuidConnected(s.Key[prefix.Length..], pads) == true)
                .Select(s => s.Value).FirstOrDefault();
            if (other == null)
            {
                Store.Save(StateFile, state);
                var pad = pads.OrderBy(p => p.Kind).First();
                return new(false, $"{name} : votre {pad.Name} n'a encore jamais été liée dans {name}. Liez-la une fois (Émulation > Configurer > Contrôles) ; AstraHub la remettra ensuite tout seul.");
            }
            var byKey = other.ToDictionary(l => EdenBinding.Match(l).Groups[1].Value);
            foreach (int i in idx)
                if (byKey.Remove(EdenBinding.Match(lines[i]).Groups[1].Value, out var line)) lines[i] = line;
            lines.InsertRange(idx[^1] + 1, byKey.Values);   // clés absentes du fichier : ajoutées avec les autres
            if (!Store.Save(StateFile, state)) return new(false, "état des manettes impossible à enregistrer");
            WriteText(file, t);
            string newGuid = Regex.Match(string.Join("\n", other), @"guid:([0-9a-f]{32})").Groups[1].Value;
            Log.Info($"{name} : joueur 1 remis sur la manette {newGuid} (liaison faite dans {name}) au lieu de {bound ?? "aucune"} — {file}");
            var now = pads.FirstOrDefault(p => GuidConnected(newGuid, new[] { p }) == true) ?? pads[0];
            return new(true, $"{name} : joueur 1 sur votre {now.Name}.");
        }
    }
}
