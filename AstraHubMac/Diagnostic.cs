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
        Line("Écrans", () => MacPicture.Profiles.Length + " profils d'image ; " + Shell.Exec("/usr/sbin/system_profiler", "SPDisplaysDataType").Output.Split('\n').Count(l => l.Contains("Resolution")) + " écran(s)");
        Line("Dolby Vision (table)", () =>
        {
            var neutral = MacPicture.Table(new PictureValues());
            if (Enumerable.Range(0, 256).Any(i => Math.Abs(neutral[0][i] - i / 255f) > 0.002 || Math.Abs(neutral[2][i] - i / 255f) > 0.002)) throw new Exception("le profil Défaut n'est pas neutre");
            foreach (var p in MacPicture.Profiles) { var t = MacPicture.Table(p.Values); for (int i = 1; i < 256; i++) if (t[0][i] < t[0][i - 1] - 1e-6) throw new Exception($"courbe {p.Name} non croissante"); }
            var w = MacPicture.White(5200);
            return $"{MacPicture.Profiles.Length} profils, courbes valides · blanc 5200 K = R {w.R:0.00} G {w.G:0.00} B {w.B:0.00}";
        });
        Line("Dolby Atmos (audio)", () =>
        {
            var outs = MacAudio.Outputs();
            if (outs.Count == 0) return "aucune sortie audio sur cette machine";
            uint d = MacAudio.DefaultOutput();
            return string.Join(" · ", outs.Select(o => $"{(o.Id == d ? "▶ " : "")}{o.Name}{(o.Transport.Length > 0 ? " (" + o.Transport + ")" : "")} {o.Rate / 1000:0.#} kHz [{string.Join("/", o.Rates.Select(r => (r / 1000).ToString("0.#")))}]"))
                + $" · volume {(MacAudio.Volume(d) is float v ? $"{v * 100:0} %" : "non réglable")} · balance {(MacAudio.Balance(d) is float b ? $"{b:0.00}" : "non réglable")}";
        });
        Line("Mods (essai isolé)", () =>
        {
            // Essai complet dans un dossier jetable : activer garde l'original, désactiver le remet à l'identique.
            string tmp = Path.Combine(Path.GetTempPath(), "astrahub-diag-" + Guid.NewGuid().ToString("N")[..8]), oldRoot = AppPaths.Root;
            try
            {
                AppPaths.Root = Path.Combine(tmp, "data");
                string game = Path.Combine(tmp, "Jeu.app", "Contents", "Resources"), mod = Path.Combine(tmp, "mod");
                Directory.CreateDirectory(game); Directory.CreateDirectory(Path.Combine(mod, "textures"));
                File.WriteAllText(Path.Combine(game, "config.ini"), "origine");
                File.WriteAllText(Path.Combine(mod, "config.ini"), "modifie");
                File.WriteAllText(Path.Combine(mod, "textures", "neuf.dds"), "x");
                var mods = new MacMods(new Game { Id = "diag", Name = "Essai", InstallDir = Path.Combine(tmp, "Jeu.app") });
                var m = mods.AddFolder(mod, "Essai", "Contents/Resources");
                mods.Enable(m);
                if (File.ReadAllText(Path.Combine(game, "config.ini")) != "modifie" || !File.Exists(Path.Combine(game, "textures", "neuf.dds"))) throw new Exception("activation incomplète");
                mods.Disable(m);
                if (File.ReadAllText(Path.Combine(game, "config.ini")) != "origine" || File.Exists(Path.Combine(game, "textures", "neuf.dds"))) throw new Exception("désactivation incomplète");
                try { mods.AddFolder(mod, "x", "../dehors"); throw new Exception("chemin hors du jeu accepté"); } catch (InvalidOperationException) { }
                return "activation, sauvegarde et remise de l'original vérifiées";
            }
            finally { AppPaths.Root = oldRoot; try { Directory.Delete(tmp, true); } catch { } }
        });
        Line("Mise à jour", () => MacUpdate.CheckAsync().GetAwaiter().GetResult() is { } i ? $"version {i.Label} disponible" : "à jour ou aucune image Mac publiée");
        Console.WriteLine(problems == 0 ? "DIAGNOSTIC OK" : $"DIAGNOSTIC : {problems} échec(s)");
        return problems == 0 ? 0 : 1;
    }
}
