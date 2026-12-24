using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using AstraHub;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using AstraHub.Views;

internal static class ExperienceChecks
{
    internal static void Audio()
    {
        App.Settings.Couch.Sounds = false;
        UiSounds.Navigate(false);
        if (App.Settings.NavigationSounds || UiSounds.Accepted != 0) throw new InvalidOperationException("Son actif par défaut");
        App.Settings.NavigationSounds = true;
        for (int i = 1; i <= 2; i++)
        {
            UiSounds.Navigate(i == 2);
            UiSounds.Navigate(i == 2);
            if (!SpinWait.SpinUntil(() => UiSounds.Accepted == i, 3000))
                throw new InvalidOperationException("Sortie audio indisponible");
            Thread.Sleep(400);
        }
        if (UiSounds.Accepted != 2) throw new InvalidOperationException("Sons empilés");
        Console.WriteLine("Deux sons acceptés, répétitions filtrées.");
    }

    internal static void Verify()
    {
        const long gib = 1L << 30;
        if (GameBooster.ShouldPurge(634171392, 11181289472) ||
            GameBooster.ShouldPurge(gib / 2, gib + gib / 2) ||
            GameBooster.ShouldPurge(0, gib - 1) || GameBooster.ShouldPurge(-1, gib) ||
            !GameBooster.ShouldPurge(gib - 1, gib))
            throw new InvalidOperationException("Seuil de purge incorrect");
        foreach (var name in new[] { "gameinputrawinputproxy", "GameInputRedistService", "RtkAudUService64",
                                     "gameoverlayui64", "PresentMon-x64", "AstraHub", "dwm", "lghub", "icue", "reWASDEngine", "autohotkey64" })
            if (!GameBooster.ProtectedProcess(name))
                throw new InvalidOperationException($"Processus non protégé · {name}");
        if (GameBooster.ProtectedProcess("example-browser")) throw new InvalidOperationException("Exclusion trop large");
        if (BoostView.Overlap(false, true, true) != "" || BoostView.Overlap(true, false, false) != "" ||
            !BoostView.Overlap(true, true, false).Contains("alimentation") ||
            !BoostView.Overlap(true, false, true).Contains("applications") ||
            !BoostView.Overlap(true, true, true).Contains("et la mise"))
            throw new InvalidOperationException("Chevauchement Latency incorrect");
        var skipped = new HashSet<int> { 21, 22 };
        int[] background = [23];
        if (GameBooster.NeedsScan([0, 4, 20, 21, 23], skipped, 20, background) ||
            !GameBooster.NeedsScan([20, 21, 22], skipped, 20, background) ||
            !GameBooster.NeedsScan([], skipped, 20, background))
            throw new InvalidOperationException("Détection des nouveaux processus incorrecte");

        var off = new PerfReport { Fps = 100, Low1 = 60, GpuAvg = 99, Minutes = 4, MeasuredPid = 13, Load = new(200, 190, 0, 0, 0) };
        var on = new PerfReport { Fps = 100, Low1 = 66, Minutes = 4, MeasuredPid = 13, Boost = true };
        if (!PerfEffect.Comparable(off, on) || !PerfEffect.Verdict("boost", off, on, null, null).Contains("1 % low") ||
            !BoostView.Advice(new PlaySession { Perf = off }).Contains("GPU à 97"))
            throw new InvalidOperationException("Conseil GPU ou comparaison absente");
        on.MeasuredPid++;
        if (PerfEffect.Comparable(off, on)) throw new InvalidOperationException("Deux jeux comparés");
        on.MeasuredPid--;
        on.Minutes = 0.4;
        if (PerfEffect.Comparable(off, on)) throw new InvalidOperationException("Mesure trop courte acceptée");
        on.Minutes = 4;
        on.Latency = true;
        if (PerfEffect.Comparable(off, on)) throw new InvalidOperationException("Mode Latency différent accepté");
        on.Latency = false;
        on.Boost = false;
        if (PerfEffect.Comparable(off, on)) throw new InvalidOperationException("Activation manquée ignorée");

        // Lecture seule, aucune écriture de priorité, même sur les processus de test.
        var known = ProcessUtil.Pids();
        var timer = new Stopwatch();
        foreach (bool full in new[] { true, false })
        {
            timer.Restart();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++)
            {
                if (full || GameBooster.NeedsScan(ProcessUtil.Pids(), known, 0, Array.Empty<int>()))
                    foreach (var p in Process.GetProcesses()) { known.Add(p.Id); p.Dispose(); }
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Console.WriteLine($"10 contrôles {(full ? "complets" : "par identifiants")} · {bytes:N0} octets · {timer.Elapsed.TotalMilliseconds:F1} ms");
        }
    }
}
