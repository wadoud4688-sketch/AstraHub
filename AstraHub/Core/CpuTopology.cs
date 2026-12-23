using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>Cœur physique : ses processeurs logiques (numéros de Windows) et sa classe (0 : économe sur un processeur hybride).</summary>
public sealed record CpuCore(int Index, int Efficiency, int[] Threads);

/// <summary>Cache d'un processeur, toutes unités de ce niveau comprises.</summary>
public sealed record CpuCache(int Level, long Size, int Count);

/// <summary>Cœurs, threads et caches du processeur, d'après Windows (GetLogicalProcessorInformationEx).</summary>
public static unsafe class CpuTopology
{
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buffer, ref uint length);

    private static readonly Lazy<(List<CpuCore> Cores, List<CpuCache> Caches)> Read = new(Load);

    public static IReadOnlyList<CpuCore> Cores => Read.Value.Cores;
    public static IReadOnlyList<CpuCache> Caches => Read.Value.Caches;

    /// <summary>Processeur hybride (cœurs performants et cœurs économes).</summary>
    public static bool Hybrid => Cores.Select(c => c.Efficiency).Distinct().Count() > 1;

    /// <summary>Compteurs de Windows : « groupe,numéro » → processeur logique ; −1 pour les totaux.</summary>
    internal static int Logical(ReadOnlySpan<char> instance)
    {
        int comma = instance.IndexOf(',');
        return comma > 0 && int.TryParse(instance[..comma], out int group) && int.TryParse(instance[(comma + 1)..], out int number) ? group * 64 + number : -1;
    }

    private static (List<CpuCore>, List<CpuCache>) Load()
    {
        var cores = new List<CpuCore>();
        var caches = new List<(int Level, long Size)>();
        const int all = 0xFFFF;
        uint length = 0;
        GetLogicalProcessorInformationEx(all, IntPtr.Zero, ref length);
        IntPtr buffer = length > 0 ? Marshal.AllocHGlobal((int)length) : IntPtr.Zero;
        try
        {
            if (buffer != IntPtr.Zero && GetLogicalProcessorInformationEx(all, buffer, ref length))
                for (uint offset = 0; offset + 8 <= length;)
                {
                    byte* p = (byte*)buffer + offset;
                    int relation = *(int*)p, size = *(int*)(p + 4);
                    if (size <= 0) break;
                    // RelationProcessorCore : EfficiencyClass (+9), nombre de groupes (+30), puis GROUP_AFFINITY { masque 64 bits, groupe }.
                    if (relation == 0)
                    {
                        var threads = new List<int>();
                        for (int g = 0; g < *(ushort*)(p + 30); g++)
                        {
                            ulong mask = *(ulong*)(p + 32 + g * 16);
                            int group = *(ushort*)(p + 40 + g * 16);
                            for (int bit = 0; bit < 64; bit++) if ((mask >> bit & 1) != 0) threads.Add(group * 64 + bit);
                        }
                        cores.Add(new CpuCore(cores.Count, p[9], threads.ToArray()));
                    }
                    // RelationCache : niveau (+8), taille (+12).
                    else if (relation == 2) caches.Add((p[8], *(uint*)(p + 12)));
                    offset += (uint)size;
                }
        }
        catch (Exception e) { Log.Error("Cœurs du processeur", e); }
        finally { Marshal.FreeHGlobal(buffer); }
        if (cores.Count == 0) cores.AddRange(Enumerable.Range(0, Environment.ProcessorCount).Select(i => new CpuCore(i, 0, [i])));
        return (cores, caches.GroupBy(c => c.Level).OrderBy(g => g.Key).Select(g => new CpuCache(g.Key, g.Sum(c => c.Size), g.Count())).ToList());
    }
}
