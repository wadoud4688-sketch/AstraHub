using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

/// <summary>Latency sans jeu : décisions, minuteur d'AstraHub, valeurs rendues. Rien n'est écrit dans Windows ni dans le pilote.</summary>
internal static class LatencyChecks
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException("Latency : " + detail);
    }

    internal static void Verify()
    {
        VerifyProfiles();
        VerifyDirectX();
        VerifyTimer();
        VerifyClickTime();
        VerifyFull();
        VerifyPad();
        VerifyMotion();
    }

    /// <summary>Radeon Boost en mouvement : état du pilote, vitesse de la vue, journal. La souris est écoutée, jamais bougée.</summary>
    static void VerifyMotion()
    {
        var card = new[] { 0x300 };
        Dictionary<string, string> Own(string name, string value) => new() { [name] = value };
        Check(MotionProbe.State(true, false, new Dictionary<string, string>(), card) == true && MotionProbe.State(false, false, new Dictionary<string, string>(), card) == false, "état général de Radeon Boost");
        Check(MotionProbe.State(true, false, Own("Bst_PFEnable", "0x0300::0;;0x1200::1;;"), card) == false && MotionProbe.State(false, false, Own("Bst_PFEnable", "0x0300::1;;"), card) == true, "profil du jeu ignoré");
        Check(MotionProbe.State(true, true, new Dictionary<string, string>(), card) == null && MotionProbe.State(true, false, Own("Chil_PFEnable", "0x0300::1;;"), card) == null
            && MotionProbe.State(true, true, Own("Chil_PFEnable", "0x0300::0;;"), card) == true, "mesure faite pendant que Chill agit");

        Check(MoveWatch.TurnsView(false, 0, 0, false) && MoveWatch.TurnsView(true, 900, 0, false), "vue tournée par la souris non reconnue");
        Check(!MoveWatch.TurnsView(true, 900, 300, true) && !MoveWatch.TurnsView(true, 0, 0, false) && MoveWatch.TurnsView(true, 0, 0, true), "pointeur de menu pris pour la vue");
        Check(MoveWatch.Stick(0, 0) == 0 && MoveWatch.Stick(5000, 2000) == 0 && MoveWatch.Stick(32767, 0) >= MotionGain.Fast && MoveWatch.Stick(0, -32768) >= MotionGain.Fast
            && MoveWatch.Stick(12000, 0) is > MotionGain.Still and < MotionGain.Fast, "joystick mal lu");

        // Écoute réelle, puis reprise par le test au clic : une seule écoute de la souris existe à la fois.
        using var me = Process.GetCurrentProcess();
        for (int i = 0; i < 3; i++)
        {
            using (var watch = new MoveWatch())
            {
                System.Threading.Thread.Sleep(700);
                var slots = watch.Take();
                Check(watch.Error.Length == 0 && slots.Count is >= 5 and <= 14, $"relevés de la vue : {slots.Count} {watch.Error}");
                Check(slots.Zip(slots.Skip(1)).All(p => p.First.To == p.Second.From && p.First.From < p.First.To) && watch.Take().Count <= 1, "relevés qui se chevauchent");
            }
            using var click = new ClickWatch();
            Check(click.Error.Length == 0, "test au clic impossible après l'écoute de la vue : " + click.Error);
        }
        using (var watch = new MoveWatch())
        {
            var before = me.TotalProcessorTime;
            System.Threading.Thread.Sleep(3000);
            me.Refresh();
            double used = (me.TotalProcessorTime - before).TotalMilliseconds / 30;
            Console.WriteLine($"Écoute de la vue : {used:0.00} % d'un cœur, {watch.Take().Count} relevés en 3 s.");
            Check(used < 5, $"écoute de la vue trop lourde : {used:0.0} % d'un cœur");
        }

        var on = new MotionResult { Moves = 60, Percent = 18, Margin = 2 };
        var first = new PerfReport { Minutes = 10, Fps = 100, MotionOn = on };
        var both = PerfReport.Merge(first, new PerfReport { Minutes = 10, Fps = 100, MotionOff = new() { Moves = 40, Percent = -3, Margin = 1 } });
        var back = JsonSerializer.Deserialize<PerfReport>(JsonSerializer.Serialize(both))!;
        Check(back.MotionOn is { Moves: 60, Percent: 18 } && back.MotionOff is { Moves: 40, Percent: -3 }, "mesure perdue dans le journal");
        Check(JsonSerializer.Deserialize<PerfReport>("{\"Fps\":100}")!.MotionOn == null, "ancien journal illisible");
    }

    static void VerifyPad()
    {
        Check(PadBattery.XboxDevice(@"BTHLE\DEV_000000000000\B&1", "Xbox Wireless Controller") && PadBattery.XboxDevice(@"BTHENUM\Dev_000000000000\B&1", "Xbox Elite Wireless Controller Series 2"), "manette Xbox en Bluetooth non reconnue");
        Check(!PadBattery.XboxDevice(@"BTHLEDEVICE\{00001812}", "Xbox Wireless Controller") && !PadBattery.XboxDevice(@"BTHENUM\DEV_000000000000\B&1", "Nothing Headphone (1)"), "autre appareil pris pour une manette Xbox");
        Console.WriteLine($"Manette Xbox reliée en Bluetooth en ce moment : {(PadBattery.XboxOverBluetooth() ? "oui" : "non")}.");
    }

    /// <summary>Latence affichée, comparée aux vrais tests « Du clic à l'écran » du 24/12 dans Cyberpunk 2077 (RX 7900 XT).</summary>
    static void VerifyFull()
    {
        const string fsr = "dans le jeu (FSR4)";
        foreach (var (measured, margin, seen, fps, frameGen) in new[]
        {
            (50.8, 2.4, 7.9, 131.0, fsr), (45.0, 1.7, 7.1, 147.0, fsr), (50.1, 3.1, 8.3, 125.0, fsr), (47.7, 2.1, 38.1, 62.0, ""),
        })
        {
            double shown = FullLatency.Model(seen, fps, frameGen);
            Console.WriteLine($"Latence affichée à {fps:0} FPS{(frameGen.Length > 0 ? " avec images générées" : "")} : {shown:0.0} ms, mesurée {measured:0.0} ± {margin:0.0} (Windows seul : {seen:0.0}).");
            Check(Math.Abs(shown - measured) <= margin, $"estimation loin du vrai test : {shown:0.0} au lieu de {measured:0.0} ms");
        }
        Check(FullLatency.Model(8.3, 125, null) == 0, "chiffre annoncé alors que la génération d'images est inconnue");
        Check(FullLatency.Model(14, 100, null) == 19 && FullLatency.Model(double.NaN, 100, "") == 0 && FullLatency.Model(5, 0, "") == 0, "cas sans génération d'images");
        Check(Math.Abs(FullLatency.Model(12, 100, "AFMF du pilote") - 22) < 0.01, "images ajoutées par le pilote");
        Check(Math.Abs(FullLatency.Model(5, 240, "dans le jeu (4x)") - 2 * FullLatency.Model(5, 240, "dans le jeu")) < 0.01, "génération d'images multiple");

        ClickTest Test(double ms, string gen, int method = ClickTest.Current, string key = "a", int day = 1) => new()
        { Key = key, Ms = ms, Fps = 125, UsualMs = 8, FrameGen = gen, Method = method, Date = new DateTime(2026, 12, day) };
        double model = FullLatency.Model(8, 125, fsr);
        var tests = new[] { Test(model * 1.2, fsr), Test(model * 3, fsr, method: 0), Test(model * 3, fsr, key: "b"), Test(200, "") };
        Check(Math.Abs(FullLatency.Scale(tests, "a", fsr) - 1.2) < 0.001, "recalage sur le test du même jeu");
        Check(FullLatency.Scale(tests, "c", fsr) == 1 && FullLatency.Scale(tests, null, fsr) == 1 && FullLatency.Scale(tests, "a", "AFMF du pilote") == 1, "test d'un autre jeu ou d'un autre état utilisé");
        Check(FullLatency.Scale(tests, "a", "") == 2, "recalage sans limite");

        var session = new PlaySession { Key = "a", Perf = new PerfReport { Fps = 125, LatencyMs = 8.3, FrameGenOn = fsr } };
        Check(ReferenceEquals(session.Perf.Owner, session) && Math.Abs(session.Perf.FullMs - 52) < 0.01, "latence d'une partie du journal");
        string json = JsonSerializer.Serialize(session);
        Check(!json.Contains("Owner") && !json.Contains("FullMs") && JsonSerializer.Deserialize<PlaySession>(json)!.Perf!.FullMs == session.Perf.FullMs, "journal modifié par l'estimation");
        Check(LatencyAdvice.For(8.3, 125, "Bascule immédiate", true, fsr).Case == LatencyAdvice.Case.Hidden && LatencyAdvice.For(8.3, 125, "VSync", true, fsr).Case == LatencyAdvice.Case.Hidden, "« aucune attente » annoncé avec des images générées");
    }

    /// <summary>Valeurs relevées dans le vrai fichier de profils d'AMD Software (Cyberpunk 2077, Diablo IV, 24/12).</summary>
    static void VerifyProfiles()
    {
        const int card = 0x300, chip = 0x1200;
        Dictionary<string, string> Profile(string antiLag, string chill = "0x0300::0;;0x1200::0;;", string turbo = "0x0300::0;;0x1200::0;;", string vsync = "0x0300::1;;0x1200::1;;") => new()
        { ["Dlg_PFEnable"] = antiLag, ["Chil_PFEnable"] = chill, ["TurboSync"] = turbo, ["VSyncControl"] = vsync, ["Tessellation"] = "64" };
        var all = new LatencyOptions();
        int Count(Dictionary<string, string> p, bool seen = false, LatencyOptions? o = null) => LatencyService.Against(o ?? all, p, new[] { card }, seen).Count;
        var cyberpunk = Profile("0x0300::0;;0x1200::0;;");
        var diablo = Profile("0x0300::1;;0x1200::1;;");
        Check(Count(cyberpunk) == 1 && LatencyService.Against(all, cyberpunk, new[] { card }, false)[0] == "Anti-Lag coupé", "Anti-Lag coupé par le profil de Cyberpunk non vu");
        Check(Count(diablo) == 0, "profil d'accord avec Latency modifié pour rien");
        Check(Count(Profile("0x0300::1;;0x1200::0;;")) == 0, "la puce du processeur décide pour la carte du jeu");
        Check(Count(diablo, seen: true) == 1, "synchronisation demandée par le jeu non vue");
        Check(Count(Profile("0x0300::1;;", vsync: "0x0300::3;;")) == 1 && Count(Profile("0x0300::1;;", vsync: "0x0300::0;;"), seen: true) == 0, "synchronisation du profil mal lue");
        Check(Count(Profile("0x0300::1;;", chill: "0x0300::1;;", turbo: "0x0300::1;;")) == 2, "Chill ou Enhanced Sync du profil non vus");
        Check(Count(new()) == 0 && Count(new() { ["Dlg_PFEnable"] = "" }) == 0, "profil vide");
        Check(Count(cyberpunk, seen: true, o: new LatencyOptions { AntiLagOn = false, VSyncOff = false }) == 0, "option coupée par l'utilisateur appliquée quand même");
        Check(cyberpunk.Keys.Where(k => LatencyService.Replaces(all, k)).Order().SequenceEqual(new[] { "Chil_PFEnable", "Dlg_PFEnable", "TurboSync", "VSyncControl" }), "réglages retirés de la copie");
        Check(!LatencyService.Replaces(all, "Bst_PFEnable") && !LatencyService.BoostWanted(all), "Radeon Boost touché alors que l'option est coupée");
        var boost = new LatencyOptions { RadeonBoost = true };
        var off = new Dictionary<string, string>(diablo) { ["Bst_PFEnable"] = "0x0300::0;;", ["Bst_MaxScale"] = "0x0300::67;;" };
        Check(Count(off) == 0 && LatencyService.Against(boost, off, new[] { card }, false).SequenceEqual(new[] { "Radeon Boost coupé" }), "Boost coupé par le profil du jeu non vu");
        Check(LatencyService.Replaces(boost, "Bst_PFEnable") && !LatencyService.Replaces(boost, "Bst_MaxScale"), "finesse de Radeon Boost choisie dans Adrenalin perdue");
        Check(Count(new(off) { ["Bst_PFEnable"] = "0x0300::1;;" }, o: boost) == 0 && Count(off, o: new LatencyOptions { RadeonBoost = true, SmartCap = true }) == 0, "Radeon Boost demandé pour rien ou contre Latency intelligent");
        foreach (var setting in new[] { AmdSetting.RadeonBoost, AmdSetting.Chill, AmdSetting.SuperResolution })
            Console.WriteLine($"Pilote AMD, lecture seule · {setting} : {(Amd.Read(setting) is { Count: > 0 } values ? string.Join(" · ", values.Select(v => $"{v.Target} = {v.Value}")) : "non pris en charge")}.");
        Check(AmdGameProfile.Values("0", new[] { card }).SequenceEqual(new[] { 0 }) && AmdGameProfile.Values("0x0300::140;;0x1200::75;;", new[] { chip }).SequenceEqual(new[] { 75 }), "lecture d'une valeur");
        // Libération faite avant la 2.33 : elle venait de Latency intelligent.
        Check(JsonSerializer.Deserialize<AmdGameProfile.State>("{\"Games\":[],\"Written\":\"A\"}")!.Smart, "ancienne libération mal reconnue");
    }

    static void VerifyDirectX()
    {
        const string before = "AutoHDREnable=0;";
        Check(LatencyService.GiveBackDirectX("AutoHDREnable=0;SwapEffectUpgradeEnable=1;", before) == before, "réglage ajouté par Latency non retiré");
        Check(LatencyService.GiveBackDirectX("AutoHDREnable=1;SwapEffectUpgradeEnable=1;", before) == "AutoHDREnable=1;", "choix de l'utilisateur pendant Latency perdu");
        Check(LatencyService.GiveBackDirectX("SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable=0;") == "SwapEffectUpgradeEnable=0;", "réglage remis entre-temps changé encore");
        Check(LatencyService.GiveBackDirectX("VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;") is var back
            && back.Contains("VRROptimizeEnable=1;") && back.Contains("SwapEffectUpgradeEnable=1;"), "valeur d'origine non remise");
    }

    /// <summary>Le minuteur de Latency reste honoré quoi que fasse AstraHub : réduit, caché, en mesure, ou rien de tout ça.</summary>
    static void VerifyTimer()
    {
        using var me = Process.GetCurrentProcess();
        (bool Kept, bool Eco, bool Full) Read()
        {
            var s = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1 };
            Check(GetProcessInformation(me.Handle, Native.ProcessPowerThrottling, ref s, Marshal.SizeOf(s)), "état du processus illisible");
            return ((s.ControlMask & 4) != 0 && (s.StateMask & 4) == 0, (s.StateMask & 1) != 0, (s.ControlMask & 1) != 0 && (s.StateMask & 1) == 0);
        }
        try
        {
            CouchBoost.KeepTimer(true);
            Check(Read() is { Kept: true, Eco: false }, "minuteur non protégé quand le jeu est inconnu d'AstraHub");
            CouchBoost.Rest(true);
            Check(Read() is { Kept: true, Eco: true }, "minuteur non protégé en mode discret");
            CouchBoost.Exact(true);
            Check(Read() is { Kept: true, Full: true }, "AstraHub encore ralenti pendant un test");
            CouchBoost.Exact(false);
            Check(Read() is { Kept: true, Eco: true }, "mode discret perdu après un test");
            CouchBoost.Rest(false);
            Check(Read() is { Kept: true, Eco: false }, "minuteur perdu quand le mode discret s'arrête");
            CouchBoost.KeepTimer(false);
            Check(Read() is { Kept: false, Eco: false, Full: false }, "décision non rendue à Windows");
        }
        finally { CouchBoost.Exact(false); CouchBoost.Rest(false); CouchBoost.KeepTimer(false); }
    }

    static void VerifyClickTime()
    {
        const long second = 10_000_000;
        Check(ClickWatch.Earliest(second, second - 80_000, second) == second - 80_000, "message en retard de 8 ms non corrigé");
        Check(ClickWatch.Earliest(second, 0, second) == second && ClickWatch.Earliest(second, second - 500_000, second) == second, "ancien clic pris pour le nouveau");
        Check(ClickWatch.Earliest(second, second + 10, second) == second, "bouton vu après le message");
    }

    [DllImport("kernel32.dll")] private static extern bool GetProcessInformation(IntPtr process, int kind, ref Native.PROCESS_POWER_THROTTLING_STATE info, int size);
}
