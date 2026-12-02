using System.Runtime.InteropServices;

namespace AstraHub.Core;

public enum Pad { Up, Down, Left, Right, A, B, X, Y, LB, RB, Start, Back, LT, RT }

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
    private readonly Dictionary<Pad, long> _held = new();   // prochain déclenchement (répétition), 0 : pas de répétition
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
        var down = new HashSet<Pad>();
        RightX = RightY = 0;
        if (_xinput >= 0)
        {
            if (XInputGetState(_xinput, out var s) != 0) { Lost(); return; }
            void Map(int bit, Pad p) { if ((s.Buttons & bit) != 0) down.Add(p); }
            Map(0x1, Pad.Up); Map(0x2, Pad.Down); Map(0x4, Pad.Left); Map(0x8, Pad.Right);
            Map(0x10, Pad.Start); Map(0x20, Pad.Back); Map(0x100, Pad.LB); Map(0x200, Pad.RB);
            Map(0x1000, Pad.A); Map(0x2000, Pad.B); Map(0x4000, Pad.X); Map(0x8000, Pad.Y);
            if (s.LT > 120) down.Add(Pad.LT);
            if (s.RT > 120) down.Add(Pad.RT);
            Stick(down, s.LX / 32768.0, s.LY / 32768.0);
            RightX = Dead(s.RX / 32768.0);
            RightY = Dead(s.RY / 32768.0);
        }
        else if (_joy >= 0)
        {
            var info = new JoyInfo { Size = Marshal.SizeOf<JoyInfo>(), Flags = 0xFF /*JOY_RETURNALL*/ };
            if (joyGetPosEx(_joy, ref info) != 0) { Lost(); return; }
            // Ordre des boutons d'une manette PlayStation : carré, croix, rond, triangle, L1, R1, L2, R2, Share, Options.
            void Map(int bit, Pad p) { if ((info.Buttons & (1 << bit)) != 0) down.Add(p); }
            Map(0, Pad.X); Map(1, Pad.A); Map(2, Pad.B); Map(3, Pad.Y); Map(4, Pad.LB); Map(5, Pad.RB); Map(6, Pad.LT); Map(7, Pad.RT); Map(8, Pad.Back); Map(9, Pad.Start);
            int pov = info.Pov & 0xFFFF;
            if (pov != 0xFFFF)
            {
                if (pov >= 31500 || pov <= 4500) down.Add(Pad.Up);
                if (pov is >= 4500 and <= 13500) down.Add(Pad.Right);
                if (pov is >= 13500 and <= 22500) down.Add(Pad.Down);
                if (pov is >= 22500 and <= 31500) down.Add(Pad.Left);
            }
            double Axis(int v) => (v - 32767.5) / 32767.5;
            Stick(down, Axis(info.X), -Axis(info.Y));
            RightX = Dead(Axis(info.Z));
            RightY = -Dead(Axis(info.R));
        }
        else return;

        foreach (var p in _held.Keys.Where(p => !down.Contains(p)).ToList()) _held.Remove(p);
        if (!listen) RightX = RightY = 0;
        foreach (var p in down)
        {
            bool direction = p <= Pad.Right;
            if (!_held.TryGetValue(p, out long next)) _held[p] = direction ? now + 380 : 0;
            else if (direction && now >= next) _held[p] = now + 110;
            else continue;
            if (listen) Pressed?.Invoke(p);
        }
    }

    private static void Stick(HashSet<Pad> down, double x, double y)
    {
        if (Math.Abs(x) > Math.Abs(y)) { if (x > 0.55) down.Add(Pad.Right); else if (x < -0.55) down.Add(Pad.Left); }
        else { if (y > 0.55) down.Add(Pad.Up); else if (y < -0.55) down.Add(Pad.Down); }
    }

    private void Lost() { _xinput = _joy = -1; _held.Clear(); SetKind(""); }

    private void SetKind(string kind) { if (Kind == kind) return; Kind = kind; KindChanged?.Invoke(); }

    private (int XInput, int Joy, string Kind) Search(bool refresh)
    {
        if (!_noXInput)
            try { for (int i = 0; i < 4; i++) if (XInputGetState(i, out _) == 0) return (i, -1, "xbox"); }
            catch (DllNotFoundException) { _noXInput = true; }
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
