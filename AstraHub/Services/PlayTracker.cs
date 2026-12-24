using System.Diagnostics;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Une partie du journal.</summary>
public class PlaySession
{
    /// <summary>« pc:identifiant » ou « emu:clé du jeu » (« app:émulateur » si le jeu lancé n'est pas connu).</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Where { get; set; } = "";
    public DateTime Start { get; set; }
    public double Minutes { get; set; }
    /// <summary>Énergie de la partie (Wh), estimée d'après les mesures ; 0 : non mesurée.</summary>
    public double Wh { get; set; }
    /// <summary>Rapport de performances (FPS, latence, températures) ; null : non mesurée.</summary>
    public PerfReport? Perf { get => _perf; set { _perf = value; if (value != null) value.Owner = this; } }
    private PerfReport? _perf;
    /// <summary>Plantage détecté à la fin de la partie (cause probable) ; null : fermeture normale.</summary>
    public CrashReport? Crash { get; set; }
}

public class JournalData { public List<PlaySession> Sessions { get; set; } = new(); }

/// <summary>
/// Journal de jeu : temps passé sur chaque jeu, qu'il soit lancé depuis AstraHub ou non (jeu de la bibliothèque vu au
/// premier plan). Compté tant que le jeu tourne ; une mise en veille du PC n'est pas comptée. Reste sur ce PC.
/// </summary>
public sealed class PlayTracker : IDisposable
{
    private sealed class Active
    {
        public required PlaySession Session;
        public int Pid;                 // 0 : partie suivie par le lanceur
        public Game? Launched;
        public int Misses;
        public double Watts; public int Samples;
        public bool Listed;
        public DateTime Began = DateTime.Now;
        public string Path = "";        // exécutable vu au premier plan (jeu lancé hors d'AstraHub)
    }

    private const int TickMs = 5000;
    private readonly object _gate = new();
    private readonly List<Active> _active = new();
    private JournalData _data = new();
    private Timer? _timer;
    private bool _disposed;
    internal bool Polling { get; private set; }
    internal static bool NeedsPolling(bool journal, int active) => journal || active > 0;
    private DateTime _lastTick, _lastSave;
    private int _tick, _busy;

    public event Action? Changed;
    internal event Action? SessionStarted;
    /// <summary>Une partie vient de se terminer (clé, nom).</summary>
    public event Action<string, string>? Ended;
    /// <summary>Une partie notée vient de se terminer, avec ses mesures.</summary>
    internal event Action<PlaySession>? Finished;

    public static string? FileOverride { get; set; }
    private static string DataFile => FileOverride ?? Path.Combine(AppPaths.Root, "journal.json");

    public void Load() => _data = Store.Load<JournalData>(DataFile);

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer != null) return;
            Load();
            App.Launcher.GameStarted += OnLaunched;
            App.Launcher.Finished += OnFinished;
            _timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
            UpdatePolling();
        }
    }

    internal void JournalChanged() { lock (_gate) UpdatePolling(); }

    // Une partie déjà commencée doit encore être chronométrée et clôturée après une pause du journal.
    private void UpdatePolling()
    {
        bool run = NeedsPolling(App.Settings.Journal, _active.Count);
        if (_timer == null || Polling == run) return;
        if (run) _lastTick = DateTime.UtcNow;
        Polling = run;
        int period = run ? TickMs : Timeout.Infinite;
        _timer.Change(period, period);
    }

    public List<PlaySession> Sessions { get { lock (_gate) return _data.Sessions.ToList(); } }
    /// <summary>Jeu en cours (nom), ou vide.</summary>
    public string Current { get { lock (_gate) return _active.FirstOrDefault()?.Session.Name ?? ""; } }

    // ───────────── Suivi ─────────────
    internal static PlaySession SessionFor(Game g)
    {
        if (!g.Id.StartsWith("emu_")) return new() { Key = "pc:" + g.Id, Name = g.Name, Where = g.StoreName, Start = DateTime.Now };
        if (g.RomPath.Length > 0 && EmuLibrary.KnownRoms.TryGetValue(g.RomPath, out var rom))
        {
            string official = RomCovers.TitleOf(rom.Key);
            return new() { Key = "emu:" + rom.Key, Name = official.Length > 0 ? official : rom.Title, Where = rom.Console, Start = DateTime.Now };
        }
        return new() { Key = "app:" + g.Id, Name = g.Name, Where = "Émulateur", Start = DateTime.Now };
    }

    internal void OnLaunched(Game g)
    {
        lock (_gate)
        {
            if (_timer == null || !App.Settings.Journal) return;
            var session = SessionFor(g);
            // Déjà suivie au premier plan (lancement lent) : le lanceur prend le relais.
            if (_active.FirstOrDefault(a => a.Session.Key == session.Key) is { } known) { known.Launched = g; known.Pid = 0; return; }
            Begin(new Active { Session = Continue(session), Launched = g });
        }
    }

    private void OnFinished(Game g, bool started, TimeSpan duration)
    {
        Active? done;
        lock (_gate)
        {
            done = _active.FirstOrDefault(a => ReferenceEquals(a.Launched, g));
            if (done == null) return;
            _active.Remove(done);
            UpdatePolling();
        }
        Finish(done);
    }

    /// <summary>Même jeu relancé moins de 3 minutes après (lanceur intermédiaire, redémarrage) : la même partie continue.</summary>
    private PlaySession Continue(PlaySession s)
    {
        var last = _data.Sessions.LastOrDefault(x => x.Key == s.Key);
        return last != null && s.Start - last.Start.AddMinutes(last.Minutes) < TimeSpan.FromMinutes(3) ? last : s;
    }

    private void Begin(Active a)
    {
        a.Listed = _data.Sessions.Contains(a.Session);
        _active.Add(a);
        SessionStarted?.Invoke();
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        var ended = new List<Active>();
        bool changed = false;
        try
        {
            double minutes;
            bool any;
            lock (_gate)
            {
                if (!Polling) return;
                var now = DateTime.UtcNow;
                minutes = Math.Min((now - _lastTick).TotalMinutes, 3 * TickMs / 60000.0);
                _lastTick = now;
                _tick++;
                any = _active.Count > 0;
            }
            double? watts = null;
            if (any && _tick % 2 == 0)
                try
                {
                    var s = App.Power.ReadForJournal();
                    if (s.Complete || s.Battery != null) watts = s.Load;
                }
                catch { }
            lock (_gate)
            {
                if (!Polling) return;
                foreach (var a in _active.ToList())
                {
                    a.Session.Minutes += minutes;
                    if (watts is double w)
                    {
                        a.Watts += w; a.Samples++;
                        a.Session.Wh += w * minutes * 2 / 60;   // une mesure pour deux relevés
                    }
                    if (!a.Listed && a.Session.Minutes >= 1) { a.Listed = true; _data.Sessions.Add(a.Session); changed = true; }
                    if (a.Pid == 0) continue;
                    if (Alive(a.Pid)) { a.Misses = 0; continue; }
                    if (++a.Misses >= 2) { _active.Remove(a); ended.Add(a); }
                }
                if (App.Settings.Journal && FindForeground() is var (pid, session) && session != null && !_active.Any(a => a.Session.Key == session.Key || a.Pid == pid))
                {
                    Begin(new Active { Session = Continue(session), Pid = pid, Path = ProcessUtil.GetPath(pid) ?? "" });
                    CrashDiag.Watch(pid);
                }
                // Enregistrement régulier : une coupure ne fait perdre que deux minutes.
                if (_active.Any(a => a.Listed) && _lastTick - _lastSave > TimeSpan.FromMinutes(2)) { Save(); changed = true; }
                UpdatePolling();
            }
        }
        catch (Exception e) { Log.Error("Journal de jeu", e); }
        finally { _busy = 0; }
        foreach (var a in ended) Finish(a);
        if (changed) Changed?.Invoke();
    }

    /// <summary>Fournit le rapport de performances d'une partie qui se termine (service de mesures).</summary>
    public Func<PlaySession, PerfReport?>? PerfAtEnd;
    /// <summary>Rapport de fin de partie prêt (partie d'au moins 5 minutes mesurée, ou plantage détecté).</summary>
    public event Action<PlaySession>? Reported;

    /// <summary>Parties en cours : clé, nom et processus connus du jeu.</summary>
    public List<(string Key, string Name, List<int> Pids)> Running()
    {
        lock (_gate)
            return _active.Select(a => (a.Session.Key, a.Session.Name,
                a.Pid > 0 ? new List<int> { a.Pid } : a.Launched is { } g ? App.Launcher.RunningPids.Where(kv => kv.Value == g.Id).Select(kv => kv.Key).ToList() : new List<int>())).ToList();
    }

    private void Finish(Active a)
    {
        var ended = DateTime.Now;
        try { if (PerfAtEnd?.Invoke(a.Session) is { } perf) a.Session.Perf = PerfReport.Merge(a.Session.Perf, perf); }
        catch (Exception e) { Log.Error("Rapport de partie", e); }
        bool listed;
        lock (_gate)
        {
            // Partie de moins d'une minute : gardée seulement si elle s'est terminée par un plantage (diagnostic ci-dessous).
            listed = a.Listed || a.Session.Minutes >= 1;
            if (!a.Listed && listed) _data.Sessions.Add(a.Session);
            if (listed) Save();
        }
        if (listed) Log.Info($"Journal : {a.Session.Name}, {a.Session.Minutes:0} min.");
        Ended?.Invoke(a.Session.Key, a.Session.Name);
        if (listed) { Changed?.Invoke(); Finished?.Invoke(a.Session); }
        var (dirs, exes) = Targets(a);
        _ = Task.Run(async () =>
        {
            try
            {
                // Le rapport d'erreur de Windows arrive quelques secondes après la fermeture du jeu.
                await Task.Delay(CrashDiag.Delay);
                if (dirs.Count + exes.Count > 0 && CrashDiag.Diagnose(a.Began, ended, dirs, exes) is { } crash)
                {
                    a.Session.Crash = crash;
                    Log.Info($"Plantage de {a.Session.Name} : {crash.Title} ({crash.Evidence}).");
                    lock (_gate)
                    {
                        if (!_data.Sessions.Contains(a.Session)) _data.Sessions.Add(a.Session);
                        Save();
                    }
                    Changed?.Invoke();
                }
            }
            catch (Exception e) { Log.Error("Diagnostic de plantage", e); }
            if (a.Session.Perf is { Minutes: >= 5 } || a.Session.Crash?.When == ended) Reported?.Invoke(a.Session);
        });
    }

    /// <summary>Dossier et exécutables du jeu d'une partie, pour reconnaître ses rapports d'erreur.</summary>
    private static (List<string> Dirs, List<string> Exes) Targets(Active a)
    {
        var dirs = new List<string>();
        var exes = new List<string>();
        Game? g = a.Launched;
        if (g == null && a.Session.Key.StartsWith("pc:"))
            g = App.Library.Snapshot().FirstOrDefault(x => "pc:" + x.Id == a.Session.Key);
        if (g != null)
        {
            if (g.InstallDir.Length > 0 && ProcessUtil.IsSafeGameDir(g.InstallDir)) dirs.Add(g.InstallDir);
            if (g.ExePath.Length > 0) exes.Add(System.IO.Path.GetFileName(g.ExePath));
        }
        if (a.Path.Length > 0) exes.Add(System.IO.Path.GetFileName(a.Path));
        return (dirs, exes.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static bool Alive(int pid) { try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch (System.ComponentModel.Win32Exception) { return true; } catch { return false; } }

    private int _lastPid, _lastGen; private PlaySession? _lastMatch;
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Jeu au premier plan lancé hors d'AstraHub (Steam, raccourci…) : seulement un jeu de la bibliothèque ou un émulateur connu.</summary>
    private (int, PlaySession?) FindForeground()
    {
        int pid = ProcessUtil.ForegroundPid();
        if (pid <= 4 || pid == Environment.ProcessId || App.Launcher.RunningPids.ContainsKey(pid)) return (0, null);
        int gen = App.Library.Generation;
        if (pid == _lastPid && _lastMatch == null && gen == _lastGen) return (0, null);
        _lastPid = pid;
        _lastGen = gen;
        _lastMatch = null;
        if (ProcessUtil.GetPath(pid) is not string path) return (0, null);
        if (App.Settings.Emulators.ToList().FirstOrDefault(e => e.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase)) is { } emu)
            _lastMatch = new() { Key = "app:emu_" + emu.Id, Name = emu.Name, Where = "Émulateur", Start = DateTime.Now };
        else
        {
            var game = App.Library.Snapshot().FirstOrDefault(g => !g.Hidden && (g.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase)
                || ProcessUtil.IsSafeGameDir(g.InstallDir) && ProcessUtil.IsUnder(path, g.InstallDir)));
            if (game != null) _lastMatch = SessionFor(game);
            // Jeu installé après la dernière analyse (Steam ou un autre lanceur) : la bibliothèque est relue, et la partie
            // est reconnue au relevé suivant. Une seule demande par dossier : un outil rangé là n'en relance pas d'autres.
            else if (LibraryService.LauncherDir(path, App.Settings.GameFolders.ToList()) is string dir && !_asked.Contains(dir)
                && App.Library.RescanSoon(Path.GetFileName(dir) + " est ouvert mais pas encore dans la bibliothèque"))
                _asked.Add(dir);
        }
        return (pid, _lastMatch);
    }

    private void Save()
    {
        _lastSave = DateTime.UtcNow;
        if (_data.Sessions.Count > 8000) _data.Sessions.RemoveRange(0, _data.Sessions.Count - 8000);
        Store.Save(DataFile, _data);
    }

    public void Remove(PlaySession s) { lock (_gate) { _data.Sessions.Remove(s); Save(); } Changed?.Invoke(); }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            Polling = false;
            _timer?.Dispose();
            _timer = null;
            App.Launcher.GameStarted -= OnLaunched;
            App.Launcher.Finished -= OnFinished;
            foreach (var a in _active)
                try { if (PerfAtEnd?.Invoke(a.Session) is { } perf) a.Session.Perf = PerfReport.Merge(a.Session.Perf, perf); } catch { }
            foreach (var a in _active.Where(a => !a.Listed && a.Session.Minutes >= 1)) _data.Sessions.Add(a.Session);
            if (_active.Count > 0) Save();
            _active.Clear();
        }
    }

    // ───────────── Totaux ─────────────
    /// <summary>Temps total : celui de Steam s'il est plus grand (il compte depuis toujours), sinon celui du journal.</summary>
    public double TotalMinutes(string key)
    {
        double tracked;
        lock (_gate) tracked = _data.Sessions.Where(s => s.Key == key).Sum(s => s.Minutes);
        if (key.StartsWith("pc:") && App.Library.Snapshot().FirstOrDefault(g => g.Id == key[3..]) is { SteamAppId.Length: > 0 } game)
            return Math.Max(tracked, SteamStats.Get(game.SteamAppId).Minutes);
        if (key.StartsWith("emu:"))
            return Math.Max(tracked, App.Settings.Emu.Tracks.Where(t => t.Key.StartsWith(key[4..] + "|")).Sum(t => t.Value.Minutes));
        return tracked;
    }

    public DateTime? LastPlayed(string key)
    {
        DateTime? last;
        lock (_gate) last = _data.Sessions.LastOrDefault(s => s.Key == key)?.Start;
        DateTime? other = null;
        if (key.StartsWith("pc:") && App.Library.Snapshot().FirstOrDefault(g => g.Id == key[3..]) is { } game)
        {
            other = game.LastPlayed == default ? null : game.LastPlayed;
            if (game.SteamAppId.Length > 0 && SteamStats.Get(game.SteamAppId).Last is DateTime steam && (other == null || steam > other)) other = steam;
        }
        else if (key.StartsWith("emu:") && App.Settings.RomPlays.TryGetValue(key[4..], out var p)) other = p.Last;
        return last == null ? other : other == null || last > other ? last : other;
    }

    public static string Duration(double minutes)
    {
        int m = (int)Math.Round(minutes);
        return m < 60 ? $"{m} min" : m < 600 ? $"{m / 60} h {m % 60:00}" : $"{m / 60:N0} h";
    }
}

/// <summary>Temps de jeu tenu par Steam sur ce PC (localconfig.vdf, lu seulement).</summary>
public static class SteamStats
{
    private static Dictionary<string, (double Minutes, DateTime? Last)> _apps = new();
    private static DateTime _read, _stamp;

    private static int _refreshing;

    /// <summary>Réponse immédiate (dernière lecture) ; la relecture des fichiers de Steam se fait à part.</summary>
    public static (double Minutes, DateTime? Last) Get(string appId)
    {
        if (_apps.Count == 0 && _stamp == default) Refresh();
        else if (DateTime.UtcNow - _read > TimeSpan.FromMinutes(1) && Interlocked.Exchange(ref _refreshing, 1) == 0)
            Task.Run(() => { try { Refresh(); } finally { _refreshing = 0; } });
        return _apps.TryGetValue(appId, out var v) ? v : (0, null);
    }

    /// <summary>Tous les jeux joués sur ce PC d'après Steam, installés ou non (numéro → minutes, dernière partie).</summary>
    public static Dictionary<string, (double Minutes, DateTime? Last)> All()
    {
        Get("0");
        return _apps;
    }

    private static void Refresh()
    {
        if (DateTime.UtcNow - _read < TimeSpan.FromMinutes(1)) return;
        _read = DateTime.UtcNow;
        try
        {
            string steam = SteamScanner.FindSteamPath(App.Settings.SteamPath);
            if (steam.Length == 0) return;
            // Plusieurs comptes sur ce PC : pour chaque jeu, celui qui y a le plus joué.
            var files = Directory.GetDirectories(Path.Combine(steam, "userdata")).Select(d => Path.Combine(d, "config", "localconfig.vdf")).Where(File.Exists).ToList();
            if (files.Count == 0) return;
            var stamp = files.Max(File.GetLastWriteTimeUtc);
            if (stamp == _stamp) return;
            var all = new Dictionary<string, (double Minutes, DateTime? Last)>();
            foreach (string file in files)
            {
                using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                foreach (var (app, (minutes, last)) in Parse(reader.ReadToEnd()))
                {
                    all.TryGetValue(app, out var old);
                    all[app] = (Math.Max(old.Minutes, minutes), old.Last == null || last > old.Last ? last : old.Last);
                }
            }
            _apps = all;
            _stamp = stamp;
        }
        catch (Exception e) { Log.Error("Temps de jeu Steam", e); }
    }

    public static Dictionary<string, (double, DateTime?)> Parse(string vdf)
    {
        var result = new Dictionary<string, (double, DateTime?)>();
        foreach (Match m in Regex.Matches(vdf, "\"(\\d+)\"\\s*\\{([^{}]*)"))
        {
            var time = Regex.Match(m.Groups[2].Value, "\"Playtime\"\\s*\"(\\d+)\"");
            if (!time.Success) continue;
            var last = Regex.Match(m.Groups[2].Value, "\"LastPlayed\"\\s*\"(\\d+)\"");
            DateTime? when = last.Success && long.TryParse(last.Groups[1].Value, out long unix) && unix > 86400 * 365 ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime : null;
            result[m.Groups[1].Value] = (double.Parse(time.Groups[1].Value), when);
        }
        return result;
    }
}
