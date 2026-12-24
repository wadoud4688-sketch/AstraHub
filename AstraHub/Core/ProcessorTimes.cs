using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Temps passé par chaque processeur logique, d'après les compteurs du noyau. Le compteur « % Processor Time » de Windows est
/// écarté : pour un cœur qui dort, il refuse de répondre ou se trompe (jusqu'à 27 points mesurés sur un relevé d'une seconde).
/// </summary>
internal sealed unsafe class ProcessorTimes
{
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformationEx(int infoClass, ref ushort group, int groupSize, void* buffer, int length, out int returned);
    [DllImport("kernel32.dll")] private static extern ushort GetActiveProcessorGroupCount();

    [StructLayout(LayoutKind.Sequential)]
    private struct Times { public long Idle, Kernel, User, Dpc, Interrupt; public uint Interrupts, Padding; }   // Kernel comprend Idle

    private readonly Times[] _now = new Times[64];
    private readonly Dictionary<int, Times> _before = new();

    /// <summary>Charge de chaque processeur logique (groupe × 64 + numéro) depuis le relevé précédent, en %.</summary>
    public Dictionary<int, double> Load { get; } = new();
    /// <summary>Part passée par chacun à répondre au matériel et dans les pilotes (DPC et interruptions), en %.</summary>
    public Dictionary<int, double> DriverLoad { get; } = new();
    public double Total { get; private set; }
    /// <summary>Part passée dans Windows et ses pilotes ; part passée à répondre au matériel (%).</summary>
    public double Kernel { get; private set; }
    public double Drivers { get; private set; }

    public void Read()
    {
        Load.Clear();
        DriverLoad.Clear();
        long busy = 0, all = 0, kernel = 0, drivers = 0;
        int groups = GetActiveProcessorGroupCount();
        for (ushort g = 0; g < groups; g++)
        {
            int read;
            ushort group = g;
            fixed (Times* p = _now) if (NtQuerySystemInformationEx(8, ref group, 2, p, _now.Length * sizeof(Times), out read) != 0) continue;
            for (int i = 0; i < read / sizeof(Times); i++)
            {
                var t = _now[i];
                int id = g * 64 + i;
                if (_before.TryGetValue(id, out var old))
                {
                    long idle = t.Idle - old.Idle, total = t.Kernel + t.User - old.Kernel - old.User;
                    if (total > 0)
                    {
                        Load[id] = Math.Clamp(100.0 * (total - idle) / total, 0, 100);
                        all += total;
                        busy += total - idle;
                        kernel += t.Kernel - old.Kernel - idle;
                        long own = t.Dpc - old.Dpc + t.Interrupt - old.Interrupt;
                        DriverLoad[id] = Math.Clamp(100.0 * own / total, 0, 100);
                        drivers += own;
                    }
                }
                _before[id] = t;
            }
        }
        double Share(long part) => all > 0 ? Math.Clamp(100.0 * part / all, 0, 100) : 0;
        (Total, Kernel, Drivers) = (Share(busy), Share(kernel), Share(drivers));
    }
}
