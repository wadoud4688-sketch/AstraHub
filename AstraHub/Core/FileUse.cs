using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AstraHub.Core;

/// <summary>Quels programmes tiennent un fichier (ouvert, ou chargé comme module) ? Windows le dit sans droit sur ces programmes.</summary>
internal static class FileUse
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationFile(SafeFileHandle file, out IoStatus status, IntPtr buffer, int length, int kind);
    [StructLayout(LayoutKind.Sequential)] private struct IoStatus { public IntPtr Status, Information; }

    /// <summary>Numéros des programmes, ou null si Windows n'a pas répondu.</summary>
    public static int[]? Pids(string path)
    {
        using var file = CreateFileW(path, 0x80 /*lire les attributs*/, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (file.IsInvalid) return null;
        const int size = 8192;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQueryInformationFile(file, out _, buffer, size, 47 /*FileProcessIdsUsingFileInformation*/) != 0) return null;
            var pids = new int[Math.Clamp(Marshal.ReadInt32(buffer), 0, (size - IntPtr.Size) / IntPtr.Size)];
            for (int i = 0; i < pids.Length; i++) pids[i] = (int)Marshal.ReadIntPtr(buffer, IntPtr.Size * (i + 1));
            return pids;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
