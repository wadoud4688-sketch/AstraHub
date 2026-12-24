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
        Check(!LatencyService.Replaces(all, "Bst_PFEnable"), "Radeon Boost choisi pour un jeu retiré sans Latency intelligent");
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
