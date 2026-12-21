using System;
using System.Net;
using System.Threading.Tasks;
using AstraHub.Services;

internal static class NetworkSessionChecks
{
    internal static async Task Verify()
    {
        var series = new NetworkSession.Series();
        var fast = new NetworkSession.Series();
        fast.Add(null);
        if (fast.MeanLabel != "sans réponse" || NetworkSession.Duration(null) != "sans réponse") throw new Exception("Sonde absente");
        fast.Add(0);
        if (fast.MeanLabel != "< 1 ms" || NetworkSession.Duration(fast.Peak) != "< 1 ms" || NetworkSession.Duration(1) != "1 ms")
            throw new Exception("Résolution de la sonde");
        foreach (var value in new long?[] { null, 0, 10, null, 60, 80 }) series.Add(value);
        if (series.Mean != 37.5 || series.Jitter != 15 || series.Missing != 2 || series.Peak != 80)
            throw new Exception("Gigue calculée à travers une coupure");
        var session = new NetworkSession();
        var zoom = new NetworkSession();
        var start = DateTime.Today;
        for (int i = 0; i < 40; i++) zoom.Record(start.AddSeconds(2*i), 0, i < 20 ? null : i);
        if (zoom.LastMinute().Count != 31 || zoom.LastMinute()[0].Time != start.AddSeconds(18) ||
            NetworkSession.P95(System.Linq.Enumerable.Select(zoom.LastMinute(), p => p.Remote)) != 38 ||
            NetworkSession.P95([0, null, 1]) != null)
            throw new Exception("Zoom ou P95 incorrect");
        string game = "";
        int round = 0;
        session.Changed += () =>
        {
            if (!session.Running || session.Local.Sent == 0) return;
            game = round++ == 0 ? "Test" : "";
        };
        await session.Run(IPAddress.Loopback, () => game, ip => Task.FromResult<long?>(
            ip.Equals(IPAddress.Loopback) ? 2 : game == "" ? 200 : 32)).WaitAsync(TimeSpan.FromSeconds(10));
        if (session.History.Count != 1 || session.History[0].Remote != 32 ||
            session.Running || session.Internet.Sent != 1 || session.Internet.Peak != 32 ||
            session.Local.Peak != 2 || session.Game != "Test" || session.PeakTime == null)
            throw new Exception("Mesures hors partie ou arrêt manquant");
        var stopped = new NetworkSession();
        var run = stopped.Run(IPAddress.Loopback, () => "", _ => Task.FromResult<long?>(null));
        stopped.Stop();
        await run.WaitAsync(TimeSpan.FromSeconds(2));
        if (stopped.History[0].Remote != null || stopped.Running || stopped.Internet.Mean != null || stopped.Internet.Missing != 1)
            throw new Exception("Arrêt manuel ou sonde absente incorrecte");
        for (int i = 0; i < 902; i++) stopped.Record(DateTime.Now, i, null);
        if (stopped.History.Count != 901 || stopped.History[0].Box != 1) throw new Exception("Historique non borné");
        Console.WriteLine("Réseau : gigue, interruptions, démarrage du jeu et deux modes d’arrêt validés.");
    }
}
