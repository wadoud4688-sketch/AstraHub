using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Heure des clics gauches, même quand un jeu est devant (Raw Input de Windows, sans pilote ni crochet : la souris n'est pas
/// ralentie). Seuls le bouton gauche et la quantité de mouvement sont lus, jamais le clavier ni la position du pointeur.
/// </summary>
internal sealed unsafe class ClickWatch : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private uint _threadId;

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
        _ready.Wait(2000);
    }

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
                        if ((*(ushort*)(mouse + 4) & 1) != 0) Clicked?.Invoke(now, GetForegroundWindow());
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
        PostThreadMessage(_threadId, 0x12 /*WM_QUIT*/, 0, 0);
        _thread.Join(2000);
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
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
