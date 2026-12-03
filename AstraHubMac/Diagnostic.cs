using AstraHubMac.Services;

namespace AstraHubMac;

/// <summary>
/// « AstraHub --diagnostic » : lit tout ce que l'app lit, sans fenêtre et sans rien changer, et l'écrit. Sert de test de
/// démarrage sur un vrai Mac (machine de construction GitHub) : code de sortie 0 si tout a pu être lu.
/// </summary>
public static class Diagnostic
{
    public static int Run()
    {
        int problems = 0;
        void Line(string name, Func<string> read)
        {
            try { Console.WriteLine($"{name,-22} {read()}"); }
            catch (Exception e) { problems++; Console.WriteLine($"{name,-22} ÉCHEC {e.GetType().Name} : {e.Message}"); }
        }
        Console.WriteLine($"AstraHub pour Mac {Platform.Version} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {MacUpdate.Arch}");
        var sys = new MacSystem();
        Line("Processeur", () => $"{MacSystem.SysctlString("machdep.cpu.brand_string")} · {Environment.ProcessorCount} cœurs · modèle {MacSystem.SysctlString("hw.model")}");
        Line("Mesures (1 s)", () => { sys.Read(); Thread.Sleep(1000); var s = sys.Read(); return $"CPU {s.Cpu:0.0} % · RAM {Fmt.Bytes(s.RamUsed)} / {Fmt.Bytes(s.RamTotal)} ({s.RamPercent:0} %) · GPU {(s.Gpu is double g ? $"{g:0} %" : "illisible")} · disque {s.DiskPercent:0} %"; });
        Line("Économie / puissance", () => Shell.Exec("/usr/bin/pmset", "-g").Output.Split('\n').Where(l => l.Contains("lowpowermode") || l.Contains("powermode")).Select(l => l.Trim()).DefaultIfEmpty("aucune ligne").Aggregate((a, b) => a + " · " + b));
        Line("Latence TCP", () => "delayed_ack = " + Shell.Exec("/usr/sbin/sysctl", "-n", "net.inet.tcp.delayed_ack").Output.Trim());
        Line("Steam", () => { string p = SteamScanner.FindSteamPath(null); return p.Length == 0 ? "non installé" : $"{p} · {SteamScanner.Scan(p).Count} jeu(x)"; });
        Line("Bibliothèque", () => { var g = MacLibrary.Scan(new AppSettings()); return $"{g.Count} jeu(x) : " + string.Join(", ", g.Take(6).Select(x => x.Name)); });
        Line("Réseau", () => MacNetwork.Active() is { } l ? $"{l.Service} ({l.Device}) · {l.Address} → {l.Gateway} · DNS {string.Join(", ", l.Dns)}{(l.DnsAutomatic ? " (auto)" : "")}" : "aucune connexion");
        Line("DNS (comparatif)", () => string.Join(" · ", MacNetwork.BenchmarkAsync(MacNetwork.Active()?.Dns ?? Array.Empty<string>()).GetAwaiter().GetResult().Take(4).Select(s => $"{s.Provider.Name} {(s.Median + s.Fresh) / 2:0} ms")));
        Line("Nettoyage", () => string.Join(" · ", MacCleaner.Categories.Select(MacCleaner.Measure).Select(m => $"{m.Category.Name} {(m.Denied ? "accès refusé" : Fmt.Bytes(m.Bytes))}")));
        Line("Écrans", () => MacModes.Profiles.Length + " profils d'image ; " + Shell.Exec("/usr/sbin/system_profiler", "SPDisplaysDataType").Output.Split('\n').Count(l => l.Contains("Resolution")) + " écran(s)");
        Line("Mise à jour", () => MacUpdate.CheckAsync().GetAwaiter().GetResult() is { } i ? $"version {i.Label} disponible" : "à jour ou aucune image Mac publiée");
        Console.WriteLine(problems == 0 ? "DIAGNOSTIC OK" : $"DIAGNOSTIC : {problems} échec(s)");
        return problems == 0 ? 0 : 1;
    }
}
