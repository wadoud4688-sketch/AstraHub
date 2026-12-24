using System.Runtime.InteropServices;
using Windows.Gaming.Input;
using WinPad = Windows.Gaming.Input.Gamepad;
using Windows.System.Power;

namespace AstraHub.Core;

/// <summary>État de la batterie d'une manette.</summary>
/// <param name="Percent">Charge en %, quand Windows la donne précisément (manettes Xbox récentes).</param>
/// <param name="Level">Sinon, niveau approché de XInput : 0 vide, 1 bas, 2 moyen, 3 plein.</param>
public sealed record PadPower(string Name, int? Percent, int Level, bool Charging, bool Wired)
{
    public bool Low => !Wired && !Charging && (Percent is int p ? p <= 15 : Level <= 1);

    /// <summary>Remplissage de l'icône, de 0 à 1.</summary>
    public double Fill => Wired ? 1 : Percent is int p ? p / 100.0 : Level switch { 0 => 0.05, 1 => 0.25, 2 => 0.6, _ => 1 };

    public string Text => Wired ? "branchée" : Percent is int p ? $"{p} %" : Level switch { 0 => "vide", 1 => "faible", 2 => "moyenne", _ => "pleine" };

    public string Describe() => Wired ? $"{Name} : branchée par câble"
        : $"{Name} : batterie {Text}{(Charging ? ", en charge" : "")}";
}

/// <summary>
/// Batterie de la manette, relue toutes les 20 s hors du fil d'interface (et dès qu'une manette arrive ou part).
/// Manettes Xbox : pourcentage précis donné par Windows (Bluetooth ou adaptateur sans fil). DualSense et DualShock 4 :
/// lus dans les rapports que la manette envoie (USB ; Bluetooth quand elle est déjà en mode complet, avec Steam par
/// exemple). Sinon, niveau approché en 4 crans de XInput. Une manette qui ne donne rien (la plupart des manettes
/// génériques, une manette Sony réservée par DS4Windows en mode exclusif) n'affiche rien : aucune valeur n'est inventée.
/// </summary>
public static class PadBattery
{
    [StructLayout(LayoutKind.Sequential)] private struct XBattery { public byte Type, Level; }
    [DllImport("xinput1_4.dll")] private static extern int XInputGetBatteryInformation(int index, byte devType, out XBattery info);
    [StructLayout(LayoutKind.Sequential)]
    private struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern int XInputGetState(int index, out XState state);

    /// <summary>Manette connectée, ou null.</summary>
    public static PadPower? Current { get; private set; }
    /// <summary>Changement de manette ou de niveau (appelé sur le fil d'interface).</summary>
    public static event Action? Changed;
    /// <summary>Batterie qui vient de passer sous 15 % (une fois par descente).</summary>
    public static event Action<PadPower>? WentLow;

    private static System.Threading.Timer? _timer;
    private static System.Windows.Threading.Dispatcher? _ui;
    /// <summary>Manette déjà prévenue pour cette descente (null : aucune).</summary>
    private static string? _warned;
    private static bool _noXInput;
    private static int _reading;

    public static void Start()
    {
        if (_timer != null) return;
        _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        try
        {
            // S'abonner fait aussi démarrer le suivi des manettes par Windows (la liste se remplit peu après).
            WinPad.GamepadAdded += (_, _) => Refresh();
            WinPad.GamepadRemoved += (_, _) => Refresh();
            RawGameController.RawGameControllerAdded += (_, _) => Refresh();
            RawGameController.RawGameControllerRemoved += (_, _) => Refresh();
        }
        catch (Exception ex) { Log.Error("Batterie de la manette", ex); }
        _timer = new System.Threading.Timer(_ => Read(), null, 1500, 20000);
    }

    /// <summary>Relecture immédiate (hors du fil d'interface).</summary>
    public static void Refresh() => Task.Run(Read);

    private static void Read()
    {
        if (Interlocked.Exchange(ref _reading, 1) == 1) return;
        try
        {
            var now = Probe();
            if (now == Current) return;
            _ui?.BeginInvoke(() =>
            {
                Current = now;
                Changed?.Invoke();
                if (ShouldWarn(ref _warned, now)) WentLow?.Invoke(now!);
            });
        }
        catch (Exception ex) { Log.Error("Batterie de la manette", ex); }
        finally { _reading = 0; }
    }

    /// <summary>
    /// Une seule alerte par descente : une manette éteinte (mise en veille après un temps sans jouer) puis rallumée au
    /// même niveau n'est pas une nouvelle descente (avant, l'alerte revenait à chaque rallumage). Seules une recharge
    /// (câble, en charge, au-dessus de 20 % ou niveau moyen) ou une autre manette en ouvrent une nouvelle.
    /// </summary>
    public static bool ShouldWarn(ref string? warned, PadPower? now)
    {
        if (now is { Low: true } && warned != now.Name) { warned = now.Name; return true; }
        if (now != null && (now.Charging || now.Wired || (now.Percent is int p ? p > 20 : now.Level >= 2))) warned = null;
        return false;
    }

    private static PadPower? Probe()
    {
        // 1. Manette Bluetooth : le pourcentage que montrent les Paramètres de Windows. Le rapport de batterie de la
        // manette donne, en Bluetooth, une valeur sur une autre échelle (« 100 sur 1000 » pour une manette pleine).
        try
        {
            foreach (var pad in WinPad.Gamepads)
            {
                if (!pad.IsWireless) continue;
                var report = pad.TryGetBatteryReport();
                if (report?.Status == BatteryStatus.NotPresent) continue;
                if (BluetoothPercent() is int bt) return Of("Manette Xbox", bt, report?.Status == BatteryStatus.Charging);
            }
        }
        catch { }
        // 2. DualSense, DualShock 4 : batterie lue dans les rapports de la manette.
        try { if (SonyPad() is { } sony) return sony; }
        catch (Exception ex) { Log.Error("Batterie de la manette Sony", ex); }
        // 3. Windows : rapport de batterie de la manette (adaptateur sans fil Xbox, câble).
        try
        {
            foreach (var pad in WinPad.Gamepads)
                if (FromReport(pad.TryGetBatteryReport(), "Manette Xbox", pad.IsWireless) is { } p) return p;
            foreach (var raw in RawGameController.RawGameControllers)
                if (FromReport(raw.TryGetBatteryReport(), string.IsNullOrWhiteSpace(raw.DisplayName) ? "Manette" : raw.DisplayName, raw.IsWireless) is { } p) return p;
        }
        catch { }
        // 4. XInput : niveau en 4 crans.
        if (_noXInput) return null;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                if (XInputGetState(i, out _) != 0 || XInputGetBatteryInformation(i, 0, out var b) != 0) continue;
                // 0 : déconnectée ; 0xFF : inconnu (manettes virtuelles, DS4Windows…) — rien d'affiché.
                if (b.Type == 0 || b.Type == 0xFF) continue;
                return new PadPower("Manette", null, Math.Min((int)b.Level, 3), false, b.Type == 1);
            }
        }
        catch (DllNotFoundException) { _noXInput = true; }
        catch (EntryPointNotFoundException) { _noXInput = true; }
        return null;
    }

    // ───── Batterie Bluetooth (propriété de périphérique lue par Windows, celle des Paramètres) ─────
    [StructLayout(LayoutKind.Sequential)] private struct DevPropKey { public Guid Fmtid; public uint Pid; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string filter, char[] buffer, int length, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out int devInst, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_DevNode_PropertyW(int devInst, ref DevPropKey key, out int type, byte[]? buffer, ref int size, int flags);
    private static DevPropKey _batteryKey = new() { Fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Pid = 2 };
    private static DevPropKey _nameKey = new() { Fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };

    private static DevPropKey _connectedKey = new() { Fmtid = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), Pid = 15 };

    /// <summary>Charge en % d'une manette Bluetooth appairée, telle que Windows l'affiche, ou null.</summary>
    private static int? BluetoothPercent()
    {
        foreach (var (_, node, name) in BluetoothNodes())
            if (System.Text.RegularExpressions.Regex.IsMatch(name, "controller|manette|gamepad", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                && Property(node, ref _batteryKey) is { Length: >= 1 } level && level[0] <= 100) return level[0];
        return null;
    }

    /// <summary>
    /// Manette Xbox reliée en Bluetooth en ce moment. Une manette appairée mais éteinte reste dans la liste de Windows :
    /// c'est la propriété « connecté » de l'appareil qui compte.
    /// </summary>
    internal static bool XboxOverBluetooth()
    {
        foreach (var (id, node, name) in BluetoothNodes())
            if (XboxDevice(id, name) && Property(node, ref _connectedKey) is { Length: >= 1 } on && on[0] != 0) return true;
        return false;
    }

    /// <summary>L'appareil lui-même (« BTHLE\DEV_… »), pas un de ses services.</summary>
    internal static bool XboxDevice(string id, string name) => id.Contains(@"\DEV_", StringComparison.OrdinalIgnoreCase)
        && name.StartsWith("Xbox", StringComparison.OrdinalIgnoreCase) && name.Contains("Controller", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(string Id, int Node, string Name)> BluetoothNodes()
    {
        foreach (string bus in new[] { "BTHLE", "BTHENUM" })
        {
            const int FilterEnumerator = 0x1, FilterPresent = 0x100;
            if (CM_Get_Device_ID_List_SizeW(out int length, bus, FilterEnumerator | FilterPresent) != 0 || length <= 1) continue;
            var buffer = new char[length];
            if (CM_Get_Device_ID_ListW(bus, buffer, length, FilterEnumerator | FilterPresent) != 0) continue;
            foreach (string id in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (CM_Locate_DevNodeW(out int node, id, 0) != 0) continue;
                yield return (id, node, Property(node, ref _nameKey) is { } n ? System.Text.Encoding.Unicode.GetString(n).TrimEnd('\0') : "");
            }
        }
    }

    private static byte[]? Property(int node, ref DevPropKey key)
    {
        int size = 0;
        CM_Get_DevNode_PropertyW(node, ref key, out _, null, ref size, 0);
        if (size <= 0) return null;
        var data = new byte[size];
        return CM_Get_DevNode_PropertyW(node, ref key, out _, data, ref size, 0) == 0 ? data : null;
    }

    private static PadPower? FromReport(Windows.Devices.Power.BatteryReport? report, string name, bool wireless)
    {
        if (report == null || report.Status == BatteryStatus.NotPresent) return wireless || report == null ? null : new PadPower(name, null, 3, false, true);
        int? full = report.FullChargeCapacityInMilliwattHours, left = report.RemainingCapacityInMilliwattHours;
        if (full is not > 0 || left is null) return null;
        int percent = (int)Math.Round(Math.Clamp(left.Value * 100.0 / full.Value, 0, 100));
        bool charging = report.Status == BatteryStatus.Charging;
        return Of(name, percent, charging);
    }

    private static PadPower Of(string name, int percent, bool charging) =>
        new(name, percent, percent <= 5 ? 0 : percent <= 15 ? 1 : percent <= 60 ? 2 : 3, charging, false);

    // ───── Manettes Sony : batterie lue dans les rapports d'entrée HID (lecture seule, rien n'est envoyé à la manette) ─────
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(Microsoft.Win32.SafeHandles.SafeFileHandle device, out IntPtr data);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
    [StructLayout(LayoutKind.Sequential)]
    private struct HidCaps { public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid cls, string? device, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string? device, char[] buffer, int length, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    /// <summary>Première DualSense / DualShock 4 dont la batterie se lit, ou null.</summary>
    private static PadPower? SonyPad()
    {
        HidD_GetHidGuid(out var hid);
        if (CM_Get_Device_Interface_List_SizeW(out int length, ref hid, null, 0) != 0 || length <= 1) return null;
        var buffer = new char[length];
        if (CM_Get_Device_Interface_ListW(ref hid, null, buffer, length, 0) != 0) return null;
        foreach (string path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // USB : « vid_054c&pid_0ce6 » ; Bluetooth : « vid&0002054c_pid&0ce6 ».
            var m = System.Text.RegularExpressions.Regex.Match(path, "vid(?:_|&0002)054c[_&]pid[_&]([0-9a-f]{4})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            string pid = m.Groups[1].Value.ToLowerInvariant();
            string? name = pid switch { "0ce6" => "DualSense", "0df2" => "DualSense Edge", "05c4" or "09cc" or "0ba0" => "DualShock 4", _ => null };
            if (name == null) continue;
            bool bluetooth = path.Contains("00001124-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase);
            // Lecture partagée : la manette reste utilisable par les jeux, Steam, etc. Refusée si un logiciel se la réserve.
            var handle = CreateFileW(path, 0x80000000 /*lecture*/, 3, IntPtr.Zero, 3, 0x40000000 /*asynchrone*/, IntPtr.Zero);
            if (handle.IsInvalid) { handle.Dispose(); continue; }
            using var stream = new FileStream(handle, FileAccess.Read, 0, true);
            int size = 0;
            if (HidD_GetPreparsedData(handle, out var pre))
                try { if (HidP_GetCaps(pre, out var caps) == 0x110000) size = caps.InputLength; }
                finally { HidD_FreePreparsedData(pre); }
            if (size < 16) continue;
            var report = new byte[size];
            for (int tries = 0; tries < 3; tries++)
            {
                int n;
                using (var timeout = new CancellationTokenSource(400))
                    try { n = stream.ReadAsync(report, 0, size, timeout.Token).GetAwaiter().GetResult(); }
                    catch (OperationCanceledException) { break; }   // la manette n'envoie rien (en veille, débranchée…)
                if (n <= 0) break;
                if (FromSony(report, n, name, bluetooth) is { } pad) return pad;
            }
        }
        return null;
    }

    /// <summary>
    /// Batterie dans un rapport d'entrée Sony (mêmes positions que le pilote Linux hid-playstation). Bluetooth en mode
    /// simple (rapport 0x01, avant que Steam ou un jeu ne passe la manette en mode complet) : pas de batterie, null.
    /// </summary>
    internal static PadPower? FromSony(byte[] r, int n, string name, bool bluetooth)
    {
        if (name.StartsWith("DualSense"))
        {
            int at = !bluetooth && r[0] == 0x01 ? 53 : bluetooth && r[0] == 0x31 ? 54 : -1;
            if (at < 0 || n <= at) return null;
            int level = r[at] & 0x0F;
            return (r[at] >> 4) switch
            {
                0 => Of(name, Math.Min(level * 10 + 5, 100), false),   // sur batterie
                1 => Of(name, Math.Min(level * 10 + 5, 100), true),    // en charge
                2 => Of(name, 100, false),                             // chargée
                _ => null,                                             // erreur de charge ou de température
            };
        }
        int ds = !bluetooth && r[0] == 0x01 ? 30 : bluetooth && r[0] == 0x11 ? 32 : -1;
        if (ds < 0 || n <= ds) return null;
        if (!bluetooth && r[1] == 0 && r[2] == 0 && r[3] == 0 && r[4] == 0) return null;   // adaptateur sans fil, sans manette
        int b = r[ds] & 0x0F;
        if ((r[ds] & 0x10) != 0)   // câble branché
            return b < 10 ? Of(name, b * 10 + 5, true) : b == 10 ? Of(name, 100, false) : null;
        return Of(name, Math.Min(b * 10 + 5, 100), false);
    }
}
