using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>Luminosité matérielle d'un moniteur, lue par DDC/CI.</summary>
public record MonitorBrightness(string Key, string Name, int Min, int Current, int Max);

/// <summary>Mode d'affichage actuel d'un écran et fréquence maximale disponible à cette définition.</summary>
public record DisplayMode(string Device, int Width, int Height, int Hz, int MaxHz);

/// <summary>
/// Accès aux écrans par les API Windows : table gamma (GDI), luminosité du moniteur (DDC/CI),
/// état HDR, fréquence d'affichage, accélération de la souris.
/// </summary>
public static class Screens
{
    // ───────────── Écrans actifs ─────────────
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DISPLAY_DEVICE info, uint flags);

    /// <summary>Noms GDI (\\.\DISPLAY1…) des écrans rattachés au bureau.</summary>
    public static List<string> ActiveDevices()
    {
        var list = new List<string>();
        for (uint i = 0; i < 32; i++)
        {
            var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
            if (!EnumDisplayDevicesW(null, i, ref d, 0)) break;
            if ((d.StateFlags & 1) != 0) list.Add(d.DeviceName);   // DISPLAY_DEVICE_ATTACHED_TO_DESKTOP
        }
        return list;
    }

    // ───────────── Table gamma ─────────────
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateDCW(string? driver, string device, string? output, IntPtr initData);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool GetDeviceGammaRamp(IntPtr hdc, [Out] ushort[] ramp);
    [DllImport("gdi32.dll")] private static extern bool SetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);

    /// <summary>Table gamma actuelle de l'écran : 3 × 256 valeurs (rouge, vert, bleu), ou null.</summary>
    public static ushort[]? GetRamp(string device)
    {
        IntPtr hdc = CreateDCW(null, device, null, IntPtr.Zero);
        if (hdc == IntPtr.Zero) return null;
        try
        {
            var ramp = new ushort[768];
            return GetDeviceGammaRamp(hdc, ramp) ? ramp : null;
        }
        finally { DeleteDC(hdc); }
    }

    public static bool SetRamp(string device, ushort[] ramp)
    {
        if (ramp.Length != 768) return false;
        IntPtr hdc = CreateDCW(null, device, null, IntPtr.Zero);
        if (hdc == IntPtr.Zero) return false;
        try { return SetDeviceGammaRamp(hdc, ramp); }
        finally { DeleteDC(hdc); }
    }

    // ───────────── Luminosité du moniteur (DDC/CI) ─────────────
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public int l, t, r, b, wl, wt, wr, wb;
        public int dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX info);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr monitor, uint value);

    private static void ForEachPhysicalMonitor(Action<string, string, IntPtr> action)
    {
        var handles = new List<IntPtr>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) => { handles.Add(h); return true; }, IntPtr.Zero);
        foreach (IntPtr hMonitor in handles)
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            string device = GetMonitorInfoW(hMonitor, ref info) ? info.szDevice : "?";
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0) continue;
            var monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors)) continue;
            try
            {
                for (int i = 0; i < monitors.Length; i++)
                    action($"{device}#{i}", monitors[i].Description, monitors[i].Handle);
            }
            finally { DestroyPhysicalMonitors(count, monitors); }
        }
    }

    /// <summary>Moniteurs qui répondent en DDC/CI, avec leur luminosité. Appel lent (plusieurs dizaines de ms par écran).</summary>
    public static List<MonitorBrightness> ReadBrightness()
    {
        var list = new List<MonitorBrightness>();
        try
        {
            ForEachPhysicalMonitor((key, name, handle) =>
            {
                if (GetMonitorBrightness(handle, out uint min, out uint cur, out uint max) && max > min)
                    list.Add(new MonitorBrightness(key, name, (int)min, (int)cur, (int)max));
            });
        }
        catch (Exception e) { Log.Error("DDC/CI lecture", e); }
        return list;
    }

    /// <summary>Règle la luminosité (valeur brute du moniteur) d'un moniteur précis ou de tous (key null).</summary>
    public static int SetBrightness(int value, string? key = null)
    {
        int done = 0;
        try
        {
            ForEachPhysicalMonitor((k, _, handle) =>
            {
                if (key != null && k != key) return;
                if (SetMonitorBrightness(handle, (uint)Math.Max(0, value))) done++;
            });
        }
        catch (Exception e) { Log.Error("DDC/CI écriture", e); }
        return done;
    }

    // ───────────── HDR ─────────────
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] byte[] paths, ref uint modeCount, [Out] byte[] modes, IntPtr topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo([In] byte[] packet);

    /// <summary>Identifiants (adaptateur + cible, 12 octets) des écrans actifs, pour les appels DisplayConfig.</summary>
    private static List<byte[]> ActiveTargets()
    {
        var list = new List<byte[]>();
        const uint activePaths = 2;   // QDC_ONLY_ACTIVE_PATHS
        if (GetDisplayConfigBufferSizes(activePaths, out uint paths, out uint modes) != 0 || paths == 0) return list;
        byte[] pathBuffer = new byte[paths * 72], modeBuffer = new byte[Math.Max(1, modes) * 64];
        if (QueryDisplayConfig(activePaths, ref paths, pathBuffer, ref modes, modeBuffer, IntPtr.Zero) != 0) return list;
        for (int i = 0; i < paths; i++)
        {
            byte[] id = new byte[12];
            Array.Copy(pathBuffer, i * 72 + 20, id, 0, 12);   // adapterId + id de la cible
            list.Add(id);
        }
        return list;
    }

    /// <summary>État HDR (« couleurs avancées » de Windows) : pris en charge / activé sur au moins un écran actif.</summary>
    public static (bool Supported, bool Enabled) GetHdr()
    {
        var displays = HdrDisplays.List();
        return (displays.Any(d => d.Supported), displays.Any(d => d.Active));
    }

    public static bool IsHdrActive() => GetHdr().Enabled;

    /// <summary>Active ou coupe le HDR de Windows sur les écrans qui le prennent en charge (l'écran clignote une seconde).</summary>
    public static bool SetHdr(bool enable)
    {
        bool done = false;
        try
        {
            foreach (byte[] target in ActiveTargets())
            {
                byte[] packet = new byte[24];                   // DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
                BitConverter.GetBytes(10).CopyTo(packet, 0);
                BitConverter.GetBytes(24).CopyTo(packet, 4);
                target.CopyTo(packet, 8);
                BitConverter.GetBytes(enable ? 1u : 0u).CopyTo(packet, 20);
                if (DisplayConfigSetDeviceInfo(packet) == 0) done = true;
            }
        }
        catch (Exception e) { Log.Error("Bascule HDR", e); }
        return done;
    }

    /// <summary>
    /// Gestion automatique des couleurs de Windows sur un écran en SDR (DISPLAYCONFIG_SET_WCG_STATE, Windows 11 24H2 et
    /// suivants) : sur un écran à large gamut, les couleurs sRGB des jeux et des applications sont affichées telles quelles
    /// au lieu d'être étirées. <paramref name="target"/> : <see cref="HdrDisplay.Target"/>.
    /// </summary>
    public static bool SetWideColor(byte[] target, bool enable)
    {
        try
        {
            byte[] packet = new byte[24];
            BitConverter.GetBytes(17).CopyTo(packet, 0);       // DISPLAYCONFIG_DEVICE_INFO_SET_WCG_STATE
            BitConverter.GetBytes(24).CopyTo(packet, 4);
            target.CopyTo(packet, 8);
            BitConverter.GetBytes(enable ? 1u : 0u).CopyTo(packet, 20);
            return DisplayConfigSetDeviceInfo(packet) == 0;
        }
        catch (Exception e) { Log.Error("Gestion automatique des couleurs", e); return false; }
    }

    // ───────────── Fréquence d'affichage ─────────────
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string device, int modeIndex, ref DEVMODE mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string device, ref DEVMODE mode, IntPtr hwnd, uint flags, IntPtr param);

    private static DEVMODE NewMode() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>() };

    /// <summary>Fréquence actuelle d'un écran (60 si Windows ne la donne pas).</summary>
    public static int CurrentHz(string device)
    {
        var mode = NewMode();
        return EnumDisplaySettingsW(device, -1 /*ENUM_CURRENT_SETTINGS*/, ref mode) && mode.dmDisplayFrequency > 1 ? mode.dmDisplayFrequency : 60;
    }

    public static DisplayMode? GetMode(string device)
    {
        var current = NewMode();
        if (!EnumDisplaySettingsW(device, -1 /*ENUM_CURRENT_SETTINGS*/, ref current)) return null;
        int max = current.dmDisplayFrequency;
        for (int i = 0; i < 4000; i++)
        {
            var m = NewMode();
            if (!EnumDisplaySettingsW(device, i, ref m)) break;
            if (m.dmPelsWidth == current.dmPelsWidth && m.dmPelsHeight == current.dmPelsHeight && m.dmBitsPerPel == current.dmBitsPerPel
                && m.dmDisplayFlags == current.dmDisplayFlags && m.dmDisplayFrequency > max)
                max = m.dmDisplayFrequency;
        }
        return new DisplayMode(device, current.dmPelsWidth, current.dmPelsHeight, current.dmDisplayFrequency, max);
    }

    /// <summary>Change la fréquence en gardant la définition actuelle. Le choix est enregistré par Windows.</summary>
    public static bool SetRefresh(string device, int hz)
    {
        var mode = NewMode();
        if (!EnumDisplaySettingsW(device, -1, ref mode)) return false;
        if (mode.dmDisplayFrequency == hz) return true;
        mode.dmDisplayFrequency = hz;
        mode.dmFields = 0x00040000 | 0x00080000 | 0x00100000 | 0x00400000;   // bits par pixel, largeur, hauteur, fréquence
        return ChangeDisplaySettingsExW(device, ref mode, IntPtr.Zero, 1 /*CDS_UPDATEREGISTRY*/, IntPtr.Zero) == 0;
    }

    // ───────────── Accélération de la souris ─────────────
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfoW(uint action, uint param, [In, Out] int[] value, uint winIni);

    /// <summary>Seuils et accélération du pointeur : { seuil 1, seuil 2, accélération } (0, 0, 0 = désactivée).</summary>
    public static int[]? GetMouse()
    {
        var v = new int[3];
        return SystemParametersInfoW(0x0003 /*SPI_GETMOUSE*/, 0, v, 0) ? v : null;
    }

    public static bool SetMouse(int[] value) =>
        value.Length == 3 && SystemParametersInfoW(0x0004 /*SPI_SETMOUSE*/, 0, value, 3 /*enregistrer + notifier*/);
}
