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
        await Switching();
        Diagnoses();
        Console.WriteLine("Réseau : changement de carte, perte puis retour, sondes bloquées et coupures distingués.");
        Console.WriteLine("Réseau : gigue, interruptions, démarrage du jeu et deux modes d’arrêt validés.");
    }

    // Câble → plus rien → Wi-Fi, avec une autre box.
    private static async Task Switching()
    {
        var cable = new NetworkSession.Route("a", "câble", IPAddress.Parse("192.168.1.1"));
        var wifi = new NetworkSession.Route("b", "Wi-Fi", IPAddress.Parse("10.0.0.1"));
        var routes = new System.Collections.Generic.Queue<NetworkSession.Route?>([null, wifi]);
        var boxes = new System.Collections.Generic.List<string>();
        var events = new System.Collections.Generic.List<string>();
        var session = new NetworkSession();
        bool online = true;
        int done = 0;
        session.Changed += () =>
        {
            if (!session.Running || session.History.Count == done) return;
            done = session.History.Count;
            events.Add(session.Event);
            online = done != 1;
            if (done < 3) session.NoticeRouteChange(); else session.Stop();
        };
        await session.Run(cable, () => "", ip =>
        {
            bool box = !ip.Equals(IPAddress.Parse("1.1.1.1"));
            if (box) boxes.Add(ip.ToString());
            return Task.FromResult<long?>(online ? box ? boxes.Count * 40 : 20 : null);
        }, _ => Task.FromResult(false), () => Task.FromResult(routes.Dequeue())).WaitAsync(TimeSpan.FromSeconds(15));
        if (string.Join(",", boxes) != "192.168.1.1,10.0.0.1") throw new Exception("Ancienne box encore sondée : " + string.Join(",", boxes));
        if (session.History.Count != 3 || session.History[0].Switched || !session.History[1].Switched || !session.History[2].Switched ||
            session.History[1].Online || session.History[1].Box != null || !session.History[2].Online)
            throw new Exception("Changement de carte mal enregistré");
        if (session.Local.Jitter != null || events[0] != "" || !events[1].StartsWith("connexion perdue") || !events[2].StartsWith("connexion revenue") || !events[2].Contains("Wi-Fi"))
            throw new Exception("Gigue ou message de bascule incorrect");
    }

    private static void Diagnoses()
    {
        static string Of(params (long? Box, long? Remote, bool Open)[] points)
        {
            var session = new NetworkSession();
            foreach (var p in points) session.Record(DateTime.Now, p.Box, p.Remote, p.Open);
            return session.Diagnosis();
        }
        (long?, long?, bool) ok = (2, 20, false), ignored = (2, null, true), beyond = (2, null, false), local = (null, null, false), mute = (null, 20, false);
        void Expect(string text, string part) { if (!text.Contains(part)) throw new Exception($"Diagnostic « {text} » au lieu de « {part} »"); }
        Expect(Of(ok, ok, ok, ok, ok), "Aucune coupure.");
        Expect(Of(ok, ok, ignored, ok, ok), "1 sonde Internet perdue sans couper");
        Expect(Of(ignored, ignored, ignored, ignored, ignored), "temps de réponse indisponible");
        Expect(Of(mute, mute, mute, mute, mute), "ta box ignore les sondes");
        Expect(Of(ok, ok, beyond, beyond, ok), "2 mesures sans connexion, après la box");
        Expect(Of(ok, ok, local, ok, ok), "entre ce PC et la box");
        Expect(Of(ok, local, beyond, ok, ok), "1 avant la box, 1 après");
        Expect(Of(mute, mute, local, mute, mute), "impossible de situer");
        if (Of(ok) != "") throw new Exception("Diagnostic trop tôt");
    }
}
