using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AstraHub.Core;

/// <summary>Batterie d'une souris sans fil : charge en %, en charge ou non.</summary>
public sealed record MousePower(string Name, int Percent, bool Charging)
{
    public bool Low => !Charging && Percent <= 15;
    public string Text => $"{Percent} %";
    public string Describe() => $"{Name} : batterie {Percent} %{(Charging ? ", en charge" : "")}";
}

/// <summary>
/// Batterie de la souris, relue toutes les 2 minutes hors du fil d'interface. Deux sources réelles, rien d'inventé :
/// 1. Souris Bluetooth : le pourcentage que Windows lit lui-même (celui des Paramètres), retrouvé en reliant la souris
///    (classe « Souris ») à son appareil Bluetooth par l'identifiant de conteneur.
/// 2. Souris MCHOSE (dongle 2,4 GHz ou câble) : la question « infos de l'appareil » du logiciel officiel, testée sur une
///    vraie souris. Seule cette question de lecture est envoyée, jamais un réglage.
/// Les souris d'autres marques en 2,4 GHz utilisent chacune leur propre protocole : sans protocole testé, rien n'est
/// affiché. L'usage HID standard « niveau de batterie » n'est pas lu : la collection souris est réservée par Windows et
/// les souris de jeu ne l'exposent presque jamais ailleurs.
/// </summary>
public static class MouseBattery
{
    public static MousePower? Current { get; private set; }
    /// <summary>Changement de souris ou de niveau (appelé sur le fil d'interface).</summary>
    public static event Action? Changed;
    /// <summary>Batterie qui vient de passer sous 15 % (une fois par descente).</summary>
    public static event Action<MousePower>? WentLow;

    private static System.Threading.Timer? _timer;
    private static System.Windows.Threading.Dispatcher? _ui;
    /// <summary>Souris déjà prévenue pour cette descente (null : aucune).</summary>
    private static string? _warned;
    private static int _reading;

    public static void Start()
    {
        if (_timer != null) return;
        _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _timer = new System.Threading.Timer(_ => Read(), null, 3000, 120_000);
    }

    public static void Refresh() => Task.Run(Read);

    private static void Read()
    {
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;
        try
        {
            MousePower? now = null;
            try { now = Bluetooth(); } catch (Exception ex) { Log.Error("Batterie de la souris (Bluetooth)", ex); }
            if (now == null) try { now = Mchose(); } catch (Exception ex) { Log.Error("Batterie de la souris (MCHOSE)", ex); }
            if (now == Current) return;
            _ui?.BeginInvoke(() =>
            {
                Current = now;
                Changed?.Invoke();
                if (ShouldWarn(ref _warned, now)) WentLow?.Invoke(now!);
            });
        }
        finally { _reading = 0; }
    }

    /// <summary>
    /// Une seule alerte par descente sous 15 % : une souris endormie ne répond plus (null) puis revient au même niveau,
    /// ce n'est pas une nouvelle descente (avant, l'alerte revenait à chaque réveil). Seules une recharge (en charge ou
    /// au-dessus de 20 %) ou une autre souris en ouvrent une nouvelle. <paramref name="warned"/> : souris déjà prévenue.
    /// </summary>
    public static bool ShouldWarn(ref string? warned, MousePower? now)
    {
        if (now is { Low: true } && warned != now.Name) { warned = now.Name; return true; }
        if (now != null && (now.Charging || now.Percent > 20)) warned = null;
        return false;
    }

    // ───── 1. Bluetooth : propriété de batterie lue par Windows ─────
    [StructLayout(LayoutKind.Sequential)] private struct DevPropKey { public Guid Fmtid; public uint Pid; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string filter, char[] buffer, int length, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out int devInst, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(int devInst, ref DevPropKey key, out int type, byte[]? buffer, ref int size, int flags);
    private static DevPropKey _batteryKey = new() { Fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Pid = 2 };
    private static DevPropKey _nameKey = new() { Fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };
    private static DevPropKey _containerKey = new() { Fmtid = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), Pid = 2 };
    private const string MouseClass = "{4d36e96f-e325-11ce-bfc1-08002be10318}";
    /// <summary>Conteneur du PC lui-même : les périphériques internes y sont tous rangés.</summary>
    private static readonly Guid PcContainer = new("00000000-0000-0000-FFFF-FFFFFFFFFFFF");

    private static string[] Devices(string filter, int flags)
    {
        if (CM_Get_Device_ID_List_SizeW(out int length, filter, flags) != 0 || length <= 1) return Array.Empty<string>();
        var buffer = new char[length];
        if (CM_Get_Device_ID_ListW(filter, buffer, length, flags) != 0) return Array.Empty<string>();
        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static byte[]? Property(int node, ref DevPropKey key)
    {
        int size = 0;
        CM_Get_DevNode_PropertyW(node, ref key, out _, null, ref size, 0);
        if (size <= 0) return null;
        var data = new byte[size];
        return CM_Get_DevNode_PropertyW(node, ref key, out _, data, ref size, 0) == 0 ? data : null;
    }

    private static Guid? Container(int node) => Property(node, ref _containerKey) is { Length: 16 } g ? new Guid(g) : null;

    private static MousePower? Bluetooth()
    {
        const int FilterEnumerator = 0x1, FilterPresent = 0x100, FilterClass = 0x200;
        var mice = new HashSet<Guid>();
        foreach (string id in Devices(MouseClass, FilterClass | FilterPresent))
            if (CM_Locate_DevNodeW(out int node, id, 0) == 0 && Container(node) is Guid c && c != PcContainer) mice.Add(c);
        if (mice.Count == 0) return null;
        foreach (string bus in new[] { "BTHLE", "BTHENUM" })
            foreach (string id in Devices(bus, FilterEnumerator | FilterPresent))
            {
                if (CM_Locate_DevNodeW(out int node, id, 0) != 0) continue;
                if (Container(node) is not Guid c || !mice.Contains(c)) continue;
                if (Property(node, ref _batteryKey) is not { Length: >= 1 } level || level[0] > 100) continue;
                string name = Property(node, ref _nameKey) is { } n ? System.Text.Encoding.Unicode.GetString(n).TrimEnd('\0') : "";
                return new MousePower(name.Length > 0 ? name : "Souris", level[0], false);
            }
        return null;
    }

    // ───── 2. MCHOSE : question « infos de l'appareil » (rapport 0x11, commande 0x06, octets inversés) ─────
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
    [DllImport("hid.dll")] private static extern int HidP_GetValueCaps(int type, byte[] caps, ref ushort length, IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetButtonCaps(int type, byte[] caps, ref ushort length, IntPtr data);
    [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] buffer, int length);
    [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_GetFeature(SafeFileHandle device, byte[] buffer, int length);
    [DllImport("hid.dll", CharSet = CharSet.Unicode)] private static extern bool HidD_GetProductString(SafeFileHandle device, char[] buffer, int length);
    [StructLayout(LayoutKind.Sequential)]
    private struct HidCaps { public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid cls, string? device, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string? device, char[] buffer, int length, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    private const byte InfoReport = 0x11, InfoCommand = 0x06;

    /// <summary>Identifiants des rapports « fonction » d'une collection HID (HidP_Feature = 2).</summary>
    private static HashSet<byte> FeatureIds(IntPtr pre)
    {
        var ids = new HashSet<byte>();
        var caps = new byte[72 * 256];
        ushort n = 256;
        if (HidP_GetValueCaps(2, caps, ref n, pre) == 0x110000) for (int i = 0; i < n; i++) ids.Add(caps[i * 72 + 2]);
        n = 256;
        if (HidP_GetButtonCaps(2, caps, ref n, pre) == 0x110000) for (int i = 0; i < n; i++) ids.Add(caps[i * 72 + 2]);
        return ids;
    }

    private static MousePower? Mchose()
    {
        HidD_GetHidGuid(out var hid);
        if (CM_Get_Device_Interface_List_SizeW(out int length, ref hid, null, 0) != 0 || length <= 1) return null;
        var buffer = new char[length];
        if (CM_Get_Device_Interface_ListW(ref hid, null, buffer, length, 0) != 0) return null;
        foreach (string path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!path.Contains("vid_5253", StringComparison.OrdinalIgnoreCase)) continue;
            // Collection du fabricant (page 0xFF00 et plus) qui accepte le rapport 0x11 : celle du logiciel officiel.
            HidCaps caps;
            using (var probe = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (probe.IsInvalid || !HidD_GetPreparsedData(probe, out var pre)) continue;
                try
                {
                    if (HidP_GetCaps(pre, out caps) != 0x110000 || caps.UsagePage < 0xFF00 || caps.FeatureLength < 21 || !FeatureIds(pre).Contains(InfoReport)) continue;
                }
                finally { HidD_FreePreparsedData(pre); }
            }
            if (Ask(path, caps) is { } power) return power;
        }
        return null;
    }

    private static MousePower? Ask(string path, HidCaps caps)
    {
        using var h = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (h.IsInvalid) return null;
        // La souris annonce sa réponse par un court rapport d'entrée : on l'attend (sans le décoder), puis on lit la réponse.
        using var stream = caps.InputLength > 0 ? new FileStream(h, FileAccess.Read, caps.InputLength, true) : null;
        var input = new byte[Math.Max(1, (int)caps.InputLength)];
        var pending = stream?.ReadAsync(input, 0, input.Length);
        var question = new byte[caps.FeatureLength];
        question[0] = InfoReport;
        question[1] = InfoCommand ^ 0xFF;
        for (int k = 2; k < 21; k++) question[k] = 0xFF;   // zéros, inversés
        if (!HidD_SetFeature(h, question, question.Length)) return null;
        try { pending?.Wait(600); } catch { }
        for (int tries = 0; tries < 6; tries++)
        {
            var r = new byte[caps.FeatureLength];
            r[0] = InfoReport;
            if (HidD_GetFeature(h, r, r.Length) && (r[1] ^ 0xFF) == InfoCommand)
            {
                // Données inversées : VID, PID, micrologiciel, mode, puis batterie (%) et charge.
                // (Le VID donné ici est celui de la souris, pas celui du dongle : 0x3837 sur la souris testée.)
                int battery = r[2 + 9] ^ 0xFF, charge = r[2 + 10] ^ 0xFF;
                if (battery is < 1 or > 100) return null;   // souris éteinte ou réponse vide : rien d'affiché
                var name = new char[128];
                string product = HidD_GetProductString(h, name, name.Length * 2) ? new string(name).TrimEnd('\0').Trim() : "";
                return new MousePower(product.Length > 0 ? product : "Souris MCHOSE", battery, charge == 1);
            }
            Thread.Sleep(80);
        }
        return null;
    }
}
