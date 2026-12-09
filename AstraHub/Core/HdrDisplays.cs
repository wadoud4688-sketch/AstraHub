using System.Runtime.InteropServices;
using System.Text;

namespace AstraHub.Core;

/// <summary>
/// Écran actif et son état HDR réel. <paramref name="Path"/> identifie l'écran de façon stable ; l'adaptateur et la source
/// changent d'un démarrage à l'autre. <paramref name="SdrWhite"/> : luminance du blanc SDR réglée dans Windows (nits).
/// <paramref name="WideSupported"/> / <paramref name="WideActive"/> : gestion automatique des couleurs en SDR (Windows 11 24H2
/// et suivants) possible / activée par l'utilisateur ; <paramref name="Target"/> : identifiant de l'écran pour la modifier.
/// <paramref name="Encoding"/> : codage du signal envoyé (0 RVB, 1 YCbCr 4:4:4, 2 YCbCr 4:2:2, 3 YCbCr 4:2:0, −1 inconnu) ;
/// <paramref name="Bits"/> : bits par couleur (0 inconnu).
/// </summary>
public record HdrDisplay(string Device, string Name, string Path, uint AdapterLow, int AdapterHigh, uint SourceId, bool Supported, bool Active, double SdrWhite,
    bool WideSupported = false, bool WideActive = false, byte[]? Target = null, int Encoding = -1, int Bits = 0);

/// <summary>Luminances et couleurs primaires annoncées par Windows aux jeux (DXGI) pour un écran.</summary>
public record HdrRange(double Min, double Peak, double FullFrame, float[] Red, float[] Green, float[] Blue, float[] White);

public static unsafe class HdrDisplays
{
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] byte[] paths, ref uint modeCount, [Out] byte[] modes, IntPtr topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] packet);

    private static byte[]? Query(int type, int size, byte[] adapter, uint id)
    {
        byte[] p = new byte[size];
        BitConverter.GetBytes(type).CopyTo(p, 0);
        BitConverter.GetBytes(size).CopyTo(p, 4);
        adapter.CopyTo(p, 8);
        BitConverter.GetBytes(id).CopyTo(p, 16);
        return DisplayConfigGetDeviceInfo(p) == 0 ? p : null;
    }

    private static string Text(byte[] p, int offset, int bytes) => Encoding.Unicode.GetString(p, offset, bytes).Split('\0')[0];

    /// <summary>Écrans actifs. L'état est lu dans Windows à chaque appel (HDR basculé par Win+Alt+B, un jeu, les Paramètres…).</summary>
    public static List<HdrDisplay> List()
    {
        var list = new List<HdrDisplay>();
        try
        {
            const uint activePaths = 2;   // QDC_ONLY_ACTIVE_PATHS
            if (GetDisplayConfigBufferSizes(activePaths, out uint paths, out uint modes) != 0 || paths == 0) return list;
            byte[] pb = new byte[paths * 72], mb = new byte[Math.Max(1, modes) * 64];
            if (QueryDisplayConfig(activePaths, ref paths, pb, ref modes, mb, IntPtr.Zero) != 0) return list;
            for (int i = 0; i < paths; i++)
            {
                int o = i * 72;
                byte[] source = pb[o..(o + 8)], target = pb[(o + 20)..(o + 28)];
                uint sourceId = BitConverter.ToUInt32(pb, o + 8), targetId = BitConverter.ToUInt32(pb, o + 28);
                var sn = Query(1, 84, source, sourceId);          // nom GDI (\\.\DISPLAY1)
                var tn = Query(2, 420, target, targetId);         // nom et chemin de l'écran
                if (sn == null || tn == null) continue;
                bool supported, active, wide = false, wideOn = false;
                int encoding = -1, depth = 0;
                // Windows 11 24H2 et suivants distinguent le vrai HDR de la gestion automatique des couleurs (SDR étendu).
                if (Query(15, 36, target, targetId) is byte[] v2)
                {
                    uint bits = BitConverter.ToUInt32(v2, 20), mode = BitConverter.ToUInt32(v2, 32);
                    supported = (bits & 0x10) != 0;
                    active = mode == 2;
                    wide = (bits & 0x40) != 0;      // wideColorSupported
                    wideOn = (bits & 0x80) != 0;    // wideColorUserEnabled (effectif en SDR)
                    encoding = (int)BitConverter.ToUInt32(v2, 24);
                    depth = (int)BitConverter.ToUInt32(v2, 28);
                }
                else if (Query(9, 32, target, targetId) is byte[] v1)
                {
                    uint value = BitConverter.ToUInt32(v1, 20);
                    supported = (value & 1) != 0;
                    active = (value & 2) != 0 && (value & 4) == 0;   // bit 2 : couleurs étendues forcées, sans HDR
                    encoding = (int)BitConverter.ToUInt32(v1, 24);
                    depth = (int)BitConverter.ToUInt32(v1, 28);
                }
                else continue;
                double white = Query(11, 24, target, targetId) is byte[] w ? BitConverter.ToUInt32(w, 20) * 80.0 / 1000 : 80;
                string name = Text(tn, 36, 128);
                list.Add(new HdrDisplay(Text(sn, 20, 64), name.Length > 0 ? name : "Écran", Text(tn, 164, 256),
                    BitConverter.ToUInt32(source, 0), BitConverter.ToInt32(source, 4), sourceId, supported, active, white < 40 ? 80 : white,
                    wide, wideOn, target.Concat(BitConverter.GetBytes(targetId)).ToArray(), encoding is >= 0 and <= 4 ? encoding : -1, depth is > 0 and <= 16 ? depth : 0));
            }
        }
        catch (Exception e) { Log.Error("État HDR des écrans", e); }
        return list;
    }

    /// <summary>Définition native (mode préféré annoncé par l'écran) de chaque écran actif, par nom GDI (\\.\DISPLAY1).</summary>
    public static Dictionary<string, (int Width, int Height)> PreferredModes()
    {
        var map = new Dictionary<string, (int Width, int Height)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            const uint activePaths = 2;   // QDC_ONLY_ACTIVE_PATHS
            if (GetDisplayConfigBufferSizes(activePaths, out uint paths, out uint modes) != 0 || paths == 0) return map;
            byte[] pb = new byte[paths * 72], mb = new byte[Math.Max(1, modes) * 64];
            if (QueryDisplayConfig(activePaths, ref paths, pb, ref modes, mb, IntPtr.Zero) != 0) return map;
            for (int i = 0; i < paths; i++)
            {
                int o = i * 72;
                byte[] source = pb[o..(o + 8)], target = pb[(o + 20)..(o + 28)];
                uint sourceId = BitConverter.ToUInt32(pb, o + 8), targetId = BitConverter.ToUInt32(pb, o + 28);
                // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_PREFERRED_MODE (3) : largeur et hauteur juste après l'en-tête.
                if (Query(1, 84, source, sourceId) is not byte[] sn || Query(3, 80, target, targetId) is not byte[] pm) continue;
                int w = BitConverter.ToInt32(pm, 20), h = BitConverter.ToInt32(pm, 24);
                if (w > 0 && h > 0) map[Text(sn, 20, 64)] = (w, h);
            }
        }
        catch (Exception e) { Log.Error("Définition native des écrans", e); }
        return map;
    }

    // ───────────── DXGI : ce que les jeux voient de l'écran ─────────────
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);

    private static IntPtr Slot(IntPtr obj, int index) => Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size);
    private static void Release(IntPtr obj) { if (obj != IntPtr.Zero) ((delegate* unmanaged<IntPtr, uint>)Slot(obj, 2))(obj); }

    /// <summary>Plage HDR de l'écran (IDXGIOutput6::GetDesc1), ou null.</summary>
    public static HdrRange? Range(string device)
    {
        Guid factoryId = new("770aae78-f26f-4dba-a829-253c83d1b387"), output6Id = new("068346e8-aaec-4b84-add7-137f513f77a1");
        if (CreateDXGIFactory1(ref factoryId, out IntPtr factory) < 0) return null;
        byte* d = stackalloc byte[256];
        try
        {
            for (uint a = 0; ; a++)
            {
                IntPtr adapter;
                if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(factory, 12))(factory, a, &adapter) < 0) return null;
                try
                {
                    for (uint o = 0; ; o++)
                    {
                        IntPtr output, output6;
                        if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(adapter, 7))(adapter, o, &output) < 0) break;
                        try
                        {
                            if (((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Slot(output, 0))(output, &output6Id, &output6) < 0) continue;
                            try
                            {
                                if (((delegate* unmanaged<IntPtr, byte*, int>)Slot(output6, 27))(output6, d) < 0) continue;
                                if (!new string((char*)d, 0, 32).Split('\0')[0].Equals(device, StringComparison.OrdinalIgnoreCase)) continue;
                                return new HdrRange(Float(d, 136), Float(d, 140), Float(d, 144), Pair(d, 104), Pair(d, 112), Pair(d, 120), Pair(d, 128));
                            }
                            finally { Release(output6); }
                        }
                        finally { Release(output); }
                    }
                }
                finally { Release(adapter); }
            }
        }
        finally { Release(factory); }
    }

    private static float Float(byte* d, int offset) => *(float*)(d + offset);
    private static float[] Pair(byte* d, int offset) => new[] { Float(d, offset), Float(d, offset + 4) };
}
