using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>Un programme en cours, d'après Windows : temps processeur (100 ns), mémoire privée et transferts cumulés (octets).</summary>
internal readonly record struct ProcessRow(int Pid, string Name, long Cpu, long PrivateBytes, long Transferred, int Threads, int Handles);

/// <summary>Tous les programmes en une seule lecture (SystemProcessInformation, x64), sans en ouvrir aucun.</summary>
internal sealed unsafe class ProcessTable : IDisposable
{
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

    private IntPtr _buffer;
    private int _size;
    private Dictionary<int, string> _names = new(), _nextNames = new();

    public void Read(List<ProcessRow> rows)
    {
        rows.Clear();
        if (_buffer == IntPtr.Zero) _buffer = Marshal.AllocHGlobal(_size = 1 << 20);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int status = NtQuerySystemInformation(5, _buffer, _size, out int needed);
            if (status == unchecked((int)0xC0000004))   // tampon trop petit
            {
                Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
                _size = Math.Max(needed, _size) + (256 << 10);
                _buffer = Marshal.AllocHGlobal(_size);
                continue;
            }
            if (status != 0) return;
            _nextNames.Clear();
            for (int offset = 0; offset + 0x100 <= _size;)
            {
                byte* p = (byte*)_buffer + offset;
                int pid = (int)*(long*)(p + 0x50);
                int length = *(ushort*)(p + 0x38);
                char* text = *(char**)(p + 0x40);
                string name = pid == 0 ? "Idle" : "System";
                if (pid != 0 && length > 0 && text != null)
                {
                    var span = new ReadOnlySpan<char>(text, length / 2);
                    name = _names.TryGetValue(pid, out var known) && span.SequenceEqual(known) ? known : span.ToString();
                }
                _nextNames[pid] = name;
                rows.Add(new ProcessRow(pid, name, *(long*)(p + 0x28) + *(long*)(p + 0x30), *(long*)(p + 0x08),
                    *(long*)(p + 0xE8) + *(long*)(p + 0xF0), *(int*)(p + 0x04), *(int*)(p + 0x60)));
                int next = *(int*)p;
                if (next == 0) break;
                offset += next;
            }
            (_names, _nextNames) = (_nextNames, _names);
            return;
        }
    }

    public void Dispose()
    {
        Marshal.FreeHGlobal(_buffer);
        _buffer = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    ~ProcessTable() => Dispose();
}
