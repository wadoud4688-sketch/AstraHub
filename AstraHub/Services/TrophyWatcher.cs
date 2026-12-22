using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Joue le son de trophée de la PlayStation 3 quand un jeu en débloque un dans RPCS3. RPCS3 enregistre le trophée juste avant de
/// montrer sa notification, mais n'a pas de son : celui-ci est lu dans le firmware de l'utilisateur. Windows prévient AstraHub quand le
/// fichier change : rien n'est surveillé en boucle, et rien n'est écrit chez RPCS3.
/// </summary>
internal sealed class TrophyWatcher : IDisposable
{
    /// <summary>RPCS3 montre ses notifications l'une après l'autre : 5 s, puis 1,5 s pour sortir. Le son de la suivante attend son tour.</summary>
    internal const int PopupMs = 6500;

    private readonly object _gate = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    /// <summary>Trophées déjà débloqués, par dossier de jeu.</summary>
    private readonly Dictionary<string, HashSet<int>> _known = new(StringComparer.OrdinalIgnoreCase);
    private string _watched = "";
    private long _next;
    /// <summary>Joue le son (remplacé par les bancs de test).</summary>
    internal Action Ring = UiSounds.Trophy;

    /// <summary>Suit les RPCS3 connus. Rappelé quand la liste des émulateurs change ; sans changement, ne fait rien.</summary>
    public void Start()
    {
        lock (_gate)
        {
            var homes = Ps3Trophies.Homes(App.Settings.Emulators.ToList());
            string watched = string.Join("|", homes.Select(h => h.Home));
            if (watched == _watched) return;
            Stop();
            foreach (var (home, emulator) in homes)
                try
                {
                    foreach (string folder in Ps3Trophies.Folders(home)) _known[folder] = State(folder) ?? new();
                    var watcher = new FileSystemWatcher(home, Ps3Trophies.StateFile) { IncludeSubdirectories = true, InternalBufferSize = 32768, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                    // RPCS3 écrit un fichier à part, puis le met à la place de l'ancien.
                    watcher.Changed += (_, e) => Look(e.FullPath, emulator);
                    watcher.Created += (_, e) => Look(e.FullPath, emulator);
                    watcher.Renamed += (_, e) => Look(e.FullPath, emulator);
                    watcher.Error += (_, e) => { Log.Error("Suivi des trophées PlayStation 3", e.GetException()); Catch(home, emulator); };
                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);
                }
                catch (Exception ex) { Log.Error("Suivi des trophées PlayStation 3", ex); }
            _watched = watched;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            foreach (var watcher in _watchers) watcher.Dispose();
            _watchers.Clear();
            _known.Clear();
            _watched = "";
        }
    }

    public void Dispose() => Stop();

    /// <summary>Trop de changements à la fois : on relit tout plutôt que d'en manquer un.</summary>
    private void Catch(string home, string emulator)
    {
        try { foreach (string folder in Ps3Trophies.Folders(home).ToList()) Look(Path.Combine(folder, Ps3Trophies.StateFile), emulator); }
        catch (Exception ex) { Log.Error("Suivi des trophées PlayStation 3", ex); }
    }

    private void Look(string file, string emulator)
    {
        if (!Path.GetFileName(file).Equals(Ps3Trophies.StateFile, StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(file) is not { } folder) return;
        int fresh;
        lock (_gate)
        {
            if (State(folder) is not { } now) return;   // pas encore complet : un autre événement suit
            // Une liste jamais vue commence vide ; déjà remplie, elle vient d'une copie de sauvegarde, pas d'une partie.
            if (!_known.TryGetValue(folder, out var before)) before = now.Count > 1 ? now : new();
            _known[folder] = now;
            fresh = now.Count(id => !before.Contains(id));
        }
        // Plus de deux à la fois (le dernier et le platine) : une sauvegarde remise en place.
        if (fresh is 0 or > 2 || !App.Settings.Emu.TrophySound || File.Exists(Path.Combine(emulator, "sounds", "snd_trophy.wav"))) return;
        Log.Info($"Trophée PlayStation 3 débloqué ({Path.GetFileName(folder)}).");
        for (int i = 0; i < fresh; i++)
        {
            long clock = Environment.TickCount64, at;
            lock (_gate) { at = Math.Max(clock, _next); _next = at + PopupMs; }
            if (at <= clock) Ring(); else _ = Task.Delay((int)(at - clock)).ContinueWith(_ => Ring());
        }
    }

    private static HashSet<int>? State(string folder)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try { return Ps3Trophies.Earned(Ps3Trophies.ReadShared(Path.Combine(folder, Ps3Trophies.StateFile))).Keys.ToHashSet(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Thread.Sleep(15); }
        }
        return null;
    }
}
