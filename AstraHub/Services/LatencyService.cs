using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

public class AmdBackup
{
    public AmdSetting Setting { get; set; }
    public string Key { get; set; } = "";
    public string Target { get; set; } = "";
    public int Value { get; set; }
}

/// <summary>Tout ce que le mode latence a modifié, écrit sur disque avant chaque changement.</summary>
public class LatencyState
{
    public DateTime AppliedAt { get; set; }
    public List<AmdBackup> Amd { get; set; } = new();
    public List<RegBackup> Registry { get; set; } = new();
    public int[]? Mouse { get; set; }
    public Dictionary<string, int> Refresh { get; set; } = new();   // écran → fréquence d'origine
    /// <summary>Veille sélective USB d'origine du plan d'alimentation modifié (secteur / batterie).</summary>
    public string? UsbScheme { get; set; }
    public uint UsbAc { get; set; }
    public uint UsbDc { get; set; }
    /// <summary>Plans modifiés (plan actif, et plan d'origine que le Super Boost remettra) avec leur valeur d'origine.</summary>
    public List<UsbBackup> UsbPlans { get; set; } = new();
}

public class UsbBackup
{
    public string Scheme { get; set; } = "";
    public uint Ac { get; set; }
    public uint Dc { get; set; }
}

/// <summary>
/// Mode latence minimale : réglages du pilote AMD (par ADLX) et de Windows qui réduisent le délai entre
/// une action et son affichage. Contrairement au Super Boost, ces réglages restent en place après la
/// fermeture d'AstraHub ; les valeurs d'origine sont conservées dans latency_state.json jusqu'à la désactivation.
/// </summary>
public class LatencyService
{
    private const string DirectXKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string DirectXValue = "DirectXUserGlobalSettings";
    private const string MultimediaKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string KernelKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
    private const string TcpInterfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    /// <summary>Interfaces réseau qui ont une adresse IPv4 (carte Ethernet ou Wi-Fi utilisée).</summary>
    private static List<string> ConnectedInterfaces()
    {
        var list = new List<string>();
        using var root = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(TcpInterfaces);
        foreach (string id in root?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            using var k = root!.OpenSubKey(id);
            string dhcp = k?.GetValue("DhcpIPAddress") as string ?? "";
            string fixedIp = (k?.GetValue("IPAddress") as string[])?.FirstOrDefault() ?? "";
            if (dhcp.Length > 0 && dhcp != "0.0.0.0" || fixedIp.Length > 0 && fixedIp != "0.0.0.0") list.Add(TcpInterfaces + "\\" + id);
        }
        return list;
    }

    private readonly object _gate = new();
    private LatencyState? _state;

    public bool IsActive => _state != null;
    public DateTime? ActiveSince => _state?.AppliedAt;
    public List<string> LastReport { get; private set; } = new();
    public event Action? Changed;

    private static LatencyOptions Opt => App.Settings.Latency;
    /// <summary>Le mode a une partie « en jeu » (surveillance du jeu en cours).</summary>
    private static bool InGame => Opt.GameFocus || Opt.TimerResolution || Opt.HardcoreNoIdle || Opt.SmartCap;
    private void Persist() { if (_state != null) Store.SaveJournal(AppPaths.LatencyState, _state); }

    /// <summary>Au démarrage : le mode est resté actif d'une session à l'autre s'il n'a pas été désactivé.</summary>
    public void Load()
    {
        // Arrêt brutal pendant une partie en mode hardcore : le processeur retrouve son repos tout de suite.
        try { NoIdleMode.Restore(); } catch (Exception e) { Log.Error("Latency hardcore / reprise", e); }
        // Arrêt brutal pendant une partie limitée : Radeon Chill et Anti-Lag retrouvent leurs valeurs d'avant la limite.
        SmartCap.Recover();
        if (File.Exists(AppPaths.LatencyState)) _state = Store.Load<LatencyState>(AppPaths.LatencyState);
        // Profils AMD de jeux libérés : ils ne le restent que si le mode est actif (et Latency intelligent, pour les siens).
        if (_state == null || !Opt.SmartCap) AmdGameProfile.Restore(smartOnly: _state != null);
        // Partie « en jeu » : elle ne vit qu'avec AstraHub, on la relance avec lui.
        if (_state != null && InGame) App.GameBoost.Start("latency");
    }

    /// <summary>
    /// Latency intelligent activé ou coupé, mode Latency déjà actif : le réglage de Chill suit tout de suite ; coupé, les
    /// profils AMD des jeux libérés reviennent à l'identique.
    /// </summary>
    public void SetSmart(bool on)
    {
        Opt.SmartCap = on;
        App.SaveSettings();
        if (!IsActive) return;
        if (on && Opt.RadeonBoost) BoostChanged();   // rendu d'abord : Chill ne s'active pas avec lui
        if (on) App.GameBoost.Start("latency");
        App.GameBoost.SetCap(on);
        if (on) return;
        AmdGameProfile.Restore(smartOnly: true);
        if (Opt.RadeonBoost) BoostChanged();
        else App.GameBoost.Align();   // partie en cours : son profil ne doit pas repasser devant le mode Latency
    }

    // ───────────── État actuel (affiché dans l'onglet) ─────────────
    private static string AmdText(AmdSetting setting, Func<int, string> describe)
    {
        var values = Amd.Read(setting);
        if (values.Count == 0) return Amd.Available ? "non pris en charge" : "pilote AMD absent";
        return string.Join(" · ", values.Select(v => values.Count > 1 ? $"{Short(v.Target)} : {describe(v.Value)}" : describe(v.Value)));
    }

    /// <summary>L'autorisation du minuteur vient d'être posée : Windows 11 ne la lit qu'à son démarrage.</summary>
    public bool TimerPending => _state is { } st && Environment.OSVersion.Version.Build >= 22000
        && st.Registry.Any(b => b.Name == "GlobalTimerResolutionRequests") && st.AppliedAt > DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);

    // ───────────── Profil AMD Software du jeu ─────────────
    /// <summary>Réglages d'un profil de jeu que le mode remplace par les siens, selon les options choisies.</summary>
    internal static bool Replaces(LatencyOptions o, string name) => o.AntiLagOn && name == "Dlg_PFEnable" || o.ChillOff && name.StartsWith("Chil_")
        || o.VSyncOff && name == "VSyncControl" || o.EnhancedSyncOff && name == "TurboSync" || BoostWanted(o) && name == "Bst_PFEnable";

    /// <summary>Radeon Boost et Chill s'excluent dans le pilote : Latency intelligent, qui règle Chill, passe avant.</summary>
    internal static bool BoostWanted(LatencyOptions o) => o.RadeonBoost && !o.SmartCap;

    /// <summary>
    /// Ce que le profil AMD Software d'un jeu impose contre le mode Latency. « Synchronisation désactivée sauf si le jeu la
    /// demande », la valeur ordinaire d'AMD, ne compte que si le jeu l'a vraiment demandée à sa dernière partie.
    /// </summary>
    internal static List<string> Against(LatencyOptions o, IReadOnlyDictionary<string, string> profile, IReadOnlyCollection<int> cards, bool vsyncSeen)
    {
        List<int> Of(string name) => AmdGameProfile.Values(profile.GetValueOrDefault(name), cards);
        var list = new List<string>();
        if (o.AntiLagOn && Of("Dlg_PFEnable").Contains(0)) list.Add("Anti-Lag coupé");
        if (o.ChillOff && Of("Chil_PFEnable").Any(v => v != 0)) list.Add("Chill activé");
        if (o.EnhancedSyncOff && Of("TurboSync").Any(v => v != 0)) list.Add("Enhanced Sync activé");
        if (BoostWanted(o) && Of("Bst_PFEnable").Contains(0)) list.Add("Radeon Boost coupé");
        if (o.VSyncOff && Of("VSyncControl").Any(v => v >= 2 || v == 1 && vsyncSeen)) list.Add("synchronisation verticale permise");
        return list;
    }

    /// <summary>
    /// Début de partie : si le profil AMD Software du jeu contredit le mode, le jeu prend une copie de ce profil sans les
    /// réglages en cause (<see cref="AmdGameProfile"/>), rendue à l'identique à la désactivation. null : rien à dire.
    /// </summary>
    private static string? AlignProfile(int pid)
    {
        // Latency intelligent s'en charge lui-même, avec ce qu'il faut en plus pour régler Chill.
        if (Opt.SmartCap || !Amd.Available || ProcessUtil.GetPath(pid) is not { } exe) return null;
        var profile = AmdGameProfile.Settings(exe);
        if (profile.Count == 0) return null;
        var cards = Amd.GameGpuKeys().Select(k => int.TryParse(k[(k.IndexOf(':') + 1)..], out int n) ? n : -1).ToHashSet();
        var against = Against(Opt, profile, cards, VSyncSeen(exe));
        if (against.Count == 0) return null;
        AmdGameProfile.Release(exe, n => Replaces(Opt, n), smart: false, out string detail);
        return $"son profil AMD Software passait devant Latency ({string.Join(", ", against)}) : {detail}";
    }

    /// <summary>La dernière partie mesurée de ce jeu utilisait la synchronisation verticale.</summary>
    private static bool VSyncSeen(string exe) =>
        App.Library.Snapshot().FirstOrDefault(g => g.ExePath.Equals(exe, StringComparison.OrdinalIgnoreCase) || g.Executables.Any(e => e.Equals(exe, StringComparison.OrdinalIgnoreCase))) is { } game
        && App.Play.Sessions.Where(s => s.Key == "pc:" + game.Id && s.Perf != null).MaxBy(s => s.Start)?.Perf?.Display == "VSync";

    private static string Short(string name) => name.Replace("AMD ", "").Replace("(TM)", "").Trim();
    private static string OnOff(int v) => v != 0 ? "activé" : "désactivé";
    private static string VSyncText(int mode) => mode switch
    {
        0 => "toujours désactivée", 1 => "désactivée sauf si le jeu la demande", 2 => "activée sauf si le jeu la refuse", _ => "toujours activée"
    };

    public static string DirectXSetting(string name) => DirectXPart(RegBackup.Capture("HKCU", DirectXKey, DirectXValue).Data ?? "", name);

    private static string DirectXPart(string all, string name)
    {
        foreach (string part in all.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq > 0 && part[..eq].Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) return part[(eq + 1)..].Trim();
        }
        return "";
    }

    /// <summary>Remplace ou ajoute « nom=valeur; » dans la chaîne des réglages graphiques de Windows.</summary>
    public static string MergeDirectX(string all, string name, string value)
    {
        var parts = all.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0)
            .Where(p => !p.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)).ToList();
        parts.Add($"{name}={value}");
        return string.Join(";", parts) + ";";
    }

    private static int? MultimediaValue(string name)
    {
        var b = RegBackup.Capture("HKLM", MultimediaKey, name);
        return b.Existed && long.TryParse(b.Data, out long v) ? unchecked((int)v) : null;
    }

    /// <summary>État réel de chaque réglage, lu à l'instant.</summary>
    public Dictionary<string, string> Current()
    {
        var d = new Dictionary<string, string>
        {
            ["FreeSyncOff"] = AmdText(AmdSetting.FreeSync, OnOff),
            ["VsrOff"] = AmdText(AmdSetting.Vsr, OnOff),
            ["AntiLagOn"] = AmdText(AmdSetting.AntiLag, OnOff),
            ["AfmfOff"] = AmdText(AmdSetting.FluidMotion, OnOff),
            ["VSyncOff"] = AmdText(AmdSetting.VSyncMode, VSyncText),
            ["EnhancedSyncOff"] = AmdText(AmdSetting.EnhancedSync, OnOff),
            ["ChillOff"] = AmdText(AmdSetting.Chill, OnOff),
            ["RadeonBoost"] = AmdText(AmdSetting.RadeonBoost, OnOff) + (Opt is { RadeonBoost: true, SmartCap: true } ? " (Latency intelligent passe avant)" : ""),
        };
        string vrr = DirectXSetting("VRROptimizeEnable"), swap = DirectXSetting("SwapEffectUpgradeEnable");
        d["WindowsVrrOff"] = vrr == "0" ? "désactivée" : vrr == "1" ? "activée" : "réglage Windows par défaut";
        d["WindowedOptimizations"] = swap == "1" ? "activées" : swap == "0" ? "désactivées" : "réglage Windows par défaut";
        int? resp = MultimediaValue("SystemResponsiveness"), throttle = MultimediaValue("NetworkThrottlingIndex");
        d["Multimedia"] = $"réserve processeur {(resp?.ToString() ?? "20")} % · bridage réseau {(throttle == -1 ? "désactivé" : "actif")}";
        var modes = Screens.ActiveDevices().Select(Screens.GetMode).Where(m => m != null).ToList();
        d["MaxRefresh"] = modes.Count == 0 ? "inconnu" : string.Join(" · ", modes.Select(m => m!.Hz >= m.MaxHz ? $"{m.Hz} Hz (maximum)" : $"{m.Hz} Hz sur {m.MaxHz} possibles"));
        int[]? mouse = Screens.GetMouse();
        d["MouseAccelOff"] = mouse == null ? "inconnu" : mouse[2] == 0 ? "désactivée" : "activée";
        d["GameFocus"] = App.GameBoost.Status.Length > 0 ? App.GameBoost.Status : "aucun jeu en cours";
        d["SmartCap"] = App.GameBoost.Cap.Status.Length > 0 ? App.GameBoost.Cap.Status
            : Amd.Read(AmdSetting.ChillMax).Count > 0 ? "Radeon Chill disponible ; aucune partie en cours" : Amd.Available ? "Radeon Chill indisponible sur cette carte" : "pilote AMD absent";
        d["HardcoreNoIdle"] = NoIdleMode.Active ? "processeur jamais en veille (partie en cours)" : "repos normal du processeur";
        var timer = RegBackup.Capture("HKLM", KernelKey, "GlobalTimerResolutionRequests");
        d["TimerResolution"] = Environment.OSVersion.Version.Build < 22000 ? "Windows 10 : demande globale par défaut"
            : timer.Existed && timer.Data == "1" ? TimerPending ? "autorisé, actif dans les jeux au prochain redémarrage de Windows" : "demandes globales autorisées" : "demandes globales non autorisées (réglage Windows 11 par défaut)";
        d["UsbAwake"] = PowerPlan.GetActive() is Guid plan && PowerPlan.Read(plan, PowerPlan.Usb, PowerPlan.UsbSuspend) is var (ac, _)
            ? ac == 0 ? "veille USB désactivée" : "veille USB activée" : "inconnu";
        var ifaces = ConnectedInterfaces();
        int noDelay = ifaces.Count(k => RegBackup.Capture("HKLM", k, "TCPNoDelay").Data == "1");
        d["NagleOff"] = ifaces.Count == 0 ? "aucune carte réseau connectée" : noDelay == ifaces.Count ? "désactivé" : "actif (réglage Windows par défaut)";
        return d;
    }

    // ───────────── Activation ─────────────
    public List<string> Apply()
    {
        lock (_gate)
        {
            if (_state != null) return LastReport;
            var o = Opt;
            var report = new List<string>();
            var st = new LatencyState { AppliedAt = DateTime.Now };
            Store.SaveJournal(AppPaths.LatencyState, st);
            _state = st;

            if (o.FreeSyncOff) Step(report, "FreeSync / VRR (pilote AMD)", () => SetAmd(st, AmdSetting.FreeSync, 0, OnOff));
            if (o.VsrOff) Step(report, "Virtual Super Resolution", () => SetAmd(st, AmdSetting.Vsr, 0, OnOff));
            if (o.AntiLagOn) Step(report, "Radeon Anti-Lag", () => SetAmd(st, AmdSetting.AntiLag, 1, OnOff));
            if (o.AfmfOff) Step(report, "AMD Fluid Motion Frames", () => SetAmd(st, AmdSetting.FluidMotion, 0, OnOff));
            if (o.VSyncOff) Step(report, "Synchronisation verticale", () => SetAmd(st, AmdSetting.VSyncMode, 0, VSyncText));
            if (o.EnhancedSyncOff) Step(report, "Enhanced Sync", () => SetAmd(st, AmdSetting.EnhancedSync, 0, OnOff));
            if (o.ChillOff) Step(report, "Radeon Chill", () => SetAmd(st, AmdSetting.Chill, 0, OnOff));
            if (BoostWanted(o)) Step(report, "Radeon Boost", () => BoostOn(st));

            if (o.WindowsVrrOff) Step(report, "Fréquence variable de Windows", () => SetDirectX(st, "VRROptimizeEnable", "0", "désactivée"));
            if (o.WindowedOptimizations) Step(report, "Optimisations des jeux fenêtrés", () => SetDirectX(st, "SwapEffectUpgradeEnable", "1", "activées"));

            if (o.Multimedia) Step(report, "Planificateur multimédia", () =>
            {
                if (MultimediaValue("SystemResponsiveness") == 10 && MultimediaValue("NetworkThrottlingIndex") == -1) return "• déjà réglé (réserve 10 %, réseau non bridé)";
                if (!Admin.IsElevated) return "• ignoré (droits administrateur requis)";
                // 10 % est le minimum réellement pris en compte par Windows (0 est traité comme 10).
                SetReg(st, new RegValue("HKLM", MultimediaKey, "SystemResponsiveness", 10));
                SetReg(st, new RegValue("HKLM", MultimediaKey, "NetworkThrottlingIndex", -1));
                return "✓ réserve processeur 10 %, réseau non bridé (effet complet au prochain démarrage de Windows)";
            });

            if (o.MaxRefresh) Step(report, "Fréquence d'affichage", () =>
            {
                var lines = new List<string>();
                foreach (string device in Screens.ActiveDevices())
                {
                    var mode = Screens.GetMode(device);
                    if (mode == null) continue;
                    if (mode.Hz >= mode.MaxHz) { lines.Add($"• déjà au maximum ({mode.Hz} Hz)"); continue; }
                    st.Refresh[device] = mode.Hz;
                    Persist();
                    if (Screens.SetRefresh(device, mode.MaxHz)) lines.Add($"✓ {mode.Hz} → {mode.MaxHz} Hz");
                    else { st.Refresh.Remove(device); lines.Add($"✗ passage à {mode.MaxHz} Hz refusé"); }
                }
                return lines.Count == 0 ? "• aucun écran" : string.Join(" ; ", lines);
            });

            if (o.MouseAccelOff) Step(report, "Accélération de la souris", () =>
            {
                int[]? mouse = Screens.GetMouse();
                if (mouse == null) return "✗ lecture impossible";
                if (mouse[2] == 0) return "• déjà désactivée";
                st.Mouse = mouse;
                Persist();
                return Screens.SetMouse(new[] { 0, 0, 0 }) ? "✓ désactivée" : "✗ refusé par Windows";
            });

            // ───── Entrées et partie en cours ─────
            if (o.UsbAwake) Step(report, "Souris, clavier et manettes USB", () =>
            {
                if (PowerPlan.GetActive() is not Guid active) return "✗ plan d'alimentation illisible";
                // Le plan actif, et celui que le Super Boost remettra en place à sa désactivation : ainsi l'ordre
                // d'activation des deux modes n'a pas d'importance.
                var plans = new List<Guid> { active };
                if (App.Boost.PlanAfterBoost is Guid after && after != active && PowerPlan.List().Contains(after)) plans.Add(after);
                int changed = 0, already = 0;
                foreach (var plan in plans)
                {
                    if (PowerPlan.Read(plan, PowerPlan.Usb, PowerPlan.UsbSuspend) is not var (ac, dc)) continue;
                    if (ac == 0 && dc == 0) { already++; continue; }
                    st.UsbPlans.Add(new UsbBackup { Scheme = plan.ToString(), Ac = ac, Dc = dc });
                    Persist();   // valeur d'origine écrite avant la modification
                    if (PowerPlan.WriteBoth(plan, PowerPlan.Usb, PowerPlan.UsbSuspend, 0, 0)) changed++;
                    else st.UsbPlans.RemoveAll(u => u.Scheme == plan.ToString());
                }
                PowerPlan.SetActive(active);   // relit le plan actif pour appliquer tout de suite
                if (changed == 0) return already > 0 ? "• déjà jamais mis en veille" : "✗ refusé par Windows";
                return "✓ jamais mis en veille (plus de délai au réveil d'un périphérique)"
                    + (plans.Count > 1 ? " — aussi dans le plan que le Super Boost remettra" : "");
            });

            if (o.TimerResolution) Step(report, "Minuteur de Windows en jeu", () =>
            {
                bool win11 = Environment.OSVersion.Version.Build >= 22000;
                string extra = "";
                if (win11)
                {
                    if (!Admin.IsElevated) extra = " — Windows 11 : autorisation globale ignorée (administrateur requis), effet limité";
                    else if (RegBackup.Capture("HKLM", KernelKey, "GlobalTimerResolutionRequests").Data != "1")
                    {
                        SetReg(st, new RegValue("HKLM", KernelKey, "GlobalTimerResolutionRequests", 1));
                        extra = " — Windows 11 : effet sur les jeux après le prochain redémarrage";
                    }
                }
                return "✓ 0,5 ms pendant chaque partie, rendu à la fin" + extra;
            });

            if (o.NagleOff) Step(report, "Réseau (algorithme de Nagle)", () =>
            {
                if (!Admin.IsElevated) return "• ignoré (droits administrateur requis)";
                var ifaces = ConnectedInterfaces();
                if (ifaces.Count == 0) return "• aucune carte réseau connectée";
                foreach (string k in ifaces)
                {
                    SetReg(st, new RegValue("HKLM", k, "TcpAckFrequency", 1));
                    SetReg(st, new RegValue("HKLM", k, "TCPNoDelay", 1));
                }
                return Fmt.Agree(ifaces.Count, $"✓ désactivé sur {ifaces.Count} carte(s) : paquets TCP envoyés sans attente (jeux en ligne en TCP ; complet après redémarrage)");
            });

            if (InGame) Step(report, "En jeu", () =>
            {
                App.GameBoost.Start("latency");
                return "✓ dès qu'un jeu est au premier plan : " + string.Join(", ", new[]
                {
                    o.SmartCap ? "Latency intelligent (Chill réglé en continu quand la carte graphique sature)" : null,
                    o.GameFocus ? "jeu jamais bridé, applications de fond en retrait" : null,
                    o.TimerResolution ? "minuteur 0,5 ms" : null,
                    o.HardcoreNoIdle ? "⚠ processeur jamais en veille (mode hardcore)" : null,
                }.Where(x => x != null));
            });

            Persist();
            LastReport = report;
            Log.Info("Mode latence activé : " + string.Join(" | ", report));
        }
        Changed?.Invoke();
        return LastReport;
    }

    /// <summary>
    /// Début de partie : les réglages du pilote sont relus. Une mise à jour d'Adrenalin, HYPR-RX ou un profil les remet parfois
    /// comme avant alors que Latency s'affiche actif : ils sont reposés. Le profil du jeu est vérifié ensuite. Rend ce qui a été
    /// corrigé, null s'il n'y avait rien.
    /// </summary>
    internal string? Recheck(int pid)
    {
        // Apply et Restore tiennent ce verrou en attendant celui du suivi de partie : ne jamais attendre ici.
        if (!Monitor.TryEnter(_gate)) return null;
        try
        {
            if (_state is not { } st) return null;
            var o = Opt;
            var wanted = new (bool On, AmdSetting Setting, int Value, string Name, Func<int, string> Text)[]
            {
                (o.AntiLagOn, AmdSetting.AntiLag, 1, "Radeon Anti-Lag", OnOff),
                (o.AfmfOff, AmdSetting.FluidMotion, 0, "AMD Fluid Motion Frames", OnOff),
                (o.VSyncOff, AmdSetting.VSyncMode, 0, "Synchronisation verticale", VSyncText),
                (o.EnhancedSyncOff, AmdSetting.EnhancedSync, 0, "Enhanced Sync", OnOff),
                (o.ChillOff, AmdSetting.Chill, 0, "Radeon Chill", OnOff),
            };
            var fixedUp = new List<string>();
            foreach (var w in wanted.Where(w => w.On))
                if (Amd.Read(w.Setting).Any(v => v.Value != w.Value) && SetAmd(st, w.Setting, w.Value, w.Text) is var line && line.Contains('✓')) fixedUp.Add(w.Name);
            if (BoostWanted(o) && Amd.Read(AmdSetting.RadeonBoost).Any(v => v.Value == 0) && BoostOn(st).Contains('✓')) fixedUp.Add("Radeon Boost");
            string? lost = fixedUp.Count == 0 ? null : "réglages perdus depuis l’activation, reposés avant la partie (" + string.Join(", ", fixedUp) + ")";
            string? own = AlignProfile(pid);
            return lost == null ? own : own == null ? lost : lost + " ; " + own;
        }
        catch (Exception e) { Log.Error("Latency / contrôle avant la partie", e); return null; }
        finally { Monitor.Exit(_gate); }
    }

    /// <summary>
    /// Radeon Boost, sans rien faire perdre : le pilote coupe Chill de lui-même quand Boost s'active, Chill est donc coupé et
    /// enregistré avant. Radeon Super Resolution pourrait être coupé de la même façon : Boost n'est alors pas touché.
    /// </summary>
    private string BoostOn(LatencyState st)
    {
        if (Amd.Read(AmdSetting.SuperResolution).Any(v => v.Value != 0)) return "• laissé coupé : Radeon Super Resolution est activé, les deux peuvent s'exclure";
        if (Amd.Read(AmdSetting.RadeonBoost).Any(v => v.Value == 0) && Amd.Read(AmdSetting.Chill).Any(v => v.Value != 0)) SetAmd(st, AmdSetting.Chill, 0, OnOff);
        return SetAmd(st, AmdSetting.RadeonBoost, 1, OnOff);
    }

    /// <summary>Option Radeon Boost changée pendant que le mode est actif : l'effet se voit à l'image, il suit tout de suite.</summary>
    public void BoostChanged()
    {
        lock (_gate)
        {
            if (_state is not { } st) return;
            if (BoostWanted(Opt)) Log.Info("Latency · Radeon Boost : " + BoostOn(st));
            else
            {
                // Chill n'a été coupé que pour Boost quand son option est coupée : il revient après lui.
                foreach (var b in st.Amd.Where(b => b.Setting == AmdSetting.RadeonBoost || b.Setting == AmdSetting.Chill && !Opt.ChillOff)
                    .OrderBy(b => b.Setting == AmdSetting.Chill).ToList())
                {
                    Amd.Write(b.Setting, b.Value, b.Key);
                    if (Amd.Read(b.Setting).FirstOrDefault(x => x.Key == b.Key) is { } now && now.Value != b.Value) { Log.Info($"Latency · {b.Setting} : remise refusée par le pilote."); continue; }
                    st.Amd.Remove(b);
                }
                Persist();
                Log.Info("Latency · Radeon Boost remis comme avant.");
            }
        }
        App.GameBoost.Align();   // partie en cours : son profil AMD Software suit aussi
        Changed?.Invoke();
    }

    private string SetAmd(LatencyState st, AmdSetting setting, int wanted, Func<int, string> describe)
    {
        var values = Amd.Read(setting);
        if (values.Count == 0) return Amd.Available ? "• non pris en charge par ce matériel" : "• ignoré (pilote AMD Adrenalin absent)";
        var lines = new List<string>();
        foreach (var v in values)
        {
            string prefix = values.Count > 1 ? Short(v.Target) + " : " : "";
            if (v.Value == wanted) { lines.Add($"{prefix}• déjà {describe(wanted)}"); continue; }
            st.Amd.Add(new AmdBackup { Setting = setting, Key = v.Key, Target = v.Target, Value = v.Value });
            Persist();
            Amd.Write(setting, wanted, v.Key);
            int now = Amd.Read(setting).FirstOrDefault(x => x.Key == v.Key)?.Value ?? v.Value;
            if (now == wanted) lines.Add($"{prefix}✓ {describe(wanted)} (avant : {describe(v.Value)})");
            else { st.Amd.RemoveAll(b => b.Setting == setting && b.Key == v.Key); lines.Add($"{prefix}✗ refusé par le pilote"); }
        }
        return string.Join(" ; ", lines);
    }

    private string SetDirectX(LatencyState st, string name, string value, string label)
    {
        if (DirectXSetting(name) == value) return $"• déjà {label}";
        var backup = RegBackup.Capture("HKCU", DirectXKey, DirectXValue);
        // Une seule sauvegarde de la chaîne complète, même si deux réglages y sont modifiés.
        if (!st.Registry.Any(b => b.Hive == "HKCU" && b.Key == DirectXKey && b.Name == DirectXValue)) { st.Registry.Add(backup); Persist(); }
        RegBackup.Write(new RegValue("HKCU", DirectXKey, DirectXValue, MergeDirectX(backup.Data ?? "", name, value)));
        return $"✓ {label} (prise en compte au prochain lancement d'un jeu)";
    }

    /// <summary>
    /// Réglages graphiques de Windows à remettre : seulement les nôtres, et seulement s'ils sont encore comme Latency les a
    /// posés. Ce que l'utilisateur a changé entre-temps dans la même chaîne (HDR automatique…) est gardé.
    /// </summary>
    internal static string GiveBackDirectX(string now, string before)
    {
        foreach (var (name, ours) in new[] { ("VRROptimizeEnable", "0"), ("SwapEffectUpgradeEnable", "1") })
        {
            string was = DirectXPart(before, name);
            if (DirectXPart(now, name) != ours || was == ours) continue;
            now = was.Length > 0 ? MergeDirectX(now, name, was)
                : string.Concat(now.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.Trim().StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)).Select(p => p.Trim() + ";"));
        }
        return now;
    }

    private static void RestoreDirectX(RegBackup before)
    {
        string now = RegBackup.Capture("HKCU", DirectXKey, DirectXValue).Data ?? "", back = GiveBackDirectX(now, before.Data ?? "");
        if (back.Length == 0 && !before.Existed) before.Restore();   // la valeur n'existait pas : retirée
        else if (back != now) RegBackup.Write(new RegValue("HKCU", DirectXKey, DirectXValue, back));
    }

    private void SetReg(LatencyState st, RegValue value)
    {
        st.Registry.Add(RegBackup.Capture(value.Hive, value.Key, value.Name));
        Persist();
        RegBackup.Write(value);
    }

    // ───────────── Désactivation ─────────────
    public List<string> Restore()
    {
        var report = new List<string>();
        lock (_gate)
        {
            var st = _state;
            if (st == null) return report;
            bool allOk = true;
            App.GameBoost.Stop("latency");   // jeu, applications de fond et minuteur rendus (sauf ce que le Super Boost garde)
            AmdGameProfile.Restore();        // profils AMD des jeux : remis à l'identique

            // Ancien format (une seule sauvegarde, versions 1.35-1.36) repris dans la liste.
            if (Guid.TryParse(st.UsbScheme, out Guid legacy) && !st.UsbPlans.Any(u => u.Scheme == legacy.ToString()))
                st.UsbPlans.Add(new UsbBackup { Scheme = legacy.ToString(), Ac = st.UsbAc, Dc = st.UsbDc });
            if (st.UsbPlans.Count > 0) Step(report, "Veille USB", () =>
            {
                int restored = 0, gone = 0;
                var existing = PowerPlan.List();
                Guid? active = PowerPlan.GetActive();
                foreach (var u in st.UsbPlans)
                {
                    if (!Guid.TryParse(u.Scheme, out Guid plan) || !existing.Contains(plan)) { gone++; continue; }   // plan temporaire supprimé
                    bool ok = PowerPlan.WriteBoth(plan, PowerPlan.Usb, PowerPlan.UsbSuspend, u.Ac, u.Dc);
                    allOk &= ok;
                    if (ok) restored++;
                    if (active == plan) PowerPlan.SetActive(plan);
                }
                return restored > 0 ? Fmt.Agree(restored, $"✓ réglage d'origine rétabli ({restored} plan(s))") : gone > 0 ? "• plan temporaire supprimé entre-temps : rien à remettre" : "✗ refusé par Windows";
            });

            if (st.Amd.Count > 0) Step(report, "Pilote AMD", () =>
            {
                int n = 0; var failed = new List<string>();
                foreach (var b in Enumerable.Reverse(st.Amd))
                {
                    Amd.Write(b.Setting, b.Value, b.Key);
                    var now = Amd.Read(b.Setting).FirstOrDefault(x => x.Key == b.Key);
                    // Écran ou carte absent au moment de la restauration : rien à remettre.
                    if (now == null || now.Value == b.Value) n++; else failed.Add(b.Setting.ToString());
                }
                allOk &= failed.Count == 0;
                return failed.Count == 0 ? Fmt.Agree(n, $"✓ {n} réglage(s) remis à {(n > 1 ? "leur" : "sa")} valeur d'origine") : "✗ non restauré : " + string.Join(", ", failed);
            });

            if (st.Registry.Count > 0) Step(report, "Windows", () =>
            {
                int n = 0;
                foreach (var b in Enumerable.Reverse(st.Registry))
                {
                    try { if (b.Name == DirectXValue) RestoreDirectX(b); else b.Restore(); n++; }
                    catch (Exception e) { allOk = false; Log.Error($"Restauration {b.Key}\\{b.Name}", e); }
                }
                return n == st.Registry.Count ? Fmt.Agree(n, $"✓ {n} valeur(s) du registre remise(s) à l'état d'origine") : "✗ restauration partielle (droits administrateur requis ?)";
            });

            if (st.Refresh.Count > 0) Step(report, "Fréquence d'affichage", () =>
            {
                // Écran débranché entre-temps : rien à remettre (sinon le mode resterait actif pour toujours).
                var present = Screens.ActiveDevices();
                int done = 0, gone = 0, failed = 0;
                foreach (var (device, hz) in st.Refresh)
                {
                    if (!present.Contains(device, StringComparer.OrdinalIgnoreCase)) gone++;
                    else if (Screens.SetRefresh(device, hz)) done++;
                    else failed++;
                }
                allOk &= failed == 0;
                return failed > 0 ? Fmt.Agree(failed, $"✗ refusé par Windows sur {failed} écran(s)")
                    : done > 0 ? "✓ fréquence d'origine rétablie" : "• écran débranché entre-temps : rien à remettre";
            });

            if (st.Mouse != null) Step(report, "Souris", () =>
            {
                bool ok = Screens.SetMouse(st.Mouse);
                allOk &= ok;
                return ok ? "✓ accélération d'origine rétablie" : "✗ refusé par Windows";
            });

            if (report.Count == 0) report.Add("Rien à restaurer : tout était déjà réglé avant l'activation.");
            if (allOk)
            {
                try { File.Delete(AppPaths.LatencyState); } catch { }
                _state = null;
            }
            else Persist();   // on garde l'état : une nouvelle désactivation réessaiera
            LastReport = report;
            Log.Info("Mode latence désactivé : " + string.Join(" | ", report));
        }
        Changed?.Invoke();
        return report;
    }

    private static void Step(List<string> report, string label, Func<string> action)
    {
        try { report.Add($"{label} : {action()}"); }
        catch (Exception e)
        {
            Log.Error("Latence / " + label, e);
            report.Add($"{label} : ✗ {e.Message}");
        }
    }
}
