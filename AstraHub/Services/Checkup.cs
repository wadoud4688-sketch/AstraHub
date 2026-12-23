using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Point du contrôle technique. Level : 0 en ordre, 1 à revoir, 2 problème, -1 non vérifiable ou sans objet.
/// Fix / Apply : correction proposée (réglage de Windows uniquement), appliquée seulement sur un clic.
/// </summary>
public record CheckResult(string Id, string Glyph, string Title, int Level, string Value, string Detail, string? Fix = null, Func<string>? Apply = null)
{
    /// <summary>Famille du point (voir <see cref="Checkup.Categories"/>).</summary>
    public string Category { get; init; } = "";
    /// <summary>Annulation d'une correction faite par AstraHub (valeurs d'origine gardées).</summary>
    public string? UndoLabel { get; init; }
    public Func<string>? Undo { get; init; }
}

/// <summary>Carte graphique vue par DXGI.</summary>
public record GpuAdapter(string Name, int Vendor, int Device, long Vram, uint LuidLow, int LuidHigh, bool Software)
{
    /// <summary>Carte d'AMD, NVIDIA ou Intel (pas un écran virtuel ni le rendu logiciel de Windows).</summary>
    public bool Real => !Software && Vendor is 0x1002 or 0x10DE or 0x8086;
}

/// <summary>Barrette de mémoire d'après le SMBIOS (structure de type 17). Vitesses en MT/s.</summary>
public record MemModule(string Locator, string Bank, int Type, long SizeMB, int Speed, int Configured, string Maker, string Part);

/// <summary>
/// Contrôle technique du PC, en lecture seule : écrans branchés sur la bonne prise, fréquence d'affichage, mémoire à sa
/// vitesse prévue (EXPO / XMP), carte graphique sur toutes ses lignes PCIe, santé des disques. Rien n'est modifié ici ;
/// seule la fréquence d'affichage peut être corrigée, sur demande, par le réglage normal de Windows.
/// </summary>
public static partial class Checkup
{
    /// <summary>Contrôle complet, famille par famille ; <paramref name="games"/> : jeux de la bibliothèque ; <paramref name="cpuTemp"/> :
    /// température du processeur lue par le module AMD (null si indisponible, <paramref name="cpuStatus"/> dit pourquoi) ;
    /// <paramref name="playing"/> : jeu en cours d'après le journal de jeu (vide sinon).</summary>
    public static List<CheckResult> Run(IReadOnlyList<Game>? games = null, bool boostActive = false, double? cpuTemp = null, string cpuStatus = "", string playing = "")
    {
        games ??= Array.Empty<Game>();
        var list = new List<CheckResult>();
        List<GpuAdapter> gpus = new();
        List<HdrDisplay> screens = new();
        List<DiskInfo> disks = new();
        byte[]? smbios = null;
        var today = DateTime.Today;
        var now = DateTime.Now;
        try { gpus = Adapters(); } catch (Exception e) { Log.Error("Contrôle / cartes graphiques", e); }
        try { screens = HdrDisplays.List(); } catch (Exception e) { Log.Error("Contrôle / écrans", e); }
        try { smbios = ReadSmbios(); } catch (Exception e) { Log.Error("Contrôle / SMBIOS", e); }
        try { disks = Disks.Read(); } catch (Exception e) { Log.Error("Contrôle / disques", e); }
        bool laptop = IsLaptop(smbios);
        // Lectures lentes en parallèle : journaux de Windows (30 jours), réseau, heure, charge, mises à jour, place récupérable, démarrages.
        var main = Safe(MainNic);
        var eventsTask = Task.Run(() => StabilityEvents(now.AddDays(-30), now));
        var gatewayTask = Task.Run(() => Gateway(main));
        var internetTask = Task.Run(ProbeInternet);
        var clockTask = Task.Run(() => ClockOffset());
        var loadTask = Task.Run(() => SampleLoad());
        var updatesTask = Task.Run(() => UpdateHistory());
        var reclaimTask = Task.Run(ReclaimableSpace);
        var bootTask = Task.Run(BootTimes);
        var drivers = Safe(DriverService.Installed) ?? new();
        var startup = Safe(StartupEntries) ?? new();
        var processes = Safe(() => System.Diagnostics.Process.GetProcesses().Select(p => { using (p) try { return p.ProcessName; } catch { return ""; } }).ToList()) ?? new();
        var programs = Safe(InstalledPrograms) ?? new();
        var native = Safe(HdrDisplays.PreferredModes) ?? new();
        bool? secureBoot = Safe(SecureBootOn);
        var gameExes = games.Select(g => Path.GetFileName(g.ExePath)).Where(n => !string.IsNullOrEmpty(n)).ToList();
        bool gameRunning = playing.Length > 0;
        bool hasWifi = Safe(() => System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Any(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211));
        bool onWifi = main?.Nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211;

        void Add(string category, string id, string glyph, string title, Func<CheckResult> check)
        {
            CheckResult r;
            try { r = check(); }
            catch (Exception e)
            {
                Log.Error("Contrôle / " + title, e);
                r = new CheckResult(id, glyph, title, -1, "—", "Ce point n'a pas pu être lu sur ce PC.");
            }
            list.Add(r with { Category = category });
        }
        Add(CatScreen, "cable", "\uE7F4", "Écran branché sur la carte graphique", () => Cable(gpus, screens, laptop));
        Add(CatScreen, "hz", "\uE7F8", "Fréquence d'affichage", () => Refresh(gpus, screens));
        Add(CatScreen, "native", "\uE7F4", "Définition de l'écran", () => Resolution(gpus, screens, native));
        Add(CatScreen, "winopt", "\uE7F4", "Optimisations des jeux en fenêtre", WindowedGames);
        Add(CatGpu, "pcie", "\uE950", "Carte graphique sur toutes ses lignes", () => Pcie(gpus));
        Add(CatGpu, "gpudriver", "\uE895", "Pilote de la carte graphique", () => GpuDriver(gpus, drivers, today));
        Add(CatGpu, "hags", "\uE950", "Planification matérielle du GPU", () => Hags(gpus));
        Add(CatGpu, "gpupref", "\uE7FC", "Jeux sur la bonne carte graphique", () => GpuPreference(gpus, games));
        Add(CatCpu, "power", "\uE7E8", "Plan d'alimentation", () => PowerPlanCheck(laptop, boostActive));
        Add(CatCpu, "cpufreq", "\uE945", "Fréquence du processeur", CpuLimit);
        Add(CatCpu, "cores", "\uE9F5", "Cœurs utilisés par Windows", () => Cores(smbios));
        if (laptop) Add(CatCpu, "battery", "\uE83F", "Alimentation du portable", Battery);
        if (laptop) Add(CatCpu, "batteryhealth", "\uE83F", "Usure de la batterie", () => BatteryHealth(BatteryCapacities()));
        Add(CatCpu, "vbs", "\uEA18", "Virtualisation de Windows", Vbs);
        Add(CatMemory, "ram", "\uE964", "Mémoire à sa vitesse prévue", () => Memory(smbios == null ? new() : ParseMemory(smbios), laptop, Cpu()));
        Add(CatMemory, "ramsize", "\uE964", "Quantité de mémoire", RamSize);
        Add(CatMemory, "commit", "\uE964", "Mémoire réservée par les programmes", Commit);
        Add(CatMemory, "pagefile", "\uE8B7", "Fichier d'échange", PageFile);
        Add(CatLoad, "temps", "\uE706", "Températures", () => Temperatures(cpuTemp, cpuStatus, GpuTemps(), disks, gameRunning));
        Add(CatLoad, "hogs", "\uE9D2", "Programmes gourmands en ce moment", () => Hogs(loadTask.Result, gameRunning ? gameExes : new List<string>(), Mem().TotalPhys));
        Add(CatDisks, "disks", "\uEDA2", "Santé des disques", () => DisksCheck(disks));
        Add(CatDisks, "fsdirty", "\uEDA2", "Système de fichiers", () => FileSystem(DirtyVolumes()));
        Add(CatDisks, "reclaim", "\uE74D", "Place récupérable", () => Reclaim(reclaimTask.Result, disks));
        Add(CatDisks, "gamesdisk", "\uE7FC", "Jeux installés sur SSD", () => GamesDisk(disks, games));
        Add(CatDisks, "trim", "\uEDA2", "TRIM des SSD", () => Trim(disks));
        Add(CatDisks, "defrag", "\uE8B7", "Optimisation planifiée des disques", DiskOptimization);
        Add(CatNetwork, "netlink", "\uE839", "Liaison réseau", () => NetLink(main));
        if (onWifi) Add(CatNetwork, "wifi", "\uE701", "Signal Wi-Fi", () => WifiSignal(Wifi()));
        Add(CatNetwork, "gateway", "\uE968", "Stabilité vers le routeur", () => gatewayTask.Result);
        Add(CatNetwork, "internet", "\uE774", "Accès à Internet", () => Internet(internetTask.Result));
        Add(CatNetwork, "proxy", "\uE774", "Proxy de Windows", Proxy);
        Add(CatNetwork, "hosts", "\uE943", "Fichier hosts", () => Hosts(Safe(() => File.ReadAllText(Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")))));
        Add(CatWindows, "winver", "\uE770", "Version de Windows", () => WindowsVersion(today));
        Add(CatWindows, "updates", "\uE895", "Mises à jour de Windows", () => WindowsUpdates(updatesTask.Result, now, UpdatesPausedUntil()));
        Add(CatWindows, "activation", "\uE8D7", "Activation de Windows", Activation);
        Add(CatWindows, "restart", "\uE777", "Redémarrage", Restart);
        Add(CatWindows, "boot", "\uE7E8", "Durée du démarrage", () => BootDuration(bootTask.Result));
        Add(CatWindows, "clock", "\uE823", "Heure de Windows", () => Clock(clockTask.Result));
        Add(CatWindows, "services", "\uE713", "Services indispensables de Windows", () => Services(hasWifi));
        Add(CatWindows, "sound", "\uE767", "Son", Sound);
        Add(CatWindows, "devices", "\uE772", "Périphériques et pilotes", Devices);
        Add(CatWindows, "startup", "\uE768", "Programmes au démarrage", () => Startup(startup));
        Add(CatWindows, "overlays", "\uE7F4", "Logiciels incrustés dans les jeux", () => Overlays(processes));
        Add(CatWindows, "gamemode", "\uE7FC", "Mode Jeu de Windows", GameMode);
        Add(CatWindows, "gamedvr", "\uE714", "Enregistrement en continu", BackgroundRecording);
        Add(CatWindows, "mouse", "\uE962", "Accélération de la souris", MouseAcceleration);
        Add(CatRepair, "restore", "\uE7A7", "Points de restauration", () => RestorePoints(LastRestorePoint(), now));
        Add(CatRepair, "backup", "\uE753", "Sauvegarde de vos fichiers", () => Backup(programs));
        Add(CatRepair, "winre", "\uE90F", "Environnement de récupération", Recovery);
        Add(CatRegistry, "policies", "\uE72E", "Blocages imposés par le registre", Policies);
        Add(CatRegistry, "tweaks", "\uE943", "Réglages modifiés par des outils d'optimisation", Tweaks);
        Add(CatRegistry, "startupbroken", "\uE943", "Démarrage : programmes disparus", () => StartupBroken(startup));
        Add(CatRegistry, "compat", "\uE943", "Modes de compatibilité des jeux", () => Compat(games));
        Add(CatRegistry, "ifeo", "\uE943", "Redirections de programmes", () => Ifeo(games));
        Add(CatRegistry, "appinit", "\uE943", "DLL imposées à tous les programmes", () => AppInit(secureBoot));
        Add(CatRegistry, "path", "\uE943", "Variable PATH", EnvPath);
        Add(CatRegistry, "leftovers", "\uE74D", "Programmes à moitié désinstallés", () => Leftovers(programs));
        Add(CatSecurity, "antivirus", "\uEA18", "Antivirus", () => Antivirus(AntivirusProducts(), Health(4)));
        Add(CatSecurity, "firewall", "\uE72E", "Pare-feu", () => Firewall(Health(1)));
        Add(CatSecurity, "uac", "\uE7EF", "Contrôle de compte d'utilisateur", Uac);
        Add(CatSecurity, "secureboot", "\uE72E", "Secure Boot", () => SecureBoot(secureBoot));
        Add(CatSecurity, "tpm", "\uE72E", "Puce de sécurité TPM", Tpm);
        Add(CatSecurity, "bios", "\uE950", "BIOS de la carte mère", () => Bios(smbios, today));
        var events = Safe(() => eventsTask.Result) ?? new();
        int before = list.Count;
        Add(CatStability, "bsod", "\uE7BA", "Écrans bleus et arrêts brutaux", () => SystemCrashes(events));
        bool unstable = list.Count > before && list[^1].Level >= 1;
        Add(CatStability, "tdr", "\uE7F4", "Pilote graphique relancé", () => GpuResets(events));
        Add(CatStability, "whea", "\uE9D9", "Erreurs matérielles (WHEA)", () => Whea(events));
        Add(CatStability, "diskerr", "\uEDA2", "Erreurs de disque", () => DiskErrors(events));
        Add(CatStability, "ramfull", "\uE964", "Mémoire épuisée", () => MemoryExhaustion(events));
        Add(CatStability, "gamecrash", "\uE7FC", "Plantages de jeux", () => GameCrashes(events, games));
        Add(CatStability, "appcrash", "\uE7BA", "Plantages de programmes", () => AppCrashes(events, games));
        Add(CatStability, "svccrash", "\uE713", "Services qui s'arrêtent brutalement", () => ServiceCrashes(events));
        Add(CatMemory, "memtest", "\uE9D9", "Test de la mémoire", () => MemoryTest(LastMemoryTest(), unstable));
        return list;
    }

    private static T? Safe<T>(Func<T> f)
    {
        try { return f(); }
        catch (Exception e) { Log.Error("Contrôle technique", e); return default; }
    }

    /// <summary>Disque qui porte une lettre de lecteur (« D: »).</summary>
    public static DiskInfo? DiskOf(List<DiskInfo> disks, string letter) =>
        disks.FirstOrDefault(d => d.Volumes.Any(v => v.Letter.TrimEnd('\\').Equals(letter.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));

    // ───────────── Écrans ─────────────
    private static readonly Regex Integrated = new(@"^(AMD Radeon\(TM\)( \d{3}M)? Graphics|AMD Radeon\(TM\) Vega.*|.*Vega \d+ Graphics|Intel\(R\) (UHD|HD|Iris).*|Intel\(R\) Graphics)$", RegexOptions.IgnoreCase);

    /// <summary>Circuit graphique du processeur (et pas une carte dédiée).</summary>
    public static bool IsIntegrated(GpuAdapter g) => g.Real && (g.Vram < (2L << 30) || Integrated.IsMatch(g.Name.Trim()));

    private static GpuAdapter? AdapterOf(HdrDisplay s, List<GpuAdapter> gpus) => gpus.FirstOrDefault(g => g.LuidLow == s.AdapterLow && g.LuidHigh == s.AdapterHigh);

    public static CheckResult Cable(List<GpuAdapter> gpus, List<HdrDisplay> screens, bool laptop)
    {
        const string id = "cable", glyph = "", title = "Écran branché sur la carte graphique";
        var dedicated = gpus.Where(g => g.Real && !IsIntegrated(g)).OrderByDescending(g => g.Vram).FirstOrDefault();
        if (laptop)
            return new CheckResult(id, glyph, title, -1, "PC portable", "Sur un portable, l'écran intégré passe normalement par le circuit graphique du processeur : rien à vérifier ici.");
        if (dedicated == null)
            return new CheckResult(id, glyph, title, -1, "Pas de carte dédiée", "Ce PC n'a pas de carte graphique dédiée : les écrans sont sur le circuit graphique du processeur, c'est normal.");
        var wrong = screens.Where(s => AdapterOf(s, gpus) is { } a && IsIntegrated(a)).ToList();
        if (wrong.Count > 0)
        {
            var igpu = AdapterOf(wrong[0], gpus)!;
            return new CheckResult(id, glyph, title, 2, "Branché sur la carte mère",
                $"{Names(wrong)} {(wrong.Count > 1 ? "sont reliés" : "est relié")} à une prise de la carte mère ({igpu.Name}). Les jeux sont calculés par la carte {dedicated.Name} puis recopiés vers cette prise : "
                + "des images en moins, de la latence en plus, et FreeSync / G-Sync souvent indisponibles. Branchez le câble sur une sortie de la carte graphique "
                + "(à l'arrière du PC, sur la plaque horizontale plus bas que les prises USB).");
        }
        int count = screens.Count(s => AdapterOf(s, gpus) is { Real: true });
        return new CheckResult(id, glyph, title, 0, "En ordre",
            count > 1 ? $"Vos {count} écrans sont branchés sur la carte {dedicated.Name}." : $"L'écran est branché sur la carte {dedicated.Name}.");
    }

    public static CheckResult Refresh(List<GpuAdapter> gpus, List<HdrDisplay> screens)
    {
        const string id = "hz", glyph = "", title = "Fréquence d'affichage";
        // Écrans virtuels (diffusion vers une autre machine…) : leur fréquence ne compte pas.
        var real = screens.Where(s => AdapterOf(s, gpus) is not { Real: false }).ToList();
        var modes = real.Select(s => (Screen: s, Mode: Screens.GetMode(s.Device))).Where(x => x.Mode != null).Select(x => (x.Screen, Mode: x.Mode!)).ToList();
        if (modes.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "Windows n'a pas donné la fréquence des écrans.");
        var slow = modes.Where(x => x.Mode.MaxHz > x.Mode.Hz + 1).ToList();
        string Line((HdrDisplay Screen, DisplayMode Mode) x) => $"{Name(x.Screen)} : {x.Mode.Hz} Hz{(x.Mode.MaxHz > x.Mode.Hz + 1 ? $" sur {x.Mode.MaxHz} Hz possibles" : "")} en {x.Mode.Width} × {x.Mode.Height}";
        if (slow.Count == 0)
            return new CheckResult(id, glyph, title, 0, modes.Count == 1 ? $"{modes[0].Mode.Hz} Hz" : "En ordre",
                string.Join("\n", modes.Select(Line)) + "\nChaque écran est réglé sur sa fréquence la plus haute.");
        var targets = slow.Select(x => (x.Screen.Device, x.Mode.MaxHz, Name: Name(x.Screen))).ToList();
        return new CheckResult(id, glyph, title, 1, slow.Count == 1 ? $"{slow[0].Mode.Hz} Hz sur {slow[0].Mode.MaxHz}" : $"{slow.Count} écrans",
            string.Join("\n", modes.Select(Line)) + "\nWindows règle souvent un nouvel écran à 60 Hz : l'image paraît moins fluide et la latence augmente. "
            + "Le changement passe par le réglage normal de Windows (Paramètres > Affichage) ; il se défait au même endroit.",
            slow.Count == 1 ? $"Passer à {slow[0].Mode.MaxHz} Hz" : "Passer à la fréquence maximale",
            () =>
            {
                var done = targets.Where(t => Screens.SetRefresh(t.Device, t.MaxHz)).ToList();
                Log.Info("Contrôle : fréquence " + string.Join(", ", done.Select(t => $"{t.Device} → {t.MaxHz} Hz")));
                return done.Count == targets.Count ? string.Join(" ; ", done.Select(t => $"{t.Name} : {t.MaxHz} Hz")) + "."
                    : "Windows a refusé le changement pour " + string.Join(", ", targets.Except(done).Select(t => t.Name)) + ".";
            });
    }

    private static string Name(HdrDisplay s) => s.Name.Length > 0 ? $"« {s.Name} »" : "L'écran";
    private static string Names(List<HdrDisplay> list) => list.Count == 1 ? Name(list[0]) : string.Join(" et ", list.Select(Name));

    // ───────────── Mémoire ─────────────
    public static CheckResult Memory(List<MemModule> modules, bool laptop, string cpu)
    {
        const string id = "ram", glyph = "", title = "Mémoire à sa vitesse prévue";
        if (modules.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "Le BIOS ne décrit pas les barrettes de mémoire (SMBIOS).");
        string kind = MemoryKind(modules[0].Type);
        bool soldered = modules[0].Type is 0x1D or 0x1E or 0x23;
        int configured = modules.Where(m => m.Configured > 0).Select(m => m.Configured).DefaultIfEmpty(0).Min();
        int? rated = modules.Select(m => RatedSpeed(m.Part, m.Type)).Where(r => r != null).Max();
        int spd = modules.Select(m => m.Speed).DefaultIfEmpty(0).Max();
        string sizes = modules.GroupBy(m => m.SizeMB).Select(g => $"{g.Count()} × {g.Key / 1024.0:0.#} Go").Aggregate((a, b) => a + " + " + b);
        string part = modules.Select(m => m.Part.Trim()).FirstOrDefault(p => p.Length > 0) ?? "";
        string profile = cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase) ? "EXPO (ou DOCP)" : "XMP";
        var notes = new List<string>();
        int level = 0;
        string value = configured > 0 ? $"{configured} MT/s" : kind;

        int expected = rated ?? (spd > configured ? spd : 0);
        if (!laptop && !soldered && configured > 0 && expected > configured + 100)
        {
            level = 1;
            value = $"{configured} MT/s sur {expected}";
            notes.Add($"Vos barrettes{(part.Length > 0 ? $" ({part})" : "")} sont prévues pour {expected} MT/s mais tournent à {configured} MT/s : le profil {profile} n'est pas activé. "
                + $"Activez-le dans le BIOS (menu d'overclocking ou de la mémoire, option {profile}) : c'est la vitesse garantie par le fabricant des barrettes, "
                + "avec des images en plus, surtout dans les jeux limités par le processeur. AstraHub ne touche jamais au BIOS. Si le PC devient instable ensuite, désactivez-le de nouveau.");
        }
        else if (configured > 0)
            notes.Add($"{kind} à {configured} MT/s{(rated is int r && configured + 100 >= r ? $", la vitesse prévue par le fabricant ({part})" : "")}.");

        // Canaux : une barrette seule, ou deux sur le même canal, divisent le débit par deux.
        if (!soldered)
        {
            if (modules.Count == 1)
            {
                level = Math.Max(level, 1);
                notes.Add("Une seule barrette : la mémoire fonctionne en simple canal, avec la moitié du débit possible. Deux barrettes identiques (dans les emplacements indiqués par le manuel, souvent A2 et B2) le doublent.");
            }
            else
            {
                var channels = modules.Select(m => Channel(m)).ToList();
                if (channels.All(c => c != null) && channels.Distinct().Count() == 1)
                {
                    level = Math.Max(level, 1);
                    notes.Add($"Les {modules.Count} barrettes sont sur le même canal ({channels[0]}) : le débit est divisé par deux. Déplacez-les dans les emplacements indiqués par le manuel de la carte mère (souvent A2 et B2).");
                }
                else notes.Add($"{sizes}, en double canal.");
            }
        }
        if (modules.Count == 1) notes.Add(sizes + ".");
        return new CheckResult(id, glyph, title, level, value, string.Join("\n", notes));
    }

    /// <summary>Canal d'une barrette d'après ses emplacements (« P0 CHANNEL A », « DIMM_B2», « ChannelA-DIMM0 »…), ou null.</summary>
    public static string? Channel(MemModule m)
    {
        foreach (string s in new[] { m.Bank, m.Locator })
        {
            var x = Regex.Match(s, @"CHANNEL\s*([A-H])\b|CHANNEL\s*([A-H])-|\bDIMM[_\s]?([A-H])\d\b|^([A-H])\d$", RegexOptions.IgnoreCase);
            if (x.Success) return x.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value.ToUpperInvariant();
        }
        return null;
    }

    /// <summary>Vitesse inscrite dans la référence des barrettes des grandes marques (MT/s), ou null.</summary>
    public static int? RatedSpeed(string part, int type = 0)
    {
        string p = part.Trim().ToUpperInvariant();
        if (p.Length < 6) return null;
        int? v = null;
        Match m;
        if ((m = Regex.Match(p, @"^CM\w*?X[345]M\d[A-Z](\d{4})")).Success) v = int.Parse(m.Groups[1].Value);                   // Corsair : CMH32GX5M2B6000Z30
        else if ((m = Regex.Match(p, @"^F[345]-(\d{4})")).Success) v = int.Parse(m.Groups[1].Value);                         // G.Skill : F5-6000J3038F16G
        else if ((m = Regex.Match(p, @"^KF[345](\d{2})[A-Z]")).Success) v = int.Parse(m.Groups[1].Value) * 100;              // Kingston Fury : KF560C36BBEK2-32 (6000)
        else if ((m = Regex.Match(p, @"^KVR(\d{2})[A-Z]")).Success) v = int.Parse(m.Groups[1].Value) * 100;                  // Kingston ValueRAM : KVR32N22S8/8
        else if ((m = Regex.Match(p, @"^AX[345]U(\d{4})C")).Success) v = int.Parse(m.Groups[1].Value);                        // ADATA XPG : AX5U6000C3016G
        else if ((m = Regex.Match(p, @"^(?:BL|CP|CT)\w*?\d+G(\d{2})C\d")).Success) v = int.Parse(m.Groups[1].Value) * 100;   // Crucial : CP2K16G56C46U5
        else if ((m = Regex.Match(p, @"^PV\w*?\d+G(\d{3})C\d")).Success) v = int.Parse(m.Groups[1].Value) * 10;              // Patriot Viper : PVV532G600C30K
        else if ((m = Regex.Match(p, @"\d+G(\d{4})HC\d")).Success) v = int.Parse(m.Groups[1].Value);                         // TeamGroup : FF3D532G6000HC38A
        if (v is not int s || s < 1333 || s > 12000) return null;
        if (type == 0x1A && s > 5333) return null;   // DDR4 au-delà de 5333 : référence mal lue
        if (type == 0x22 && s < 4000) return null;   // DDR5 sous 4000 : idem
        return s;
    }

    [DllImport("kernel32.dll")] private static extern uint GetSystemFirmwareTable(uint provider, uint id, [Out] byte[]? buffer, uint size);

    /// <summary>Tables SMBIOS brutes (« RSMB »), ou null.</summary>
    public static byte[]? ReadSmbios()
    {
        const uint Rsmb = 0x52534D42;
        uint size = GetSystemFirmwareTable(Rsmb, 0, null, 0);
        if (size == 0 || size > 1 << 22) return null;
        var buf = new byte[size];
        return GetSystemFirmwareTable(Rsmb, 0, buf, size) == size ? buf : null;
    }

    /// <summary>Structures SMBIOS : type, zone formatée, chaînes.</summary>
    internal static IEnumerable<(int Type, byte[] Data, string[] Strings)> Structures(byte[] raw)
    {
        if (raw.Length < 8) yield break;
        int end = Math.Min(raw.Length, 8 + BitConverter.ToInt32(raw, 4));
        int p = 8;
        while (p + 4 <= end)
        {
            int type = raw[p], len = raw[p + 1];
            if (len < 4 || p + len > end) yield break;
            int i = p + len;
            while (i + 1 < end && !(raw[i] == 0 && raw[i + 1] == 0)) i++;
            string[] strings = i > p + len ? Encoding.ASCII.GetString(raw, p + len, i - (p + len)).Split('\0') : Array.Empty<string>();
            yield return (type, raw[p..(p + len)], strings);
            if (type == 127) yield break;
            p = i + 2;
        }
    }

    /// <summary>Type de mémoire du SMBIOS, en clair.</summary>
    internal static string MemoryKind(int type) => type switch { 0x18 => "DDR3", 0x1A => "DDR4", 0x22 => "DDR5", 0x1E => "LPDDR4", 0x23 => "LPDDR5", 0x1D => "LPDDR3", _ => "mémoire" };

    public static List<MemModule> ParseMemory(byte[] raw)
    {
        var list = new List<MemModule>();
        foreach (var (type, d, s) in Structures(raw))
        {
            if (type != 17 || d.Length < 0x15) continue;
            string Str(int offset) => offset < d.Length && d[offset] > 0 && d[offset] <= s.Length ? s[d[offset] - 1].Trim() : "";
            int Word(int offset) => offset + 1 < d.Length ? BitConverter.ToUInt16(d, offset) : 0;
            long DWord(int offset) => offset + 3 < d.Length ? BitConverter.ToUInt32(d, offset) : 0;
            int size = Word(0x0C);
            if (size == 0 || size == 0xFFFF) continue;   // emplacement vide ou inconnu
            long mb = size == 0x7FFF ? DWord(0x1C) & 0x7FFFFFFF : (size & 0x8000) != 0 ? (size & 0x7FFF) / 1024 : size;
            int speed = Word(0x15), conf = Word(0x20);
            if (speed == 0xFFFF) speed = (int)DWord(0x54);
            if (conf == 0xFFFF) conf = (int)DWord(0x58);
            list.Add(new MemModule(Str(0x10), Str(0x11), d[0x12], mb, speed, conf, Str(0x17), Str(0x1A)));
        }
        return list;
    }

    /// <summary>Portable d'après le type de boîtier déclaré dans le SMBIOS, sinon d'après la présence d'une batterie.</summary>
    public static bool IsLaptop(byte[]? smbios)
    {
        if (smbios != null)
            foreach (var (type, d, _) in Structures(smbios))
                if (type == 3 && d.Length > 5)
                    return (d[5] & 0x7F) is 8 or 9 or 10 or 11 or 14 or 30 or 31 or 32;
        return GetSystemPowerStatus(out var ps) && ps.BatteryFlag != 128 && ps.BatteryFlag != 255;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus { public byte AcLine, BatteryFlag, BatteryPercent, SystemStatus; public int LifeTime, FullLifeTime; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    private static string Cpu() => Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? "";

    // ───────────── PCIe ─────────────
    public record PcieLink(string Gpu, int Width, int MaxWidth, int Gen, int MaxGen, bool BehindSwitch);

    public static CheckResult Pcie(List<GpuAdapter> gpus)
    {
        const string id = "pcie", glyph = "", title = "Carte graphique sur toutes ses lignes";
        var card = gpus.Where(g => g.Real && !IsIntegrated(g)).OrderByDescending(g => g.Vram).FirstOrDefault();
        if (card == null) return new CheckResult(id, glyph, title, -1, "Pas de carte dédiée", "Ce point concerne les cartes graphiques dédiées.");
        var link = ReadLink(card);
        if (link == null) return new CheckResult(id, glyph, title, -1, "—", $"Windows ne donne pas la liaison PCIe de la carte {card.Name}.");
        int width = link.Width, gen = link.Gen;
        string source = "";
        if (link.BehindSwitch)
        {
            // Radeon récentes : un commutateur PCIe interne cache la vraie liaison à Windows ; le pilote AMD la donne.
            var amd = card.Vendor == 0x1002 ? Amd.ReadPcie() : new();
            var hit = amd.FirstOrDefault(a => a.Pnp.Contains($"DEV_{card.Device:X4}", StringComparison.OrdinalIgnoreCase));
            if (hit.Lanes == 0 && amd.Count == 1) hit = amd[0];
            if (hit.Lanes == 0)
                return new CheckResult(id, glyph, title, -1, "—", $"La carte {card.Name} passe par un commutateur PCIe interne : Windows ne voit que sa liaison interne, et le pilote ne donne pas la liaison réelle.");
            width = hit.Lanes;
            if (hit.Gen > 0) gen = hit.Gen;
            source = " (d'après le pilote AMD)";
        }
        string text = $"PCIe {gen}.0 x{width}";
        // Liaison complète attendue : x16, sauf cartes d'entrée de gamme câblées en x8 ou x4.
        int expected = link.BehindSwitch ? NativeWidth(card.Name) : link.MaxWidth;
        if (width >= expected)
            return new CheckResult(id, glyph, title, 0, text, $"La carte {card.Name} utilise ses {width} lignes PCIe{source}. "
                + "Au repos, la génération (vitesse) peut baisser pour économiser l'énergie : seul le nombre de lignes compte ici.");
        return new CheckResult(id, glyph, title, width <= 4 ? 2 : 1, $"x{width} sur x{expected}",
            $"La carte {card.Name} fonctionne avec {width} lignes PCIe au lieu de {expected}{source}. Causes habituelles : carte dans le 2ᵉ port de la carte mère (relié au chipset), "
            + "carte mal enfoncée, rallonge (riser) limitée, ou lignes partagées avec un SSD M.2 (voir le manuel de la carte mère). "
            + "Branchez-la dans le port du haut, le plus proche du processeur, bien enfoncée jusqu'au clic.");
    }

    /// <summary>Largeur native connue des cartes d'entrée de gamme (x8 ou x4) ; x16 pour les autres.</summary>
    public static int NativeWidth(string name)
    {
        string n = name.ToUpperInvariant();
        if (Regex.IsMatch(n, @"RX 6[45]\d\d\b")) return 4;
        if (Regex.IsMatch(n, @"RX 6[56]\d\d\b|RX 7600|RX 9060|RTX (3050|4060|5060)|RTX 4060 TI|ARC A[35]\d\d")) return 8;
        return 16;
    }

    [StructLayout(LayoutKind.Sequential)] private struct DevPropKey { public Guid Fmt; public uint Pid; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_List_SizeW(out int length, string? filter, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_ID_ListW(string? filter, [Out] char[] buffer, int length, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Locate_DevNodeW(out int devInst, string id, int flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_DevNode_PropertyW(int devInst, ref DevPropKey key, out int type, [Out] byte[]? buffer, ref int size, int flags);
    [DllImport("cfgmgr32.dll")] private static extern int CM_Get_Parent(out int parent, int devInst, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] private static extern int CM_Get_Device_IDW(int devInst, [Out] char[] buffer, int length, int flags);

    private static readonly Guid PciProps = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62");

    private static int? PciProp(int devInst, uint pid)
    {
        var key = new DevPropKey { Fmt = PciProps, Pid = pid };
        var buf = new byte[4];
        int size = 4;
        return CM_Get_DevNode_PropertyW(devInst, ref key, out _, buf, ref size, 0) == 0 && size == 4 ? BitConverter.ToInt32(buf, 0) : null;
    }

    /// <summary>Liaison PCIe de la carte (propriétés PciDevice de Windows : largeur 10/12, vitesse 9/11), ou null.</summary>
    /// <summary>Exemplaires de cette carte réellement branchés sur le bus PCI.</summary>
    internal static List<string> PciIds(GpuAdapter card)
    {
        const int Enumerator = 0x1, Present = 0x100;
        if (CM_Get_Device_ID_List_SizeW(out int len, "PCI", Enumerator | Present) != 0 || len <= 0) return new();
        var buf = new char[len];
        if (CM_Get_Device_ID_ListW("PCI", buf, len, Enumerator | Present) != 0) return new();
        string prefix = $@"PCI\VEN_{card.Vendor:X4}&DEV_{card.Device:X4}";
        return new string(buf).Split('\0').Where(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static PcieLink? ReadLink(GpuAdapter card)
    {
        string? id = PciIds(card).FirstOrDefault();
        if (id == null || CM_Locate_DevNodeW(out int dev, id, 0) != 0) return null;
        int? width = PciProp(dev, 10), maxWidth = PciProp(dev, 12), gen = PciProp(dev, 9), maxGen = PciProp(dev, 11);
        if (width is not > 0 || maxWidth is not > 0) return null;
        // Parent du même fabricant que la carte : commutateur PCIe interne (Radeon RX 6000 / 7000…).
        bool sw = false;
        if (CM_Get_Parent(out int parent, dev, 0) == 0)
        {
            var pid = new char[400];
            if (CM_Get_Device_IDW(parent, pid, pid.Length, 0) == 0)
                sw = new string(pid).TrimEnd('\0').StartsWith($@"PCI\VEN_{card.Vendor:X4}", StringComparison.OrdinalIgnoreCase);
        }
        return new PcieLink(card.Name, width.Value, maxWidth.Value, gen ?? 0, maxGen ?? 0, sw);
    }

    // ───────────── Disques ─────────────
    public static CheckResult DisksCheck(List<DiskInfo> disks)
    {
        const string id = "disks", glyph = "", title = "Santé des disques";
        if (disks.Count == 0) return new CheckResult(id, glyph, title, -1, "—", "Aucun disque n'a répondu.");
        var lines = new List<string>();
        int level = 0;
        foreach (var d in disks)
        {
            var h = d.Health;
            var parts = new List<string> { h.Status };
            if (h.LifePercent is int life) parts.Add($"{life} % de vie restante");
            if (h.TemperatureC is int t) parts.Add($"{t} °C");
            if (h.MediaErrors is > 0) parts.Add($"{h.MediaErrors} erreurs de données");
            lines.Add($"{d.Model} ({d.Bus}{(d.IsSsd ? ", SSD" : "")}, {Size(d.Size)}) : {string.Join(", ", parts)}.");
            if (h.Level > 0) level = Math.Max(level, h.Level);
            foreach (var v in d.Volumes.Where(v => v.Total > 0 && v.UsedPercent >= 95))
            {
                level = Math.Max(level, 1);
                lines.Add($"{v.Letter} est presque plein ({Size(v.Free)} libres) : les mises à jour des jeux et le cache des shaders ont besoin de place.");
            }
        }
        if (level >= 2) lines.Add("Sauvegardez dès maintenant ce qui compte sur le disque signalé : il peut lâcher.");
        var worst = disks.Where(d => d.Health.LifePercent != null).OrderBy(d => d.Health.LifePercent).FirstOrDefault();
        string value = level == 0 ? worst != null ? $"{worst.Health.LifePercent} % de vie" : "En ordre" : level == 1 ? "À surveiller" : "Problème";
        if (disks.All(d => d.Health.Level < 0)) return new CheckResult(id, glyph, title, -1, "—", string.Join("\n", lines));
        return new CheckResult(id, glyph, title, level, value, string.Join("\n", lines));
    }

    private static string Size(long bytes) => bytes >= 1L << 40 ? $"{bytes / (double)(1L << 40):0.#} To" : $"{bytes / (double)(1L << 30):0} Go";

    // ───────────── DXGI ─────────────
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);

    private static IntPtr Slot(IntPtr obj, int index) => Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size);
    private static unsafe void Release(IntPtr obj) { if (obj != IntPtr.Zero) ((delegate* unmanaged<IntPtr, uint>)Slot(obj, 2))(obj); }

    /// <summary>Cartes graphiques (IDXGIFactory1::EnumAdapters1, IDXGIAdapter1::GetDesc1).</summary>
    [StructLayout(LayoutKind.Sequential)] private struct KmtOpen { public uint LuidLow; public int LuidHigh; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] private struct KmtQuery { public uint Handle; public int Type; public IntPtr Data; public uint Size; }
    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref KmtOpen open);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref KmtQuery query);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref uint handle);

    /// <summary>
    /// Écran virtuel (diffusion, écran sans fil) : Windows le présente à DXGI comme une seconde carte, avec le nom et la mémoire
    /// de la vraie. Seul le noyau graphique le distingue (KMTQAITYPE_ADAPTERTYPE, bit IndirectDisplayDevice).
    /// </summary>
    private static unsafe bool IsVirtualDisplay(uint luidLow, int luidHigh)
    {
        var open = new KmtOpen { LuidLow = luidLow, LuidHigh = luidHigh };
        if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return false;
        uint type = 0;
        var query = new KmtQuery { Handle = open.Handle, Type = 15, Data = (IntPtr)(&type), Size = 4 };
        bool read = D3DKMTQueryAdapterInfo(ref query) == 0;
        D3DKMTCloseAdapter(ref open.Handle);
        return read && (type & 1 << 6) != 0;
    }

    public static unsafe List<GpuAdapter> Adapters()
    {
        var list = new List<GpuAdapter>();
        Guid id = new("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(ref id, out IntPtr factory) < 0) return list;
        byte* d = stackalloc byte[320];
        try
        {
            for (uint a = 0; a < 16; a++)
            {
                IntPtr adapter;
                if (((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(factory, 12))(factory, a, &adapter) < 0) break;
                try
                {
                    if (((delegate* unmanaged<IntPtr, byte*, int>)Slot(adapter, 10))(adapter, d) < 0) continue;
                    // DXGI_ADAPTER_DESC1 : Description[128], VendorId 256, DeviceId 260, DedicatedVideoMemory 272, AdapterLuid 296, Flags 304
                    if (IsVirtualDisplay(*(uint*)(d + 296), *(int*)(d + 300))) continue;
                    string name = new string((char*)d, 0, 128).Split('\0')[0].Trim();
                    list.Add(new GpuAdapter(name, *(int*)(d + 256), *(int*)(d + 260), (long)*(ulong*)(d + 272), *(uint*)(d + 296), *(int*)(d + 300), (*(uint*)(d + 304) & 2) != 0));
                }
                finally { Release(adapter); }
            }
        }
        finally { Release(factory); }
        return list;
    }
}
