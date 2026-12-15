using System.Runtime.InteropServices;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Limite d'images intelligente du mode Latency.
/// Quand la carte graphique est saturée (95 % et plus), les images attendent en file avant d'être rendues : c'est ce délai
/// qui s'ajoute entre une action et son affichage. Pendant la partie, AstraHub relève chaque seconde les FPS du jeu (ETW)
/// et la charge de la carte (ADLX), et pose par Radeon Chill (minimum = maximum) une limite juste sous ce que la carte
/// tient : la file disparaît. La limite suit la scène (plus basse si la carte sature encore, plus haute quand elle se
/// repose) et ne dépasse jamais 97 % de la fréquence de l'écran. Jeu limité par le processeur : aucune limite, rien à gagner.
/// Chill et Anti-Lag ne peuvent pas être actifs ensemble (documentation ADLX) : Chill remplace Anti-Lag pendant la partie,
/// puis Chill et Anti-Lag reviennent exactement comme avant, à la fin de la partie, à l'arrêt du mode, ou au démarrage
/// suivant si AstraHub s'est arrêté brutalement (valeurs d'origine écrites sur disque avant toute modification).
/// </summary>
public sealed class SmartCap
{
    /// <summary>Charge à partir de laquelle la carte est saturée, et sous laquelle elle se repose.</summary>
    public const double Busy = 95, Calm = 82;
    /// <summary>Limite posée sous les FPS mesurés quand la carte sature, et charge visée sous la limite.</summary>
    public const double Margin = 0.94, Target = 90;
    /// <summary>Après une baisse, la limite devenue trop haute n'est pas réessayée pendant ce temps.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Relevé d'une seconde : FPS du jeu, charge de la carte, et charge ramenée à la fréquence qu'a la carte quand elle
    /// sature. Sous une limite, les cartes AMD baissent leur fréquence : la charge affichée reste haute alors que la carte
    /// a de la marge. Seule la charge ramenée à pleine fréquence dit s'il y a de la place pour plus d'images.
    /// </summary>
    public readonly record struct Sample(double Fps, double Gpu, double Load);

    private static string StatePath => Path.Combine(Path.GetDirectoryName(AppPaths.LatencyState)!, "smartcap_state.json");

    private readonly object _gate = new();
    private Timer? _timer;
    private int _pid;
    private string _name = "";
    private int? _cap;
    private int _floor = 30, _upper = 300;
    private int _refClock;               // fréquence de la carte quand elle sature (MHz)
    private int? _ceiling;               // limite qui vient d'échouer, pas réessayée avant _ceilingUntil
    private DateTime _ceilingUntil;
    private List<string> _keys = new();
    private bool _ready, _off, _wanted;
    private readonly List<Sample> _samples = new();

    /// <summary>État lisible (« limite 94 FPS… »), vide hors partie.</summary>
    public string Status { get; private set; } = "";
    public int? Cap => _cap;
    public event Action? Changed;

    /// <summary>Début de partie (ou jeu qui passe la main à un autre exécutable) : le jeu suivi est <paramref name="pid"/>.</summary>
    public void Start(int pid, string name)
    {
        lock (_gate)
        {
            _pid = pid;
            _name = name;
            if (_timer != null) return;
            _samples.Clear();
            _ready = _off = false;
            _refClock = 0;
            _ceiling = null;
            App.Perf.Want();   // mesure des images même pour un jeu que le journal ne suit pas
            _wanted = true;
            Status = "limite d'images : observation de la carte graphique";
            _timer = new Timer(_ => Tick(), null, 2000, 1000);
        }
        Changed?.Invoke();
    }

    /// <summary>Fin de partie ou arrêt du mode : Chill et Anti-Lag reviennent exactement comme avant.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            if (_wanted) { App.Perf.Release(); _wanted = false; }
            if (_cap != null) Log.Info($"Limite d'images : fin de {_name}, Radeon Chill et Anti-Lag remis comme avant.");
            Recover();
            _cap = null;
            _keys = new();
            _samples.Clear();
            _pid = 0;
            Status = "";
        }
        Changed?.Invoke();
    }

    private void Tick()
    {
        if (!Monitor.TryEnter(_gate)) return;
        bool changed = false;
        try
        {
            if (_timer == null || _off) return;
            if (!_ready) { changed = Prepare(); if (_off || !_ready) return; }
            // Génération d'images (FSR 3, DLSS, AFMF du pilote) : une limite du pilote dérègle la cadence des images générées.
            if (App.Perf.FrameGenFor(_pid) is { Length: > 0 } fg)
            {
                if (_cap != null) { Recover(); _cap = null; Log.Info($"Limite d'images : génération d'images active dans {_name}, limite retirée."); }
                string why = $"limite d'images non posée : génération d'images active ({fg}), Anti-Lag gardé";
                if (Status != why) { Status = why; changed = true; }
                _samples.Clear();
                return;
            }
            // Seulement le jeu au premier plan : en Alt+Tab, beaucoup de jeux ralentissent exprès (15 FPS en fond).
            var live = App.Perf.Last;
            if (live?.Frames is not { Frames: >= 10 } f || live.Pid != _pid || ProcessUtil.ForegroundPid() != _pid) return;
            if (Amd.ReadGpuLoad() is not { } sensor) return;
            var (gpu, clock) = sensor;
            if (clock is int mhz && gpu >= Busy) _refClock = Math.Max(_refClock, mhz);
            double load = clock is int now && _refClock > 0 ? gpu * Math.Min(1, (double)now / _refClock) : gpu;
            _samples.Add(new Sample(f.Fps, gpu, load));
            if (_samples.Count > 20) _samples.RemoveAt(0);
            // Une limite posée doit se voir dans les FPS : sinon le pilote ne l'applique pas à ce jeu, tout est rendu.
            if (_cap is int set && Ignored(set, _samples))
            {
                Recover();
                _cap = null;
                _off = true;
                Status = "limite d'images sans effet dans ce jeu (le pilote ne l'applique pas) : Anti-Lag remis";
                Log.Info($"Limite d'images : {_name} dépasse la limite de {set} FPS, le pilote ne l'applique pas ; Radeon Chill et Anti-Lag remis comme avant.");
                changed = true;
                return;
            }
            int upper = _ceiling is int top && DateTime.UtcNow < _ceilingUntil ? Math.Max(_floor, Math.Min(_upper, top)) : _upper;
            int? next = Decide(_cap, _samples, _floor, upper);
            if (next == _cap || next is not int target) return;
            if (_cap is int old && target < old) { _ceiling = old - 1; _ceilingUntil = DateTime.UtcNow + Hold; }
            if (!Apply(target)) { _off = true; Status = "limite d'images refusée par le pilote : Anti-Lag gardé"; changed = true; return; }
            _samples.Clear();   // la carte se stabilise avec la nouvelle limite avant toute autre décision
            changed = true;
        }
        catch (Exception e) { Log.Error("Limite d'images", e); _off = true; }
        finally { Monitor.Exit(_gate); }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Une fois par partie : carte, plage de Chill, fréquence de l'écran, cas où la limite n'a pas sa place.</summary>
    private bool Prepare()
    {
        var keys = Amd.GameGpuKeys();
        var chill = Amd.Read(AmdSetting.ChillMax).Where(v => keys.Contains(v.Key)).ToList();
        if (chill.Count == 0) { _off = true; Status = Amd.Available ? "limite d'images : Radeon Chill indisponible sur cette carte" : ""; return true; }
        if (Amd.Read(AmdSetting.RadeonBoost).Any(v => keys.Contains(v.Key) && v.Value != 0))
        { _off = true; Status = "limite d'images non posée : Radeon Boost est activé dans Adrenalin"; return true; }
        _keys = chill.Select(v => v.Key).ToList();
        int hz = GameScreenHz();
        _floor = Math.Max(30, chill.Max(v => v.Min));
        _upper = Math.Max(_floor, Math.Min(chill.Min(v => v.Max), hz > 0 ? (int)Math.Floor(hz * 0.97) : 300));
        _ready = true;
        Status = "limite d'images : prête, posée dès que la carte graphique sature";
        return true;
    }

    // ───────────── Décision (sans effet de bord, testée sur banc) ─────────────
    /// <summary>
    /// Nouvelle limite d'après les relevés depuis le dernier changement (un par seconde, le plus récent en dernier) :
    /// <list type="bullet">
    /// <item>pas de limite : posée à 94 % des FPS quand la carte sature 3 s de suite ;</item>
    /// <item>la carte sature encore et le jeu n'atteint plus la limite (scène plus lourde) : baissée de la même façon ;</item>
    /// <item>limite tenue, charge à pleine fréquence ≤ 82 % pendant 8 s (scène plus légère) : remontée pour viser 90 % ;</item>
    /// <item>limite tenue, charge à pleine fréquence sous 90 % depuis 20 s : 5 % de plus (approche douce de la bonne limite).</item>
    /// </list>
    /// Toujours entre <paramref name="floor"/> et <paramref name="upper"/>. null : pas de limite.
    /// </summary>
    public static int? Decide(int? cap, IReadOnlyList<Sample> s, int floor, int upper)
    {
        if (s.Count < 3) return cap;
        upper = Math.Max(floor, upper);
        int Clamp(double v) => (int)Math.Clamp(Math.Floor(v), floor, upper);
        var last3 = s.Skip(s.Count - 3).ToList();
        double fps = last3.Select(x => x.Fps).OrderBy(x => x).ElementAt(1);
        bool busy = last3.All(x => x.Gpu >= Busy);
        if (cap is not int c) return busy && fps * Margin >= floor ? Clamp(fps * Margin) : null;
        if (busy && fps < c * 0.97) { int lower = Clamp(fps * Margin); return lower < c ? lower : c; }
        if (c >= upper) return c;
        if (s.Count >= 8)
        {
            var last8 = s.Skip(s.Count - 8).ToList();
            if (last8.All(x => x.Fps >= c * 0.95 && x.Load <= Calm))
            {
                double load = Math.Max(1, last8.Average(x => x.Load));
                int higher = Clamp(Math.Min(c * 1.5, c * Target / load));
                if (higher > c) return higher;
            }
        }
        if (s.Count >= 20 && s.All(x => x.Fps >= c * 0.95 && x.Load < Target))
        {
            int probe = Clamp(Math.Max(c + 1, c * 1.05));
            if (probe > c) return probe;
        }
        return c;
    }

    /// <summary>Limite posée mais FPS nettement au-dessus pendant 5 s : le pilote ne l'applique pas à ce jeu.</summary>
    public static bool Ignored(int cap, IReadOnlyList<Sample> s) => s.Count >= 5 && s.Skip(s.Count - 5).All(x => x.Fps > cap * 1.05);

    // ───────────── Pilote ─────────────
    /// <summary>Réglages d'origine d'une carte, écrits avant la limite.</summary>
    public sealed class Saved
    {
        public string Key { get; set; } = "";
        public int AntiLag { get; set; } = -1;   // -1 : Anti-Lag non pris en charge
        public int Chill { get; set; }
        public int Min { get; set; }
        public int Max { get; set; }
    }

    private bool Apply(int target)
    {
        if (_cap == null)
        {
            // Valeurs d'origine écrites sur disque avant la moindre modification.
            var antiLag = Amd.Read(AmdSetting.AntiLag);
            var chill = Amd.Read(AmdSetting.Chill);
            var min = Amd.Read(AmdSetting.ChillMin);
            var max = Amd.Read(AmdSetting.ChillMax);
            var saved = new List<Saved>();
            foreach (string key in _keys)
            {
                if (chill.FirstOrDefault(v => v.Key == key) is not { } c || min.FirstOrDefault(v => v.Key == key) is not { } lo
                    || max.FirstOrDefault(v => v.Key == key) is not { } hi) continue;
                saved.Add(new Saved { Key = key, AntiLag = antiLag.FirstOrDefault(v => v.Key == key)?.Value ?? -1, Chill = c.Value, Min = lo.Value, Max = hi.Value });
            }
            // Sans sauvegarde sur disque, rien n'est modifié : la remise en état doit rester possible même après un arrêt brutal.
            if (saved.Count == 0 || !Store.Save(StatePath, saved)) return false;
            foreach (var s in saved)
            {
                SetPair(s.Key, s.Min, s.Max, target, target);
                Amd.Write(AmdSetting.Chill, 1, s.Key);   // le pilote coupe Anti-Lag de lui-même
            }
            bool ok = saved.All(s => Amd.Read(AmdSetting.Chill).FirstOrDefault(v => v.Key == s.Key)?.Value == 1
                && Amd.Read(AmdSetting.ChillMax).FirstOrDefault(v => v.Key == s.Key)?.Value == target);
            if (!ok) { Recover(); return false; }
            _cap = target;
            Status = $"limite {target} FPS : la carte graphique saturait, la file d'images est retirée";
            Log.Info($"Limite d'images : {_name}, carte graphique saturée → {target} FPS (Radeon Chill, Anti-Lag rendu à la fin).");
            return true;
        }
        foreach (string key in _keys) SetPair(key, _cap.Value, _cap.Value, target, target);
        Log.Info($"Limite d'images : {_cap} → {target} FPS.");
        _cap = target;
        Status = $"limite {target} FPS : ajustée à la scène";
        return true;
    }

    /// <summary>Minimum et maximum de Chill passés de (a, b) à (c, d) sans jamais avoir un minimum au-dessus du maximum.</summary>
    private static void SetPair(string key, int curMin, int curMax, int newMin, int newMax)
    {
        foreach (var (setting, value) in PairOrder(curMin, curMax, newMin, newMax)) Amd.Write(setting, value, key);
    }

    /// <summary>Ordre d'écriture du minimum et du maximum : le maximum d'abord quand le nouveau minimum dépasse l'ancien maximum.</summary>
    public static (AmdSetting, int)[] PairOrder(int curMin, int curMax, int newMin, int newMax) => newMin > curMax
        ? new[] { (AmdSetting.ChillMax, newMax), (AmdSetting.ChillMin, newMin) }
        : new[] { (AmdSetting.ChillMin, newMin), (AmdSetting.ChillMax, newMax) };

    /// <summary>
    /// Remet Chill (activé, minimum, maximum) puis Anti-Lag comme avant la limite, d'après le fichier écrit avant toute
    /// modification. Appelé en fin de partie et au démarrage d'AstraHub (arrêt brutal pendant une partie).
    /// </summary>
    public static void Recover()
    {
        if (!File.Exists(StatePath)) return;
        try
        {
            var saved = Store.Load<List<Saved>>(StatePath);
            var min = Amd.Read(AmdSetting.ChillMin);
            var max = Amd.Read(AmdSetting.ChillMax);
            bool ok = true;
            foreach (var s in saved)
            {
                int curMin = min.FirstOrDefault(v => v.Key == s.Key)?.Value ?? s.Min, curMax = max.FirstOrDefault(v => v.Key == s.Key)?.Value ?? s.Max;
                SetPair(s.Key, curMin, curMax, s.Min, s.Max);
                Amd.Write(AmdSetting.Chill, s.Chill, s.Key);
                if (s.AntiLag >= 0) Amd.Write(AmdSetting.AntiLag, s.AntiLag, s.Key);
                // Carte absente (retirée, pilote réinstallé) : rien à remettre.
                var chill = Amd.Read(AmdSetting.Chill).FirstOrDefault(v => v.Key == s.Key);
                ok &= chill == null || chill.Value == s.Chill;
            }
            if (ok) File.Delete(StatePath);
            else Log.Info("Limite d'images : le pilote n'a pas tout repris, nouvel essai au prochain démarrage.");
        }
        catch (Exception e) { Log.Error("Limite d'images / remise en état", e); }
    }

    // ───────────── Écran du jeu ─────────────
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public int L, T, R, B, WL, WT, WR, WB;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFOEX info);

    /// <summary>Fréquence de l'écran où s'affiche le jeu (0 si inconnue).</summary>
    private static int GameScreenHz()
    {
        try
        {
            IntPtr monitor = MonitorFromWindow(GetForegroundWindow(), 2 /*MONITOR_DEFAULTTONEAREST*/);
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            return monitor != IntPtr.Zero && GetMonitorInfoW(monitor, ref info) && info.szDevice.Length > 0 ? Screens.CurrentHz(info.szDevice) : 0;
        }
        catch { return 0; }
    }
}
