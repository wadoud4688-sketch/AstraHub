using System.Diagnostics;
using System.Runtime.InteropServices;
using AstraHub.Core;
using Windows.Media.Control;

namespace AstraHub.Services;

/// <summary>
/// Priorité au mode canapé tant qu'il est devant : AstraHub passe au-dessus des applications ordinaires pour le processeur,
/// sans économie d'énergie de Windows, et au-dessus pour la carte graphique. Tout est rendu dès que le mode canapé passe
/// derrière (une partie lancée garde ainsi toute sa place) ou se ferme. Rien n'est écrit dans le système : seulement
/// la priorité du processus AstraHub, qui disparaît de toute façon avec lui.
/// </summary>
public static class CouchBoost
{
    private const int GpuNormal = 2, GpuAboveNormal = 3, GpuHigh = 4;   // D3DKMT_SCHEDULINGPRIORITYCLASS
    [DllImport("gdi32.dll")] private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr process, int priority);
    [DllImport("gdi32.dll")] private static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr process, out int priority);

    private static bool _on, _logged;
    private static ProcessPriorityClass _cpuBefore;
    private static int _gpuBefore = GpuNormal, _gpuSet;

    // ───────────── AstraHub caché ou derrière un jeu ─────────────
    private static bool _rest, _timer, _exact;

    /// <summary>
    /// Minuteur précis de Latency en cours : toujours honoré par Windows 11, même si la fenêtre d'AstraHub est réduite ou cachée
    /// derrière un jeu (mesuré : sinon une attente de 1 ms repasse de 1,5 à 15,5 ms).
    /// </summary>
    public static void KeepTimer(bool on)
    {
        if (on == _timer) return;
        _timer = on;
        Refresh();
    }

    /// <summary>Mesure fine en cours (« Du clic à l'écran ») : aucune économie d'énergie pour AstraHub le temps du test.</summary>
    public static void Exact(bool on)
    {
        if (on == _exact) return;
        _exact = on;
        Refresh();
    }

    /// <summary>
    /// AstraHub cède la place : mode efficacité de Windows. Le minuteur précis demandé par Latency reste honoré, alors que
    /// Windows 11 l'ignore d'ordinaire pour une fenêtre réduite. Ni la priorité du processeur ni celle de la mémoire ne
    /// changent : un jeu ou un setup lancé par AstraHub en hériterait (vérifié), pas du mode efficacité.
    /// </summary>
    public static void Rest(bool on)
    {
        if (on == _rest) return;
        _rest = on;
        Refresh();
    }

    private static void Refresh()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            Power(me);
        }
        catch (Exception ex) { Log.Error("Mode discret", ex); }
    }

    /// <summary>Mode canapé devant ou mesure fine : aucune économie. Sinon, mode efficacité si AstraHub se fait discret, ou décision rendue à Windows.</summary>
    private static void Power(Process me)
    {
        bool full = _on || _exact;
        const uint speed = Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED, timer = Native.PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION;
        var state = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = (full || _rest ? speed : 0) | (_rest || _timer || _exact ? timer : 0), StateMask = !full && _rest ? speed : 0 };
        if (Native.SetProcessInformation(me.Handle, Native.ProcessPowerThrottling, ref state, Marshal.SizeOf(state)) || (state.ControlMask & timer) == 0) return;
        state.ControlMask &= ~timer;   // Windows 10 ne connaît pas l'option du minuteur, et ne l'ignore jamais
        Native.SetProcessInformation(me.Handle, Native.ProcessPowerThrottling, ref state, Marshal.SizeOf(state));
    }

    public static void Set(bool on)
    {
        if (on == _on) return;
        _on = on;
        try
        {
            using var me = Process.GetCurrentProcess();
            if (on)
            {
                _cpuBefore = me.PriorityClass;
                if (_cpuBefore is ProcessPriorityClass.Normal or ProcessPriorityClass.BelowNormal) me.PriorityClass = ProcessPriorityClass.AboveNormal;
                Power(me);   // aucune économie d'énergie
                if (D3DKMTGetProcessSchedulingPriorityClass(me.Handle, out int gpu) == 0) _gpuBefore = gpu;
                // Priorité haute de la carte graphique (réservée aux administrateurs), sinon au-dessus de la normale.
                _gpuSet = _gpuBefore >= GpuHigh ? 0 : D3DKMTSetProcessSchedulingPriorityClass(me.Handle, GpuHigh) == 0 ? GpuHigh
                    : _gpuBefore < GpuAboveNormal && D3DKMTSetProcessSchedulingPriorityClass(me.Handle, GpuAboveNormal) == 0 ? GpuAboveNormal : 0;
                if (!_logged)
                {
                    _logged = true;
                    Log.Info($"Mode canapé : priorité processeur {me.PriorityClass}, sans économie d'énergie ; carte graphique : {(_gpuSet == GpuHigh ? "priorité haute" : _gpuSet == GpuAboveNormal ? "au-dessus de la normale" : "priorité inchangée")}.");
                }
            }
            else
            {
                if (me.PriorityClass == ProcessPriorityClass.AboveNormal && _cpuBefore != ProcessPriorityClass.AboveNormal) me.PriorityClass = _cpuBefore;
                Power(me);
                if (_gpuSet != 0) D3DKMTSetProcessSchedulingPriorityClass(me.Handle, _gpuBefore);
                _gpuSet = 0;
            }
        }
        catch (Exception ex) { Log.Error("Mode canapé : priorité", ex); }
    }
}

/// <summary>
/// Vidéos et musiques en cours (Chrome, Edge, Spotify, lecteurs qui se déclarent à Windows) mises en pause à l'ouverture du
/// mode canapé, puis relancées à sa fermeture — seulement celles qu'AstraHub a lui-même mises en pause.
/// Un lecteur qui ne se déclare pas à Windows (certains lecteurs IPTV) n'est pas vu et continue.
/// </summary>
public static class MediaPause
{
    private static readonly List<GlobalSystemMediaTransportControlsSession> Paused = new();

    public static async Task<List<string>> PauseAsync()
    {
        var names = new List<string>();
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        foreach (var session in manager.GetSessions())
        {
            try
            {
                var info = session.GetPlaybackInfo();
                if (info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing || !info.Controls.IsPauseEnabled) continue;
                if (!await session.TryPauseAsync()) continue;
                lock (Paused) Paused.Add(session);
                names.Add(AppName(session.SourceAppUserModelId));
            }
            catch (Exception ex) { Log.Error("Mode canapé : pause d'une vidéo", ex); }
        }
        if (names.Count > 0) Log.Info($"Mode canapé : lecture mise en pause ({string.Join(", ", names)}).");
        return names;
    }

    public static async Task ResumeAsync()
    {
        GlobalSystemMediaTransportControlsSession[] sessions;
        lock (Paused) { sessions = Paused.ToArray(); Paused.Clear(); }
        foreach (var session in sessions)
        {
            try
            {
                // Relancée seulement si elle est toujours en pause (l'utilisateur a pu la relancer ou la fermer entre-temps).
                if (session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused) await session.TryPlayAsync();
            }
            catch { }   // lecteur fermé entre-temps
        }
    }

    private static string AppName(string id)
    {
        string name = id.Split('!')[0];
        name = Path.GetFileNameWithoutExtension(name.Contains('\\') ? Path.GetFileName(name) : name);
        return name.Length == 0 ? "lecteur" : char.ToUpper(name[0]) + name[1..];
    }
}

/// <summary>
/// Vidéo ou navigateur resté en plein écran derrière le mode canapé : l'écran à fréquence variable suit sa cadence (25 images
/// par seconde pour une chaîne télé) et le mode canapé avec lui. La fenêtre est réduite à l'ouverture, puis rendue à la
/// fermeture. Seulement les programmes connus pour ne pas être des jeux : une partie en cours n'est jamais touchée.
/// </summary>
public static class FullscreenApps
{
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc e, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr h, EnumProc e, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr h, int command);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);

    private static readonly List<IntPtr> Aside = new();

    /// <summary>Réduit les fenêtres qui couvrent tout cet écran ; renvoie le nom des programmes.</summary>
    public static List<string> StepAside(System.Drawing.Rectangle screen)
    {
        var names = new List<string>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || !GetWindowRect(h, out var r)) return true;
            if (r.Left > screen.Left || r.Top > screen.Top || r.Right < screen.Right || r.Bottom < screen.Bottom) return true;
            if (DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out int cloaked, 4) == 0 && cloaked != 0) return true;
            if (Program(h) is not { } name || !GameBooster.NotGames.Contains(name)) return true;
            Aside.Add(h);
            if (!names.Contains(name)) names.Add(name);
            ShowWindowAsync(h, 7);   // SW_SHOWMINNOACTIVE
            return true;
        }, IntPtr.Zero);
        if (names.Count > 0) Log.Info($"Mode canapé : plein écran réduit ({string.Join(", ", names)}).");
        return names;
    }

    /// <summary>Rend les fenêtres réduites par AstraHub, sauf celles déjà rouvertes ou fermées entre-temps.</summary>
    public static void Restore()
    {
        foreach (var h in Aside.Where(IsIconic)) ShowWindowAsync(h, 9);   // SW_RESTORE
        Aside.Clear();
    }

    /// <summary>Nom du programme d'une fenêtre ; celui de l'application pour un cadre du Microsoft Store.</summary>
    private static string? Program(IntPtr h)
    {
        GetWindowThreadProcessId(h, out int pid);
        string? name = Name(pid);
        if (!string.Equals(name, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return name;
        string? app = null;
        EnumChildWindows(h, (child, _) =>
        {
            GetWindowThreadProcessId(child, out int inner);
            if (inner == pid) return true;
            app = Name(inner);
            return app == null;
        }, IntPtr.Zero);
        return app ?? name;
    }

    private static string? Name(int pid) => ProcessUtil.GetPath(pid) is { } path ? Path.GetFileNameWithoutExtension(path) : null;
}
