using System.IO.Compression;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Partie PlayStation 2 enregistrée telle quelle par PCSX2, à l'instant où elle a été laissée.</summary>
internal sealed record Ps2State(string Path, DateTime When);

/// <summary>
/// Reprise d'un jeu PlayStation 2. C'est PCSX2 qui enregistre (« Quitter et sauvegarder l'état » dans son menu pause, la fermeture
/// de sa fenêtre, ou une sauvegarde rapide) et qui recharge ; AstraHub retrouve la plus récente et la lui donne au lancement.
/// </summary>
internal static class Ps2Resume
{
    /// <summary>Dernière partie enregistrée de ce jeu, ou null.</summary>
    /// <param name="key">Clé du jeu dans la bibliothèque (« ps2:SLUS-20896 ») : sans numéro de série, on ne peut pas être sûr du jeu.</param>
    public static Ps2State? Find(Emulator emulator, string key)
    {
        try
        {
            return emulator.Family == "pcsx2" && key.StartsWith("ps2:", StringComparison.Ordinal) && DiscIds.Ps2SerialInText(key) is { } serial
                && EmuTuning.Pcsx2Ini(emulator) is { } ini ? Find(Folder(ini), serial) : null;
        }
        catch (Exception ex) { Log.Error("Reprise PlayStation 2", ex); return null; }
    }

    /// <summary>PCSX2 les nomme « SLUS-20896 (0123ABCD).resume.p2s » (reprise) ou « ….01.p2s » (sauvegarde rapide).</summary>
    internal static Ps2State? Find(string folder, string serial)
    {
        if (!Directory.Exists(folder)) return null;
        return new DirectoryInfo(folder).EnumerateFiles(serial + " (*.p2s").Where(f => f.Extension.Equals(".p2s", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.LastWriteTime).Where(Complete).Select(f => new Ps2State(f.FullName, f.LastWriteTime)).FirstOrDefault();
    }

    /// <summary>Le fichier est une archive entière de PCSX2 (écriture coupée par un arrêt du PC : ignorée).</summary>
    private static bool Complete(FileInfo file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file.FullName);
            return zip.GetEntry("PCSX2 Savestate Version.id") != null && zip.GetEntry("PCSX2 Internal Structures.dat") != null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Dossier des sauvegardes instantanées réglé dans PCSX2, compté depuis son dossier de données (celui qui contient « inis »).</summary>
    internal static string Folder(string ini)
    {
        string folder = "sstates", section = "";
        foreach (string line in File.ReadLines(ini))
        {
            if (line.StartsWith('[')) { section = line.Trim(); continue; }
            int equal = line.IndexOf('=');
            if (equal > 0 && section == "[Folders]" && line[..equal].Trim() == "Savestates" && line[(equal + 1)..].Trim() is { Length: > 0 } value) folder = value;
        }
        return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ini))!, folder));
    }

    /// <summary>Arguments de lancement avec la partie à reprendre. L'option passe en premier : après « -- », PCSX2 n'attend plus que le jeu.</summary>
    public static string Args(string args, string state) => $"-statefile \"{state}\" {args}";

    /// <summary>« aujourd'hui à 21:43 », « hier à 21:43 » ou « le 12/12 à 21:43 ».</summary>
    public static string When(DateTime when) => (when.Date == DateTime.Today ? "aujourd'hui" : when.Date == DateTime.Today.AddDays(-1) ? "hier"
        : "le " + when.ToString(when.Year == DateTime.Today.Year ? "dd/MM" : "dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)) + $" à {when:HH:mm}";
}
