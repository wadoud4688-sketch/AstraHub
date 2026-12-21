using System.Net;
using System.Net.NetworkInformation;
using AstraHub.Core;

namespace AstraHub.Services;

// Piloté sur le dispatcher. Aucune sonde hors d’une session demandée par l’utilisateur.
internal sealed class NetworkSession
{
    internal static readonly NetworkSession Current = new();
    // PingReply fournit des millisecondes entières. Zéro est une réponse sous la résolution.
    internal static string Duration(long? value) => value switch
    {
        null => "sans réponse",
        0 => "< 1 ms",
        _ => $"{value} ms"
    };
    internal sealed class Series
    {
        private long _total, _steps;
        private int _pairs;
        private long? _previous;
        public int Sent { get; private set; }
        public int Missing { get; private set; }
        public long? Peak { get; private set; }
        public double? Mean => Sent > Missing ? (double)_total / (Sent - Missing) : null;
        public string MeanLabel => Mean is double mean ? (mean < 1 ? "< 1 ms" : $"{mean:0.##} ms") : "sans réponse";
        public double? Jitter => _pairs > 0 ? (double)_steps / _pairs : null;
        /// <summary>Oublie la dernière valeur : la gigue ne se calcule pas entre deux cartes réseau.</summary>
        public void Break() => _previous = null;
        public void Add(long? ms)
        {
            Sent++;
            if (ms is long value)
            {
                _total += value;
                if (_previous is long last) { _steps += Math.Abs(last - value); _pairs++; }
                if (Peak == null || value > Peak) Peak = value;
            }
            else Missing++;
            _previous = ms;
        }
    }

    private CancellationTokenSource? _stop;
    internal bool Running => _stop != null;
    internal Series Local { get; private set; } = new();
    internal Series Internet { get; private set; } = new();
    internal string Status { get; private set; } = "Prêt";
    internal string Game { get; private set; } = "";
    internal DateTime? PeakTime { get; private set; }
    internal event Action? Changed;

    /// <summary>Carte et box utilisées. Une passerelle seule suffit pour les tests.</summary>
    internal sealed record Route(string Id, string Label, IPAddress Gateway)
    {
        public static implicit operator Route(IPAddress gateway) => new("", "", gateway);
        internal static Route? From(ActiveLink? link) => link != null && IPAddress.TryParse(link.Gateway, out var gateway)
            ? new(link.Id, link.Wifi ? "Wi-Fi" : "câble", gateway) : null;
    }

    /// <summary>Open : sonde Internet sans réponse alors qu’une connexion TCP passe. Switched : première mesure après un changement de carte.</summary>
    internal readonly record struct Sample(DateTime Time, long? Box, long? Remote, bool Open = false, bool Switched = false)
    {
        internal bool Online => Remote != null || Open;
    }
    internal string Event { get; private set; } = "";
    private volatile bool _routeChanged;
    internal void NoticeRouteChange() => _routeChanged = true;
    private readonly List<Sample> _history = new();
    internal IReadOnlyList<Sample> History => _history;

    internal static long? P95(IEnumerable<long?> values)
    {
        var sorted = values.OfType<long>().Order().ToArray();
        return sorted.Length < 20 ? null : sorted[(sorted.Length * 95 - 1) / 100];
    }

    internal IReadOnlyList<Sample> LastMinute()
    {
        if (_history.Count == 0) return _history;
        var start = _history[^1].Time.AddMinutes(-1);
        return _history.Where(p => p.Time >= start).ToArray();
    }

    internal void Record(DateTime time, long? box, long? remote, bool open = false, bool switched = false)
    {
        if (switched) { Local.Break(); Internet.Break(); }
        if (_history.Count >= 901) _history.RemoveAt(0);
        _history.Add(new(time, box, remote, open, switched));
        if (remote is long ms && (Internet.Peak == null || ms > Internet.Peak)) PeakTime = time;
        Local.Add(box);
        Internet.Add(remote);
    }
    internal void Stop() => _stop?.Cancel();

    /// <summary>
    /// Ce que les sondes permettent d’affirmer. Une sonde sans réponse n’est une coupure que si aucune connexion TCP ne passe non plus.
    /// </summary>
    internal string Diagnosis()
    {
        if (_history.Count < 5) return "";
        int cuts = _history.Count(p => !p.Online);
        bool boxAnswers = _history.Any(p => p.Box != null);
        if (cuts > 0)
        {
            string count = cuts == 1 ? "1 mesure sans connexion" : $"{cuts} mesures sans connexion";
            if (!boxAnswers) return count + ". Ta box ne répond jamais aux sondes, impossible de situer la coupure.";
            int before = _history.Count(p => !p.Online && p.Box == null), after = cuts - before;
            return count + (after == 0 ? ", entre ce PC et la box (Wi-Fi, câble ou box)."
                : before == 0 ? ", après la box (opérateur ou Internet)."
                : $" : {before} avant la box, {after} après.");
        }
        var notes = new List<string> { "Aucune coupure" };
        if (!boxAnswers) notes.Add("ta box ignore les sondes");
        int ignored = _history.Count(p => p.Open);
        if (ignored == _history.Count) notes.Add("Internet passe mais ignore les sondes, temps de réponse indisponible");
        else if (ignored > 0) notes.Add(ignored == 1 ? "1 sonde Internet perdue sans couper la connexion" : $"{ignored} sondes Internet perdues sans couper la connexion");
        return string.Join(" · ", notes) + ".";
    }

    /// <summary>Connexion TCP au même serveur : elle passe quand seules les sondes (ICMP) sont bloquées.</summary>
    internal static async Task<bool> Reach(IPAddress target)
    {
        using var limit = new CancellationTokenSource(1000);
        try
        {
            using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            await socket.ConnectAsync(new IPEndPoint(target, 443), limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException) { return false; }
    }

    internal static async Task<long?> Probe(IPAddress target)
    {
        try
        {
            using var ping = new Ping();
            var response = await ping.SendPingAsync(target, 1000).ConfigureAwait(false);
            return response.Status == IPStatus.Success ? response.RoundtripTime : null;
        }
        catch (Exception ex) when (ex is PingException or System.Net.Sockets.SocketException or UnauthorizedAccessException)
        { return null; }
    }

    internal async Task Run(Route start, Func<string> currentGame, Func<IPAddress,Task<long?>> probe,
        Func<IPAddress,Task<bool>>? reach = null, Func<Task<Route?>>? findRoute = null)
    {
        if (Running) return;
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        _stop = stop;
        _history.Clear();
        Local = new();
        Internet = new();
        Game = "";
        PeakTime = null;
        Event = "";
        Status = "Mesure en cours";
        _routeChanged = false;
        Route? route = start;
        bool switched = false;
        NetworkAddressChangedEventHandler moved = (_, _) => _routeChanged = true;
        if (findRoute != null) NetworkChange.NetworkAddressChanged += moved;
        var remote = IPAddress.Parse("1.1.1.1");
        try
        {
            Changed?.Invoke();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            do
            {
                var game = currentGame();
                if (Game.Length != 0 && game != Game) { Status = "Fin de partie"; return; }
                if (game.Length > 0 && Game.Length == 0)
                {
                    Game = game;
                    _history.Clear();
                    Local = new();
                    Internet = new();
                    PeakTime = null;
                    Event = "";
                    switched = false;
                }
                var time = DateTime.Now;
                if (_routeChanged && findRoute != null)
                {
                    _routeChanged = false;
                    var next = await findRoute();
                    stop.Token.ThrowIfCancellationRequested();
                    if (next != route)
                    {
                        Event = next == null ? $"connexion perdue à {time:HH:mm:ss}"
                            : route == null ? $"connexion revenue à {time:HH:mm:ss} ({next.Label})"
                            : route.Label != next.Label ? $"passage {route.Label} → {next.Label} à {time:HH:mm:ss}"
                            : $"réseau changé à {time:HH:mm:ss}";
                        route = next;
                        switched = true;
                    }
                }
                var pair = await Task.WhenAll(route == null ? Task.FromResult<long?>(null) : probe(route.Gateway), probe(remote));
                bool open = pair[1] == null && reach != null && await reach(remote);
                stop.Token.ThrowIfCancellationRequested();
                if (currentGame() != game) continue;
                Record(time, pair[0], pair[1], open, switched);
                switched = false;
                Changed?.Invoke();
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { Status = "Mesure terminée"; }
        catch (Exception ex) { Status = "Mesure interrompue"; Log.Error("Suivi réseau", ex); }
        finally
        {
            if (findRoute != null) NetworkChange.NetworkAddressChanged -= moved;
            _stop = null;
            Changed?.Invoke();
        }
    }
}
