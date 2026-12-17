using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Version gardée des sauvegardes d'un jeu (une archive ZIP lisible sans AstraHub).</summary>
public record SaveVersion(string File, DateTime Created, string Reason, int Files, long Bytes, string Fingerprint, List<SaveBackup.Root> Roots)
{
    public string ReasonText => Reason switch { "auto" => "après une partie", "manuel" => "à la main", "securite" => "avant une restauration", _ => Reason };
}

public enum SaveOutcome { Saved, Unchanged, None, Failed }
public record SaveResult(SaveOutcome Outcome, string Message, SaveVersion? Version = null);

/// <summary>
/// Copie les sauvegardes d'un jeu dans une archive datée, et les remet en place. Une archive n'est ajoutée que si
/// quelque chose a changé. Avant toute restauration, l'état actuel est lui-même mis à l'abri : rien n'est jamais perdu.
/// </summary>
public static class SaveBackup
{
    /// <summary>Emplacement d'origine ; le dossier personnel est noté « &lt;profil&gt; » pour suivre un changement de compte Windows.</summary>
    public class Root { public string Path { get; set; } = ""; public bool IsDir { get; set; } }
    public class Meta
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public DateTime Created { get; set; }
        public string Reason { get; set; } = "";
        public string Fingerprint { get; set; } = "";
        public int Files { get; set; }
        public long Bytes { get; set; }
        public List<Root> Roots { get; set; } = new();
    }

    private const string MetaName = "_astrahub.json";
    private static readonly object Gate = new();
    private static int _pendingBackups;
    internal static bool Busy
    {
        get
        {
            if (Volatile.Read(ref _pendingBackups) != 0 || !Monitor.TryEnter(Gate)) return true;
            Monitor.Exit(Gate);
            return false;
        }
    }
    public static event Action<string>? Changed;

    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Encode(string path) => ProcessUtil.IsUnder(path, Profile) ? "<profil>" + path[Profile.Length..] : path;
    private static string Decode(string path) => path.StartsWith("<profil>") ? Profile + path["<profil>".Length..] : path;

    /// <summary>Dossier des archives : celui choisi, sinon Documents\AstraHub\Sauvegardes.</summary>
    public static string Folder => App.Settings.Saves.Folder.Length > 0 ? App.Settings.Saves.Folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AstraHub", "Sauvegardes");

    public static string FolderOf(string key, string name)
    {
        string clean = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c).ToArray()).Trim().TrimEnd('.');
        if (clean.Length > 60) clean = clean[..60].Trim();
        string hash = Fmt.ShortHash(key)[..6];
        // Titre du jeu corrigé depuis (titre officiel trouvé) : on garde son dossier.
        try { if (Directory.Exists(Folder) && Directory.GetDirectories(Folder, $"*({hash})").FirstOrDefault() is string existing) return existing; } catch { }
        return Path.Combine(Folder, $"{clean} ({hash})");
    }

    // ───────────── Fichiers ─────────────
    private static readonly HashSet<string> SkippedDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "GPUCache", "Code Cache", "ShaderCache", "Shaders", "Crashes", "CrashReports", "CrashReportClient", "Logs", "log", "Analytics", "Unity", "webcache", "Backtrace", "D3DSCache", "screenshots",
        // rapports de plantage (Sentry, Crashpad)
        ".sentry-native", "Sentry", "Crashpad", "CrashDumps",
    };
    /// <summary>
    /// Jamais une progression : journaux, vidages mémoire, et sons ou vidéos que le jeu range dans ses données (Wwise, FMOD,
    /// Bink, CRI…). ROB RUN y garde 165 Mo de sons : chaque sauvegarde automatique en copiait la totalité.
    /// </summary>
    private static readonly HashSet<string> SkippedExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".log", ".dmp", ".mdmp", ".tmp", ".lock",
        ".wem", ".bnk", ".bank", ".fsb", ".bik", ".bk2", ".usm", ".awb", ".acb", ".mp4", ".webm",
    };

    public record Entry(string File, int Root, string Relative, long Length, DateTime Written);

    public static List<Entry> FilesOf(IReadOnlyList<SaveSource> sources, bool strict = false)
    {
        var list = new List<Entry>();
        for (int i = 0; i < sources.Count; i++)
        {
            var s = sources[i];
            if (!s.IsDir) { var f = new FileInfo(s.Path); if (f.Exists) list.Add(new(f.FullName, i, f.Name, f.Length, f.LastWriteTimeUtc)); continue; }
            Walk(new DirectoryInfo(s.Path), s.Path, i, list, 0, strict);
        }
        return list;
    }

    private static void Walk(DirectoryInfo dir, string root, int index, List<Entry> list, int depth, bool strict)
    {
        if (depth > 12 || list.Count > 60000)
        {
            if (strict) throw new IOException("Analyse incomplète. Choisissez un dossier de sauvegarde plus précis.");
            return;
        }
        FileSystemInfo[] entries;
        try { entries = dir.GetFileSystemInfos(); } catch (UnauthorizedAccessException) when (!strict) { return; } catch (DirectoryNotFoundException) when (!strict) { return; }
        foreach (var e in entries)
        {
            if ((e.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            if (e is DirectoryInfo d) { if (!SkippedDirs.Contains(d.Name)) Walk(d, root, index, list, depth + 1, strict); }
            else if (e is FileInfo f && !SkippedExt.Contains(f.Extension) && f.Name is not "Player.log" and not "Player-prev.log" and not "steam_autocloud.vdf")
                list.Add(new(f.FullName, index, Path.GetRelativePath(root, f.FullName), f.Length, f.LastWriteTimeUtc));
        }
    }

    private static string EntryName(Entry f) => $"{f.Root}/{f.Relative.Replace('\\', '/')}";

    private static string Digest(Entry f)
    {
        using var source = OpenShared(f.File);
        return Convert.ToHexString(SHA256.HashData(source));
    }

    // ───────────── Versions ─────────────
    private static readonly Dictionary<string, (DateTime Written, SaveVersion Version)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static List<SaveVersion> Versions(SaveTarget t)
    {
        string dir = FolderOf(t.Key, t.Name);
        if (!Directory.Exists(dir)) return new();
        var list = new List<SaveVersion>();
        foreach (string file in Directory.GetFiles(dir, "*.zip"))
            if (Read(file) is { } v) list.Add(v);
        return list.OrderByDescending(v => v.Created).ToList();
    }

    private static SaveVersion? Read(string file)
    {
        try
        {
            var written = File.GetLastWriteTimeUtc(file);
            lock (Cache) if (Cache.TryGetValue(file, out var c) && c.Written == written) return c.Version;
            using var zip = ZipFile.OpenRead(file);
            if (zip.GetEntry(MetaName) is not { } entry) return null;
            using var stream = entry.Open();
            var m = JsonSerializer.Deserialize<Meta>(stream);
            if (m == null) return null;
            var version = new SaveVersion(file, m.Created, m.Reason, m.Files, m.Bytes, m.Fingerprint, m.Roots);
            lock (Cache) Cache[file] = (written, version);
            return version;
        }
        catch (Exception e) { Log.Error("Archive " + Path.GetFileName(file), e); return null; }
    }

    /// <summary>
    /// Jeux qui ont au moins une archive : clé, nom et date de la plus récente. Seules les métadonnées des archives sont lues ;
    /// sert à « À finir » pour les jeux désinstallés dont les sauvegardes sont à l'abri.
    /// </summary>
    public static List<(string Key, string Name, DateTime Last)> Archived()
    {
        var list = new List<(string, string, DateTime)>();
        try
        {
            if (!Directory.Exists(Folder)) return list;
            foreach (string dir in Directory.GetDirectories(Folder))
            {
                var newest = new DirectoryInfo(dir).GetFiles("*.zip").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (newest == null) continue;
                try
                {
                    using var zip = ZipFile.OpenRead(newest.FullName);
                    if (zip.GetEntry(MetaName) is not { } entry) continue;
                    using var stream = entry.Open();
                    if (JsonSerializer.Deserialize<Meta>(stream) is { Key.Length: > 0 } m) list.Add((m.Key, m.Name, m.Created));
                }
                catch { /* archive illisible : ignorée */ }
            }
        }
        catch (Exception e) { Log.Error("Archives des sauvegardes", e); }
        return list;
    }

    public static (int Games, long Bytes) Totals()
    {
        try
        {
            var dir = new DirectoryInfo(Folder);
            if (!dir.Exists) return (0, 0);
            var zips = dir.GetFiles("*.zip", SearchOption.AllDirectories);
            return (zips.Select(z => z.DirectoryName).Distinct().Count(), zips.Sum(z => z.Length));
        }
        catch { return (0, 0); }
    }

    // ───────────── Sauvegarder ─────────────
    public static SaveResult Backup(SaveTarget t, string reason)
    {
        lock (Gate)
        {
            try
            {
                var sources = SaveFinder.Find(t);
                return Write(t, sources, reason);
            }
            catch (Exception e)
            {
                Log.Error("Sauvegarde de " + t.Name, e);
                return new(SaveOutcome.Failed, $"{t.Name} : {e.Message}");
            }
        }
    }

    private static SaveResult Write(SaveTarget t, List<SaveSource> sources, string reason)
    {
        var files = FilesOf(sources, strict: true);
        if (files.Count == 0) return new(SaveOutcome.None, $"Aucune sauvegarde trouvée pour {t.Name}.");
        long bytes = files.Sum(f => f.Length);
        long limit = App.Settings.Saves.MaxMb * 1048576L;
        if (bytes > limit) return new(SaveOutcome.Failed, $"{t.Name} : {Fmt.Bytes(bytes)} de sauvegardes, au-delà de la limite de {Fmt.Bytes(limit)}.");
        var hashes = files.ToDictionary(EntryName, Digest, StringComparer.OrdinalIgnoreCase);
        string print = Recovery.Fingerprint(files.Select(f => (Encode(f.File), hashes[EntryName(f)])));
        var versions = Versions(t);
        if (reason != "securite" && versions.FirstOrDefault() is { } last && last.Fingerprint == print) return new(SaveOutcome.Unchanged, $"{t.Name} : déjà à l'abri, rien n'a changé.", last);
        var roots = sources.Select(s => new Root { Path = Encode(s.Path), IsDir = s.IsDir }).ToList();
        // Seuls les réglages du jeu ont changé depuis la dernière sauvegarde automatique (Cyberpunk réécrit user.gls à
        // chaque lancement) : la nouvelle version la remplace, au lieu de pousser dehors une version plus ancienne qui,
        // elle, garde une autre progression.
        SaveVersion? replaced = reason == "auto" && versions.FirstOrDefault() is { Reason: "auto" } previous && OnlySettingsChanged(previous, roots, hashes) ? previous : null;

        string dir = FolderOf(t.Key, t.Name);
        Directory.CreateDirectory(dir);
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!) is { IsReady: true } drive && drive.AvailableFreeSpace < bytes + 200 * 1048576L)
            return new(SaveOutcome.Failed, $"Pas assez de place sur {drive.Name} pour sauvegarder {t.Name}.");
        var now = DateTime.Now;
        string file = Path.Combine(dir, $"{now:yyyy-MM-dd_HH-mm-ss-fffffff}_{reason}_{Guid.NewGuid():N}.zip"), tmp = file + ".tmp";
        var meta = new Meta
        {
            Key = t.Key, Name = t.Name, Created = now, Reason = reason, Fingerprint = print, Files = files.Count, Bytes = bytes,
            Roots = roots,
        };
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                foreach (var f in files)
                {
                    var entry = zip.CreateEntry(EntryName(f), CompressionLevel.Optimal);
                    // Le format ZIP n'accepte que 1980-2107 : une date hors de cet intervalle ferait échouer toute la sauvegarde.
                    var written = f.Written.ToLocalTime();
                    entry.LastWriteTime = new DateTimeOffset(written.Year < 1980 ? new DateTime(1980, 1, 1, 12, 0, 0) : written.Year > 2107 ? new DateTime(2107, 1, 1) : written);
                    using var source = OpenShared(f.File);
                    using var target = entry.Open();
                    using var sha = SHA256.Create();
                    using var checkedStream = new CryptoStream(target, sha, CryptoStreamMode.Write, leaveOpen: true);
                    source.CopyTo(checkedStream);
                    checkedStream.FlushFinalBlock();
                    if (Convert.ToHexString(sha.Hash!) != hashes[EntryName(f)])
                        throw new IOException("Les fichiers ont changé pendant la copie. Réessayez après la fermeture du jeu.");
                }
                using var m = zip.CreateEntry(MetaName).Open();
                JsonSerializer.Serialize(m, meta, new JsonSerializerOptions { WriteIndented = true });
            }
            File.Move(tmp, file);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        var verified = Read(file) ?? throw new InvalidDataException("Archive créée mais illisible. Versions précédentes conservées.");
        if (replaced != null) try { File.Delete(replaced.File); } catch (Exception e) { Log.Error("Ancienne sauvegarde", e); }
        Prune(t);
        Log.Info($"Sauvegarde de {t.Name} : {files.Count} fichier(s), {Fmt.Bytes(bytes)} ({reason})" + (replaced != null ? ", à la place de la précédente : seuls les réglages du jeu avaient changé." : "."));
        Changed?.Invoke(t.Key);
        return new(SaveOutcome.Saved, $"{t.Name} : {files.Count} fichier{(files.Count > 1 ? "s" : "")} mis à l'abri.", verified);
    }

    /// <summary>
    /// Vrai si, depuis <paramref name="previous"/>, seuls des fichiers de réglages ont changé (mêmes emplacements, aucun
    /// fichier de progression ajouté, retiré ou modifié). Une archive illisible ou d'autres emplacements : faux.
    /// </summary>
    private static bool OnlySettingsChanged(SaveVersion previous, List<Root> roots, Dictionary<string, string> hashes)
    {
        if (previous.Roots.Count != roots.Count || previous.Roots.Zip(roots).Any(p =>
            p.First.IsDir != p.Second.IsDir || !p.First.Path.Equals(p.Second.Path, StringComparison.OrdinalIgnoreCase))) return false;
        var remaining = new Dictionary<string, string>(hashes, StringComparer.OrdinalIgnoreCase);
        try
        {
            using var zip = ZipFile.OpenRead(previous.File);
            bool changed = false;
            foreach (var e in zip.Entries)
            {
                if (e.FullName == MetaName) continue;
                if (remaining.Remove(e.FullName, out string? digest))
                {
                    using var source = e.Open();
                    if (Convert.ToHexString(SHA256.HashData(source)) == digest) continue;
                }
                if (!IsSettingsFile(e.FullName)) return false;
                changed = true;
            }
            return (changed || remaining.Count > 0) && remaining.Keys.All(IsSettingsFile);
        }
        catch { return false; }
    }

    /// <summary>
    /// Fichier de réglages d'un jeu (options, graphismes), pas de progression : user.gls, GameUserSettings.ini,
    /// settings_*.dat, tout fichier .ini/.cfg d'un dossier Config… Un .ini ordinaire n'en est pas un : beaucoup de jeux
    /// (GameMaker notamment) y rangent leur progression (save.ini), qui ne doit jamais remplacer la version précédente.
    /// </summary>
    public static bool IsSettingsFile(string path)
    {
        string name = Path.GetFileName(path), ext = Path.GetExtension(name).ToLowerInvariant(), stem = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
        bool configFolder = path.Replace('\\', '/').Split('/').SkipLast(1)
            .Any(d => d.Equals("config", StringComparison.OrdinalIgnoreCase) || d.Equals("configs", StringComparison.OrdinalIgnoreCase) || d.Equals("settings", StringComparison.OrdinalIgnoreCase));
        return ext is ".gls" or ".settings"
            || ext is ".ini" or ".cfg" or ".conf" && configFolder
            || stem.Contains("setting") || stem.Contains("config") || stem.StartsWith("options") || stem.StartsWith("graphics");
    }

    /// <summary>Le jeu vient de se fermer et peut encore écrire : quelques essais avant d'abandonner.</summary>
    private static FileStream OpenShared(string file)
    {
        for (int i = 0; ; i++)
        {
            try { return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (IOException) when (i < 5 && File.Exists(file)) { Thread.Sleep(500); }
        }
    }

    private static void Prune(SaveTarget t)
    {
        var versions = Versions(t);
        var extra = versions.Where(v => v.Reason != "securite").Skip(Math.Max(1, App.Settings.Saves.Keep))
            .Concat(versions.Where(v => v.Reason == "securite").Skip(3));
        foreach (var v in extra) try { File.Delete(v.File); } catch (Exception e) { Log.Error("Ancienne sauvegarde", e); }
    }

    // ───────────── Restaurer ─────────────
    /// <summary>Le jeu (ou un de ses émulateurs) tourne : restaurer maintenant serait aussitôt écrasé.</summary>
    public static string? RunningName(SaveTarget t)
    {
        var exes = t.Emu?.Copies.Select(c => c.Emulator.ExePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string dir = t.Game != null && ProcessUtil.IsSafeGameDir(t.Game.InstallDir) ? t.Game.InstallDir : "";
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                if (p.Id <= 4 || ProcessUtil.GetPath(p.Id) is not string path) continue;
                if (exes?.Contains(path) == true || dir.Length > 0 && ProcessUtil.IsUnder(path, dir) || t.Game != null && path.Equals(t.Game.ExePath, StringComparison.OrdinalIgnoreCase)) return p.ProcessName;
            }
        return null;
    }

    public static SaveResult Restore(SaveTarget t, SaveVersion v)
    {
        lock (Gate)
        {
            string work = Path.Combine(Path.GetTempPath(), "AstraHub-restauration-" + Guid.NewGuid().ToString("N")[..8]);
            bool secured = false;
            try
            {
                if (RunningName(t) is string running) return new(SaveOutcome.Failed, $"Fermez d'abord {t.Name} ({running} est en cours).");
                var roots = v.Roots.Select(r => new SaveSource(Decode(r.Path).TrimEnd('\\'), r.IsDir, "")).ToList();
                foreach (var r in roots)
                    if (!Path.IsPathFullyQualified(r.Path) || r.IsDir && SaveFinder.TooBroad(r.Path, t)) return new(SaveOutcome.Failed, "Emplacement refusé : " + r.Path);

                // 1) Extraction complète à part : une archive abîmée ne touche à rien.
                var files = new List<(string Temp, string Target, DateTime Written)>();
                Directory.CreateDirectory(work);
                using (var zip = ZipFile.OpenRead(v.File))
                    foreach (var entry in zip.Entries)
                    {
                        if (entry.FullName == MetaName || entry.FullName.EndsWith('/')) continue;
                        int slash = entry.FullName.IndexOf('/');
                        if (slash <= 0 || !int.TryParse(entry.FullName[..slash], out int index) || index < 0 || index >= roots.Count) throw new InvalidDataException("archive inattendue");
                        string relative = entry.FullName[(slash + 1)..].Replace('/', '\\');
                        string target = roots[index].IsDir ? Path.GetFullPath(Path.Combine(roots[index].Path, relative)) : roots[index].Path;
                        if (roots[index].IsDir && !ProcessUtil.IsUnder(target, roots[index].Path)) throw new InvalidDataException("chemin hors du dossier de sauvegarde");
                        string temp = Path.Combine(work, files.Count.ToString());
                        entry.ExtractToFile(temp);
                        files.Add((temp, target, entry.LastWriteTime.LocalDateTime));
                    }
                if (files.Count != v.Files) throw new InvalidDataException($"{files.Count} fichier(s) au lieu de {v.Files}");

                if (v.Fingerprint.StartsWith("v2:", StringComparison.Ordinal) &&
                    Recovery.Fingerprint(files.Select(f => { using var data = File.OpenRead(f.Temp); return (Encode(f.Target), Convert.ToHexString(SHA256.HashData(data))); })) != v.Fingerprint)
                    throw new InvalidDataException("Le contenu de la sauvegarde ne correspond pas à son empreinte.");

                // 2) État actuel mis à l'abri (les mêmes emplacements) ; sans cela, on ne touche à rien.
                var current = roots.Where(r => r.IsDir ? Directory.Exists(r.Path) : File.Exists(r.Path)).ToList();
                var before = FilesOf(current, strict: true);
                var safety = before.Count == 0 ? new SaveResult(SaveOutcome.None, "") : Write(t, current, "securite");
                if (before.Count > 0 && (safety.Outcome != SaveOutcome.Saved || safety.Version == null)) return new(SaveOutcome.Failed, "Restauration annulée, l'état actuel n'a pas pu être mis à l'abri. " + safety.Message);

                secured = safety.Version != null;
                // 3) Remise en place, puis retrait des fichiers apparus depuis (ils sont dans l'archive de sécurité).
                foreach (var (temp, target, written) in files)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);
                    File.Copy(temp, target, true);
                    File.SetLastWriteTime(target, written);
                }
                var kept = files.Select(f => f.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var f in before.Where(f => !kept.Contains(f.File)))
                {
                    File.SetAttributes(f.File, FileAttributes.Normal);
                    File.Delete(f.File);
                }
                Log.Info($"Restauration de {t.Name} : version du {v.Created:dd/MM/yyyy HH:mm}, {files.Count} fichier(s).");
                Changed?.Invoke(t.Key);
                return new(SaveOutcome.Saved, $"{t.Name} : sauvegarde du {v.Created:dd/MM à HH:mm} remise en place. L'état précédent est gardé.", v);
            }
            catch (Exception e)
            {
                Log.Error("Restauration de " + t.Name, e);
                return new(SaveOutcome.Failed, $"Restauration de {t.Name} interrompue : {e.Message}" + (secured ? " L'état précédent est dans la version « avant une restauration »." : ""));
            }
            finally { try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { } }
        }
    }

    // ───────────── Automatique ─────────────
    /// <summary>Fin de partie : sauvegarde en arrière-plan, quelques secondes après la fermeture du jeu.</summary>
    public static async Task AfterPlayAsync(string key, string name)
    {
        if (!App.Settings.Saves.Auto || App.Settings.Saves.Excluded.Contains(key)) return;
        Interlocked.Increment(ref _pendingBackups);
        try
        {
            await Task.Delay(4000);
            if (TargetOf(key) is not { } target) return;
            if (target.Game != null) await SaveFinder.PrepareAsync(App.Library.Snapshot().ToList(), App.Settings.Saves.UseList);
            var result = await Task.Run(() => Backup(target, "auto"));
            if (result.Outcome == SaveOutcome.Saved) App.Toast("Sauvegarde de " + result.Message);
            else if (result.Outcome == SaveOutcome.Failed) App.Toast("Sauvegarde impossible. " + result.Message, true);
        }
        catch (Exception e) { Log.Error("Sauvegarde automatique de " + name, e); }
        finally { Interlocked.Decrement(ref _pendingBackups); }
    }

    public static SaveTarget? TargetOf(string key)
    {
        if (key.StartsWith("pc:")) return App.Library.Snapshot().FirstOrDefault(g => g.Id == key[3..]) is { } g ? SaveTarget.Of(g) : null;
        if (key.StartsWith("emu:")) return EmuLibrary.Last.FirstOrDefault(g => g.Key == key[4..]) is { } e ? SaveTarget.Of(e) : null;
        return null;
    }

    public static string Ago(DateTime when)
    {
        var span = DateTime.Now - when;
        if (span.TotalMinutes < 2) return "à l'instant";
        if (span.TotalHours < 1) return $"il y a {(int)span.TotalMinutes} min";
        if (when.Date == DateTime.Today) return $"aujourd'hui à {when:HH:mm}";
        if (when.Date == DateTime.Today.AddDays(-1)) return $"hier à {when:HH:mm}";
        return "le " + when.ToString("d MMMM");
    }
}
