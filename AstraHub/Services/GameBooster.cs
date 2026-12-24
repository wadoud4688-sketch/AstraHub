using System.Diagnostics;
using System.Runtime.InteropServices;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Partie « en jeu » du Super Boost : tant qu'il est actif, AstraHub repère le jeu en cours et, pendant la partie seulement :
/// <list type="bullet">
/// <item>interdit toute économie d'énergie au jeu (Windows ne bride jamais ses threads). Sa priorité n'est plus changée :
/// mesurée en jeu (Diablo IV, 15/12), la priorité haute n'apportait rien ;</item>
/// <item>met les applications de fond (navigateur, launchers, utilitaires…) en priorité basse : elles cèdent le processeur au
/// jeu au lieu de lui voler des cycles au mauvais moment (1 % low). Mesures dans PERFORMANCE.md, « Faux jeu 3D » ;</item>
/// <item>mode adaptatif : le plan d'alimentation est essayé, mesuré, et gardé seulement si le gain est prouvé
/// dans ce jeu ;</item>
/// <item>vide la liste de mémoire « en attente » quand la mémoire libre devient trop basse (option, coupée par défaut) ;</item>
/// <item>Latency intelligent, si l'utilisateur l'a activé : limite d'images quand la carte graphique sature (<see cref="SmartCap"/>).</item>
/// </list>
/// Tout est rendu à la fin de la partie ou à l'arrêt du Super Boost. Rien n'est écrit sur disque : ces réglages ne vivent
/// que le temps des processus concernés (un redémarrage de l'application ou de Windows les efface de toute façon).
/// Les processus système, l'audio, la saisie, l'anti-triche, la voix et le streaming ne sont jamais touchés.
/// </summary>
public sealed partial class GameBooster
{
    internal sealed record Saved(DateTime Start, ProcessPriorityClass Priority, bool Eco);

    private readonly object _gate = new();
    private Timer? _timer;
    private int _gamePid;
    private string _gameName = "";
    /// <summary>Dossier du jeu boosté, lu une fois par partie : tout ce qui s'y trouve reste intact.</summary>
    private string? _gameDir;
    private Saved? _game;
    private readonly Dictionary<int, Saved> _background = new();
    /// <summary>Processus examinés et laissés tels quels pendant la partie en cours.</summary>
    private readonly HashSet<int> _skipped = new();
    private DateTime _lastPurge;
    /// <summary>Dernier vidage de la mémoire en attente fait en jeu (pour l'Enquêteur de saccades).</summary>
    public static DateTime LastPurgeUtc { get; private set; }
    private int _purges;

    /// <summary>État lisible (« Jeu boosté : … »), vide sans jeu.</summary>
    public string Status => AdaptiveStatus.Length != 0 ? AdaptiveStatus :
        _status.Length == 0 ? "" : Cap.Status.Length > 0 ? _status + " · " + Cap.Status : _status;
    private string _status = "";
    public event Action? Changed;

    /// <summary>Limite d'images intelligente du mode Latency.</summary>
    public SmartCap Cap { get; } = new();

    public GameBooster() { Cap.Changed += () => Changed?.Invoke(); }

    private static Models.BoostOptions Opt => App.Settings.Boost;

    /// <summary>Jamais ralentis ni modifiés : système, audio, saisie, anti-triche, voix, streaming, outils GPU, AstraHub.</summary>
    private static readonly HashSet<string> Untouchable = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "dwm", "audiodg", "svchost", "sihost", "ctfmon", "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost",
        "RuntimeBroker", "conhost", "taskhostw", "dllhost", "SecurityHealthSystray", "SecurityHealthService", "MsMpEng", "NisSrv",
        "ApplicationFrameHost", "LockApp", "LogonUI", "SystemSettings", "WmiPrvSE", "spoolsv", "AggregatorHost", "Widgets",
        // voix, musique, streaming, enregistrement
        "Discord", "obs64", "obs32", "obs", "Streamlabs OBS", "Streamlabs Desktop", "ts3client_win64", "TeamSpeak", "mumble", "Spotify",
        "XboxPcApp", "GameBar", "GameBarFTServer", "XboxGameBarWidgets",
        // son traité en direct et capture vidéo : en retrait, le micro grésille et les clips perdent des images
        "SteelSeriesGG", "SteelSeriesGGClient", "SteelSeriesSonar", "SteelSeriesEngine", "SteelSeriesMoments", "SteelSeriesCaptureSvc",
        "Medal", "MedalEncoder", "voicemeeter", "voicemeeterpro", "voicemeeter8", "voicemeeter8x64", "voicemeeter_x64", "voicemeeterpro_x64",
        "WaveLink", "NVIDIA Broadcast", "XSplit.Core", "TwitchStudio",
        // jeu diffusé vers un autre appareil (Moonlight, Parsec)
        "sunshine", "parsecd",
        // anti-triche
        "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEService_x64", "vgtray", "vgc", "FACEIT", "FACEITClient", "faceitservice",
        "EAAntiCheat.GameServiceLauncher", "EAAntiCheat.GameService", "Battleye", "mhyprot2", "ACE-Tray", "GameGuard",
        // pilotes graphiques / manettes
        "RadeonSoftware", "AMDRSServ", "AMDRSSrcExt", "amdow", "atieclxx", "nvcontainer", "NVIDIA Share", "NVIDIA Overlay", "nvsphelper64",
        "steam", "DS4Windows", "DSX", "GameInputRawInputProxy", "GameInputRedistService", "GameInputSvc",
        "RtkAudUService64", "RtkAudUService32", "gameoverlayui", "gameoverlayui64",
        // La souris, le clavier ou la manette passent par ces programmes : en retrait, ils répondraient en retard quand le processeur est plein.
        "lghub", "lghub_agent", "LCore", "iCUE", "RazerAppEngine", "Razer Synapse 3", "Razer Synapse Service Process",
        "XMouseButtonControl", "AutoHotkey", "AutoHotkeyU64", "AutoHotkey64", "PowerToys.KeyboardManagerEngine", "PowerToys.MouseWithoutBorders",
        "reWASD", "reWASDEngine", "JoyToKey", "antimicrox", "BetterJoyForCemu", "JoyShockMapper", "x360ce", "joyxoff",
        // Ne pas modifier le rythme du compteur qui sert à comparer les passages.
        "PresentMon", "PresentMon-x64", "PresentMonService", "GameBarPresenceWriter",
        "AstraHub",
    };

    internal static bool ProtectedProcess(string name) => Untouchable.Contains(name) || RamCleaner.Critical.Contains(name);

    /// <summary>Qui a besoin de la surveillance : « boost » (Super Boost) et/ou « latency » (mode Latency).</summary>
    private readonly HashSet<string> _owners = new();

    private bool BoostOn => _owners.Contains("boost");
    private bool LatencyOn => _owners.Contains("latency");
    private bool Manual => BoostOn && !Owner.Adaptive;
    private bool WantFocus => BoostOn && Opt.GameFocus || LatencyOn && App.Settings.Latency.GameFocus;
    private bool WantEco => BoostOn && Opt.BackgroundEco || LatencyOn && App.Settings.Latency.GameFocus;
    private bool WantPurge => Manual && Opt.StandbyPurge;
    private bool WantTimer => LatencyOn && App.Settings.Latency.TimerResolution;
    private bool WantNoIdle => LatencyOn && App.Settings.Latency.HardcoreNoIdle;
    private bool WantCap => LatencyOn && App.Settings.Latency.SmartCap;
    private bool _timerSet;

    /// <summary>Latency intelligent activé ou coupé en pleine partie : le réglage de Chill suit tout de suite.</summary>
    public void SetCap(bool on)
    {
        lock (_gate)
        {
            if (on && WantCap && _gamePid != 0) Cap.Start(_gamePid, _gameName);
            else if (!on) Cap.Stop();
        }
    }

    /// <summary>Latency intelligent coupé en pleine partie : le profil AMD du jeu est vérifié pour le mode Latency seul.</summary>
    internal void Align()
    {
        lock (_gate) if (_gamePid != 0 && LatencyOn) Recheck(_gamePid, _gameName);
    }

    private static void Recheck(int pid, string name)
    {
        if (App.Latency.Recheck(pid) is { } repaired) Log.Info($"Latency · {name} : {repaired}.");
    }

    private BoostService? _owner;
    private BoostService Owner => _owner ?? App.Boost;
    public void Start(string owner = "boost", BoostService? service = null)
    {
        lock (_gate)
        {
            if (owner == "boost") _owner = service;
            if (_owners.Add(owner) && owner == "latency") EndAdaptive();
            if (_timer != null) return;
            _fast = false;
            _timer = new Timer(_ => Tick(), null, 1000, 3000);
        }
        Log.Info($"En jeu ({owner}) : surveillance du jeu en cours démarrée.");
    }

    /// <summary>Un mode n'en a plus besoin ; quand plus aucun n'en a besoin, tout est rendu.</summary>
    public void Stop(string owner)
    {
        lock (_gate)
        {
            _owners.Remove(owner);
            if (_owners.Count > 0)
            {
                // L'autre mode continue : on rend ce que lui ne demande pas (par exemple le minuteur de Latency).
                if (_gamePid != 0) { ReleaseAll(); }
                return;
            }
            _timer?.Dispose();
            _timer = null;
            ReleaseAll();
        }
        Changed?.Invoke();
    }

    /// <summary>Arrêt complet (fermeture d'AstraHub) : jeu et applications de fond rendus à leur état d'origine.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _owners.Clear();
            _timer?.Dispose();
            _timer = null;
            ReleaseAll();
        }
        Changed?.Invoke();
    }

    private void Tick()
    {
        if (!Monitor.TryEnter(_gate)) return;
        bool changed = false;
        try
        {
            if (_timer == null) return;
            // Essai en cours : un relevé par seconde. Le reste (repérage du jeu, applications de fond) garde son rythme de 3 s.
            if (_fast && ++_beat % 6 != 0)
            {
                string shown = AdaptiveStatus;
                AdaptiveTick(full: false);
                changed = shown != AdaptiveStatus;
                return;
            }
            if (_cleanup && _trial == null) _cleanup = !Owner.EndTrials();
            // Jeu déjà boosté : on le garde tant qu'il tourne (même s'il n'est plus au premier plan, Alt+Tab).
            if (_gamePid != 0 && !Alive(_gamePid, _game?.Start))
            {
                Log.Info($"En jeu : fin de {_gameName}" + (_purges > 0 ? $" ({_purges} vidage(s) de mémoire en attente)" : "") + ".");
                ReleaseAll();
                changed = true;
            }
            if (_gamePid != 0 && BoostOn && Owner.Adaptive && !LatencyOn &&
                ProcessUtil.ForegroundPid() != _gamePid && FindGame() is { } next && next.Item1 != _gamePid)
            {
                ReleaseAll();
                BoostGame(next.Item1, next.Item2);
                changed = true;
            }
            else if (_gamePid == 0 && FindGame() is (int pid, string name))
            {
                BoostGame(pid, name);
                changed = true;
            }
            // Lanceur qui passe la main au jeu (anti-triche comme start_protected_game, lanceur maison) : il reste ouvert
            // toute la partie, mais la fenêtre au premier plan vient d'un autre exécutable du même dossier de jeu.
            // Le boost suit le jeu ; le lanceur retrouve son état d'origine.
            else if (_gamePid != 0 && _gameDir is { Length: > 3 } dir && ProcessUtil.ForegroundPid() is int fg && fg > 4 && fg != _gamePid
                && fg != Environment.ProcessId && IsFullscreen()   // une vraie fenêtre de jeu, pas un outil du dossier
                && ProcessUtil.GetPath(fg) is string fgPath && ProcessUtil.IsUnder(fgPath, dir)
                && !Untouchable.Contains(Path.GetFileNameWithoutExtension(fgPath))
                && !Path.GetFileName(fgPath).Contains("crash", StringComparison.OrdinalIgnoreCase))   // fenêtre de plantage : pas un jeu
            {
                string from = _gameName, to = Path.GetFileNameWithoutExtension(fgPath);
                if (_background.Remove(fg, out var quiet))   // mis en retrait comme application de fond : rendu d'abord
                    try
                    {
                        using var q = Process.GetProcessById(fg);
                        Release(q, quiet);
                    }
                    catch { }
                EndAdaptive();
                RestoreGame();
                Log.Info($"En jeu : {from} a passé la main à {to}, qui reçoit le boost.");
                BoostGame(fg, to);
                _gameDir = dir;   // le dossier où tourne le lanceur reste celui du jeu
                changed = true;
            }
            if (_gamePid != 0)
            {
                if (BoostOn && Owner.Adaptive)
                {
                    string previous = AdaptiveStatus;
                    AdaptiveTick(full: true);
                    changed |= previous != AdaptiveStatus;
                }
                if (WantEco && QuietBackground() > 0) changed = true;
                if (WantPurge) PurgeIfLow();
            }
        }
        catch (Exception e) { EndAdaptive(); Log.Error("En jeu", e); }
        finally
        {
            Pace();
            Monitor.Exit(_gate);
            if (changed) Changed?.Invoke();
        }
    }

    // ───────────── Repérage du jeu ─────────────
    /// <summary>
    /// Jeu au premier plan : lancé par AstraHub (bibliothèque, émulateurs), exécutable d'un jeu de la bibliothèque, ou
    /// fenêtre plein écran (y compris sans bordure) d'une application qui n'est pas un navigateur ni un lecteur vidéo.
    /// </summary>
    private static (int, string)? FindGame()
    {
        int pid = ProcessUtil.ForegroundPid();
        if (pid <= 4 || pid == Environment.ProcessId) return null;
        string? path = ProcessUtil.GetPath(pid);
        if (path == null) return null;
        string name = Path.GetFileNameWithoutExtension(path);
        if (Untouchable.Contains(name) || RamCleaner.Critical.Contains(name)) return null;
        if (App.Launcher.RunningPids.ContainsKey(pid)) return (pid, name);
        bool library = App.Library.Snapshot().Any(g => g.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase)
            || g.Executables.Any(e => e.Equals(path, StringComparison.OrdinalIgnoreCase)));
        if (library) return (pid, name);
        // Plein écran seul (ni lancé par AstraHub, ni jeu de la bibliothèque) : jamais un programme de Windows, et
        // retenu seulement s'il dure deux relevés de suite (3 s et plus). Sinon une fenêtre plein écran passagère
        // (capture d'écran, superposition) était boostée et mettait les applications de fond en retrait.
        if (NotGames.Contains(name) || ProcessUtil.IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) || !IsFullscreen())
        {
            _fullscreenPid = 0;
            return null;
        }
        long now = Environment.TickCount64;
        if (_fullscreenPid != pid || now - _fullscreenAt > 4500) { _fullscreenPid = pid; _fullscreenAt = now; return null; }
        return (pid, name);
    }

    /// <summary>
    /// Il ne faut rien ouvrir par-dessus : un jeu (même inconnu d'AstraHub, s'il est en plein écran) ou l'écran de verrouillage est devant.
    /// </summary>
    internal static bool Busy()
    {
        int pid = ProcessUtil.ForegroundPid();
        if (pid <= 4) return true;   // aucune fenêtre devant : session verrouillée
        if (pid == Environment.ProcessId) return false;
        string? path = ProcessUtil.GetPath(pid);
        if (path == null) return IsFullscreen();
        string name = Path.GetFileNameWithoutExtension(path);
        if (name.Equals("LockApp", StringComparison.OrdinalIgnoreCase)) return true;
        if (Untouchable.Contains(name) || RamCleaner.Critical.Contains(name)) return false;
        return App.Library.Snapshot().Any(g => g.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase) || g.Executables.Any(e => e.Equals(path, StringComparison.OrdinalIgnoreCase)))
            || !NotGames.Contains(name) && !ProcessUtil.IsUnder(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) && IsFullscreen();
    }

    // Programme vu en plein écran au relevé précédent (toutes les 3 s), et quand.
    private static int _fullscreenPid;
    private static long _fullscreenAt;

    /// <summary>Plein écran sans être un jeu : navigateurs, lecteurs vidéo, diaporamas.</summary>
    internal static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "arc", "librewolf", "zen",
        "vlc", "mpc-hc64", "mpc-be64", "PotPlayerMini64", "mpv", "Video.UI", "Microsoft.Media.Player", "wmplayer", "netflix",
        "POWERPNT", "Photos", "PhotosApp", "AcroRd32", "Acrobat", "Teams", "ms-teams", "Zoom",
        // Télé, IPTV et centres multimédias
        "KIPTV", "IPTVSmarters", "IPTV Smarters Pro", "MyIPTV", "Kodi", "Plex", "Plex HTPC", "PlexHTPC", "JellyfinMediaPlayer",
        "Jellyfin Media Player", "Stremio", "smplayer", "mpc-hc", "PotPlayerMini", "Spotify", "obs64",
        // Captures d'écran et superpositions plein écran
        "SnippingTool", "ScreenSketch", "ScreenClippingHost", "ShareX", "Greenshot", "Lightshot", "Snagit32", "SnagitCapture",
        "flameshot", "PowerToys.MeasureTool", "PowerToys.ScreenRuler", "PowerToys.TextExtractor",
    };

    private static bool IsFullscreen()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return false;
        IntPtr monitor = MonitorFromWindow(hwnd, 2 /*MONITOR_DEFAULTTONEAREST*/);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;
        var m = info.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    // ───────────── Jeu ─────────────
    private void BoostGame(int pid, string name)
    {
        _gameDir = GameDir(ProcessUtil.GetPath(pid), App.Library.Snapshot());
        try
        {
            using var p = Process.GetProcessById(pid);
            var saved = new Saved(p.StartTime, p.PriorityClass, false);
            if (WantTimer && !_timerSet)
            {
                // Minuteur de Windows à 0,5 ms pendant la partie : limiteurs d'images et cadence plus précis, moins de
                // délai entre l'entrée et l'image. Sur Windows 11, effet sur le jeu seulement si les demandes globales
                // sont autorisées (réglage posé par Latency, actif après un redémarrage).
                _timerSet = NtSetTimerResolution(5000, true, out _) == 0;
                if (_timerSet) CouchBoost.KeepTimer(true);
            }
            bool noIdle = WantNoIdle && NoIdleMode.Enable();
            // Aucune économie d'énergie pour le jeu, même en arrière-plan. La priorité reste celle du jeu : la priorité
            // haute ne donnait rien de mesurable (test précis sur Diablo IV) et peut gêner le son et la souris.
            if (WantFocus && HasPolicy(p, 0, 0) && SetEco(p, false)) saved = saved with { Eco = true };
            _gamePid = pid;
            _gameName = name;
            _game = saved;
            _purges = 0;
            _status = $"Jeu détecté · {name}" + FocusStatus + TimerStatus + (noIdle ? " · ⚠ processeur jamais en veille" : "");
            Log.Info($"En jeu · {name} (PID {pid})" + FocusStatus + (_timerSet ? ", minuteur 0,5 ms" : "") + ".");
        }
        catch (Exception e) { Log.Info($"En jeu : {name} non modifiable ({e.Message})."); _gamePid = pid; _gameName = name; _game = null; }
        // Avant Latency intelligent, qui change lui-même Chill et Anti-Lag pendant la partie.
        if (LatencyOn) Recheck(pid, name);
        if (WantCap) Cap.Start(pid, name);
    }

    // ───────────── Applications de fond ─────────────
    private string TimerStatus => !_timerSet ? "" : App.Latency.TimerPending ? " · minuteur 0,5 ms après redémarrage de Windows" : " · minuteur 0,5 ms";
    private string FocusStatus => !WantFocus ? "" : _game?.Eco == true ? " · économie désactivée" : " · alimentation laissée telle quelle";

    internal static bool NeedsScan(HashSet<int> live, HashSet<int> skipped, int game, ICollection<int> background)
    {
        if (live.Count == 0) return true; // Échec de la sonde, repli sur le parcours complet.
        skipped.IntersectWith(live);
        foreach (int pid in live)
            if (pid > 4 && pid != game && !skipped.Contains(pid) && !background.Contains(pid)) return true;
        return false;
    }

    /// <summary>Applications de la session en priorité normale : passées en retrait. Retourne le nombre ajouté.</summary>
    private int QuietBackground()
    {
        if (_skipped.Count != 0 && !NeedsScan(ProcessUtil.Pids(), _skipped, _gamePid, _background.Keys)) return 0;
        using var current = Process.GetCurrentProcess();
        int session = current.SessionId, added = 0;
        // Tout le dossier du jeu reste intact (lanceur, anti-triche, outil de plantage, compilateur de shaders).
        string? gameDir = _gameDir;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                // Déjà examiné et écarté pendant cette partie : pas besoin de rouvrir le processus toutes les 3 secondes.
                if (p.Id == _gamePid || p.Id <= 4 || _background.ContainsKey(p.Id) || _skipped.Contains(p.Id)) continue;
                try
                {
                    bool keep = p.SessionId == session
                        && !ProtectedProcess(p.ProcessName)
                        && !App.Launcher.RunningPids.ContainsKey(p.Id)                       // autre jeu lancé par AstraHub
                        && p.PriorityClass == ProcessPriorityClass.Normal;                   // sinon l'application a choisi sa priorité
                    string? path = keep ? ProcessUtil.GetPath(p.Id) : null;
                    if (path == null || gameDir != null && gameDir.Length > 3 && path.StartsWith(gameDir, StringComparison.OrdinalIgnoreCase)
                        || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase))
                    {
                        _skipped.Add(p.Id);
                        continue;
                    }
                    _background[p.Id] = Quiet(p);
                    added++;
                }
                catch { _skipped.Add(p.Id); /* processus protégé ou terminé : ignoré */ }
            }
        }
        if (added > 0)
        {
            _status = $"Jeu détecté · {_gameName}" + FocusStatus + TimerStatus
                + (NoIdleMode.Active ? " · ⚠ processeur jamais en veille" : "") + Fmt.Agree(_background.Count, $" · {_background.Count} application(s) de fond en retrait");
            Log.Info($"En jeu : {added} application(s) de fond derrière le jeu (priorité basse).");
        }
        return added;
    }

    /// <summary>
    /// Application en retrait : priorité basse. Le mode efficacité de Windows n'est ajouté que sur un processeur à cœurs
    /// économes, où il l'envoie sur ces cœurs-là. Sur des cœurs tous identiques, il ralentit seulement celui qu'elle partage avec le jeu.
    /// </summary>
    internal static Saved Quiet(Process p)
    {
        var saved = new Saved(p.StartTime, p.PriorityClass, false);
        p.PriorityClass = ProcessPriorityClass.BelowNormal;
        try { if (CpuTopology.Hybrid && HasPolicy(p, 0, 0) && SetEco(p, true)) return saved with { Eco = true }; }
        catch { /* mode efficacité refusé : la priorité posée reste à rendre */ }
        return saved;
    }

    /// <summary>État d'origine rendu, sauf si l'application a changé de priorité entre-temps ou si le numéro sert à un autre programme.</summary>
    internal static void Release(Process p, Saved saved)
    {
        if (p.StartTime != saved.Start) return;
        if (p.PriorityClass == ProcessPriorityClass.BelowNormal) p.PriorityClass = saved.Priority;
        if (saved.Eco) ClearEco(p);
    }

    private void RestoreBackground()
    {
        int restored = 0;
        foreach (var (pid, saved) in _background)
            try
            {
                using var p = Process.GetProcessById(pid);
                Release(p, saved);
                restored++;
            }
            catch { /* application fermée pendant la partie */ }
        _background.Clear();
        _skipped.Clear();
        if (restored > 0) Log.Info($"En jeu : {restored} application(s) de fond rendue(s) à leur état d'origine.");
    }

    private void ReleaseAll()
    {
        EndAdaptive();
        RestoreBackground();
        RestoreGame();
        if (_timerSet) { NtSetTimerResolution(5000, false, out _); _timerSet = false; CouchBoost.KeepTimer(false); }
        NoIdleMode.Restore();   // jamais de processeur bloqué éveillé hors partie
        Cap.Stop();             // Radeon Chill et Anti-Lag remis comme avant la limite
        _gamePid = 0;
        _game = null;
        _gameName = "";
        _gameDir = null;
        _status = "";
    }

    /// <summary>Le processus boosté retrouve sa priorité d'origine et la gestion d'énergie de Windows.</summary>
    private void RestoreGame()
    {
        if (_gamePid == 0 || _game == null) return;
        try
        {
            using var p = Process.GetProcessById(_gamePid);
            if (p.StartTime != _game.Start) return;
            // La priorité haute choisie par l'utilisateur dans les réglages du jeu reste en place jusqu'à la fin de la partie.
            if (p.PriorityClass == ProcessPriorityClass.High && !WantsHigh(_gamePid)) p.PriorityClass = _game.Priority;
            if (_game.Eco) ClearEco(p);
        }
        catch { }
    }

    /// <summary>
    /// Dossier du jeu : dossier d'installation de la bibliothèque qui contient l'exécutable (le lanceur à la racine et
    /// le jeu dans Binaries\Win64 sont alors du même jeu), sinon le dossier de l'exécutable.
    /// </summary>
    public static string? GameDir(string? exe, IEnumerable<Models.Game> games)
    {
        if (string.IsNullOrEmpty(exe)) return null;
        var game = games.Where(g => g.InstallDir.Length > 3 && ProcessUtil.IsUnder(exe, g.InstallDir)).OrderByDescending(g => g.InstallDir.Length).FirstOrDefault();
        return game?.InstallDir.TrimEnd('\\') ?? Path.GetDirectoryName(exe);
    }

    /// <summary>Jeu lancé par AstraHub avec « priorité haute » dans ses propres réglages.</summary>
    /// <summary>Le jeu a sa propre priorité « haute » (réglage du jeu) : on ne la lui retire pas.</summary>
    private static bool WantsHigh(int pid)
    {
        if (!App.Launcher.RunningPids.TryGetValue(pid, out string? id)) return false;
        return App.Library.Snapshot().FirstOrDefault(g => g.Id == id)?.Settings?.Priority == Models.GamePriority.High;
    }

    private static bool Alive(int pid, DateTime? start)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited && (start == null || p.StartTime == start); }
        catch { return false; }
    }

    /// <summary>Mode efficacité (true) ou aucune économie (false) : Windows 10 1709+ / 11.</summary>
    internal static bool SetEco(Process p, bool eco)
    {
        var state = new Native.PROCESS_POWER_THROTTLING_STATE
        {
            Version = 1,
            ControlMask = Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
            StateMask = eco ? Native.PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0,
        };
        return Native.SetProcessInformation(p.Handle, Native.ProcessPowerThrottling, ref state, Marshal.SizeOf(state));
    }

    /// <summary>Rend la décision à Windows (comportement par défaut).</summary>
    internal static void ClearEco(Process p)
    {
        var state = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = 0, StateMask = 0 };
        Native.SetProcessInformation(p.Handle, Native.ProcessPowerThrottling, ref state, Marshal.SizeOf(state));
    }

    // ───────────── Mémoire en attente ─────────────
    // Les pages en attente sont récupérables. Peu de pages libres ne suffit pas à justifier une purge.
    internal static bool ShouldPurge(long free, long standby)
    {
        const long gib = 1L << 30;
        return free >= 0 && free < gib && standby >= gib && standby < 2 * gib - free;
    }

    private void PurgeIfLow()
    {
        if (!Admin.IsElevated || DateTime.Now - _lastPurge < TimeSpan.FromSeconds(30)) return;
        var info = new IntPtr[22];
        var handle = GCHandle.Alloc(info, GCHandleType.Pinned);
        try
        {
            if (NtQuerySystemInformation(80 /*SystemMemoryListInformation*/, handle.AddrOfPinnedObject(), info.Length * IntPtr.Size, out _) != 0) return;
        }
        finally { handle.Free(); }
        long page = Environment.SystemPageSize;
        long free = ((long)info[0] + (long)info[1]) * page;
        long standby = 0;
        for (int i = 5; i < 13; i++) standby += (long)info[i] * page;
        if (!ShouldPurge(free, standby)) return;
        int cmd = Native.MemoryPurgeStandbyList;
        if (Native.NtSetSystemInformation(Native.SystemMemoryListInformation, ref cmd, sizeof(int)) == 0)
        {
            _lastPurge = DateTime.Now;
            LastPurgeUtc = DateTime.UtcNow;
            _purges++;
            Log.Info($"En jeu : mémoire en attente vidée ({Fmt.Bytes(standby)}, il restait {Fmt.Bytes(free)} de libre).");
        }
    }

    // ───────────── Windows ─────────────
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, IntPtr info, int length, out int returned);
    [DllImport("ntdll.dll")] private static extern int NtSetTimerResolution(uint desired, bool set, out uint current);
}
