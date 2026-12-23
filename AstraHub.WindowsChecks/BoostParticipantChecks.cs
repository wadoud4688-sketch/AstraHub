using System;
using System.Collections.Generic;
using System.Diagnostics;
using AstraHub.Core;
using AstraHub.Services;

internal static class BoostParticipantChecks
{
    internal static void Verify()
    {
        using var current = Process.GetCurrentProcess();
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true
        };
        if (string.Equals(current.ProcessName, "dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(BoostParticipantChecks).Assembly.Location);
        info.ArgumentList.Add("--participant-child");
        using var child = Process.Start(info) ?? throw new InvalidOperationException("Processus de contrôle absent");
        int pid = child.Id;
        DateTime start = child.StartTime;
        try
        {
            if (GameBooster.ProbeProcess(pid, start, BoostAction.None) != true ||
                GameBooster.ProbeProcess(pid, start.AddMinutes(-1), BoostAction.None) != null)
                throw new InvalidOperationException("Identité du processus mal vérifiée");
            // Part de la carte graphique : baissée puis rendue, une classe choisie par le programme n'est pas touchée.
            if (GpuShare.Read(child) == 2 && (!GpuShare.Lower(child) || GpuShare.Read(child) != 1 || GpuShare.Lower(child) || !GpuShare.Reset(child) || GpuShare.Read(child) != 2))
                throw new InvalidOperationException("Part de la carte graphique mal rendue");
        }
        finally { child.StandardInput.Close(); }
        if (!child.WaitForExit(5000)) throw new InvalidOperationException("Le processus témoin ne se termine pas");
        if (GameBooster.ProbeProcess(pid, start, BoostAction.Focus) != null)
            throw new InvalidOperationException("Jeu fermé considéré comme actif");

        var group = new Dictionary<int, GameBooster.Saved>
        {
            [pid] = new(start, ProcessPriorityClass.Normal, true),
            [current.Id] = new(current.StartTime, ProcessPriorityClass.Normal, true)
        };
        // Seul le maintien de la politique du témoin vivant est simulé.
        if (!GameBooster.CheckBackground(group, (id, time, action) =>
            id == current.Id ? true : GameBooster.ProbeProcess(id, time, action)) ||
            group.Count != 1 || !group.ContainsKey(current.Id))
            throw new InvalidOperationException("Fermeture d’un participant mal gérée");
        if (GameBooster.CheckBackground(group, (_,_,_) => false) || group.Count != 1)
            throw new InvalidOperationException("Restauration perdue après une vérification impossible");
        if (GameBooster.CheckBackground(group, (_,_,_) => null) || group.Count != 0)
            throw new InvalidOperationException("Essai accepté sans participant");
        Console.WriteLine("Super Boost : fermeture réelle, identité, refus et dernier participant vérifiés.");
    }
}
