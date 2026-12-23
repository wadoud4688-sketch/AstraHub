using System.Diagnostics;
using System.Runtime.InteropServices;
using AstraHub.Core;
using Policy = AstraHub.Core.Native.PROCESS_POWER_THROTTLING_STATE;

namespace AstraHub.Services;

public sealed partial class GameBooster
{
    /// <summary>Ce que les parties précédentes ont prouvé, jeu par jeu.</summary>
    internal static BoostMemory Memory { get; set; } = new(AppPaths.BoostMemory);
    /// <summary>Point chaud de la carte (°C) au-delà duquel lui donner plus de puissance n'a aucun sens.</summary>
    private const double TooHot = 100;

    private AdaptiveTrial? _trial;
    /// <summary>Réglages posés en ce moment par le mode adaptatif.</summary>
    private readonly HashSet<BoostAction> _on = new();
    private bool TrialBackground => _on.Contains(BoostAction.Background);
    private readonly Dictionary<int, DateTime> _participants = new();
    private readonly Dictionary<BoostAction, int> _misses = new();
    private (int? Adapter, string? Generation, Guid? Plan)? _context;
    private long _started, _lastReading;
    private bool _sampling, _paused, _fast, _cleanup;
    private int _beat, _decided;
    private string _key = "", _title = "", _pilot = "", _extra = "";
    private volatile string _adaptiveStatus = "";
    internal string AdaptiveStatus => _adaptiveStatus;
    /// <summary>Un réglage prouvé dans ce jeu est posé en ce moment.</summary>
    internal bool MeasuredBoost => _trial is { } t && _on.Any(a => t.Decided.Any(e => e.Action == a && e.Answer == AdaptiveTrial.Answer.Kept));
    internal string? AdaptiveNote(int pid) => pid == _gamePid && _adaptiveStatus.Length > 0 ? _adaptiveStatus : null;

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessInformation(IntPtr handle, int type, ref Policy state, int size);

    internal static bool HasPolicy(Process p, uint control, uint state)
    {
        var value = new Policy { Version = 1 };
        return GetProcessInformation(p.Handle, Native.ProcessPowerThrottling, ref value, Marshal.SizeOf<Policy>()) &&
            value.ControlMask == control && value.StateMask == state;
    }

    /// <summary>Un relevé par seconde pendant les essais, sinon le rythme normal.</summary>
    private void Pace()
    {
        bool fast = _timer != null && !_paused && _trial is { Finished: false };
        if (fast == _fast) return;
        _fast = fast;
        _beat = 0;
        _timer?.Change(fast ? 500 : 3000, fast ? 500 : 3000);
    }

    /// <param name="full">Toutes les 3 s : contrôles plus lourds (réglages toujours en place, nouvelles applications de fond).</param>
    private void AdaptiveTick(bool full)
    {
        if (!Owner.IsActive || _game == null) { EndAdaptive(); return; }
        if (ProcessUtil.ForegroundPid() != _gamePid) { PauseAdaptive(); return; }
        long now = Environment.TickCount64;
        if (_trial == null) { BeginAdaptive(now); return; }
        if (_paused)
        {
            _paused = false;
            _lastReading = 0;
            _started = now;
            _extra = "";
            Sync();
            Show();
        }
        if (full && TrialBackground && _trial.Trying != BoostAction.Background) { _participants.Clear(); QuietBackground(); }
        // La puissance en plus chauffe la carte : au-delà du seuil elle ne rend plus d'images, elle en coûte.
        if (_on.Contains(BoostAction.GpuPower) && App.Perf.SensorTemperatures.Hotspot is double hot && hot >= TooHot)
        {
            Log.Info($"Super Boost adaptatif · {_title} · puissance de la carte rendue, point chaud à {hot:0} °C.");
            Discard(BoostAction.GpuPower);
        }
        // Option de la carte décochée pendant la partie : valeur d'origine remise tout de suite.
        if (!Opt.GpuPower && _trial.All.Any(e => e.Action == BoostAction.GpuPower)) Discard(BoostAction.GpuPower);
        if (_trial.Finished)
        {
            // Puissance en plus gardée : la température reste surveillée jusqu'à la fin de la partie.
            if (_on.Contains(BoostAction.GpuPower)) Sample(); else StopSampling();
            Show();
            return;
        }
        Sample();
        // Latency intelligent passe d'abord : il a une minute pour régler la carte, et les essais se taisent tant qu'il agit.
        if (LatencyOn && WantCap && (now - _started < 60000 || Cap.Checking || Cap.Cap != null))
        {
            _trial.Restart();
            _extra = Cap.Checking || Cap.Cap != null ? "Latency intelligent règle la carte" : "Latency intelligent observe le jeu";
            Sync();
            Show();
            return;
        }
        _extra = "";
        var reading = App.Perf.AdaptiveReading;
        if (reading != null && reading.Time <= _lastReading && now - reading.Time <= 2500) return;   // relevé déjà lu
        if (reading == null || now - reading.Time > 2500 || reading.Value.Pid != _gamePid ||
            reading.Value.Frames is not { Frames: >= 10 } frames || reading.Value.Gpu is not double gpu || gpu <= 0)
        {
            if (now - Math.Max(_started, _lastReading) < 15000) return;
            _trial.Restart();
            _extra = "images du jeu non mesurables pour l’instant";
            Sync();
            Show();
            return;
        }
        _lastReading = reading.Time;
        var plan = PowerPlan.GetActive();
        var context = (reading.Adapter, App.Perf.FrameGenFor(_gamePid), Owner.IsTrialPlan(plan) ? Owner.PlanAfterBoost : plan);
        if (_context != null && context != _context) { _trial.Restart(); Sync(); }
        _context = context;
        if (full && _trial.Trying is var trying and not BoostAction.None && _on.Contains(trying) && !StillApplied(trying, plan)) { Miss(trying); Show(); return; }
        _trial.Observe(new(frames.Fps, frames.Low1Fps, reading.Value.Cpu, gpu));
        Sync();
        if (_trial.Decided.Count > _decided)
        {
            foreach (var e in _trial.Decided.Skip(_decided))
                Log.Info($"Super Boost adaptatif · {_title} · {AdaptiveTrial.Name(e.Action)} : " + (e.Answer == AdaptiveTrial.Answer.Kept ? "gardé" : "écarté, gain non prouvé") +
                    $" ({AdaptiveTrial.Percent(e)}, {e.Fps.Count} comparaisons · {_trial.Diagnosis}).");
            _decided = _trial.Decided.Count;
            Learn();
        }
        Show();
    }

    private void BeginAdaptive(long now)
    {
        string exe = ProcessUtil.GetPath(_gamePid) ?? _gameName;
        _key = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
        _title = App.Library.Snapshot().Where(g => g.InstallDir.Length > 3 && ProcessUtil.IsUnder(exe, g.InstallDir))
            .OrderByDescending(g => g.InstallDir.Length).FirstOrDefault()?.Name ?? _gameName;
        _pilot = PcEnv.GpuDriver() ?? "";
        var actions = new List<BoostAction>();
        if (Opt.GameFocus && !WantFocus) actions.Add(BoostAction.Focus);
        if (Opt.BackgroundEco && !WantEco) actions.Add(BoostAction.Background);
        if (Opt.PowerPlan && OnMains()) actions.Add(BoostAction.Plan);
        if (Opt.GpuPower && BoostService.PowerRefusal() == null) actions.Add(BoostAction.GpuPower);
        _trial = new(Memory.Recall(_key, _pilot, actions, DateTime.Now));
        _decided = _trial.Decided.Count;
        _misses.Clear();
        _paused = false;
        _context = null;
        _lastReading = 0;
        _started = now;
        _extra = "";
        Sync();
        var kept = _trial.Decided.Where(e => e.Answer == AdaptiveTrial.Answer.Kept).ToList();
        if (kept.Count > 0) Log.Info($"Super Boost adaptatif · {_title} · déjà prouvé, posé tout de suite : {string.Join(", ", kept.Select(e => $"{AdaptiveTrial.Name(e.Action)} {AdaptiveTrial.Percent(e)}"))}.");
        Show();
    }

    private void Show() => _adaptiveStatus = _trial == null ? _adaptiveStatus :
        string.Join(" · ", new[] { _title, _trial.Diagnosis, _trial.All.Any() ? _trial.Status : "aucun réglage à essayer", _extra }.Where(x => x.Length != 0));

    /// <summary>Pose et retire ce qu'il faut pour que le PC corresponde à ce que demande l'essai.</summary>
    private void Sync()
    {
        if (_trial == null) return;
        var wanted = _trial.Desired.ToHashSet();
        foreach (var action in _on.Where(a => !wanted.Contains(a)).ToList())
            if (!Undo(action)) { Log.Info($"Super Boost adaptatif · {AdaptiveTrial.Name(action)} : retour non confirmé, nouvel essai dans un instant."); _trial.Restart(); return; }
        foreach (var action in wanted.Where(a => !_on.Contains(a)).ToList())
            if (!ApplyTrial(action)) Miss(action);
    }

    /// <summary>Réglage qui n'a pas tenu : la comparaison repart. Au troisième échec, il est laissé de côté pour cette partie.</summary>
    private void Miss(BoostAction action)
    {
        Undo(action);
        _participants.Clear();
        _trial!.Restart();
        if ((_misses[action] = _misses.GetValueOrDefault(action) + 1) >= 3 || _trial.Decided.Any(e => e.Action == action)) Discard(action);
    }

    private void Discard(BoostAction action)
    {
        Undo(action);
        Learn();
        _trial!.Remove(action);
        _decided = _trial.Decided.Count;
    }

    private void Learn()
    {
        if (_trial != null && _key.Length > 0) Memory.Learn(_key, _title, _pilot, _trial, DateTime.Now);
    }

    /// <summary>Le jeu n'est plus devant : tout est rendu au PC, et les essais reprendront au retour.</summary>
    private void PauseAdaptive()
    {
        if (_trial == null || _paused) return;
        _paused = true;
        _trial.Restart();
        _participants.Clear();
        foreach (var action in _on.ToList()) Undo(action);
        StopSampling();
        Learn();
        _extra = "pause hors jeu";
        Show();
    }

    private static bool OnMains() => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus ==
        System.Windows.Forms.PowerLineStatus.Online;

    private bool ApplyTrial(BoostAction action)
    {
        if (ProcessUtil.ForegroundPid() != _gamePid || _game == null) return false;
        if (action == BoostAction.GpuPower)
        {
            _cleanup = true;
            _on.Add(action);
            return Owner.TrialPower(true);
        }
        if (action == BoostAction.Plan)
        {
            if (!OnMains()) return false;
            _cleanup = true;
            _on.Add(action);
            return Owner.TrialPlan(true);
        }
        if (action == BoostAction.Focus)
        {
            using var p = Process.GetProcessById(_gamePid);
            if (p.StartTime != _game.Start || !HasPolicy(p, 0, 0) || !SetEco(p, false)) return false;
            _on.Add(action);
            return HasPolicy(p, 1, 0);
        }
        _on.Add(action);
        QuietBackground();
        if (_background.Count == 0) return false;
        // Réglage déjà prouvé : les applications qui s'ouvrent plus tard le reçoivent aussi. Pendant l'essai, toujours les mêmes.
        if (_trial?.Trying != BoostAction.Background) return true;
        if (_participants.Count == 0)
            foreach (var (pid, saved) in _background) _participants.Add(pid, saved.Start);
        // Une application fermée depuis le premier essai ne compte plus ; une encore ouverte mais non remise en retrait fausserait la comparaison.
        return _background.All(x => x.Value.Eco && _participants.TryGetValue(x.Key, out var start) && start == x.Value.Start)
            && _participants.All(x => _background.ContainsKey(x.Key) || ProbeProcess(x.Key, x.Value, BoostAction.None) == null);
    }

    private bool StillApplied(BoostAction action, Guid? plan) => action switch
    {
        BoostAction.Plan => OnMains() && Owner.IsTrialPlan(plan),
        BoostAction.Focus => _game != null && ProbeProcess(_gamePid, _game.Start, BoostAction.Focus) == true,
        BoostAction.Background => CheckBackground(_background, ProbeProcess),
        _ => true
    };

    // null : processus terminé ou PID réutilisé. Un accès refusé ne prouve pas une fermeture.
    internal static bool? ProbeProcess(int pid, DateTime start, BoostAction action)
    {
        Process p;
        try { p = Process.GetProcessById(pid); }
        catch (ArgumentException) { return null; }
        using (p)
        {
            try
            {
                if (p.HasExited || p.StartTime != start) return null;
                return action switch
                {
                    BoostAction.Background => p.PriorityClass == ProcessPriorityClass.BelowNormal && HasPolicy(p, 1, 1),
                    BoostAction.Focus => HasPolicy(p, 1, 0),
                    _ => true
                };
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                try { if (p.HasExited) return null; }
                catch (Exception check) when (check is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                return false;
            }
        }
    }

    internal static bool CheckBackground(Dictionary<int, Saved> background, Func<int, DateTime, BoostAction, bool?> probe)
    {
        // Dictionary autorise Remove pendant l’énumération depuis .NET Core 3.
        foreach (var (pid, saved) in background)
        {
            var active = probe(pid, saved.Start, BoostAction.Background);
            if (active == null) background.Remove(pid);
            else if (!active.Value) return false;
        }
        // Sans participant restant, impossible d’attribuer un gain au réglage.
        return background.Count != 0;
    }

    private bool Undo(BoostAction action)
    {
        if (!_on.Contains(action)) return true;
        try
        {
            // Pendant Restore, le service reprend lui-même le plan et la carte à partir du journal.
            bool service = Owner.Status == BoostStatus.Restoring;
            if (action == BoostAction.Plan && !service && !Owner.TrialPlan(false)) return false;
            if (action == BoostAction.GpuPower && !service && !Owner.TrialPower(false)) return false;
            if (action == BoostAction.Focus && _game != null && Alive(_gamePid, _game.Start))
            {
                using var p = Process.GetProcessById(_gamePid);
                if (p.StartTime == _game.Start && HasPolicy(p, 1, 0))
                {
                    ClearEco(p);
                    if (!HasPolicy(p, 0, 0)) return false;
                }
            }
            if (action == BoostAction.Background && !RestoreBackground()) return false;
            _on.Remove(action);
            return true;
        }
        catch (Exception ex) { Log.Error("Restauration adaptative · " + AdaptiveTrial.Name(action), ex); return false; }
    }

    private void Sample()
    {
        if (!_sampling) { App.Perf.Want(); _sampling = true; }
    }

    private void StopSampling()
    {
        if (_sampling) { App.Perf.Release(); _sampling = false; }
    }

    private void EndAdaptive()
    {
        StopSampling();
        if (_trial == null && _on.Count == 0 && !_cleanup) { _adaptiveStatus = ""; return; }
        _trial?.Restart();
        Learn();
        bool ok = true;
        foreach (var action in _on.ToList()) ok &= Undo(action);
        if (_cleanup)
            try { _cleanup = !Owner.EndTrials(); }
            catch (JournalException ex) { Log.Error("Fin des essais", ex); }
        _adaptiveStatus = ok && !_cleanup ? "" : "Restauration à vérifier";
        _participants.Clear();
        _misses.Clear();
        _trial = null;
        _paused = false;
        _lastReading = 0;
        _context = null;
        _key = "";
    }
}
