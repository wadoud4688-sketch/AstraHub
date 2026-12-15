using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AstraHub.Core;

public enum PadKind { DualSense, DualShock4, Xbox }

/// <summary>Manette branchée : type, numéro parmi celles du même type (XInput : emplacement 0 à 3), identifiants USB.</summary>
public sealed record PadInfo(PadKind Kind, int Slot, ushort Vendor, ushort Product)
{
    public string Name => Kind switch { PadKind.DualSense => "DualSense", PadKind.DualShock4 => "DualShock 4", _ => "manette Xbox" };
}

/// <summary>
/// Manettes visibles des jeux et des émulateurs, en lecture seule (rien n'est envoyé aux manettes) :
/// DualSense et DualShock 4 par leurs interfaces HID présentes (USB ou Bluetooth), Xbox et compatibles par XInput
/// (DS4Windows, DSX et Steam Input s'y présentent comme une manette Xbox 360). Une manette cachée par HidHide n'apparaît
/// pas, exactement comme pour l'émulateur.
/// </summary>
public static class Controllers
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern int XInputGetState(int index, out XState state);
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid cls, string? device, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string? device, char[] buffer, int length, int flags);

    public static List<PadInfo> Connected()
    {
        var list = new List<PadInfo>();
        // Ouverte comme le font les émulateurs (hidapi, SDL) : une manette cachée par HidHide (DSX, DS4Windows) refuse
        // l'ouverture et n'existe donc pas pour eux, même si Windows la liste toujours.
        try { list.AddRange(Sony(HidPaths().Where(CanOpen))); } catch { }
        try
        {
            for (int i = 0; i < 4; i++)
                if (XInputGetState(i, out _) == 0) list.Add(new PadInfo(PadKind.Xbox, i, 0x045E, 0x028E));
        }
        catch { }   // xinput1_4.dll absent
        return list;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    /// <summary>Ouverture sans droit de lecture ni d'écriture (rien n'est envoyé à la manette), comme hidapi pour lister.</summary>
    private static bool CanOpen(string path)
    {
        if (!Regex.IsMatch(path, "054c", RegexOptions.IgnoreCase)) return false;
        using var h = CreateFileW(path, 0, 3 /*partage lecture + écriture*/, IntPtr.Zero, 3 /*existant*/, 0, IntPtr.Zero);
        return !h.IsInvalid;
    }

    private static IEnumerable<string> HidPaths()
    {
        HidD_GetHidGuid(out var hid);
        if (CM_Get_Device_Interface_List_SizeW(out int length, ref hid, null, 0) != 0 || length <= 1) return Array.Empty<string>();
        var buffer = new char[length];
        if (CM_Get_Device_Interface_ListW(ref hid, null, buffer, length, 0) != 0) return Array.Empty<string>();
        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>DualSense / DualShock 4 parmi des chemins d'interfaces HID (USB « vid_054c&amp;pid_0ce6 », Bluetooth « vid&amp;0002054c_pid&amp;0ce6 »).</summary>
    public static List<PadInfo> Sony(IEnumerable<string> paths)
    {
        var list = new List<PadInfo>();
        foreach (string path in paths)
        {
            var m = Regex.Match(path, "vid(?:_|&0002)054c[_&]pid[_&]([0-9a-f]{4})", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            ushort pid = Convert.ToUInt16(m.Groups[1].Value, 16);
            PadKind? kind = pid switch { 0x0CE6 or 0x0DF2 => PadKind.DualSense, 0x05C4 or 0x09CC or 0x0BA0 => PadKind.DualShock4, _ => null };
            if (kind is not PadKind k) continue;
            list.Add(new PadInfo(k, list.Count(p => p.Kind == k), 0x054C, pid));
        }
        return list;
    }
}
