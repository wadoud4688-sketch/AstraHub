using System.Diagnostics;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Libération de RAM : réduit le « working set » des processus non essentiels (EmptyWorkingSet),
/// et, en option (administrateur), purge la liste de veille du cache Windows.
/// </summary>
public static class RamCleaner
{
    /// <summary>Processus jamais touchés : noyau, session, sécurité, composition d'écran, audio.</summary>
    public static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Secure System", "Memory Compression", "MemCompression",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "fontdrvhost",
        "dwm", "audiodg", "MsMpEng", "NisSrv", "MpDefenderCoreService", "SecurityHealthService",
        "vmmem", "vmmemWSL", "vmwp", "vmcompute"
    };

    public record Result(ulong UsedBefore, ulong UsedAfter, ulong Total, int Trimmed, int Skipped, bool StandbyPurged)
    {
        public long Freed => (long)UsedBefore - (long)UsedAfter;
    }

    /// <param name="deep">Purge aussi la liste de veille (nécessite les droits administrateur).</param>
    /// <param name="protectedPids">PID à ne jamais toucher (jeux en cours).</param>
    /// <param name="protectedDirs">Dossiers de jeux : tout processus qui en provient est épargné.</param>
    /// <param name="exclusions">Noms de processus exclus par l'utilisateur.</param>
    public static Result Clean(bool deep, ICollection<int> protectedPids, ICollection<string> protectedDirs, ICollection<string> exclusions)
    {
        Admin.EnablePrivileges();
        var (before, total) = SystemMonitor.ReadRam();
        int self = Environment.ProcessId, foreground = ProcessUtil.ForegroundPid();
        int trimmed = 0, skipped = 0;
        var excluded = new HashSet<string>(exclusions.Select(e => Path.GetFileNameWithoutExtension(e.Trim())), StringComparer.OrdinalIgnoreCase);

        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    int pid = p.Id;
                    string name = p.ProcessName;
                    if (pid <= 4 || pid == self || Critical.Contains(name) || excluded.Contains(name) || protectedPids.Contains(pid)
                        || (pid == foreground && foreground != self))
                    { skipped++; continue; }

                    if (protectedDirs.Count > 0)
                    {
                        string? path = ProcessUtil.GetPath(pid);
                        if (path != null && protectedDirs.Any(d => ProcessUtil.IsUnder(path, d))) { skipped++; continue; }
                    }

                    IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION | Native.PROCESS_SET_QUOTA, false, (uint)pid);
                    if (h == IntPtr.Zero) { skipped++; continue; }   // processus protégé ou d'un autre utilisateur
                    try { if (Native.EmptyWorkingSet(h)) trimmed++; else skipped++; }
                    finally { Native.CloseHandle(h); }
                }
                catch { skipped++; }
            }
        }

        bool purged = false;
        if (deep && Admin.IsElevated)
        {
            int cmd = Native.MemoryPurgeStandbyList;
            purged = Native.NtSetSystemInformation(Native.SystemMemoryListInformation, ref cmd, sizeof(int)) == 0;
        }

        Thread.Sleep(500); // laisse le gestionnaire de mémoire actualiser ses compteurs
        var (after, _) = SystemMonitor.ReadRam();
        Log.Info($"RAM : {Fmt.Bytes(before)} → {Fmt.Bytes(after)} ({trimmed} processus réduits, {skipped} ignorés, veille purgée : {purged})");
        return new Result(before, after, total, trimmed, skipped, purged);
    }
}
