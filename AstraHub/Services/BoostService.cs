using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Contrôle des services Windows via le gestionnaire de services (sans dépendance externe).</summary>
public static class ServiceControl
{
    /// <summary>État du service (1 = arrêté, 4 = en cours…), ou null s'il n'existe pas.</summary>
    public static uint? State(string name)
    {
        IntPtr scm = Native.OpenSCManagerW(null, null, Native.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return null;
        try
        {
            IntPtr svc = Native.OpenServiceW(scm, name, Native.SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return null;
            try { return Native.QueryServiceStatus(svc, out var st) ? st.dwCurrentState : null; }
            finally { Native.CloseServiceHandle(svc); }
        }
        finally { Native.CloseServiceHandle(scm); }
    }

    public static string DisplayName(string name)
    {
        IntPtr scm = Native.OpenSCManagerW(null, null, Native.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return name;
        try
        {
            var sb = new StringBuilder(512);
            uint size = (uint)sb.Capacity;
            return Native.GetServiceDisplayNameW(scm, name, sb, ref size) ? sb.ToString() : name;
        }
        finally { Native.CloseServiceHandle(scm); }
    }

    public static bool Stop(string name, int timeoutMs = 12000) => Change(name, false, timeoutMs);
    public static bool Start(string name, int timeoutMs = 12000) => Change(name, true, timeoutMs);

    private static bool Change(string name, bool start, int timeoutMs)
    {
        IntPtr scm = Native.OpenSCManagerW(null, null, Native.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        try
        {
            IntPtr svc = Native.OpenServiceW(scm, name, Native.SERVICE_QUERY_STATUS | (start ? Native.SERVICE_START : Native.SERVICE_STOP));
            if (svc == IntPtr.Zero) return false;
            try
            {
                uint wanted = start ? Native.SERVICE_RUNNING : Native.SERVICE_STOPPED;
                if (Native.QueryServiceStatus(svc, out var st) && st.dwCurrentState == wanted) return true;
                bool sent = start ? Native.StartServiceW(svc, 0, IntPtr.Zero) : Native.ControlService(svc, Native.SERVICE_CONTROL_STOP, out st);
                if (!sent)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (!(start && err == 1056)) return false; // 1056 = déjà démarré
                }
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < timeoutMs)
                {
                    if (Native.QueryServiceStatus(svc, out st) && st.dwCurrentState == wanted) return true;
                    Thread.Sleep(200);
                }
                return false;
            }
            finally { Native.CloseServiceHandle(svc); }
        }
        finally { Native.CloseServiceHandle(scm); }
    }
}

/// <summary>Plans d'alimentation (powrprof.dll).</summary>
public static class PowerPlan
{
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    public static Guid? GetActive()
    {
        if (Native.PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr) != 0 || ptr == IntPtr.Zero) return null;
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { Native.LocalFree(ptr); }
    }

    public static bool SetActive(Guid scheme) => Native.PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0;

    /// <summary>
    /// Vrai si la « personnalité » du plan est « Haute performance » sur secteur : c'est le cas de
    /// « Performances élevées », de « Performances optimales » et de toutes leurs copies, quel que soit leur GUID.
    /// (0 = économie d'énergie, 1 = haute performance, 2 = utilisation normale.)
    /// </summary>
    public static bool IsPerformancePlan(Guid scheme)
    {
        Guid noSubGroup = new("fea3413e-7e05-4911-9a71-700331f1c294");
        Guid personality = new("245d8541-3943-4422-b025-13a784f679b7");
        return Native.PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref noSubGroup, ref personality, out uint value) == 0 && value == 1;
    }

    public static List<Guid> List()
    {
        var list = new List<Guid>();
        for (uint i = 0; i < 64; i++)
        {
            Guid g = Guid.Empty; uint size = 16;
            if (Native.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16 /*ACCESS_SCHEME*/, i, ref g, ref size) != 0) break;
            list.Add(g);
        }
        return list;
    }

    public static string Name(Guid scheme)
    {
        uint size = 0;
        Native.PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, null, ref size);
        if (size == 0) return scheme.ToString();
        byte[] buffer = new byte[size];
        return Native.PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == 0
            ? Encoding.Unicode.GetString(buffer).TrimEnd('\0') : scheme.ToString();
    }

    public static Guid? Duplicate(Guid source)
    {
        IntPtr dest = IntPtr.Zero;
        if (Native.PowerDuplicateScheme(IntPtr.Zero, ref source, ref dest) != 0 || dest == IntPtr.Zero) return null;
        try { return Marshal.PtrToStructure<Guid>(dest); }
        finally { Native.LocalFree(dest); }
    }

    public static bool Delete(Guid scheme) => Native.PowerDeleteScheme(IntPtr.Zero, ref scheme) is 0 or 2;

    public static bool Write(Guid scheme, Guid subGroup, Guid setting, uint value) =>
        Native.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, value) == 0
        & Native.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, value) == 0;

    public static void Rename(Guid scheme, string name)
    {
        byte[] buffer = Encoding.Unicode.GetBytes(name + "\0");
        Native.PowerWriteFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, (uint)buffer.Length);
    }

    // Réglages du processeur et du PCI Express (GUID publics de Windows, visibles avec « powercfg /q »).
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid MinState = new("893dee8e-2bef-41e0-89c6-b55d0929964c");      // état minimal du processeur (%)
    private static readonly Guid MinCores = new("0cc5b647-c1df-4637-891a-dec35c318583");      // cœurs non parqués minimum (%)
    private static readonly Guid BoostMode = new("be337238-0d82-4146-a960-4f3749d470c7");     // mode de boost (2 = agressif)
    private static readonly Guid Epp = new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");           // préférence énergie/perf (0 = performances)
    private static readonly Guid Pcie = new("501a4d13-42af-4429-9fd1-a8218c268e20");
    private static readonly Guid Aspm = new("ee12f906-d277-404b-b6da-e5fa1a576df5");          // économie du lien PCIe (0 = désactivée)

    /// <summary>
    /// Plan « AstraHub Super Boost » : copie de « Performances élevées », processeur jamais ralenti (état minimal 100 %),
    /// aucun cœur parqué, boost agressif, préférence performances, lien PCI Express (carte graphique) sans mise en veille.
    /// C'est une copie : elle est supprimée à la fin et le plan d'origine n'est jamais modifié.
    /// </summary>
    public static Guid? CreateTuned(bool parkCores)
    {
        Guid? created = Duplicate(HighPerformance);
        if (created is not Guid g) return null;
        Rename(g, "AstraHub Super Boost");
        Write(g, Processor, MinState, 100);
        if (!parkCores) Write(g, Processor, MinCores, 100);
        Write(g, Processor, BoostMode, 2);
        Write(g, Processor, Epp, 0);
        Write(g, Pcie, Aspm, 0);
        Write(g, Usb, UsbSuspend, 0);
        return g;
    }

    // Veille sélective USB (0 = désactivée) : souris, clavier et manettes ne s'endorment jamais.
    public static readonly Guid Usb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    public static readonly Guid UsbSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

    public static (uint Ac, uint Dc)? Read(Guid scheme, Guid subGroup, Guid setting)
    {
        if (Native.PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, out uint ac) != 0) return null;
        if (Native.PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, out uint dc) != 0) dc = ac;
        return (ac, dc);
    }

    public static bool WriteBoth(Guid scheme, Guid subGroup, Guid setting, uint ac, uint dc) =>
        Native.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, ac) == 0
        & Native.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, dc) == 0;

    /// <summary>
    /// Processeurs AMD X3D à deux puces (7900X3D, 7950X3D, 9900X3D, 9950X3D) : le pilote AMD envoie les jeux sur la puce à
    /// cache 3D en parquant l'autre, avec le plan « Utilisation normale ». Changer de plan ou interdire le parcage
    /// enverrait des jeux sur la mauvaise puce : on garde le plan d'origine.
    /// </summary>
    public static bool IsDualCcdX3d(string cpuName) =>
        Regex.IsMatch(cpuName, @"\b(79[05]0|99[05]0)X3D\b", RegexOptions.IgnoreCase);
}

/// <summary>Tout ce que le boost a modifié, écrit sur disque avant chaque changement.</summary>
public class BoostState
{
    public bool Adaptive { get; set; }
    public bool RestorePending { get; set; }
    public DateTime AppliedAt { get; set; }
    public string? PreviousPowerScheme { get; set; }
    public string? CreatedPowerScheme { get; set; }
    public List<RegBackup> Registry { get; set; } = new();
    public List<string> StoppedServices { get; set; } = new();
    public List<string> ClosedApps { get; set; } = new();
    /// <summary>Limite de puissance d'origine des cartes AMD montées au maximum (option hardcore).</summary>
    public List<GpuPowerBackup> GpuPower { get; set; } = new();
}

public class GpuPowerBackup
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public int Value { get; set; }
}

/// <summary>
/// Mode Super Boost. Chaque réglage d'origine est sauvegardé dans boost_state.json AVANT d'être modifié ;
/// la désactivation (ou le prochain démarrage après un plantage) restaure tout. Aucun type de démarrage de
/// service n'est modifié : un simple redémarrage de Windows suffit aussi à tout remettre en route.
/// </summary>
public class BoostService
{
    private readonly object _gate = new();
    private BoostState? _state;
    private readonly string _journal;
    public BoostService() : this(AppPaths.BoostState) { }
    internal BoostService(string journal) => _journal = journal;

    private volatile BoostStatus _status;
    public BoostStatus Status => _status;
    public bool IsActive => Status == BoostStatus.Active;
    public bool Adaptive => _state?.Adaptive == true;
    internal bool IsTrialPlan(Guid? plan) => plan.HasValue && Guid.TryParse(_state?.CreatedPowerScheme, out var trial) && trial == plan;
    public bool NeedsRestore => Status != BoostStatus.Off;
    public string Label => Status switch
    {
        BoostStatus.Active => $"Actif depuis {ActiveSince:HH:mm}",
        BoostStatus.Restoring => "Restauration en cours…",
        BoostStatus.Incomplete => "Restauration incomplète",
        _ => "Désactivé"
    };
    public string ResultText => Status == BoostStatus.Incomplete
        ? "Super Boost • restauration incomplète. Réessayez depuis Super Boost."
        : LastReport.FirstOrDefault(x => x.StartsWith("✗")) ?? "Super Boost • " + Label;

    /// <summary>Plan d'alimentation qui reviendra quand le Super Boost sera désactivé (null : aucun changement de plan).</summary>
    public Guid? PlanAfterBoost => Guid.TryParse(_state?.PreviousPowerScheme, out Guid g) ? g : null;
    public DateTime? ActiveSince => _state?.AppliedAt;
    public List<string> LastReport { get; private set; } = new();
    public event Action? Changed;

    private void Persist() { if (_state != null) Store.SaveJournal(_journal, _state); }

    /// <summary>
    /// Au démarrage : si un boost était resté actif (plantage, coupure), on restaure. Hors du fil d'interface : relancer
    /// les services attend jusqu'à 12 s chacun, et AstraHub restait figé au démarrage pendant ce temps.
    /// </summary>
    public bool RecoverIfNeeded()
    {
        if (!File.Exists(_journal)) return false;
        lock (_gate) _status = BoostStatus.Restoring;
        Task.Run(() => { try { Restore(relaunchApps: false); } catch (Exception e) { Log.Error("Super Boost resté actif / restauration", e); } });
        return true;
    }

    /// <summary>
    /// Option « garder actif » : un Super Boost resté actif à la fermeture d'AstraHub est repris tel quel.
    /// Après un redémarrage de Windows, les services qu'il avait arrêtés ont redémarré : ils sont de nouveau arrêtés.
    /// </summary>
    public bool ResumeIfNeeded()
    {
        if (!File.Exists(_journal)) return false;
        lock (_gate)
        {
            try { _state = ReadState(); }
            catch (Exception ex) { Log.Error("Reprise impossible", ex); return RecoverIfNeeded(); }
            if (_state.RestorePending) return RecoverIfNeeded();
            _status = BoostStatus.Active;
            // Arrêt brutal pendant une partie : ce que les essais avaient posé est rendu, et le mode adaptatif continue.
            if (Adaptive)
            {
                try { if (!EndTrials()) return RecoverIfNeeded(); }
                catch (JournalException ex) { Log.Error("Reprise des essais", ex); return RecoverIfNeeded(); }
            }
            var o = App.Settings.Boost;
            if (Adaptive || o.GameFocus || o.BackgroundEco || o.StandbyPurge) App.GameBoost.Start("boost", this);
        }
        Changed?.Invoke();
        // Services arrêtés de nouveau hors du fil d'interface : jusqu'à 12 s chacun, pendant lesquelles AstraHub
        // restait figé au démarrage (10 s le 10/12 pour 2 services).
        Task.Run(() =>
        {
            try
            {
                lock (_gate)
                {
                    if (!IsActive || _state is not { } st) return;   // Super Boost désactivé entre-temps
                    var report = new List<string> { $"Super Boost repris : actif depuis le {st.AppliedAt:dd/MM à HH:mm}" };
                    if (Admin.IsElevated)
                    {
                        int again = 0;
                        foreach (string svc in st.StoppedServices)
                            if (ServiceControl.State(svc) == Native.SERVICE_RUNNING && ServiceControl.Stop(svc)) again++;
                        if (again > 0) report.Add(Fmt.Agree(again, $"Services : ✓ {again} service(s) de nouveau arrêté(s) (ils avaient redémarré avec Windows)"));
                    }
                    LastReport = report;
                    Log.Info(string.Join(" | ", report));
                }
                Changed?.Invoke();
            }
            catch (Exception e) { Log.Error("Reprise du Super Boost", e); }
        });
        return true;
    }

    private BoostState ReadState()
    {
        var st = Store.ReadJournal<BoostState>(_journal);
        if (st.AppliedAt == default || st.Registry == null || st.GpuPower == null || st.StoppedServices == null || st.ClosedApps == null)
            throw new InvalidDataException("Journal de restauration invalide.");
        return st;
    }

    public List<string> Apply()
    {
        lock (_gate)
        {
            if (NeedsRestore) return LastReport;
            if (File.Exists(_journal))
            {
                _status = BoostStatus.Incomplete;
                LastReport = ["✗ Un journal existe déjà. Restaurez les réglages avant une nouvelle activation."];
                Changed?.Invoke();
                return LastReport;
            }
            try { return ApplyCore(); }
            catch (Exception e)
            {
                Log.Error("Activation interrompue", e);
                Restore();
                LastReport.Insert(0, "✗ Activation annulée. " + e.Message);
                Changed?.Invoke();
                return LastReport;
            }
        }
    }

    private List<string> ApplyCore()
    {
        lock (_gate)
        {
            if (_state != null) return LastReport;
            var o = App.Settings.Boost;
            var report = new List<string>();
            var st = new BoostState { AppliedAt = DateTime.Now, RestorePending = true, Adaptive = o.Adaptive };
            Store.SaveJournal(_journal, st);
            _state = st;

            if (st.Adaptive)
            {
                App.GameBoost.Start("boost", this);
                report.Add("Adaptatif · essais locaux et réversibles pendant le jeu. Aucun réglage manuel appliqué au démarrage.");
            }
            else ApplyManual(st, report);
            st.RestorePending = false;
            Persist();
            _status = BoostStatus.Active;
            LastReport = report;
            Log.Info("Super Boost activé · " + string.Join(" | ", report));
        }
        Changed?.Invoke();
        return LastReport;
    }

    private void ApplyManual(BoostState st, List<string> report)
    {
            var o = App.Settings.Boost;
            // 1) Plan « AstraHub Super Boost » : processeur à pleine vitesse en permanence (1 % low, tâches lourdes)
            if (o.PowerPlan) Step(report, "Plan d'alimentation", () =>
            {
                Guid? active = PowerPlan.GetActive();
                if (active == null) return "✗ plan initial illisible, modification ignorée";
                string cpu = PcProfile.Current.Cpu;
                if (PowerPlan.IsDualCcdX3d(cpu))
                    return $"• plan d'origine conservé : sur le {cpu.Replace("AMD ", "").Replace(" 8-Core Processor", "").Trim()}, le pilote AMD place lui-même les jeux sur la puce à cache 3D";
                Guid? created = PowerPlan.CreateTuned(parkCores: false);
                if (created is not Guid target) return "✗ plan « Performances élevées » indisponible sur ce PC";
                st.CreatedPowerScheme = target.ToString();
                st.PreviousPowerScheme = active?.ToString();
                Persist();
                return PowerPlan.SetActive(target) && PowerPlan.GetActive() == target
                    ? $"✓ AstraHub Super Boost : processeur jamais ralenti, aucun cœur en veille, boost agressif, carte graphique sans mise en veille du lien PCIe (avant : {(active is Guid a ? PowerPlan.Name(a) : "?")})"
                    : "✗ Windows a refusé le changement de plan";
            });

            // 2) Mode Jeu de Windows
            if (o.GameMode) Step(report, "Mode Jeu", () =>
            {
                SetReg(st, new RegValue("HKCU", @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1));
                SetReg(st, new RegValue("HKCU", @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1));
                return "✓ activé";
            });

            // 3) Enregistrement en arrière-plan (Game DVR)
            if (o.DisableGameDvr) Step(report, "Enregistrement en arrière-plan", () =>
            {
                SetReg(st, new RegValue("HKCU", @"System\GameConfigStore", "GameDVR_Enabled", 0));
                SetReg(st, new RegValue("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0));
                return "✓ désactivé pendant le boost";
            });

            // 4) Préférence GPU « hautes performances » pour les exécutables des jeux
            if (o.GpuPreference) Step(report, "Carte graphique", () =>
            {
                var exes = App.Library.Snapshot().SelectMany(g => g.Executables.Append(g.ExePath))
                    .Where(e => e.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                foreach (string exe in exes)
                    SetReg(st, new RegValue("HKCU", @"Software\Microsoft\DirectX\UserGpuPreferences", exe, "GpuPreference=2;"));
                return Fmt.Agree(exes.Count, $"✓ GPU hautes performances pour {exes.Count} exécutable(s) de jeu");
            });

            // 4 bis) Hardcore : limite de puissance de la carte AMD au maximum autorisé par AMD. C'est le seul réglage qui
            // donne des images en plus quand la carte graphique est à 100 % ; tout le reste agit sur le processeur et Windows.
            if (o.GpuPower) Step(report, "Puissance de la carte graphique", () =>
            {
                var cards = Amd.ReadPowerLimits();
                if (cards.Count == 0) return Amd.Available ? "• réglage de puissance non proposé par cette carte" : "• carte AMD Radeon dédiée requise";
                var lines = new List<string>();
                foreach (var c in cards)
                {
                    string who = cards.Count > 1 ? Short(c.Target) + " : " : "";
                    if (c.Value >= c.Max) { lines.Add($"{who}• déjà au maximum ({Pct(c.Value)})"); continue; }
                    st.GpuPower.Add(new GpuPowerBackup { Key = c.Key, Name = c.Target, Value = c.Value });
                    Persist();   // valeur d'origine écrite avant la modification
                    try
                    {
                        if (!Recovery.SetPower(c.Max, () => Amd.ReadPowerLimits().FirstOrDefault(x => x.Key == c.Key)?.Value,
                            value => Amd.WritePowerLimit(c.Key, value)))
                            throw new IOException("Puissance AMD non confirmée.");
                    }
                    catch (Exception e) { throw new BoostApplyException("Puissance AMD non confirmée. Retour aux réglages initiaux.", e); }
                    lines.Add($"{who}✓ {Pct(c.Max)} de puissance (avant : {Pct(c.Value)})");
                }
                return string.Join(" ; ", lines);
            });

            // 5) Services non essentiels (arrêt temporaire, type de démarrage inchangé)
            if (o.StopServices) Step(report, "Services", () =>
            {
                if (!Admin.IsElevated) return "• ignoré (droits administrateur requis)";
                int stopped = 0; var failed = new List<string>();
                foreach (var svc in o.Services.Where(s => s.Enabled))
                {
                    if (ServiceControl.State(svc.Name) != Native.SERVICE_RUNNING) continue;
                    st.StoppedServices.Add(svc.Name);
                    Persist();
                    if (ServiceControl.Stop(svc.Name)) stopped++;
                    else { failed.Add(svc.Name); if (ServiceControl.State(svc.Name) == Native.SERVICE_RUNNING) st.StoppedServices.Remove(svc.Name); }
                }
                return Fmt.Agree(stopped, $"✓ {stopped} service(s) arrêté(s)") + (failed.Count > 0 ? $" — refusé par Windows : {string.Join(", ", failed)}" : "");
            });

            // 6) Applications d'arrière-plan
            if (o.CloseApps) Step(report, "Applications d'arrière-plan", () =>
            {
                int closed = 0;
                foreach (var app in o.Apps.Where(a => a.Enabled))
                {
                    string name = Path.GetFileNameWithoutExtension(app.Name.Trim());
                    if (name.Length == 0 || RamCleaner.Critical.Contains(name) || name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var p in Process.GetProcessesByName(name))
                    {
                        using (p)
                        {
                            try
                            {
                                if (p.Id == Environment.ProcessId || App.Launcher.RunningPids.ContainsKey(p.Id)) continue;
                                string? path = ProcessUtil.GetPath(p.Id);
                                if (path == null) continue;
                                if (!st.ClosedApps.Contains(path, StringComparer.OrdinalIgnoreCase)) { st.ClosedApps.Add(path); Persist(); }
                                if (p.MainWindowHandle != IntPtr.Zero && p.CloseMainWindow() && p.WaitForExit(1500)) { closed++; continue; }
                                p.Kill();
                                closed++;
                            }
                            catch (Exception e) when (e is not JournalException) { Log.Info($"Fermeture de {name} impossible : {e.Message}"); }
                        }
                    }
                }
                return Fmt.Agree(closed, $"✓ {closed} processus fermé(s)");
            });

            // 7) Mémoire
            if (o.FreeRam) Step(report, "Mémoire", () =>
            {
                var r = App.CleanRam();
                return $"✓ {Fmt.Bytes(Math.Max(0, r.Freed))} libérés ({r.Trimmed} processus réduits)";
            });

            // 8) En jeu : surveillance du jeu en cours (rendu automatiquement à la fin de chaque partie)
            if (o.GameFocus || o.BackgroundEco || o.StandbyPurge) Step(report, "En jeu", () =>
            {
                App.GameBoost.Start("boost", this);
                var parts = new List<string>();
                if (o.GameFocus) parts.Add("jeu jamais bridé");
                if (o.BackgroundEco) parts.Add("applications de fond en retrait");
                if (o.StandbyPurge) parts.Add(Admin.IsElevated ? "mémoire en attente vidée si besoin" : "vidage mémoire ignoré (administrateur requis)");
                return "✓ dès qu'un jeu est au premier plan : " + string.Join(", ", parts);
            });

    }

    // ───────────── Essais du mode adaptatif ─────────────
    // Tick tient le verrou du jeu. Ne jamais attendre ici si Restore tient déjà celui du service.
    // Un essai coupe et remet son réglage toutes les quelques secondes : la valeur d'origine est notée une seule fois dans
    // le journal, avant le premier changement, et n'en sort qu'à la fin (EndTrials).

    /// <summary>La limite de puissance peut-elle être montée ? (null : oui, sinon la raison)</summary>
    internal static string? PowerRefusal()
    {
        var limits = Amd.ReadPowerLimits();
        return limits.Count == 0 ? "réglage non proposé par cette carte" : limits.All(c => c.Value >= c.Max) ? "déjà au maximum" : null;
    }

    private static bool WritePower(string key, int value) =>
        Recovery.SetPower(value, () => Amd.ReadPowerLimits().FirstOrDefault(c => c.Key == key)?.Value, v => Amd.WritePowerLimit(key, v));

    /// <summary>Limite de puissance au maximum (true) ou valeur d'origine remise (false) pendant une partie.</summary>
    internal bool TrialPower(bool enable)
    {
        if (!Monitor.TryEnter(_gate)) return false;
        try
        {
            if (!IsActive || _state is not { Adaptive: true } st) return false;
            if (!enable) return st.GpuPower.All(b => WritePower(b.Key, b.Value));
            var cards = Amd.ReadPowerLimits().Where(c => c.Value < c.Max).ToList();
            if (cards.Count == 0) return false;
            if (st.GpuPower.Count == 0)
            {
                st.GpuPower.AddRange(cards.Select(c => new GpuPowerBackup { Key = c.Key, Name = c.Target, Value = c.Value }));
                Persist();
            }
            // Valeur changée à la main pendant la partie (Adrenalin) : elle n'est plus celle qu'on saurait remettre.
            if (cards.Any(c => st.GpuPower.FirstOrDefault(b => b.Key == c.Key)?.Value != c.Value)) return false;
            return cards.All(c => WritePower(c.Key, c.Max));
        }
        finally { Monitor.Exit(_gate); }
    }

    internal bool TrialPlan(bool enable)
    {
        if (!Monitor.TryEnter(_gate)) return false;
        try
        {
            if (!IsActive || _state is not { Adaptive: true } st) return false;
            if (!enable)
            {
                if (st.CreatedPowerScheme == null) return true;
                if (!Guid.TryParse(st.PreviousPowerScheme, out var previous) || PowerPlan.GetActive() is not Guid current) return false;
                return !IsTrialPlan(current) || PowerPlan.SetActive(previous) && PowerPlan.GetActive() == previous;
            }
            if (PowerPlan.GetActive() is not Guid original) return false;
            if (Guid.TryParse(st.CreatedPowerScheme, out var ready))
            {
                // Plan changé à la main entre deux blocs : c'est désormais lui qu'il faudrait remettre, l'essai s'arrête.
                if (original != PlanAfterBoost) return original == ready;
                return PowerPlan.SetActive(ready) && PowerPlan.GetActive() == ready;
            }
            if (PowerPlan.IsDualCcdX3d(PcProfile.Current.Cpu) || PowerPlan.CreateTuned(false) is not Guid trial) return false;
            st.PreviousPowerScheme = original.ToString();
            st.CreatedPowerScheme = trial.ToString();
            Persist();
            return PowerPlan.GetActive() == original && PowerPlan.SetActive(trial) && PowerPlan.GetActive() == trial;
        }
        finally { Monitor.Exit(_gate); }
    }

    /// <summary>Fin des essais : plan temporaire supprimé, valeurs de la carte remises, journal remis au propre.</summary>
    internal bool EndTrials()
    {
        if (!Monitor.TryEnter(_gate)) return false;
        try
        {
            // Pendant Restore, le service reprend tout lui-même à partir du journal.
            if (_status == BoostStatus.Restoring || _state is not { Adaptive: true } st) return true;
            if (st.CreatedPowerScheme == null && st.GpuPower.Count == 0) return true;
            bool ok = true;
            foreach (var b in st.GpuPower.ToArray())
                if (WritePower(b.Key, b.Value)) st.GpuPower.Remove(b); else ok = false;
            if (st.CreatedPowerScheme != null)
            {
                if (TrialPlan(false) && Guid.TryParse(st.CreatedPowerScheme, out var temporary) && PowerPlan.Delete(temporary))
                    st.PreviousPowerScheme = st.CreatedPowerScheme = null;
                else ok = false;
            }
            Persist();
            return ok;
        }
        finally { Monitor.Exit(_gate); }
    }

    public List<string> Restore(bool relaunchApps = true)
    {
        lock (_gate)
        {
            if (_state == null && !NeedsRestore) return LastReport;
            var report = new List<string>();
            _status = BoostStatus.Restoring;
            Changed?.Invoke();
            try
            {
                var st = _state ??= ReadState();
                st.RestorePending = true;
                // En cas de disque plein, tenter quand même le retour avec le journal existant.
                try { Persist(); } catch (JournalException e) { Log.Error("Marquage de la restauration", e); }
                bool allOk = true;
                void Attempt(string label, Func<bool> restore)
                {
                    try
                    {
                        if (!restore()) throw new IOException("état d’origine non confirmé");
                        report.Add("✓ " + label);
                    }
                    catch (Exception e)
                    {
                        allOk = false;
                        Log.Error(label, e);
                        report.Add("✗ " + label + " — " + e.Message);
                    }
                }
                Attempt("Surveillance du jeu", () => { App.GameBoost.Stop("boost"); return true; });
                if (st.PreviousPowerScheme != null || st.CreatedPowerScheme != null)
                    Attempt("Plan d’alimentation", () =>
                    {
                        if (!Guid.TryParse(st.PreviousPowerScheme, out Guid prev)) return false;
                        if (st.Adaptive && (!Guid.TryParse(st.CreatedPowerScheme, out _) || PowerPlan.GetActive() == null)) return false;
                        if ((!st.Adaptive || IsTrialPlan(PowerPlan.GetActive())) &&
                            (!PowerPlan.SetActive(prev) || PowerPlan.GetActive() != prev)) return false;
                        if (st.CreatedPowerScheme != null && (!Guid.TryParse(st.CreatedPowerScheme, out Guid created) || !PowerPlan.Delete(created)))
                        {
                            return false;
                        }
                        st.PreviousPowerScheme = st.CreatedPowerScheme = null;
                        return true;
                    });
                foreach (var b in st.GpuPower.ToArray())
                    Attempt("Puissance AMD • " + b.Name, () =>
                    {
                        if (!Recovery.SetPower(b.Value, () => Amd.ReadPowerLimits().FirstOrDefault(x => x.Key == b.Key)?.Value,
                            value => Amd.WritePowerLimit(b.Key, value))) return false;
                        return st.GpuPower.Remove(b);
                    });
                foreach (var b in st.Registry.AsEnumerable().Reverse().ToArray())
                    Attempt("Registre • " + b.Name, () =>
                    {
                        b.Restore();
                        var actual = RegBackup.Capture(b.Hive, b.Key, b.Name);
                        if (actual.Existed != b.Existed || (b.Existed && (actual.Kind != b.Kind || actual.Data != b.Data))) return false;
                        return st.Registry.Remove(b);
                    });
                foreach (string svc in st.StoppedServices.ToArray())
                    Attempt("Service • " + svc, () => ServiceControl.Start(svc) && st.StoppedServices.Remove(svc));

                if (st.ClosedApps.Count > 0 && relaunchApps && App.Settings.Boost.RelaunchApps) Step(report, "Applications", () =>
                {
                    int n = 0, store = 0;
                    foreach (string path in st.ClosedApps)
                    {
                        if (path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\SystemApps\", StringComparison.OrdinalIgnoreCase))
                        {
                            store++;   // applis du Store (Mobile connecté, Widgets…) : Windows les relance à la demande
                            continue;
                        }
                        if (!File.Exists(path)) continue;
                        string args = Path.GetFileName(path).Equals("OneDrive.exe", StringComparison.OrdinalIgnoreCase) ? "/background" : "";
                        if (Admin.StartUnelevated(path, args, Path.GetDirectoryName(path))) n++;
                    }
                    return Fmt.Agree(n, $"✓ {n} application(s) relancée(s)") + (store > 0 ? Fmt.Agree(store, $", {store} appli(s) du Store laissée(s) à Windows, qui les relance à la demande") : "");
                });

                st.ClosedApps.Clear();
                if (allOk)
                {
                    File.Delete(_journal);
                    _state = null;
                    _status = BoostStatus.Off;
                }
                else
                {
                    _status = BoostStatus.Incomplete;
                    Persist();
                }
            }
            catch (Exception ex)
            {
                _status = BoostStatus.Incomplete;
                report.Add("✗ " + ex.Message);
                Log.Error("Restauration du Super Boost", ex);
            }
            LastReport = report;
            Log.Info("Super Boost • " + Label + " — " + string.Join(" | ", report));
            Changed?.Invoke();
            return report;
        }
    }

    private static string Short(string name) => name.Replace("AMD ", "").Replace("(TM)", "").Trim();
    private static string Pct(int v) => v > 0 ? $"+{v} %" : v < 0 ? $"{v} %" : "réglage d'usine";

    private void SetReg(BoostState st, RegValue value)
    {
        st.Registry.Add(RegBackup.Capture(value.Hive, value.Key, value.Name));
        Persist();                 // sauvegarde écrite avant la modification
        RegBackup.Write(value);
    }

    private sealed class BoostApplyException(string message, Exception cause) : IOException(message, cause);

    private static void Step(List<string> report, string label, Func<string> action)
    {
        try { report.Add($"{label} : {action()}"); }
        catch (Exception e) when (e is JournalException or BoostApplyException) { throw; }
        catch (Exception e)
        {
            Log.Error("Boost / " + label, e);
            report.Add($"{label} : ✗ {e.Message}");
        }
    }
}
