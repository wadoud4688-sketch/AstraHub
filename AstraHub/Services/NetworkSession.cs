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
    internal readonly record struct Sample(DateTime Time, long? Box, long? Remote);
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

    internal void Record(DateTime time, long? box, long? remote)
    {
        if (_history.Count >= 901) _history.RemoveAt(0);
        _history.Add(new(time, box, remote));
        if (remote is long ms && (Internet.Peak == null || ms > Internet.Peak)) PeakTime = time;
        Local.Add(box);
        Internet.Add(remote);
    }
    internal void Stop() => _stop?.Cancel();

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

    internal async Task Run(IPAddress gateway, Func<string> currentGame, Func<IPAddress,Task<long?>> probe)
    {
        if (Running) return;
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        _stop = stop;
        _history.Clear();
        Local = new();
        Internet = new();
        Game = "";
        PeakTime = null;
        Status = "Mesure en cours";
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
                }
                var time = DateTime.Now;
                var pair = await Task.WhenAll(probe(gateway), probe(remote));
                stop.Token.ThrowIfCancellationRequested();
                if (currentGame() != game) continue;
                Record(time, pair[0], pair[1]);
                Changed?.Invoke();
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { Status = "Mesure terminée"; }
        catch (Exception ex) { Status = "Mesure interrompue"; Log.Error("Suivi réseau", ex); }
        finally { _stop = null; Changed?.Invoke(); }
    }
}
