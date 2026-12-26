using System.Runtime.InteropServices;
using Windows.Gaming.Input;
using WinPad = Windows.Gaming.Input.Gamepad;

namespace AstraHub.Core;

/// <summary>
/// Bouton PS ou Xbox de la manette, lu même quand AstraHub est derrière. Windows n'a pas d'événement pour ce bouton : il est relu
/// 20 fois par seconde, seulement quand une manette est là et qu'aucune partie n'est en cours. Le reste du temps, rien ne tourne.
/// Xbox et compatibles : XInput (la fonction qui donne aussi ce bouton). DualShock 4 et DualSense : interface joystick de Windows.
/// </summary>
internal sealed class PadHome : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XStateEx { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; public uint Reserved; }
    /// <summary>XInputGetStateEx : sans nom dans la bibliothèque, comme l'emploient Steam et SDL ; XInputGetState efface le bouton Xbox.</summary>
    [DllImport("xinput1_4.dll", EntryPoint = "#100")] private static extern int XInputGetStateEx(int index, out XStateEx state);
    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfo { public int Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2; }
    [DllImport("winmm.dll")] private static extern int joyGetPosEx(int id, ref JoyInfo info);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int joyGetDevCapsW(IntPtr id, byte[] caps, int size);
    [DllImport("winmm.dll")] private static extern int joyConfigChanged(int flags);

    private const int XboxButton = 0x0400, PsButton = 1 << 12;   // 13e bouton d'une manette PlayStation
    internal const int ReadMs = 50, HoldMs = 900, PauseMs = 2000, Tries = 5;

    private readonly Action _pressed;
    /// <summary>Partie en cours : on ne lit plus la manette.</summary>
    private readonly Func<bool> _playing;
    private readonly object _gate = new();
    private Timer? _timer;
    private readonly List<int> _xinput = new(), _joy = new();
    private bool _search = true, _on;
    private long _down = -2, _pausedUntil;
    private int _busy, _tries;
    /// <summary>Lecture remplacée par les bancs de test : bouton enfoncé, ou null sans manette.</summary>
    internal Func<bool?>? Fake;

    public PadHome(Action pressed, Func<bool> playing) => (_pressed, _playing) = (pressed, playing);

    public void Set(bool on)
    {
        lock (_gate)
        {
            if (on == _on) return;
            _on = on;
            if (on)
            {
                WinPad.GamepadAdded += OnPads;
                WinPad.GamepadRemoved += OnPads;
                RawGameController.RawGameControllerAdded += OnRaw;
                RawGameController.RawGameControllerRemoved += OnRaw;
            }
            else
            {
                WinPad.GamepadAdded -= OnPads;
                WinPad.GamepadRemoved -= OnPads;
                RawGameController.RawGameControllerAdded -= OnRaw;
                RawGameController.RawGameControllerRemoved -= OnRaw;
                _timer?.Dispose();
                _timer = null;
            }
        }
        if (on) Look();
    }

    public void Dispose() => Set(false);

    private void OnPads(object? sender, WinPad pad) => Look();
    private void OnRaw(object? sender, RawGameController pad) => Look();

    /// <summary>Une manette arrive ou part.</summary>
    internal void Look()
    {
        lock (_gate)
        {
            if (!_on) return;
            _search = true;
            _tries = 0;
            _down = -2;   // le bouton Xbox allume aussi la manette : cet appui-là n'ouvre rien
            _timer ??= new Timer(_ => Tick());
            _timer.Change(300, ReadMs);   // le temps que Windows finisse de l'installer
        }
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            long now = Environment.TickCount64;
            if (now < _pausedUntil) return;
            if (_playing()) { Rest(PauseMs); return; }
            bool? down;
            if (Fake != null) { _search = false; down = Fake(); } else down = Read();
            if (down == null)
            {
                // Aucune manette lisible : quelques essais (certaines mettent un moment à répondre), puis tout s'arrête jusqu'à ce
                // que Windows en annonce une.
                lock (_gate)
                {
                    if (++_tries < Tries) { _search = true; Rest(PauseMs); }
                    else if (!_search) _timer?.Change(Timeout.Infinite, Timeout.Infinite);
                }
                return;
            }
            _tries = 0;
            if (Short(ref _down, down.Value, now)) _pressed();
        }
        catch (DllNotFoundException) { Set(false); }
        catch (EntryPointNotFoundException) { Set(false); }
        catch (Exception ex) { Log.Error("Bouton PS / Xbox de la manette", ex); Rest(30000); }
        finally { _busy = 0; }

        // En pause, on se réveille toutes les 2 s, pas 20 fois par seconde.
        void Rest(int ms)
        {
            _down = -2;
            _pausedUntil = Environment.TickCount64 + ms - 100;
            lock (_gate) _timer?.Change(ms, ReadMs);
        }
    }

    /// <summary>Vrai quand le bouton est relâché après un appui court : un appui long éteint la manette ou sert à Windows.</summary>
    /// <param name="since">Début de l'appui ; -1 : relâché ; -2 : déjà enfoncé à la première lecture, à ignorer jusqu'au relâchement.</param>
    internal static bool Short(ref long since, bool down, long now)
    {
        if (down) { if (since == -1) since = now; return false; }
        long start = since;
        since = -1;
        return start >= 0 && now - start < HoldMs;
    }

    private bool? Read()
    {
        if (_search)
        {
            _search = false;
            _xinput.Clear();
            _joy.Clear();
            for (int i = 0; i < 4; i++) if (XInputGetStateEx(i, out _) == 0) _xinput.Add(i);
            bool sony = SonyPad.Present();
            if (sony) joyConfigChanged(0);   // relit les manettes branchées depuis
            var caps = new byte[728];
            for (int i = 0; sony && i < 16; i++)
                if (joyGetDevCapsW(i, caps, caps.Length) == 0 && BitConverter.ToUInt16(caps, 0) == 0x054C /*Sony*/) _joy.Add(i);
        }
        bool any = false, down = false;
        foreach (int i in _xinput) if (XInputGetStateEx(i, out var s) == 0) { any = true; down |= (s.Buttons & XboxButton) != 0; }
        foreach (int i in _joy)
        {
            var info = new JoyInfo { Size = Marshal.SizeOf<JoyInfo>(), Flags = 0x80 /*JOY_RETURNBUTTONS*/ };
            if (joyGetPosEx(i, ref info) == 0) { any = true; down |= (info.Buttons & PsButton) != 0; }
        }
        return any ? down : null;
    }
}
