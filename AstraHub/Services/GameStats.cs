using System.Diagnostics;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Bilan de performances d'une partie (enregistré dans le journal de jeu).</summary>
public class PerfReport
{
    /// <summary>Durée réellement mesurée (minutes).</summary>
    public double Minutes { get; set; }
    public double Fps { get; set; }
    /// <summary>1 % low (FPS des 1 % d'images les plus lentes).</summary>
    public double Low1 { get; set; }
    /// <summary>Latence d'affichage moyenne (ms) ; 0 : non mesurable dans ce mode d'affichage.</summary>
    public double LatencyMs { get; set; }
    public double CpuAvg { get; set; }
    public double? CpuTempMax { get; set; }
    public double? GpuAvg { get; set; }
    public double? GpuTempMax { get; set; }
    /// <summary>Super Boost actif pendant la mesure.</summary>
    public bool Boost { get; set; }
    /// <summary>Mode Latency actif pendant la mesure.</summary>
    public bool Latency { get; set; }
    /// <summary>Mode d'affichage le plus vu (« Bascule immédiate », « VSync », « Composée par Windows »).</summary>
    public string Display { get; set; } = "";

    /// <summary>Même partie reprise après une courte coupure : moyenne pondérée par la durée mesurée.</summary>
    public static PerfReport Merge(PerfReport? a, PerfReport b)
    {
        if (a == null || a.Minutes <= 0) return b;
        double wa = a.Minutes, wb = b.Minutes, t = wa + wb;
        double W(double x, double y) => (x * wa + y * wb) / t;
        return new PerfReport
        {
            Minutes = t, Fps = W(a.Fps, b.Fps), Low1 = Math.Min(a.Low1, b.Low1),
            LatencyMs = a.LatencyMs > 0 && b.LatencyMs > 0 ? W(a.LatencyMs, b.LatencyMs) : Math.Max(a.LatencyMs, b.LatencyMs),
            CpuAvg = W(a.CpuAvg, b.CpuAvg), GpuAvg = a.GpuAvg != null && b.GpuAvg != null ? W(a.GpuAvg.Value, b.GpuAvg.Value) : b.GpuAvg ?? a.GpuAvg,
            CpuTempMax = Max(a.CpuTempMax, b.CpuTempMax), GpuTempMax = Max(a.GpuTempMax, b.GpuTempMax),
            Boost = b.Boost, Latency = b.Latency, Display = b.Display.Length > 0 ? b.Display : a.Display,
        };
    }

    private static double? Max(double? a, double? b) => a == null ? b : b == null ? a : Math.Max(a.Value, b.Value);
}

/// <summary>
/// Mesures en jeu : images (moteur <see cref="FrameTrace"/>), processeur et carte graphique (charge, température).
/// Ne tourne que lorsqu'il y a quelque chose à mesurer : une partie en cours, l'affichage en jeu ou un test.
/// </summary>
public sealed class GameStats : IDisposable
{
    /// <summary>Relevé instantané pour l'affichage en jeu.</summary>
    public record Live(int Pid, FrameTrace.Stats? Frames, double Cpu, double? CpuTemp, double? Gpu, double? GpuTemp);

    public event Action<Live>? Updated;
    public Live? Last { get; private set; }
    /// <summary>Le moteur d'images tourne.</summary>
    public bool Measuring => _trace != null;
    /// <summary>Raison si les images ne peuvent pas être mesurées (vide sinon).</summary>
    public string Problem { get; private set; } = "";

    private FrameTrace? _trace;
    private Timer? _timer;
    private int _busy, _tick;
    private long _prevIdle, _prevKernel, _prevUser;
    private double _cpu;
    private double? _gpu, _gpuTemp;
    private int _wanted;   // demandes explicites (affichage en jeu, test)

    // Partie en cours : accumulation pour le rapport de fin.
    private sealed class Acc
    {
        public int Pid;
        public long Cursor;
        public readonly int[] Hist = new int[1000];
        public long Frames;
        public double FtSum, LatSum, CpuSum, GpuSum;
        public long LatN;
        public int Seconds, GpuN;
        public double? CpuTempMax, GpuTempMax;
        public bool Boost, Latency;
        public readonly Dictionary<string, int> Modes = new();
    }
    private readonly Dictionary<string, Acc> _acc = new();
    private readonly object _gate = new();

    public void Start()
    {
        _timer ??= new Timer(_ => Tick(), null, 1000, 500);
        App.Play.PerfAtEnd = Report;
    }

    /// <summary>Demande la mesure (affichage en jeu, test) ; à libérer avec <see cref="Release"/>.</summary>
    public void Want() => Interlocked.Increment(ref _wanted);
    public void Release() => Interlocked.Decrement(ref _wanted);

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            _tick++;
            var games = App.Play.Running();
            bool needed = App.Settings.Stats.Enabled && (_wanted > 0 || games.Count > 0);
            if (!needed) { StopEngine(); return; }
            if (_trace == null && !StartEngine()) return;
            if (_tick % 2 == 0) ReadSensors();
            if (_tick % 20 == 0) CpuTemp.Watch();

            // Processus mesuré : le jeu de la partie en cours, sinon l'application au premier plan qui affiche des images.
            var active = _trace!.Active();
            int pid = 0;
            foreach (var g in games)
            {
                var best = active.FirstOrDefault(a => g.Pids.Contains(a.Pid));
                if (best.Pid != 0) { pid = best.Pid; break; }
            }
            if (pid == 0)
            {
                int fg = ProcessUtil.ForegroundPid();
                if (active.Any(a => a.Pid == fg)) pid = fg;
                // Jeu au premier plan lancé par un lanceur (Steam…) : processus différent de celui suivi.
                else if (games.Count > 0 && active.FirstOrDefault(a => a.Frames >= 20).Pid is int top and > 0 && top == fg) pid = top;
            }
            var frames = pid > 0 ? _trace.Read(pid, 1.0) : null;
            Last = new Live(pid, frames, _cpu, CpuTemp.Value, _gpu, _gpuTemp);
            Updated?.Invoke(Last);

            // Accumulation pour le rapport de la partie (une fois par seconde).
            if (_tick % 2 == 0)
                lock (_gate)
                    foreach (var g in games)
                    {
                        if (!_acc.TryGetValue(g.Key, out var acc)) _acc[g.Key] = acc = new Acc();
                        int gp = active.FirstOrDefault(a => g.Pids.Contains(a.Pid)).Pid;
                        if (gp == 0 && games.Count == 1 && pid > 0 && pid == ProcessUtil.ForegroundPid()) gp = pid;
                        if (gp == 0) continue;
                        if (gp != acc.Pid) { acc.Pid = gp; acc.Cursor = 0; }
                        var got = _trace.Take(gp, ref acc.Cursor);
                        if (got.Count == 0) continue;
                        foreach (var (ft, lat) in got)
                        {
                            acc.Frames++; acc.FtSum += ft;
                            acc.Hist[Bin(ft)]++;
                            if (!double.IsNaN(lat)) { acc.LatSum += lat; acc.LatN++; }
                        }
                        acc.Seconds++;
                        acc.CpuSum += _cpu;
                        if (_gpu is double gu) { acc.GpuSum += gu; acc.GpuN++; }
                        acc.CpuTempMax = Max(acc.CpuTempMax, CpuTemp.Value);
                        acc.GpuTempMax = Max(acc.GpuTempMax, _gpuTemp);
                        acc.Boost = App.Boost.IsActive; acc.Latency = App.Latency.IsActive;
                        if (frames?.Mode is { Length: > 0 } m && gp == pid) acc.Modes[m] = acc.Modes.GetValueOrDefault(m) + 1;
                    }
        }
        catch (Exception e) { Log.Error("Mesures en jeu", e); }
        finally { _busy = 0; }
    }

    private static double? Max(double? a, double? b) => a == null ? b : b == null ? a : Math.Max(a.Value, b.Value);

    // Histogramme des temps d'image : pas de 1 %, de 0,1 ms à ~2 s.
    private static int Bin(double ms) => Math.Clamp((int)(Math.Log(Math.Max(ms, 0.1) / 0.1) / Math.Log(1.01)), 0, 999);
    private static double BinMs(int i) => 0.1 * Math.Pow(1.01, i + 0.5);

    /// <summary>Rapport de la partie qui se termine (appelé par le journal de jeu).</summary>
    private PerfReport? Report(PlaySession s)
    {
        Acc? acc;
        lock (_gate) { _acc.Remove(s.Key, out acc); }
        return acc == null ? null : Build(acc);
    }

    /// <summary>
    /// Mesure du jeu en cours pendant <paramref name="seconds"/> secondes (test comparatif). Null si aucun jeu n'affiche
    /// d'images (rien au premier plan pendant 20 s) ou si la mesure est annulée.
    /// </summary>
    public async Task<PerfReport?> MeasureAsync(int seconds, Action<int>? progress, CancellationToken ct)
    {
        Want();
        try
        {
            int pid = 0;
            for (int i = 0; i < 40 && pid == 0; i++) { await Task.Delay(500, ct); if (Last is { Pid: > 0, Frames: not null } l) pid = l.Pid; }
            if (pid == 0 || _trace == null) return null;
            var acc = new Acc { Pid = pid };
            _trace.Take(pid, ref acc.Cursor);   // on part de maintenant
            for (int s = 0; s < seconds; s++)
            {
                await Task.Delay(1000, ct);
                progress?.Invoke(s + 1);
                var trace = _trace;
                if (trace == null) return null;
                var got = trace.Take(pid, ref acc.Cursor);
                if (got.Count == 0) continue;
                foreach (var (ft, lat) in got)
                {
                    acc.Frames++; acc.FtSum += ft; acc.Hist[Bin(ft)]++;
                    if (!double.IsNaN(lat)) { acc.LatSum += lat; acc.LatN++; }
                }
                acc.Seconds++;
                acc.CpuSum += _cpu;
                if (_gpu is double gu) { acc.GpuSum += gu; acc.GpuN++; }
                acc.CpuTempMax = Max(acc.CpuTempMax, CpuTemp.Value);
                acc.GpuTempMax = Max(acc.GpuTempMax, _gpuTemp);
                if (Last?.Frames?.Mode is { Length: > 0 } m) acc.Modes[m] = acc.Modes.GetValueOrDefault(m) + 1;
            }
            acc.Boost = App.Boost.IsActive; acc.Latency = App.Latency.IsActive;
            return Build(acc);
        }
        catch (OperationCanceledException) { return null; }
        finally { Release(); }
    }

    private static PerfReport? Build(Acc acc)
    {
        if (acc.Frames < 100 || acc.Seconds < 10) return null;
        long target = (long)Math.Ceiling(acc.Frames * 0.99), seen = 0;
        double p99 = 0;
        for (int i = 0; i < acc.Hist.Length; i++) { seen += acc.Hist[i]; if (seen >= target) { p99 = BinMs(i); break; } }
        return new PerfReport
        {
            Minutes = acc.Seconds / 60.0,
            Fps = acc.Frames * 1000.0 / acc.FtSum,
            Low1 = p99 > 0 ? 1000.0 / p99 : 0,
            LatencyMs = acc.LatN > acc.Frames / 4 ? acc.LatSum / acc.LatN : 0,
            CpuAvg = acc.CpuSum / acc.Seconds,
            GpuAvg = acc.GpuN > 0 ? acc.GpuSum / acc.GpuN : null,
            CpuTempMax = acc.CpuTempMax, GpuTempMax = acc.GpuTempMax,
            Boost = acc.Boost, Latency = acc.Latency,
            Display = acc.Modes.Count > 0 ? acc.Modes.MaxBy(m => m.Value).Key : "",
        };
    }

    private bool StartEngine()
    {
        if (!Admin.IsElevated) { Problem = "AstraHub doit être ouvert en administrateur pour mesurer les images."; return false; }
        var t = new FrameTrace();
        if (!t.Start()) { Problem = t.Error; t.Dispose(); Log.Info("Mesure des images : " + Problem); return false; }
        _trace = t;
        Problem = "";
        CpuTemp.Start();
        Log.Info("Mesure des images démarrée.");
        return true;
    }

    private void StopEngine()
    {
        if (_trace == null) return;
        _trace.Dispose();
        _trace = null;
        CpuTemp.Stop();
        Last = null;
        Log.Info("Mesure des images arrêtée.");
    }

    private void ReadSensors()
    {
        if (Native.GetSystemTimes(out long idle, out long kernel, out long user))
        {
            long dIdle = idle - _prevIdle, dTotal = kernel - _prevKernel + (user - _prevUser);
            if (_prevKernel != 0 && dTotal > 0) _cpu = Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100);
            _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
        }
        if (Amd.ReadGpuSensors() is { } amd) { _gpu = amd.Usage; _gpuTemp = amd.Temp; return; }
        if (Nvml.Read() is { } nv) { _gpu = nv.Usage; _gpuTemp = nv.Temp; return; }
        _gpu = null; _gpuTemp = null;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        StopEngine();
    }
}
