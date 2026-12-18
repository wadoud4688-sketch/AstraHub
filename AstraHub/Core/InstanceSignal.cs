using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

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

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    // Fenêtre native invisible de premier niveau : HWND_BROADCAST ne touche pas HWND_MESSAGE.
    // La réception des commandes reste indépendante de la création du tableau de bord.
    internal sealed class Listener : Forms.NativeWindow, IDisposable
    {
        private const int StatsHotkeyId = 0xA570;
        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly Action _show, _quit, _stats;
        private readonly bool _registered;

        internal Listener(Action show, Action quit, Action stats)
        {
            (_show, _quit, _stats) = (show, quit, stats);
            CreateHandle(new Forms.CreateParams { Caption = "AstraHub.Commands" });
            ChangeWindowMessageFilterEx(Handle, ShowMessage, 1, IntPtr.Zero);
            ChangeWindowMessageFilterEx(Handle, QuitMessage, 1, IntPtr.Zero);
            _registered = RegisterHotKey(Handle, StatsHotkeyId, 0x0002 | 0x0004 | 0x4000, 0x46);
            if (!_registered) Log.Info("Raccourci Ctrl+Maj+F déjà pris par une autre application.");
        }

        protected override void WndProc(ref Forms.Message m)
        {
            if ((uint)m.Msg == ShowMessage) _dispatcher.BeginInvoke(_show);
            else if ((uint)m.Msg == QuitMessage) _dispatcher.BeginInvoke(_quit);
            else if (m.Msg == 0x0312 && (int)m.WParam == StatsHotkeyId) _dispatcher.BeginInvoke(_stats);
            else base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            if (_registered) UnregisterHotKey(Handle, StatsHotkeyId);
            DestroyHandle();
        }
    }
}
