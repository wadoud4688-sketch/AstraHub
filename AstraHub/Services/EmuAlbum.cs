using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Captures d'écran prises dans les émulateurs Switch (lecture seule), pour l'album du mode canapé.</summary>
public static class EmuAlbum
{
    private static readonly string[] Images = { ".png", ".jpg", ".jpeg", ".bmp" };

    /// <summary>Dossiers de captures de ces émulateurs : celui choisi dans leurs réglages, sinon leur dossier habituel.</summary>
    public static List<string> Folders(IEnumerable<Emulator> emulators)
    {
        var found = new List<string>();
        foreach (var e in emulators)
        {
            string family = EmuImport.FamilyOf(e);
            if (family == "yuzu" && EmuTuning.YuzuConfigDir(e) is { } config)
            {
                string? chosen = Setting(Path.Combine(config, "qt-config.ini"), @"Screenshots\screenshot_path")?.Replace('/', '\\');
                found.Add(chosen is { Length: > 3 } && Directory.Exists(chosen) ? chosen : Path.Combine(Path.GetDirectoryName(config)!, "screenshots"));
            }
            else if (Path.GetFileNameWithoutExtension(e.ExePath).StartsWith("ryujinx", StringComparison.OrdinalIgnoreCase))
                foreach (string root in new[] { Path.Combine(Path.GetDirectoryName(e.ExePath) ?? "", "portable"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ryujinx") })
                    found.Add(Path.Combine(root, "screenshots"));
        }
        return found.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Les captures, la plus récente d'abord (500 au plus).</summary>
    public static List<(string Path, DateTime Taken)> Shots(IEnumerable<Emulator> emulators) => Folders(emulators)
        .SelectMany(f => new DirectoryInfo(f).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 2 }))
        .Where(f => Images.Contains(f.Extension.ToLowerInvariant()))
        .OrderByDescending(f => f.LastWriteTime).Take(500).Select(f => (f.FullName, f.LastWriteTime)).ToList();

    private static string? Setting(string file, string key)
    {
        try
        {
            foreach (string line in File.ReadLines(file))
                if (line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) return line[(key.Length + 1)..].Trim().Trim('"');
        }
        catch { }   // réglages absents ou occupés : dossier habituel
        return null;
    }
}
