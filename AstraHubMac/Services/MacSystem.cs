using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace AstraHubMac.Services;

/// <summary>Résultat d'une commande : code de sortie, sortie standard et erreurs.</summary>
public record ExecResult(int Code, string Output, string Error)
{
    public bool Ok => Code == 0;
}

/// <summary>Commandes du système, et commandes administrateur (macOS demande le mot de passe dans sa propre fenêtre).</summary>
public static class Shell
{
    public static ExecResult Exec(string file, params string[] args) => ExecTimeout(15000, file, args);

    public static ExecResult ExecTimeout(int timeoutMs, string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return new(-1, "", "délai dépassé"); }
            return new(p.ExitCode, output.Result, error.Result);
        }
        catch (Exception e) { return new(-1, "", e.Message); }
    }

    /// <summary>
    /// Script shell en administrateur : macOS affiche sa fenêtre de mot de passe (l'utilisateur la remplit lui-même) ; il le
    /// garde ensuite quelques minutes pour AstraHub. Refus ou annulation : code non nul.
    /// </summary>
    public static ExecResult Admin(string script, string reason)
    {
        if (!Platform.Mac) return new(-1, "", "réservé à macOS");
        string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return ExecTimeout(120000, "/usr/bin/osascript", "-e",
            $"do shell script \"{Escape(script)}\" with administrator privileges with prompt \"{Escape("AstraHub a besoin de votre mot de passe pour " + reason + ".")}\"");
    }

    public static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";
}

/// <summary>Mesures du Mac : processeur (par cœur), mémoire comme le Moniteur d'activité, carte graphique, disque.</summary>
public sealed class MacSystem : IDisposable
{
    public record Snapshot(double Cpu, double RamPercent, long RamUsed, long RamTotal, double? Gpu, double DiskPercent, long DiskFree, long DiskTotal);

    private const string LibSystem = "/usr/lib/libSystem.dylib";
    [DllImport(LibSystem)] private static extern uint mach_host_self();
    [DllImport(LibSystem)] private static extern int host_processor_info(uint host, int flavor, out uint count, out IntPtr info, out uint infoCount);
    [DllImport(LibSystem)] private static extern int vm_deallocate(uint task, IntPtr address, UIntPtr size);
    [DllImport(LibSystem)] private static extern int host_statistics64(uint host, int flavor, int[] info, ref uint count);
    [DllImport(LibSystem)] private static extern int sysctlbyname(string name, byte[]? value, ref UIntPtr length, IntPtr newValue, UIntPtr newLength);

    public event Action<Snapshot>? Updated;
    public Snapshot Last { get; private set; } = new(0, 0, 0, 0, null, 0, 0, 0);
    public string CpuName { get; private set; } = "";
    public string GpuName { get; private set; } = "";
    public int Cores { get; private set; } = Environment.ProcessorCount;
    public string Model { get; private set; } = "";

    private Timer? _timer;
    private long[]? _previous;
    private int _busy;

    public void Start()
    {
        if (Platform.Mac)
        {
            CpuName = SysctlString("machdep.cpu.brand_string");
            Model = SysctlString("hw.model");
            GpuName = ReadGpuName();
        }
        _timer = new Timer(_ => Tick(), null, 0, 1000);
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try { Last = Read(); Updated?.Invoke(Last); }
        catch (Exception e) { Log.Error("Mesures", e); }
        finally { _busy = 0; }
    }

    public Snapshot Read()
    {
        var drive = new DriveInfo("/");
        long diskTotal = drive.TotalSize, diskFree = drive.AvailableFreeSpace;
        if (!Platform.Mac) return new(0, 0, 0, 0, null, 100.0 * (diskTotal - diskFree) / diskTotal, diskFree, diskTotal);
        double cpu = CpuPercent();
        var (used, total) = Memory();
        return new(cpu, total == 0 ? 0 : 100.0 * used / total, used, total, GpuPercent(), 100.0 * (diskTotal - diskFree) / diskTotal, diskFree, diskTotal);
    }

    // ───────────── Processeur ─────────────
    private static uint TaskSelf()
    {
        IntPtr lib = NativeLibrary.Load(LibSystem);
        return (uint)Marshal.ReadInt32(NativeLibrary.GetExport(lib, "mach_task_self_"));
    }

    private double CpuPercent()
    {
        if (host_processor_info(mach_host_self(), 2 /*PROCESSOR_CPU_LOAD_INFO*/, out uint count, out IntPtr info, out uint infoCount) != 0) return 0;
        try
        {
            var ticks = new int[count * 4];   // utilisateur, système, repos, nice
            Marshal.Copy(info, ticks, 0, ticks.Length);
            var now = new long[4];
            for (int i = 0; i < ticks.Length; i++) now[i % 4] += (uint)ticks[i];
            Cores = (int)count;
            if (_previous == null) { _previous = now; return 0; }
            long busy = now[0] - _previous[0] + now[1] - _previous[1] + now[3] - _previous[3], idle = now[2] - _previous[2];
            _previous = now;
            return busy + idle <= 0 ? 0 : 100.0 * busy / (busy + idle);
        }
        finally { vm_deallocate(TaskSelf(), info, (UIntPtr)(infoCount * 4)); }
    }

    // ───────────── Mémoire (comme le Moniteur d'activité : mémoire des apps + câblée + compressée) ─────────────
    private static (long Used, long Total) Memory()
    {
        long total = SysctlLong("hw.memsize"), page = SysctlLong("hw.pagesize");
        var stats = new int[38];
        uint count = 38;
        if (host_statistics64(mach_host_self(), 4 /*HOST_VM_INFO64*/, stats, ref count) != 0) return (0, total);
        long wired = (uint)stats[3], purgeable = (uint)stats[22], compressor = (uint)stats[32], internalPages = (uint)stats[35];
        long used = (internalPages - purgeable + wired + compressor) * page;
        return (Math.Clamp(used, 0, total), total);
    }

    public static long SysctlLong(string name)
    {
        var length = (UIntPtr)8;
        var buffer = new byte[8];
        return sysctlbyname(name, buffer, ref length, IntPtr.Zero, UIntPtr.Zero) == 0 ? (length == (UIntPtr)4 ? BitConverter.ToInt32(buffer) : BitConverter.ToInt64(buffer)) : 0;
    }

    public static string SysctlString(string name)
    {
        var length = UIntPtr.Zero;
        if (sysctlbyname(name, null, ref length, IntPtr.Zero, UIntPtr.Zero) != 0) return "";
        var buffer = new byte[(int)length];
        return sysctlbyname(name, buffer, ref length, IntPtr.Zero, UIntPtr.Zero) == 0 ? Encoding.UTF8.GetString(buffer).TrimEnd('\0') : "";
    }

    // ───────────── Carte graphique (pilote : IOAccelerator) ─────────────
    private static readonly Regex Utilization = new("\"Device Utilization %\"\\s*=\\s*(\\d+)", RegexOptions.Compiled);

    public static double? GpuPercent()
    {
        var r = Shell.ExecTimeout(3000, "/usr/sbin/ioreg", "-r", "-d", "1", "-w", "0", "-c", "IOAccelerator");
        if (!r.Ok) return null;
        var values = Utilization.Matches(r.Output).Select(m => double.Parse(m.Groups[1].Value)).ToList();
        return values.Count == 0 ? null : values.Max();
    }

    private static string ReadGpuName()
    {
        var r = Shell.ExecTimeout(10000, "/usr/sbin/system_profiler", "SPDisplaysDataType");
        var m = Regex.Match(r.Output, @"Chipset Model:\s*(.+)");
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    public void Dispose() => _timer?.Dispose();
}

/// <summary>Consommation mesurée par macOS (powermetrics, en administrateur) : processeur, carte graphique, moteur neuronal.</summary>
public static class MacPower
{
    public record Reading(double? Cpu, double? Gpu, double? Ane, double? Package);

    public static Reading? Measure()
    {
        var r = Shell.Admin("/usr/bin/powermetrics --samplers cpu_power,gpu_power -i 1000 -n 1", "mesurer la consommation (powermetrics)");
        if (!r.Ok) return null;
        double? Watts(string pattern)
        {
            var m = Regex.Match(r.Output, pattern + @"\s*:?\s*([\d.]+)\s*(mW|W)", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            double v = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            return m.Groups[2].Value.Equals("mW", StringComparison.OrdinalIgnoreCase) ? v / 1000 : v;
        }
        return new(Watts(@"CPU Power"), Watts(@"GPU (?:HW active )?Power"), Watts(@"ANE Power"), Watts(@"Intel energy model derived package power \(CPUs\+GT\+SA\)") ?? Watts(@"Combined Power \(CPU \+ GPU \+ ANE\)"));
    }
}
