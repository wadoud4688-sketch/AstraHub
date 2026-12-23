using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Capteurs des cartes NVIDIA par NVML (nvml.dll, installée avec le pilote GeForce) : charge et température.
/// Sans carte ou pilote NVIDIA, <see cref="Read"/> renvoie null et rien d'autre n'est tenté.
/// </summary>
public static class Nvml
{
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] private static extern int Init();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")] private static extern int Count(out uint count);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] private static extern int Handle(uint index, out IntPtr device);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] private static extern int Temperature(IntPtr device, int sensor, out uint celsius);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")] private static extern int Utilization(IntPtr device, out Rates rates);

    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo")] private static extern int ClockInfo(IntPtr device, int type, out uint mhz);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] private static extern int MemoryInfo(IntPtr device, out Memory memory);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed")] private static extern int FanSpeed(IntPtr device, out uint percent);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] private static extern int PowerUsage(IntPtr device, out uint milliwatts);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")] private static extern int DeviceName(IntPtr device, byte[] name, uint length);

    [StructLayout(LayoutKind.Sequential)] private struct Rates { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] private struct Memory { public ulong Total, Free, Used; }

    private static readonly object Gate = new();
    private static IntPtr[]? _devices;
    private static bool _none;

    /// <summary>Cartes NVIDIA ouvertes (une seule fois) ; false sans carte ni pilote.</summary>
    private static bool Open()
    {
        if (_none) return false;
        if (_devices != null) return true;
        if (Init() == 0 && Count(out uint n) == 0)
            _devices = Enumerable.Range(0, (int)n).Select(i => Handle((uint)i, out IntPtr h) == 0 ? h : IntPtr.Zero).Where(h => h != IntPtr.Zero).ToArray();
        _none = _devices is not { Length: > 0 };
        return !_none;
    }

    /// <summary>Tous les capteurs de chaque carte NVIDIA. Lecture seule ; vide sans carte ni pilote NVIDIA.</summary>
    public static List<GpuReading> ReadCards()
    {
        var cards = new List<GpuReading>();
        lock (Gate)
        {
            try
            {
                if (!Open()) return cards;
                foreach (var d in _devices!)
                {
                    int? Clock(int type) => ClockInfo(d, type, out uint mhz) == 0 && mhz > 0 ? (int)mhz : null;
                    var text = new byte[96];
                    string name = DeviceName(d, text, (uint)text.Length) == 0 ? System.Text.Encoding.ASCII.GetString(text).Split('\0')[0] : "NVIDIA";
                    bool memory = MemoryInfo(d, out var m) == 0;
                    cards.Add(new GpuReading(name, false, Utilization(d, out var r) == 0 ? r.Gpu : null,
                        Temperature(d, 0, out uint c) == 0 && c is > 0 and < 130 ? c : null, null, Clock(0 /*NVML_CLOCK_GRAPHICS*/), Clock(2 /*NVML_CLOCK_MEM*/),
                        PowerUsage(d, out uint mw) == 0 ? mw / 1000.0 : null, true, null, FanSpeed(d, out uint fan) == 0 && fan <= 200 ? (int)fan : null,
                        memory ? (long)m.Used : null, memory ? (long)m.Total : 0, "", null));
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
        }
        return cards;
    }

    /// <summary>Charge (%) et température (°C) de la carte NVIDIA la plus chargée ; null sans carte NVIDIA.</summary>
    public static (double Usage, double? Temp)? Read()
    {
        lock (Gate)
        {
            try
            {
                if (!Open()) return null;
                (double Usage, double? Temp)? best = null;
                foreach (var d in _devices!)
                {
                    double usage = Utilization(d, out var r) == 0 ? r.Gpu : 0;
                    double? temp = Temperature(d, 0 /*NVML_TEMPERATURE_GPU*/, out uint c) == 0 && c > 0 && c < 130 ? c : null;
                    if (best == null || usage > best.Value.Usage) best = (usage, temp);
                }
                return best;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { _none = true; return null; }
        }
    }
}
