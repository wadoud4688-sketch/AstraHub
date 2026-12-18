using System.Diagnostics;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Mesures temps réel : CPU (GetSystemTimes), RAM (GlobalMemoryStatusEx), GPU (compteurs « GPU Engine »).</summary>
public sealed class SystemMonitor : IDisposable
{
    public record Snapshot(double Cpu, ulong RamUsed, ulong RamTotal, double? Gpu)
    {
        public double RamPercent => RamTotal == 0 ? 0 : RamUsed * 100.0 / RamTotal;
    }

    public event Action<Snapshot>? Updated;
    public Snapshot Last { get; private set; } = new(0, 0, 0, null);
    public string GpuName { get; } = ReadGpuName();
    public string CpuName { get; } = ReadCpuName();

    private Timer? _timer;
    private int _busy;
    private long _prevIdle, _prevKernel, _prevUser;
    private PerformanceCounterCategory? _gpuCategory;
    private Dictionary<string, CounterSample> _gpuPrev = new();
    private bool _gpuUnavailable;

    public void Start() => _timer ??= new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);

    private int _interval;

    /// <summary>
    /// Cadence des mesures : 1 s fenêtre au premier plan, plus lente derrière un jeu, arrêtées (0) quand personne ne les
    /// voit. La lecture des compteurs GPU de Windows est coûteuse : inutile de la faire pendant une partie, fenêtre cachée.
    /// </summary>
    public void SetInterval(int ms)
    {
        if (_timer == null || ms == _interval) return;
        _interval = ms;
        if (ms <= 0) _timer.Change(Timeout.Infinite, Timeout.Infinite);
        else _timer.Change(0, ms);
    }

    public static (ulong used, ulong total) ReadRam()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        return Native.GlobalMemoryStatusEx(ref m) ? (m.ullTotalPhys - m.ullAvailPhys, m.ullTotalPhys) : (0, 0);
    }

    private void Tick(object? _)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            double cpu = 0;
            if (Native.GetSystemTimes(out long idle, out long kernel, out long user))
            {
                long dIdle = idle - _prevIdle, dTotal = (kernel - _prevKernel) + (user - _prevUser);
                if (_prevKernel != 0 && dTotal > 0) cpu = Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100);
                _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
            }
            var (used, total) = ReadRam();
            Last = new Snapshot(cpu, used, total, ReadGpu());
            Updated?.Invoke(Last);
        }
        catch (Exception e) { Log.Error("Moniteur système", e); }
        finally { _busy = 0; }
    }

    /// <summary>Charge GPU = moteur le plus chargé (comme le Gestionnaire des tâches). null si indisponible.</summary>
    private double? ReadGpu()
    {
        if (_gpuUnavailable) return null;
        try
        {
            if (_gpuCategory == null)
            {
                if (!PerformanceCounterCategory.Exists("GPU Engine")) { _gpuUnavailable = true; return null; }
                _gpuCategory = new PerformanceCounterCategory("GPU Engine");
            }
            var data = _gpuCategory.ReadCategory();
            if (!data.Contains("Utilization Percentage")) return 0;
            var now = new Dictionary<string, CounterSample>();
            var perEngine = new Dictionary<string, double>();
            foreach (InstanceData inst in data["Utilization Percentage"]!.Values)
            {
                now[inst.InstanceName] = inst.Sample;
                if (!_gpuPrev.TryGetValue(inst.InstanceName, out var old)) continue;
                double v = CounterSample.Calculate(old, inst.Sample);
                if (double.IsNaN(v) || v <= 0) continue;
                // pid_1234_luid_0x…_0x…_phys_0_eng_0_engtype_3D → clé = adaptateur + moteur
                int i = inst.InstanceName.IndexOf("luid_", StringComparison.Ordinal);
                string key = i >= 0 ? inst.InstanceName[i..] : inst.InstanceName;
                perEngine[key] = perEngine.GetValueOrDefault(key) + v;
            }
            _gpuPrev = now;
            return perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max(), 0, 100);
        }
        catch (Exception e)
        {
            Log.Error("Compteurs GPU", e);
            _gpuUnavailable = true;
            return null;
        }
    }

    private static string ReadGpuName()
    {
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return "";
            string best = ""; long bestMem = -1;
            foreach (var sub in cls.GetSubKeyNames())
            {
                if (sub.Length != 4 || !int.TryParse(sub, out int _)) continue;
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k?.GetValue("DriverDesc") is not string name) continue;
                    long mem = k.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long l => l,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                        _ => 0
                    };
                    if (mem > bestMem) { bestMem = mem; best = name; }
                }
                catch { }
            }
            return best;
        }
        catch { return ""; }
    }

    private static string ReadCpuName()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (k?.GetValue("ProcessorNameString") as string ?? "").Trim();
        }
        catch { return ""; }
    }

    public void Dispose() => _timer?.Dispose();
}
