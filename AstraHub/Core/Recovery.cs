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
            CopyDurable(backup, dest);
        }
        else if (File.Exists(dest))
        {
            File.SetAttributes(dest, FileAttributes.Normal);
            File.Delete(dest);
        }
    }

    // Remplaçable par les tests pour arrêter le processus au milieu d’un fichier.
    internal static Action<string, string> Copy = (source, dest) => File.Copy(source, dest, true);

    /// <summary>Copie écrite jusqu’au disque : une sauvegarde ne doit pas disparaître avec une coupure de courant.</summary>
    public static void CopyDurable(string source, string dest)
    {
        Copy(source, dest);
        var attributes = File.GetAttributes(dest);
        bool readOnly = attributes.HasFlag(FileAttributes.ReadOnly);
        if (readOnly) File.SetAttributes(dest, attributes & ~FileAttributes.ReadOnly);
        using (var stream = new FileStream(dest, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) stream.Flush(true);
        if (readOnly) File.SetAttributes(dest, attributes);
    }

    /// <summary>
    /// Vrai si <paramref name="file"/> est une copie identique ou interrompue de <paramref name="source"/> : chaque bloc est
    /// celui de la source ou n’a jamais été écrit (zéros). Un fichier réellement modifié contient autre chose.
    /// </summary>
    public static bool IsCopyOf(Stream file, string source)
    {
        using var original = File.OpenRead(source);
        if (file.Length > original.Length) return false;
        file.Position = 0;
        byte[] a = new byte[1 << 16], b = new byte[1 << 16];
        while (true)
        {
            int read = file.ReadAtLeast(a, a.Length, false);
            if (read == 0) return true;
            if (original.ReadAtLeast(b.AsSpan(0, read), read, false) != read) return false;
            if (a.AsSpan(0, read).SequenceEqual(b.AsSpan(0, read))) continue;
            for (int i = 0; i < read; i += 512)
            {
                var block = a.AsSpan(i, Math.Min(512, read - i));
                if (!block.SequenceEqual(b.AsSpan(i, block.Length)) && block.ContainsAnyExcept((byte)0)) return false;
            }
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
