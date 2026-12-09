using System.Runtime.InteropServices;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>État de la machine pendant une seconde de jeu, pour expliquer une saccade.</summary>
public record SystemSecond(double? VramPercent, double RamAvailPercent, double CpuTotal, double? GpuUsage,
    double GameReadMBps, double GameHardFaults, string? TopDiskName, double TopDiskMBps, string? TopCpuName, double TopCpuPercent);

/// <summary>
/// Relevés d'une seconde pendant la partie, lus avec les API de Windows : mémoire vidéo (compteurs « GPU Adapter Memory »),
/// mémoire vive (GlobalMemoryStatusEx), lectures disque, défauts de page et processeur de chaque programme
/// (NtQuerySystemInformation). Lecture seule ; ne tourne que pendant une partie mesurée.
/// </summary>
public sealed class StutterProbe : IDisposable
{
    // ───────────── Programmes ─────────────
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

    private readonly record struct Proc(string Name, long Cpu, long Io, long Read, uint HardFaults);
    private IntPtr _buf;
    private int _bufSize;
    private Dictionary<int, Proc> _prev = new();
    private DateTime _prevAt;

    /// <summary>Instantané des processus (SystemProcessInformation, disposition x64).</summary>
    private Dictionary<int, Proc> Snapshot()
    {
        var map = new Dictionary<int, Proc>(400);
        if (_buf == IntPtr.Zero) { _bufSize = 1 << 20; _buf = Marshal.AllocHGlobal(_bufSize); }
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int status = NtQuerySystemInformation(5, _buf, _bufSize, out int needed);
            if (status == unchecked((int)0xC0000004))   // tampon trop petit
            {
                Marshal.FreeHGlobal(_buf);
                _bufSize = Math.Max(needed, _bufSize) + (256 << 10);
                _buf = Marshal.AllocHGlobal(_bufSize);
                continue;
            }
            if (status != 0) return map;
            int offset = 0;
            while (true)
            {
                IntPtr p = _buf + offset;
                int pid = (int)Marshal.ReadIntPtr(p, 0x50);
                int len = Marshal.ReadInt16(p, 0x38);
                IntPtr namePtr = Marshal.ReadIntPtr(p, 0x40);
                string name = pid == 0 ? "Idle" : namePtr != IntPtr.Zero && len > 0 ? Marshal.PtrToStringUni(namePtr, len / 2) : "System";
                long cpu = Marshal.ReadInt64(p, 0x28) + Marshal.ReadInt64(p, 0x30);
                long read = Marshal.ReadInt64(p, 0xE8), write = Marshal.ReadInt64(p, 0xF0);
                map[pid] = new Proc(name, cpu, read + write, read, (uint)Marshal.ReadInt32(p, 0x10));
                int next = Marshal.ReadInt32(p, 0);
                if (next == 0) break;
                offset += next;
                if (offset >= _bufSize) break;
            }
            return map;
        }
        return map;
    }

    // ───────────── Mémoire vidéo (PDH) ─────────────
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref int bufferSize, out int count, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern int PdhCloseQuery(IntPtr query);

    private IntPtr _query, _vramCounter;
    private bool _pdhTried;
    private long _vramTotal;
    private List<string> _vramInstances = new();

    /// <summary>Mémoire vidéo dédiée utilisée sur la carte principale (%), ou null.</summary>
    private double? Vram()
    {
        if (!_pdhTried)
        {
            _pdhTried = true;
            try
            {
                var gpus = Checkup.Adapters().Where(g => g.Real && !Checkup.IsIntegrated(g)).ToList();
                if (gpus.Count == 0) return null;
                _vramTotal = gpus.Max(g => g.Vram);
                // Instances « luid_0x00000000_0x0001178F_phys_0 » des cartes dédiées.
                _vramInstances = gpus.Select(g => $"luid_0x{g.LuidHigh:X8}_0x{g.LuidLow:X8}").ToList();
                if (PdhOpenQueryW(null, IntPtr.Zero, out _query) != 0) { _query = IntPtr.Zero; return null; }
                if (PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _vramCounter) != 0) { PdhCloseQuery(_query); _query = IntPtr.Zero; return null; }
                PdhCollectQueryData(_query);
            }
            catch (Exception e) { Log.Error("Mémoire vidéo (PDH)", e); _query = IntPtr.Zero; }
        }
        if (_query == IntPtr.Zero || _vramTotal <= 0) return null;
        if (PdhCollectQueryData(_query) != 0) return null;
        int size = 0;
        int r = PdhGetFormattedCounterArrayW(_vramCounter, 0x400 /*PDH_FMT_LARGE*/, ref size, out _, IntPtr.Zero);
        if (r != unchecked((int)0x800007D2) || size <= 0) return null;   // PDH_MORE_DATA
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(_vramCounter, 0x400, ref size, out int count, buf) != 0) return null;
            long used = 0;
            for (int i = 0; i < count; i++)
            {
                IntPtr item = buf + i * 24;   // PDH_FMT_COUNTERVALUE_ITEM_W : nom, état, valeur
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item, 0)) ?? "";
                if (Marshal.ReadInt32(item, 8) != 0) continue;
                if (!_vramInstances.Any(x => name.StartsWith(x, StringComparison.OrdinalIgnoreCase))) continue;
                used = Math.Max(used, Marshal.ReadInt64(item, 16));
            }
            return used > 0 ? Math.Min(100, used * 100.0 / _vramTotal) : null;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // ───────────── Mémoire vive ─────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx { public int Length, Load; public long TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    private static double RamAvailable()
    {
        var m = new MemoryStatusEx { Length = Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref m) && m.TotalPhys > 0 ? m.AvailPhys * 100.0 / m.TotalPhys : 100;
    }

    // ───────────── Relevé d'une seconde ─────────────
    private static readonly HashSet<string> NotCulprits = new(StringComparer.OrdinalIgnoreCase)
        { "Idle", "System", "Registry", "Memory Compression", "Secure System", "AstraHub.exe", "dwm.exe", "audiodg.exe", "csrss.exe" };

    /// <summary>Relevé de la seconde écoulée ; <paramref name="gamePids"/> : processus du jeu (exclus des coupables).</summary>
    public SystemSecond Sample(ICollection<int> gamePids, double cpuTotal, double? gpuUsage)
    {
        var now = DateTime.UtcNow;
        var snap = Snapshot();
        double secs = _prevAt == default ? 0 : (now - _prevAt).TotalSeconds;
        double gameRead = 0, gameFaults = 0, topDisk = 0, topCpu = 0;
        string? topDiskName = null, topCpuName = null;
        if (secs > 0.2 && secs < 10)
        {
            long cpuSpan = (long)(secs * 10_000_000 * Environment.ProcessorCount);
            foreach (var (pid, p) in snap)
            {
                if (!_prev.TryGetValue(pid, out var old) || old.Name != p.Name) continue;
                double io = Math.Max(0, p.Io - old.Io) / secs / (1 << 20);
                if (gamePids.Contains(pid))
                {
                    gameRead += Math.Max(0, p.Read - old.Read) / secs / (1 << 20);
                    gameFaults += Math.Max(0, (long)p.HardFaults - old.HardFaults) / secs;
                    continue;
                }
                if (NotCulprits.Contains(p.Name) || pid == Environment.ProcessId) continue;
                double cpu = Math.Max(0, p.Cpu - old.Cpu) * 100.0 / cpuSpan;
                if (io > topDisk) { topDisk = io; topDiskName = p.Name; }
                if (cpu > topCpu) { topCpu = cpu; topCpuName = p.Name; }
            }
        }
        _prev = snap;
        _prevAt = now;
        double? vram = null;
        try { vram = Vram(); } catch { }
        return new SystemSecond(vram, RamAvailable(), cpuTotal, gpuUsage, gameRead, gameFaults, topDiskName, topDisk, topCpuName, topCpu);
    }

    // ───────────── Cause probable ─────────────
    /// <summary>
    /// Cause la plus probable d'une saccade d'après la seconde où elle a eu lieu : « vram », « ram », « disk:programme »,
    /// « cpu:programme », « load » (le jeu chargeait), « cpu », « gpu » ou « unknown ».
    /// </summary>
    public static string Cause(SystemSecond s)
    {
        if (s.VramPercent >= 95) return "vram";
        if (s.RamAvailPercent < 6 || s.GameHardFaults > 300) return "ram";
        if (s.TopDiskName != null && s.TopDiskMBps >= 20) return "disk:" + s.TopDiskName;
        if (s.TopCpuName != null && s.TopCpuPercent >= 15) return "cpu:" + s.TopCpuName;
        if (s.GameReadMBps >= 30) return "load";
        if (s.CpuTotal >= 90) return "cpu";
        if (s.GpuUsage >= 97) return "gpu";
        return "unknown";
    }

    /// <summary>Texte d'une cause : « Microsoft Defender lisait le disque ».</summary>
    public static string Describe(string cause)
    {
        int colon = cause.IndexOf(':');
        string kind = colon < 0 ? cause : cause[..colon], who = colon < 0 ? "" : Friendly(cause[(colon + 1)..]);
        return kind switch
        {
            "vram" => "mémoire vidéo pleine",
            "ram" => "mémoire vive saturée (Windows passait par le disque)",
            "disk" => $"{who} utilisait le disque",
            "cpu" when who.Length > 0 => $"{who} occupait le processeur",
            "cpu" => "processeur au maximum",
            "load" => "le jeu chargeait des données",
            "gpu" => "carte graphique au maximum",
            _ => "cause non identifiée",
        };
    }

    /// <summary>Conseil pour la cause principale, ou null.</summary>
    public static string? Advice(string cause)
    {
        int colon = cause.IndexOf(':');
        string kind = colon < 0 ? cause : cause[..colon], exe = colon < 0 ? "" : cause[(colon + 1)..].ToLowerInvariant();
        return kind switch
        {
            "vram" => "Conseil : baissez la qualité des textures ou la résolution dans le jeu ; une mémoire vidéo pleine oblige la carte à recharger des données en pleine partie.",
            "ram" => "Conseil : fermez les programmes lourds (navigateur, etc.) avant de jouer ; Windows manquait de mémoire et lisait le disque à la place.",
            "disk" when exe is "msmpeng.exe" or "mpdefendercoreservice.exe" => "Conseil : l'antivirus analysait des fichiers pendant la partie. Une exclusion du dossier du jeu dans Sécurité Windows peut aider (à vos risques).",
            "disk" when exe.StartsWith("steam") || exe.StartsWith("epic") => "Conseil : mettez en pause les téléchargements et mises à jour pendant que vous jouez.",
            "disk" => "Conseil : ce programme lisait ou écrivait beaucoup sur le disque pendant la partie ; fermez-le avant de jouer si possible.",
            "cpu" when exe.Length > 0 => "Conseil : ce programme occupait le processeur pendant la partie ; fermez-le avant de jouer si possible.",
            "cpu" => "Conseil : le processeur était au maximum ; limiter les FPS ou baisser les réglages qui le chargent (foule, physique, distance d'affichage) lisse la partie.",
            "gpu" => "Conseil : la carte graphique était au maximum ; limiter les FPS un peu sous la moyenne rend les images plus régulières.",
            "load" => "Le jeu chargeait des données à ce moment-là (nouvelle zone, compilation des shaders) : souvent normal, et moins fréquent aux parties suivantes.",
            _ => null,
        };
    }

    /// <summary>Nom parlant des programmes souvent en cause.</summary>
    public static string Friendly(string exe) => exe.ToLowerInvariant() switch
    {
        "msmpeng.exe" or "mpdefendercoreservice.exe" => "l'antivirus Microsoft Defender",
        "steam.exe" or "steamwebhelper.exe" or "steamservice.exe" => "Steam (téléchargement ou mise à jour)",
        "epicgameslauncher.exe" or "epicwebhelper.exe" => "Epic Games Launcher",
        "searchindexer.exe" or "searchprotocolhost.exe" => "l'indexation de Windows",
        "tiworker.exe" or "trustedinstaller.exe" or "musnotification.exe" or "usocoreworker.exe" => "Windows Update",
        "onedrive.exe" => "OneDrive",
        "chrome.exe" => "Google Chrome", "msedge.exe" => "Microsoft Edge", "firefox.exe" => "Firefox", "opera.exe" => "Opera",
        "discord.exe" => "Discord", "obs64.exe" => "OBS",
        "compattelrunner.exe" => "la télémétrie de Windows",
        "svchost.exe" => "un service de Windows",
        _ => exe,
    };

    public void Dispose()
    {
        if (_buf != IntPtr.Zero) { Marshal.FreeHGlobal(_buf); _buf = IntPtr.Zero; }
        if (_query != IntPtr.Zero) { PdhCloseQuery(_query); _query = IntPtr.Zero; }
    }
}
