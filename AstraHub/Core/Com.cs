using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>Appels directs aux objets COM de Windows (Direct3D), sans bibliothèque en plus.</summary>
internal static unsafe class Com
{
    /// <summary>Méthode d'un objet COM, par son rang dans sa table.</summary>
    public static void* Method(IntPtr instance, int rank) => (*(void***)instance)[rank];

    public static void Release(ref IntPtr instance)
    {
        if (instance == IntPtr.Zero) return;
        ((delegate* unmanaged<IntPtr, uint>)Method(instance, 2))(instance);
        instance = IntPtr.Zero;
    }

    public static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
}
