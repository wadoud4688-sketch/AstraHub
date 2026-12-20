using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace AstraHub.Core;

/// <summary>
/// Fond du mode Liquid Glass : le matériau acrylique que Windows 11 (22H2 et plus) dessine lui-même derrière une
/// fenêtre (DWM, DwmSetWindowAttribute). Le bureau et les fenêtres situées derrière AstraHub apparaissent floutés à
/// travers ses panneaux translucides. Le flou est calculé par Windows, pas par AstraHub : aucun coût pour l'application.
/// Sous Windows 10, ou si Windows refuse, rien n'est changé : le thème garde alors un fond opaque.
/// Seules les fenêtres classiques au fond translucide sont concernées : jamais une fenêtre transparente par calque
/// (superposition en jeu, boîtes de dialogue), ni une fenêtre au fond opaque (mode canapé).
/// </summary>
internal static class GlassBackdrop
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMSBT_NONE = 1, DWMSBT_TRANSIENTWINDOW = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

    /// <summary>Windows 11 22H2 (build 22621) ou plus : seul système où DWMWA_SYSTEMBACKDROP_TYPE existe.</summary>
    public static bool Supported { get; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);

    /// <summary>État d'origine des fenêtres modifiées, pour tout rendre à l'identique.</summary>
    private sealed record Saved(Thickness? Glass, Color Background);
    private static readonly Dictionary<IntPtr, Saved> _on = new();

    /// <summary>La fenêtre peut-elle recevoir le fond acrylique ?</summary>
    public static bool Eligible(Window w) => Supported && !w.AllowsTransparency &&
        w.Background is SolidColorBrush { Color.A: < 255 };

    /// <summary>Active ou retire le fond acrylique d'une fenêtre. Retourne vrai si la fenêtre l'affiche.</summary>
    public static bool Set(Window w, bool on)
    {
        IntPtr hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero || HwndSource.FromHwnd(hwnd) is not { CompositionTarget: { } target }) return false;
        var chrome = WindowChrome.GetWindowChrome(w);
        if (on && Eligible(w))
        {
            if (!_on.ContainsKey(hwnd))
            {
                _on[hwnd] = new Saved(chrome?.GlassFrameThickness, target.BackgroundColor);
                w.Closed += (_, _) => _on.Remove(hwnd);
            }
            // WindowChrome réapplique son propre cadre à chaque changement d'état : on lui demande le cadre étendu.
            if (chrome is { IsFrozen: false }) chrome.GlassFrameThickness = new Thickness(-1);
            var all = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref all);
            target.BackgroundColor = Colors.Transparent;
            int dark = 1, type = DWMSBT_TRANSIENTWINDOW;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int)) == 0) return true;
            Log.Info("Liquid Glass : Windows a refusé le fond acrylique, fond opaque conservé.");
            Restore(w, hwnd, chrome, target);
            return false;
        }
        if (_on.ContainsKey(hwnd)) Restore(w, hwnd, chrome, target);
        return false;
    }

    private static void Restore(Window w, IntPtr hwnd, WindowChrome? chrome, HwndTarget target)
    {
        if (!_on.Remove(hwnd, out var saved)) return;
        int type = DWMSBT_NONE;
        DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
        if (chrome is { IsFrozen: false } && saved.Glass is Thickness glass) chrome.GlassFrameThickness = glass;
        var none = new MARGINS();
        DwmExtendFrameIntoClientArea(hwnd, ref none);
        target.BackgroundColor = saved.Background;
    }
}
