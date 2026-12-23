using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Contrôle technique complet : carte graphique, processeur et alimentation, mémoire, disques, réseau, Windows, registre,
/// sécurité exigée par les anti-triches et stabilité des 30 derniers jours (journaux de Windows). Tout est lu sans rien
/// modifier ; les corrections proposées passent par une sauvegarde des valeurs d'origine et s'annulent d'un clic.
/// </summary>
public static partial class Checkup
{
    public const string CatScreen = "Affichage", CatGpu = "Carte graphique", CatCpu = "Processeur et alimentation", CatMemory = "Mémoire",
        CatDisks = "Disques", CatNetwork = "Réseau", CatWindows = "Windows", CatRegistry = "Registre", CatSecurity = "Sécurité et anti-triche",
        CatStability = "Stabilité (30 derniers jours)", CatLoad = "Températures et charge", CatRepair = "Sauvegarde et réparation";

    public static readonly string[] Categories = { CatScreen, CatGpu, CatCpu, CatMemory, CatLoad, CatDisks, CatNetwork, CatWindows, CatRepair, CatRegistry, CatSecurity, CatStability };

    // ───────────── Registre : lecture, corrections réversibles ─────────────
    private static RegistryKey Root(string hive) => RegistryKey.OpenBaseKey(hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);

    private static object? Reg(string hive, string key, string name)
    {
        try
        {
            using var root = Root(hive);
            using var k = root.OpenSubKey(key, false);
            return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch { return null; }
    }

    private static int? RegInt(string hive, string key, string name) => Reg(hive, key, name) switch
    {
        int i => i,
        long l => (int)l,
        string s when int.TryParse(s, out int v) => v,
        _ => null,
    };

    private static bool KeyExists(string hive, string key)
    {
        try { using var root = Root(hive); using var k = root.OpenSubKey(key, false); return k != null; }
        catch { return false; }
    }

    private const string FixPrefix = "controle-";

    /// <summary>Correction par le registre : valeurs d'origine sauvegardées avant l'écriture (annulables).</summary>
    private static Func<string> RegFix(string id, List<RegValue> values, string done, bool admin = false) => () =>
    {
        if (admin && !Admin.IsElevated) return "Ce réglage demande d'ouvrir AstraHub en administrateur.";
        try
        {
            RegTweaks.Apply(FixPrefix + id, values);
            Log.Info($"Contrôle : correction « {id} » ({string.Join(", ", values.Select(v => v.Key + "\\" + v.Name))})");
            return done;
        }
        catch (Exception e) { Log.Error("Contrôle / correction " + id, e); return "Windows a refusé le changement : " + e.Message; }
    };

    /// <summary>Ajoute « Annuler la correction » si AstraHub a corrigé ce point (valeurs d'origine gardées).</summary>
    private static CheckResult Undoable(CheckResult r, string id, bool admin = false)
    {
        bool applied;
        try { applied = RegTweaks.IsApplied(FixPrefix + id); } catch { applied = false; }
        if (!applied) return r;
        return r with
        {
            UndoLabel = "Annuler la correction",
            Undo = () =>
            {
                if (admin && !Admin.IsElevated) return "Annuler demande d'ouvrir AstraHub en administrateur.";
                try { RegTweaks.Restore(FixPrefix + id); Log.Info($"Contrôle : correction « {id} » annulée"); return "Valeurs d'origine remises."; }
                catch (Exception e) { return e.Message; }
            },
        };
    }

    /// <summary>Valeur d'une liste « Nom=valeur;Nom=valeur; » (préférences DirectX).</summary>
    public static string? Setting(string all, string name) =>
        all.Split(';').Select(p => p.Split('=', 2)).FirstOrDefault(p => p.Length == 2 && p[0].Trim() == name) is { } kv ? kv[1].Trim() : null;

    public static string MergeSetting(string all, string name, string value)
    {
        var parts = all.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => p.Split('=', 2)[0].Trim() != name).ToList();
        parts.Add($"{name}={value}");
        return string.Join(";", parts) + ";";
    }

    private static GpuAdapter? Dedicated(List<GpuAdapter> gpus) => gpus.Where(g => g.Real && !IsIntegrated(g)).OrderByDescending(g => g.Vram).FirstOrDefault();

    private static string Date(DateTime d) => d.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("fr-FR"));

    private static Func<string> Open(string uri, string done) => () =>
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); return done; }
        catch (Exception e) { return "Impossible d'ouvrir la page : " + e.Message; }
    };

    // ═════════════ Affichage ═════════════
    public static CheckResult WindowedGames()
    {
        const string id = "winopt", glyph = "\uE7F4", title = "Optimisations des jeux en fenêtre";
        string all = Reg("HKCU", @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings") as string ?? "";
        const string what = "Les jeux DirectX 10 / 11 en fenêtre ou en plein écran fenêtré passent au mode d'affichage moderne : latence plus basse, FreeSync / G-Sync et Auto HDR possibles hors plein écran.";
        const string where = "Paramètres > Système > Affichage > Graphiques > Modifier les paramètres graphiques par défaut (ou le mode Latency d'AstraHub).";
        return Setting(all, "SwapEffectUpgradeEnable") switch
        {
            "1" => new CheckResult(id, glyph, title, 0, "Activées", what),
            "0" => new CheckResult(id, glyph, title, 1, "Désactivées", what + " Elles ont été coupées : réactivez-les dans " + where),
            _ => new CheckResult(id, glyph, title, 0, "Réglage de Windows", what + " Ce réglage n'a jamais été changé : Windows décide. Pour les forcer : " + where),
        };
    }

    // ═════════════ Carte graphique ═════════════
    public static CheckResult GpuDriver(List<GpuAdapter> gpus, List<InstalledDriver> drivers, DateTime today)
    {
        const string id = "gpudriver", glyph = "\uE895", title = "Pilote de la carte graphique";
        var card = Dedicated(gpus) ?? gpus.FirstOrDefault(g => g.Real);
        if (card == null) return new CheckResult(id, glyph, title, -1, "—", "Aucune carte graphique AMD, NVIDIA ou Intel n'a été trouvée.");
        var gpuDrivers = drivers.Where(d => d.Category == "Carte graphique").ToList();
        var drv = gpuDrivers.FirstOrDefault(d => d.HardwareIds.Any(h => h.Contains($"VEN_{card.Vendor:X4}&DEV_{card.Device:X4}", StringComparison.OrdinalIgnoreCase)))
            ?? gpuDrivers.FirstOrDefault(d => d.Device.Contains(card.Name, StringComparison.OrdinalIgnoreCase) || card.Name.Contains(d.Device, StringComparison.OrdinalIgnoreCase));
        if (drv == null) return new CheckResult(id, glyph, title, -1, "—", $"La version du pilote de la carte {card.Name} n'a pas été trouvée.");
        string tool = card.Vendor switch { 0x1002 => "AMD Software: Adrenalin Edition", 0x10DE => "l'application NVIDIA", _ => "Intel Graphics Software" };
        if (drv.Date is not DateTime date)
            return new CheckResult(id, glyph, title, 0, drv.Version, $"{drv.Device} : pilote {drv.Version} ({drv.Provider}).");
        int months = (int)((today - date).TotalDays / 30.4);
        string text = $"{drv.Device} : pilote {drv.Version} du {Date(date)} ({drv.Provider}).";
        if (months >= 6)
            return new CheckResult(id, glyph, title, 1, $"{months} mois", text + $" Il a plus de {months} mois : les optimisations et correctifs des jeux récents arrivent par les pilotes. "
                + $"Mettez-le à jour avec {tool} (version recommandée, pas forcément la bêta).");
        return new CheckResult(id, glyph, title, 0, date.ToString("dd/MM/yyyy"), text + " Il est récent.");
    }

    public static CheckResult Hags(List<GpuAdapter> gpus)
    {
        const string id = "hags", glyph = "\uE950", title = "Planification matérielle du GPU";
        const string key = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
        int? mode = RegInt("HKLM", key, "HwSchMode");
        var card = Dedicated(gpus);
        bool frameGen = card is { Vendor: 0x10DE } && Regex.IsMatch(card.Name, @"RTX (40|50)\d\d", RegexOptions.IgnoreCase);
        const string what = "La carte graphique gère elle-même la file de ses images au lieu du processeur. Indispensable à la génération d'images DLSS 3 / 4 de NVIDIA ; ailleurs l'effet est faible, dans un sens ou dans l'autre.";
        if (mode == 2) return Undoable(new CheckResult(id, glyph, title, 0, "Activée", what), id, admin: true);
        if (mode == 1)
            return Undoable(new CheckResult(id, glyph, title, frameGen ? 1 : 0, "Désactivée",
                what + (frameGen ? $" Votre {card!.Name} en a besoin pour la génération d'images. Redémarrage nécessaire après le changement." : " Réglable dans Paramètres > Système > Affichage > Graphiques."),
                frameGen ? "Activer (redémarrage nécessaire)" : null,
                frameGen ? RegFix(id, new() { new RegValue("HKLM", key, "HwSchMode", 2) }, "Planification matérielle activée : redémarrez le PC pour qu'elle s'applique.", admin: true) : null), id, admin: true);
        return new CheckResult(id, glyph, title, 0, "Réglage de Windows", what + " Le réglage n'a jamais été changé : Windows et le pilote choisissent.");
    }

    public static CheckResult GpuPreference(List<GpuAdapter> gpus, IReadOnlyList<Game> games)
    {
        const string id = "gpupref", glyph = "\uE7FC", title = "Jeux sur la bonne carte graphique";
        const string key = @"Software\Microsoft\DirectX\UserGpuPreferences";
        var card = Dedicated(gpus);
        var igpu = gpus.FirstOrDefault(IsIntegrated);
        if (card == null || igpu == null)
            return new CheckResult(id, glyph, title, -1, "Un seul circuit graphique", "Ce point concerne les PC qui ont à la fois une carte graphique et le circuit graphique du processeur.");
        var bad = new List<(Game Game, string Data)>();
        int seen = 0;
        foreach (var g in games.Where(g => g.ExePath.Length > 0))
        {
            seen++;
            if (Reg("HKCU", key, g.ExePath) is string s && Setting(s, "GpuPreference") == "1") bad.Add((g, s));
        }
        if (bad.Count == 0)
            return Undoable(new CheckResult(id, glyph, title, 0, "En ordre", seen == 0 ? "Aucun jeu dans la bibliothèque à vérifier."
                : $"Aucun de vos {seen} jeux n'est forcé sur le circuit graphique du processeur ({igpu.Name}) dans les réglages de Windows."), id);
        var values = bad.Select(b => new RegValue("HKCU", key, b.Game.ExePath, MergeSetting(b.Data, "GpuPreference", "2"))).ToList();
        return Undoable(new CheckResult(id, glyph, title, 2, bad.Count == 1 ? "1 jeu mal réglé" : $"{bad.Count} jeux mal réglés",
            $"{string.Join(", ", bad.Select(b => b.Game.Name))} : réglé{(bad.Count > 1 ? "s" : "")} sur « Économie d'énergie » dans Paramètres > Affichage > Graphiques. "
            + $"Le jeu tourne alors sur {igpu.Name} au lieu de la carte {card.Name}, avec beaucoup moins d'images.",
            "Passer sur la carte graphique", RegFix(id, values, "Les jeux utiliseront la carte graphique au prochain lancement.")), id);
    }

    // ═════════════ Processeur et alimentation ═════════════
    private static readonly Guid SubNone = new("fea3413e-7e05-4911-9a71-700331f1c294"), Personality = new("245d8541-3943-4422-b025-13a784f679b7");
    private static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00"), ProcMax = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid OverlayEfficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");

    [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);

    private static string PlanName(Guid g)
    {
        var size = 0u;
        try
        {
            if (Native.PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref size) == 0 && size > 2)
            {
                var buf = new byte[size];
                if (Native.PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) == 0)
                    return Encoding.Unicode.GetString(buf).TrimEnd('\0');
            }
        }
        catch { }
        return "plan personnalisé";
    }

    public static CheckResult PowerPlanCheck(bool laptop, bool boostActive = false)
    {
        const string id = "power", glyph = "\uE7E8", title = "Plan d'alimentation";
        if (PowerPlan.GetActive() is not Guid plan) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné le plan d'alimentation actif.");
        Guid p = plan, s1 = SubNone, s2 = Personality, s3 = SubProcessor, s4 = ProcMax;
        uint personality = Native.PowerReadACValueIndex(IntPtr.Zero, ref p, ref s1, ref s2, out uint pv) == 0 ? pv : 2;
        uint? maxState = Native.PowerReadACValueIndex(IntPtr.Zero, ref p, ref s3, ref s4, out uint mv) == 0 ? mv : null;
        Guid overlay = Guid.Empty;
        try { PowerGetEffectiveOverlayScheme(out overlay); } catch { }
        string name = PlanName(plan);
        string boost = boostActive ? " (Super Boost actif : plan réglé par AstraHub le temps du jeu)" : "";
        if (personality == 0)
            return new CheckResult(id, glyph, title, laptop ? 1 : 2, "Économie d'énergie",
                $"Le plan « {name} » bride le processeur pour économiser l'énergie : moins d'images et des saccades. Le plan « Utilisation normale » laisse le processeur monter en fréquence quand un jeu en a besoin. "
                + "Les anciens plans restent dans Panneau de configuration > Options d'alimentation, pour revenir en arrière.",
                "Passer en « Utilisation normale »", () => PowerPlan.SetActive(Balanced) ? "Plan « Utilisation normale » activé." : "Windows a refusé le changement de plan.");
        if (maxState is < 100)
        {
            uint m = maxState.Value;
            return new CheckResult(id, glyph, title, 1, $"Processeur bridé à {m} %",
                $"Le plan « {name} » limite l'état maximal du processeur à {m} % : il ne monte jamais à sa pleine fréquence. Réglage d'origine de Windows : 100 % (Options d'alimentation > Modifier les paramètres avancés > Gestion de l'alimentation du processeur).",
                "Remettre 100 %", () =>
                {
                    Guid pp = plan, sp = SubProcessor, pm = ProcMax;
                    bool ok = Native.PowerWriteACValueIndex(IntPtr.Zero, ref pp, ref sp, ref pm, 100) == 0 && PowerPlan.SetActive(plan);
                    return ok ? "État maximal du processeur remis à 100 % (sur secteur)." : "Windows a refusé le changement.";
                });
        }
        if (overlay == OverlayEfficiency)
            return new CheckResult(id, glyph, title, 1, "Mode « efficacité »",
                $"Plan « {name} », mais le mode d'alimentation de Windows est sur « Meilleure efficacité énergétique » : le processeur est bridé. Choisissez « Équilibré » ou « Performances optimales » dans Paramètres > Système > Alimentation.",
                "Ouvrir les réglages d'alimentation", Open("ms-settings:powersleep", "Réglages d'alimentation ouverts."));
        return new CheckResult(id, glyph, title, 0, personality == 1 ? "Performances" : "Normal",
            $"Plan « {name} »{boost} : le processeur monte en fréquence dès qu'un jeu en a besoin{(maxState == 100 ? ", jusqu'à 100 %" : "")}.");
    }

    [DllImport("powrprof.dll")] private static extern int CallNtPowerInformation(int level, IntPtr input, int inLength, [Out] byte[] output, int outLength);

    public static CheckResult CpuLimit()
    {
        const string id = "cpufreq", glyph = "\uE945", title = "Fréquence du processeur";
        int n = Environment.ProcessorCount;
        var buf = new byte[n * 24];
        if (CallNtPowerInformation(11 /*ProcessorInformation*/, IntPtr.Zero, 0, buf, buf.Length) != 0)
            return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné la fréquence du processeur.");
        int max = 0, limit = int.MaxValue;
        for (int i = 0; i < n; i++)
        {
            int mx = BitConverter.ToInt32(buf, i * 24 + 4), lim = BitConverter.ToInt32(buf, i * 24 + 12);
            if (mx <= 0) continue;
            max = Math.Max(max, mx);
            if (lim > 0) limit = Math.Min(limit, lim);
        }
        if (max == 0) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné la fréquence du processeur.");
        if (limit == int.MaxValue || limit >= max * 0.97)
            return new CheckResult(id, glyph, title, 0, $"{max} MHz", $"Aucune limite imposée par Windows : le processeur atteint sa fréquence de base ({max} MHz) et la dépasse en boost quand il le peut.");
        return new CheckResult(id, glyph, title, 1, $"Limitée à {limit} MHz",
            $"Windows limite en ce moment le processeur à {limit} MHz sur {max} : état maximal réduit dans le plan d'alimentation, mode d'économie d'énergie, ou surchauffe (le processeur se protège). "
            + "Si le plan d'alimentation est normal, vérifiez le refroidissement (poussière, ventilateurs, pâte thermique).");
    }

    [DllImport("kernel32.dll")] private static extern int GetActiveProcessorCount(ushort group);

    public static CheckResult Cores(byte[]? smbios)
    {
        const string id = "cores", glyph = "\uE9F5", title = "Cœurs utilisés par Windows";
        int threads = 0, cores = 0;
        string cpu = "";
        if (smbios != null)
            foreach (var (type, d, s) in Structures(smbios))
            {
                if (type != 4 || d.Length < 0x26) continue;
                int c = d[0x23], t = d[0x25];
                if (c == 0xFF && d.Length >= 0x2C) c = BitConverter.ToUInt16(d, 0x2A);
                if (t == 0xFF && d.Length >= 0x30) t = BitConverter.ToUInt16(d, 0x2E);
                if (t == 0) continue;
                cores += c; threads += t;
                if (cpu.Length == 0 && d[0x10] > 0 && d[0x10] <= s.Length) cpu = s[d[0x10] - 1].Trim();
            }
        int active = GetActiveProcessorCount(0xFFFF);
        if (threads == 0) return new CheckResult(id, glyph, title, active > 0 ? 0 : -1, $"{active} threads", $"Windows utilise {active} cœurs logiques (le BIOS ne décrit pas le processeur).");
        if (active < threads)
            return new CheckResult(id, glyph, title, 2, $"{active} sur {threads}",
                $"Windows n'utilise que {active} cœurs logiques sur les {threads} du processeur{(cpu.Length > 0 ? $" ({cpu})" : "")}. Cause habituelle : l'option « Nombre de processeurs » cochée dans msconfig "
                + "(Démarrer > msconfig > Démarrer > Options avancées) : décochez-la et redémarrez. Sinon, vérifiez que le SMT / Hyper-Threading est activé dans le BIOS.");
        return new CheckResult(id, glyph, title, 0, $"{cores} cœurs / {threads} threads", $"Windows utilise tous les cœurs du processeur{(cpu.Length > 0 ? $" ({cpu})" : "")}.");
    }

    public static CheckResult Battery()
    {
        const string id = "battery", glyph = "\uE83F", title = "Alimentation du portable";
        if (!GetSystemPowerStatus(out var ps)) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné l'état de la batterie.");
        return ps.AcLine == 0
            ? new CheckResult(id, glyph, title, 1, "Sur batterie", "Sur batterie, le processeur et la carte graphique sont fortement bridés : branchez le chargeur pour jouer.")
            : new CheckResult(id, glyph, title, 0, "Sur secteur", "Le portable est branché : le processeur et la carte graphique peuvent donner toute leur puissance.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct CodeIntegrity { public int Length; public uint Options; }
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, ref CodeIntegrity info, int length, out int returned);

    public static CheckResult Vbs()
    {
        const string id = "vbs", glyph = "\uEA18", title = "Virtualisation de Windows";
        bool hypervisor = X86Base.IsSupported && (X86Base.CpuId(1, 0).Ecx & int.MinValue) != 0;
        var ci = new CodeIntegrity { Length = 8 };
        bool hvci = NtQuerySystemInformation(103 /*SystemCodeIntegrityInformation*/, ref ci, 8, out _) == 0 && (ci.Options & 0x400) != 0;
        if (hvci)
            return new CheckResult(id, glyph, title, 0, "Intégrité de la mémoire activée",
                "Protection de Windows qui isole le noyau grâce à la virtualisation : elle bloque les pilotes malveillants. Son coût en jeu est faible sur les processeurs récents, plus marqué sur les anciens. "
                + "Microsoft indique qu'on peut la couper pour jouer, au prix de cette protection : c'est votre choix, dans Sécurité Windows > Sécurité de l'appareil > Isolation du noyau. AstraHub n'y touche pas.",
                "Ouvrir l'isolation du noyau", Open("windowsdefender://coreisolation", "Sécurité Windows ouverte."));
        if (hypervisor)
            return new CheckResult(id, glyph, title, 0, "Hyperviseur actif",
                "Windows tourne au-dessus d'un hyperviseur (Hyper-V, WSL 2, bac à sable, plateforme de machine virtuelle ou sécurité basée sur la virtualisation). Coût faible en jeu ; certains anti-triches refusent toutefois de tourner dans une machine virtuelle.");
        return new CheckResult(id, glyph, title, 0, "Désactivée", "Aucune virtualisation active sous Windows : rien ne s'intercale entre le jeu et le processeur.");
    }

    // ═════════════ Mémoire ═════════════
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx { public int Length, Load; public long TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);
    [DllImport("kernel32.dll")] private static extern bool GetPhysicallyInstalledSystemMemory(out long kilobytes);

    private static MemoryStatusEx Mem()
    {
        var m = new MemoryStatusEx { Length = Marshal.SizeOf<MemoryStatusEx>() };
        GlobalMemoryStatusEx(ref m);
        return m;
    }

    public static CheckResult RamSize()
    {
        const string id = "ramsize", glyph = "\uE964", title = "Quantité de mémoire";
        var m = Mem();
        if (m.TotalPhys <= 0) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné la quantité de mémoire.");
        // Mémoire installée (les barrettes), pas celle laissée à Windows après la part du matériel.
        double gb = (GetPhysicallyInstalledSystemMemory(out long kb) && kb > 0 ? kb * 1024.0 : m.TotalPhys) / (1L << 30);
        int level = gb < 7.5 ? 2 : gb < 15 ? 1 : 0;
        var text = new StringBuilder($"{Math.Round(gb):0} Go de mémoire, {m.Load} % utilisés en ce moment.");
        if (level > 0) text.Append(" 16 Go sont le minimum conseillé pour les jeux récents, 32 Go pour jouer avec un navigateur, Discord et un logiciel de stream ouverts.");
        if (m.Load >= 70)
        {
            level = Math.Max(level, m.Load >= 85 ? 1 : 0);
            try
            {
                var top = Process.GetProcesses().Select(p => { using (p) try { return (p.ProcessName, p.WorkingSet64); } catch { return ("", 0L); } })
                    .Where(p => p.Item1.Length > 0 && p.Item1 != "Memory Compression").GroupBy(p => p.Item1)
                    .Select(g => (Name: g.Key, Bytes: g.Sum(x => x.Item2))).OrderByDescending(p => p.Bytes).Take(3).ToList();
                text.Append(" Les plus gourmands : " + string.Join(", ", top.Select(t => $"{t.Name} ({t.Bytes / (double)(1L << 30):0.0} Go)")) + ". Fermez ce qui ne sert pas avant de jouer.");
            }
            catch { }
        }
        return new CheckResult(id, glyph, title, level, $"{Math.Round(gb):0} Go", text.ToString());
    }

    public static CheckResult PageFile()
    {
        const string id = "pagefile", glyph = "\uE8B7", title = "Fichier d'échange";
        const string where = "Démarrer > « Afficher les paramètres système avancés » > Performances > Paramètres > Avancé > Mémoire virtuelle.";
        var m = Mem();
        long page = Math.Max(0, m.TotalPage - m.TotalPhys);
        var entries = (Reg("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles") as string[] ?? Array.Empty<string>())
            .Select(e => e.Trim()).Where(e => e.Length > 0).ToList();
        if (page < 256L << 20 && entries.Count == 0)
            return new CheckResult(id, glyph, title, 2, "Désactivé",
                "Il n'y a pas de fichier d'échange : un jeu qui dépasse la mémoire disponible plante au lieu de ralentir, et certains jeux refusent de démarrer. Remettez « Gestion automatique » : " + where);
        bool auto = entries.Count == 0 || entries.Any(e => e.StartsWith("?:") || Regex.IsMatch(e, @"\s0\s+0$"));
        if (auto) return new CheckResult(id, glyph, title, 0, "Géré par Windows", $"Taille actuelle : {Size(page)}, ajustée par Windows selon les besoins.");
        int maxMb = entries.Select(e => Regex.Match(e, @"\s(\d+)\s+(\d+)$")).Where(x => x.Success).Select(x => int.Parse(x.Groups[2].Value)).DefaultIfEmpty(0).Sum();
        if (maxMb > 0 && maxMb < 8192 && m.TotalPhys <= 33L << 30)
            return new CheckResult(id, glyph, title, 1, $"{maxMb} Mo fixes",
                $"Taille fixe de {maxMb} Mo au plus : avec les jeux récents, la mémoire peut manquer (plantages « mémoire insuffisante »). Préférez la gestion automatique : " + where);
        return new CheckResult(id, glyph, title, 0, "Taille fixe", $"Taille fixe choisie à la main ({string.Join(", ", entries)}), assez grande.");
    }

    // ═════════════ Disques ═════════════
    public static CheckResult GamesDisk(List<DiskInfo> disks, IReadOnlyList<Game> games)
    {
        const string id = "gamesdisk", glyph = "\uE7FC", title = "Jeux installés sur SSD";
        var withDir = games.Select(g => (Game: g, Dir: g.InstallDir.Length > 0 ? g.InstallDir : Path.GetDirectoryName(g.ExePath) ?? "")).Where(x => x.Dir.Length >= 2 && x.Dir[1] == ':').ToList();
        if (withDir.Count == 0) return new CheckResult(id, glyph, title, -1, "Aucun jeu", "Aucun jeu de la bibliothèque à vérifier.");
        var onHdd = withDir.Where(x => DiskOf(disks, x.Dir[..2]) is { IsSsd: false }).ToList();
        if (onHdd.Count == 0) return new CheckResult(id, glyph, title, 0, "Tous sur SSD", $"Vos {withDir.Count} jeux sont installés sur SSD.");
        return new CheckResult(id, glyph, title, 1, onHdd.Count == 1 ? "1 jeu sur disque dur" : $"{onHdd.Count} jeux sur disque dur",
            $"{string.Join(", ", onHdd.Take(8).Select(x => x.Game.Name))}{(onHdd.Count > 8 ? "…" : "")} : sur disque dur, les chargements sont longs et le jeu saccade quand il charge des données en pleine partie ; beaucoup de jeux récents exigent un SSD. "
            + "Déplacez-les sur un SSD (Steam : Propriétés > Fichiers installés > Déplacer le dossier d'installation).");
    }

    public static CheckResult Trim(List<DiskInfo> disks)
    {
        const string id = "trim", glyph = "\uEDA2", title = "TRIM des SSD";
        const string key = @"SYSTEM\CurrentControlSet\Control\FileSystem";
        if (!disks.Any(d => d.IsSsd)) return new CheckResult(id, glyph, title, -1, "Pas de SSD", "Ce point concerne les SSD.");
        const string what = "Windows signale aux SSD les données effacées (TRIM) : ils gardent leurs performances en écriture et s'usent moins.";
        if (RegInt("HKLM", key, "DisableDeleteNotification") == 1)
            return Undoable(new CheckResult(id, glyph, title, 1, "Désactivé", what + " Le TRIM a été coupé (DisableDeleteNotification = 1) : avec le temps, les écritures ralentissent.",
                "Réactiver le TRIM", RegFix(id, new() { new RegValue("HKLM", key, "DisableDeleteNotification", 0) }, "TRIM réactivé.", admin: true)), id, admin: true);
        return Undoable(new CheckResult(id, glyph, title, 0, "Activé", what), id, admin: true);
    }

    // ═════════════ Réseau ═════════════
    private static readonly Regex VirtualNic = new(@"virtual|hyper-v|vpn|tap-|tap |wireguard|tailscale|zerotier|vmware|virtualbox|loopback|bluetooth|wan miniport|npcap", RegexOptions.IgnoreCase);

    /// <summary>Carte réseau qui sort vers Internet (passerelle IPv4), sans les cartes virtuelles.</summary>
    public static (NetworkInterface Nic, IPAddress Gateway)? MainNic()
    {
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                     .OrderBy(n => VirtualNic.IsMatch(n.Description) || VirtualNic.IsMatch(n.Name) ? 1 : 0))
        {
            try
            {
                var gw = n.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
                if (gw != null) return (n, gw);
            }
            catch { }
        }
        return null;
    }

    public static CheckResult NetLink((NetworkInterface Nic, IPAddress Gateway)? main)
    {
        const string id = "netlink", glyph = "\uE839", title = "Liaison réseau";
        if (main is not { } m) return new CheckResult(id, glyph, title, -1, "Pas de connexion", "Aucune connexion réseau active vers un routeur.");
        long mbps = m.Nic.Speed / 1_000_000;
        bool wifi = m.Nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        if (wifi)
            return new CheckResult(id, glyph, title, 0, $"Wi-Fi {mbps} Mb/s",
                $"{m.Nic.Description} en Wi-Fi, liaison à {mbps} Mb/s. En Wi-Fi, la latence varie plus qu'avec un câble : pour les jeux en ligne compétitifs, un câble Ethernet donne un ping plus stable.");
        string speed = mbps >= 1000 ? $"{mbps / 1000.0:0.#} Gb/s" : $"{mbps} Mb/s";
        if (mbps > 0 && mbps < 1000)
            return new CheckResult(id, glyph, title, mbps <= 10 ? 2 : 1, $"Câble à {speed}",
                $"{m.Nic.Description} est connectée à {speed} au lieu de 1 Gb/s : souvent un câble abîmé ou de catégorie 5 (sans « e »), une prise mal enfoncée ou un vieux switch. Changez le câble (catégorie 5e ou 6) et vérifiez les prises.");
        return new CheckResult(id, glyph, title, 0, $"Câble {speed}", $"{m.Nic.Description} reliée par câble à {speed}.");
    }

    public static CheckResult Gateway((NetworkInterface Nic, IPAddress Gateway)? main)
    {
        const string id = "gateway", glyph = "\uE968", title = "Stabilité vers le routeur";
        if (main is not { } m) return new CheckResult(id, glyph, title, -1, "—", "Aucune connexion réseau active vers un routeur.");
        var times = new List<long>();
        int lost = 0;
        using (var ping = new Ping())
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    var r = ping.Send(m.Gateway, 1000);
                    if (r.Status == IPStatus.Success) times.Add(r.RoundtripTime); else lost++;
                }
                catch { lost++; }
                Thread.Sleep(40);
            }
        if (times.Count == 0)
            return new CheckResult(id, glyph, title, -1, "Pas de réponse", $"Le routeur ({m.Gateway}) ne répond pas au ping : certains le bloquent, ce point ne peut pas être mesuré.");
        double avg = times.Average(), worst = times.Max();
        double jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
        bool wifi = m.Nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        int level = lost >= 3 ? 2 : lost > 0 || (wifi ? avg > 10 || jitter > 15 : avg > 3 || jitter > 3) ? 1 : 0;
        string text = $"10 pings vers le routeur ({m.Gateway}) : moyenne {(avg < 1 ? "moins de 1" : avg.ToString("0.#"))} ms, pire {worst} ms, variation {jitter:0.#} ms, {lost} perdu{(lost > 1 ? "s" : "")}.";
        if (level > 0)
            text += wifi ? " Le Wi-Fi est instable ici : rapprochez-vous du routeur, passez sur la bande 5 GHz, ou mieux, branchez un câble."
                : " Sur un câble, le routeur devrait répondre en 1 à 2 ms sans perte : vérifiez le câble, le switch ou le routeur (redémarrage, mise à jour).";
        else text += " C'est stable : le ping en jeu dépend ensuite de la connexion Internet et du serveur.";
        return new CheckResult(id, glyph, title, level, avg < 1 ? "moins de 1 ms" : $"{avg:0.#} ms", text);
    }

    // ═════════════ Windows ═════════════
    public static CheckResult WindowsVersion(DateTime today)
    {
        const string id = "winver", glyph = "\uE770", title = "Version de Windows";
        const string key = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        if (!int.TryParse(Reg("HKLM", key, "CurrentBuildNumber") as string, out int build)) return new CheckResult(id, glyph, title, -1, "—", "Version de Windows illisible.");
        int ubr = RegInt("HKLM", key, "UBR") ?? 0;
        string display = Reg("HKLM", key, "DisplayVersion") as string ?? "";
        bool win11 = build >= 22000;
        string name = $"Windows {(win11 ? 11 : 10)}{(display.Length > 0 ? " " + display : "")} (build {build}.{ubr})";
        bool insider = KeyExists("HKLM", @"SOFTWARE\Microsoft\WindowsSelfHost\Applicability") && Reg("HKLM", @"SOFTWARE\Microsoft\WindowsSelfHost\Applicability", "BranchName") is string { Length: > 0 };
        // Fin des mises à jour de sécurité (éditions Famille et Professionnel).
        DateTime? end = build switch
        {
            < 19045 => new DateTime(2023, 6, 13),
            19045 => new DateTime(2025, 10, 14),
            22000 => new DateTime(2023, 10, 10),
            22621 => new DateTime(2024, 10, 8),
            22631 => new DateTime(2025, 11, 11),
            26100 => new DateTime(2026, 10, 13),
            26200 => new DateTime(2027, 10, 12),
            _ => null,
        };
        if (insider)
            return new CheckResult(id, glyph, title, 0, "Préversion Insider", $"{name}, version de test du programme Windows Insider : certains jeux ou anti-triches peuvent mal la supporter.");
        if (end is DateTime e && e < today)
            return new CheckResult(id, glyph, title, 1, win11 ? "Plus mise à jour" : "Windows 10 en fin de vie",
                $"{name} : plus de mises à jour de sécurité depuis le {Date(e)}{(win11 ? "" : " (sauf abonnement ESU)")}. Installez la dernière version par Windows Update : les pilotes et les jeux récents la visent.",
                "Ouvrir Windows Update", Open("ms-settings:windowsupdate", "Windows Update ouvert."));
        return new CheckResult(id, glyph, title, 0, win11 ? $"Windows 11 {display}" : $"Windows 10 {display}",
            name + (end is DateTime e2 ? $", mises à jour assurées jusqu'au {Date(e2)}." : ", version récente."));
    }

    public static CheckResult Restart()
    {
        const string id = "restart", glyph = "\uE777", title = "Redémarrage";
        bool cbs = KeyExists("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        bool wu = KeyExists("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        bool fast = RegInt("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled") == 1;
        string upText = up.TotalDays >= 1 ? $"{(int)up.TotalDays} jour{((int)up.TotalDays > 1 ? "s" : "")}" : $"{(int)up.TotalHours} h";
        string fastText = fast ? " Le démarrage rapide de Windows est actif : « Arrêter » ne repart pas de zéro, seul « Redémarrer » recharge les pilotes." : "";
        if (cbs || wu)
            return new CheckResult(id, glyph, title, 1, "Redémarrage en attente",
                "Une mise à jour de Windows attend un redémarrage pour se terminer : tant qu'il n'est pas fait, des pilotes ou des fichiers système sont à moitié remplacés." + fastText);
        if (up.TotalDays > 7)
            return new CheckResult(id, glyph, title, 1, $"Allumé depuis {upText}",
                $"Le PC tourne sans redémarrage depuis {upText} (veille comprise) : la mémoire se fragmente et des fuites de programmes s'accumulent. Un redémarrage de temps en temps garde Windows frais." + fastText);
        return new CheckResult(id, glyph, title, 0, $"Allumé depuis {upText}", "Aucune mise à jour n'attend de redémarrage." + fastText);
    }

    public static CheckResult GameMode()
    {
        const string id = "gamemode", glyph = "\uE7FC", title = "Mode Jeu de Windows";
        const string key = @"Software\Microsoft\GameBar";
        const string what = "Le mode Jeu donne la priorité au jeu au premier plan et empêche Windows Update d'installer des pilotes ou de redémarrer pendant la partie.";
        if (RegInt("HKCU", key, "AutoGameModeEnabled") == 0)
            return Undoable(new CheckResult(id, glyph, title, 1, "Désactivé", what + " Il est coupé.",
                "Activer le mode Jeu", RegFix(id, new() { new RegValue("HKCU", key, "AutoGameModeEnabled", 1) }, "Mode Jeu activé.")), id);
        return Undoable(new CheckResult(id, glyph, title, 0, "Activé", what), id);
    }

    public static CheckResult BackgroundRecording()
    {
        const string id = "gamedvr", glyph = "\uE714", title = "Enregistrement en continu";
        const string key = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
        bool capture = RegInt("HKCU", key, "AppCaptureEnabled") != 0;
        if (capture && RegInt("HKCU", key, "HistoricalCaptureEnabled") == 1)
            return Undoable(new CheckResult(id, glyph, title, 1, "Actif",
                "La Xbox Game Bar enregistre en permanence les dernières minutes de jeu (« Enregistrer ce qui s'est passé ») : la carte graphique encode la vidéo en continu, ce qui coûte quelques images et un peu de latence. Si vous ne vous en servez pas, coupez-le.",
                "Couper l'enregistrement continu", RegFix(id, new() { new RegValue("HKCU", key, "HistoricalCaptureEnabled", 0) }, "Enregistrement continu coupé.")), id);
        return Undoable(new CheckResult(id, glyph, title, 0, "Inactif", "La Xbox Game Bar n'enregistre pas en continu. Les captures à la demande (Win + Alt + R) restent possibles."), id);
    }

    public static CheckResult MouseAcceleration()
    {
        const string id = "mouse", glyph = "\uE962", title = "Accélération de la souris";
        var m = Screens.GetMouse();
        if (m == null) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné le réglage de la souris.");
        if (m[2] != 0)
            return new CheckResult(id, glyph, title, 1, "Activée",
                "« Améliorer la précision du pointeur » accélère le curseur selon la vitesse du geste : un même mouvement de souris ne donne pas toujours la même distance. Les jeux en entrée brute l'ignorent, mais pas les menus ni beaucoup de jeux. "
                + "Se réactive dans Paramètres > Bluetooth et appareils > Souris > Paramètres de souris supplémentaires.",
                "Désactiver l'accélération", () => Screens.SetMouse(new[] { 0, 0, 0 }) ? "Accélération de la souris désactivée." : "Windows a refusé le changement.");
        return new CheckResult(id, glyph, title, 0, "Désactivée", "Le curseur suit exactement la souris : même geste, même distance.");
    }

    // Programmes lancés avec Windows (registre Run et dossiers Démarrage), avec leur état dans le Gestionnaire des tâches.
    public record StartupEntry(string Name, string Command, string Hive, string Key, bool Enabled, string? Target, bool Broken);

    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupEntry> StartupEntries()
    {
        var list = new List<StartupEntry>();
        void FromRun(string hive, string key, string approved)
        {
            try
            {
                using var root = Root(hive);
                using var k = root.OpenSubKey(key, false);
                if (k == null) return;
                using var ok = root.OpenSubKey(Approved + approved, false);
                foreach (string name in k.GetValueNames())
                {
                    if (name.Length == 0 || k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string cmd) continue;
                    bool enabled = ok?.GetValue(name) is not byte[] b || b.Length == 0 || (b[0] & 1) == 0;
                    string? target = Target(cmd);
                    bool broken = target != null && Path.IsPathRooted(target) && !File.Exists(target);
                    list.Add(new StartupEntry(name, cmd, hive, key, enabled, target, broken));
                }
            }
            catch { }
        }
        FromRun("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "Run");
        FromRun("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run");
        FromRun("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32");
        void FromFolder(string dir, string hive)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                using var root = Root(hive);
                using var ok = root.OpenSubKey(Approved + "StartupFolder", false);
                foreach (string f in Directory.EnumerateFiles(dir).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                {
                    string name = Path.GetFileName(f);
                    bool enabled = ok?.GetValue(name) is not byte[] b || b.Length == 0 || (b[0] & 1) == 0;
                    list.Add(new StartupEntry(Path.GetFileNameWithoutExtension(f), f, hive, "", enabled, null, false));
                }
            }
            catch { }
        }
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "HKCU");
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "HKLM");
        return list;
    }

    /// <summary>Programme lancé par une ligne de commande (« "C:\…\x.exe" -arg » → C:\…\x.exe).</summary>
    public static string? Target(string command)
    {
        string c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.Length == 0) return null;
        if (c[0] == '"') { int end = c.IndexOf('"', 1); return end > 1 ? c[1..end] : null; }
        int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) return c[..(exe + 4)];
        return c.Split(' ')[0];
    }

    public static CheckResult Startup(List<StartupEntry> entries)
    {
        const string id = "startup", glyph = "\uE768", title = "Programmes au démarrage";
        var on = entries.Where(e => e.Enabled).Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string names = on.Count == 0 ? "aucun" : string.Join(", ", on.Take(14)) + (on.Count > 14 ? "…" : "");
        if (on.Count >= 15)
            return new CheckResult(id, glyph, title, 1, $"{on.Count} programmes",
                $"Lancés avec Windows : {names}. Chacun occupe de la mémoire, et certains le processeur ou le disque pendant les parties. "
                + "Désactivez ceux qui ne servent pas : Gestionnaire des tâches > Applications de démarrage (réversible au même endroit).");
        return new CheckResult(id, glyph, title, 0, $"{on.Count} programme{(on.Count > 1 ? "s" : "")}", $"Lancés avec Windows : {names}.");
    }

    private static readonly (string Name, string[] Exes)[] OverlayApps =
    {
        ("Discord", new[] { "discord" }), ("MSI Afterburner", new[] { "msiafterburner" }), ("RivaTuner", new[] { "rtss" }),
        ("NVIDIA (incrustation)", new[] { "nvidia overlay" }), ("Overwolf", new[] { "overwolf" }), ("Medal", new[] { "medal" }),
        ("Xbox Game Bar", new[] { "gamebar" }), ("SteelSeries GG", new[] { "steelseriesgg" }), ("Razer Cortex", new[] { "razercortex" }),
        ("FPS Monitor", new[] { "fpsmonitor" }), ("Outplayed", new[] { "outplayed" }), ("OBS (capture de jeu)", new[] { "obs64" }),
    };

    public static CheckResult Overlays(IEnumerable<string> processNames)
    {
        const string id = "overlays", glyph = "\uE7F4", title = "Logiciels incrustés dans les jeux";
        var running = new HashSet<string>(processNames.Select(n => n.ToLowerInvariant()));
        var found = OverlayApps.Where(o => o.Exes.Any(running.Contains)).Select(o => o.Name).ToList();
        if (found.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucun", "Aucun logiciel connu pour s'incruster dans les jeux n'est ouvert en ce moment (hors incrustations de Steam et du pilote graphique).");
        string list = string.Join(", ", found);
        if (found.Count >= 3)
            return new CheckResult(id, glyph, title, 1, $"{found.Count} ouverts",
                $"Ouverts en ce moment : {list}. Plusieurs incrustations en même temps se gênent souvent : plantages au lancement, saccades, conflits avec l'anti-triche. Gardez-en une ou deux et coupez l'incrustation des autres dans leurs réglages.");
        return new CheckResult(id, glyph, title, 0, $"{found.Count} ouvert{(found.Count > 1 ? "s" : "")}", $"Ouverts en ce moment : {list}. En cas de plantage au lancement d'un jeu, essayez sans leur incrustation.");
    }

    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_DevNode_Status(out int status, out int problem, int devInst, int flags);
    private static readonly Guid DeviceProps = new("a45c254e-df1c-4efd-8020-67d146a850e0");

    private static string DevName(int dev, string id)
    {
        foreach (uint pid in new uint[] { 14, 2 })   // FriendlyName, DeviceDesc
        {
            var key = new DevPropKey { Fmt = DeviceProps, Pid = pid };
            int size = 0;
            CM_Get_DevNode_PropertyW(dev, ref key, out _, null, ref size, 0);
            if (size <= 2) continue;
            var buf = new byte[size];
            if (CM_Get_DevNode_PropertyW(dev, ref key, out _, buf, ref size, 0) == 0)
            {
                string s = Encoding.Unicode.GetString(buf, 0, size).TrimEnd('\0').Trim();
                if (s.Length > 0) return s;
            }
        }
        return id;
    }

    public static string ProblemText(int code) => code switch
    {
        1 => "mal configuré",
        3 => "pilote endommagé ou mémoire insuffisante",
        10 => "ne démarre pas",
        12 => "manque de ressources",
        14 => "redémarrage nécessaire",
        18 => "pilote à réinstaller",
        19 => "réglages du registre endommagés",
        24 => "absent ou mal installé",
        28 => "aucun pilote installé",
        31 => "ne fonctionne pas correctement",
        32 => "pilote désactivé",
        37 => "pilote refusé au démarrage",
        39 => "pilote manquant ou endommagé",
        43 => "arrêté après une erreur signalée",
        48 => "pilote bloqué (incompatible)",
        52 => "pilote sans signature valide",
        _ => $"erreur {code}",
    };

    public static CheckResult Devices()
    {
        const string id = "devices", glyph = "\uE772", title = "Périphériques et pilotes";
        if (CM_Get_Device_ID_List_SizeW(out int len, null, 0x100 /*présents*/) != 0 || len <= 0)
            return new CheckResult(id, glyph, title, -1, "—", "La liste des périphériques n'a pas pu être lue.");
        var buf = new char[len];
        if (CM_Get_Device_ID_ListW(null, buf, len, 0x100) != 0) return new CheckResult(id, glyph, title, -1, "—", "La liste des périphériques n'a pas pu être lue.");
        var errors = new List<string>();
        var soft = new List<string>();
        var disabled = new List<string>();
        bool noDriver = false;
        int total = 0;
        foreach (string dev in new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (CM_Locate_DevNodeW(out int node, dev, 0) != 0) continue;
            total++;
            if (CM_Get_DevNode_Status(out int status, out int problem, node, 0) != 0 || (status & 0x400) == 0 || problem == 0) continue;
            string name = DevName(node, dev);
            if (problem == 22) disabled.Add(name);
            else if (problem != 45)
            {
                // Composants logiciels (créés par un programme, sans matériel derrière) : moins graves qu'un vrai périphérique.
                bool software = dev.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) || dev.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase);
                (software ? soft : errors).Add($"{name} : {ProblemText(problem)} (code {problem})");
                if (problem == 28 && !software) noDriver = true;
            }
        }
        string off = disabled.Count > 0 ? $" Désactivés à la main : {string.Join(", ", disabled.Distinct().Take(6))}." : "";
        if (errors.Count + soft.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucune erreur", $"Les {total} périphériques présents fonctionnent." + off);
        var lines = new List<string>(errors.Distinct().Take(10));
        if (soft.Count > 0)
            lines.Add("Composants virtuels installés par un programme (manette virtuelle, VPN, logiciel de capture…) : " + string.Join(" ; ", soft.Distinct().Take(6))
                + ". Mettez à jour ou réinstallez le programme qui les a installés, ou désinstallez-le s'il ne sert plus.");
        if (errors.Count > 0)
            lines.Add("Pour les périphériques : installez ou réinstallez le pilote (site du fabricant, ou Gestionnaire de périphériques > clic droit > Mettre à jour le pilote)."
                + (noDriver ? " « Aucun pilote » sur un composant de la carte mère : installez les pilotes du chipset." : ""));
        int n = errors.Count + soft.Count;
        return new CheckResult(id, glyph, title, errors.Count > 0 ? 2 : 1, n == 1 ? "1 en erreur" : $"{n} en erreur", string.Join("\n", lines) + off);
    }

    // ═════════════ Registre ═════════════
    /// <summary>
    /// Valeurs souvent changées par les outils et guides d'« optimisation » : l'effet réel est indiqué honnêtement. Seules les
    /// valeurs nuisibles peuvent être remises comme Windows les prévoit (sauvegarde gardée, annulable).
    /// </summary>
    public static CheckResult Tweaks()
    {
        const string id = "tweaks", glyph = "\uE943", title = "Réglages modifiés par des outils d'optimisation";
        var items = new List<(int Level, string Text)>();
        var fixes = new List<RegValue>();
        const string gd = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
        if (RegInt("HKLM", gd, "TdrLevel") == 0)
        {
            items.Add((2, "TdrLevel = 0 : Windows ne relance plus le pilote graphique quand il ne répond plus. Le PC se fige au lieu de récupérer en quelques secondes."));
            fixes.Add(new RegValue("HKLM", gd, "TdrLevel", RegDelete.Value));
        }
        if (RegInt("HKLM", gd, "TdrDelay") is int td and > 10)
            items.Add((0, $"TdrDelay = {td} s (2 s d'origine) : Windows attend plus longtemps avant de relancer un pilote graphique bloqué. Réglé pour le calcul ou le rendu 3D ; sans effet sur les images."));
        const string mm = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
        if (RegInt("HKLM", mm, "LargeSystemCache") == 1)
        {
            items.Add((1, "LargeSystemCache = 1 : réglage pour serveurs, Windows privilégie le cache des fichiers sur la mémoire des programmes. Les jeux manquent de mémoire plus tôt."));
            fixes.Add(new RegValue("HKLM", mm, "LargeSystemCache", 0));
        }
        if (RegInt("HKLM", mm, "DisablePagingExecutive") == 1)
            items.Add((0, "DisablePagingExecutive = 1 : le noyau reste toujours en mémoire. Ancien réglage sans effet mesurable aujourd'hui."));
        if (RegInt("HKLM", mm, "ClearPageFileAtShutdown") == 1)
            items.Add((0, "ClearPageFileAtShutdown = 1 : le fichier d'échange est effacé à chaque arrêt (sécurité). L'arrêt du PC est plus long."));
        if (RegInt("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation") is int sep and not (2 or 0x26))
            items.Add((0, $"Win32PrioritySeparation = 0x{sep:X} (2 d'origine) : répartition du temps processeur entre programmes modifiée. L'effet en jeu est faible et discuté."));
        const string mp = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        if (RegInt("HKLM", mp, "SystemResponsiveness") is int sr and not 20)
            items.Add((0, $"SystemResponsiveness = {sr} (20 d'origine) : part du processeur réservée aux tâches de fond par le planificateur multimédia. Effet en jeu faible."));
        if (RegInt("HKLM", mp, "NetworkThrottlingIndex") is int nt and not 10)
            items.Add((0, $"NetworkThrottlingIndex = {(nt == -1 ? "désactivé" : nt.ToString())} (10 d'origine) : limite réseau pendant la lecture de médias. Sans effet mesurable sur le ping des jeux."));
        if (RegInt("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests") == 1)
            items.Add((0, "GlobalTimerResolutionRequests = 1 : la précision d'horloge demandée par un programme vaut pour tout le système (ancien comportement). Consommation un peu plus haute, effet en jeu discuté."));
        if (RegInt("HKLM", @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff") == 1)
            items.Add((0, "PowerThrottlingOff = 1 : Windows ne bride plus les programmes en arrière-plan. Consommation plus élevée, sans effet sur le jeu au premier plan."));
        const string mou = @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", kbd = @"SYSTEM\CurrentControlSet\Services\kbdclass\Parameters";
        if (RegInt("HKLM", mou, "MouseDataQueueSize") is int mq and < 50)
        {
            items.Add((1, $"MouseDataQueueSize = {mq} (100 d'origine) : file des mouvements de souris réduite. Trop petite, des mouvements se perdent avec une souris rapide (1000 Hz et plus)."));
            fixes.Add(new RegValue("HKLM", mou, "MouseDataQueueSize", RegDelete.Value));
        }
        if (RegInt("HKLM", kbd, "KeyboardDataQueueSize") is int kq and < 50)
        {
            items.Add((1, $"KeyboardDataQueueSize = {kq} (100 d'origine) : file du clavier réduite. Trop petite, des touches peuvent se perdre quand on en appuie beaucoup à la fois."));
            fixes.Add(new RegValue("HKLM", kbd, "KeyboardDataQueueSize", RegDelete.Value));
        }
        if (UsePlatformClock() == true)
            items.Add((1, "useplatformclock = Oui (démarrage de Windows) : l'horloge HPET est imposée à Windows, ce qui coûte souvent des images sur les PC récents. "
                + "Pour revenir au choix de Windows : Terminal en administrateur, « bcdedit /deletevalue useplatformclock », puis redémarrer. AstraHub ne modifie pas le démarrage de Windows."));
        if (items.Count == 0)
            return Undoable(new CheckResult(id, glyph, title, 0, "Valeurs de Windows",
                "Aucune des valeurs changées habituellement par les outils d'« optimisation » n'a été touchée : relance du pilote graphique (TDR), cache système, priorités, planificateur multimédia, "
                + "files du clavier et de la souris, horloge de démarrage (HPET)."), id, admin: true);
        int level = items.Max(i => i.Level);
        string detail = "Valeurs différentes de celles de Windows (souvent laissées par un outil ou un guide d'optimisation) :\n• " + string.Join("\n• ", items.OrderByDescending(i => i.Level).Select(i => i.Text));
        if (fixes.Count > 0) detail += "\nLe bouton ne remet que les valeurs nuisibles ; les autres restent telles quelles. Redémarrage conseillé ensuite.";
        return Undoable(new CheckResult(id, glyph, title, level, level == 0 ? (items.Count == 1 ? "1 changée, sans gravité" : $"{items.Count} changées, sans gravité") : items.Count == 1 ? "1 valeur modifiée" : $"{items.Count} valeurs modifiées", detail,
            fixes.Count > 0 ? "Remettre les valeurs nuisibles" : null,
            fixes.Count > 0 ? RegFix(id, fixes, "Valeurs de Windows remises : redémarrez le PC pour qu'elles s'appliquent.", admin: true) : null), id, admin: true);
    }

    /// <summary>Option de démarrage « useplatformclock » de l'entrée par défaut (base BCD, lecture en administrateur), ou null.</summary>
    public static bool? UsePlatformClock()
    {
        try
        {
            using var objects = Registry.LocalMachine.OpenSubKey(@"BCD00000000\Objects", false);
            if (objects == null) return null;
            using var bootMgr = objects.OpenSubKey(@"{9dea862c-5cdd-4e70-acc1-f32b344d4795}\Elements\23000003", false);
            if (bootMgr?.GetValue("Element") is not string entry) return null;
            using var element = objects.OpenSubKey($@"{entry}\Elements\26000092", false);
            return element?.GetValue("Element") is byte[] { Length: > 0 } b && b[0] != 0;
        }
        catch { return null; }
    }

    public static CheckResult StartupBroken(List<StartupEntry> entries)
    {
        const string id = "startupbroken", glyph = "\uE943", title = "Démarrage : programmes disparus";
        var broken = entries.Where(e => e.Broken && e.Key.Length > 0).ToList();
        if (broken.Count == 0)
            return Undoable(new CheckResult(id, glyph, title, 0, "Aucun", "Chaque programme inscrit au démarrage dans le registre existe bien sur le disque."), id, admin: true);
        bool admin = broken.Any(b => b.Hive == "HKLM");
        return Undoable(new CheckResult(id, glyph, title, 1, broken.Count == 1 ? "1 entrée" : $"{broken.Count} entrées",
            "Ces entrées du registre lancent au démarrage un programme qui n'existe plus (reste d'une désinstallation) ; Windows échoue en silence à chaque démarrage :\n"
            + string.Join("\n", broken.Select(b => $"• {b.Name} → {b.Target}")),
            "Retirer ces entrées", RegFix(id, broken.Select(b => new RegValue(b.Hive, b.Key, b.Name, RegDelete.Value)).ToList(), "Entrées retirées (elles peuvent être remises avec « Annuler »).", admin)), id, admin);
    }

    private static readonly HashSet<string> OsModes = new(StringComparer.OrdinalIgnoreCase)
        { "WIN95", "WIN98", "NT4SP5", "WIN2000", "WINXPSP2", "WINXPSP3", "VISTARTM", "VISTASP1", "VISTASP2", "WIN7RTM", "WIN8RTM", "WIN81RTM", "256COLOR", "16BITCOLOR", "640X480" };

    public static CheckResult Compat(IReadOnlyList<Game> games)
    {
        const string id = "compat", glyph = "\uE943", title = "Modes de compatibilité des jeux";
        const string key = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        var dirs = games.Select(g => g.InstallDir.Length > 0 ? g.InstallDir : Path.GetDirectoryName(g.ExePath) ?? "").Where(d => d.Length > 3).ToList();
        var lines = new List<string>();
        var info = new List<string>();
        var fixes = new List<RegValue>();
        bool hklmBad = false;
        foreach (string hive in new[] { "HKCU", "HKLM" })
        {
            try
            {
                using var root = Root(hive);
                using var k = root.OpenSubKey(key, false);
                if (k == null) continue;
                foreach (string exe in k.GetValueNames())
                {
                    var game = games.FirstOrDefault(g => g.ExePath.Equals(exe, StringComparison.OrdinalIgnoreCase));
                    string? gameName = game?.Name ?? (dirs.Any(d => ProcessUtil.IsUnder(exe, d)) ? Path.GetFileName(exe) : null);
                    if (gameName == null || k.GetValue(exe) is not string data) continue;
                    var tokens = data.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                    var bad = tokens.Where(OsModes.Contains).ToList();
                    if (tokens.Any(t => t.Equals("RUNASADMIN", StringComparison.OrdinalIgnoreCase))) info.Add($"{gameName} : lancé en administrateur");
                    if (tokens.Any(t => t.Equals("DISABLEDXMAXIMIZEDWINDOWEDMODE", StringComparison.OrdinalIgnoreCase))) info.Add($"{gameName} : optimisations plein écran désactivées");
                    if (bad.Count == 0) continue;
                    lines.Add($"{gameName} : {string.Join(", ", bad.Select(Mode))}");
                    var rest = tokens.Where(t => !OsModes.Contains(t)).ToList();
                    object value = rest.All(t => t is "~" or "$") ? RegDelete.Value : string.Join(" ", rest);
                    fixes.Add(new RegValue(hive, key, exe, value));
                    if (hive == "HKLM") hklmBad = true;
                }
            }
            catch { }
        }
        string extra = info.Count > 0 ? "\nAutres réglages de compatibilité (sans souci en général) : " + string.Join(" ; ", info.Distinct()) + "." : "";
        if (lines.Count == 0)
            return Undoable(new CheckResult(id, glyph, title, 0, "Aucun", "Aucun de vos jeux n'est lancé en mode de compatibilité avec un ancien Windows." + extra), id, admin: true);
        return Undoable(new CheckResult(id, glyph, title, 1, lines.Count == 1 ? "1 jeu" : $"{lines.Count} jeux",
            "Ces jeux sont lancés en mode de compatibilité (clic droit > Propriétés > Compatibilité) : Windows leur ment sur sa version ou réduit les couleurs, ce qui provoque souvent plantages et pertes d'images avec les jeux récents.\n"
            + string.Join("\n", lines.Select(l => "• " + l)) + extra,
            "Retirer ces modes", RegFix(id, fixes, "Modes de compatibilité retirés.", hklmBad)), id, hklmBad);

        static string Mode(string t) => t.ToUpperInvariant() switch
        {
            "WIN7RTM" => "Windows 7", "WIN8RTM" => "Windows 8", "WIN81RTM" => "Windows 8.1", "VISTARTM" or "VISTASP1" or "VISTASP2" => "Windows Vista",
            "WINXPSP2" or "WINXPSP3" => "Windows XP", "WIN2000" => "Windows 2000", "WIN98" => "Windows 98", "WIN95" => "Windows 95", "NT4SP5" => "Windows NT 4",
            "256COLOR" => "256 couleurs", "16BITCOLOR" => "couleurs 16 bits", "640X480" => "640 × 480", _ => t,
        };
    }

    public static CheckResult Ifeo(IReadOnlyList<Game> games)
    {
        const string id = "ifeo", glyph = "\uE943", title = "Redirections de programmes";
        var gameExes = new HashSet<string>(games.Where(g => g.ExePath.Length > 0).Select(g => Path.GetFileName(g.ExePath)), StringComparer.OrdinalIgnoreCase);
        var hijack = new List<string>();
        var other = new List<string>();
        var priority = new List<(int Level, string Text)>();
        foreach (string key in new[] { @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options", @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options" })
        {
            try
            {
                using var root = Root("HKLM");
                using var k = root.OpenSubKey(key, false);
                if (k == null) continue;
                foreach (string exe in k.GetSubKeyNames())
                {
                    using var sub = k.OpenSubKey(exe, false);
                    if (sub == null) continue;
                    if (sub.GetValue("Debugger") is string dbg && dbg.Trim().Length > 0)
                        (gameExes.Contains(exe) ? hijack : other).Add($"{exe} → {dbg.Trim()}");
                    if (gameExes.Contains(exe))
                    {
                        using var perf = sub.OpenSubKey("PerfOptions", false);
                        if (perf?.GetValue("CpuPriorityClass") is int cls)
                            priority.Add(cls is 1 or 5 ? (1, $"{exe} : priorité processeur forcée à « {(cls == 1 ? "Inactive" : "Inférieure à la normale")} »") : (0, $"{exe} : priorité processeur forcée ({cls switch { 3 => "Haute", 6 => "Supérieure à la normale", 2 => "Normale", 4 => "Temps réel", _ => cls.ToString() }})"));
                    }
                }
            }
            catch { }
        }
        var lines = new List<string>();
        int level = 0;
        if (hijack.Count > 0)
        {
            level = 2;
            lines.Add("À chaque lancement de ces jeux, Windows lance un autre programme à la place (clé « Debugger » d'Image File Execution Options) : " + string.Join(" ; ", hijack)
                + ". C'est la marque d'un ancien outil ou d'un logiciel malveillant : faites analyser le PC, puis supprimez la clé dans l'éditeur du registre.");
        }
        if (priority.Count > 0)
        {
            level = Math.Max(level, priority.Max(p => p.Level));
            lines.Add("Priorités forcées dans le registre : " + string.Join(" ; ", priority.Select(p => p.Text)) + ".");
        }
        if (other.Count > 0)
            lines.Add("Autres redirections (souvent voulues, par exemple le Gestionnaire des tâches remplacé par Process Explorer) : " + string.Join(" ; ", other.Take(6)) + ".");
        if (lines.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucune", "Aucun programme n'est redirigé ou forcé en priorité par le registre (Image File Execution Options).");
        return new CheckResult(id, glyph, title, level, level == 2 ? "Jeu redirigé" : hijack.Count + priority.Count > 0 ? "À vérifier" : "Rien sur les jeux", string.Join("\n", lines));
    }

    public static CheckResult AppInit(bool? secureBoot)
    {
        const string id = "appinit", glyph = "\uE943", title = "DLL imposées à tous les programmes";
        var found = new List<string>();
        foreach (string key in new[] { @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows", @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows" })
            if (RegInt("HKLM", key, "LoadAppInit_DLLs") == 1 && Reg("HKLM", key, "AppInit_DLLs") is string dlls && dlls.Trim().Length > 0)
                found.Add(dlls.Trim());
        if (found.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucune", "Aucune DLL n'est injectée de force dans chaque programme (AppInit_DLLs).");
        string text = $"Une DLL est injectée dans chaque programme qui affiche une fenêtre, jeux compris : {string.Join(" ; ", found)}. C'est la marque de vieux utilitaires ou de logiciels indésirables, et les anti-triches la refusent souvent.";
        if (secureBoot == true)
            return new CheckResult(id, glyph, title, 0, "Ignorée (Secure Boot)", text + " Secure Boot est actif : Windows ne la charge pas.");
        return new CheckResult(id, glyph, title, 2, "DLL injectée", text + " Désinstallez le logiciel concerné, ou videz la valeur AppInit_DLLs dans l'éditeur du registre.");
    }

    // ═════════════ Sécurité et anti-triche ═════════════
    [DllImport("kernel32.dll")] private static extern bool GetFirmwareType(out int type);

    public static bool? SecureBootOn() => Reg("HKLM", @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") is int v ? v == 1 : null;

    public static CheckResult SecureBoot(bool? on)
    {
        const string id = "secureboot", glyph = "\uE72E", title = "Secure Boot";
        const string games = "Plusieurs jeux en ligne l'exigent pour leur anti-triche (par exemple Battlefield 6, les derniers Call of Duty, Valorant sous Windows 11).";
        bool uefi = !GetFirmwareType(out int fw) || fw == 2;
        if (!uefi)
            return new CheckResult(id, glyph, title, 1, "BIOS ancien (CSM)",
                "Windows démarre en mode BIOS ancien : Secure Boot est impossible. " + games + " Passer en UEFI demande de convertir le disque (outil mbr2gpt de Windows) puis de changer le mode du BIOS : à faire avec un guide, après une sauvegarde.");
        if (on == true) return new CheckResult(id, glyph, title, 0, "Activé", "Secure Boot vérifie que rien ne s'est glissé dans le démarrage de Windows. " + games);
        return new CheckResult(id, glyph, title, 1, "Désactivé", games + " Il s'active dans le BIOS (menu Boot ou Sécurité > Secure Boot, type d'OS « Windows UEFI »). AstraHub ne touche jamais au BIOS.");
    }

    [StructLayout(LayoutKind.Sequential)] private struct TpmInfo { public uint StructVersion, TpmVersion, InterfaceType, ImpRevision; }
    [DllImport("tbs.dll")] private static extern uint Tbsi_GetDeviceInfo(uint size, ref TpmInfo info);

    public static CheckResult Tpm()
    {
        const string id = "tpm", glyph = "\uE72E", title = "Puce de sécurité TPM";
        var info = new TpmInfo { StructVersion = 1 };
        uint r;
        try { r = Tbsi_GetDeviceInfo(16, ref info); } catch { return new CheckResult(id, glyph, title, -1, "—", "Le service TPM de Windows n'a pas répondu."); }
        const string why = "Windows 11 et certains anti-triches (Valorant, les derniers Call of Duty…) exigent un TPM 2.0.";
        const string how = " Sur les processeurs récents il est intégré : activez fTPM (AMD) ou PTT (Intel) dans le BIOS.";
        if (r != 0) return new CheckResult(id, glyph, title, 1, "Absent", "Aucun TPM actif. " + why + how);
        if (info.TpmVersion < 2) return new CheckResult(id, glyph, title, 1, "TPM 1.2", "Le TPM est en version 1.2. " + why + how);
        return new CheckResult(id, glyph, title, 0, "TPM 2.0", "Le TPM 2.0 est actif. " + why);
    }

    public static CheckResult Bios(byte[]? smbios, DateTime today)
    {
        const string id = "bios", glyph = "\uE950", title = "BIOS de la carte mère";
        if (smbios == null) return new CheckResult(id, glyph, title, -1, "—", "Le BIOS ne s'est pas décrit (SMBIOS).");
        string vendor = "", version = "", dateText = "", board = "";
        foreach (var (type, d, s) in Structures(smbios))
        {
            string Str(int o) => o < d.Length && d[o] > 0 && d[o] <= s.Length ? s[d[o] - 1].Trim() : "";
            if (type == 0 && version.Length == 0) { vendor = Str(0x04); version = Str(0x05); dateText = Str(0x08); }
            if (type == 2 && board.Length == 0) board = $"{Str(0x04)} {Str(0x05)}".Trim();
        }
        if (version.Length == 0) return new CheckResult(id, glyph, title, -1, "—", "Le BIOS ne s'est pas décrit (SMBIOS).");
        string head = (board.Length > 0 ? board + " : " : "") + $"BIOS {vendor} {version}".Trim();
        if (!DateTime.TryParseExact(dateText, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return new CheckResult(id, glyph, title, 0, version, head + ".");
        double years = (today - date).TotalDays / 365.25;
        string text = $"{head}, du {Date(date)}.";
        if (years >= 2)
            text += $" Il a plus de {(int)years} ans : les mises à jour du BIOS corrigent souvent la stabilité de la mémoire (EXPO / XMP) et la prise en charge des processeurs. "
                + "Mettez-le à jour seulement en cas de souci, avec l'outil du fabricant de la carte mère et en suivant sa notice. AstraHub ne touche jamais au BIOS.";
        return new CheckResult(id, glyph, title, 0, date.ToString("dd/MM/yyyy"), text);
    }

    // ═════════════ Stabilité (journaux de Windows) ═════════════
    /// <summary>Événements utiles des 30 derniers jours : ceux du diagnostic des plantages, plus arrêts brutaux et écrans bleus.</summary>
    public static List<SysEvent> StabilityEvents(DateTime from, DateTime to)
    {
        var list = CrashDiag.Read(from, to);
        string t0 = from.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), t1 = to.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        CrashDiag.Query(list, "System", "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power' or @Name='Microsoft-Windows-WER-SystemErrorReporting' or @Name='BugCheck' or @Name='EventLog'] "
            + $"and (EventID=41 or EventID=1001 or EventID=6008) and TimeCreated[@SystemTime>='{t0}' and @SystemTime<='{t1}']]]");
        CrashDiag.Query(list, "System", "*[System[Provider[@Name='Service Control Manager'] and (EventID=7031 or EventID=7034) "
            + $"and TimeCreated[@SystemTime>='{t0}' and @SystemTime<='{t1}']]]");
        return list.OrderBy(e => e.Time).ToList();
    }

    public static string BugCheckText(uint code) => code switch
    {
        0x124 => "erreur matérielle (processeur ou mémoire, souvent un overclocking ou un undervolting instable)",
        0x101 => "un cœur du processeur ne répond plus (overclocking ou undervolting instable)",
        0x116 or 0x117 or 0x119 or 0x10E => "pilote graphique",
        0x1A => "gestion de la mémoire (EXPO / XMP instable ou barrette défaillante)",
        0x50 => "accès mémoire invalide (mémoire vive ou pilote)",
        0x0A or 0xD1 => "pilote fautif",
        0x3B or 0x1E or 0x7E or 0x1000007E or 0x8E or 0x1000008E => "exception dans un pilote ou le noyau",
        0x133 => "pilote ou SSD bloqué (DPC_WATCHDOG)",
        0x9F => "pilote qui ne gère pas la veille",
        0xEF => "processus essentiel de Windows arrêté (disque ou fichiers système)",
        0x139 => "corruption détectée par le noyau (pilote ou mémoire)",
        0x19 or 0xC2 => "corruption mémoire par un pilote",
        0x7F => "matériel ou overclocking instable",
        0x7A or 0x77 => "lecture du disque impossible",
        0x154 => "erreur du stockage",
        _ => "",
    };

    public static CheckResult SystemCrashes(List<SysEvent> events)
    {
        const string id = "bsod", glyph = "\uE7BA", title = "Écrans bleus et arrêts brutaux";
        var bsods = new List<(DateTime When, uint Code)>();
        foreach (var e in events.Where(e => e.Id == 1001 && e.Provider is "Microsoft-Windows-WER-SystemErrorReporting" or "BugCheck"))
            if (Regex.Match(string.Join(" ", e.Props), @"0x([0-9a-fA-F]{8})") is { Success: true } m)
                bsods.Add((e.Time, uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber)));
        var power = events.Where(e => e.Id == 41 && e.Provider == "Microsoft-Windows-Kernel-Power").ToList();
        var cuts = power.Where(e => (e.Props.ElementAtOrDefault(0) ?? "0") == "0").ToList();
        int button = cuts.Count(e => e.Props.ElementAtOrDefault(6) is string b && b != "0" && b.Length > 0);
        if (bsods.Count == 0 && cuts.Count == 0)
            return new CheckResult(id, glyph, title, 0, "Aucun", "Aucun écran bleu ni arrêt brutal ces 30 derniers jours.");
        var lines = new List<string>();
        foreach (var g in bsods.GroupBy(b => b.Code).OrderByDescending(g => g.Count()))
        {
            string why = BugCheckText(g.Key);
            lines.Add($"• Écran bleu 0x{g.Key:X} × {g.Count()} (dernier le {g.Max(x => x.When):dd/MM à HH:mm}){(why.Length > 0 ? " : " + why : "")}");
        }
        if (cuts.Count > 0)
            lines.Add($"• Arrêt brutal sans écran bleu × {cuts.Count} (dernier le {cuts.Max(c => c.Time):dd/MM à HH:mm}){(button > 0 ? $", dont {button} avec le bouton d'alimentation maintenu" : "")} : "
                + "coupure de courant, PC figé redémarré à la main, ou alimentation qui décroche sous la charge d'un jeu.");
        int level = bsods.Count > 0 || cuts.Count - button >= 2 ? 2 : 1;
        bool hardware = bsods.Any(b => b.Code is 0x124 or 0x101 or 0x7F or 0x1A or 0x50);
        string advice = bsods.Count > 0
            ? hardware ? "Si un overclocking, un undervolting (Curve Optimizer) ou EXPO / XMP est actif, essayez sans pour voir si cela cesse ; sinon, testez la mémoire et mettez à jour le BIOS."
                : "Mettez à jour les pilotes (carte graphique, chipset, Wi-Fi / Bluetooth) et le BIOS ; si un overclocking ou un undervolting est actif, essayez sans."
            : "";
        if (cuts.Count - button > 0) advice += (advice.Length > 0 ? " " : "") + "Si les arrêts brutaux arrivent en jeu, regardez l'alimentation (puissance suffisante, câbles bien branchés) et les températures.";
        return new CheckResult(id, glyph, title, level, $"{bsods.Count + cuts.Count} en 30 jours", string.Join("\n", lines) + "\n" + advice);
    }

    /// <summary>Événements regroupés en incidents (une relance du pilote produit plusieurs entrées à la même minute).</summary>
    private static List<DateTime> Incidents(IEnumerable<DateTime> times, TimeSpan gap)
    {
        var list = new List<DateTime>();
        foreach (var t in times.OrderBy(t => t))
            if (list.Count == 0 || t - list[^1] > gap) list.Add(t);
        return list;
    }

    public static CheckResult GpuResets(List<SysEvent> events)
    {
        const string id = "tdr", glyph = "\uE7F4", title = "Pilote graphique relancé";
        var times = events.Where(e => (e.Provider == "Display" && e.Id == 4101) || (e.Provider == "nvlddmkm" && e.Id is 13 or 153)
            || (e.Provider == "Windows Error Reporting" && e.Id == 1001 && e.Props.ElementAtOrDefault(2) == "LiveKernelEvent" && (e.Props.ElementAtOrDefault(5) ?? "").Trim().ToLowerInvariant() is "141" or "117"))
            .Select(e => e.Time);
        var incidents = Incidents(times, TimeSpan.FromMinutes(2));
        if (incidents.Count == 0) return new CheckResult(id, glyph, title, 0, "Jamais", "Le pilote graphique n'a jamais dû être relancé par Windows ces 30 derniers jours.");
        return new CheckResult(id, glyph, title, incidents.Count >= 3 ? 2 : 1, incidents.Count == 1 ? "1 fois" : $"{incidents.Count} fois",
            $"La carte graphique a cessé de répondre et Windows a relancé son pilote {incidents.Count} fois ces 30 derniers jours (le jeu se fige, l'écran clignote ou le jeu plante) : "
            + string.Join(", ", incidents.GroupBy(t => t.Date).Select(g => g.Count() == 1 ? g.First().ToString("dd/MM à HH:mm") : $"{g.Key:dd/MM} ({g.Count()} fois)")) + ".\n"
            + "Causes les plus fréquentes : overclocking ou undervolting de la carte (Adrenalin, MSI Afterburner : revenez aux réglages d'usine pour tester), pilote à réinstaller proprement, "
            + "câbles PCIe d'alimentation mal branchés ou alimentation trop juste, température trop haute.");
    }

    public static CheckResult Whea(List<SysEvent> events)
    {
        const string id = "whea", glyph = "\uE9D9", title = "Erreurs matérielles (WHEA)";
        var w = events.Where(e => e.Provider == "Microsoft-Windows-WHEA-Logger").ToList();
        if (w.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucune", "Le processeur, la mémoire et les liaisons PCIe n'ont signalé aucune erreur matérielle ces 30 derniers jours.");
        var fatal = w.Where(e => e.Id is 1 or 18 or 20).ToList();
        var pcie = w.Where(e => e.Id == 17).ToList();
        var cpu = w.Where(e => e.Id == 19).ToList();
        var mem = w.Where(e => e.Id == 47).ToList();
        var lines = new List<string>();
        if (fatal.Count > 0) lines.Add($"• {fatal.Count} erreur{(fatal.Count > 1 ? "s" : "")} fatale{(fatal.Count > 1 ? "s" : "")} (le PC a dû s'arrêter), dernière le {fatal.Max(e => e.Time):dd/MM à HH:mm}");
        if (cpu.Count > 0) lines.Add($"• {cpu.Count} erreur{(cpu.Count > 1 ? "s" : "")} corrigée{(cpu.Count > 1 ? "s" : "")} du processeur : très souvent un undervolting (Curve Optimizer), un PBO ou un EXPO / XMP trop poussé");
        if (pcie.Count > 0) lines.Add($"• {pcie.Count} erreur{(pcie.Count > 1 ? "s" : "")} corrigée{(pcie.Count > 1 ? "s" : "")} sur une liaison PCIe : rallonge (riser), carte ou SSD mal enfoncé ; forcer la génération PCIe un cran plus bas dans le BIOS règle souvent le problème");
        if (mem.Count > 0) lines.Add($"• {mem.Count} erreur{(mem.Count > 1 ? "s" : "")} corrigée{(mem.Count > 1 ? "s" : "")} de la mémoire : EXPO / XMP instable ou barrette fatiguée");
        int other = w.Count - fatal.Count - pcie.Count - cpu.Count - mem.Count;
        if (other > 0) lines.Add($"• {other} autre{(other > 1 ? "s" : "")} signalement{(other > 1 ? "s" : "")} matériel{(other > 1 ? "s" : "")}");
        return new CheckResult(id, glyph, title, fatal.Count > 0 ? 2 : 1, $"{w.Count} en 30 jours",
            "Windows a enregistré des erreurs matérielles :\n" + string.Join("\n", lines) + "\nUne erreur corrigée n'arrête pas le PC, mais elle annonce souvent des plantages : revenez aux réglages d'usine pour tester.");
    }

    public static CheckResult DiskErrors(List<SysEvent> events)
    {
        const string id = "diskerr", glyph = "\uEDA2", title = "Erreurs de disque";
        var bad = events.Where(e => (e.Provider == "disk" && e.Id == 7) || (e.Provider == "Ntfs" && e.Id == 55)).ToList();
        var warn = events.Where(e => (e.Provider == "disk" && e.Id is 51 or 153) || (e.Provider is "stornvme" or "storahci" && e.Id is 11 or 129)).ToList();
        if (bad.Count + warn.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucune", "Aucune erreur de lecture ou d'écriture des disques ces 30 derniers jours.");
        var lines = new List<string>();
        if (bad.Count > 0) lines.Add($"• {bad.Count} erreur{(bad.Count > 1 ? "s" : "")} grave{(bad.Count > 1 ? "s" : "")} (secteur illisible ou système de fichiers endommagé), dernière le {bad.Max(e => e.Time):dd/MM à HH:mm}");
        if (warn.Count > 0) lines.Add($"• {warn.Count} lecture{(warn.Count > 1 ? "s" : "")} ou écriture{(warn.Count > 1 ? "s" : "")} réessayée{(warn.Count > 1 ? "s" : "")} ou contrôleur relancé, dernière le {warn.Max(e => e.Time):dd/MM à HH:mm}");
        return new CheckResult(id, glyph, title, bad.Count > 0 ? 2 : 1, $"{bad.Count + warn.Count} en 30 jours",
            string.Join("\n", lines) + "\nSauvegardez ce qui compte. Sur un disque SATA, changez le câble ; puis lancez une vérification (clic droit sur le disque > Propriétés > Outils > Vérifier). Voir aussi « Santé des disques ».");
    }

    public static CheckResult GameCrashes(List<SysEvent> events, IReadOnlyList<Game> games)
    {
        const string id = "gamecrash", glyph = "\uE7FC", title = "Plantages de jeux";
        if (games.Count == 0) return new CheckResult(id, glyph, title, -1, "Aucun jeu", "Aucun jeu de la bibliothèque à vérifier.");
        var found = new Dictionary<string, (int Crashes, int Hangs, Dictionary<string, int> Modules)>();
        foreach (var e in events.Where(e => e.Provider is "Application Error" or "Application Hang" && e.Id is 1000 or 1002))
        {
            string name = e.Props.ElementAtOrDefault(0) ?? "";
            string path = e.Id == 1000 ? e.Props.ElementAtOrDefault(10) ?? "" : e.Props.ElementAtOrDefault(5) ?? "";
            var g = games.FirstOrDefault(g => CrashDiag.Matches(path, name, new List<string> { g.InstallDir.Length > 0 ? g.InstallDir : Path.GetDirectoryName(g.ExePath) ?? "" },
                new List<string> { Path.GetFileName(g.ExePath) }));
            if (g == null) continue;
            var cur = found.TryGetValue(g.Name, out var known) ? known : (Crashes: 0, Hangs: 0, Modules: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
            if (e.Id == 1000)
            {
                cur.Crashes++;
                string module = e.Props.ElementAtOrDefault(3) ?? "";
                if (module.Length > 0) cur.Modules[module] = cur.Modules.GetValueOrDefault(module) + 1;
            }
            else cur.Hangs++;
            found[g.Name] = cur;
        }
        if (found.Count == 0) return new CheckResult(id, glyph, title, 0, "Aucun", "Aucun de vos jeux n'a planté ni cessé de répondre ces 30 derniers jours.");
        var lines = found.OrderByDescending(f => f.Value.Crashes + f.Value.Hangs).Select(f =>
        {
            var parts = new List<string>();
            if (f.Value.Crashes > 0) parts.Add($"{f.Value.Crashes} plantage{(f.Value.Crashes > 1 ? "s" : "")}" + (f.Value.Modules.Count > 0 ? $" (le plus souvent dans {f.Value.Modules.MaxBy(m => m.Value).Key})" : ""));
            if (f.Value.Hangs > 0) parts.Add($"{f.Value.Hangs} fois figé");
            return $"• {f.Key} : {string.Join(", ", parts)}";
        });
        int total = found.Sum(f => f.Value.Crashes + f.Value.Hangs);
        return new CheckResult(id, glyph, title, found.Any(f => f.Value.Crashes + f.Value.Hangs >= 2) ? 1 : 0, $"{total} en 30 jours",
            string.Join("\n", lines) + "\nLa page de chaque jeu donne la cause probable du dernier plantage. Un module du jeu : vérifiez ses fichiers depuis son lanceur ; un module d'un autre logiciel (overlay, pilote) : mettez-le à jour ou coupez-le.");
    }
}
