using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Un trophée d'un jeu PlayStation 3, avec sa date s'il est débloqué.</summary>
/// <param name="Grade">P (platine), G (or), S (argent) ou B (bronze).</param>
/// <param name="Hidden">Masqué par le jeu tant qu'il n'est pas débloqué.</param>
internal sealed record Trophy(int Id, char Grade, string Name, string Detail, bool Hidden, DateTime? Earned, string Image);

/// <summary>Les trophées d'un jeu.</summary>
/// <param name="Id">Identifiant de la liste (« NPWR00950_00 »), le même que sur le disque du jeu.</param>
internal sealed record TrophySet(string Id, string Title, string Icon, List<Trophy> Trophies)
{
    public int Earned => Trophies.Count(t => t.Earned != null);
    public DateTime Last => Trophies.Max(t => t.Earned) ?? DateTime.MinValue;
}

/// <summary>
/// Trophées que RPCS3 garde sur le PC (dev_hdd0\home\…\trophy), lus tels quels : c'est toujours le jeu qui les débloque et RPCS3
/// qui les enregistre. AstraHub n'écrit rien dans ces dossiers.
/// </summary>
internal static class Ps3Trophies
{
    public const string StateFile = "TROPUSR.DAT";

    /// <summary>Dossiers « home » des RPCS3 de l'utilisateur ; changés par les bancs de test.</summary>
    internal static List<string>? HomesOverride;

    /// <summary>Dossiers « home » (un sous-dossier par utilisateur de la console), avec le dossier de RPCS3 qui les tient.</summary>
    public static List<(string Home, string Emulator)> Homes(IEnumerable<Emulator> emulators)
    {
        if (HomesOverride != null) return HomesOverride.Where(Directory.Exists).Select(h => (h, Path.GetFullPath(Path.Combine(h, "..", "..")))).ToList();
        var found = new List<(string, string)>();
        foreach (var e in emulators.Where(e => e.Family == "rpcs3" && e.ExePath.Length > 0))
        {
            string exe = Path.GetDirectoryName(e.ExePath) ?? "";
            foreach (string root in new[] { Path.Combine(exe, "portable"), exe })
                try
                {
                    string home = Path.Combine(Disk(root), "home");
                    if (Directory.Exists(home)) found.Add((Path.GetFullPath(home), root));
                }
                catch (Exception ex) { Log.Error("Dossier de la PlayStation 3 dans " + root, ex); }
        }
        return found.DistinctBy(f => f.Item1.ToLowerInvariant()).ToList();
    }

    /// <summary>« dev_hdd0 », à sa place habituelle ou là où l'utilisateur l'a mis (réglages de RPCS3, vfs.yml).</summary>
    private static string Disk(string root)
    {
        foreach (string file in new[] { Path.Combine(root, "config", "vfs.yml"), Path.Combine(root, "vfs.yml") })
        {
            if (!File.Exists(file)) continue;
            string emulator = root;
            foreach (string line in File.ReadLines(file))
            {
                int cut = line.IndexOf(": ", StringComparison.Ordinal);
                if (cut < 0) continue;
                string key = line[..cut].Trim().Trim('"'), value = line[(cut + 2)..].Trim().Trim('"');
                if (key == "$(EmulatorDir)" && value.Length > 0) emulator = value;
                else if (key == "/dev_hdd0/" && value.Length > 0) return Path.GetFullPath(value.Replace("$(EmulatorDir)", emulator.TrimEnd('/', '\\') + "\\"));
            }
        }
        return Path.Combine(root, "dev_hdd0");
    }

    /// <summary>Un dossier par jeu qui a des trophées, pour tous les utilisateurs de la console.</summary>
    public static IEnumerable<string> Folders(string home) => Directory.EnumerateDirectories(home)
        .Select(user => Path.Combine(user, "trophy")).Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories)
        .Where(set => File.Exists(Path.Combine(set, StateFile)));

    /// <summary>Tous les jeux, le dernier trophée obtenu d'abord.</summary>
    public static List<TrophySet> All(IEnumerable<Emulator> emulators)
    {
        var sets = new List<TrophySet>();
        foreach (var (home, _) in Homes(emulators))
            foreach (string folder in Folders(home))
                if (Read(folder) is { } set) sets.Add(set);
        return sets.OrderByDescending(s => s.Last).ThenBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static TrophySet? Read(string folder)
    {
        try
        {
            string text = Encoding.UTF8.GetString(ReadShared(Path.Combine(folder, "TROPCONF.SFM")));
            int from = text.IndexOf("<trophyconf", StringComparison.Ordinal);   // précédé de la signature de la console
            if (from < 0) return null;
            var root = XElement.Parse(text[from..].TrimEnd('\0'));
            var earned = Earned(ReadShared(Path.Combine(folder, StateFile)));
            var trophies = root.Elements("trophy").Select(t =>
            {
                int id = int.Parse((string)t.Attribute("id")!, CultureInfo.InvariantCulture);
                return new Trophy(id, ((string?)t.Attribute("ttype") ?? "B")[0], ((string?)t.Element("name") ?? "").Trim(), ((string?)t.Element("detail") ?? "").Trim(),
                    (string?)t.Attribute("hidden") == "yes", earned.TryGetValue(id, out var when) ? when : null, Path.Combine(folder, $"TROP{id:000}.PNG"));
            }).ToList();
            string title = string.Join(" ", ((string?)root.Element("title-name") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return trophies.Count == 0 ? null : new(Path.GetFileName(folder), title.Length > 0 ? title : Path.GetFileName(folder), Path.Combine(folder, "ICON0.PNG"), trophies);
        }
        catch (Exception ex) { Log.Error("Trophées illisibles : " + folder, ex); return null; }
    }

    /// <summary>
    /// Trophées débloqués et leur date. Fichier de la console, grand-boutiste : en-tête (nombre de tables à 8), une table tous les
    /// 32 octets à partir de 48, puis des entrées précédées de 16 octets. Dans la table 6 : numéro, état, et dates en microsecondes depuis l'an 1 (UTC).
    /// </summary>
    internal static Dictionary<int, DateTime> Earned(byte[] file)
    {
        if (file.Length < 48 || Big(file, 0) != 0x818F54AD) throw new InvalidDataException("format inattendu");
        var earned = new Dictionary<int, DateTime>();
        for (uint table = 0; table < Math.Min(Big(file, 8), 16); table++)
        {
            int at = 48 + 32 * (int)table;
            if (Big(file, at) != 6) continue;
            long size = Big(file, at + 4) + 16L, count = Big(file, at + 12), data = BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(at + 16));
            if (size < 48 || count > 1000 || data < 0 || data + count * size > file.Length) throw new InvalidDataException("table hors du fichier");
            for (int i = 0; i < count; i++)
            {
                int entry = (int)(data + i * size) + 16;
                if ((Big(file, entry + 4) & 1) == 0) continue;
                long ticks = BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(entry + 16));
                bool dated = ticks > 0 && ticks < DateTime.MaxValue.Ticks / 10 - TimeSpan.TicksPerDay;
                earned[(int)Big(file, entry)] = dated ? new DateTime(ticks * 10, DateTimeKind.Utc).ToLocalTime() : DateTime.MinValue;
            }
        }
        return earned;
    }

    private static uint Big(byte[] from, int at) => BinaryPrimitives.ReadUInt32BigEndian(from.AsSpan(at));

    /// <summary>Lecture qui ne gêne pas RPCS3 : il peut remplacer le fichier au même moment.</summary>
    internal static byte[] ReadShared(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length > 4 << 20) throw new InvalidDataException("fichier trop gros");
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Listes de trophées d'un jeu (« NPWR00950_00 »), lues sur son disque ou dans son dossier ; vide si on ne les trouve pas.</summary>
    public static List<string> IdsOf(string rom)
    {
        try
        {
            if (File.Exists(rom) && Path.GetExtension(rom).Equals(".iso", StringComparison.OrdinalIgnoreCase)) return DiscIds.IsoFolders(rom, "PS3_GAME", "TROPDIR");
            // Jeu en dossier : TROPDIR est à côté de USRDIR, au-dessus de l'exécutable.
            for (string? at = Directory.Exists(rom) ? rom : Path.GetDirectoryName(rom); at != null; at = Path.GetDirectoryName(at))
                foreach (string folder in new[] { Path.Combine(at, "TROPDIR"), Path.Combine(at, "PS3_GAME", "TROPDIR") })
                    if (Directory.Exists(folder)) return Directory.GetDirectories(folder).Select(d => Path.GetFileName(d)!).ToList();
        }
        catch (Exception ex) { Log.Error("Trophées du jeu " + rom, ex); }
        return [];
    }
}
