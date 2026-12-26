using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Une manette PlayStation est-elle branchée ? Demandé à Windows sans rien ouvrir. L'interface joystick, un ancien module de
/// Windows chargé dans AstraHub, n'est appelée que si c'est le cas : le plantage du 24/12 a été relevé dedans, sans manette lue.
/// </summary>
internal static unsafe class SonyPad
{
    [StructLayout(LayoutKind.Sequential)] private struct Device { public IntPtr Handle; public uint Type; }
    [DllImport("user32.dll")] private static extern uint GetRawInputDeviceList(Device* list, ref uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, void* data, ref uint size);

    public static bool Present()
    {
        uint count = 0;
        if (GetRawInputDeviceList(null, ref count, (uint)sizeof(Device)) != 0 || count == 0) return false;
        count += 8;   // un appareil peut arriver entre les deux appels
        var devices = new Device[count];
        uint got;
        fixed (Device* p = devices) got = GetRawInputDeviceList(p, ref count, (uint)sizeof(Device));
        if (got == uint.MaxValue) return true;   // la liste a encore grandi : on laisse la recherche se faire
        uint* info = stackalloc uint[8];         // RID_DEVICE_INFO : taille, type, fabricant, produit, version, page et usage
        for (int i = 0; i < got; i++)
        {
            if (devices[i].Type != 2 /*HID*/) continue;
            uint size = 32;
            info[0] = 32;
            if (GetRawInputDeviceInfoW(devices[i].Handle, 0x2000000B /*RIDI_DEVICEINFO*/, info, ref size) is 0 or uint.MaxValue) continue;
            if (info[2] == 0x054C && (info[5] & 0xFFFF) == 1 && info[5] >> 16 is 4 or 5) return true;
        }
        return false;
    }
}

/// <summary>
/// Manette : Xbox et compatibles par XInput (DS4Windows, DSX et Steam Input se présentent ainsi), sinon DualShock 4 /
/// DualSense en direct par l'interface joystick de Windows. Les directions maintenues se répètent.
/// </summary>
public sealed class Gamepad
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern int XInputGetState(int index, out XState state);

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfo { public int Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2; }
    [DllImport("winmm.dll")] private static extern int joyGetPosEx(int id, ref JoyInfo info);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int joyGetDevCapsW(IntPtr id, byte[] caps, int size);
    [DllImport("winmm.dll")] private static extern int joyConfigChanged(int flags);

    public event Action<Pad>? Pressed;
    /// <summary>Stick droit, de -1 à 1 (zone morte retirée).</summary>
    public double RightX { get; private set; }
    public double RightY { get; private set; }
    /// <summary>« xbox », « playstation », ou vide sans manette.</summary>
    public string Kind { get; private set; } = "";
    public event Action? KindChanged;

    private volatile int _xinput = -1, _joy = -1;
    private long _nextSearch, _nextJoyRefresh;
    private int _searching;
    private readonly PadInput _input = new();
    private bool _noXInput;

    private static double Dead(double v) => Math.Abs(v) < 0.18 ? 0 : (v - Math.Sign(v) * 0.18) / 0.82;

    /// <summary>À appeler à chaque image. Sans <paramref name="listen"/> (AstraHub derrière un jeu), rien n'est transmis.</summary>
    public void Poll(bool listen)
    {
        long now = Environment.TickCount64;
        // Recherche d'une manette hors du fil d'interface : la relecture des manettes de Windows peut prendre du temps.
        if (_xinput < 0 && _joy < 0 && now >= _nextSearch && Interlocked.Exchange(ref _searching, 1) == 0)
        {
            _nextSearch = now + 2500;
            bool refresh = now >= _nextJoyRefresh;
            if (refresh) _nextJoyRefresh = now + 15000;
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            Task.Run(() =>
            {
                try { var (x, j, kind) = Search(refresh); if (kind.Length > 0) ui.BeginInvoke(() => { _xinput = x; _joy = j; SetKind(kind); }); }
                catch { }
                finally { _searching = 0; }
            });
        }
        uint down = 0;
        RightX = RightY = 0;
        if (_xinput >= 0)
        {
            if (XInputGetState(_xinput, out var s) != 0) { Lost(); return; }
            void Map(int bit, Pad p) { if ((s.Buttons & bit) != 0) down |= PadInput.Bit(p); }
            Map(0x1, Pad.Up); Map(0x2, Pad.Down); Map(0x4, Pad.Left); Map(0x8, Pad.Right);
            Map(0x10, Pad.Start); Map(0x20, Pad.Back); Map(0x100, Pad.LB); Map(0x200, Pad.RB);
            Map(0x1000, Pad.A); Map(0x2000, Pad.B); Map(0x4000, Pad.X); Map(0x8000, Pad.Y);
            down |= _input.Triggers(s.LT, s.RT) | _input.Stick(s.LX / 32768.0, s.LY / 32768.0);
            RightX = Dead(s.RX / 32768.0);
            RightY = Dead(s.RY / 32768.0);
        }
        else if (_joy >= 0)
        {
            var info = new JoyInfo { Size = Marshal.SizeOf<JoyInfo>(), Flags = 0xFF /*JOY_RETURNALL*/ };
            if (joyGetPosEx(_joy, ref info) != 0) { Lost(); return; }
            // Ordre des boutons d'une manette PlayStation : carré, croix, rond, triangle, L1, R1, L2, R2, Share, Options.
            void Map(int bit, Pad p) { if ((info.Buttons & (1 << bit)) != 0) down |= PadInput.Bit(p); }
            Map(0, Pad.X); Map(1, Pad.A); Map(2, Pad.B); Map(3, Pad.Y); Map(4, Pad.LB); Map(5, Pad.RB); Map(6, Pad.LT); Map(7, Pad.RT); Map(8, Pad.Back); Map(9, Pad.Start);
            int pov = info.Pov & 0xFFFF;
            if (pov != 0xFFFF)
            {
                if (pov >= 31500 || pov <= 4500) down |= PadInput.Bit(Pad.Up);
                if (pov is >= 4500 and <= 13500) down |= PadInput.Bit(Pad.Right);
                if (pov is >= 13500 and <= 22500) down |= PadInput.Bit(Pad.Down);
                if (pov is >= 22500 and <= 31500) down |= PadInput.Bit(Pad.Left);
            }
            double Axis(int v) => (v - 32767.5) / 32767.5;
            down |= _input.Stick(Axis(info.X), -Axis(info.Y));
            RightX = Dead(Axis(info.Z));
            RightY = -Dead(Axis(info.R));
        }
        else return;

        if (!listen) RightX = RightY = 0;
        // Horloge fine : TickCount64 avance par pas de 15,6 ms, ce qui étirait chaque répétition de 110 à 125 ms.
        _input.Step(down, System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency, listen ? Pressed : null);
    }

    private void Lost() { _xinput = _joy = -1; _input.Clear(); SetKind(""); }

    private void SetKind(string kind) { if (Kind == kind) return; Kind = kind; KindChanged?.Invoke(); }

    private (int XInput, int Joy, string Kind) Search(bool refresh)
    {
        if (!_noXInput)
            try { for (int i = 0; i < 4; i++) if (XInputGetState(i, out _) == 0) return (i, -1, "xbox"); }
            catch (DllNotFoundException) { _noXInput = true; }
        if (!SonyPad.Present()) return (-1, -1, "");
        if (refresh) joyConfigChanged(0);   // relit les manettes branchées depuis
        var caps = new byte[728];
        for (int i = 0; i < 16; i++)
            if (joyGetDevCapsW((IntPtr)i, caps, caps.Length) == 0 && BitConverter.ToUInt16(caps, 0) == 0x054C /*Sony*/)
            {
                var info = new JoyInfo { Size = Marshal.SizeOf<JoyInfo>(), Flags = 0xFF };
                if (joyGetPosEx(i, ref info) == 0) return (-1, i, "playstation");
            }
        return (-1, -1, "");
    }
}
