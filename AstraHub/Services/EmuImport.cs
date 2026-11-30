using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Dossiers de jeux déjà connus des émulateurs eux-mêmes, lus dans leurs propres fichiers de réglages (lecture seule) :
/// un émulateur installé arrive dans AstraHub avec ses jeux, sans rien avoir à indiquer.
/// </summary>
public static class EmuImport
{
    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>Famille de l'émulateur, même pour une entrée ancienne enregistrée sans famille.</summary>
    public static string FamilyOf(Emulator e) =>
        e.Family.Length > 0 ? e.Family : EmulatorService.Identify(e.ExePath)?.Family ?? "";

    public static List<string> Folders(Emulator e)
    {
        var found = new List<string>();
        string exeDir = Path.GetDirectoryName(e.ExePath) ?? "";
        try
        {
            switch (FamilyOf(e))
            {
                case "yuzu":
                    // qt-config.ini : Paths\gamedirs\N\path=C:/Jeux/Switch
                    if (EmuTuning.YuzuConfigDir(e) is string cfg)
                        foreach (string line in ReadLines(Path.Combine(cfg, "qt-config.ini")))
                        {
                            var m = Regex.Match(line, @"^Paths\\gamedirs\\\d+\\path=(.+)$");
                            if (m.Success && !m.Groups[1].Value.Trim().ToUpperInvariant().Contains("NAND") && m.Groups[1].Value.Trim() != "SDMC")
                                found.Add(m.Groups[1].Value.Trim());
                        }
                    break;
                case "rpcs3":
                    // games.yml : « BCES00791: C:/Jeux/PS3/God of War/ » → dossier qui contient les jeux
                    foreach (string line in ReadLines(Path.Combine(exeDir, "config", "games.yml")))
                    {
                        var m = Regex.Match(line, @"^[A-Z]{4}\d{5}:\s*(.+)$");
                        if (!m.Success) continue;
                        string game = m.Groups[1].Value.Trim().Trim('"').TrimEnd('/', '\\');
                        string? parent = Path.GetDirectoryName(game.Replace('/', '\\'));
                        if (parent != null && !parent.StartsWith(exeDir, StringComparison.OrdinalIgnoreCase)) found.Add(parent);
                    }
                    break;
                case "dolphin":
                    // Dolphin.ini [General] ISOPath0=…
                    foreach (string ini in new[] { Path.Combine(exeDir, "User", "Config", "Dolphin.ini"), Path.Combine(Documents, "Dolphin Emulator", "Config", "Dolphin.ini"), Path.Combine(AppData, "Dolphin Emulator", "Config", "Dolphin.ini") })
                        foreach (string line in ReadLines(ini))
                        {
                            var m = Regex.Match(line, @"^ISOPath\d+\s*=\s*(.+)$");
                            if (m.Success) found.Add(m.Groups[1].Value.Trim());
                        }
                    break;
                case "pcsx2":
                    // PCSX2.ini [GameList] Paths = … / RecursivePaths = …
                    foreach (string ini in new[] { Path.Combine(exeDir, "inis", "PCSX2.ini"), Path.Combine(Documents, "PCSX2", "inis", "PCSX2.ini") })
                        foreach (string line in ReadLines(ini))
                        {
                            var m = Regex.Match(line, @"^(Recursive)?Paths\s*=\s*(.+)$");
                            if (m.Success) found.Add(m.Groups[2].Value.Trim());
                        }
                    break;
                case "shadps4":
                    // config.toml : installDirs = ["C:\\Jeux\\PS4", …] (ou tableau d'objets avec path = "…")
                    foreach (string toml in new[] { Path.Combine(exeDir, "user", "config.toml"), Path.Combine(AppData, "shadPS4", "config.toml") })
                    {
                        bool inDirs = false;
                        foreach (string line in ReadLines(toml))
                        {
                            if (Regex.IsMatch(line, @"^\s*(installDirs|install_dirs|installDirsEnabled)\s*=", RegexOptions.IgnoreCase)) inDirs = true;
                            else if (Regex.IsMatch(line, @"^\s*\w+\s*=") && !line.TrimStart().StartsWith("path", StringComparison.OrdinalIgnoreCase)) inDirs = false;
                            if (!inDirs && !Regex.IsMatch(line, @"^\s*path\s*=", RegexOptions.IgnoreCase)) continue;
                            foreach (Match q in Regex.Matches(line, "\"((?:[^\"\\\\]|\\\\.)+)\""))
                                found.Add(Regex.Unescape(q.Groups[1].Value));
                        }
                    }
                    break;
                case "vita3k":
                    found.AddRange(Vita3KAppDirs(e));
                    break;
                case "citra":
                    // Azahar / Lime3DS / Citra : qt-config.ini, comme Eden (Paths\gamedirs\N\path=…)
                    foreach (string dir3ds in new[] { Path.Combine(exeDir, "user", "config"), Path.Combine(AppData, "Azahar", "config"), Path.Combine(AppData, "Lime3DS", "config"), Path.Combine(AppData, "Citra", "config") })
                        foreach (string line in ReadLines(Path.Combine(dir3ds, "qt-config.ini")))
                        {
                            var m = Regex.Match(line, @"^Paths\\gamedirs\\\d+\\path=(.+)$");
                            if (m.Success && !m.Groups[1].Value.Trim().ToUpperInvariant().Contains("INSTALLED") && m.Groups[1].Value.Trim() != "SYSTEM")
                                found.Add(m.Groups[1].Value.Trim());
                        }
                    break;
                case "cemu":
                    // settings.xml : <GamePaths><Entry>C:\Jeux\WiiU</Entry></GamePaths>
                    foreach (string xml in new[] { Path.Combine(exeDir, "portable", "settings.xml"), Path.Combine(exeDir, "settings.xml"), Path.Combine(AppData, "Cemu", "settings.xml") })
                    {
                        string text = string.Join("\n", ReadLines(xml));
                        var paths = Regex.Match(text, @"<GamePaths>(.*?)</GamePaths>", RegexOptions.Singleline);
                        if (paths.Success)
                            foreach (Match entry in Regex.Matches(paths.Groups[1].Value, @"<Entry>([^<]+)</Entry>"))
                                found.Add(System.Net.WebUtility.HtmlDecode(entry.Groups[1].Value));
                    }
                    break;
            }
        }
        catch (Exception ex) { Log.Error("Dossiers de jeux de " + e.Name, ex); }
        return found.Select(Normalize).Where(d => d.Length > 3 && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Jeux installés dans Vita3K : &lt;dossier de données&gt;\ux0\app (dossier indiqué par « pref-path » dans config.yml, sinon emplacements par défaut).</summary>
    public static IEnumerable<string> Vita3KAppDirs(Emulator e)
    {
        string exeDir = Path.GetDirectoryName(e.ExePath) ?? "";
        var roots = new List<string>();
        foreach (string line in ReadLines(Path.Combine(exeDir, "config.yml")))
        {
            var m = Regex.Match(line, @"^pref-path:\s*(.+)$");
            if (m.Success) roots.Add(m.Groups[1].Value.Trim().Trim('"', '\''));
        }
        roots.Add(exeDir);
        roots.Add(Path.Combine(AppData, "Vita3K", "Vita3K"));
        roots.Add(Path.Combine(AppData, "Vita3K"));
        return roots.Select(r => Path.Combine(Normalize(r), "ux0", "app")).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static string Normalize(string path)
    {
        string p = path.Trim().Trim('"').Replace('/', '\\');
        while (p.Contains(@"\\") && !p.StartsWith(@"\\")) p = p.Replace(@"\\", @"\");
        return p.TrimEnd('\\');
    }

    private static IEnumerable<string> ReadLines(string file)
    {
        if (!File.Exists(file)) return Array.Empty<string>();
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        }
        catch { return Array.Empty<string>(); }
    }
}
