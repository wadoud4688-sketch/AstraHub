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

    public static void Set(bool on)
    {
        if (on == _on) return;
        _on = on;
        try
        {
            using var me = Process.GetCurrentProcess();
            var power = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = on ? Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0, StateMask = 0 };
            if (on)
            {
                _cpuBefore = me.PriorityClass;
                if (_cpuBefore is ProcessPriorityClass.Normal or ProcessPriorityClass.BelowNormal) me.PriorityClass = ProcessPriorityClass.AboveNormal;
                Native.SetProcessInformation(me.Handle, Native.ProcessPowerThrottling, ref power, Marshal.SizeOf(power));   // aucune économie d'énergie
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
                Native.SetProcessInformation(me.Handle, Native.ProcessPowerThrottling, ref power, Marshal.SizeOf(power));   // décision rendue à Windows
                if (_gpuSet != 0) D3DKMTSetProcessSchedulingPriorityClass(me.Handle, _gpuBefore);
                _gpuSet = 0;
            }
        }
        catch (Exception ex) { Log.Error("Mode canapé : priorité", ex); }
    }
}

/// <summary>
/// Vidéos et musiques en cours (Chrome, Edge, Spotify, lecteurs qui se déclarent à Windows) mises en pause à l'ouverture du
/// mode canapé, puis relancées à sa fermeture — seulement celles qu'AstraHub a lui-même mises en pause. Une vidéo qui tourne
/// change le rythme auquel Windows compose l'écran : le défilement du mode canapé en perdait des images.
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
