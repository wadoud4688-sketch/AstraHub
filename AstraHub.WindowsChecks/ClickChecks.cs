using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

internal static class ClickChecks
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    internal static void Verify()
    {
        // Un éclair de 128 pixels au centre d'une image noire, réduit et relu par la vraie carte graphique.
        var shots = ScreenWatch.SelfCheck(2560, 1440, 128, 200);
        Check(shots.Count == 3, $"Images comparées : {shots.Count}");
        Check(shots[0].Cells.Max() == 0 && shots[2].Cells.Max() == 0, "Une image identique est vue comme différente");
        int lit = shots[1].Cells.Count(c => c == 255);
        Check(shots[1].Cells.Length == 60 * 33 && lit is >= 16 and <= 25 && shots[1].Cells.Count(c => c > 0) <= 25, $"Éclair de 4 × 4 pavés mal vu : {lit}");
        Check(shots.Select(s => s.Time).SequenceEqual([2L, 3, 4]), "Ordre des images");
        var small = ScreenWatch.SelfCheck(1920, 1080, 48, 255);
        Check(small[1].Cells.Count(c => c > ClickLatency.Floor * 2) >= ClickLatency.Least, $"Petit éclair invisible : {small[1].Cells.Max()}");
        VerifyWords();
        // L'écoute de la souris s'ouvre et se ferme proprement, plusieurs fois de suite.
        for (int i = 0; i < 3; i++) { using var mouse = new ClickWatch(); Check(mouse.Error.Length == 0, mouse.Error); }
        Console.WriteLine($"Du clic à l'écran : éclair vu sur {lit} pavés, petit éclair sur {small[1].Cells.Count(c => c > 0)}, souris écoutée puis rendue.");
    }

    internal static ClickTest Sample(double ms, bool generated, bool latency, double hours, double fps = 122) => new()
    {
        Method = ClickTest.Current, Key = "pc:demo", Game = "Cyberpunk 2077", Date = new DateTime(2026, 12, 24, 14, 0, 0).AddHours(hours), Ms = ms, Margin = 2, Clicks = 20,
        Fps = fps, UsualMs = 8.6, Latency = latency, FrameGen = generated ? "dans le jeu (FSR4)" : "", Settings = "a",
    };

    static void VerifyWords()
    {
        ClickTest with = Sample(27.4, true, true, 0), without = Sample(16.2, false, true, 1, 74), again = Sample(16.9, false, true, 2, 74);
        var all = new List<ClickTest> { with, without, again };
        Check(ClickTester.Compare(with, [with]).StartsWith("Refaites le test sans"), "Premier test avec génération d'images : pas de conseil");
        Check(ClickTester.Compare(with, all).StartsWith("10,5 ms de plus") && ClickTester.Compare(with, all).Contains("sans la génération d'images"), ClickTester.Compare(with, all));
        string gain = ClickTester.Compare(without, all);
        Check(gain.StartsWith("11,2 ms de moins") && gain.Contains("avec la génération d'images") && gain.Contains("48 FPS de moins"), gain);
        Check(ClickTester.Compare(again, [without, again]).StartsWith("Pas d'écart sûr"), ClickTester.Compare(again, [without, again]));
        Check(ClickTester.Compare(without, [without]) == "", "Comparaison sans autre test");
        Check(ClickTester.Latest([.. all, new ClickTest { Key = "pc:demo", Ms = 110, Date = again.Date.AddDays(1) }], 6).SequenceEqual([again, with]), "Un test de l'ancienne méthode est encore montré");
        Check(ClickTester.Latest(all, 6).SequenceEqual([again, with]), "Un seul résultat par état attendu");
        Check(ClickTester.Sentence(with).Contains("n'en voit que 8,6"), ClickTester.Sentence(with));
        with.FrameGen = "AFMF du pilote";
        Check(ClickTester.Sentence(with).Contains("AFMF"), "Images du pilote non signalées");
        Check(ClickTester.Why(0, 0, 0, 0, 0, 0).StartsWith("Aucun clic"), "Aucun clic non expliqué");
        Check(ClickTester.Why(2, 12, 0, 9, 1, 0).Contains("L'image bougeait"), "Image agitée non expliquée");
        Check(ClickTester.Why(2, 12, 9, 0, 1, 0).Contains("La souris bougeait"), "Souris bougée non expliquée");
    }

    /// <summary>Capture du vrai écran, en lecture seule : durées et comptes seulement.</summary>
    internal static int Live(int seconds)
    {
        string screen = Screens.ActiveDevices().First();
        using var watch = new ScreenWatch(screen);
        if (watch.Error.Length > 0) { Console.WriteLine("Capture : " + watch.Error); return 1; }
        var seen = new List<(ClickLatency.Shot Shot, long At)>();
        watch.Seen += s => { lock (seen) seen.Add((s, Stopwatch.GetTimestamp())); };
        using var mouse = new ClickWatch();
        int clicks = 0, moves = 0;
        mouse.Clicked += (_, _) => clicks++;
        mouse.Moved += (_, _) => moves++;
        var cpu = Process.GetCurrentProcess().TotalProcessorTime;
        long allocated = GC.GetTotalAllocatedBytes();
        watch.Start();
        Thread.Sleep(seconds * 1000);
        double used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds;
        allocated = GC.GetTotalAllocatedBytes() - allocated;
        var timing = new Timing { Size = (uint)Marshal.SizeOf<Timing>() };
        DwmGetCompositionTimingInfo(IntPtr.Zero, ref timing);
        lock (seen)
        {
            double Ms(long t) => t * 1000.0 / Stopwatch.Frequency;
            Console.WriteLine($"{screen} : {seen.Count} images en {seconds} s, regroupées {seen.Count(s => s.Shot.Merged > 1)}, erreur « {watch.Error} », souris « {mouse.Error} » {clicks} clics, {moves} mouvements");
            Console.WriteLine($"Coût : {used / seconds / 10:0.00} % d'un cœur, {allocated / 1024.0 / seconds:0} Ko/s");
            if (seen.Count < 3) return 0;
            var delays = seen.Select(s => Ms(s.At - s.Shot.Time)).Order().ToList();
            Console.WriteLine($"Reçue après l'heure de Windows : médiane {delays[delays.Count / 2]:0.00} ms, max {delays[^1]:0.00} ms");
            double period = Ms((long)timing.RefreshPeriod);
            var phase = seen.Select(s => { double p = Ms(s.Shot.Time - (long)timing.VBlank) % period; return p < 0 ? p + period : p; }).Order().ToList();
            Console.WriteLine($"Balayage de l'écran {period:0.000} ms ; heure des images dans le balayage : {phase[phase.Count / 10]:0.00} / {phase[phase.Count / 2]:0.00} / {phase[phase.Count * 9 / 10]:0.00} ms");
            Console.WriteLine($"Pavés qui changent par image : {seen.Average(s => s.Shot.Cells.Count(c => c > ClickLatency.Floor)):0.0} sur {seen[0].Shot.Cells.Length}");
        }
        return 0;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmGetCompositionTimingInfo(IntPtr window, ref Timing info);
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Timing
    {
        public uint Size, RateN, RateD;
        public ulong RefreshPeriod;
        public uint ComposeN, ComposeD;
        public ulong VBlank;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public byte[] Rest;
    }
}
