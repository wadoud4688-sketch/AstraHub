using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Réglages registre anti pop-up (sauvegardés et restaurables via RegTweaks).</summary>
public static class PopupTweaks
{
    public const string WindowsAds = "windows_ads";
    public const string Browsers = "browser_popups";

    private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    /// <summary>Suggestions, astuces et contenus promotionnels de Windows (compte utilisateur courant).</summary>
    public static readonly RegValue[] WindowsAdsValues =
    {
        new("HKCU", Cdm, "SubscribedContent-338388Enabled", 0),   // suggestions dans le menu Démarrer
        new("HKCU", Cdm, "SubscribedContent-338389Enabled", 0),   // « conseils et astuces » Windows
        new("HKCU", Cdm, "SubscribedContent-310093Enabled", 0),   // écran « Bienvenue » après mise à jour
        new("HKCU", Cdm, "SubscribedContent-338393Enabled", 0),   // contenu suggéré dans Paramètres
        new("HKCU", Cdm, "SubscribedContent-353694Enabled", 0),
        new("HKCU", Cdm, "SubscribedContent-353696Enabled", 0),
        new("HKCU", Cdm, "SystemPaneSuggestionsEnabled", 0),
        new("HKCU", Cdm, "SoftLandingEnabled", 0),
        new("HKCU", Cdm, "SilentInstalledAppsEnabled", 0),        // installation silencieuse d'applis promues
        new("HKCU", Cdm, "RotatingLockScreenOverlayEnabled", 0),  // astuces sur l'écran de verrouillage
        new("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0), // pubs dans l'Explorateur
        new("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0),     // recommandations du menu Démarrer (Win 11)
        new("HKCU", @"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0), // « Terminons la configuration »
        new("HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),                         // identifiant de publicité
    };

    /// <summary>Stratégies navigateur : pop-ups de sites bloqués + demandes de notifications refusées.</summary>
    public static readonly RegValue[] BrowserValues =
    {
        new("HKLM", @"SOFTWARE\Policies\Google\Chrome", "DefaultPopupsSetting", 2),
        new("HKLM", @"SOFTWARE\Policies\Google\Chrome", "DefaultNotificationsSetting", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "DefaultPopupsSetting", 2),
        new("HKLM", @"SOFTWARE\Policies\Microsoft\Edge", "DefaultNotificationsSetting", 2),
        new("HKLM", @"SOFTWARE\Policies\BraveSoftware\Brave", "DefaultPopupsSetting", 2),
        new("HKLM", @"SOFTWARE\Policies\BraveSoftware\Brave", "DefaultNotificationsSetting", 2),
        new("HKLM", @"SOFTWARE\Policies\Mozilla\Firefox\PopupBlocking", "Default", 1),
        new("HKLM", @"SOFTWARE\Policies\Mozilla\Firefox\Permissions\Notifications", "BlockNewRequests", 1),
    };
}

public record WindowInfo(IntPtr Handle, string Process, string Title)
{
    public override string ToString() => $"{Process}  —  {Title}";
}

/// <summary>
/// Gardien de fenêtres : écoute l'apparition des fenêtres (SetWinEventHook) et ferme proprement (WM_CLOSE)
/// celles qui correspondent aux règles de l'utilisateur. Fonctionne tant qu'AstraHub est ouvert.
/// </summary>
public sealed class PopupGuard : IDisposable
{
    private IntPtr _hook;
    private Native.WinEventDelegate? _callback;   // référence conservée : évite la collecte du délégué
    private readonly HashSet<IntPtr> _recentlyClosed = new();
    private List<PopupRule> _rules = new();

    public ObservableCollection<string> BlockedLog { get; } = new();
    public int BlockedCount { get; private set; }
    public bool IsRunning => _hook != IntPtr.Zero;
    public event Action? Blocked;

    public void SetRules(IEnumerable<PopupRule> rules) =>
        _rules = rules.Where(r => r.Enabled && IsValid(r)).ToList();

    public static bool IsValid(PopupRule r)
    {
        string p = r.Process.Trim(), t = r.TitleContains.Trim();
        if (p.Length == 0 && t.Length < 3) return false;          // règle trop large
        string name = Path.GetFileNameWithoutExtension(p);
        return !RamCleaner.Critical.Contains(name) && !name.Equals("explorer", StringComparison.OrdinalIgnoreCase)
            && !name.Equals("AstraHub", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>À appeler depuis le fil d'interface (le hook a besoin d'une boucle de messages).</summary>
    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _callback = OnWinEvent;
        _hook = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, _callback, 0, 0,
            Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero) Log.Info("Gardien de fenêtres : SetWinEventHook a échoué.");
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        Native.UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        _callback = null;
    }

    private async void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero || _rules.Count == 0) return;
            if (Native.GetAncestor(hwnd, Native.GA_ROOT) != hwnd) return;                       // fenêtres de premier niveau uniquement
            if (((long)Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE) & Native.WS_CHILD) != 0) return;
            if (Check(hwnd)) return;
            await Task.Delay(700);   // le titre est souvent défini juste après l'affichage
            Check(hwnd);
        }
        catch (Exception e) { Log.Error("Gardien de fenêtres", e); }
    }

    private bool Check(IntPtr hwnd)
    {
        if (!Native.IsWindow(hwnd) || !Native.IsWindowVisible(hwnd) || _recentlyClosed.Contains(hwnd)) return false;
        var info = Describe(hwnd);
        if (info == null) return false;
        foreach (var rule in _rules)
        {
            string p = Path.GetFileNameWithoutExtension(rule.Process.Trim()), t = rule.TitleContains.Trim();
            bool processOk = p.Length == 0 || info.Process.Equals(p, StringComparison.OrdinalIgnoreCase);
            bool titleOk = t.Length == 0 || info.Title.Contains(t, StringComparison.OrdinalIgnoreCase);
            if (!processOk || !titleOk) continue;

            Native.PostMessageW(hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            _recentlyClosed.Add(hwnd);
            if (_recentlyClosed.Count > 200) _recentlyClosed.Clear();
            BlockedCount++;
            BlockedLog.Insert(0, $"{DateTime.Now:HH:mm:ss}  {info.Process} — {(info.Title.Length == 0 ? "(sans titre)" : info.Title)}");
            while (BlockedLog.Count > 50) BlockedLog.RemoveAt(BlockedLog.Count - 1);
            Blocked?.Invoke();
            return true;
        }
        return false;
    }

    private static WindowInfo? Describe(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == Environment.ProcessId) return null;
        string process;
        try { using var p = Process.GetProcessById((int)pid); process = p.ProcessName; }
        catch { return null; }
        if (RamCleaner.Critical.Contains(process)) return null;
        var cls = new StringBuilder(128);
        Native.GetClassNameW(hwnd, cls, cls.Capacity);
        string c = cls.ToString();
        if (c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null;   // bureau et barre des tâches
        var title = new StringBuilder(512);
        Native.GetWindowTextW(hwnd, title, title.Capacity);
        return new WindowInfo(hwnd, process, title.ToString());
    }

    /// <summary>Fenêtres visibles actuellement ouvertes (pour créer une règle en un clic).</summary>
    public static List<WindowInfo> ListWindows()
    {
        var list = new List<WindowInfo>();
        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd)) return true;
            if (((long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;
            var info = Describe(hwnd);
            if (info != null && info.Title.Length > 0) list.Add(info);
            return true;
        }, IntPtr.Zero);
        return list.OrderBy(w => w.Process).ToList();
    }

    public void Dispose() => Stop();
}
