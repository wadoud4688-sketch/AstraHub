// Délai de la vraie souris jusqu'à un faux jeu, avec et sans l'écoute de la vue d'AstraHub.
//   --souris <secondes> <journal des blocs>
// Le faux jeu est un programme à part qui lit la souris comme un vrai jeu (Raw Input) ; il ne garde que des heures d'arrivée.
// La souris doit bouger pendant la mesure : rien n'est simulé. Les délais se lisent dans une trace Win32k prise en même temps.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using AstraHub.Core;

internal static unsafe class MouseDelayBench
{
    /// <summary>Alterne l'écoute par blocs de 2 s et note leurs heures (temps universel, comme la trace).</summary>
    internal static int Run(int seconds, string log)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add("--souris-jeu"); info.ArgumentList.Add(Environment.ProcessId.ToString());
        using var game = Process.Start(info)!;
        using var file = new StreamWriter(log);
        file.WriteLine($"jeu {game.Id}");
        try
        {
            Thread.Sleep(500);
            MoveWatch? watch = null;
            for (int i = 0; i < seconds / 2; i++)
            {
                if (i % 2 == 1) { watch = new MoveWatch(); if (watch.Error.Length > 0) { Console.WriteLine(watch.Error); return 1; } }
                Thread.Sleep(150);
                long from = DateTime.UtcNow.ToFileTimeUtc();
                Thread.Sleep(1850);
                file.WriteLine($"{(watch != null ? 1 : 0)} {from} {DateTime.UtcNow.ToFileTimeUtc()}");
                watch?.Dispose(); watch = null;
            }
        }
        finally { try { game.Kill(); } catch { } }
        return 0;
    }

    /// <summary>Le faux jeu : une fenêtre cachée abonnée à la souris, qui prend chaque message dès qu'il arrive.</summary>
    internal static int Game(int parent)
    {
        var p = Process.GetProcessById(parent);
        new Thread(() => { p.WaitForExit(); Environment.Exit(0); }) { IsBackground = true }.Start();
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        IntPtr window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, -3, 0, 0, 0);
        var device = new Device { Page = 1, Usage = 2, Flags = 0x100, Target = window };
        if (!RegisterRawInputDevices(&device, 1, (uint)sizeof(Device))) return 1;
        byte* data = stackalloc byte[128];
        while (GetMessage(out var m, 0, 0, 0) > 0)
        {
            if (m.Message == 0xFF) { uint size = 128; GetRawInputData(m.L, 0x10000003, data, &size, 24); }
            DispatchMessage(ref m);
        }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Window; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; public uint Private; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(Device* devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(IntPtr handle, uint command, void* data, uint* size, uint header);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Msg message, IntPtr window, uint first, uint last);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref Msg message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint ex, string cls, string? name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
}
