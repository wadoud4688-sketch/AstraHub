using System.Diagnostics;
using System.Runtime.InteropServices;
using AstraHub.Services;

namespace AstraHub.Core;

/// <summary>
/// Vitesse de la vue pendant une partie, relevée 20 fois par seconde : déplacement de la souris (Raw Input de Windows, sans
/// pilote ni crochet : la souris n'est pas ralentie) et joystick droit d'une manette Xbox. Ni les clics, ni le clavier, ni la
/// position du pointeur ne sont gardés, seulement une vitesse. Un seul écouteur de souris est possible par programme :
/// à fermer avant <see cref="ClickWatch"/>.
/// </summary>
internal sealed unsafe class MoveWatch : IDisposable
{
    private const int SlotMs = 50;
    private readonly Thread _thread;
    private readonly ManualResetEvent _stop = new(false);
    private readonly List<MotionGain.Slot> _slots = new();

    /// <summary>Vide tant que l'écoute marche.</summary>
    public string Error { get; private set; } = "";

    public MoveWatch()
    {
        _thread = new Thread(Listen) { IsBackground = true, Name = "Mouvement de la vue" };
        _thread.Start();
    }

    /// <summary>Relevés faits depuis le dernier appel.</summary>
    public List<MotionGain.Slot> Take()
    {
        lock (_slots) { var got = new List<MotionGain.Slot>(_slots); _slots.Clear(); return got; }
    }

    private void Listen()
    {
        IntPtr window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, -3 /*HWND_MESSAGE*/, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        var device = new Device { Page = 1, Usage = 2, Flags = 0x100 /*INPUTSINK*/, Target = window };
        if (window == IntPtr.Zero || !RegisterRawInputDevices(&device, 1, (uint)sizeof(Device)))
        {
            Error = $"écoute de la souris refusée ({Marshal.GetLastWin32Error()})";
            if (window != IntPtr.Zero) DestroyWindow(window);
            return;
        }
        byte* data = stackalloc byte[128];
        long from = Stopwatch.GetTimestamp();
        long nextPad = 0;
        int pad = -1;
        bool view = false;
        Point before = default;
        // Les messages attendent dans la file et sont lus d'un coup : 20 réveils par seconde, même avec une souris à 8000 Hz.
        while (!_stop.WaitOne(SlotMs))
        {
            long moved = 0;
            while (PeekMessage(out var m, window, 0xFF /*WM_INPUT*/, 0xFF, 1 /*REMOVE*/))
            {
                uint size = 128;
                if (GetRawInputData(m.L, 0x10000003 /*RID_INPUT*/, data, &size, 24) is > 0 and <= 128 && *(uint*)data == 0 /*souris*/)
                {
                    byte* mouse = data + 24;
                    if ((*(ushort*)mouse & 1) == 0) moved += Math.Abs(*(int*)(mouse + 12)) + Math.Abs(*(int*)(mouse + 16));
                }
                DispatchMessage(ref m);
            }
            long now = Stopwatch.GetTimestamp();
            double speed = moved * (double)Stopwatch.Frequency / (now - from);

            var cursor = new CursorInfo { Size = sizeof(CursorInfo) };
            if (GetCursorInfo(&cursor)) view = TurnsView((cursor.Flags & 1) != 0 && cursor.Cursor != IntPtr.Zero, moved, Math.Abs(cursor.At.X - before.X) + Math.Abs(cursor.At.Y - before.Y), view);
            else view = false;
            before = cursor.At;

            if (now >= nextPad)
            {
                // Chercher une manette absente coûte cher à Windows : une fois toutes les 5 secondes.
                nextPad = now + 5 * Stopwatch.Frequency;
                pad = -1;
                for (int i = 0; i < 4 && pad < 0; i++) if (XInputGetState(i, out _) == 0) pad = i;
            }
            if (pad >= 0)
            {
                if (XInputGetState(pad, out var state) != 0) pad = -1;
                else if (Stick(state.RX, state.RY) is > 0 and var turn) { speed = Math.Max(speed, turn); view |= turn >= MotionGain.Fast; }
            }
            lock (_slots) { _slots.Add(new(from, now, speed, view)); if (_slots.Count > 400) _slots.RemoveRange(0, 200); }
            from = now;
        }
        device = new Device { Page = 1, Usage = 2, Flags = 1 /*REMOVE*/ };
        RegisterRawInputDevices(&device, 1, (uint)sizeof(Device));
        DestroyWindow(window);
    }

    /// <summary>
    /// La souris tourne-t-elle la vue ? Oui si le pointeur est caché, ou s'il reste sur place alors que la souris bouge (le jeu
    /// le ramène au centre). Non s'il suit la souris : menu, inventaire, ou jeu vu du dessus. Souris immobile : comme avant.
    /// </summary>
    internal static bool TurnsView(bool pointer, long moved, int travelled, bool before) => !pointer || (moved < 40 ? before : travelled <= 4);

    /// <summary>Joystick droit ramené à une vitesse de souris : 0 au repos, rapide au-delà de 60 % de sa course.</summary>
    internal static double Stick(short x, short y)
    {
        double push = Math.Sqrt((double)x * x + (double)y * y) / 32767;
        return push < 0.2 ? 0 : push < 0.6 ? MotionGain.Still * 5 : MotionGain.Fast * 2;
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.Join(2000)) _stop.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size; public uint Flags; public IntPtr Cursor; public Point At; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Window; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; public uint Private; }
    [StructLayout(LayoutKind.Sequential)] private struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }

    [DllImport("xinput1_4.dll")] private static extern int XInputGetState(int index, out XState state);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(CursorInfo* info);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(Device* devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(IntPtr handle, uint command, void* data, uint* size, uint header);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out Msg message, IntPtr window, uint first, uint last, uint remove);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref Msg message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(uint ex, string cls, string? name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
}
