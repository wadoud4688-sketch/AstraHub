using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Core;

/// <summary>
/// Retrouve le BIOS PlayStation 2 et le firmware PlayStation 3 que l'utilisateur a déjà donnés à PCSX2 et RPCS3, pour en lire
/// les sons et les images du menu. Lecture seule : rien n'est copié sur le disque, fourni avec AstraHub ni téléchargé.
/// </summary>
internal static class ConsoleFiles
{
    /// <summary>Fichier et dossier changés par les bancs de test (« » : comme si l'utilisateur n'en avait pas).</summary>
    internal static string? BiosOverride, FirmwareOverride;

    private static readonly object Gate = new();
    private static (string File, DateTime Time, Ps2Bios? Bios) _bios;

    /// <summary>BIOS de l'utilisateur avec son menu, ou null. Gardé en mémoire jusqu'à <see cref="Forget"/>.</summary>
    public static Ps2Bios? Ps2()
    {
        lock (Gate)
        {
            foreach (string file in BiosFiles())
            {
                var time = File.GetLastWriteTimeUtc(file);
                if (_bios.File == file && _bios.Time == time) { if (_bios.Bios != null) return _bios.Bios; continue; }
                _bios = (file, time, Ps2Bios.Open(file));
                if (_bios.Bios != null) return _bios.Bios;
            }
            return null;
        }
    }

    public static void Forget() { lock (Gate) _bios = default; }

    /// <summary>Le BIOS choisi dans PCSX2, sinon ceux de son dossier.</summary>
    private static IEnumerable<string> BiosFiles()
    {
        if (BiosOverride != null) return File.Exists(BiosOverride) ? [BiosOverride] : [];
        var files = new List<string>();
        foreach (var emulator in Emulators("pcsx2"))
            try
            {
                if (EmuTuning.Pcsx2Ini(emulator) is not { } ini) continue;
                string folder = "bios", name = "", section = "";
                foreach (string line in File.ReadLines(ini))
                {
                    if (line.StartsWith('[')) { section = line.Trim(); continue; }
                    int equal = line.IndexOf('=');
                    if (equal < 0) continue;
                    string key = line[..equal].Trim(), value = line[(equal + 1)..].Trim();
                    if (section == "[Folders]" && key == "Bios" && value.Length > 0) folder = value;
                    else if (section == "[Filenames]" && key == "BIOS") name = value;
                }
                // Chemins relatifs : comptés depuis le dossier de données de PCSX2, celui qui contient « inis ».
                folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ini))!, folder));
                if (name.Length > 0 && File.Exists(Path.Combine(folder, name))) files.Add(Path.Combine(folder, name));
                if (Directory.Exists(folder))
                    files.AddRange(new DirectoryInfo(folder).EnumerateFiles().Where(f => f.Length is >= 0x380000 and <= 0x800000).OrderByDescending(f => f.Name).Select(f => f.FullName).Take(8));
            }
            catch (Exception ex) { Log.Error("Recherche du BIOS PlayStation 2", ex); }
        return files.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Dossier « vsh\resource » du firmware installé dans RPCS3, ou null.</summary>
    public static string? Ps3()
    {
        if (FirmwareOverride != null) return Directory.Exists(FirmwareOverride) ? FirmwareOverride : null;
        foreach (var emulator in Emulators("rpcs3"))
        {
            string home = Path.GetDirectoryName(emulator.ExePath) ?? "";
            foreach (string root in new[] { Path.Combine(home, "portable"), home })
            {
                string folder = Path.Combine(root, "dev_flash", "vsh", "resource");
                if (File.Exists(Path.Combine(folder, "system_plugin.rco"))) return folder;
            }
        }
        return null;
    }

    private static List<Emulator> Emulators(string family)
    {
        try { return App.Settings.Emulators.ToList().Where(e => e.Family == family && File.Exists(e.ExePath)).ToList(); }
        catch { return []; }   // liste changée pendant la lecture : au prochain passage
    }
}
