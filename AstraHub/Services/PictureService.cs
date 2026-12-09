using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

public record PictureProfile(string Id, string Name, string Icon, string Description, PictureValues Values);

/// <summary>État d'origine de l'image, écrit sur disque avant la première modification de chaque réglage.</summary>
public class PictureState
{
    public Dictionary<string, string> Ramps { get; set; } = new();     // écran → table gamma d'origine (base64)
    public Dictionary<string, int> Saturation { get; set; } = new();   // écran AMD → valeur d'origine
    public Dictionary<string, int> Hue { get; set; } = new();
    public Dictionary<string, int> Backlight { get; set; } = new();    // moniteur → luminosité d'origine
    public bool? Hdr { get; set; }                                     // état HDR d'origine, si AstraHub l'a changé
    public bool? HdrSet { get; set; }                                  // état HDR mis par AstraHub (différent ensuite : changé par l'utilisateur)
    public List<HdrAssociation> HdrProfiles { get; set; } = new();     // profils de couleur HDR posés, et ceux d'origine
    // Profil « Fidèle »
    public string? AutoHdr { get; set; }                               // AutoHDREnable d'origine ("" : absente), si AstraHub l'a changée
    public Dictionary<string, int> Sharpening { get; set; } = new();   // carte AMD → netteté Radeon d'origine
    public Dictionary<string, bool> Wide { get; set; } = new();        // écran → gestion automatique des couleurs d'origine
}

/// <summary>
/// Profils d'image (onglet « Dolby Vision »). Trois moyens réels, chacun pour ce qu'il sait faire :
///  • table gamma de Windows : luminosité, contraste, gamma, zones sombres, température de couleur (écran en SDR) ;
///  • pilote AMD (ADLX)      : saturation et nuance (écran en SDR) ;
///  • profil matériel MHC2   : tous ces réglages quand l'écran est en HDR (voir <see cref="HdrColor"/>) ;
///  • DDC/CI                 : luminosité matérielle du moniteur ;
///  • Windows                : HDR activé ou non.
/// Ce n'est pas le format HDR Dolby Vision (qui exige un écran et un contenu certifiés) : ce sont des réglages d'image.
/// </summary>
public class PictureService : IDisposable
{
    public static readonly PictureProfile[] Profiles =
    {
        new("defaut", "Défaut", "", "Image d'origine de l'écran, sans aucune correction.",
            new PictureValues()),
        new(Faithful, "Fidèle", "\uE790", "L'image voulue par les développeurs des jeux : HDR ou SDR choisi d'après votre écran, aucune retouche (gamma, contraste, couleurs, blanc d'origine), étalonnage de Windows conservé, HDR automatique et netteté du pilote coupés.",
            new PictureValues()),
        new("film", "Film", "", "HDR activé si l'écran le permet, tons moyens plus denses, couleurs un peu plus riches, blanc neutre 6500 K.",
            new PictureValues { Gamma = 108, Contrast = 104, Saturation = 106, Temperature = 6500, Hdr = 1 }),
        new("shopping", "Shopping", "", "Image claire et précise pour examiner un produit : plus lumineuse, tons moyens éclaircis, contraste relevé, blanc neutre.",
            new PictureValues { Backlight = 90, Brightness = 6, Contrast = 108, Gamma = 92, Shadows = 8, Saturation = 106 }),
        new("lecture", "Lecture", "", "Blanc chaud, moins de lumière bleue, contraste et couleurs adoucis, écran moins lumineux.",
            new PictureValues { Backlight = 35, Temperature = 5200, Contrast = 94, Saturation = 88, Brightness = -3 }),
        new("fps", "FPS", "", "Pour les FPS rapides et précis (CS2, Valorant…) : blanc neutre sans dominante, zones sombres éclaircies pour repérer les ennemis, silhouettes bien détachées, couleurs un peu plus vives.",
            // FPS rapides et précis (CS2, Valorant…) : blanc neutre 6500 K (aucune dominante, couleurs des équipes justes),
            // coins sombres éclaircis sans délaver le noir, contraste un peu relevé pour détacher les silhouettes, couleurs
            // un peu plus vives (« vibrance » modérée), HDR laissé tel quel : le profil s'applique en SDR comme en HDR.
            new PictureValues { Backlight = 100, Shadows = 28, Gamma = 96, Contrast = 106, Saturation = 115, Temperature = 6500 }),
    };

    /// <summary>Profil réglé automatiquement d'après l'écran (voir <see cref="PictureFidelity"/>) : pas de curseurs.</summary>
    public const string Faithful = "fidele";

    private readonly object _gate = new();
    private PictureState? _state;
    private readonly Dictionary<string, ushort[]> _applied = new();   // table gamma du profil, pour les écrans en SDR
    private Dictionary<string, bool> _hdrSeen = new();                 // écran → en HDR lors de la dernière application
    private bool _keeper;
    private Timer? _guard;
    private int _guardRetries;
    private string? _beforeGame;
    private PictureValues? _pending;
    private bool _working;
    private bool? _amdColor, _backlight;

    private static PictureOptions Opt => App.Settings.Picture;
    public event Action? Changed;
    public List<string> LastReport { get; private set; } = new();
    /// <summary>Dernière analyse des écrans pour le profil Fidèle.</summary>
    public List<FidelityPlan> LastPlans { get; private set; } = new();

    /// <summary>Saturation et nuance disponibles (pilote AMD présent et écran pris en charge).</summary>
    public bool HasAmdColor => _amdColor ??= Amd.Read(AmdSetting.Saturation).Count > 0;
    /// <summary>Au moins un moniteur accepte le réglage de luminosité par DDC/CI.</summary>
    public bool HasBacklight => _backlight ??= Screens.ReadBrightness().Count > 0;

    public static PictureProfile Profile(string id) => Profiles.FirstOrDefault(p => p.Id == id) ?? Profiles[0];
    public bool IsCustom(string id) => Opt.Custom.ContainsKey(id);
    public PictureValues ValuesOf(string id) => (Opt.Custom.TryGetValue(id, out var v) ? v : Profile(id).Values).Clone();

    public void ResetProfile(string id) => Opt.Custom.Remove(id);

    private void Persist() { if (_state != null) Store.Save(AppPaths.PictureState, _state); }

    // ───────────── Démarrage / arrêt ─────────────
    /// <summary>
    /// Profils « personnalisés » qui n'en sont pas : copies exactes du réglage d'usine, ou de l'ancien profil FPS (6800 K,
    /// saturation 125 %, d'avant la version 1.22). Gardés, ils empêchaient les corrections des profils d'agir.
    /// </summary>
    private static void CleanCustom()
    {
        static string Key(PictureValues v) { var c = v.Clone(); c.Hdr = 0; return System.Text.Json.JsonSerializer.Serialize(c); }
        string oldFps = Key(new PictureValues { Backlight = 100, Shadows = 35, Gamma = 94, Contrast = 104, Saturation = 125, Temperature = 6800 });
        foreach (string id in Opt.Custom.Keys.ToList())
        {
            var v = Opt.Custom[id];
            var factory = Profile(id).Values;
            if (Key(v) == Key(factory) && v.Hdr == factory.Hdr || id == "fps" && Key(v) == oldFps)
            {
                Opt.Custom.Remove(id);
                Log.Info($"Image : copie d'un ancien réglage d'usine retirée (profil « {Profile(id).Name} »).");
            }
        }
    }

    public void Start()
    {
        CleanCustom();
        if (Opt.KeepAfterExit && Opt.Active != "defaut")
        {
            // Profil conservé : l'état d'origine enregistré est repris tel quel (sans repasser par l'image
            // d'origine, donc sans clignotement), puis le profil est réappliqué.
            lock (_gate)
            {
                if (File.Exists(AppPaths.PictureState)) _state = Store.Load<PictureState>(AppPaths.PictureState);
                else SeedLostState(ValuesOf(Opt.Active));
            }
            Task.Run(() => Apply(Opt.Active));
        }
        else
        {
            if (RecoverIfNeeded()) Log.Info("Image : réglages d'origine rétablis au démarrage.");
            Opt.Active = "defaut";
        }

        App.Launcher.GameStarted += _ =>
        {
            if (!Opt.FpsOnGameLaunch || Opt.Active == "fps") return;
            _beforeGame ??= Opt.Active;
            Task.Run(() => Apply("fps"));
        };
        App.Launcher.GameExited += _ =>
        {
            if (_beforeGame == null || !App.Launcher.RunningPids.IsEmpty) return;
            string back = _beforeGame; _beforeGame = null;
            Task.Run(() => Apply(back));
        };
        // Toutes les 3 s. Le compteur d'essais (garde-fou contre un programme qui réécrit l'image en boucle) est remis
        // à zéro toutes les 2 minutes : sinon, après quelques mises en veille de l'écran dans la journée, le profil
        // n'était plus jamais rétabli jusqu'au redémarrage d'AstraHub.
        int ticks = 0;
        _guard = new Timer(_ => { if (++ticks % 40 == 0) _guardRetries = 0; Guard(); }, null, 3000, 3000);
    }

    /// <summary>
    /// L'état d'origine a disparu alors que le profil est encore à l'écran (fichier supprimé, copie d'une autre
    /// machine…). Si l'image affichée est exactement celle du profil appliqué sur une image neutre, l'origine est
    /// l'image neutre : on la reconstitue, pour ne pas appliquer le profil une seconde fois par-dessus lui-même.
    /// </summary>
    private void SeedLostState(PictureValues values)
    {
        var expected = BuildRamp(values, null);
        foreach (string device in Screens.ActiveDevices())
        {
            var current = Screens.GetRamp(device);
            if (current == null || !Same(current, expected)) continue;
            _state ??= new PictureState();
            _state.Ramps[device] = Encode(BuildRamp(new PictureValues(), null));
        }
        if (_state == null) return;
        // Même raisonnement pour la saturation et la nuance du pilote AMD, si elles valent celles du profil.
        if (values.Saturation != 100)
            foreach (var v in Amd.Read(AmdSetting.Saturation).Where(v => v.Value == values.Saturation)) _state.Saturation[v.Key] = 100;
        if (values.Hue != 0)
            foreach (var v in Amd.Read(AmdSetting.Hue).Where(v => v.Value == values.Hue)) _state.Hue[v.Key] = 0;
        Persist();
        Log.Info("Image : état d'origine perdu, reconstitué (image neutre) d'après le profil encore affiché.");
    }

    /// <summary>
    /// Mode « gardien d'image » : processus léger lancé quand AstraHub est quitté, qui maintient le profil à
    /// l'écran (Windows réinitialise la table gamma à la mise en veille, aux changements de mode, à certains jeux).
    /// Retourne faux s'il n'y a rien à maintenir.
    /// </summary>
    public bool StartKeeper()
    {
        _keeper = true;
        if (!Opt.KeepAfterExit || !Opt.KeepApplied || Opt.Active == "defaut" || !File.Exists(AppPaths.PictureState)) return false;
        lock (_gate)
        {
            _state = Store.Load<PictureState>(AppPaths.PictureState);
            var values = ValuesOf(Opt.Active);
            var devices = Screens.ActiveDevices();
            foreach (var (device, data) in _state.Ramps)
                if (devices.Contains(device)) _applied[device] = BuildRamp(values, Decode(data));
        }
        if (_applied.Count == 0) return false;
        _hdrSeen = HdrState();
        int ticks = 0;
        // Toutes les 3 s ; le compteur d'essais est remis à zéro toutes les 2 minutes pour un gardien de longue durée.
        _guard = new Timer(_ => { if (++ticks % 40 == 0) _guardRetries = 0; Guard(); }, null, 0, 3000);
        return true;
    }

    /// <summary>Si un profil était resté appliqué (plantage, fermeture brutale), l'image d'origine est rétablie.</summary>
    public bool RecoverIfNeeded()
    {
        if (!File.Exists(AppPaths.PictureState)) return false;
        lock (_gate)
        {
            _state = Store.Load<PictureState>(AppPaths.PictureState);
            RestoreCore(new List<string>());
        }
        return true;
    }

    public void OnExit()
    {
        _guard?.Dispose();
        _guard = null;
        if (Opt.KeepAfterExit) return;
        RestoreOriginal();
        Opt.Active = "defaut";
    }

    public void Dispose() => _guard?.Dispose();

    // ───────────── Application ─────────────
    public List<string> Apply(string id)
    {
        Opt.Active = Profile(id).Id;
        var report = ApplyActive();
        Changed?.Invoke();
        return report;
    }

    private List<string> ApplyActive(bool keepHdr = false) =>
        Opt.Active == Faithful ? ApplyFaithful(keepHdr) : ApplyValues(ValuesOf(Opt.Active), keepHdr);

    // ───────────── Profil Fidèle ─────────────
    /// <summary>Analyse de chaque écran actif (EDID, étalonnage HDR de Windows, DXGI). Lecture seule.</summary>
    public List<FidelityPlan> AnalyzeFidelity()
    {
        List<HdrAssociation> saved;
        lock (_gate) saved = _state?.HdrProfiles.ToList() ?? new();
        var plans = new List<FidelityPlan>();
        foreach (var d in HdrDisplays.List().GroupBy(x => x.Path).Select(g => g.First()))
        {
            var cal = d.Supported ? HdrColor.Calibrated(d, saved) : null;
            plans.Add(PictureFidelity.Analyze(d, Edid.Parse(Edid.Read(d.Path)), HdrDisplays.Range(d.Device), cal?.Peak, cal?.Name ?? ""));
        }
        LastPlans = plans;
        return plans;
    }

    private List<string> ApplyFaithful(bool keepHdr)
    {
        var plans = AnalyzeFidelity();
        bool on = plans.Any(p => p.Hdr == true), off = plans.Any(p => p.Hdr == false);
        // Les profils basculent le HDR de tous les écrans à la fois : sans accord entre eux, il reste tel quel.
        var report = ApplyValues(new PictureValues { Hdr = on && !off ? 1 : off && !on ? 2 : 0 }, keepHdr, plans);
        if (on && off) report.Insert(0, "• HDR laissé tel quel : vos écrans demandent des choix différents");
        return report;
    }

    private const string DirectXKey = @"Software\Microsoft\DirectX\UserGpuPreferences", DirectXValue = "DirectXUserGlobalSettings";

    /// <summary>Valeur AutoHDREnable des préférences DirectX de Windows (null : jamais réglée, Windows décide).</summary>
    public static string? AutoHdrValue() => Checkup.Setting(RegBackup.Capture("HKCU", DirectXKey, DirectXValue).Data ?? "", "AutoHDREnable");

    /// <summary>HDR automatique possiblement actif : bit 0 de AutoHDREnable (ou jamais réglé, Windows décide).</summary>
    public static bool AutoHdrMaybeOn(string? value) => value == null || !int.TryParse(value, out int n) || (n & 1) != 0;

    /// <summary>Écrit AutoHDREnable (null : retire l'entrée) sans toucher aux autres préférences DirectX.</summary>
    private static void SetAutoHdr(string? value)
    {
        string all = RegBackup.Capture("HKCU", DirectXKey, DirectXValue).Data ?? "";
        string next = value != null ? Checkup.MergeSetting(all, "AutoHDREnable", value)
            : string.Concat(all.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(p => p.Split('=', 2)[0].Trim() != "AutoHDREnable").Select(p => p + ";"));
        RegBackup.Write(new RegValue("HKCU", DirectXKey, DirectXValue, next.Length == 0 ? RegDelete.Value : next));
    }

    /// <summary>Gestion automatique des couleurs, HDR automatique et netteté Radeon remis comme avant le profil Fidèle.</summary>
    private bool RestoreExtras(PictureState st)
    {
        bool ok = true;
        if (st.Wide.Count > 0)
        {
            var now = HdrDisplays.List();
            foreach (var (path, on) in st.Wide.ToList())
            {
                var d = now.FirstOrDefault(x => x.Path == path);
                if (d?.Target == null) continue;   // écran débranché : à refaire quand il reviendra
                if (d.WideActive != on && !Screens.SetWideColor(d.Target, on)) { ok = false; continue; }
                st.Wide.Remove(path);
            }
        }
        if (st.AutoHdr != null)
        {
            try { SetAutoHdr(st.AutoHdr.Length == 0 ? null : st.AutoHdr); st.AutoHdr = null; }
            catch (Exception e) { Log.Error("HDR automatique", e); ok = false; }
        }
        foreach (var (key, value) in st.Sharpening.ToList())
        {
            Amd.Write(AmdSetting.ImageSharpening, value, key);
            st.Sharpening.Remove(key);
        }
        return ok;
    }

    /// <summary>Application différée pendant le déplacement d'un curseur : seule la dernière valeur compte.</summary>
    public void Preview(PictureValues values)
    {
        lock (_gate)
        {
            _pending = values.Clone();
            if (_working) return;
            _working = true;
        }
        Task.Run(() =>
        {
            while (true)
            {
                PictureValues? next;
                lock (_gate) { next = _pending; _pending = null; if (next == null) { _working = false; return; } }
                try { ApplyValues(next); } catch (Exception e) { Log.Error("Aperçu image", e); }
            }
        });
    }

    private static Dictionary<string, bool> HdrState() =>
        HdrDisplays.List().GroupBy(d => d.Device).ToDictionary(g => g.Key, g => g.Any(d => d.Active));

    /// <param name="keepHdr">Réapplication après un changement d'état HDR venu d'ailleurs : ne pas y toucher.</param>
    /// <param name="faithful">Profil Fidèle : image neutre, sans correction HDR d'AstraHub, réglages annexes d'après l'analyse.</param>
    public List<string> ApplyValues(PictureValues v, bool keepHdr = false, List<FidelityPlan>? faithful = null)
    {
        var report = new List<string>();
        lock (_gate)
        {
            _guardRetries = 0;
            if (v.IsNeutral && faithful == null)
            {
                RestoreCore(report);
                if (report.Count == 0) report.Add("Image d'origine : aucune correction appliquée.");
                LastReport = report;
                return report;
            }
            var st = _state ??= new PictureState();

            // 0) Autre profil après Fidèle : ses réglages annexes sont rendus avant tout changement de mode HDR.
            if (faithful == null && (st.Wide.Count > 0 || st.AutoHdr != null || st.Sharpening.Count > 0))
            {
                if (!RestoreExtras(st)) report.Add("✗ réglages du profil Fidèle pas tous rétablis : nouvel essai plus tard");
                Persist();
            }

            // 1) HDR (change tout le pipeline d'affichage : en premier)
            var hdr = Screens.GetHdr();
            if (st.HdrSet is bool set && hdr.Enabled != set) { st.Hdr = st.HdrSet = null; }   // rebasculé par l'utilisateur : son choix prime
            bool? wantHdr = keepHdr ? null : v.Hdr == 1 ? true : v.Hdr == 2 ? false : st.Hdr;
            if (wantHdr is bool target && hdr.Supported && hdr.Enabled != target)
            {
                st.Hdr ??= hdr.Enabled;
                st.HdrSet = target;
                Persist();
                bool ok = Screens.SetHdr(target);
                if (ok) Thread.Sleep(1500);   // laisse l'écran changer de mode
                report.Add(ok ? $"✓ HDR {(target ? "activé" : "désactivé")}" : "✗ Windows a refusé le changement HDR");
            }
            else if (v.Hdr == 1 && !hdr.Supported) report.Add("• HDR non pris en charge par cet écran");

            // 1 bis) Fidèle : gestion automatique des couleurs sur les écrans à large gamut restés en SDR
            if (faithful != null)
            {
                var now = HdrDisplays.List();
                foreach (var plan in faithful.Where(p => p.WideGamut && p.Display != null))
                {
                    var d = now.FirstOrDefault(x => x.Path == plan.Display!.Path);
                    if (d?.Target == null || d.Active || !d.WideSupported || d.WideActive) continue;
                    if (!st.Wide.ContainsKey(d.Path)) { st.Wide[d.Path] = false; Persist(); }
                    bool asked = Screens.SetWideColor(d.Target, true);
                    if (asked) Thread.Sleep(1500);   // l'écran change de mode
                    bool done = asked && HdrDisplays.List().FirstOrDefault(x => x.Path == d.Path)?.WideActive == true;
                    if (!asked) { st.Wide.Remove(d.Path); Persist(); }
                    report.Add(done ? $"✓ {d.Name} : gestion automatique des couleurs de Windows activée (couleurs SDR des jeux fidèles)"
                                    : $"✗ {d.Name} : Windows a refusé la gestion automatique des couleurs");
                }
            }

            // 2) Écrans en HDR : profil de couleur matériel (la table gamma et le pilote AMD n'y agissent plus)
            var corrected = new List<HdrDisplay>();
            var displays = HdrDisplays.List();
            if (faithful != null)
            {
                // Fidèle : aucune correction d'AstraHub, l'étalonnage HDR d'origine de l'écran reprend sa place.
                bool restored = HdrColor.Restore(st.HdrProfiles);
                Persist();
                foreach (var d in displays.Where(d => d.Active))
                    report.Add(restored ? $"✓ HDR ({d.Name}) : aucune correction, étalonnage d'origine de l'écran"
                                        : $"✗ HDR ({d.Name}) : la correction d'AstraHub n'a pas pu être retirée{(Admin.IsElevated ? "" : " (droits administrateur requis)")}");
            }
            else foreach (var d in displays.Where(d => d.Active))
            {
                var (done, message) = HdrColor.Apply(d, v, st.HdrProfiles, Persist);
                if (done) corrected.Add(d);
                report.Add(done ? $"✓ HDR ({d.Name}) : luminosité, contraste, gamma, ombres, température, saturation et nuance appliqués par la carte graphique{message}"
                                : $"✗ HDR ({d.Name}) : {message}");
            }
            var hdrDevices = displays.Where(d => d.Active).Select(d => d.Device).ToHashSet();

            // 3) Écrans en SDR, table gamma : luminosité, contraste, gamma, zones sombres, température
            int rampsOk = 0, rampsRefused = 0;
            foreach (string device in Screens.ActiveDevices())
            {
                if (!st.Ramps.ContainsKey(device))
                {
                    var current = Screens.GetRamp(device);
                    if (current == null) continue;
                    st.Ramps[device] = Encode(current);
                    Persist();
                }
                var original = Decode(st.Ramps[device]);
                var ramp = BuildRamp(v, original);
                if (hdrDevices.Contains(device))
                {
                    // Table d'origine en HDR (son effet y est imprévisible) ; celle du profil est prête si l'écran repasse en SDR.
                    Screens.SetRamp(device, original);
                    _applied[device] = ramp;
                    continue;
                }
                // Fidèle : table d'origine ; déjà en place, elle n'est pas réécrite (refusée en gestion automatique des couleurs).
                if (faithful != null && Screens.GetRamp(device) is { } now && Same(now, ramp)) { _applied[device] = ramp; rampsOk++; continue; }
                if (Screens.SetRamp(device, ramp)) { _applied[device] = ramp; rampsOk++; }
                else rampsRefused++;
            }
            if (rampsRefused > 0) report.Add(faithful != null ? "✗ Windows a refusé de remettre la table gamma d'origine"
                : "✗ Windows a refusé la table gamma (réglage trop éloigné de la normale) : rapprochez les curseurs du centre");
            else if (rampsOk > 0) report.Add(faithful != null ? $"✓ table gamma d'origine sur {rampsOk} écran(s) : ni luminosité, ni contraste, ni gamma retouchés"
                : $"✓ luminosité, contraste, gamma, ombres et température appliqués sur {rampsOk} écran(s)");

            // 4) Écrans en SDR, saturation et nuance : pilote AMD (remis à l'origine sur un écran HDR, déjà corrigé)
            int amd = ApplyAmd(AmdSetting.Saturation, v.Saturation, st.Saturation, corrected, displays.Count)
                    + ApplyAmd(AmdSetting.Hue, v.Hue, st.Hue, corrected, displays.Count);
            if (corrected.Count < displays.Count || displays.Count == 0)
            {
                if (amd >= 0) report.Add(faithful != null ? "✓ couleurs du pilote AMD au neutre (saturation 100 %, nuance 0°)" : "✓ saturation et nuance réglées par le pilote AMD");
                else if (v.Saturation != 100 || v.Hue != 0) report.Add("• saturation et nuance ignorées (pilote AMD requis)");
            }

            // 5) Luminosité matérielle du moniteur (DDC/CI)
            if (Opt.UseBacklight)
            {
                foreach (var m in Screens.ReadBrightness())
                {
                    if (!st.Backlight.ContainsKey(m.Key)) { st.Backlight[m.Key] = m.Current; Persist(); }
                    int wanted = v.Backlight >= 0 ? m.Min + (int)Math.Round((m.Max - m.Min) * Math.Clamp(v.Backlight, 0, 100) / 100.0) : st.Backlight[m.Key];
                    if (wanted == m.Current) continue;
                    if (Screens.SetBrightness(wanted, m.Key) == 0) { report.Add($"✗ le moniteur {m.Name} a refusé le réglage de luminosité"); continue; }
                    Thread.Sleep(150);
                    // Certains écrans acceptent la commande sans l'appliquer (luminosité verrouillée, typiquement en HDR).
                    int now = Screens.ReadBrightness().FirstOrDefault(x => x.Key == m.Key)?.Current ?? wanted;
                    report.Add(now == wanted
                        ? $"✓ luminosité du moniteur {m.Name} : {wanted}"
                        : $"• le moniteur {m.Name} a ignoré le réglage de luminosité (verrouillée par l'écran, souvent le cas en HDR)");
                }
            }

            // 6) Fidèle : HDR automatique de Windows (en HDR) et netteté Radeon coupés
            if (faithful != null)
            {
                if (HdrDisplays.List().Any(d => d.Active))
                {
                    try
                    {
                        string? auto = AutoHdrValue();
                        if (AutoHdrMaybeOn(auto))
                        {
                            st.AutoHdr ??= auto ?? "";
                            Persist();
                            SetAutoHdr(int.TryParse(auto, out int n) ? (n & ~1).ToString() : "0");
                            report.Add("✓ HDR automatique de Windows coupé : les jeux SDR restent tels que prévus (au prochain lancement)");
                        }
                        else report.Add("✓ HDR automatique de Windows : déjà coupé");
                    }
                    catch (Exception e) { Log.Error("HDR automatique", e); report.Add("✗ HDR automatique de Windows : réglage refusé"); }
                }
                foreach (var sharp in Amd.Read(AmdSetting.ImageSharpening).Where(x => x.Value != 0))
                {
                    if (!st.Sharpening.ContainsKey(sharp.Key)) { st.Sharpening[sharp.Key] = sharp.Value; Persist(); }
                    report.Add(Amd.Write(AmdSetting.ImageSharpening, 0, sharp.Key) > 0
                        ? "✓ netteté Radeon coupée (filtre ajouté par le pilote, absent de l'image prévue)"
                        : "✗ le pilote AMD a refusé de couper la netteté Radeon");
                }
            }
            Persist();
            _hdrSeen = HdrState();
            LastReport = report;
        }
        return report;
    }

    /// <summary>Écrit un réglage AMD sur chaque écran en sauvegardant d'abord sa valeur. Retourne -1000 si indisponible.</summary>
    private int ApplyAmd(AmdSetting setting, int wanted, Dictionary<string, int> backup, List<HdrDisplay> corrected, int displayCount)
    {
        var values = Amd.Read(setting);
        if (values.Count == 0) return -1000;
        int changed = 0;
        foreach (var value in values)
        {
            if (!backup.ContainsKey(value.Key)) { backup[value.Key] = value.Value; Persist(); }
            bool inHdr = corrected.Count == displayCount && displayCount > 0 || corrected.Any(d => value.Target.Contains(d.Name, StringComparison.OrdinalIgnoreCase));
            int target = inHdr ? backup[value.Key] : Math.Clamp(wanted, value.Min, value.Max);
            if (target != value.Value) changed += Amd.Write(setting, target, value.Key);
        }
        return changed;
    }

    public List<string> RestoreOriginal()
    {
        var report = new List<string>();
        lock (_gate) RestoreCore(report);
        LastReport = report;
        Changed?.Invoke();
        return report;
    }

    private void RestoreCore(List<string> report)
    {
        var st = _state;
        _applied.Clear();
        if (st == null) return;
        bool ok = HdrColor.Restore(st.HdrProfiles);
        bool hdrNow = Screens.GetHdr().Enabled;
        if (st.Hdr is bool hdr && hdrNow != hdr && (st.HdrSet == null || st.HdrSet == hdrNow))
        {
            if (Screens.SetHdr(hdr)) Thread.Sleep(1500); else ok = false;
        }
        var present = Screens.ActiveDevices();
        foreach (var (device, data) in st.Ramps)
        {
            // Un écran débranché entre-temps ne bloque pas la restauration des autres.
            if (present.Contains(device)) ok &= Screens.SetRamp(device, Decode(data));
        }
        foreach (var (key, value) in st.Saturation) Amd.Write(AmdSetting.Saturation, value, key);
        foreach (var (key, value) in st.Hue) Amd.Write(AmdSetting.Hue, value, key);
        foreach (var (key, value) in st.Backlight) Screens.SetBrightness(value, key);
        ok &= RestoreExtras(st);
        if (ok)
        {
            try { File.Delete(AppPaths.PictureState); } catch { }
            report.Add("✓ image d'origine rétablie");
        }
        else
        {
            // L'état d'origine reste aussi en mémoire : sinon le profil suivant prendrait l'image modifiée pour
            // l'origine et écraserait la vraie sauvegarde. Nouvel essai à la prochaine restauration.
            Persist();
            report.Add("✗ la restauration de l'image est incomplète : nouvel essai au prochain retour à l'image d'origine");
            return;
        }
        _state = null;
        if (ok && (st.HdrProfiles.Count > 0 || st.Wide.Count > 0))
        {
            // Écran débranché : son profil HDR et sa gestion des couleurs d'origine restent à remettre quand il reviendra.
            _state = new PictureState { HdrProfiles = st.HdrProfiles, Wide = st.Wide };
            Persist();
        }
    }

    /// <summary>Windows réinitialise la table gamma à certains moments (changement de mode, veille) : on la repose.</summary>
    private void Guard()
    {
        if (!Opt.KeepApplied || !Monitor.TryEnter(_gate)) return;
        try
        {
            if (_applied.Count == 0 && (_state == null || Opt.Active == "defaut")) return;
            // HDR basculé (Win+Alt+B, jeu, Paramètres) : le profil passe d'un moyen à l'autre.
            var hdr = HdrState();
            if (hdr.Count > 0 && (hdr.Count != _hdrSeen.Count || hdr.Any(p => !_hdrSeen.TryGetValue(p.Key, out bool was) || was != p.Value)))
            {
                var before = _hdrSeen;
                _hdrSeen = hdr;
                if (_keeper)
                {
                    foreach (var (device, on) in hdr)
                        if (on && before.GetValueOrDefault(device) != on && _state != null && _state.Ramps.TryGetValue(device, out var data)) Screens.SetRamp(device, Decode(data));
                }
                else
                {
                    Log.Info("Image : état HDR changé, profil réappliqué.");
                    ApplyActive(keepHdr: true);
                    ThreadPool.QueueUserWorkItem(_ => Changed?.Invoke());
                    return;
                }
            }
            if (_guardRetries > 5) return;
            foreach (var (device, ramp) in _applied.ToList())
            {
                if (hdr.GetValueOrDefault(device)) continue;   // en HDR, la table gamma ne sert pas
                var current = Screens.GetRamp(device);
                if (current == null || Same(current, ramp)) continue;
                _guardRetries++;   // si un autre programme réécrit la table en boucle, on abandonne après 5 essais
                Screens.SetRamp(device, ramp);
            }
        }
        catch (Exception e) { Log.Error("Maintien de l'image", e); }
        finally { Monitor.Exit(_gate); }
    }

    // ───────────── Calcul de la table gamma ─────────────
    private static bool Same(ushort[] a, ushort[] b)
    {
        for (int i = 0; i < 768; i++) if (Math.Abs(a[i] - b[i]) > 300) return false;
        return true;
    }

    private static string Encode(ushort[] ramp)
    {
        byte[] bytes = new byte[ramp.Length * 2];
        Buffer.BlockCopy(ramp, 0, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    private static ushort[] Decode(string data)
    {
        byte[] bytes = Convert.FromBase64String(data);
        var ramp = new ushort[768];
        Buffer.BlockCopy(bytes, 0, ramp, 0, Math.Min(bytes.Length, 1536));
        return ramp;
    }

    /// <summary>Gains rouge / vert / bleu d'une température de couleur, normalisés pour que 6500 K soit neutre.</summary>
    public static double[] TemperatureGain(int kelvin)
    {
        static double[] Raw(double k)
        {
            double t = k / 100.0;
            double r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
            double g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
            double b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
            return new[] { Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255) };
        }
        double[] value = Raw(Math.Clamp(kelvin, 3000, 12000)), neutral = Raw(6500);
        var gain = new double[3];
        for (int i = 0; i < 3; i++) gain[i] = value[i] / neutral[i];
        double max = gain.Max();
        for (int i = 0; i < 3; i++) gain[i] /= max;
        return gain;
    }

    /// <summary>Ombres, gamma, contraste et luminosité pour un ton de 0 à 1 (signal codé, non borné en sortie).</summary>
    public static double Tone(PictureValues v, double x)
    {
        double gamma = Math.Clamp(v.Gamma, 40, 250) / 100.0, contrast = Math.Clamp(v.Contrast, 30, 200) / 100.0;
        double brightness = Math.Clamp(v.Brightness, -100, 100) / 200.0, shadows = Math.Clamp(v.Shadows, 0, 100) / 100.0;
        if (shadows > 0)
        {
            double weight = (1 - x) * (1 - x);   // n'agit que sur les tons sombres
            x = x * (1 - weight) + Math.Pow(x, 1 - 0.45 * shadows) * weight;
        }
        return (Math.Pow(x, gamma) - 0.5) * contrast + 0.5 + brightness;
    }

    /// <summary>
    /// Table gamma correspondant aux réglages, composée avec la table d'origine de l'écran (un étalonnage
    /// existant est donc conservé, et des réglages neutres redonnent exactement la table d'origine).
    /// </summary>
    public static ushort[] BuildRamp(PictureValues v, ushort[]? original)
    {
        double[] gain = TemperatureGain(v.Temperature);
        var ramp = new ushort[768];
        for (int channel = 0; channel < 3; channel++)
        {
            double previous = 0;
            for (int i = 0; i < 256; i++)
            {
                double x = Math.Clamp(Tone(v, i / 255.0) * gain[channel], 0, 1);
                if (x < previous) x = previous;          // la table doit rester croissante
                previous = x;
                ramp[channel * 256 + i] = Sample(original, channel, x);
            }
        }
        return ramp;
    }

    private static ushort Sample(ushort[]? original, int channel, double x)
    {
        if (original == null) return (ushort)Math.Round(x * 65535);
        double position = x * 255;
        int low = (int)Math.Floor(position), high = Math.Min(255, low + 1);
        double fraction = position - low;
        return (ushort)Math.Round(original[channel * 256 + low] * (1 - fraction) + original[channel * 256 + high] * fraction);
    }
}
