using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// Sonde facultative, exclusivement sur le processus de test 64 bits.
internal static class WpfMemory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Region
    {
        public nint Address, Allocation;
        public uint Protection, PartitionAndPadding;
        public nuint Size;
        public uint State, Access, Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Page { public nint Address; public nuint Flags; }

    [DllImport("kernel32.dll")]
    private static extern nuint VirtualQuery(nint address, out Region region, nuint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetModuleFileName(nint module, StringBuilder path, int size);
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool QueryWorkingSetEx(nint process, [In, Out] Page[] pages, int bytes);

    private static readonly Page[] Buffer = new Page[4096];

    internal static void Snapshot(string stage)
    {
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException();
        // Hors de la période chronométrée. Réduire les écarts dus aux objets déjà morts.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long gc = GC.GetGCMemoryInfo().TotalCommittedBytes;
        using var proc = Process.GetCurrentProcess();
        var path = new StringBuilder(512);
        long images = 0, mapped = 0, priv = 0, exclusive = 0, amd = 0, wpf = 0;
        long page = Environment.SystemPageSize;
        nint module = 0;
        string name = "";
        for (nint pos = 0; VirtualQuery(pos, out var r, (nuint)Marshal.SizeOf<Region>()) != 0;)
        {
            pos = checked(r.Address + (nint)r.Size);
            if (r.State != 0x1000) continue; // MEM_COMMIT
            long resident = 0;
            for (long offset = 0; offset < (long)r.Size;)
            {
                int count = (int)Math.Min(Buffer.Length, ((long)r.Size - offset) / page);
                for (int i = 0; i < count; i++, offset += page)
                    Buffer[i].Address = r.Address + (nint)offset;
                if (!QueryWorkingSetEx(proc.Handle, Buffer, count * Marshal.SizeOf<Page>()))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                for (int i = 0; i < count; i++)
                {
                    var flags = Buffer[i].Flags;
                    if ((flags & 1) == 0) continue;
                    resident += page;
                    // PSAPI_WORKING_SET_EX_BLOCK.Shared suit Valid, ShareCount et Win32Protection.
                    if ((flags & (1u << 15)) == 0) exclusive += page;
                }
            }
            if (r.Type == 0x20000) priv += resident;
            else if (r.Type == 0x40000) mapped += resident;
            else if (r.Type == 0x1000000)
            {
                images += resident;
                if (r.Allocation != module)
                {
                    module = r.Allocation;
                    name = GetModuleFileName(module, path, path.Capacity) == 0 ? "" :
                        System.IO.Path.GetFileName(path.ToString()).ToLowerInvariant();
                }
                if (name.StartsWith("amd") || name.StartsWith("ati")) amd += resident;
                if (name.StartsWith("wpfgfx") || name.StartsWith("presentation") || name.StartsWith("windowsbase")) wpf += resident;
            }
        }
        const double m = 1048576d;
        Console.WriteLine($"{stage} Mio | résident {proc.WorkingSet64/m:F1} | non partageable {exclusive/m:F1} | MEM_PRIVATE {priv/m:F1} | mappé {mapped/m:F1} | modules {images/m:F1} (WPF {wpf/m:F1}, AMD {amd/m:F1}) | privé engagé {proc.PrivateMemorySize64/m:F1} | GC engagé {gc/m:F1}");
    }
}
