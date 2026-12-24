using System;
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
        DateTime start = child.StartTime;
        try
        {
            child.PriorityClass = ProcessPriorityClass.Normal;   // un contrôle lancé en priorité basse la transmet à son enfant
            var saved = GameBooster.Quiet(child);
            child.Refresh();
            if (child.PriorityClass != ProcessPriorityClass.BelowNormal || saved.Eco != CpuTopology.Hybrid || !GameBooster.HasPolicy(child, saved.Eco ? 1u : 0, saved.Eco ? 1u : 0))
                throw new InvalidOperationException("Application de fond mal mise en retrait");
            GameBooster.Release(child, saved with { Start = start.AddMinutes(-1) });
            child.Refresh();
            if (child.PriorityClass != ProcessPriorityClass.BelowNormal) throw new InvalidOperationException("Un autre programme portant le même numéro a été modifié");
            GameBooster.Release(child, saved);
            child.Refresh();
            if (child.PriorityClass != ProcessPriorityClass.Normal || !GameBooster.HasPolicy(child, 0, 0)) throw new InvalidOperationException("Application de fond mal rendue");
            // Priorité choisie pendant la partie par l'utilisateur ou l'application : jamais écrasée.
            saved = GameBooster.Quiet(child);
            child.PriorityClass = ProcessPriorityClass.AboveNormal;
            GameBooster.Release(child, saved);
            child.Refresh();
            if (child.PriorityClass != ProcessPriorityClass.AboveNormal) throw new InvalidOperationException("Priorité choisie pendant la partie écrasée");
        }
        finally { child.StandardInput.Close(); }
        if (!child.WaitForExit(5000)) throw new InvalidOperationException("Le processus témoin ne se termine pas");
        Console.WriteLine("Super Boost : retrait réel, retour à l'origine, identité et priorité choisie vérifiés.");
    }
}
