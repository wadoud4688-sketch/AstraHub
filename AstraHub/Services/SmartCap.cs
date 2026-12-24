using System.Runtime.InteropServices;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Mode Latency intelligent : Radeon Chill réglé en continu, scène par scène, pour la plus petite latence totale
/// (<see cref="ChillTuner"/> décide, cette classe mesure et écrit dans le pilote).
/// Chaque seconde, jeu au premier plan : FPS, latence et régularité de la cadence (ETW), charge de la carte (ADLX).
/// Quand la carte sature, les images attendent en file : Chill (minimum = maximum) autour des FPS retire cette file. Le
/// réglage qui gagne le plus de latence totale (mesurée + attente d'une action avant l'image suivante) est gardé ; un
/// réglage qui coûte des images rallonge l'attente et perd. Carte pas saturée : Anti-Lag, sans limite.
/// Chill et Anti-Lag ne peuvent pas être actifs ensemble (documentation ADLX) : Chill remplace Anti-Lag tant qu'un réglage
/// est posé, puis Chill et Anti-Lag reviennent exactement comme avant, dès que le réglage est retiré, à la fin de la
/// partie, à l'arrêt du mode, ou au démarrage suivant si AstraHub s'est arrêté brutalement (valeurs d'origine écrites sur
/// disque avant toute modification).
/// Mesuré dans Diablo IV (RX 7900 XT, FSR et génération d'images) : Chill compte les images rendues (une sur deux
/// affichées) ; à 205 FPS, carte saturée, Chill juste au-dessus des FPS donne 3,0 ms au lieu de 5,6 à FPS égaux ; à
/// 129 FPS, Chill 3 % au-dessus fait tomber les FPS à 104 : la latence totale n'y gagne rien. Un jeu dont le profil
/// AMD Software règle Chill ignore les réglages généraux : AstraHub le voit (aucun effet) et le dit.
/// </summary>
public sealed class SmartCap
{
    /// <summary>Avec la génération d'images : jamais sous 120 images affichées (60 rendues, en dessous les images générées se voient).</summary>
    public const int FgFloor = 120;
    /// <summary>Retour au jeu (Alt+Tab) : la mesure des images contient encore les images ralenties de l'arrière-plan.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Relevé d'une seconde : FPS du jeu, charge de la carte, charge ramenée à la fréquence qu'a la carte quand elle
    /// sature, et régularité de la cadence (<see cref="FrameTrace.Jitter"/>). Sous une limite, les cartes AMD baissent leur
    /// fréquence : la charge affichée reste haute alors que la carte a de la marge. Seule la charge ramenée à pleine
    /// fréquence dit s'il y a de la place pour plus d'images. Latence : moyenne en millisecondes, de l'image à l'écran
    /// (<see cref="FrameTrace.Stats.LatencyMs"/>, NaN si l'affichage n'est pas mesuré).
    /// </summary>
    public readonly record struct Sample(double Fps, double Gpu, double Load, double Jitter = 0, double Latency = double.NaN);

    private static string StatePath => Path.Combine(Path.GetDirectoryName(AppPaths.LatencyState)!, "smartcap_state.json");

    private readonly object _gate = new();
    private Timer? _timer;
    private int _pid;
    private string _name = "";
    private int? _cap;                   // limite posée en images affichées (celles que mesure AstraHub)
    private int _drv;                    // valeur donnée à Chill
    private int _ratio = 1;              // images affichées par image comptée par Chill
    private int _learned;                // rapport vérifié pendant cette partie (0 : inconnu)
    private ChillTuner? _tuner;
    private DateTime? _frontSince;       // jeu au premier plan depuis
    private string _fg = "";             // génération d'images détectée (vide : aucune)
    private int _floor = 30, _upper = 300, _rangeMin = 30, _rangeMax = 300;
    private int _refClock;               // fréquence de la carte quand elle sature (MHz)
    private List<string> _keys = new();
    private bool _ready, _off, _wanted;

    /// <summary>État lisible, vide hors partie.</summary>
    public string Status { get; private set; } = "";
    public int? Cap => _cap;
    /// <summary>Réglage en cours d'essai (quelques secondes) : une mesure attend la fin.</summary>
    public bool Checking => _tuner?.State == ChillTuner.Phase.Probe && !_off;

    /// <summary>Relevé de la dernière seconde mesurée (onglet Latency intelligent) ; null hors partie.</summary>
    public sealed record Live(DateTime At, string Game, string Phase, int? Cap, int Driver, int Ratio, double Fps, double Gpu, double Latency, double Total, string FrameGen);
    public Live? Now { get; private set; }

    private readonly List<(DateTime At, string Text)> _history = new();
    /// <summary>Décisions depuis le démarrage d'AstraHub (les 60 dernières, la plus récente en dernier).</summary>
    public List<(DateTime At, string Text)> History { get { lock (_history) return _history.ToList(); } }

    /// <summary>Décision : écrite dans le journal et gardée pour l'onglet Latency intelligent.</summary>
    private void Say(string text)
    {
        Log.Info("Chill : " + text);
        lock (_history)
        {
            _history.Add((DateTime.Now, text));
            if (_history.Count > 60) _history.RemoveAt(0);
        }
    }
    public event Action? Changed;

    /// <summary>Début de partie (ou jeu qui passe la main à un autre exécutable) : le jeu suivi est <paramref name="pid"/>.</summary>
    public void Start(int pid, string name)
    {
        lock (_gate)
        {
            _pid = pid;
            _name = name;
            if (_timer != null) return;
            _ready = _off = false;
            _refClock = _learned = 0;
            _tuner = null;
            _frontSince = null;
            _ratio = 1;
            _fg = "";
            App.Perf.Want();   // mesure des images même pour un jeu que le journal ne suit pas
            _wanted = true;
            Status = "Chill : observation de la carte graphique";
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
            if (_cap != null) Say($"fin de {_name}, Radeon Chill et Anti-Lag remis comme avant.");
            Recover();
            _cap = null;
            _tuner = null;
            _keys = new();
            _pid = 0;
            Now = null;
            Status = "";
        }
        Changed?.Invoke();
    }

    private ChillTuner NewTuner()
    {
        int floor = _fg.Length > 0 ? Math.Max(FgFloor, _floor * 2) : _floor;
        return new ChillTuner(floor, Math.Max(floor, _upper), _fg.Length > 0 ? 2 : 1, _learned);
    }

    private void Tick()
    {
        if (!Monitor.TryEnter(_gate)) return;
        bool changed = false;
        try
        {
            if (_timer == null || _off) return;
            if (!_ready) { changed = Prepare(); if (_off || !_ready) return; }
            // Génération d'images (FSR 3 du jeu, AFMF du pilote, Lossless Scaling) activée ou coupée en cours de partie :
            // le réglage repart de zéro.
            string fg = App.Perf.FrameGenFor(_pid) ?? "";
            if (fg != _fg || _tuner == null)
            {
                if (_cap != null)
                {
                    Recover();
                    _cap = null;
                    Say($"génération d'images {(fg.Length > 0 ? "activée" : "coupée")} dans {_name}, réglage repris de zéro.");
                }
                if (fg != _fg) _learned = 0;
                _fg = fg;
                _tuner = NewTuner();
                changed = true;
            }
            // Seulement le jeu au premier plan : en Alt+Tab, beaucoup de jeux ralentissent exprès (15 FPS en fond).
            var live = App.Perf.Last;
            bool front = ProcessUtil.ForegroundPid() == _pid;
            if (!front) _frontSince = null; else _frontSince ??= DateTime.UtcNow;
            if (live?.Frames is not { Frames: >= 10 } f || live.Pid != _pid || !front) return;
            if (DateTime.UtcNow - _frontSince < Settle) return;
            if (Amd.ReadGpuLoad() is not { } sensor) return;
            var (gpu, clock) = sensor;
            if (clock is int mhz && gpu >= ChillTuner.Busy) _refClock = Math.Max(_refClock, mhz);
            double load = clock is int now && _refClock > 0 ? gpu * Math.Min(1, (double)now / _refClock) : gpu;
            string note = _tuner.Note;
            _tuner.Feed(new Sample(f.Fps, gpu, load, f.Jitter, f.LatencyMs));
            int frames = _fg.Length > 0 ? 2 : 1;
            Now = new Live(DateTime.Now, _name, _tuner.State switch
            {
                ChillTuner.Phase.Probe => "essai",
                ChillTuner.Phase.Hold => "Chill gardé",
                ChillTuner.Phase.Off => "coupé",
                _ => "observation",
            }, _cap, _drv, _ratio, f.Fps, gpu, f.LatencyMs, f.LatencyMs > 0 ? ChillTuner.Total(f.Fps, f.LatencyMs, frames) : double.NaN, _fg);
            if (_tuner.Learned > 0) _learned = _tuner.Learned;
            if (_tuner.Note != note) Say($"{_name}, {_tuner.Note}");
            if (_tuner.State == ChillTuner.Phase.Off)
            {
                if (_cap != null) { Recover(); _cap = null; }
                _off = true;
                Status = _tuner.Status;
                Say($"{_name}, {_tuner.Status}");
                changed = true;
                return;
            }
            if (_tuner.Cap != _cap || (_cap != null && _tuner.Ratio != _ratio))
            {
                if (_tuner.Cap is int target)
                {
                    if (!Apply(target, _tuner.Ratio))
                    {
                        if (_cap != null) { Recover(); _cap = null; }
                        _off = true;
                        Status = "Chill refusé par le pilote : Anti-Lag gardé";
                        changed = true;
                        return;
                    }
                }
                else { Recover(); _cap = null; }
                changed = true;
            }
            string status = _tuner.Status + (_cap != null && _ratio > 1 && _tuner.State == ChillTuner.Phase.Hold ? $" (Chill {_drv}, images rendues)" : "");
            if (status != Status) { Status = status; changed = true; }
        }
        catch (Exception e) { Log.Error("Chill", e); _off = true; }
        finally { Monitor.Exit(_gate); }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Une fois par partie : carte, plage de Chill, fréquence de l'écran, cas où Chill n'a pas sa place.</summary>
    private bool Prepare()
    {
        var keys = Amd.GameGpuKeys();
        var chill = Amd.Read(AmdSetting.ChillMax).Where(v => keys.Contains(v.Key)).ToList();
        if (chill.Count == 0) { _off = true; Status = Amd.Available ? "Chill indisponible sur cette carte" : ""; return true; }
        if (Amd.Read(AmdSetting.RadeonBoost).Any(v => keys.Contains(v.Key) && v.Value != 0))
        { _off = true; Status = "Chill non réglé : Radeon Boost est activé, les deux s'excluent"; return true; }
        _keys = chill.Select(v => v.Key).ToList();
        FreeGameProfile();
        int hz = GameScreenHz();
        _rangeMin = chill.Max(v => v.Min);
        _rangeMax = Math.Max(_rangeMin, chill.Min(v => v.Max));
        _floor = Math.Max(30, _rangeMin);
        _upper = Math.Max(_floor, Math.Min(_rangeMax, hz > 0 ? (int)Math.Floor(hz * 0.97) : 300));
        _ready = true;
        Status = "Chill : prêt, réglé dès que la carte graphique sature";
        return true;
    }

    /// <summary>
    /// Profil AMD Software du jeu qui règle Chill, Anti-Lag ou Boost : il passe avant les réglages généraux. Le jeu prend
    /// une copie de son profil sans ces réglages (<see cref="AmdGameProfile"/>), prise par le pilote en pleine partie.
    /// </summary>
    private void FreeGameProfile()
    {
        string? exe = ProcessUtil.GetPath(_pid);
        if (exe == null || AmdGameProfile.Overrides(exe).Count == 0) return;
        AmdGameProfile.Release(exe, n => AmdGameProfile.Locked(n) || LatencyService.Replaces(App.Settings.Latency, n), smart: true, out string detail);
        Say($"{_name}, profil AMD Software du jeu : {detail}.");
    }

    /// <summary>Valeur donnée à Chill pour une limite en images affichées, quand Chill compte une image sur <paramref name="ratio"/>.</summary>
    public static int DriverValue(int cap, int ratio, int min, int max) => Math.Clamp((int)Math.Round(cap / (double)Math.Max(1, ratio)), min, Math.Max(min, max));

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

    /// <summary>Limite <paramref name="target"/> (images affichées), Chill comptant une image sur <paramref name="ratio"/>.</summary>
    private bool Apply(int target, int ratio)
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
            int value = DriverValue(target, ratio, _rangeMin, _rangeMax);
            foreach (var s in saved)
            {
                // Chill d'abord : coupé, le pilote refuse ses valeurs (ADLX_FAIL, vu en jeu sur RX 7900 XT ; l'exemple
                // d'AMD active Chill avant de régler le minimum et le maximum). Le pilote coupe Anti-Lag de lui-même.
                Amd.Write(AmdSetting.Chill, 1, s.Key);
                SetPair(s.Key, s.Min, s.Max, value, value);
            }
            // Minimum compris : un minimum plus bas laisserait Chill baisser les FPS dès que la souris ne bouge plus.
            var check = saved.Select(s => (s.Key, Chill: Amd.Read(AmdSetting.Chill).FirstOrDefault(v => v.Key == s.Key)?.Value,
                Min: Amd.Read(AmdSetting.ChillMin).FirstOrDefault(v => v.Key == s.Key)?.Value,
                Max: Amd.Read(AmdSetting.ChillMax).FirstOrDefault(v => v.Key == s.Key)?.Value)).ToList();
            if (check.Any(c => c.Chill != 1 || c.Min != value || c.Max != value))
            {
                Say($"{_name}, le pilote n'a pas pris Chill à {value} ("
                    + string.Join(" ; ", check.Select(c => $"Chill {c.Chill?.ToString() ?? "?"}, min {c.Min?.ToString() ?? "?"}, max {c.Max?.ToString() ?? "?"}")) + ") ; tout est remis.");
                Recover();
                return false;
            }
            _cap = target;
            _drv = value;
            _ratio = ratio;
            return true;
        }
        if (!Drive(target, ratio)) return false;
        _cap = target;
        _ratio = ratio;
        return true;
    }

    /// <summary>Limite déjà posée : nouvelle valeur pour Chill (limite <paramref name="cap"/> en images affichées), vérifiée.</summary>
    private bool Drive(int cap, int ratio)
    {
        int value = DriverValue(cap, ratio, _rangeMin, _rangeMax);
        foreach (string key in _keys) SetPair(key, _drv, _drv, value, value);
        if (!_keys.All(k => Amd.Read(AmdSetting.ChillMax).FirstOrDefault(v => v.Key == k)?.Value == value
            && Amd.Read(AmdSetting.ChillMin).FirstOrDefault(v => v.Key == k)?.Value == value))
        {
            Say($"{_name}, le pilote n'a pas pris Chill à {value} ; tout est remis.");
            return false;
        }
        _drv = value;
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
                if (curMin != s.Min || curMax != s.Max)
                {
                    // Chill coupé entre-temps : le pilote refuse ses valeurs tant qu'il est coupé. Rallumé le temps de les
                    // remettre ; Chill puis Anti-Lag reprennent juste après leur état d'origine.
                    Amd.Write(AmdSetting.Chill, 1, s.Key);
                    SetPair(s.Key, curMin, curMax, s.Min, s.Max);
                }
                Amd.Write(AmdSetting.Chill, s.Chill, s.Key);
                if (s.AntiLag >= 0) Amd.Write(AmdSetting.AntiLag, s.AntiLag, s.Key);
                // Carte absente (retirée, pilote réinstallé) : rien à remettre.
                var chill = Amd.Read(AmdSetting.Chill).FirstOrDefault(v => v.Key == s.Key);
                var lo = Amd.Read(AmdSetting.ChillMin).FirstOrDefault(v => v.Key == s.Key);
                var hi = Amd.Read(AmdSetting.ChillMax).FirstOrDefault(v => v.Key == s.Key);
                ok &= chill == null || chill.Value == s.Chill && lo?.Value == s.Min && hi?.Value == s.Max;
            }
            if (ok) File.Delete(StatePath);
            else Log.Info("Chill : le pilote n'a pas tout repris, nouvel essai au prochain démarrage.");
        }
        catch (Exception e) { Log.Error("Chill / remise en état", e); }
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
