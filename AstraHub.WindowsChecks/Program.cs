using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub;
using AstraHub.Views;

internal static class Program
{
    private static void VerifyPatchUpdate()
    {
        using var release = System.Text.Json.JsonDocument.Parse("""
            {"tag_name":"v2.28.1","assets":[{"name":"AstraHub-Setup-2.28.1.exe","browser_download_url":"https://example.org/setup","size":1}]}
            """);
        var update = AstraHub.Services.UpdateService.Read(release.RootElement);
        if (update?.Label != "2.28.1" || update.Version <= AstraHub.Services.UpdateService.Parse("v2.28") ||
            update.Version >= AstraHub.Services.UpdateService.Parse("v2.29"))
            throw new InvalidOperationException("Numéro du correctif incorrect");
        var folder = System.IO.Directory.CreateTempSubdirectory("astra-update-");
        try
        {
            foreach (string suffix in new[] { "2.28.exe", "2.28.1.exe", "2.28.2.exe", "2.29.exe.part" })
                System.IO.File.WriteAllText(System.IO.Path.Combine(folder.FullName, "AstraHub-Setup-" + suffix), "test");
            if (AstraHub.Services.UpdateService.CleanOldSetups(folder.FullName, update.Version).Files != 3 ||
                folder.GetFiles("AstraHub-Setup-2.28.2.exe").Length != 1)
                throw new InvalidOperationException("Nettoyage des correctifs incorrect");
        }
        finally { folder.Delete(true); }
    }

    [STAThread]
    static void Main(string[] args)
    {
        // Les essais ont leur propre journal : celui de l'utilisateur ne doit jamais recevoir leurs lignes.
        AstraHub.Core.Log.Redirect = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"astrahub-controles-{Environment.ProcessId}.log");
        if (args is [MonitoringChecks.ShieldArg]) { Environment.Exit(MonitoringChecks.Shielded()); return; }
        if (args is ["--network-loopback"])
        {
            long? rtt = AstraHub.Services.NetworkSession.Probe(System.Net.IPAddress.Loopback).GetAwaiter().GetResult();
            Console.WriteLine(rtt.HasValue ? $"Sonde locale : {rtt} ms" : "Sonde locale sans réponse");
            return;
        }
        if (args is ["--network-session"]) { NetworkSessionChecks.Verify().GetAwaiter().GetResult(); return; }
        if (args is ["--participant-child"]) { Console.ReadLine(); return; }
        if (args is ["--parties", var games, ..]) Environment.Exit(MotionBench.Run(int.Parse(games), args.Length > 2 ? int.Parse(args[2]) : 1));
        if (args is ["--souris", var time2, var log]) Environment.Exit(MouseDelayBench.Run(int.Parse(time2), log));
        if (args is ["--souris-jeu", var parent]) Environment.Exit(MouseDelayBench.Game(int.Parse(parent)));
        if (args is ["--faux-jeu", ..]) { Environment.Exit(FakeGameBench.Run(args[1..])); return; }
        if (args is ["--latency"]) { ClickChecks.VerifyWords(); LatencyChecks.Verify(); Console.WriteLine("Latency : textes et réglages corrects."); return; }   // ni fenêtre, ni carte graphique
        if (args is ["--compteurs", var part, var time]) Environment.Exit(CounterChecks.Run(part, int.Parse(time)));   // sous débogueur
        if (args is ["--clic", ..]) { if (args.Length > 1) Environment.Exit(ClickChecks.Live(int.Parse(args[1]))); ClickChecks.Verify(); return; }
        if (args is ["--boost-participants"]) { BoostParticipantChecks.Verify(); return; }
        if (args is ["--adaptive-cyberpunk"])
        {
            CyberpunkChecks.Live();
            return;
        }
        if (args is ["--cyberpunk", var results])
        {
            CyberpunkChecks.Run(results);
            return;
        }
        if (args is ["--hardware"])
        {
            SensorChecks.Live();
            return;
        }
        if (args is ["--navigation-audio"])
        {
            ExperienceChecks.Audio();
            return;
        }
        // Charger les ressources sans lancer OnStartup, les réglages ni les services.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/AstraHub;component/Themes/Theme.xaml", UriKind.Relative)
        });
        app.Resources["Cover"] = new AstraHub.Controls.CoverConverter();
        app.Resources["BoolVis"] = new AstraHub.Controls.BoolToVisibilityConverter();
        app.Resources["NotBoolVis"] = new AstraHub.Controls.BoolToVisibilityConverter { Invert = true };
        // Comme dans Application.Run, les continuations des vues reviennent sur le dispatcher WPF.
        SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
        if (args is ["--live-library", var libraryPath]) { FieldChecks.Library(libraryPath); return; }
        if (args is ["--live-network", var pid]) { FieldChecks.Network(int.Parse(pid)); return; }
        if (args is ["--live-network-long", var gamePid]) { FieldChecks.Network(int.Parse(gamePid), 90); return; }
        if (args is ["--mods-copy", var source, var asset]) { FieldChecks.Mods(source, asset); return; }
        if (args is ["--rimworld-copy", var installation]) { RimWorldChecks.Verify(installation); return; }
        if (args is ["--experience-images", var outputFolder]) { ExperienceScreens.Verify(outputFolder); return; }
        if (args is ["--panorama"]) { PanoramaChecks.Verify(); return; }
        if (args is ["--popup-checks", var images]) { PopupChecks.Verify(images); return; }
        if (args is ["--glass-preview"]) { GlassChecks.Preview(); return; }
        if (args is ["--glass-bench"]) { GlassChecks.Bench(); return; }
        if (args is ["--interaction-bench"]) { InteractionChecks.Run(); return; }
        if (args is ["--glass-images", var folder]) { GlassChecks.Verify(folder); return; }
        if (args is ["--labo-preview", var journal, var output])
        {
            LaboChecks.Preview(journal, output);
            return;
        }
        if (args is ["--labo-journal", var path])
        {
            SensorChecks.Replay(path);
            return;
        }
        if (args is ["--wpf-profile"] or ["--wpf-software"] or ["--wpf-static"])
        {
            bool software = args[0] == "--wpf-software";
            if (software) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            App.Settings.SoftwareRendering = software;
            TransitionChecks.Run(true, false, profile: true, stationary: args[0] == "--wpf-static");
            return;
        }
        if (args is ["--navigation-shell"])
        {
            TransitionChecks.Run(true, true, present: true, shell: true);
            return;
        }
        if (args is ["--navigation-present"])
        {
            TransitionChecks.Run(true, true, present: true);
            return;
        }
        if (args is ["--transitions"] or ["--transitions-home"] or ["--transitions-visible"])
        {
            TransitionChecks.Run(args[0] != "--transitions", args[0] == "--transitions-visible");
            return;
        }
        if (args is ["--labo-abandon"]) { LaboChecks.VerifyAbandon(); return; }
        if (args is ["--couch"]) { CouchChecks.Verify(); return; }
        if (args is ["--classic"]) { ClassicChecks.Verify(); return; }
        if (args is ["--retour"]) { LibraryChecks.VerifyStartup(); LibraryChecks.VerifyResume(); return; }
        if (args is ["--ouverture"]) { OpeningChecks.Verify(); return; }
        if (args is ["--jeux"]) { GameSearchChecks.Verify(); return; }
        if (args is ["--monitoring"]) { MonitoringChecks.Verify(); return; }
        if (args is ["--en-jeu"]) { InGameChecks.Verify(); return; }
        LaboChecks.Verify();
        if (args is ["--labo-trials"]) return;
        PanoramaChecks.Verify();
        BoostParticipantChecks.Verify();
        System.Threading.Tasks.Task.Run(NetworkSessionChecks.Verify).GetAwaiter().GetResult();
        FrameChecks.Verify();
        ClickChecks.Verify();
        GlassChecks.Verify();
        VerifyPatchUpdate();
        CyberpunkChecks.Verify();
        var notice = App.StartupErrorWindow("settings.json");
        notice.Left = notice.Top = -30000;
        notice.WindowStartupLocation = WindowStartupLocation.Manual;
        notice.ShowInTaskbar = false;
        notice.Show();
        if (notice.ShowActivated || notice.IsActive || notice.Content is not System.Windows.Controls.TextBlock message ||
            !message.Text.Contains("settings.json") || notice.ActualHeight <= 0)
            throw new InvalidOperationException("Avis d’échec en arrière-plan incorrect.");
        notice.Close();
        HudChecks.Verify();
        SensorChecks.Verify();
        // Le 1 % low de l'overlay utilise le 99e centile des intervalles entre présentations.
        var frames = new System.Collections.Generic.List<double>();
        for (int i = 0; i < 98; i++) frames.Add(10);
        frames.Insert(0, 100);
        frames.Insert(1, 20);
        if (AstraHub.Core.FrameTrace.Low1(frames) != 50 || frames[0] != 100 ||
            AstraHub.Core.FrameTrace.Low1([]) != 0)
            throw new InvalidOperationException("Calcul du 1 % low incorrect ou ordre des images modifié.");
        // Seul le service de statistiques tourne. Aucun jeu, overlay ou profil actif.
        using (var stats = new AstraHub.Services.GameStats())
        {
            stats.Start();
            if (!SpinWait.SpinUntil(() => stats.SamplingTicks > 0, 5000))
                throw new InvalidOperationException("La minuterie ne démarre pas.");
            Thread.Sleep(500);
            int initial = stats.SamplingTicks;
            long before = GC.GetTotalAllocatedBytes(true);
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            Thread.Sleep(3000);
            process.Refresh();
            Console.WriteLine($"Repos 3 s, processus de contrôle : CPU {(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms, allocations {GC.GetTotalAllocatedBytes(true) - before} octets, mémoire résidente {process.WorkingSet64 / 1048576d:F1} Mio");
            Console.WriteLine($"Réveils du suivi FPS en 3 s au repos : {stats.SamplingTicks - initial}");
            if (stats.SamplingTicks != initial) throw new InvalidOperationException("Minuterie active au repos.");
            if (stats.Measuring) throw new InvalidOperationException("Mesures actives sans jeu.");
        }
        for (int i = 0; i < 50; i++)
        {
            using var stats = new AstraHub.Services.GameStats();
            stats.Start();
            stats.SettingsChanged();
            stats.Dispose();
            int stopped = stats.SamplingTicks;
            stats.Start();
            stats.SettingsChanged();
            Thread.Sleep(10);
            if (stats.SamplingTicks != stopped || stats.Measuring)
                throw new InvalidOperationException("Relevé après arrêt du suivi FPS.");
        }
        Console.WriteLine("50 arrêts du suivi FPS vérifiés");
        LibraryChecks.Verify();
        ClassicChecks.Verify();
        OpeningChecks.Verify();
        CouchChecks.Verify();
        GameSearchChecks.Verify();
        MonitoringChecks.Verify();
        _ = AstraHub.Core.AppIcon.WindowIcon(AstraHub.Core.AppIcon.Build(AstraHub.Services.ThemeService.Get(AstraHub.Services.ThemeService.DefaultId)));
        GraphicsChecks.Verify();
        LibraryChecks.VerifyStartup();
        LibraryChecks.VerifyResume();
        ExperienceChecks.Verify();
        var host = new Window { ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000,
            Width = 1080, Height = 720 };
        host.Show();
        foreach (bool adaptive in new[] { true, false })
        {
            App.Settings.Boost.Adaptive = adaptive;
            var view = new BoostView();
            host.Content = view;
            foreach (var size in new[] { new Size(1080, 720), new Size(1440, 900) })
            {
                view.Measure(size);
                view.Arrange(new Rect(size));
                view.UpdateLayout();
                var frame = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
                frame.Render(view);
                var pixels = new int[frame.PixelWidth * frame.PixelHeight];
                frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
                if (Array.TrueForAll(pixels, p => p == pixels[0])) throw new InvalidOperationException("Rendu vide");
                Console.WriteLine($"Super Boost {(adaptive ? "adaptatif" : "manuel")} rendu en {size.Width} × {size.Height}");
            }
        }
        host.Close();
        PopupChecks.Verify();
        InGameChecks.Verify();
    }
}
