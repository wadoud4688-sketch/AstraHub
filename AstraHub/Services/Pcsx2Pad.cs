using System.Diagnostics;
using System.Text;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Manette du port 1 de PCSX2, vérifiée avant chaque lancement : si aucune manette n'y est liée (clavier seul, le réglage
/// de départ de PCSX2), AstraHub ajoute la liaison que donne le bouton « Automatic Mapping » de PCSX2 pour la première
/// manette (SDL-0). SDL nomme les boutons par leur place (FaceSouth = Croix sur DualShock 4 / DualSense, A sur Xbox),
/// donc la même liaison sert pour les trois. Les touches du clavier restent : chaque bouton a simplement une ligne de plus
/// (PCSX2 lit toutes les lignes d'une même clé, InputManager : GetStringList ; INISettingsInterface : m_ini(true, true)).
/// Une liaison choisie dans PCSX2 (manette SDL, XInput ou DInput) n'est jamais touchée, ni un port 1 réglé sur un autre
/// appareil que la DualShock 2. Noms relevés dans SDLInputSource.cpp (s_sdl_button_setting_names, s_sdl_axis_setting_names)
/// et présents dans pcsx2-qt.exe.
/// </summary>
public static class Pcsx2Pad
{
    /// <summary>Commande de la DualShock 2 → bouton ou demi-axe SDL (GetGenericBindingMapping de PCSX2).</summary>
    public static readonly (string Key, string Bind)[] Bindings =
    {
        ("Up", "DPadUp"), ("Right", "DPadRight"), ("Down", "DPadDown"), ("Left", "DPadLeft"),
        ("Triangle", "FaceNorth"), ("Circle", "FaceEast"), ("Cross", "FaceSouth"), ("Square", "FaceWest"),
        ("Select", "Back"), ("Start", "Start"),
        ("L1", "LeftShoulder"), ("L2", "+LeftTrigger"), ("R1", "RightShoulder"), ("R2", "+RightTrigger"),
        ("L3", "LeftStick"), ("R3", "RightStick"),
        ("LUp", "-LeftY"), ("LRight", "+LeftX"), ("LDown", "+LeftY"), ("LLeft", "-LeftX"),
        ("RUp", "-RightY"), ("RRight", "+RightX"), ("RDown", "+RightY"), ("RLeft", "-RightX"),
        ("Analog", "Guide"), ("LargeMotor", "LargeMotor"), ("SmallMotor", "SmallMotor"),
    };

    public record Result(bool Changed, string Message);

    private static readonly string[] Devices = { "SDL-", "XInput-", "DInput-" };

    /// <summary>Lie la manette au port 1 de cet émulateur PCSX2 si besoin (avant son lancement).</summary>
    public static Result Ensure(Emulator e)
    {
        string? ini = EmuTuning.Pcsx2Ini(e);
        if (ini == null) return new(false, "configuration de PCSX2 introuvable (lancez-le une fois)");
        // PCSX2 déjà ouvert : il réécrit son fichier en se fermant ; la manette sera liée au prochain lancement.
        if (Running(e.ExePath)) return new(false, "PCSX2 déjà ouvert");
        return EnsureFile(ini);
    }

    private static bool Running(string exe)
    {
        var list = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
        foreach (var p in list) p.Dispose();
        return list.Length > 0;
    }

    private static string KeyOf(string line)
    {
        int eq = line.IndexOf('=');
        return eq < 0 ? "" : line[..eq].Trim();
    }

    private static string ValueOf(string line)
    {
        int eq = line.IndexOf('=');
        return eq < 0 ? "" : line[(eq + 1)..].Trim();
    }

    /// <summary>Section [nom] : ligne d'en-tête et fin (exclue), ou (-1, -1).</summary>
    private static (int Start, int End) Section(List<string> lines, string name)
    {
        int start = lines.FindIndex(l => l.Trim().Equals("[" + name + "]", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return (-1, -1);
        int end = start + 1;
        while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
        return (start, end);
    }

    /// <summary>Vérifie et complète ce PCSX2.ini (encodage, fins de ligne et présentation du fichier gardés).</summary>
    public static Result EnsureFile(string ini)
    {
        try
        {
            byte[] raw = File.ReadAllBytes(ini);
            bool bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            string text = new UTF8Encoding(false).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0));
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            bool endsWithNewLine = text.EndsWith('\n');
            if (endsWithNewLine) lines.RemoveAt(lines.Count - 1);

            var (start, end) = Section(lines, "Pad1");
            if (start >= 0)
            {
                var body = lines.GetRange(start + 1, end - start - 1);
                string? type = body.Where(l => KeyOf(l).Equals("Type", StringComparison.OrdinalIgnoreCase)).Select(ValueOf).LastOrDefault();
                if (type != null && !type.Equals("DualShock2", StringComparison.OrdinalIgnoreCase))
                    return new(false, $"port 1 de PCSX2 réglé sur un autre appareil ({type})");
                if (body.Any(l => KeyOf(l).Length > 0 && Devices.Any(d => ValueOf(l).Contains(d, StringComparison.OrdinalIgnoreCase))))
                    return new(false, "manette déjà liée dans PCSX2");
            }

            // SDL coupé dans PCSX2 (et aucune manette liée) : rallumé, sinon la liaison ne servirait à rien.
            bool sdlOn = false;
            var (inStart, inEnd) = Section(lines, "InputSources");
            for (int i = inStart + 1; inStart >= 0 && i < inEnd; i++)
                if (KeyOf(lines[i]).Equals("SDL", StringComparison.OrdinalIgnoreCase) && ValueOf(lines[i]).Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = lines[i][..(lines[i].IndexOf('=') + 1)] + (lines[i].Contains("= ") ? " " : "") + "true";
                    sdlOn = true;
                }

            (start, end) = Section(lines, "Pad1");
            if (start < 0)
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                lines.Add("[Pad1]");
                (start, end) = (lines.Count - 1, lines.Count);
            }
            var section = lines.GetRange(start + 1, end - start - 1);
            int tail = section.Count;
            while (tail > 0 && section[tail - 1].Trim().Length == 0) tail--;   // lignes vides de fin : gardées après nos ajouts
            var content = section.Take(tail).ToList();
            string sep = content.Any(l => l.Contains(" = ")) || content.Count == 0 ? " = " : "=";
            foreach (var (key, bind) in Bindings)
            {
                string line = key + sep + "SDL-0/" + bind;
                int last = content.FindLastIndex(l => KeyOf(l).Equals(key, StringComparison.OrdinalIgnoreCase));
                if (last >= 0) content.Insert(last + 1, line);   // juste après la touche du clavier du même bouton
                else content.Add(line);
            }
            lines.RemoveRange(start + 1, end - start - 1);
            lines.InsertRange(start + 1, content.Concat(section.Skip(tail)));

            string output = string.Join(nl, lines) + (endsWithNewLine ? nl : "");
            byte[] bytes = new UTF8Encoding(false).GetBytes(output);
            if (bom) bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(bytes).ToArray();
            // Fichier complet écrit à côté puis mis à la place : jamais de PCSX2.ini à moitié écrit.
            string tmp = ini + ".astrahub-tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, ini, true);
            Log.Info($"PCSX2 : manette liée au port 1 (SDL-0, {Bindings.Length} commandes, clavier gardé){(sdlOn ? ", source SDL rallumée" : "")} — {ini}");
            return new(true, "Manette liée dans PCSX2 (DualShock 4, DualSense ou Xbox : la première branchée). Le clavier marche toujours.");
        }
        catch (Exception ex)
        {
            Log.Error("Manette PCSX2 " + ini, ex);
            return new(false, "Manette non liée dans PCSX2 : " + ex.Message);
        }
    }
}
