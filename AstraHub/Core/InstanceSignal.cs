using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AstraHub.Core;

/// <summary>
/// Instance unique : si AstraHub tourne déjà (fenêtre ouverte ou réduite dans la zone de notification), un
/// nouveau lancement demande simplement à l'instance existante de réafficher sa fenêtre, puis se ferme —
/// sans nouvelle invite UAC. Le message est autorisé explicitement, car l'instance existante est élevée.
/// </summary>
public static class InstanceSignal
{
    public const string MutexName = "AstraHub_SingleInstance_v1";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint msg, uint action, IntPtr info);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    private static readonly uint ShowMessage = RegisterWindowMessageW("AstraHub_Afficher_v1");
    private static readonly uint QuitMessage = RegisterWindowMessageW("AstraHub_Quitter_v1");

    /// <summary>Demande à l'instance en cours de quitter complètement (commande « AstraHub.exe --quitter », scripts d'installation).</summary>
    public static void AskToQuit() => PostMessageW((IntPtr)0xFFFF, QuitMessage, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Vrai si l'instance principale d'AstraHub est en cours (même élevée, donc illisible pour nous).</summary>
    public static bool MainRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(MutexName, out var existing)) return false;
            existing.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }   // existe, mais créé par une instance élevée
        catch { return false; }
    }

    /// <summary>Demande à l'instance en cours de réafficher sa fenêtre (et l'autorise à passer au premier plan).</summary>
    public static void AskToShow()
    {
        AllowSetForegroundWindow(-1);   // ASFW_ANY
        PostMessageW((IntPtr)0xFFFF /*HWND_BROADCAST*/, ShowMessage, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>À appeler par la fenêtre principale : écoute la demande de réaffichage.</summary>
    public static void Listen(Window window, Action show, Action quit)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        ChangeWindowMessageFilterEx(hwnd, ShowMessage, 1 /*MSGFLT_ALLOW*/, IntPtr.Zero);
        ChangeWindowMessageFilterEx(hwnd, QuitMessage, 1, IntPtr.Zero);
        HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if ((uint)msg == ShowMessage) { show(); handled = true; }
            else if ((uint)msg == QuitMessage) { handled = true; window.Dispatcher.BeginInvoke(quit); }
            return IntPtr.Zero;
        });
    }
}
