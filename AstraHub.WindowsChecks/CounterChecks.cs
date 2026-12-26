using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AstraHub.Core;
using AstraHub.Services;

/// <summary>
/// Compteurs de Windows : qui fait entrer des modules étrangers dans AstraHub, et la mémoire reste-t-elle intacte quand tout se
/// relit d'un coup, comme à la fermeture d'un jeu ? À lancer sous un débogueur, qui note les modules chargés à chaque étape.
/// </summary>
internal static class CounterChecks
{
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern void OutputDebugStringA(string text);
    [DllImport("kernel32.dll")] static extern uint GetProcessHeaps(uint count, IntPtr[] heaps);
    [DllImport("kernel32.dll")] static extern bool HeapValidate(IntPtr heap, uint flags, IntPtr block);

    static bool Sound()
    {
        var heaps = new IntPtr[512];
        uint n = GetProcessHeaps(512, heaps);
        for (int i = 0; i < Math.Min(n, 512); i++) if (!HeapValidate(heaps[i], 0, IntPtr.Zero)) return false;
        return true;
    }

    static object? Call(object target, string method) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null);

    static void Pad() { using var pad = new PadHome(() => { }, () => false); Call(pad, "Read"); }

    internal static int Run(string part, int seconds)
    {
        var me = Process.GetCurrentProcess().Id;
        if (part == "comparer")   // mêmes valeurs que les compteurs de Windows, lus à l'ancienne dans le même instant
        {
            var disk = new System.Diagnostics.PerformanceCounterCategory("PhysicalDisk"); var meter = new System.Diagnostics.PerformanceCounterCategory("Energy Meter");
            var logical = new System.Diagnostics.PerformanceCounterCategory("LogicalDisk");
            var ours = new DiskMonitor(); var power = new PowerMonitor(); var before = disk.ReadCategory(); var e0 = meter.ReadCategory(); var l0 = logical.ReadCategory();
            var c0 = Disks.Times("C:"); ours.ReadActivity([0, 1, 2, 3]); Call(power, "ReadCpu");
            string file = Path.Combine(Path.GetTempPath(), "banc-disque.bin");
            for (int r = 0; r < 4; r++)
            {
                File.WriteAllBytes(file, new byte[60 << 20]); Thread.Sleep(900);
                var after = disk.ReadCategory(); var e1 = meter.ReadCategory(); var l1 = logical.ReadCategory(); var mine = ours.ReadActivity([0, 1, 2, 3]); var watts = Call(power, "ReadCpu"); var c1 = Disks.Times("C:");
                foreach (InstanceData i in after["% Idle Time"]!.Values)
                    if (int.TryParse(i.InstanceName.Split(' ')[0], out int n) && mine.TryGetValue(n, out var m))
                    {
                        float V(string c) => CounterSample.Calculate(before[c]![i.InstanceName].Sample, after[c]![i.InstanceName].Sample);
                        Console.WriteLine($"disque {n} : actif {100 - V("% Idle Time"):0.0} / {m.ActivePercent:0.0} %, écrit {V("Disk Write Bytes/sec") / 1048576:0.0} / {m.WritePerSec / 1048576:0.0} Mo/s");
                    }
                foreach (InstanceData i in e1["Energy"]!.Values)
                    if (i.InstanceName.EndsWith("_PKG")) Console.WriteLine($"processeur : {(i.RawValue - e0["Energy"]![i.InstanceName].RawValue) * 3.6e-9 / ((e1["Time"]![i.InstanceName].RawValue - e0["Time"]![i.InstanceName].RawValue) / 1000.0):0.0} / {watts} W");
                Console.WriteLine($"accès sur C: : {CounterSample.Calculate(l0["Avg. Disk sec/Transfer"]!["C:"].Sample, l1["Avg. Disk sec/Transfer"]!["C:"].Sample) * 1000:0.000} / {c1!.Value.AccessMs(c0!.Value):0.000} ms");
                (before, e0, l0, c0) = (after, e1, l1, c1);
            }
            File.Delete(file);
            Console.WriteLine("manette PlayStation branchée : " + (SonyPad.Present() ? "oui" : "non"));
            return 0;
        }
        if (part == "qui")
        {
            void Step(string name, Action a)
            {
                OutputDebugStringA("ETAPE " + name);
                a();
                OutputDebugStringA("FIN " + name + (Sound() ? "" : " : MEMOIRE ABIMEE"));
            }
            Step("disques", () => { var d = new DiskMonitor(); d.ReadActivity([0, 1]); d.ReadActivity([0, 1]); });
            Step("consommation du processeur", () => { var p = new PowerMonitor(); Call(p, "ReadCpu"); Call(p, "ReadCpu"); });
            Step("sonde des saccades", () => { using var s = new StutterProbe(false); for (int i = 0; i < 2; i++) { s.Sample(new HashSet<int> { me }, 10, 10, pidGame: me); Thread.Sleep(300); } });
            Step("carte graphique", () => { using var q = new PdhQuery(); q.Add(@"\GPU Engine(*)\Utilization Percentage"); q.Collect(); q.Collect(); });
            Step("manette", Pad);
            return 0;
        }
        // Tout en même temps, avec une mémoire contrôlée à chaque tour.
        var end = Stopwatch.StartNew(); int turns = 0; string? broken = null;
        void Loop(Action a) { while (broken == null && end.Elapsed.TotalSeconds < seconds) a(); }
        var jobs = new List<Task>
        {
            Task.Run(() => Loop(() => { var d = new DiskMonitor(); d.ReadActivity([0, 1]); d.ReadActivity([0, 1]); })),
            Task.Run(() => Loop(() => { var p = new PowerMonitor(); Call(p, "ReadCpu"); })),
            Task.Run(() => Loop(() => { using var s = new StutterProbe(false); s.Sample(new HashSet<int> { me }, 10, 10, pidGame: me); })),
            Task.Run(() => Loop(Pad)),
            Task.Run(() => Loop(() => { if (!Sound()) broken = "tour " + turns; turns++; Thread.Sleep(15); })),
        };
        Task.WaitAll(jobs.ToArray());
        Console.WriteLine($"{turns} contrôles de la mémoire, {(broken == null ? "aucun défaut" : "ABIMEE au " + broken)}");
        return broken == null ? 0 : 9;
    }
}
