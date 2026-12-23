using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Services;
using AstraHub.Views;

/// <summary>
/// Onglet Monitoring : les mesures sont comparées à ce que Windows dit par un autre chemin, puis chaque page est affichée. Tout
/// est en lecture seule ; ni le pilote de température ni la RAM de l'utilisateur ne sont touchés.
/// </summary>
internal static class MonitoringChecks
{
    internal const string ShieldArg = "--blindage-reseau";
    private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern IntPtr SetThreadAffinityMask(IntPtr thread, IntPtr mask);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] private static extern int NetWkstaGetInfo(string? server, int level, out IntPtr info);

    /// <summary>
    /// Petit processus blindé comme AstraHub : le module de température d'AMD n'ouvre que si NetWkstaGetInfo répond. Code de
    /// sortie : celui de Windows (0 : réussi, 87 : bibliothèque refusée par le blindage).
    /// </summary>
    internal static int Shielded()
    {
        Shield.Harden();
        if (!CpuTemp.Prepare()) return -1;
        return NetWkstaGetInfo(null, 100, out _);
    }

    internal static void Verify()
    {
        VerifyShield();
        VerifyCounters();
        VerifyReadings();
        VerifyChart();
        VerifyTexts();
        VerifyPages();
        Console.WriteLine("Monitoring : température sous blindage, compteurs, mesures, courbes et huit pages vérifiés");
    }

    private static void VerifyShield()
    {
        using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ShieldArg) { UseShellExecute = false, CreateNoWindow = true })!;
        Must(p.WaitForExit(20000), "Le contrôle du blindage ne répond pas.");
        Must(p.ExitCode == 0, $"Sous blindage, Windows refuse les informations du poste (code {p.ExitCode}) : la température du processeur disparaîtrait.");
    }

    private static void VerifyCounters()
    {
        using var query = new PdhQuery();
        IntPtr cores = query.Add(@"\Processor Information(*)\Processor Frequency"), memory = query.Add(@"\Memory\Available Bytes");
        Must(cores != IntPtr.Zero && memory != IntPtr.Zero, "Compteurs de base absents.");
        Must(query.Add(@"\Compteur inventé(*)\Rien") == IntPtr.Zero && !query.Each(IntPtr.Zero, (_, _) => { }), "Un compteur absent est accepté.");
        query.Collect();
        Thread.Sleep(300);
        Must(query.Collect(), "Relevé impossible.");
        int seen = 0;
        Must(query.Each(cores, (name, v) => { if (CpuTopology.Logical(name) >= 0) { seen++; Must(v is >= 0 and < 9000, "Fréquence d'un cœur hors limites."); } }), "Aucune fréquence lue.");
        Must(seen == Environment.ProcessorCount, $"{seen} threads mesurés sur {Environment.ProcessorCount}.");
        Must(query.One(memory) is > 1 << 26, "Mémoire disponible incorrecte.");
        Must(CpuTopology.Logical("0,12") == 12 && CpuTopology.Logical("1,3") == 67 && CpuTopology.Logical("0,_Total") == -1 && CpuTopology.Logical("_Total") == -1, "Numéro de cœur mal lu.");
        // Un écran virtuel se présente comme une seconde carte : aucune carte ne doit figurer plus de fois que le PC n'en contient.
        var cards = Checkup.Adapters().Where(a => a.Real).ToList();
        Must(cards.GroupBy(a => (a.Vendor, a.Device)).All(g => g.Count() <= Checkup.PciIds(g.First()).Count), "Carte graphique en double.");
        var threads = CpuTopology.Cores.SelectMany(c => c.Threads).ToList();
        Must(threads.Count == Environment.ProcessorCount && threads.Distinct().Count() == threads.Count, "Répartition des cœurs incorrecte.");
        // Un fil occupé, fixé sur le dernier processeur logique : sa charge doit s'y voir, et les autres rester dans les limites.
        var times = new ProcessorTimes();
        bool run = true;
        int last = Environment.ProcessorCount - 1;
        var busy = new Thread(() => { Thread.BeginThreadAffinity(); SetThreadAffinityMask(GetCurrentThread(), (IntPtr)(1L << last)); while (Volatile.Read(ref run)) { } }) { IsBackground = true };
        busy.Start();
        Thread.Sleep(100);
        times.Read();
        Thread.Sleep(700);
        times.Read();
        Volatile.Write(ref run, false);
        Must(times.Load.Count == Environment.ProcessorCount && times.Load.Values.All(v => v is >= 0 and <= 100), "Charge par cœur incomplète.");
        Must(times.Load[last] > 60, $"Un cœur occupé à plein est mesuré à {times.Load[last]:0} %.");
        Must(times.Total >= 60.0 / Environment.ProcessorCount && times.Kernel <= times.Total + .1 && times.Drivers <= times.Kernel + .1, "Parts du temps processeur incohérentes.");
        Must(CpuTopology.Caches.All(c => c.Size > 0 && c.Level is >= 1 and <= 4), "Caches incorrects.");
    }

    private static void VerifyReadings()
    {
        // Les décalages de SystemProcessInformation, comparés à ce que .NET dit de notre propre processus.
        using (var table = new ProcessTable())
        {
            var rows = new List<ProcessRow>();
            table.Read(rows);
            table.Read(rows);
            using var me = Process.GetCurrentProcess();
            var mine = rows.Single(r => r.Pid == Environment.ProcessId);
            Must(mine.Name.Equals(me.ProcessName + ".exe", StringComparison.OrdinalIgnoreCase), "Nom de processus incorrect.");
            Must(Math.Abs(mine.Threads - me.Threads.Count) <= 12 && Math.Abs(mine.Handles - me.HandleCount) <= 400, "Threads ou objets ouverts incorrects.");
            Must(mine.PrivateBytes > 1 << 20 && mine.PrivateBytes < me.WorkingSet64 * 1.5, "Mémoire privée incorrecte.");
            Must(Math.Abs(mine.Cpu / 1e7 - me.TotalProcessorTime.TotalSeconds) < 2, "Temps processeur incorrect.");
        }

        using var monitor = new PcMonitor();
        monitor.Read();
        // Un fil occupé pendant une seconde : notre programme doit apparaître avec une charge proche d'un thread.
        bool run = true;
        var busy = new Thread(() => { while (run) { } }) { IsBackground = true };
        busy.Start();
        Thread.Sleep(1000);
        var s = monitor.Read();
        run = false;
        double one = 100.0 / Environment.ProcessorCount;
        string exe = System.IO.Path.GetFileName(Environment.ProcessPath!);
        var self = s.Programs.FirstOrDefault(p => p.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
        Must(self != null && self.Cpu > one * .35 && self.Cpu < one * 3 + 5, $"Charge du programme de contrôle incorrecte ({self?.Cpu:0.0} %, un thread = {one:0.0} %).");
        Must(self!.Path != null && self.Memory > 0, "Chemin ou mémoire du programme inconnus.");
        Must(s.Cpu.Percent is > 0 and <= 100 && s.Cpu.Processes > 10 && s.Cpu.Threads > s.Cpu.Processes && s.Cpu.Handles > 1000, "Relevé du processeur incorrect.");
        Must(s.Cpu.Cores.Count == CpuTopology.Cores.Count && s.Cpu.Cores.All(c => c.Threads.Length == c.Core.Threads.Length && c.Percent is >= 0 and <= 100), "Relevé des cœurs incorrect.");
        Must(s.Cpu.Mhz is 0 or (> 300 and < 9000), $"Fréquence impossible : {s.Cpu.Mhz:0} MHz.");
        Must(s.Cpu.Watts is null or (>= 0 and < 700), "Puissance du processeur impossible.");
        var m = s.Memory;
        var (used, total) = SystemMonitor.ReadRam();
        Must(m.Total == (long)total && Math.Abs(m.Used + m.Modified + m.Cached + m.Free - m.Total) < 1 << 20, "Les parts de la mémoire ne font pas le total.");
        Must(Math.Abs(m.Total - m.Available - (long)used) < 1L << 30 && m.CommitLimit >= m.Committed && m.Committed > 0, "Mémoire incohérente avec la jauge.");
        Must(s.Gpus.All(g => g.Reading.Usage is null or (>= 0 and <= 100) && g.Reading.Temp is null or (> 0 and < 130) && g.Engines.All(e => e.Percent is >= 0 and <= 100)), "Relevé graphique hors limites.");
        Must(s.Gpus.All(g => g.Engines.Count == 0 || g.Reading.Usage == g.Engines.Max(e => e.Percent)), "Charge graphique différente de celle de ses moteurs.");
        Must(s.Disks.Values.All(d => d.Milliseconds >= 0 && d.Queue >= 0 && d.Operations >= 0), "Relevé des disques hors limites.");
        Must(s.Network is null or { Down: >= 0, Up: >= 0 }, "Débit négatif.");
        // Ce que coûte un relevé : l'onglet ne doit pas peser sur ce qu'il mesure.
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 10; i++) monitor.Read();
        Console.WriteLine($"Monitoring : un relevé complet = {watch.Elapsed.TotalMilliseconds / 10:0.0} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 10 / 1024} Ko");

        var cards = new List<GpuAdapter> { new("Une", 0x1002, 1, 1, 0x12277, 0, false), new("Deux", 0x1002, 2, 1, 0xABCDEF01, 1, false) };
        Must(PcMonitor.AdapterOf("pid_10448_luid_0x00000000_0x00012277_phys_0_eng_0_engtype_3D", cards) == 0 && PcMonitor.AdapterOf("luid_0x00000001_0xABCDEF01_phys_0", cards) == 1
            && PcMonitor.AdapterOf("luid_0x00000000_0xABCDEF01_phys_0", cards) == -1 && PcMonitor.AdapterOf("luid_0x0000", cards) == -1, "Carte graphique mal reconnue.");
        Must(PcMonitor.Number("pid_10448_luid_0x0", "pid_") == 10448 && PcMonitor.Number("phys_0_eng_13_engtype_Copy", "_eng_") == 13 && PcMonitor.Number("rien", "pid_") == -1, "Numéro mal lu.");
        foreach (var (type, kind) in new[] { ("3D", "3D"), ("High Priority 3D", "3D"), ("Compute_0", "Calcul"), ("Cuda", "Calcul"), ("Copy", "Copie"), ("VideoDecode", "Décodage vidéo"), ("VideoEncode", "Encodage vidéo"), ("Video Codec 0", "Vidéo"), ("Security", "") })
            Must(PcMonitor.EngineKind("x_eng_0_engtype_" + type) == kind, $"Moteur « {type} » mal nommé.");
    }

    private static void VerifyChart()
    {
        Must(LiveChart.Nice(0, 10) == 10 && LiveChart.Nice(11, 10) == 20 && LiveChart.Nice(20, 1) == 20 && LiveChart.Nice(37, 1) == 50 && LiveChart.Nice(6.2e6, 1) == 1e7, "Échelle automatique incorrecte.");
        Must(!LiveChart.Gap(0, 5000) && LiveChart.Gap(0, 60_000), "Pause mal reconnue.");
        var h = new History();
        for (int i = 0; i < History.Capacity + 50; i++) h.Push(i * 1000L, i);
        var points = new List<(long At, double Value)>();
        h.Copy(0, points);
        Must(points.Count == History.Capacity && points[0].Value == 50 && points[^1].Value == History.Capacity + 49, "Historique incorrect.");
        h.Copy((History.Capacity + 40) * 1000L, points);
        Must(points.Count == 10, "Fenêtre d'historique incorrecte.");
    }

    private static void VerifyTexts()
    {
        Must(PcSheet.Join("Micro-Star International Co., Ltd.", "MAG B650 TOMAHAWK WIFI") == "MSI MAG B650 TOMAHAWK WIFI", "Nom de carte mère : " + PcSheet.Join("Micro-Star International Co., Ltd.", "MAG B650 TOMAHAWK WIFI"));
        Must(PcSheet.Join("ASUSTeK COMPUTER INC.", "ROG STRIX B650E-F") == "ASUSTeK ROG STRIX B650E-F" && PcSheet.Join("Gigabyte Technology Co., Ltd.", "B550 AORUS") == "Gigabyte B550 AORUS" && PcSheet.Join("", "X") == "X", "Nom de carte mère incorrect.");
        VerifyUpdates();
        var sheet = PcSheet.Load();
        string text = sheet.ToText([], sheet.Screens);
        Must(text.Contains("Processeur : ") && text.Contains("Windows : Windows") && !text.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase) && !text.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase),
            "La fiche est vide ou contient un nom personnel.");
        Must(NetworkSection.Bits(125_000) == $"{1.0:0.0} Mb/s" && NetworkSection.Bits(100) == "1 kb/s" && NetworkSection.Bits(312_500_000).EndsWith("Gb/s"), "Débit mal écrit.");
        Must(MonitoringSection.Balanced(7, 6) == 4 && MonitoringSection.Balanced(9, 6) == 5 && MonitoringSection.Balanced(6, 6) == 6 && MonitoringSection.Balanced(9, 4) == 3 && MonitoringSection.Balanced(3, 6) == 3, "Cases mal réparties.");
        Must(MonitoringSection.Ghz(94) == "94 MHz" && MonitoringSection.Ghz(4840).EndsWith("GHz"), "Fréquence mal écrite.");
        // Icônes demandées toutes ensemble, comme à l'ouverture de la page des programmes.
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var icons = System.Threading.Tasks.Task.WhenAll(new[] { "explorer.exe", "regedit.exe", @"System32\cmd.exe", @"System32\mmc.exe", @"System32\Taskmgr.exe", @"System32\msiexec.exe" }
            .Select(f => System.IO.Path.Combine(windows, f)).Where(System.IO.File.Exists).Select(IconExtractor.LoadAsync));
        Must(icons.Wait(20000) && icons.Result.All(i => i is { IsFrozen: true, PixelWidth: >= 32 }), $"Icône de programme absente ({icons.Result.Count(i => i == null)} sur {icons.Result.Length}).");
        PcMonitor.ProgramUse P(string n, double cpu, long ram, double gpu, long vram, double disk) => new(n, null, 1, cpu, ram, gpu, vram, disk);
        PcMonitor.ProgramUse[] all = [P("a", .04, 10, 0, 0, 0), P("b", .01, 900, 0, 5, 9000), P("c", 30, 20, 80, 9, 100), P("d", 2, 500, 0, 0, 5000)];
        string Order(string by) => string.Concat(ProgramSection.Sort(all, by).Select(p => p.Exe));
        Must(Order("cpu") == "cdba" && Order("ram") == "bdca" && Order("gpu") == "cb" && Order("disk") == "bd", $"Tri incorrect : {Order("cpu")} {Order("ram")} {Order("gpu")} {Order("disk")}");
        Must(ProgramNames.Plain("chrome.exe") == "chrome" && ProgramNames.Plain("MemCompression") == "Mémoire compressée", "Nom de programme incorrect.");
    }

    /// <summary>Nouvelles versions : réponses types des sites officiels, aucune demande envoyée.</summary>
    private static void VerifyUpdates()
    {
        const string amd = "<strong>Release Date</strong> <p> 2027-01-14 </p> <a href=\"https://drivers.amd.com/drivers/whql-amd-software-adrenalin-edition-27.1.1-win11-b.exe\">";
        var releases = AmdSite.Parse(amd);
        Must(releases.Count == 1 && releases[0].Date == new DateTime(2027, 1, 14), "Date du pilote AMD non lue.");
        var gpu = PartUpdates.FromAmd(releases, new Version(26, 12, 1), "https://www.amd.com/");
        Must(gpu.State == PartState.Newer && gpu.Text.Contains("27.1.1") && gpu.When == $"{new DateTime(2027, 1, 14):dd/MM/yyyy}", "Nouveau pilote non annoncé : " + gpu);
        Must(PartUpdates.FromAmd(releases, new Version(27, 1, 1), "").State == PartState.UpToDate, "Pilote à jour annoncé comme ancien.");

        const string samsung = "<div class=\"download-list-tit\">980 PRO</div> ISO 5B2QGXA7 | 27MB <div class=\"download-list-tit\">990 PRO</div> ISO 8B2QJXD7 | 50MB (Release : December 2025) (Release: September 2025) <div class=\"download-list-tit\">870 EVO</div> ISO SVT04B6Q | 21MB";
        Must(PartUpdates.FromSamsung(samsung, "5B2QGXA7") is { State: PartState.UpToDate }, "SSD à jour mal reconnu.");
        Must(PartUpdates.FromSamsung(samsung, "4B2QGXA7") is { State: PartState.Newer, When: "" } old && old.Text.Contains("5B2QGXA7"), "Une date d'un autre SSD a été prise, ou la version est fausse.");
        Must(PartUpdates.FromSamsung(samsung, "4B2QJXD7") is { State: PartState.Newer } dated && dated.When == new DateTime(2025, 12, 1).ToString("MMMM yyyy"), "Date du micrologiciel non lue.");
        Must(PartUpdates.FromSamsung(samsung, "SVT03B6Q") is { State: PartState.Newer } && PartUpdates.FromSamsung(samsung, "3B4QFXO7") == null && PartUpdates.FromSamsung(samsung, "9B2QJXD7") is { State: PartState.UpToDate }, "Familles de micrologiciels confondues.");

        const string asus = "{\"Result\":{\"Obj\":[{\"Name\":\"BIOS\",\"Files\":[{\"Version\":\"4016\",\"ReleaseDate\":\"2026/12/10\",\"IsRelease\":\"0\"},{\"Version\":\"4004\",\"ReleaseDate\":\"2026/09/21\",\"IsRelease\":\"1\"}]},{\"Name\":\"Firmware\",\"Files\":[{\"Version\":\"9999\",\"ReleaseDate\":\"2026/12/11\",\"IsRelease\":\"1\"}]}]}}";
        Must(PartUpdates.FromAsus(asus, "3886", "") is { State: PartState.Newer } bios && bios.Text == "BIOS 4004 disponible" && bios.When == $"{new DateTime(2026, 9, 21):dd/MM/yyyy}", "BIOS ASUS : bêta ou autre fichier annoncé.");
        Must(PartUpdates.FromAsus(asus, "4004", "") is { State: PartState.UpToDate } && PartUpdates.FromAsus("{\"Result\":null,\"Status\":\"FAIL\"}", "4004", "") == null, "BIOS ASUS à jour mal reconnu.");
        Must(PartUpdates.BiosPage("MSI B650 GAMING PLUS WIFI (MS-7E26)") is { Maker: "MSI", Page: "https://www.msi.com/Motherboard/B650-GAMING-PLUS-WIFI/support" } && PartUpdates.BiosPage("ASUSTeK ROG STRIX B650E-F") is { Maker: "ASUS", Model: "ROG STRIX B650E-F" }
            && PartUpdates.BiosPage("MSI MS-17K4") is { Page: "https://www.msi.com/support" } && PartUpdates.BiosPage("Dell 0XYZ") == null, "Page du BIOS incorrecte.");

        Must(PartUpdates.FromWindows([]).State == PartState.UpToDate, "Windows à jour mal reconnu.");
        var windows = PartUpdates.FromWindows([new("Aperçu cumulatif (KB5079999)", new DateTime(2027, 1, 28), true), new("Mise à jour cumulative (KB5078888)", new DateTime(2027, 1, 13), false)]);
        Must(windows is { State: PartState.Newer } && windows.Text == "Mise à jour KB5078888 disponible (et 1 autre)" && windows.When == $"{new DateTime(2027, 1, 13):dd/MM/yyyy}", "Mise à jour de Windows mal annoncée : " + windows.Text);
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var below in All<T>(child)) yield return below;
        }
    }

    private static void Pump(int ms)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static void VerifyPages()
    {
        PartUpdates.Offline = true;   // ces contrôles ne dépendent pas d'internet
        App.Pc.Read();
        var host = new Window { ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000, Width = 1280, Height = 860 };
        host.SetResourceReference(Control.BackgroundProperty, "Bg0");
        host.SetResourceReference(Control.ForegroundProperty, "Text");
        var view = new MonitoringView();
        host.Content = view;
        host.Show();
        try
        {
            foreach (string page in new[] { "ensemble", "cpu", "gpu", "ram", "disques", "reseau", "programmes", "composants" })
            {
                view.Open(page);
                Must(view.Current == page, $"La page {page} ne s'ouvre pas.");
                App.Pc.Read();
                Pump(page == "composants" ? 900 : 120);
                foreach (double width in new[] { 960.0, 1280, 1900 })
                {
                    host.Width = width;
                    Pump(60);
                    host.UpdateLayout();
                    // Rien ne dépasse à droite : tout texte visible reste dans la page.
                    foreach (var t in All<TextBlock>(view).Where(t => t is { IsVisible: true, ActualWidth: > 0 }))
                    {
                        double right = t.TranslatePoint(new Point(t.ActualWidth, 0), view).X;
                        Must(right <= view.ActualWidth + 2, $"Page {page} en {width} : « {t.Text} » dépasse de {right - view.ActualWidth:0} px.");
                    }
                }
                var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(view);
                var pixels = new int[bitmap.PixelWidth * bitmap.PixelHeight];
                bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
                Must(pixels.Distinct().Take(20).Count() == 20, $"Page {page} vide.");
            }
            // Le bouton de la RAM est là, discret, sur la vue d'ensemble comme sur la page Mémoire ; il n'est jamais actionné ici.
            foreach (string page in new[] { "ensemble", "ram" })
            {
                view.Open(page);
                Pump(60);
                Must(All<Button>(view).Any(b => b.IsVisible && (System.Windows.Automation.AutomationProperties.GetName(b) == "Libérer la RAM" || All<TextBlock>(b).Any(t => t.Text == "Libérer la RAM"))), $"Bouton de libération de la RAM absent ({page}).");
            }
            Must(new DashboardView() is { } home && home.FindName("RamGauge") == null && home.FindName("CleanButton") == null && home.FindName("PowerCard") == null, "Le bloc « Votre PC » est resté sur l'accueil.");
        }
        finally { host.Close(); }
    }
}
