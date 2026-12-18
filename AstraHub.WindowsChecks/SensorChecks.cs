using System;
using System.IO;
using AstraHub;
using AstraHub.Services;

internal static class SensorChecks
{
    internal static void Live()
    {
        using var stats = new GameStats();
        HardwareLoad load = default;
        double cpu = 0, gpu = 0;
        stats.ReadSensors();
        for (int i = 0; i < 40; i++)
        {
            System.Threading.Thread.Sleep(1000);
            if (!stats.ReadSensors()) continue;
            var sample = stats.SensorLoad;
            var next = load.Observe(sample.Cpu, sample.Gpu, false);
            if (next == load || sample.Gpu is not double usage) continue;
            load = next;
            cpu += sample.Cpu;
            gpu += usage;
        }
        if (load.Samples < 30) throw new InvalidOperationException($"Relevés valides insuffisants ({load.Samples}/40).");
        Console.WriteLine($"CPU {cpu/load.Samples:F1} % · GPU {gpu/load.Samples:F1} % · {load.Summary()}");
    }

    internal static void Verify()
    {
        HardwareLoad load = default;
        if (load.Observe(90, null, true).Observe(double.NaN, 100, true).Observe(1, 101, false) != load)
            throw new InvalidOperationException("Capteur indisponible comptabilisé.");
        for (int i = 0; i < 29; i++) load = load.Observe(90, 84, i == 0);
        if (load.Summary() != null || load.CpuPressure) throw new InvalidOperationException("Diagnostic prématuré.");
        var merged = PerfReport.Merge(new() { Minutes = 1, Load = load }, new() { Minutes = 1, Load = default(HardwareLoad).Observe(20, 97, true) });
        var report = System.Text.Json.JsonSerializer.Deserialize<PerfReport>(System.Text.Json.JsonSerializer.Serialize(merged))!;
        if (report.Load != new HardwareLoad(30, 1, 29, 2, 1) || !report.Load.CpuPressure || report.Load.Summary() == null)
            throw new InvalidOperationException("Fusion ou relecture du diagnostic incorrecte.");
        var game = new LaboGame { Target = 100 };
        Knob KnobFor(KnobKind kind) => new("", "", "test", "", new[] { "low", "high" }, 1, 1, kind);
        var reference = new Labo.Reference(new() { Fps = 60, GpuAvg = 60 }, 1, 5, 0, true, null);
        if (Labo.Propose(game, new[] { KnobFor(KnobKind.Cpu) }, reference).Proposal != null)
            throw new InvalidOperationException("Une charge GPU faible seule ne suffit pas.");
        reference.Perf.Load = report.Load;
        if (Labo.Propose(game, new[] { KnobFor(KnobKind.Cpu) }, reference).Proposal == null)
            throw new InvalidOperationException("Essai CPU manquant.");
        reference.Perf.StutterCauses = new() { ["vram"] = 1 };
        if (Labo.Propose(game, new[] { KnobFor(KnobKind.Vram) }, reference).Proposal == null)
            throw new InvalidOperationException("Essai VRAM manquant.");
        string original = new string("exécutable.exe".AsSpan());
        if (!ReferenceEquals(StutterProbe.ProcessName("exécutable.exe", original), original) ||
            StutterProbe.ProcessName("autre.exe", original) != "autre.exe" ||
            StutterProbe.ProcessName("premier.exe", null) != "premier.exe")
            throw new InvalidOperationException("Identité du processus réutilisée à tort.");

        var full = new PowerMonitor.Snapshot(60, 200, true, true, 30, null);
        var partial = full with { Gpu = null };
        if (!PowerMonitor.UsableForJournal(full, 1000) || PowerMonitor.UsableForJournal(full, 1001) ||
            PowerMonitor.UsableForJournal(partial, 1) || !PowerMonitor.UsableForJournal(partial with { Battery = 50 }, 1))
            throw new InvalidOperationException("Relevé de puissance incomplet ou périmé.");

        bool journal = App.Settings.Journal;
        var file = PlayTracker.FileOverride;
        var temp = Directory.CreateTempSubdirectory("astra-journal-");
        try
        {
            PlayTracker.FileOverride = Path.Combine(temp.FullName, "journal.json");
            App.Settings.Journal = false;
            using var tracker = new PlayTracker();
            tracker.Start();
            if (tracker.Polling || !PlayTracker.NeedsPolling(false, 1))
                throw new InvalidOperationException("Pause du journal ou suivi de la partie en cours incorrect.");
            for (int i = 0; i < 50; i++)
            {
                App.Settings.Journal = !App.Settings.Journal;
                tracker.JournalChanged();
                if (tracker.Polling != App.Settings.Journal)
                    throw new InvalidOperationException("Minuterie du journal désynchronisée.");
            }
            App.Settings.Journal = true;
            tracker.JournalChanged();
            int reports = 0;
            tracker.PerfAtEnd = session => { reports++; session.Minutes = 2; return null; };
            tracker.OnLaunched(new AstraHub.Models.Game { Id = "check", Name = "Session de test" });
            App.Settings.Journal = false;
            tracker.JournalChanged();
            if (!tracker.Polling || tracker.Running().Count != 1)
                throw new InvalidOperationException("Partie abandonnée à la pause.");
            tracker.Dispose();
            tracker.Dispose();
            App.Settings.Journal = true;
            tracker.Start();
            tracker.JournalChanged();
            using var restored = new PlayTracker();
            restored.Load();
            if (reports != 1 || tracker.Polling || tracker.Running().Count != 0 ||
                restored.Sessions is not [{ Key: "pc:check", Minutes: 2 }])
                throw new InvalidOperationException($"Arrêt du journal non définitif, {reports} rapports, {restored.Sessions.Count} sessions.");
        }
        finally
        {
            PlayTracker.FileOverride = file;
            App.Settings.Journal = journal;
            temp.Delete(true);
        }
        Console.WriteLine("Sonde de processus, énergie et 50 changements du journal vérifiés.");
    }
}
