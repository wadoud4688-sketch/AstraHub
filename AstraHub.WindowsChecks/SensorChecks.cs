using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using AstraHub;
using AstraHub.Services;

internal static class SensorChecks
{
    // Relecture seule, sans charger les vrais réglages, appliquer un essai ou afficher un nom de jeu.
    internal static void Replay(string path)
    {
        using var input = File.OpenRead(path);
        var journal = JsonSerializer.Deserialize<JournalData>(input, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        }) ?? throw new InvalidDataException("Journal vide.");
        int cards = 0, references = 0, paired = 0, gpuOptions = 0;
        var knobs = new[] { Option(KnobKind.Gpu, 1), Option(KnobKind.Cpu, 1) };
        foreach (var group in journal.Sessions.Where(s => s.Perf != null).GroupBy(s => s.Key))
        {
            var rows = group.ToList();
            var state = new LaboGame { Target = 120 };
            var reference = Labo.Baseline(rows, null).Ref;
            if (reference != null)
            {
                references++;
                if (reference.Perf.Load.Covers(reference.Minutes)) paired++;
                if (Labo.Propose(state, knobs, reference).Proposal?.Knob.Kind == KnobKind.Gpu) gpuOptions++;
            }
            var card = AstraHub.Views.LaboPanel.Card(new(new() { Id = "replay" }, state, rows, knobs, null, 280));
            card.Measure(new System.Windows.Size(640, double.PositiveInfinity));
            if (!(card.DesiredSize.Height > 0)) throw new InvalidOperationException("Carte vide.");
            cards++;
        }
        Console.WriteLine($"Cartes {cards}, références {references}, diagnostics couverts {paired}.");
        Console.WriteLine($"Cible fictive 120 FPS, propositions GPU {gpuOptions}.");
        if (cards == 0) throw new InvalidDataException("Aucune partie avec mesures.");
    }

    private static Knob Option(KnobKind kind, int weight) =>
        new("test", "video", kind.ToString(), kind.ToString(), new[] { "low", "high" }, 1, weight, kind);

    private static void VerifyLabo()
    {
        var empty = new SystemSecond(null, 50, 20, null, 0, 0, null, 0, null, 0);
        var limited = empty with { PerfLimitPercent = 75, CpuLimited = true };
        var hot = empty with { GpuHotspot = 105, GpuUsage = 99, PerfLimitPercent = 100 };
        HardwareSignals heat = default, limit = default;
        if (heat.Observe(empty with { CpuTemp = double.NaN, GpuTemp = 0, GpuHotspot = 999 }) != default ||
            StutterProbe.Cause(hot) != "temperature|gpu" || StutterProbe.Cause(limited) != "cpulimit")
            throw new InvalidOperationException("Capteur absent ou cause matérielle incorrecte.");
        HardwareSignals cool = default;
        for (int i = 0; i < 30; i++)
        {
            heat = heat.Observe(hot, 2300);
            cool = cool.Observe(hot with { GpuHotspot = 104 }, 2450);
            limit = limit.Observe(limited);
        }
        var pairedClocks = (heat + cool).Observe(hot with { GpuUsage = 55 }, 800).Observe(hot);
        if (heat.ClockSummary() != null || pairedClocks.ClockSummary() == null ||
            pairedClocks.Warm.Average != 2300 || pairedClocks.Cooler.Average != 2450 || pairedClocks.PeakHotspot != 105)
            throw new InvalidOperationException("Comparaison de fréquence GPU incorrecte.");
        if (heat.HeatSustained(6) || !heat.HeatSustained(5) || limit.HeatSustained(5) ||
            !limit.Limit.Sustained(5) || new SensorCount(29, 29).Sustained(1))
            throw new InvalidOperationException("Seuil des alertes incorrect.");
        var a = new PerfReport { Minutes = 5, Throttled = true, Signals = heat };
        var b = new PerfReport { Minutes = 5, Throttled = true, Signals = limit };
        if (Labo.Differences(a,b).Count != 2 || Labo.Differences(a,a).Count != 0 ||
            JsonSerializer.Deserialize<PerfReport>(JsonSerializer.Serialize(PerfReport.Merge(a,b)))!.Signals.Limit != new SensorCount(60,30))
            throw new InvalidOperationException("Comparaison ou relecture des capteurs incorrecte.");
        static T? Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T hit) return hit;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                if (Find<T>(child) is T found) return found;
            return null;
        }
        var paired = new HardwareLoad(480, 400, 0, 12, 8);
        string comparison = paired.HitchComparison(8) ?? throw new InvalidOperationException("Comparaison absente.");
        if (!comparison.Contains("8/400 (2 %)") || !comparison.Contains("4/80 (5 %)") ||
            paired.HitchComparison(20) != null || paired.Covers(double.NaN) || paired.Covers(1) ||
            paired.Covers(double.PositiveInfinity) ||
            new HardwareLoad(480, 480, 0, 12, 12).HitchComparison(8)?.Contains("Comparaison impossible") != true)
            throw new InvalidOperationException("Comparaison des saccades selon la charge incorrecte.");
        if (AstraHub.Views.LaboPanel.Findings(new() { Load = paired, Minutes = 8, Stutters = 20 }, 5, 4) == null)
            throw new InvalidOperationException("Comparaison absente de l’enquêteur.");
        var state = new LaboGame { Target = 120 };
        var knobs = new[] { Option(KnobKind.Cpu, 10), Option(KnobKind.Vram, 9), Option(KnobKind.Gpu, 1) };
        var perf = new PerfReport { Fps = 90, Low1 = 60, Minutes = 8, Os = "Windows", Signals = pairedClocks };
        var rows = new[] { new PlaySession { Perf = perf, Start = DateTime.Now, Minutes = 8 } };
        var reference = Labo.Baseline(rows, null).Ref ?? throw new InvalidOperationException("Référence absente.");
        void Expect(HardwareLoad sample, KnobKind? expected)
        {
            reference.Perf.Load = sample;
            var result = Labo.Propose(state, knobs, reference);
            if (result.Proposal?.Knob.Kind != expected || (expected == null && string.IsNullOrEmpty(result.Why)))
                throw new InvalidOperationException($"Suggestion incorrecte pour {sample}.");
        }
        Expect(default, null);
        if (Labo.Propose(state, knobs, reference, explore: true).Proposal is not { Raise: false } ||
            Labo.Propose(state, knobs, reference with { Noise = 100 }, explore: true).Proposal != null)
            throw new InvalidOperationException("Garde-fous de l’essai exploratoire.");
        var legacy = AstraHub.Views.LaboPanel.Card(new(new() { Id = "test", IsRunning = true }, state, rows, knobs, null, 280));
        legacy.Measure(new System.Windows.Size(640, double.PositiveInfinity));
        if (Find<Expander>(legacy) is not { IsExpanded: false } expander)
            throw new InvalidOperationException("Essai exploratoire absent ou ouvert par défaut.");
        expander.IsExpanded = true;
        legacy.Measure(new System.Windows.Size(640, double.PositiveInfinity));
        if (Find<Button>(expander) is not { IsEnabled: false } || state.Trial != null)
            throw new InvalidOperationException("Essai accessible en pleine partie.");
        Expect(new(239, 239, 0, 0, 0), null);
        Expect(new(240, 191, 0, 0, 0), null);
        Expect(new(240, 192, 0, 5, 4), KnobKind.Gpu);
        if (Labo.Propose(state, new[] { knobs[0] }, reference).Proposal != null)
            throw new InvalidOperationException("Essai CPU proposé en cas de saturation GPU.");
        perf.Load = reference.Perf.Load;
        var card = AstraHub.Views.LaboPanel.Card(new(new() { Id = "test" }, state, rows, knobs, null, 280));
        card.Measure(new System.Windows.Size(380, double.PositiveInfinity));
        if (card.DesiredSize.Height <= 0 || Find<Expander>(card) != null)
            throw new InvalidOperationException("Suggestion GPU masquée ou absente.");
        reference.Perf.StutterCauses = new() { ["vram"] = 1 };
        Expect(default, KnobKind.Vram);
        Expect(new(480, 480, 0, 0, 0), KnobKind.Vram);
        reference.Perf.Pressure = new(new(480, 400, 1, 1, 99), default, default);
        Expect(new(480, 480, 0, 0, 0), KnobKind.Gpu);
        reference.Perf.Pressure = new(new(480, 140, 10, 9, 99), default, default);
        Expect(new(480, 480, 0, 0, 0), KnobKind.Vram);
    }

    internal static void Live()
    {
        using var stats = new GameStats();
        using var probe = new StutterProbe(watchShaders: false);
        HardwareSignals signals = default;
        int pid = AstraHub.Core.ProcessUtil.ForegroundPid();
        if (pid <= 4) pid = Environment.ProcessId;
        var pids = new System.Collections.Generic.HashSet<int> { pid };
        ResourcePressure pressure = default;
        HardwareLoad load = default;
        double cpu = 0, gpu = 0;
        GpuPowerReport power = default;
        var initial = AstraHub.Core.Amd.ReadPowerLimits();
        stats.ReadSensors();
        for (int i = 0; i < 40; i++)
        {
            System.Threading.Thread.Sleep(1000);
            if (!stats.ReadSensors()) continue;
            var sample = stats.SensorLoad;
            var temp = stats.SensorTemperatures;
            power = power.Observe(stats.SensorAdapter, stats.BoardWatts, stats.SensorClock, sample.Gpu, false);
            Console.WriteLine($"GPU {temp.Gpu:F1} °C, point chaud {temp.Hotspot:F1} °C, fréquence {stats.SensorClock} MHz, charge {sample.Gpu:F1} %, carte {stats.BoardWatts:F1} W");
            var second = probe.Sample(pids, sample.Cpu, sample.Gpu, null, temp.Gpu, temp.Hotspot, pid);
            signals = signals.Observe(second, stats.SensorClock);
            pressure = pressure.Observe(second, false);
            var next = load.Observe(sample.Cpu, sample.Gpu, false);
            if (next == load || sample.Gpu is not double usage) continue;
            load = next;
            cpu += sample.Cpu;
            gpu += usage;
        }
        Console.WriteLine($"GPU {signals.Gpu.Status}, point chaud {signals.Hotspot.Status}, limite CPU {signals.Limit.Status}");
        var final = AstraHub.Core.Amd.ReadPowerLimits();
        foreach (var limit in final)
            Console.WriteLine($"Décalage AMD {limit.Value} % (plage {limit.Min} à {limit.Max} %)");
        if (power.Adapter is int adapter)
            power = power with { StartOffset = GpuPowerReport.Offset(initial, adapter), EndOffset = GpuPowerReport.Offset(final, adapter) };
        Console.WriteLine(power.Summary() ?? "Puissance et fréquence indisponibles.");
        Console.WriteLine($"VRAM {pressure.Video.Samples} pic {pressure.Video.Peak:F1} % · RAM {pressure.Memory.Samples} pic {pressure.Memory.Peak:F1} % · volume {pressure.Disk.Samples} pic {pressure.Disk.Peak:F2} ms");
        if (load.Samples < 30) { Console.WriteLine($"Charge GPU non comparable ({load.Samples}/40)."); return; }
        Console.WriteLine($"CPU {cpu/load.Samples:F1} % · GPU {gpu/load.Samples:F1} % · {load.Summary(40d/60)}");
    }

    internal static void Verify()
    {
        VerifyResources();
        GpuPowerReport power = default;
        var partialGpu = power.Observe(1, double.NaN, 2400, 100, true)
            .Observe(1, 200, null, 100, true).Observe(1, null, 2250, 97, false)
            .Observe(1, double.PositiveInfinity, 800, 96, false);
        if (partialGpu.All.Count != 0 || partialGpu.Hitch.Count != 0 ||
            partialGpu.Board != new GpuRange(1, 200, 200, 200) ||
            partialGpu.BusyClock != new GpuRange(2, 4650, 2250, 2400) ||
            partialGpu.Summary()?.Contains("simultanées") != false ||
            power.Observe(null, 300, 2400, 100, true) != power ||
            power.Observe(1, -1, 10000, 101, true) != power)
            throw new InvalidOperationException("Capteurs indépendants ou couples GPU incorrects.");
        AstraHub.Core.AmdPower[] limits = [new("gpu:2", "", 4, -10, 15), new("gpu:1", "", 0, -10, 15)];
        if (GpuPowerReport.Offset(limits, 1) != 0 || GpuPowerReport.Offset(limits, 3) != null ||
            GpuPowerReport.Offset([limits[0] with { Value = 16 }], 2) != null)
            throw new InvalidOperationException("Identification de la limite AMD incorrecte.");
        for (int i = 0; i < 35; i++) power = power.Observe(1, i < 5 ? 280 : 260, 2400, 97, i < 5);
        power = power.Observe(1, 120, 1300, 75, true) with { EndOffset = 5 };
        var mergedPower = JsonSerializer.Deserialize<GpuPowerReport>(JsonSerializer.Serialize(power.Merge(power)));
        if (mergedPower.All.Count != 72 || mergedPower.All.Peak != 280 || mergedPower.Hitch.Count != 10 ||
            mergedPower.BusyClock.Count != 70 || mergedPower.Board.Count != 72 ||
            mergedPower.Smooth.Count != 60 || mergedPower.EndOffset != 5 || power.Summary()?.Contains("Avec saccades") != true ||
            power.Merge(power with { EndOffset = 0 }).EndOffset != null || !power.Observe(2, 200, 2000, 99, false).Mixed)
            throw new InvalidOperationException("Agrégation de puissance incorrecte.");
        var stable = power with { StartOffset = 5 };
        var changed = stable with { EndOffset = 0 };
        var old = JsonSerializer.Deserialize<GpuPowerReport>("""{"Adapter":1,"EndOffset":5,"All":{"Count":1,"Watts":265,"MHz":2400,"Peak":265}}""");
        if (!changed.Changed || old.Changed || old.StartOffset != null || old.Summary()?.Contains("2400") != true ||
            !stable.Merge(changed).Changed || !stable.Merge(old with { EndOffset = 0 }).Changed ||
            !stable.Merge(partialGpu).Merge(old with { EndOffset = 0 }).Changed ||
            changed.Summary()?.Contains("Avec saccades") != false || stable.Summary()?.Contains("+20 W") != true)
            throw new InvalidOperationException("Perte de la variation de limite AMD ou ancien relevé illisible.");
        PlaySession Session(GpuPowerReport p) => new() { Perf = new() { Power = p, Fps = 90, Minutes = 10, Os = "Windows" } };
        if (Labo.Baseline([Session(changed)], null).Ref != null ||
            Labo.Baseline([Session(stable), Session(old)], null).Ref?.Sessions != 2 ||
            Labo.Baseline([Session(stable), Session(old with { EndOffset = 0 })], null).Ref?.Sessions != 1 ||
            Labo.Baseline([Session(stable), Session(old with { Adapter = 2 })], null).Ref?.Sessions != 1 ||
            Labo.Baseline([Session(stable), Session(old with { EndOffset = 0 }), Session(default)], null).Ref?.Sessions != 2)
            throw new InvalidOperationException("Parties incompatibles utilisées comme référence.");
        string[] Watch(GpuPowerReport first, GpuPowerReport last)
        {
            var panel = AstraHub.Views.LaboPanel.Watch([Session(first), Session(last)]);
            panel.Measure(new Size(380, double.PositiveInfinity));
            return panel.Children.OfType<DockPanel>().SelectMany(row => row.Children.OfType<TextBlock>())
                .Select(block => block.Text).ToArray();
        }
        var faster = stable with { BusyClock = new(35, 87500, 2500, 2500) };
        if (!Watch(stable, faster).Contains("+100 MHz") ||
            !Watch(stable, changed).Contains("comparaison exclue") ||
            Watch(stable, partialGpu).Contains("Écart GPU ≥ 97 %"))
            throw new InvalidOperationException("Affichage de la comparaison GPU incorrect.");
        HardwareLoad load = default;
        if (load.Observe(90, null, true).Observe(double.NaN, 100, true).Observe(1, 101, false) != load)
            throw new InvalidOperationException("Capteur indisponible comptabilisé.");
        for (int i = 0; i < 29; i++) load = load.Observe(90, 84, i == 0);
        if (load.Covers(0.5) || load.CpuPressure) throw new InvalidOperationException("Diagnostic prématuré.");
        var merged = PerfReport.Merge(new() { Minutes = 1, Load = load }, new() { Minutes = 1, Load = default(HardwareLoad).Observe(20, 97, true) });
        var report = System.Text.Json.JsonSerializer.Deserialize<PerfReport>(System.Text.Json.JsonSerializer.Serialize(merged))!;
        if (report.Load != new HardwareLoad(30, 1, 29, 2, 1) || !report.Load.CpuPressure || !report.Load.Covers(1) || report.Load.Covers(61d / 60))
            throw new InvalidOperationException("Fusion ou relecture du diagnostic incorrecte.");
        var game = new LaboGame { Target = 100 };
        Knob KnobFor(KnobKind kind) => new("", "", "test", "", new[] { "low", "high" }, 1, 1, kind);
        var reference = new Labo.Reference(new() { Fps = 60, GpuAvg = 60 }, 1, 5, 0, true, null);
        if (Labo.Propose(game, new[] { KnobFor(KnobKind.Cpu) }, reference).Proposal != null)
            throw new InvalidOperationException("Une charge GPU faible seule ne suffit pas.");
        reference.Perf.Load = report.Load;
        if (Labo.Propose(game, new[] { KnobFor(KnobKind.Cpu) }, reference).Proposal != null)
            throw new InvalidOperationException("Une courte mesure a été extrapolée à toute la partie.");
        reference.Perf.Load = new(300, 0, 150, 0, 0);
        if (Labo.Propose(game, new[] { KnobFor(KnobKind.Cpu) }, reference).Proposal == null)
            throw new InvalidOperationException("Essai CPU manquant.");
        reference.Perf.StutterCauses = new() { ["vram"] = 1 };
        if (Labo.Propose(game, new[] { KnobFor(KnobKind.Vram) }, reference).Proposal == null)
            throw new InvalidOperationException("Essai VRAM manquant.");
        VerifyLabo();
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

    private static void VerifyResources()
    {
        var cards = new System.Collections.Generic.Dictionary<string,long> { ["small"] = 4000, ["big"] = 16000 };
        var totals = new System.Collections.Generic.List<(string, double)> { ("small", 3900), ("big", 8000) };
        if (StutterProbe.VideoUsage(cards, totals, [("pid_42_small", 3000), ("pid_420_big", 7000)], 42) != 97.5 ||
            StutterProbe.VideoUsage(cards, totals, [("pid_42_big", 200)], 42) != 50 ||
            StutterProbe.VideoUsage(cards, totals, [("pid_42_small", 1), ("pid_42_big", 2)], 42) != null ||
            StutterProbe.VideoUsage(cards, totals, [], 42) != null ||
            StutterProbe.VideoUsage(new(), totals, null, 42) != null ||
            StutterProbe.VideoUsage(new() { ["small"] = 4000 }, totals, null, 42) != 97.5)
            throw new InvalidOperationException("Capacité VRAM ou attribution de carte incorrecte");
        var disk = new AstraHub.Core.Disks.DiskTimes(0, 0, 0, 0, uint.MaxValue, 0);   // le compteur d'accès repasse par zéro
        if (new AstraHub.Core.Disks.DiskTimes(0, 0, 100_000, 0, 9, 1).AccessMs(disk) != 1 || disk.AccessMs(disk) != 0 ||
            new AstraHub.Core.Disks.DiskTimes(1000, 500, 0, 7_500_000, 1, 10_000_000).Since(disk) is not (25, 1000, 500)) throw new InvalidOperationException("Compteurs de disque mal lus");
        var idle = new SystemSecond(null, -1, 40, null, 0, 0, null, 0, null, 0);
        var busy = idle with { VramPercent = 99, RamAvailPercent = 3, DiskMeasured = true, DiskLatencyMs = 100, GameReadMBps = 3 };
        if (StutterProbe.Cause(idle with { GameHardFaults = 600 }) != "unknown" ||
            StutterProbe.Cause(idle with { VramPercent = 99, RamAvailPercent = 4 }) != "unknown" ||
            StutterProbe.Cause(busy) != "slowdisk|vram" || StutterProbe.Cause(busy with { GameHardFaults = 80 }) != "ram|slowdisk|vram" ||
            StutterProbe.Cause(busy with { AfterPurge = true, GameHardFaults = 80 }) != "purge|ram|slowdisk|vram")
            throw new InvalidOperationException("Attribution de saccade trop affirmative");
        ResourcePressure a = default, b = default;
        if (a.Observe(idle with { CpuTotal = -1, GpuUsage = 101 }, true) != default) throw new InvalidOperationException("Sonde absente comptée");
        var shader = idle with { ShaderWrites = 1, GameReadMBps = 35 };
        var mixed = StutterProbe.Cause(shader with { CpuTotal = 96, GpuUsage = 99 });
        if (!StutterProbe.Normal(StutterProbe.Cause(shader)) || StutterProbe.Normal(mixed) ||
            !StutterProbe.Describe(mixed).Contains("GPU") || !StutterProbe.Describe(mixed).Contains("CPU"))
            throw new InvalidOperationException("Conflit de signaux masqué");
        var t = DateTime.Today;
        var episodes = StutterDetective.Group([
            new(t, 30, 42, "gpu", "A"), new(t.AddSeconds(21), 1, 50, "gpu", "B"),
            new(t.AddSeconds(40), 1, 80, "gpu", "C"), new(t.AddSeconds(58), 1, 60, "gpu", "D")]);
        if (episodes.Count != 2 || episodes[1].Count != 3 || episodes[1].Detail != "C" || episodes[1].WorstMs != 80)
            throw new InvalidOperationException("Détail ou limites des épisodes incorrects");
        ResourcePressure loads = default;
        for (int i = 0; i < 60; i++)
            loads = loads.Observe(idle with { CpuTotal = 95, GpuUsage = i < 30 ? 98 : 60 }, i < 6);
        if (loads.Associations().Single().Code != "gpu" || !StutterDetective.Assessment(loads).Contains("6/30 contre 0/30"))
            throw new InvalidOperationException("Charge constante confondue avec un signal discriminant");
        for (int i = 0; i < 30; i++)
        {
            a = a.Observe(busy, i < 6);
            b = b.Observe(idle with { VramPercent = 52, RamAvailPercent = 30, DiskMeasured = true }, i == 0);
        }
        var merged = a + b;
        if (!StutterDetective.Assessment(merged).Contains("Plusieurs") ||
            a.Video.Comparable || !merged.Video.Associated || !merged.Disk.Associated || !merged.Memory.Associated ||
            merged.Memory.Peak != 97 || merged.Disk.Peak != 100 || JsonSerializer.Deserialize<ResourcePressure>(JsonSerializer.Serialize(merged)) != merged)
            throw new InvalidOperationException("Comparaison des périodes ou relecture incorrecte");
    }
}
