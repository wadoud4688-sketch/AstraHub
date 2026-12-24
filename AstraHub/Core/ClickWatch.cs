using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Heure des clics gauches, même quand un jeu est devant (Raw Input de Windows, sans pilote ni crochet : la souris n'est pas
/// ralentie). Seuls le bouton gauche et la quantité de mouvement sont lus, jamais le clavier ni la position du pointeur.
/// Windows 11 peut regrouper les messages de souris d'un programme qui n'est pas devant : l'état du bouton est donc relevé
/// aussi toutes les 0,5 ms, et la première des deux heures est gardée.
/// </summary>
internal sealed unsafe class ClickWatch : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private uint _threadId;
    private readonly Thread _button;
    private volatile bool _closing;
    private long _pressed, _lateSum;
    private int _lateCount;

    /// <summary>Retard moyen du message de Windows sur le bouton (ms) ; NaN si aucun clic n'a été vu des deux façons.</summary>
    public double Late => _lateCount == 0 ? double.NaN : _lateSum * 1000.0 / Stopwatch.Frequency / _lateCount;

    /// <summary>Vide tant que l'écoute marche.</summary>
    public string Error { get; private set; } = "";
    /// <summary>Clic : son heure (Stopwatch) et la fenêtre devant à cet instant. Appelé depuis le fil d'écoute.</summary>
    public event Action<long, IntPtr>? Clicked;
    /// <summary>Souris déplacée : heure et distance en points de souris. Appelé depuis le fil d'écoute.</summary>
    public event Action<long, int>? Moved;

    public ClickWatch()
    {
        _thread = new Thread(Listen) { IsBackground = true, Name = "Clics de souris", Priority = ThreadPriority.Highest };
        _thread.Start();
        _button = new Thread(WatchButton) { IsBackground = true, Name = "Bouton de souris", Priority = ThreadPriority.Highest };
        _button.Start();
        _ready.Wait(2000);
    }

    private static bool Down => (GetAsyncKeyState(1 /*bouton gauche de la souris, même si les boutons sont inversés*/) & 0x8000) != 0;

    private void WatchButton()
    {
        IntPtr timer = CreateWaitableTimerEx(IntPtr.Zero, null, 2 /*HIGH_RESOLUTION*/, 0x1F0003);
        if (timer == IntPtr.Zero) return;   // Windows 10 d'avant 2018 : l'heure du message suffit
        long due = -5000;   // 0,5 ms
        for (bool before = Down; !_closing;)
        {
            if (!SetWaitableTimer(timer, &due, 0, IntPtr.Zero, IntPtr.Zero, false)) break;
            WaitForSingleObject(timer, 100);
            bool now = Down;
            if (now && !before) Interlocked.Exchange(ref _pressed, Stopwatch.GetTimestamp());
            before = now;
        }
        CloseHandle(timer);
    }

    /// <summary>Heure du clic : celle du bouton si elle précède de peu le message, sinon celle du message.</summary>
    internal static long Earliest(long message, long pressed, long frequency) => pressed > 0 && pressed <= message && message - pressed < frequency / 30 ? pressed : message;

    private void Listen()
    {
        _threadId = GetCurrentThreadId();
        IntPtr window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, -3 /*HWND_MESSAGE*/, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        var device = new Device { Page = 1, Usage = 2, Flags = 0x100 /*INPUTSINK*/, Target = window };
        if (window == IntPtr.Zero || !RegisterRawInputDevices(&device, 1, (uint)sizeof(Device))) Error = $"écoute de la souris refusée ({Marshal.GetLastWin32Error()})";
        _ready.Set();
        if (Error.Length == 0)
        {
            byte* data = stackalloc byte[128];
            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.Message == 0xFF /*WM_INPUT*/)
                {
                    long now = Stopwatch.GetTimestamp();
                    uint size = 128;
                    if (GetRawInputData(m.L, 0x10000003 /*RID_INPUT*/, data, &size, 24) is > 0 and <= 128 && *(uint*)data == 0 /*souris*/)
                    {
                        byte* mouse = data + 24;
                        if ((*(ushort*)(mouse + 4) & 1) != 0)
                        {
                            long first = Earliest(now, Interlocked.Read(ref _pressed), Stopwatch.Frequency);
                            if (first != now) { _lateSum += now - first; _lateCount++; }
                            Clicked?.Invoke(first, GetForegroundWindow());
                        }
                        int moved = (*(ushort*)mouse & 1) == 0 ? Math.Abs(*(int*)(mouse + 12)) + Math.Abs(*(int*)(mouse + 16)) : 0;
                        if (moved > 0) Moved?.Invoke(now, moved);
                    }
                }
                DispatchMessage(ref m);
            }
            device = new Device { Page = 1, Usage = 2, Flags = 1 /*REMOVE*/ };
            RegisterRawInputDevices(&device, 1, (uint)sizeof(Device));
        }
        if (window != IntPtr.Zero) DestroyWindow(window);
    }

    public void Dispose()
    {
        _closing = true;
        PostThreadMessage(_threadId, 0x12 /*WM_QUIT*/, 0, 0);
        _thread.Join(2000);
        _button.Join(2000);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Window; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; public uint Private; }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(Device* devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(IntPtr input, uint command, void* data, uint* size, uint header);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowEx(uint ex, string type, string? name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Msg message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref Msg message);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static extern bool PostThreadMessage(uint thread, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWaitableTimerEx(IntPtr security, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(IntPtr timer, long* due, int period, IntPtr routine, IntPtr argument, bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
