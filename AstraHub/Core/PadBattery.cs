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
/// Manettes Xbox : pourcentage précis donné par Windows (Bluetooth ou adaptateur sans fil). Sinon, niveau approché en
/// 4 crans de XInput. Une manette qui ne donne rien à Windows (DualSense en direct, la plupart des manettes génériques)
/// n'affiche rien : aucune valeur n'est inventée.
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
    private static bool _warned, _noXInput;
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
                if (now is { Low: true } && !_warned) { _warned = true; WentLow?.Invoke(now); }
                else if (now == null || now.Charging || now.Wired || (now.Percent is int p ? p > 20 : now.Level >= 2)) _warned = false;
            });
        }
        catch (Exception ex) { Log.Error("Batterie de la manette", ex); }
        finally { _reading = 0; }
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
                if (BluetoothPercent() is int bt)
                    return new PadPower("Manette Xbox", bt, bt <= 5 ? 0 : bt <= 15 ? 1 : bt <= 60 ? 2 : 3, report?.Status == BatteryStatus.Charging, false);
            }
        }
        catch { }
        // 2. Windows : rapport de batterie de la manette (adaptateur sans fil Xbox, câble).
        try
        {
            foreach (var pad in WinPad.Gamepads)
                if (FromReport(pad.TryGetBatteryReport(), "Manette Xbox", pad.IsWireless) is { } p) return p;
            foreach (var raw in RawGameController.RawGameControllers)
                if (FromReport(raw.TryGetBatteryReport(), string.IsNullOrWhiteSpace(raw.DisplayName) ? "Manette" : raw.DisplayName, raw.IsWireless) is { } p) return p;
        }
        catch { }
        // 3. XInput : niveau en 4 crans.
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

    /// <summary>Charge en % d'une manette Bluetooth appairée, telle que Windows l'affiche, ou null.</summary>
    private static int? BluetoothPercent()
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
                string name = Property(node, ref _nameKey) is { } n ? System.Text.Encoding.Unicode.GetString(n).TrimEnd('\0') : "";
                if (!System.Text.RegularExpressions.Regex.IsMatch(name, "controller|manette|gamepad", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                if (Property(node, ref _batteryKey) is { Length: >= 1 } level && level[0] <= 100) return level[0];
            }
        }
        return null;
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
        return new PadPower(name, percent, percent <= 5 ? 0 : percent <= 15 ? 1 : percent <= 60 ? 2 : 3, charging, false);
    }
}
