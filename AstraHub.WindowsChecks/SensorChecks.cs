using System;
using System.IO;
using AstraHub;
using AstraHub.Services;

internal static class SensorChecks
{
    internal static void Verify()
    {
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
