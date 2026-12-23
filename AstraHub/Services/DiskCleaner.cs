using System.Diagnostics;
using System.Runtime.InteropServices;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace AstraHub.Services;

/// <summary>
/// Dossier dont le contenu peut être supprimé. <paramref name="Pattern"/> : seulement ces fichiers (au premier niveau) ;
/// <paramref name="MinAge"/> : seulement les fichiers plus vieux ; <paramref name="Process"/> : pas pendant que ce
/// programme tourne ; <paramref name="RemoveRoot"/> : le dossier lui-même est retiré s'il finit vide ;
/// <paramref name="Whole"/> : un sous-dossier dont un seul fichier a servi récemment est laissé entier.
/// </summary>
public record CleanTarget(string Root, string Pattern = "*", TimeSpan MinAge = default, string Process = "", bool RemoveRoot = false, bool Whole = false);

/// <summary>Famille de fichiers nettoyables. Deep : proposée seulement en nettoyage profond.</summary>
public record CleanCategory(string Id, string Name, string Description, bool Deep, bool Default, string Note = "")
{
    public Func<IEnumerable<CleanTarget>> Targets { get; init; } = () => Array.Empty<CleanTarget>();
    /// <summary>Nettoyage particulier (Corbeille, Windows Update, DISM) au lieu de la suppression des fichiers.</summary>
    public Func<Func<CleanResult>, CleanResult>? Around { get; init; }
    public Func<(long Size, int Count)>? Measure { get; init; }
    public bool UnknownSize { get; init; }
}

public record CleanResult(long Freed, int Files, int Skipped, string Message = "");

/// <summary>Fichier de l'utilisateur non utilisé depuis longtemps.</summary>
public record OldFile(string Path, long Size, DateTime LastUse)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>
/// Nettoyage du stockage (onglet Dyson). Deux familles, traitées très différemment :
///  • caches et fichiers temporaires, recréés par Windows et les applications : supprimés ;
///  • fichiers de l'utilisateur non ouverts depuis longtemps : listés, et déplacés dans la Corbeille sur choix explicite.
/// Les liens et jonctions ne sont jamais suivis ; les fichiers ouverts sont laissés. Jamais touchés : Windows lui-même,
/// Prefetch, dossiers d'installation et de désinstallation, cookies, historiques, mots de passe, jeux, ROM, sauvegardes.
/// </summary>
public static class DiskCleaner
{
    private static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f).TrimEnd('\\');
    private static string Local => Folder(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => Folder(Environment.SpecialFolder.ApplicationData);
    private static string Common => Folder(Environment.SpecialFolder.CommonApplicationData);
    private static string Windows => Folder(Environment.SpecialFolder.Windows);
    private static string Profile => Folder(Environment.SpecialFolder.UserProfile);
    private static string SystemDrive => Path.GetPathRoot(Windows) ?? @"C:\";

    private static IEnumerable<string> Sub(string dir, string pattern = "*")
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir, pattern) : Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    // ───────────── Catégories ─────────────
    private static IEnumerable<CleanTarget> Browsers()
    {
        var chromium = new (string Dir, string Process)[]
        {
            (Path.Combine(Local, @"Google\Chrome\User Data"), "chrome"), (Path.Combine(Local, @"Microsoft\Edge\User Data"), "msedge"),
            (Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data"), "brave"), (Path.Combine(Local, @"Vivaldi\User Data"), "vivaldi"),
        };
        foreach (var (dir, process) in chromium)
        {
            foreach (string profile in Sub(dir).Where(p => Path.GetFileName(p) is string n && (n == "Default" || n == "Guest Profile" || n.StartsWith("Profile ", StringComparison.Ordinal))))
                foreach (string c in new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache" })
                    yield return new(Path.Combine(profile, c), Process: process);
            foreach (string c in new[] { "ShaderCache", "GrShaderCache", "GraphiteDawnCache" }) yield return new(Path.Combine(dir, c), Process: process);
        }
        foreach (string root in new[] { Local, Roaming })
            foreach (string opera in Sub(Path.Combine(root, "Opera Software"), "Opera*Stable"))
                foreach (string c in new[] { "Cache", "Code Cache", "GPUCache" }) yield return new(Path.Combine(opera, c), Process: "opera");
        foreach (string profile in Sub(Path.Combine(Local, @"Mozilla\Firefox\Profiles")))
            foreach (string c in new[] { "cache2", "startupCache" }) yield return new(Path.Combine(profile, c), Process: "firefox");
    }

    private static IEnumerable<CleanTarget> Apps()
    {
        var electron = new (string Dir, string Process)[] { ("discord", "Discord"), ("discordptb", "DiscordPTB"), ("discordcanary", "DiscordCanary"), ("Slack", "slack"), ("Code", "Code") };
        foreach (var (dir, process) in electron)
            foreach (string c in new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache" })
                yield return new(Path.Combine(Roaming, dir, c), Process: process);
        yield return new(Path.Combine(Local, @"Steam\htmlcache"), Process: "steam");
        foreach (string web in Sub(Path.Combine(Local, @"EpicGamesLauncher\Saved"), "webcache*")) yield return new(web, Process: "EpicGamesLauncher");
    }

    private static IEnumerable<CleanTarget> Shaders()
    {
        yield return new(Path.Combine(Local, "D3DSCache"));
        foreach (string c in new[] { "DxCache", "DxcCache", "Dx9Cache", "VkCache", "OglCache", "GLCache" }) yield return new(Path.Combine(Local, "AMD", c));
        foreach (string c in new[] { "DXCache", "GLCache" }) yield return new(Path.Combine(Local, "NVIDIA", c));
        yield return new(Path.Combine(Local, @"Intel\ShaderCache"));
    }

    private static IEnumerable<CleanTarget> DriverInstallers()
    {
        var week = TimeSpan.FromDays(7);
        // Seulement les installateurs du pilote graphique : les dossiers Chipset_* servent à la réparation du pilote chipset.
        foreach (string dir in Sub(Path.Combine(SystemDrive, "AMD")).Where(d => Path.GetFileName(d) is string n && !n.Contains("chipset", StringComparison.OrdinalIgnoreCase)
            && new[] { "AMD", "WHQL", "Non-WHQL", "Win" }.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))) yield return new(dir, MinAge: week, RemoveRoot: true);
        foreach (string dir in Sub(Path.Combine(SystemDrive, @"NVIDIA\DisplayDriver"))) yield return new(dir, MinAge: week, RemoveRoot: true);
    }

    /// <summary>Versions précédentes gardées à côté d'AstraHub (dossiers « ancienne-version-… ») : les deux plus récentes restent.</summary>
    private static IEnumerable<CleanTarget> OldAstraHub()
    {
        string here = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
        foreach (string d in Sub(here, "ancienne-version-*").OrderByDescending(Directory.GetCreationTimeUtc).Skip(2)) yield return new(d, RemoveRoot: true);
        // Bibliothèques que les versions jusqu'à la 2.22 extrayaient dans %TEMP%\.net\AstraHub (une copie par version, 8 Mo
        // chacune) : depuis la 2.23 elles sont livrées à côté d'AstraHub.exe. Laissées si ce processus s'en sert encore.
        string extracted = Path.Combine(Local, "Temp", ".net", "AstraHub");
        bool used;
        try { used = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>().Any(m => ProcessUtil.IsUnder(m.FileName, extracted)); }
        catch { used = true; }
        if (!used) foreach (string d in Sub(extracted)) yield return new(d, MinAge: TimeSpan.FromDays(2), RemoveRoot: true);
    }

    public static readonly CleanCategory[] Categories =
    {
        new("temp", "Fichiers temporaires", "Restes laissés par les applications et Windows, vieux de plus de 2 jours.", false, true)
        {
            // Plus les téléchargements d'AstraHub (setups de mise à jour, pilotes), rangés depuis la 2.23 dans son dossier protégé
            // de %ProgramData% au lieu de %TEMP% : même règle qu'avant, ils restent nettoyés au bout de 2 jours.
            Targets = () => new[]
            {
                new CleanTarget(Path.Combine(Local, "Temp"), MinAge: TimeSpan.FromDays(2), Whole: true), new(Path.Combine(Windows, "Temp"), MinAge: TimeSpan.FromDays(2), Whole: true),
                new(Path.Combine(Shield.DataRoot, "maj"), MinAge: TimeSpan.FromDays(2)), new(Path.Combine(Shield.DataRoot, "pilotes"), MinAge: TimeSpan.FromDays(2), Whole: true),
            }
        },
        new("browsers", "Cache des navigateurs", "Chrome, Edge, Brave, Vivaldi, Opera, Firefox. Mots de passe, cookies, historique et favoris ne sont pas touchés.", false, true) { Targets = Browsers },
        new("apps", "Cache des applications", "Discord, Steam (pages web), Epic Games, Slack, VS Code.", false, true) { Targets = Apps },
        new("reports", "Rapports d'erreur et vidages de plantage", "Fichiers créés quand un programme ou Windows plante.", false, true)
        {
            Targets = () => new[]
            {
                new CleanTarget(Path.Combine(Common, @"Microsoft\Windows\WER\ReportArchive")), new(Path.Combine(Common, @"Microsoft\Windows\WER\ReportQueue")),
                new(Path.Combine(Local, @"Microsoft\Windows\WER\ReportArchive")), new(Path.Combine(Local, @"Microsoft\Windows\WER\ReportQueue")),
                new(Path.Combine(Local, "CrashDumps")), new(Path.Combine(Windows, "Minidump")), new(Path.Combine(Windows, "LiveKernelReports"), MinAge: TimeSpan.FromDays(2)),
            }
        },
        new("thumbs", "Miniatures de l'Explorateur", "Recréées à l'ouverture des dossiers. Celles en cours d'utilisation sont laissées.", false, true)
        {
            Targets = () => new[] { new CleanTarget(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db") }
        },
        new("update", "Téléchargements de Windows Update", "Fichiers de mises à jour déjà installées. Ignoré si une mise à jour attend un redémarrage.", false, true)
        {
            Targets = () => new[] { new CleanTarget(Path.Combine(Windows, @"SoftwareDistribution\Download"), MinAge: TimeSpan.FromDays(3)) },
            Around = CleanWindowsUpdate
        },
        new("recycle", "Corbeille", "Vide définitivement la Corbeille de tous les disques.", false, false, "Définitif : vérifiez son contenu avant.")
        {
            Measure = RecycleBin, Around = _ => EmptyRecycleBin()
        },
        new("drivers", "Installateurs de pilotes", "Fichiers décompressés par les installateurs AMD et NVIDIA (dossiers AMD et NVIDIA à la racine), de plus d'une semaine.", true, true) { Targets = DriverInstallers },
        new("astra", "Anciennes versions d'AstraHub", "Copies des versions précédentes (les deux plus récentes sont gardées) et bibliothèques qu'elles décompressaient dans le dossier temporaire.", true, true) { Targets = OldAstraHub },
        new("logs", "Journaux de Windows", "Journaux de maintenance de plus de 30 jours.", true, true)
        {
            Targets = () => new[] { new CleanTarget(Path.Combine(Windows, @"Logs\CBS"), MinAge: TimeSpan.FromDays(30)), new(Path.Combine(Windows, @"Logs\DISM"), MinAge: TimeSpan.FromDays(30)) }
        },
        new("shaders", "Cache des shaders", "Windows, AMD, NVIDIA, Intel.", true, false, "Les jeux les recréent : saccades et chargements plus longs aux premières parties.") { Targets = Shaders },
        new("dev", "Cache des outils de développement", "npm, pip, NuGet : retéléchargé au besoin.", true, false)
        {
            Targets = () => new[] { new CleanTarget(Path.Combine(Local, @"npm-cache\_cacache")), new(Path.Combine(Local, @"pip\Cache")), new(Path.Combine(Local, @"NuGet\v3-cache")) }
        },
        new("winsxs", "Anciens composants de Windows", "Outil officiel de Windows (DISM) : retire les composants remplacés par des mises à jour.", true, false, "Peut durer 10 à 20 minutes ; ne peut pas être interrompu.")
        {
            UnknownSize = true, Around = _ => CleanComponents()
        },
    };

    // ───────────── Parcours sûr ─────────────
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    private const FileAttributes Cloud = (FileAttributes)0x00400000 | (FileAttributes)0x00040000;   // fichier en ligne seulement (OneDrive…)

    /// <summary>
    /// Emplacement acceptable : jamais une racine, Windows, Program Files, le profil, AppData… eux-mêmes, ni un lien.
    /// </summary>
    public static bool SafeRoot(string root)
    {
        try
        {
            string full = Path.GetFullPath(root).TrimEnd('\\');
            if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.Count(c => c == '\\') < 2) return false;
            string[] refused =
            {
                Windows, Path.Combine(Windows, "System32"), Path.Combine(Windows, "SysWOW64"), Path.Combine(Windows, "WinSxS"), Path.Combine(Windows, "Installer"), Path.Combine(Windows, "Prefetch"),
                Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86), Common, Path.Combine(Common, "Package Cache"), Profile, Local, Roaming,
                Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyDocuments), Folder(Environment.SpecialFolder.MyPictures), Path.Combine(Profile, "Downloads"),
            };
            if (refused.Any(r => r.Length > 0 && r.Equals(full, StringComparison.OrdinalIgnoreCase))) return false;
            var info = new DirectoryInfo(full);
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Visite les fichiers d'un dossier. Chaque dossier est tenu ouvert pendant sa visite : il ne peut être ni renommé ni
    /// remplacé par un lien vers un autre endroit entre la vérification et la suppression.
    /// </summary>
    private static void Walk(string dir, CleanTarget t, bool root, Action<FileInfo> file, Action<string>? leaving, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        DateTime created;
        using (var handle = CreateFileW(dir, 1 /*FILE_LIST_DIRECTORY*/, 1 /*FILE_SHARE_READ*/, IntPtr.Zero, 3, 0x02000000 | 0x00200000 /*dossier, sans suivre les liens*/, IntPtr.Zero))
        {
            if (handle.IsInvalid) return;
            var info = new DirectoryInfo(dir);
            if ((info.Attributes & (FileAttributes.ReparsePoint | Cloud)) != 0) return;
            FileSystemInfo[] entries;
            try { entries = info.GetFileSystemInfos(root ? t.Pattern : "*"); } catch { return; }
            created = info.CreationTimeUtc;
            var limit = DateTime.UtcNow - t.MinAge;
            foreach (var e in entries)
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    if ((e.Attributes & (FileAttributes.ReparsePoint | Cloud)) != 0) continue;
                    if (e is FileInfo f)
                    {
                        if (t.MinAge > TimeSpan.Zero && (f.LastWriteTimeUtc > limit || f.CreationTimeUtc > limit)) continue;
                        file(f);
                    }
                    else if (root && t.Whole && (e.Name.Equals(".net", StringComparison.OrdinalIgnoreCase) || InUse(e.FullName, limit, stop))) { }
                    else if (t.Pattern == "*" || !root) Walk(e.FullName, t, false, file, leaving, stop);
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }
        }
        // Un dossier vide tout récent appartient à un programme en cours : laissé.
        if (leaving != null && (!root || t.RemoveRoot) && (t.MinAge == TimeSpan.Zero || created < DateTime.UtcNow - t.MinAge)) leaving(dir);
    }

    /// <summary>Au moins un fichier du dossier a été créé, modifié ou ouvert récemment : un programme s'en sert encore.</summary>
    private static bool InUse(string dir, DateTime limit, CancellationToken stop)
    {
        try
        {
            if (Directory.GetCreationTimeUtc(dir) > limit) return true;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                stop.ThrowIfCancellationRequested();
                if (f.LastWriteTimeUtc > limit || f.CreationTimeUtc > limit || f.LastAccessTimeUtc > limit) return true;
            }
            return false;
        }
        catch (OperationCanceledException) { throw; }
        catch { return true; }
    }

    private static bool Running(string process)
    {
        if (process.Length == 0) return false;
        var found = Process.GetProcessesByName(process);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>
    /// Taille et nombre de fichiers qui seront vraiment supprimés, et à part ce que retiennent des programmes ouverts
    /// (programme → taille). Lecture seule.
    /// </summary>
    public static (long Size, int Count, Dictionary<string, long> Open) Scan(CleanCategory c, CancellationToken stop)
    {
        var open = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (c.Measure != null) { var (s, n) = c.Measure(); return (s, n, open); }
        long size = 0;
        int count = 0;
        foreach (var t in c.Targets())
        {
            if (!SafeRoot(t.Root)) continue;
            bool running = Running(t.Process);
            long held = 0;
            Walk(t.Root, t, true, f => { if (running) held += f.Length; else { size += f.Length; count++; } }, null, stop);
            if (held > 0) open[t.Process] = open.GetValueOrDefault(t.Process) + held;
        }
        return (size, count, open);
    }

    /// <summary>Supprime les fichiers d'une catégorie. Les fichiers ouverts ou protégés sont laissés et comptés à part.</summary>
    public static CleanResult Clean(CleanCategory c, Action<long>? progress, CancellationToken stop)
    {
        CleanResult Files()
        {
            long freed = 0;
            int files = 0, skipped = 0;
            var closed = new List<string>();
            foreach (var t in c.Targets())
            {
                if (!SafeRoot(t.Root)) continue;
                if (Running(t.Process)) { if (!closed.Contains(t.Process, StringComparer.OrdinalIgnoreCase)) closed.Add(t.Process); continue; }
                Walk(t.Root, t, true, f =>
                {
                    long length = f.Length;
                    try
                    {
                        if (f.IsReadOnly) f.IsReadOnly = false;
                        f.Delete();
                        freed += length;
                        files++;
                        progress?.Invoke(length);
                    }
                    catch { skipped++; }
                }, dir => { try { Directory.Delete(dir, false); } catch { } }, stop);   // seulement s'il est vide
            }
            return new(freed, files, skipped, closed.Count > 0 ? "fermez " + string.Join(", ", closed) + " pour nettoyer son cache" : "");
        }
        try { return c.Around != null ? c.Around(Files) : Files(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { Log.Error("Dyson / " + c.Name, e); return new(0, 0, 0, e.Message); }
    }

    // ───────────── Cas particuliers ─────────────
    [StructLayout(LayoutKind.Sequential)] private struct SHQUERYRBINFO { public int cbSize; public long Size, Items; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBinW(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? root, uint flags);

    public static (long Size, int Count) RecycleBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBinW(null, ref info) == 0 ? (info.Size, (int)Math.Min(int.MaxValue, info.Items)) : (0, 0);
    }

    private static CleanResult EmptyRecycleBin()
    {
        var (size, count) = RecycleBin();
        if (count == 0) return new(0, 0, 0);
        SHEmptyRecycleBinW(IntPtr.Zero, null, 7 /*sans confirmation, progression ni son : déjà confirmé dans AstraHub*/);
        var (left, remaining) = RecycleBin();
        return new(Math.Max(0, size - left), Math.Max(0, count - remaining), remaining);
    }

    private static bool UpdatePending()
    {
        foreach (string key in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending" })
        {
            using var k = Registry.LocalMachine.OpenSubKey(key);
            if (k != null) return true;
        }
        return false;
    }

    private static CleanResult CleanWindowsUpdate(Func<CleanResult> files)
    {
        if (!Admin.IsElevated) return new(0, 0, 0, "droits administrateur requis");
        if (UpdatePending()) return new(0, 0, 0, "ignoré : une mise à jour de Windows attend un redémarrage");
        // Services arrêtés le temps du nettoyage ; seuls ceux qui tournaient sont relancés.
        var stopped = new List<string>();
        try
        {
            foreach (string s in new[] { "wuauserv", "BITS" })
                if (ServiceControl.State(s) == Native.SERVICE_RUNNING && ServiceControl.Stop(s)) stopped.Add(s);
            return ServiceControl.State("wuauserv") == Native.SERVICE_RUNNING ? new(0, 0, 0, "ignoré : Windows Update est en cours d'utilisation") : files();
        }
        finally { foreach (string s in stopped) ServiceControl.Start(s); }
    }

    private static CleanResult CleanComponents()
    {
        if (!Admin.IsElevated) return new(0, 0, 0, "droits administrateur requis");
        if (UpdatePending()) return new(0, 0, 0, "ignoré : une mise à jour de Windows attend un redémarrage");
        var drive = new DriveInfo(SystemDrive);
        long before = drive.AvailableFreeSpace;
        int code = ProcessUtil.RunHidden(Path.Combine(Environment.SystemDirectory, "Dism.exe"), "/Online /Cleanup-Image /StartComponentCleanup /Quiet /NoRestart", 45 * 60 * 1000);
        long freed = Math.Max(0, drive.AvailableFreeSpace - before);
        return code is 0 or 3010 ? new(freed, 0, 0, code == 3010 ? "terminé au prochain redémarrage" : "") : new(freed, 0, 0, $"DISM a répondu {code}");
    }

    // ───────────── Fichiers non utilisés depuis longtemps ─────────────
    /// <summary>Extensions jamais proposées : jeux et ROM, clés, bases de mots de passe, courrier, disques virtuels, raccourcis.</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        ".nsp", ".xci", ".nsz", ".xcz", ".nca", ".nro", ".iso", ".chd", ".cso", ".zso", ".rvz", ".wbfs", ".wua", ".wux", ".wud", ".gcm", ".3ds", ".cia", ".cci", ".nds", ".gba", ".gbc", ".gb",
        ".z64", ".n64", ".sfc", ".smc", ".nes", ".pkg", ".vpk", ".pbp", ".cue", ".bin", ".img", ".nup", ".key", ".keys", ".pem", ".pfx", ".kdbx", ".kdb", ".wallet", ".pst", ".ost",
        ".vhd", ".vhdx", ".vmdk", ".vdi", ".lnk", ".url", ".ini", ".sav", ".srm", ".ps2", ".mcr", ".psv",
    };

    private static readonly string[] ProjectMarks = { ".git", ".svn", "package.json", "Cargo.toml", "pyproject.toml", "requirements.txt", "CMakeLists.txt" };

    /// <summary>Dossiers cherchés : Téléchargements, Bureau, Vidéos. Documents et Images n'en font volontairement pas partie.</summary>
    public static List<string> UserFolders() => new[]
    {
        Path.Combine(Profile, "Downloads"), Folder(Environment.SpecialFolder.DesktopDirectory), Folder(Environment.SpecialFolder.MyVideos),
    }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Dossiers de jeux, d'émulateurs et de ROM connus d'AstraHub, et dossiers synchronisés : jamais visités.</summary>
    public static List<string> Untouchable()
    {
        var list = new List<string>();
        try
        {
            foreach (var e in App.Settings.Emulators) { list.AddRange(e.RomFolders); list.AddRange(e.RomFiles); if (Path.GetDirectoryName(e.ExePath) is string d) list.Add(d); }
            foreach (var g in App.Library.Snapshot()) if (ProcessUtil.IsSafeGameDir(g.InstallDir)) list.Add(g.InstallDir);
            list.AddRange(App.Settings.GameFolders);
        }
        catch (InvalidOperationException) { }   // bibliothèque en cours d'analyse : les autres protections restent
        foreach (string v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(v) is { Length: > 3 } d && !UserFolders().Any(u => ProcessUtil.IsUnder(u, d))) list.Add(d);
        return list.Where(p => p.Length > 3).Select(p => p.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Windows enregistre la date de dernière ouverture des fichiers (sinon : seules création et modification sont connues).</summary>
    public static bool AccessTracked()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
        // Bit 0 : enregistrement coupé. (0 et 2 : actif ; 1 et 3 : coupé ; la valeur porte aussi 0x80000000.)
        return k?.GetValue("NtfsDisableLastAccessUpdate") is int v && (v & 1) == 0;
    }

    /// <summary>
    /// Fichiers non ouverts, modifiés ni créés depuis <paramref name="months"/> mois et d'au moins
    /// <paramref name="minSize"/> octets. Les dossiers qui contiennent un programme ou un projet sont laissés entiers.
    /// </summary>
    public static List<OldFile> FindOld(IEnumerable<string> folders, int months, long minSize, IReadOnlyList<string> untouchable, CancellationToken stop)
    {
        var limit = DateTime.Now.AddMonths(-months);
        var recent = RecentNames();
        var result = new List<OldFile>();
        void Visit(string dir, bool top)
        {
            stop.ThrowIfCancellationRequested();
            if (untouchable.Any(u => u.Equals(dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) return;
            FileSystemInfo[] entries;
            try
            {
                var info = new DirectoryInfo(dir);
                if (!top && (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden | Cloud)) != 0) return;
                entries = info.GetFileSystemInfos();
            }
            catch { return; }
            if (!top && entries.Any(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                || ProjectMarks.Contains(e.Name, StringComparer.OrdinalIgnoreCase))) return;   // programme ou projet : tout le dossier est laissé
            foreach (var e in entries)
            {
                try
                {
                    if ((e.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden | FileAttributes.Offline | Cloud)) != 0) continue;
                    if (e is DirectoryInfo) { Visit(e.FullName, false); continue; }
                    var f = (FileInfo)e;
                    if (f.Length < minSize || Protected.Contains(f.Extension) || untouchable.Contains(f.FullName, StringComparer.OrdinalIgnoreCase)) continue;
                    DateTime last = new[] { f.LastAccessTime, f.LastWriteTime, f.CreationTime, recent.GetValueOrDefault(f.Name) }.Max();
                    if (last < limit) result.Add(new OldFile(f.FullName, f.Length, last));
                }
                catch (OperationCanceledException) { throw; }
                catch { }
            }
        }
        foreach (string d in folders) Visit(d, true);
        return result.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).OrderByDescending(f => f.Size).ToList();
    }

    /// <summary>Documents récents de Windows : nom du fichier → date de dernière ouverture.</summary>
    private static Dictionary<string, DateTime> RecentNames()
    {
        var names = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var f in new DirectoryInfo(Folder(Environment.SpecialFolder.Recent)).GetFiles("*.lnk")) names[Path.GetFileNameWithoutExtension(f.Name)] = f.LastWriteTime;
        }
        catch { }
        return names;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string? lpszProgressTitle;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

    /// <summary>
    /// Déplace un fichier dans la Corbeille. S'il ne peut pas y entrer (trop gros, disque sans Corbeille), Windows demande
    /// avant toute suppression définitive.
    /// </summary>
    public static bool ToRecycleBin(string path)
    {
        if (!File.Exists(path)) return false;
        var op = new SHFILEOPSTRUCT { wFunc = 3 /*FO_DELETE*/, pFrom = path + "\0", fFlags = 0x0040 | 0x0010 | 0x4000 | 0x0004 };   // annulable, sans confirmation, alerte si définitif, silencieux
        return SHFileOperationW(ref op) == 0 && !op.fAnyOperationsAborted && !File.Exists(path);
    }
}
