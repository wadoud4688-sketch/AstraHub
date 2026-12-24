using System.Diagnostics;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Bilan de performances d'une partie (enregistré dans le journal de jeu).</summary>
public class PerfReport
{
    internal int MeasuredPid { get; set; } // Test A/B uniquement, jamais enregistré dans le journal.
    internal PlaySession? Owner { get; set; } // Partie de ce bilan, jamais enregistrée ici.
    /// <summary>Latence du clic à l'écran, estimée (<see cref="FullLatency"/>) ; 0 : impossible à estimer.</summary>
    internal double FullMs => FullLatency.Estimate(LatencyMs, Fps, FrameGenOn, Owner?.Key);
    /// <summary>Durée réellement mesurée (minutes).</summary>
    public double Minutes { get; set; }
    public double Fps { get; set; }
    /// <summary>1 % low (FPS des 1 % d'images les plus lentes).</summary>
    public double Low1 { get; set; }
    /// <summary>Fin du trajet de l'image, vue par Windows (ms) ; 0 : non mesurable dans ce mode d'affichage. À montrer : <see cref="FullMs"/>.</summary>
    public double LatencyMs { get; set; }
    public double CpuAvg { get; set; }
    public HardwareLoad Load { get; set; }
    public double? CpuTempMax { get; set; }
    public double? GpuAvg { get; set; }
    public double? GpuTempMax { get; set; }
    /// <summary>Super Boost actif pendant la mesure.</summary>
    public bool Boost { get; set; }
    public string? AdaptiveNote { get; set; }
    /// <summary>Mode Latency actif pendant la mesure.</summary>
    public bool Latency { get; set; }
    /// <summary>Mode d'affichage le plus vu (« Bascule immédiate », « VSync », « Composée par Windows »).</summary>
    public string Display { get; set; } = "";
    /// <summary>Images par seconde quand la vue bouge vite, avec Radeon Boost et sans (<see cref="MotionGain"/>) ; null : non mesuré.</summary>
    public MotionResult? MotionOn { get; set; }
    public MotionResult? MotionOff { get; set; }
    /// <summary>Saccades : images bien plus longues que leurs voisines (plus de 2,5 fois la médiane et 10 ms de plus).</summary>
    public int Stutters { get; set; }
    /// <summary>
    /// Saccades normales, non comptées dans <see cref="Stutters"/> : compilation de shaders, chargement ou sauvegarde du jeu,
    /// et changements de cadence (menu, carte, cinématique, écran de chargement : les images suivantes gardent un autre rythme).
    /// </summary>
    public int Normal { get; set; }
    /// <summary>Saccades par cause probable (voir <see cref="StutterProbe.Cause"/>).</summary>
    public Dictionary<string, int>? StutterCauses { get; set; }
    /// <summary>Courbe du temps d'image (ms) : moyenne et pire image par tranche, au plus 120 tranches ; null avant la 2.11 ou pour les anciennes parties.</summary>
    public float[]? FtAvg { get; set; }
    public float[]? FtMax { get; set; }
    /// <summary>Saccades par tranche de la courbe.</summary>
    public int[]? Hitches { get; set; }
    /// <summary>Empreinte des réglages graphiques du jeu en fin de partie (<see cref="GameConfig"/>) ; null : inconnus (aucun fichier de réglages trouvé, ou partie d'avant la 2.13).</summary>
    public string? Settings { get; set; }
    /// <summary>Empreinte de la génération d'images (réglage du jeu, AFMF du pilote AMD) ; null : inconnue.</summary>
    public string? FrameGen { get; set; }
    /// <summary>Réglages graphiques ou génération d'images changés pendant la partie : elle n'est comparée à aucune autre.</summary>
    public bool SettingsChanged { get; set; }
    /// <summary>Génération d'images en clair (« dans le jeu (FSR3) », « AFMF du pilote », « Lossless Scaling ») ; « » : coupée ; null : inconnue.</summary>
    public string? FrameGenOn { get; set; }

    // ───── Enquêteur de saccades (2.17) ─────
    /// <summary>Épisodes de saccades avec leur cause (les plus marquants, dans l'ordre de la partie).</summary>
    public List<StutterIncident>? Incidents { get; set; }
    /// <summary>Saccades qui reviennent à intervalle fixe : période (s), sinon null.</summary>
    public double? Periodic { get; set; }
    /// <summary>Ce que Windows a noté pendant la partie (mises à jour, antivirus, disque…), lignes « 21:07 · … ».</summary>
    public List<string>? WinEvents { get; set; }

    // ───── Conditions de la partie, pour des comparaisons honnêtes (Labo, 2.17) ─────
    /// <summary>Processeur pris par les autres programmes (% moyen) et leurs accès disque (Mo/s moyens) ; OtherTop : le plus gourmand.</summary>
    public double? OtherCpu { get; set; }
    public double? OtherDisk { get; set; }
    public string? OtherTop { get; set; }
    /// <summary>Minutes hors du jeu (autre fenêtre au premier plan), non comptées dans les mesures.</summary>
    public double AwayMinutes { get; set; }
    public HardwareSignals Signals { get; set; }
    public ResourcePressure Pressure { get; set; }
    public GpuPowerReport Power { get; set; }
    /// <summary>Ancien indicateur combiné de température ou limite CPU, conservé pour les anciens journaux.</summary>
    public bool Throttled { get; set; }
    /// <summary>Pilote graphique, version de Windows et version du jeu pendant la partie (null : inconnus).</summary>
    public string? Driver { get; set; }
    public string? Os { get; set; }
    public string? Build { get; set; }
    /// <summary>Fréquence de l'écran principal (Hz, 0 : inconnue) et PC sur batterie.</summary>
    public int Hz { get; set; }
    public bool Battery { get; set; }

    public const int SeriesPoints = 120;

    /// <summary>Même partie reprise après une courte coupure : moyenne pondérée par la durée mesurée.</summary>
    public static PerfReport Merge(PerfReport? a, PerfReport b)
    {
        if (a == null || a.Minutes <= 0) return b;
        double wa = a.Minutes, wb = b.Minutes, t = wa + wb;
        double W(double x, double y) => (x * wa + y * wb) / t;
        var causes = a.StutterCauses == null && b.StutterCauses == null ? null : new Dictionary<string, int>();
        foreach (var d in new[] { a.StutterCauses, b.StutterCauses })
            if (d != null) foreach (var kv in d) causes![kv.Key] = causes.GetValueOrDefault(kv.Key) + kv.Value;
        var r = new PerfReport
        {
            Minutes = t, Fps = W(a.Fps, b.Fps), Low1 = Math.Min(a.Low1, b.Low1),
            Load = a.Load + b.Load,
            LatencyMs = a.LatencyMs > 0 && b.LatencyMs > 0 ? W(a.LatencyMs, b.LatencyMs) : Math.Max(a.LatencyMs, b.LatencyMs),
            CpuAvg = W(a.CpuAvg, b.CpuAvg), GpuAvg = a.GpuAvg != null && b.GpuAvg != null ? W(a.GpuAvg.Value, b.GpuAvg.Value) : b.GpuAvg ?? a.GpuAvg,
            CpuTempMax = Max(a.CpuTempMax, b.CpuTempMax), GpuTempMax = Max(a.GpuTempMax, b.GpuTempMax),
            Boost = b.Boost, AdaptiveNote = b.AdaptiveNote ?? a.AdaptiveNote,
            Latency = b.Latency, Display = b.Display.Length > 0 ? b.Display : a.Display,
            Stutters = a.Stutters + b.Stutters, Normal = a.Normal + b.Normal, StutterCauses = causes,
            MotionOn = MotionResult.Merge(a.MotionOn, b.MotionOn), MotionOff = MotionResult.Merge(a.MotionOff, b.MotionOff),
            Settings = b.Settings ?? a.Settings, FrameGen = b.FrameGen ?? a.FrameGen,
            SettingsChanged = a.SettingsChanged || b.SettingsChanged || GameConfig.Differs(a.Settings, b.Settings) || GameConfig.Differs(a.FrameGen, b.FrameGen),
            FrameGenOn = b.FrameGenOn ?? a.FrameGenOn,
            Incidents = a.Incidents == null && b.Incidents == null ? null : (a.Incidents ?? new()).Concat(b.Incidents ?? new()).OrderByDescending(i => i.Count * Math.Max(1, i.WorstMs)).Take(12).OrderBy(i => i.At).ToList(),
            Periodic = b.Periodic ?? a.Periodic,
            WinEvents = a.WinEvents == null && b.WinEvents == null ? null : (a.WinEvents ?? new()).Concat(b.WinEvents ?? new()).Distinct().Take(8).ToList(),
            OtherCpu = a.OtherCpu != null && b.OtherCpu != null ? W(a.OtherCpu.Value, b.OtherCpu.Value) : b.OtherCpu ?? a.OtherCpu,
            OtherDisk = a.OtherDisk != null && b.OtherDisk != null ? W(a.OtherDisk.Value, b.OtherDisk.Value) : b.OtherDisk ?? a.OtherDisk,
            OtherTop = b.OtherTop ?? a.OtherTop,
            AwayMinutes = a.AwayMinutes + b.AwayMinutes,
            Throttled = a.Throttled || b.Throttled,
            Signals = a.Signals + b.Signals,
            Pressure = a.Pressure + b.Pressure,
            Power = a.Power.Merge(b.Power),
            Driver = b.Driver ?? a.Driver, Os = b.Os ?? a.Os, Build = b.Build ?? a.Build,
            Hz = b.Hz > 0 ? b.Hz : a.Hz, Battery = a.Battery || b.Battery,
        };
        if (a.FtAvg != null && b.FtAvg != null && a.FtMax != null && b.FtMax != null)
        {
            var avg = a.FtAvg.Concat(b.FtAvg).ToList();
            var max = a.FtMax.Concat(b.FtMax).ToList();
            var hit = (a.Hitches ?? new int[a.FtAvg.Length]).Concat(b.Hitches ?? new int[b.FtAvg.Length]).ToList();
            (r.FtAvg, r.FtMax, r.Hitches) = Downsample(avg, max, hit, SeriesPoints);
        }
        else (r.FtAvg, r.FtMax, r.Hitches) = (b.FtAvg ?? a.FtAvg, b.FtMax ?? a.FtMax, b.Hitches ?? a.Hitches);
        return r;
    }

    /// <summary>Résume une courbe en au plus <paramref name="points"/> tranches : moyenne des moyennes, pire des pires, somme des saccades.</summary>
    public static (float[] Avg, float[] Max, int[] Hitches) Downsample(IReadOnlyList<float> avg, IReadOnlyList<float> max, IReadOnlyList<int> hitches, int points)
    {
        int n = avg.Count;
        int size = Math.Max(1, (int)Math.Ceiling(n / (double)points));
        int count = (n + size - 1) / size;
        var a = new float[count]; var m = new float[count]; var h = new int[count];
        for (int i = 0; i < count; i++)
        {
            int from = i * size, to = Math.Min(n, from + size);
            double sum = 0; float worst = 0; int hits = 0;
            for (int j = from; j < to; j++) { sum += avg[j]; worst = Math.Max(worst, max[j]); hits += j < hitches.Count ? hitches[j] : 0; }
            a[i] = (float)Math.Round(sum / (to - from), 1);
            m[i] = (float)Math.Round(worst, 1);
            h[i] = hits;
        }
        return (a, m, h);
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
    /// <summary>Stutters : saccades de la partie en cours (-1 : pas de partie suivie) ; StutterCause / StutterAt : la dernière.
    /// FullMs : latence estimée du clic à l'écran (0 : impossible à estimer).</summary>
    public record Live(int Pid, FrameTrace.Stats? Frames, double Cpu, double? CpuTemp, double? Gpu, double? GpuTemp,
        int Stutters = -1, string? StutterCause = null, DateTime StutterAt = default, double? GpuHotspot = null, double FullMs = 0);

    public event Action<Live>? Updated;
    public Live? Last { get; private set; }
    internal sealed record Reading(Live Value, long Time, int? Adapter);
    internal volatile Reading? AdaptiveReading;
    /// <summary>Le moteur d'images tourne.</summary>
    public bool Measuring => _trace != null;
    /// <summary>Raison si les images ne peuvent pas être mesurées (vide sinon).</summary>
    public string Problem { get; private set; } = "";

    private FrameTrace? _trace;
    private Timer? _timer;
    private readonly object _lifecycle = new();
    private bool _disposed;
    private int _tick;
    internal int SamplingTicks => Volatile.Read(ref _tick);
    private long _prevIdle, _prevKernel, _prevUser;
    private double _cpu;
    private double? _gpu, _gpuTemp, _gpuHot;
    private readonly SamplingGate _sampling;
    public GameStats()
    {
        _sampling = new SamplingGate(run =>
        {
            try { _timer?.Change(run ? 0 : Timeout.Infinite, run ? 500 : Timeout.Infinite); }
            catch (ObjectDisposedException) { /* fermeture simultanée */ }
        });
    }

    private void Wake() => _sampling.Wake();
    internal void SettingsChanged() => Wake();

    // Partie en cours : accumulation pour le rapport de fin.
    private sealed class Acc
    {
        public int Pid;
        public long Cursor;
        public readonly List<(double Ft, double Lat)> Batch = new();
        public readonly int[] Hist = new int[1000];
        public long Frames;
        public double FtSum, LatSum, CpuSum, GpuSum;
        public long LatN;
        public int Seconds, GpuN;
        public HardwareLoad Load;
        public double? CpuTempMax, GpuTempMax;
        public bool Boost, Latency;
        public string? AdaptiveNote;
        public readonly Dictionary<string, int> Modes = new();
        // Saccades : temps d'image récents (médiane glissante), courbe par seconde, causes.
        public readonly double[] Recent = new double[240];
        public readonly double[] Sorted = new double[240];
        public int RecentN, RecentPos;
        public bool InStutter;
        public int Stutters, Normal;
        /// <summary>Saccade en fin de seconde : médiane d'avant et durée lente déjà vue, la suite décide (0 : aucune).</summary>
        public double Pending, PendingSlow;
        public readonly Dictionary<string, int> Causes = new();
        public readonly List<float> SecAvg = new(), SecMax = new();
        public readonly List<int> SecHitch = new();
        public string? LastCause;
        public DateTime LastStutter;
        public double LastWorst;
        // Enquêteur et conditions de la partie.
        public readonly List<StutterDetective.Mark> Marks = new();
        public double OtherCpuSum, OtherDiskSum;
        public int CtxN, AwaySeconds, HotSeconds, ExternalSeconds;
        public HardwareSignals Signals;
        public ResourcePressure Pressure;
        public GpuPowerReport Power;
        public volatile List<AmdPower>? InitialLimits;
        public string? External;
        public readonly Dictionary<string, double> OtherTop = new();
        /// <summary>Réglages du jeu au début de la partie (lus en arrière-plan).</summary>
        public volatile GameConfig.Print? Start;
        public readonly MotionGain Motion = new(Stopwatch.Frequency);
    }
    private readonly Dictionary<string, Acc> _acc = new();
    private readonly object _gate = new();
    private StutterProbe? _probe;
    private MotionProbe? _motion;

    /// <summary>
    /// Ajoute les images d'une seconde : temps moyen, histogramme, latence, et saccades — image de plus de 2,5 fois la
    /// médiane des 240 précédentes et d'au moins 10 ms de plus (au-delà d'une seconde : pause, chargement ou jeu réduit,
    /// non compté). Une série d'images lentes d'affilée compte pour une saccade. Changement de cadence (menu, carte,
    /// cinématique, écran de chargement : les images qui suivent gardent un rythme 1,5 fois plus lent ou plus rapide) :
    /// saccade normale, non comptée. Renvoie le nombre de saccades.
    /// </summary>
    private static int Feed(Acc acc, List<(double Ft, double Lat)> got)
    {
        int hitches = 0;
        if (acc.Pending > 0)
        {
            switch (Shift(got, 0, acc.Pending, ref acc.PendingSlow))
            {
                case true: acc.Normal++; acc.Pending = 0; break;
                case false: hitches++; acc.Pending = 0; break;
            }
        }
        double median = 0;
        if (acc.RecentN >= 60)
        {
            Array.Copy(acc.Recent, acc.Sorted, acc.RecentN);
            Array.Sort(acc.Sorted, 0, acc.RecentN);
            median = acc.Sorted[acc.RecentN / 2];
        }
        double sum = 0, worst = 0;
        for (int i = 0; i < got.Count; i++)
        {
            var (ft, lat) = got[i];
            acc.Frames++; acc.FtSum += ft;
            acc.Hist[Bin(ft)]++;
            if (!double.IsNaN(lat)) { acc.LatSum += lat; acc.LatN++; }
            sum += ft;
            worst = Math.Max(worst, Math.Min(ft, 1000));
            bool stutter = median > 0 && ft <= 1000 && ft > 2.5 * median && ft - median >= 10;
            if (stutter && !acc.InStutter)
            {
                double slow = ft;
                switch (Shift(got, i + 1, median, ref slow))
                {
                    case true: acc.Normal++; break;
                    case false: hitches++; break;
                    default: acc.Pending = median; acc.PendingSlow = slow; break;   // la seconde suivante décide
                }
            }
            acc.InStutter = stutter;
            if (ft <= 1000)
            {
                acc.Recent[acc.RecentPos] = ft;
                acc.RecentPos = (acc.RecentPos + 1) % acc.Recent.Length;
                if (acc.RecentN < acc.Recent.Length) acc.RecentN++;
            }
        }
        acc.LastWorst = worst;
        if (got.Count > 0)
        {
            acc.SecAvg.Add((float)(sum / got.Count));
            acc.SecMax.Add((float)worst);
            acc.SecHitch.Add(hitches);
        }
        acc.Stutters += hitches;
        return hitches;
    }

    /// <summary>
    /// Après une saccade, changement de cadence ? true si les images restent lentes plus de 1,5 s (menu ou cinématique
    /// plus lents que le jeu, écran de chargement), ou si les 30 images qui suivent la série lente ont un autre rythme
    /// qu'avant (médiane 1,5 fois plus lente ou plus rapide). null : pas encore assez d'images, <paramref name="slow"/>
    /// garde la durée lente déjà vue.
    /// </summary>
    private static bool? Shift(List<(double Ft, double Lat)> got, int from, double median, ref double slow)
    {
        int i = from;
        while (i < got.Count && got[i].Ft > 2.5 * median && got[i].Ft - median >= 10)
        {
            slow += Math.Min(got[i].Ft, 1000);
            if (slow >= 1500) return true;
            i++;
        }
        int n = Math.Min(30, got.Count - i);
        if (n < 10) return null;
        Span<double> next = stackalloc double[n];
        for (int k = 0; k < n; k++) next[k] = got[i + k].Ft;
        next.Sort();
        double m = next[n / 2];
        return m > median * 1.5 || m < median / 1.5;
    }

    /// <summary>Saccades de la seconde dues au jeu lui-même (shaders, chargement, sauvegarde) : retirées du compte.</summary>
    private static void Normalize(Acc acc, int hitches)
    {
        acc.Stutters -= hitches;
        acc.Normal += hitches;
        if (acc.SecHitch.Count > 0) acc.SecHitch[^1] -= hitches;
    }

    public void Start()
    {
        lock (_lifecycle)
        {
            if (_disposed || _timer != null) return;
            _timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
            App.Play.SessionStarted += Wake;
            App.Play.PerfAtEnd = Report;
        }
        // Le premier rappel immédiat doit pouvoir prendre le verrou.
        _sampling.Attach();
    }

    /// <summary>Demande la mesure (affichage en jeu, test) ; à libérer avec <see cref="Release"/>.</summary>
    public void Want() => _sampling.Wake(client: true);

    /// <summary>
    /// Génération d'images connue pour la partie du processus : réglage du jeu lu au début de la partie, ou génération du
    /// pilote vue en direct. Vide : coupée ; null : inconnue.
    /// </summary>
    public string? FrameGenFor(int pid)
    {
        lock (_gate)
            foreach (var acc in _acc.Values)
                if (acc.Pid == pid) return FrameGen(acc);
        return null;
    }

    private static string? FrameGen(Acc acc) => acc.Start?.FrameGenOn is { Length: > 0 } game ? game : acc.External ?? acc.Start?.FrameGenOn;
    public void Release() => _sampling.Release();

    private void Tick()
    {
        if (!Monitor.TryEnter(_lifecycle)) return;
        try
        {
            if (_disposed) return;
            _tick++;
            int generation = _sampling.Generation;
            var games = App.Play.Running();
            bool needed = _sampling.ShouldSample(generation, App.Settings.Stats.Enabled, games.Count > 0);
            if (!needed) { StopEngine(); return; }
            if (_trace == null && !StartEngine()) return;
            bool freshCpu = _tick % 2 == 0 && ReadSensors();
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
            if (games.Count > 1 && ProcessUtil.ForegroundPid() is int front && active.Any(a => a.Pid == front)
                && games.Any(g => g.Pids.Contains(front))) pid = front;
            var frames = pid > 0 ? _trace.Read(pid, 1.0) : null;

            // Accumulation pour le rapport de la partie (une fois par seconde).
            if (_tick % 2 == 0)
            {
                SystemSecond? sec = null;
                if (games.Count > 0)
                {
                    var pids = new HashSet<int>(games.Where(g => games.Count == 1 || g.Pids.Contains(pid)).SelectMany(g => g.Pids));
                    if (pid > 0) pids.Add(pid);
                    try { sec = (_probe ??= new StutterProbe()).Sample(pids, freshCpu ? _cpu : -1, _gpu, CpuTemp.Value, _gpuTemp, _gpuHot, pid); } catch (Exception e) { Log.Error("Sonde des saccades", e); }
                }
                else if (_probe != null) { _probe.Dispose(); _probe = null; }
                List<MotionGain.Slot> moves = [];
                if (games.Any(g => g.Key.StartsWith("pc:")))
                    try { moves = (_motion ??= new MotionProbe()).Take(pid); } catch (Exception e) { Log.Error("Mouvement de la vue", e); }
                else if (_motion != null) { _motion.Dispose(); _motion = null; }
                int fg = ProcessUtil.ForegroundAppPid();
                lock (_gate)
                    foreach (var g in games)
                    {
                        if (!_acc.TryGetValue(g.Key, out var acc)) { _acc[g.Key] = acc = new Acc(); ReadStart(acc, g.Key, _adapter.HasValue); }
                        int gp = active.FirstOrDefault(a => g.Pids.Contains(a.Pid)).Pid;
                        if (gp == 0 && games.Count == 1 && pid > 0 && pid == ProcessUtil.ForegroundPid()) gp = pid;
                        if (gp == 0) continue;
                        if (gp != acc.Pid) { acc.Pid = gp; acc.Cursor = 0; }
                        var got = _trace.Take(gp, ref acc.Cursor, acc.Batch);
                        if (got.Count == 0) continue;
                        if (games.Count > 1 && gp != pid) { acc.AwaySeconds++; continue; }
                        // Hors du jeu (autre fenêtre au premier plan) : ni mesures ni saccades, le jeu tourne souvent au ralenti.
                        if (fg != 0 && fg != gp && !g.Pids.Contains(fg) && _probe?.Related(fg, gp) != true) { acc.AwaySeconds++; continue; }
                        int hitches = Feed(acc, got);
                        if (_motion != null && g.Key.StartsWith("pc:"))
                        {
                            if (_motion.Changed) acc.Motion.Forget();
                            acc.Motion.Add(moves, _motion.Boost);
                            acc.Motion.Judge((from, to) => _trace.Starts(gp, from, to));
                        }
                        // Mesurer les coïncidences avant tout classement pour éviter un biais circulaire.
                        if (sec != null) acc.Pressure = acc.Pressure.Observe(sec, hitches > 0);
                        string cause = hitches > 0 && sec != null ? StutterProbe.Cause(sec) : "unknown";
                        if (hitches > 0 && StutterProbe.Normal(cause)) { Normalize(acc, hitches); hitches = 0; }
                        if (hitches > 0)
                        {
                            acc.Causes[cause] = acc.Causes.GetValueOrDefault(cause) + hitches;
                            acc.LastCause = cause;
                            acc.LastStutter = DateTime.Now;
                            if (acc.Marks.Count < 4000) acc.Marks.Add(new StutterDetective.Mark(DateTime.Now, hitches, acc.LastWorst, cause, sec == null ? null : StutterDetective.Detail(sec, cause)));
                        }
                        if (sec != null)
                        {
                            acc.CtxN++;
                            acc.OtherCpuSum += sec.OtherCpuPercent;
                            acc.OtherDiskSum += sec.OtherDiskMBps;
                            if (sec.TopCpuName != null && sec.TopCpuPercent >= 2) acc.OtherTop[sec.TopCpuName] = acc.OtherTop.GetValueOrDefault(sec.TopCpuName) + sec.TopCpuPercent;
                            acc.Signals = acc.Signals.Observe(sec, SensorClock);
                            if (HardwareSignals.High(sec) || sec.CpuLimited) acc.HotSeconds++;
                            if (sec.ExternalFrameGen != null) { acc.ExternalSeconds++; acc.External = sec.ExternalFrameGen; }
                        }
                        acc.Power = acc.Power.Observe(_adapter, _boardWatts, SensorClock, _gpu, hitches > 0);
                        acc.Seconds++;
                        if (freshCpu) acc.Load = acc.Load.Observe(_cpu, _gpu, hitches > 0);
                        acc.CpuSum += _cpu;
                        if (_gpu is double gu) { acc.GpuSum += gu; acc.GpuN++; }
                        acc.CpuTempMax = Max(acc.CpuTempMax, CpuTemp.Value);
                        acc.GpuTempMax = Max(acc.GpuTempMax, _gpuTemp);
                        var note = App.GameBoost.AdaptiveNote(gp);
                        if (note != null) acc.AdaptiveNote = note;
                        acc.Boost = App.Boost.IsActive && (!App.Boost.Adaptive || note != null && App.GameBoost.MeasuredBoost);
                        acc.Latency = App.Latency.IsActive;
                        if (frames?.Mode is { Length: > 0 } m && gp == pid) acc.Modes[m] = acc.Modes.GetValueOrDefault(m) + 1;
                    }
            }

            // Saccades de la partie affichée (pour l'affichage en jeu et le panneau Mesures).
            int stutters = -1; string? lastCause = null, key = null, frameGen = null; DateTime lastAt = default;
            lock (_gate)
                foreach (var (k, acc) in _acc)
                    if (acc.Pid == pid && pid > 0) { stutters = acc.Stutters; lastCause = acc.LastCause; lastAt = acc.LastStutter; key = k; frameGen = FrameGen(acc); break; }
            double full = frames == null ? 0 : FullLatency.Estimate(frames.LatencyMs, frames.Fps, frameGen, key);
            Last = new Live(pid, frames, _cpu, CpuTemp.Value, _gpu, _gpuTemp, stutters, lastCause, lastAt, _gpuHot, full);
            if (freshCpu) AdaptiveReading = new(Last, Environment.TickCount64, _adapter);
            Updated?.Invoke(Last);
        }
        catch (Exception e) { Log.Error("Mesures en jeu", e); }
        finally { Monitor.Exit(_lifecycle); }
    }

    private static double? Max(double? a, double? b) => a == null ? b : b == null ? a : Math.Max(a.Value, b.Value);

    // Histogramme des temps d'image : pas de 1 %, de 0,1 ms à ~2 s.
    private static int Bin(double ms) => Math.Clamp((int)(Math.Log(Math.Max(ms, 0.1) / 0.1) / Math.Log(1.01)), 0, 999);
    private static double BinMs(int i) => 0.1 * Math.Pow(1.01, i + 0.5);

    /// <summary>Réglages du jeu au début de la partie, comparés à ceux de la fin (<see cref="Report"/>).</summary>
    private static void ReadStart(Acc acc, string key, bool amd) => Task.Run(async () =>
    {
        // Lecture hors du verrou de collecte. Aucune interrogation du réglage à chaque image.
        if (amd)
        {
            try { acc.InitialLimits = Amd.ReadPowerLimits(); }
            catch (Exception e) { Log.Error("Limite AMD au début du suivi", e); }
        }
        try
        {
            // Index de la liste publique sans téléchargement : relu une seule fois s'il date d'avant les emplacements de réglages.
            await SaveFinder.PrepareAsync(App.Library.Snapshot().ToList(), allowDownload: false);
            acc.Start = GameConfig.Read(key);
        }
        catch (Exception e) { Log.Error("Réglages du jeu au début de la partie", e); }
    });

    /// <summary>Rapport de la partie qui se termine (appelé par le journal de jeu), avec l'empreinte des réglages du jeu.</summary>
    private PerfReport? Report(PlaySession s)
    {
        Acc? acc;
        lock (_gate) { _acc.Remove(s.Key, out acc); }
        if (acc == null || Build(acc) is not { } report) return null;
        if (report.MotionOn != null) Log.Info($"Vue en mouvement avec Radeon Boost ({s.Name}) : {acc.Motion.Describe(true)}.");
        if (report.MotionOff != null) Log.Info($"Vue en mouvement sans Radeon Boost ({s.Name}) : {acc.Motion.Describe(false)}.");
        try
        {
            var end = GameConfig.Read(s.Key);
            report.Settings = end.Settings;
            report.FrameGen = end.FrameGen;
            report.FrameGenOn = end.FrameGenOn;
            if (acc.External != null && acc.ExternalSeconds * 4 >= Math.Max(1, acc.Seconds))
                report.FrameGenOn = string.IsNullOrEmpty(report.FrameGenOn) ? acc.External : report.FrameGenOn + " + " + acc.External;
            report.SettingsChanged = acc.Start is { } start && (GameConfig.Differs(start.Settings, end.Settings) || GameConfig.Differs(start.FrameGen, end.FrameGen));
            if (report.SettingsChanged) Log.Info($"Réglages de {s.Name} changés pendant la partie : elle ne sera comparée à aucune autre.");
        }
        catch (Exception e) { Log.Error("Réglages du jeu en fin de partie", e); }
        if (report.Power.Adapter is int adapter)
        {
            if (acc.InitialLimits is { } limits)
                report.Power = report.Power with { StartOffset = GpuPowerReport.Offset(limits, adapter) };
            try { report.Power = report.Power with { EndOffset = GpuPowerReport.Offset(Amd.ReadPowerLimits(), adapter) }; }
            catch (Exception e) { Log.Error("Limite AMD en fin de suivi", e); }
        }
        try
        {
            report.Driver = PcEnv.GpuDriver();
            report.Os = PcEnv.OsBuild();
            report.Hz = PcEnv.RefreshHz();
            report.Battery = PcEnv.OnBattery();
            if (s.Key.StartsWith("pc:") && App.Library.Snapshot().FirstOrDefault(g => "pc:" + g.Id == s.Key) is { } game) report.Build = PcEnv.GameBuild(game);
            var events = StutterDetective.WindowsEvents(s.Start, DateTime.Now);
            report.WinEvents = events.Count > 0 ? events : null;
        }
        catch (Exception e) { Log.Error("Conditions de la partie", e); }
        return report;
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
            _trace.Take(pid, ref acc.Cursor, acc.Batch);   // on part de maintenant
            for (int s = 0; s < seconds; s++)
            {
                await Task.Delay(1000, ct);
                progress?.Invoke(s + 1);
                var trace = _trace;
                if (trace == null) return null;
                var got = trace.Take(pid, ref acc.Cursor, acc.Batch);
                if (got.Count == 0) continue;
                Feed(acc, got);
                acc.Seconds++;
                acc.CpuSum += _cpu;
                if (_gpu is double gu) { acc.GpuSum += gu; acc.GpuN++; }
                acc.CpuTempMax = Max(acc.CpuTempMax, CpuTemp.Value);
                acc.GpuTempMax = Max(acc.GpuTempMax, _gpuTemp);
                if (Last?.Frames?.Mode is { Length: > 0 } m) acc.Modes[m] = acc.Modes.GetValueOrDefault(m) + 1;
            }
            acc.Boost = App.Boost.IsActive; acc.Latency = App.Latency.IsActive;
            var measured = Build(acc);
            if (measured != null) { measured.MeasuredPid = pid; measured.FrameGenOn = FrameGenFor(pid); }
            return measured;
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
        var (ftAvg, ftMax, hit) = PerfReport.Downsample(acc.SecAvg, acc.SecMax, acc.SecHitch, PerfReport.SeriesPoints);
        return new PerfReport
        {
            Stutters = acc.Stutters,
            Normal = acc.Normal,
            StutterCauses = acc.Causes.Count > 0 ? new Dictionary<string, int>(acc.Causes) : null,
            FtAvg = ftAvg.Length >= 2 ? ftAvg : null, FtMax = ftAvg.Length >= 2 ? ftMax : null, Hitches = ftAvg.Length >= 2 ? hit : null,
            Minutes = acc.Seconds / 60.0,
            Fps = acc.Frames * 1000.0 / acc.FtSum,
            Low1 = p99 > 0 ? 1000.0 / p99 : 0,
            LatencyMs = acc.LatN > acc.Frames / 4 ? acc.LatSum / acc.LatN : 0,
            CpuAvg = acc.CpuSum / acc.Seconds,
            Load = acc.Load,
            GpuAvg = acc.GpuN > 0 ? acc.GpuSum / acc.GpuN : null,
            CpuTempMax = acc.CpuTempMax, GpuTempMax = acc.GpuTempMax,
            Boost = acc.Boost, AdaptiveNote = acc.AdaptiveNote, Latency = acc.Latency,
            Display = acc.Modes.Count > 0 ? acc.Modes.MaxBy(m => m.Value).Key : "",
            Incidents = acc.Marks.Count > 0 ? StutterDetective.Group(acc.Marks) : null,
            Periodic = StutterDetective.Period(acc.Marks),
            OtherCpu = acc.CtxN > 0 ? Math.Round(acc.OtherCpuSum / acc.CtxN, 1) : null,
            OtherDisk = acc.CtxN > 0 ? Math.Round(acc.OtherDiskSum / acc.CtxN, 1) : null,
            OtherTop = acc.OtherTop.Count > 0 ? acc.OtherTop.MaxBy(kv => kv.Value).Key : null,
            AwayMinutes = Math.Round(acc.AwaySeconds / 60.0, 1),
            Throttled = acc.HotSeconds >= 30 && acc.HotSeconds * 10 >= acc.Seconds,
            Signals = acc.Signals,
            Pressure = acc.Pressure,
            Power = acc.Power,
            MotionOn = acc.Motion.Result(true), MotionOff = acc.Motion.Result(false),
        };
    }

    private long _nextTraceAttempt;
    internal bool IsolatedTrace { get; set; }

    private bool StartEngine()
    {
        // Windows peut autoriser ETW sans élévation (Utilisateurs du journal de performances).
        if (Environment.TickCount64 < _nextTraceAttempt) return false;
        var t = new FrameTrace(IsolatedTrace);
        if (!t.Start())
        {
            _nextTraceAttempt = Environment.TickCount64 + 30000;
            if (Problem != t.Error) Log.Info("Mesure des images : " + t.Error);
            Problem = t.Error;
            t.Dispose();
            return false;
        }
        _trace = t;
        Problem = "";
        CpuTemp.Start("mesures");
        Log.Info("Mesure des images démarrée.");
        return true;
    }

    private void StopEngine()
    {
        if (_trace == null) return;
        _trace.Dispose();
        _trace = null;
        _probe?.Dispose();
        _probe = null;
        _motion?.Dispose();
        _motion = null;
        CpuTemp.Stop("mesures");
        Last = null;
        AdaptiveReading = null;
        Log.Info("Mesure des images arrêtée.");
        if (!_disposed && ReferenceEquals(this, App.Perf) && System.Windows.Application.Current is App app)
            app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                () => App.Shell?.ResumeBackgroundRelease());
    }

    internal bool ReadSensors()
    {
        bool fresh = false;
        if (Native.GetSystemTimes(out long idle, out long kernel, out long user))
        {
            long dIdle = idle - _prevIdle, dTotal = kernel - _prevKernel + (user - _prevUser);
            fresh = _prevKernel != 0 && dTotal > 0;
            if (fresh) _cpu = Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100);
            _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
        }
        SensorClock = null;
        _adapter = null;
        _boardWatts = null;
        if (Amd.ReadGpuSensors() is { } amd)
        {
            _gpu = amd.Usage; _gpuTemp = amd.Temp; _gpuHot = amd.Hotspot; SensorClock = amd.Clock;
            _adapter = amd.Id; _boardWatts = amd.BoardWatts;
        }
        else if (Nvml.Read() is { } nv) { _gpu = nv.Usage; _gpuTemp = nv.Temp; _gpuHot = null; }
        else { _gpu = null; _gpuTemp = null; _gpuHot = null; }
        return fresh;
    }

    internal (double Cpu, double? Gpu) SensorLoad => (_cpu, _gpu);
    internal (double? Gpu, double? Hotspot) SensorTemperatures => (_gpuTemp, _gpuHot);
    internal int? SensorClock { get; private set; }
    internal int? SensorAdapter => _adapter;
    internal double? BoardWatts => _boardWatts;
    private int? _adapter;
    private double? _boardWatts;

    public void Dispose()
    {
        // Timer.Dispose ne termine pas les rappels déjà en cours ou en attente.
        lock (_lifecycle)
        {
            if (_disposed) return;
            _disposed = true;
            App.Play.SessionStarted -= Wake;
            Interlocked.Exchange(ref _timer, null)?.Dispose();
            // Play.Dispose lit encore le rapport de la dernière partie après cet arrêt.
            StopEngine();
        }
    }
}
