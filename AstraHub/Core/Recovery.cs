using System.Security.Cryptography;
using System.Text;

namespace AstraHub.Core;

public enum BoostStatus { Off, Active, Restoring, Incomplete }

internal static class Recovery
{
    // Ne jamais réécrire en place le dernier journal exploitable.
    public static void Commit(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            if (!File.ReadAllBytes(tmp).AsSpan().SequenceEqual(bytes))
                throw new IOException("Journal de restauration illisible.");
            File.Move(tmp, path, true);
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }

    public static bool SetPower(int target, Func<int?> read, Func<int, bool> write)
    {
        int? current = read();
        if (!current.HasValue) return false;
        return current == target || (write(target) && read() == target);
    }

    public static void RestoreFile(string dest, string backup, bool hadOriginal)
    {
        if (hadOriginal)
        {
            if (!File.Exists(backup)) throw new IOException("Original introuvable. Fichier du jeu conservé.");
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (File.Exists(dest)) File.SetAttributes(dest, FileAttributes.Normal);
            File.Copy(backup, dest, true);
        }
        else if (File.Exists(dest))
        {
            File.SetAttributes(dest, FileAttributes.Normal);
            File.Delete(dest);
        }
    }

    public static string Fingerprint(IEnumerable<(string Path, string Hash)> entries)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var e in entries.OrderBy(x => x.Path, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(e.Path));
            hash.AppendData(new byte[] { 0 });
            hash.AppendData(Convert.FromHexString(e.Hash));
        }
        return "v2:" + Convert.ToHexString(hash.GetHashAndReset());
    }
}
