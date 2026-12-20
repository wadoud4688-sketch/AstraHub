using System.Diagnostics;
using System.Runtime.InteropServices;
using AstraHub.Core;
using Policy = AstraHub.Core.Native.PROCESS_POWER_THROTTLING_STATE;

namespace AstraHub.Services;

public sealed partial class GameBooster
{
    private AdaptiveTrial? _trial;
    private BoostAction _applied;
    private readonly Dictionary<int, DateTime> _participants = new();
    private (int? Adapter, string Display, string? Generation, Guid? Plan)? _context;
    private long _started, _lastReading;
    private bool _sampling;
    private volatile string _adaptiveStatus = "";
    internal string AdaptiveStatus => _adaptiveStatus;
    internal bool MeasuredBoost => _trial?.Confirmed == true && _applied != BoostAction.None;
    internal string? AdaptiveNote(int pid) => pid == _gamePid && _adaptiveStatus.Length > 0 ? _adaptiveStatus : null;

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessInformation(IntPtr handle, int type, ref Policy state, int size);

    internal static bool HasPolicy(Process p, uint control, uint state)
    {
        var value = new Policy { Version = 1 };
        return GetProcessInformation(p.Handle, Native.ProcessPowerThrottling, ref value, Marshal.SizeOf<Policy>()) &&
            value.ControlMask == control && value.StateMask == state;
    }

    private void AdaptiveTick()
    {
        if (_trial == null && _applied != BoostAction.None && !UndoTrial()) return;
        if (!Owner.IsActive || _game == null)
        {
            EndAdaptive();
            return;
        }
        if (ProcessUtil.ForegroundPid() != _gamePid)
        {
            if (_trial != null)
            {
                string last = _trial.Confirmed ? _trial.Status : _trial.Diagnosis;
                EndAdaptive();
                if (_adaptiveStatus == "") _adaptiveStatus = $"{_gameName} · pause hors jeu" +
                    (last == "" ? "" : $" · {last}");
            }
            return;
        }
        if (LatencyOn && WantCap)
        {
            EndAdaptive();
            _adaptiveStatus = "Essais suspendus · Latency contrôle déjà le jeu";
            return;
        }
        long now = Environment.TickCount64;
        if (_trial == null)
        {
            var actions = new List<BoostAction>();
            if (Opt.GameFocus && !WantFocus) actions.Add(BoostAction.Focus);
            if (Opt.BackgroundEco && !WantEco) actions.Add(BoostAction.Background);
            if (Opt.PowerPlan && OnMains()) actions.Add(BoostAction.Plan);
            _trial = new(actions);
            if (actions.Count == 0) { _trial.Stop("Aucune option éligible"); _adaptiveStatus = _trial.Status; return; }
            App.Perf.Want();
            _sampling = true;
            _started = now;
            _adaptiveStatus = $"{_gameName} · observation du jeu";
            return;
        }
        if (_trial.Finished)
        {
            // Une scène instable ou un changement de charge ne doit pas condamner toute la partie.
            if (_trial.RetryLater && now - _lastReading >= 120000) EndAdaptive();
            return;
        }
        var reading = App.Perf.AdaptiveReading;
        if (reading == null || reading.Time <= _lastReading || now - reading.Time > 2500 ||
            reading.Value.Pid != _gamePid || reading.Value.Frames is not { Frames: >= 15 } frames ||
            reading.Value.Gpu is not double gpu || gpu <= 0)
        {
            if (_lastReading == 0 && now - _started < 15000) return;
            EndAdaptive();
            _adaptiveStatus = "Mesures insuffisantes · aucun réglage";
            return;
        }
        _lastReading = reading.Time;
        var plan = PowerPlan.GetActive();
        var context = (reading.Adapter, frames.Mode, App.Perf.FrameGenFor(_gamePid),
            _applied == BoostAction.Plan ? Owner.PlanAfterBoost : plan);
        _context ??= context;
        if (context != _context || !StillApplied(plan))
        {
            EndAdaptive();
            _adaptiveStatus = "Contexte modifié · reprise des mesures";
            return;
        }
        _trial.Observe(new(frames.Fps, frames.Low1Fps, reading.Value.Cpu, gpu));
        if (_trial.Desired != _applied)
        {
            if (!UndoTrial()) { EndAdaptive(); return; }
            if (_trial.Desired != BoostAction.None && !ApplyTrial(_trial.Desired))
            {
                if (!UndoTrial()) { EndAdaptive(); return; }
                if (_trial.Confirmed) _trial.Stop("Réapplication refusée · aucun réglage retenu");
                else _trial.Reject("indisponible");
            }
        }
        if (_trial.Finished) StopSampling();
        string summary = string.Join(" · ", new[] { _gameName, _trial.Diagnosis, _trial.Status }.Where(x => x.Length != 0));
        if (summary != _adaptiveStatus)
        {
            _adaptiveStatus = summary;
            Log.Info("Super Boost adaptatif · " + summary);
        }
    }

    private static bool OnMains() => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus ==
        System.Windows.Forms.PowerLineStatus.Online;

    private bool ApplyTrial(BoostAction action)
    {
        if (ProcessUtil.ForegroundPid() != _gamePid || _game == null) return false;
        _applied = action;
        if (action == BoostAction.Plan) return OnMains() && Owner.TrialPlan(true);
        if (action == BoostAction.Focus)
        {
            using var p = Process.GetProcessById(_gamePid);
            if (p.StartTime != _game.Start || !HasPolicy(p, 0, 0) || !SetEco(p, false))
            { _applied = BoostAction.None; return false; }
            return HasPolicy(p, 1, 0);
        }
        QuietBackground();
        if (_background.Count == 0) return false;
        if (_participants.Count == 0)
            foreach (var (pid, saved) in _background) _participants.Add(pid, saved.Start);
        // Une application fermée depuis le premier essai ne compte plus ; une encore ouverte mais non remise en retrait fausserait la comparaison.
        return _background.All(x => x.Value.Eco && _participants.TryGetValue(x.Key, out var start) && start == x.Value.Start)
            && _participants.All(x => _background.ContainsKey(x.Key) || ProbeProcess(x.Key, x.Value, BoostAction.None) == null);
    }

    private bool StillApplied(Guid? plan)
    {
        if (_applied == BoostAction.Plan) return OnMains() && Owner.IsTrialPlan(plan);
        if (_applied == BoostAction.Focus)
            return _game != null && ProbeProcess(_gamePid, _game.Start, BoostAction.Focus) == true;
        return _applied != BoostAction.Background || CheckBackground(_background, ProbeProcess);
    }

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

    private bool UndoTrial()
    {
        try
        {
            // Pendant Restore le service reprend lui-même le plan à partir du journal.
            if (_applied == BoostAction.Plan && Owner.Status != BoostStatus.Restoring && !Owner.TrialPlan(false)) return false;
            if (_applied == BoostAction.Focus && _game != null && Alive(_gamePid, _game.Start))
            {
                using var p = Process.GetProcessById(_gamePid);
                if (p.StartTime == _game.Start && HasPolicy(p, 1, 0))
                {
                    ClearEco(p);
                    if (!HasPolicy(p, 0, 0)) return false;
                }
            }
            if (_applied == BoostAction.Background && !RestoreBackground()) return false;
            _applied = BoostAction.None;
            return true;
        }
        catch (Exception ex) { Log.Error("Restauration adaptative", ex); return false; }
    }

    private void StopSampling()
    {
        if (_sampling) { App.Perf.Release(); _sampling = false; }
    }

    private void EndAdaptive()
    {
        StopSampling();
        _adaptiveStatus = UndoTrial() ? "" : "Restauration à vérifier";
        _participants.Clear();
        _trial = null;
        _lastReading = 0;
        _context = null;
    }
}
