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

    [StructLayout(LayoutKind.Sequential)] private struct Rates { public uint Gpu, Memory; }

    private static readonly object Gate = new();
    private static IntPtr[]? _devices;
    private static bool _none;

    /// <summary>Charge (%) et température (°C) de la carte NVIDIA la plus chargée ; null sans carte NVIDIA.</summary>
    public static (double Usage, double? Temp)? Read()
    {
        lock (Gate)
        {
            if (_none) return null;
            try
            {
                if (_devices == null)
                {
                    if (Init() != 0 || Count(out uint n) != 0 || n == 0) { _none = true; return null; }
                    _devices = Enumerable.Range(0, (int)n).Select(i => Handle((uint)i, out IntPtr h) == 0 ? h : IntPtr.Zero).Where(h => h != IntPtr.Zero).ToArray();
                    if (_devices.Length == 0) { _none = true; return null; }
                }
                (double Usage, double? Temp)? best = null;
                foreach (var d in _devices)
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
