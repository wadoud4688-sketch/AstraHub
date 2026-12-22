using System.Runtime.InteropServices;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace AstraHub.Services;

/// <summary>
/// Jeux installés ou désinstallés pendant qu'AstraHub tourne : la bibliothèque se met à jour d'elle-même, sans attendre le
/// prochain démarrage. Windows prévient AstraHub quand change l'un des endroits où un jeu s'inscrit (manifestes de Steam et
/// d'Epic, dossiers de jeux de l'utilisateur, jeux Xbox, liste des programmes installés) : aucune relecture périodique.
/// Huit secondes après le dernier changement, et jamais pendant une partie, les jeux présents sont comparés à la bibliothèque.
/// </summary>
public sealed class InstallWatcher : IDisposable
{
    /// <summary>Calme attendu après le dernier changement ; une installation qui n'en finit pas est quand même relue chaque minute.</summary>
    internal static int Quiet { get; set; } = 8000;
    private const int Longest = 60_000, Retry = 30_000;

    /// <summary>Dossier surveillé ; <c>Deep</c> : avec ses sous-dossiers.</summary>
    private readonly record struct Place(string Folder, bool Deep, string Kind);

    private readonly object _gate = new();
    private readonly List<FileSystemWatcher> _folders = new();
    private readonly List<RegistryWatch> _keys = new();
    private List<Place> _places = new();
    private System.Threading.Timer? _timer;
    private long _first;
    private bool _checking, _again, _refreshing, _registry, _broken;

    /// <summary>Sur le fil d'interface.</summary>
    public void Start()
    {
        if (_timer != null) return;
        _timer = new System.Threading.Timer(_ => OnQuiet());
        // Une analyse se termine : dossier de jeux ajouté dans les réglages, nouveau disque Steam… la surveillance suit.
        App.Library.Changed += OnLibrary;
        _ = RefreshAsync();
    }

    private void OnLibrary() { if (!App.Library.IsScanning) _ = RefreshAsync(); }

    // ───────────── Où regarder ─────────────
    private static List<Place> Places(bool steam, string steamPath, bool stores, List<string> folders)
    {
        var list = new List<Place>();
        if (steam && SteamScanner.FindSteamPath(steamPath) is { Length: > 0 } path)
            foreach (string lib in SteamScanner.GetLibraries(path)) list.Add(new(Path.Combine(lib, "steamapps"), false, "steam"));
        if (stores)
        {
            list.Add(new(StoreScanner.EpicManifestsDir(), false, "epic"));
            foreach (string root in StoreScanner.XboxRoots()) list.Add(new(root, true, "xbox"));
        }
        // Un disque entier choisi comme dossier de jeux : sa racine seulement, le reste bouge sans arrêt.
        foreach (string folder in folders) list.Add(new(folder, folder.TrimEnd('\\', '/').Length > 2, "dossier"));
        return list.Where(p => Directory.Exists(p.Folder) && Fixed(p.Folder))
            .GroupBy(p => p.Folder.TrimEnd('\\', '/'), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    /// <summary>Clé USB ou lecteur réseau : non surveillés, pour ne pas empêcher de les retirer.</summary>
    private static bool Fixed(string folder)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root && !root.StartsWith(@"\\") && new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch { return false; }
    }

    private async Task RefreshAsync()
    {
        if (_refreshing || _timer == null) return;
        _refreshing = true;
        try
        {
            var s = App.Settings;
            bool steam = s.ScanSteam, stores = s.ScanStores;
            string steamPath = s.SteamPath;
            var folders = s.GameFolders.ToList();
            var places = await Task.Run(() => Places(steam, steamPath, stores, folders));
            if (_timer == null) return;
            if (_broken || !places.SequenceEqual(_places))
            {
                _broken = false;
                foreach (var w in _folders) w.Dispose();
                _folders.Clear();
                foreach (var place in places) Watch(place);
                _places = places;
            }
            if (stores != _registry)
            {
                _registry = stores;
                foreach (var k in _keys) k.Dispose();
                _keys.Clear();
                if (stores) WatchRegistry();
            }
        }
        catch (Exception e) { Log.Error("Surveillance des installations", e); }
        finally { _refreshing = false; }
    }

    private void Watch(Place place)
    {
        try
        {
            var w = new FileSystemWatcher(place.Folder)
            {
                IncludeSubdirectories = place.Deep,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | (place.Kind is "steam" or "epic" ? NotifyFilters.LastWrite : 0),
            };
            void Look(string file) { if (Matters(place, file)) Poke(); }
            w.Created += (_, e) => Look(e.FullPath);
            w.Deleted += (_, e) => Look(e.FullPath);
            w.Changed += (_, e) => Look(e.FullPath);
            w.Renamed += (_, e) => { Look(e.FullPath); Look(e.OldFullPath); };
            // Trop de changements d'un coup : Windows arrête de prévenir. La surveillance est refaite après la vérification.
            w.Error += (_, _) => { _broken = true; Poke(); };
            w.EnableRaisingEvents = true;
            _folders.Add(w);
        }
        catch (Exception e) { Log.Error("Surveillance de " + place.Folder, e); }
    }

    /// <summary>Changement qui peut venir d'une installation. Une partie écrit aussi dans le dossier de son jeu : ces fichiers ne comptent pas.</summary>
    private static bool Matters(Place place, string file)
    {
        string name = Path.GetFileName(file);
        switch (place.Kind)
        {
            case "steam":
                return name.EndsWith(".acf", StringComparison.OrdinalIgnoreCase) || name.Equals("libraryfolders.vdf", StringComparison.OrdinalIgnoreCase);
            case "epic":
                return name.EndsWith(".item", StringComparison.OrdinalIgnoreCase);
        }
        if (Path.GetRelativePath(place.Folder, file).IndexOf('\\') < 0) return true;   // dossier d'un jeu apparu ou disparu
        if (place.Kind == "xbox") return name.Equals("MicrosoftGame.config", StringComparison.OrdinalIgnoreCase);
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !App.Library.Snapshot().Any(g => g.InstallDir.Length > 0 && ProcessUtil.IsUnder(file, g.InstallDir));
    }

    private void WatchRegistry()
    {
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var (hive, view, path) in new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64, uninstall), (RegistryHive.LocalMachine, RegistryView.Registry32, uninstall),
            (RegistryHive.CurrentUser, RegistryView.Default, uninstall),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\GOG.com\Games"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Ubisoft\Launcher\Installs"),
        })
            if (RegistryWatch.Open(hive, view, path, Poke) is { } key) _keys.Add(key);
    }

    // ───────────── Vérifier ─────────────
    /// <summary>Un changement a eu lieu (n'importe quel fil).</summary>
    private void Poke()
    {
        lock (_gate)
        {
            long now = Environment.TickCount64;
            if (_first == 0) _first = now;
            _timer?.Change(Math.Clamp(Longest - (now - _first), 0, Quiet), Timeout.Infinite);
        }
    }

    private void Later() { lock (_gate) _timer?.Change(Retry, Timeout.Infinite); }

    private void OnQuiet()
    {
        lock (_gate) _first = 0;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _ = CheckAsync());
    }

    private async Task CheckAsync()
    {
        if (_timer == null || App.Quitting) return;
        if (_checking) { _again = true; return; }
        if (UpdateService.Playing || App.Library.IsScanning) { Later(); return; }
        _checking = true;
        try
        {
            if (await App.Library.DiffersAsync(App.Settings) && _timer != null)
            {
                if (UpdateService.Playing) Later();
                else if (await App.Library.RescanAsync(App.Settings) is { } change) Announce(change);
                else Later();
            }
            await RefreshAsync();
        }
        catch (Exception e) { Log.Error("Jeux installés ou désinstallés", e); }
        finally
        {
            _checking = false;
            if (_again) { _again = false; Poke(); }
        }
    }

    private static void Announce(LibraryChange change)
    {
        if (Message(change) is not { } text) return;
        Log.Info("Bibliothèque : " + text);
        App.Toast(text);
    }

    /// <summary>Phrase qui annonce le changement, ou null s'il n'y en a pas.</summary>
    internal static string? Message(LibraryChange change)
    {
        static string Names(IReadOnlyList<Game> games) => games.Count switch
        {
            1 => games[0].Name,
            2 => games[0].Name + " et " + games[1].Name,
            _ => $"{games[0].Name}, {games[1].Name} et {games.Count - 2} autre{(games.Count > 3 ? "s" : "")}",
        };
        var parts = new List<string>();
        if (change.Added.Count > 0) parts.Add(Names(change.Added) + (change.Added.Count > 1 ? " ajoutés" : " ajouté") + " à la bibliothèque.");
        if (change.Removed.Count > 0) parts.Add(Names(change.Removed) + (change.Removed.Count > 1 ? " désinstallés, retirés" : " désinstallé, retiré") + " de la bibliothèque.");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    public void Dispose()
    {
        App.Library.Changed -= OnLibrary;
        lock (_gate) { _timer?.Dispose(); _timer = null; }
        foreach (var w in _folders) w.Dispose();
        _folders.Clear();
        foreach (var k in _keys) k.Dispose();
        _keys.Clear();
        _places = new();
        _registry = false;
    }

    /// <summary>Clé du registre surveillée par Windows, en lecture seule : il signale un évènement au premier changement, sans rien relire entre-temps.</summary>
    private sealed class RegistryWatch : IDisposable
    {
        private const int Name = 1, LastSet = 4, ThreadAgnostic = 0x10000000;

        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool subtree, int filter, SafeWaitHandle signal, bool asynchronous);

        private readonly RegistryKey _key;
        private readonly AutoResetEvent _signal = new(false);
        private readonly object _gate = new();
        private RegisteredWaitHandle? _wait;
        private bool _closed;

        private RegistryWatch(RegistryKey key) => _key = key;

        /// <summary>Null si la clé n'existe pas (lanceur absent) ou ne peut pas être suivie.</summary>
        public static RegistryWatch? Open(RegistryHive hive, RegistryView view, string path, Action changed)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                if (root.OpenSubKey(path) is not { } key) return null;
                var watch = new RegistryWatch(key);
                if (!watch.Arm()) { watch.Dispose(); return null; }
                // Réarmé avant de prévenir : un changement survenu pendant la vérification n'est pas perdu.
                watch._wait = ThreadPool.RegisterWaitForSingleObject(watch._signal, (_, _) => { if (watch.Arm()) changed(); }, null, Timeout.Infinite, false);
                return watch;
            }
            catch (Exception e) { Log.Error("Surveillance du registre " + path, e); return null; }
        }

        private bool Arm()
        {
            lock (_gate)
                return !_closed && RegNotifyChangeKeyValue(_key.Handle, true, Name | LastSet | ThreadAgnostic, _signal.SafeWaitHandle, true) == 0;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_closed) return;
                _closed = true;
                _wait?.Unregister(null);
                _key.Dispose();
                _signal.Dispose();
            }
        }
    }
}
