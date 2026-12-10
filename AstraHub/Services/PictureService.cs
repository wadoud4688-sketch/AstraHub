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
    public Dictionary<string, uint> Vcp { get; set; } = new();         // « moniteur|code VCP » → réglage d'origine du moniteur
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
        new(Faithful, "Auto IA", "\uE790", "Suit tout seul ce qui est à l'écran : bureau et jeux SDR en SDR exact, HDR dès qu'un jeu HDR démarre (AstraHub, Steam ou ailleurs) et SDR à sa fermeture. Moniteur remis à 6500 K et gamma 2.2, aucune retouche de l'image, du pilote ni de Windows.",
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
    private DateTime _hdrSwitched;    // dernier changement HDR fait par AstraHub

    /// <summary>Auto IA : un jeu PC en cours (lancé par AstraHub, Steam ou ailleurs), ou une appli au HDR retenu.</summary>
    private sealed class Playing
    {
        public required string Id;                        // identifiant du jeu, ou « app:exécutable »
        public required string Name;
        public Game? Game;                                // null : appli
        public string Path = "";                          // appli : exécutable (minuscules)
        public bool Hdr;                                  // HDR voulu pour ce jeu
        public bool Launched;                             // lancé par AstraHub : sa fin vient du lanceur
        public bool Initial;                              // déjà ouvert quand la surveillance a commencé (outil toujours ouvert…)
        public readonly HashSet<int> Pids = new();
        public DateTime Since = DateTime.UtcNow, Seen = DateTime.UtcNow;
    }
    private readonly object _playGate = new();
    private readonly Dictionary<string, Playing> _playing = new();
    private readonly Dictionary<int, string> _seenPids = new();   // processus déjà examinés → jeu ("" : aucun)
    // Ouverts dès le premier relevé (Wallpaper Engine…) : heure de fermeture, ou MaxValue tant qu'ils tournent.
    private readonly Dictionary<string, DateTime> _background = new();
    private Timer? _watch;
    private int _watching;
    private bool _watchedOnce;
    private static (DateTime At, List<(Game Game, bool? Hdr, bool Chosen)> Games)? _gamesCache;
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
        // Auto IA : jeux qui démarrent ou se ferment, d'où qu'ils soient lancés (une liste de processus par seconde).
        _watch = new Timer(_ => Watch(), null, 2000, 1000);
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
        _watch?.Dispose();
        _watch = null;
        if (Opt.KeepAfterExit) return;
        RestoreOriginal();
        Opt.Active = "defaut";
    }

    public void Dispose() { _guard?.Dispose(); _watch?.Dispose(); }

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
    /// <summary>
    /// Analyse de chaque écran actif et de toute la chaîne d'affichage : EDID, étalonnage HDR de Windows, signal de la
    /// carte graphique, HDR automatique, pilote AMD, réglages du moniteur (DDC/CI). Lecture seule, lente (DDC/CI).
    /// </summary>
    public List<FidelityPlan> AnalyzeFidelity()
    {
        List<HdrAssociation> saved;
        Dictionary<string, uint> vcp;
        Dictionary<string, bool> wide;
        bool autoFixed, sharpFixed;
        lock (_gate)
        {
            saved = _state?.HdrProfiles.ToList() ?? new();
            vcp = new(_state?.Vcp ?? new());
            wide = new(_state?.Wide ?? new());
            autoFixed = _state?.AutoHdr != null;
            sharpFixed = _state?.Sharpening.Count > 0;
        }
        string? auto = null;
        try { auto = AutoHdrValue(); } catch (Exception e) { Log.Error("HDR automatique", e); }
        var sharpening = Amd.Read(AmdSetting.ImageSharpening);
        var saturation = Amd.Read(AmdSetting.Saturation);
        var hue = Amd.Read(AmdSetting.Hue);
        var monitors = Screens.ReadVcp(PictureFidelity.VcpPreset, PictureFidelity.VcpGamma, PictureFidelity.VcpSharpness);
        var plans = new List<FidelityPlan>();
        foreach (var d in HdrDisplays.List().GroupBy(x => x.Path).Select(g => g.First()))
        {
            var cal = d.Supported ? HdrColor.Calibrated(d, saved) : null;
            var plan = PictureFidelity.Analyze(d, Edid.Parse(Edid.Read(d.Path)), HdrDisplays.Range(d.Device), cal?.Cal.Peak, cal?.Name ?? "");
            var monitor = monitors.FirstOrDefault(m => m.Key.StartsWith(d.Device + "#", StringComparison.OrdinalIgnoreCase));
            var before = new Dictionary<byte, uint>();
            if (monitor != null)
                foreach (var (id, value) in vcp)
                    if (id.StartsWith(monitor.Key + "|") && byte.TryParse(id[(monitor.Key.Length + 1)..], System.Globalization.NumberStyles.HexNumber, null, out byte code))
                        before[code] = value;
            AmdValue? Mine(List<AmdValue> list) => list.FirstOrDefault(a => a.Target.Contains(d.Name, StringComparison.OrdinalIgnoreCase)) ?? (list.Count == 1 ? list[0] : null);
            var facts = new FidelityFacts(cal?.Cal, cal?.Name ?? "", auto, autoFixed,
                sharpening.Count == 0 ? -1 : sharpening.FirstOrDefault(x => x.Value != 0)?.Value ?? 0, sharpFixed,
                Mine(saturation)?.Value, Mine(hue)?.Value, wide.ContainsKey(d.Path), monitor, before);
            plans.Add(plan with { Checks = PictureFidelity.Checks(plan, facts) });
        }
        LastPlans = plans;
        return plans;
    }

    /// <summary>HDR voulu par Fidèle pour tous les écrans : 1 activé (jeu HDR), 2 coupé, 0 laissé tel quel.</summary>
    public static int FaithfulHdr(List<FidelityPlan> plans, bool hdrGame)
    {
        // Les profils basculent le HDR de tous les écrans à la fois : un écran non jugé, ou des écrans en désaccord
        // pour un jeu HDR, et il reste tel quel.
        var capable = plans.Where(p => p.Display?.Supported == true).ToList();
        if (capable.Count == 0 || capable.Any(p => p.Hdr == null)) return 0;
        if (!hdrGame) return 2;
        return capable.All(p => p.Hdr == true) ? 1 : capable.All(p => p.Hdr == false) ? 2 : 0;
    }

    private List<string> ApplyFaithful(bool keepHdr)
    {
        var plans = AnalyzeFidelity();
        Playing? hdrGame, sdrGame;
        lock (_playGate)
        {
            var now = _playing.Values.OrderByDescending(p => p.Since).ToList();
            hdrGame = now.FirstOrDefault(p => p.Hdr);
            sdrGame = now.FirstOrDefault(p => p.Launched);
        }
        int hdr = FaithfulHdr(plans, hdrGame != null);
        var report = ApplyValues(new PictureValues { Hdr = hdr }, keepHdr, plans);
        if (hdrGame != null)
            report.Insert(0, hdr == 1 ? $"• {hdrGame.Name} : {(hdrGame.Game != null ? "jeu" : "appli")} HDR, affiché en HDR"
                : hdr == 2 ? $"• {hdrGame.Name} : HDR demandé, gardé en SDR (le HDR de cet écran l'abîmerait)"
                : $"• {hdrGame.Name} : HDR demandé, laissé tel quel (vos écrans demandent des choix différents)");
        else if (sdrGame != null) report.Insert(0, $"• {sdrGame.Name} : jeu SDR, affiché en SDR exact");
        return report;
    }

    // ───────────── Fidèle : HDR selon le jeu ─────────────
    /// <summary>HDR voulu pour un jeu : le choix retenu (HDR basculé pendant une partie), sinon ses propres réglages.</summary>
    public static bool? WantsHdr(Game game) =>
        Opt.HdrGames.TryGetValue(game.Id, out bool on) ? on : GameConfig.HdrSetting(game);

    /// <summary>
    /// Juste avant le lancement d'un jeu PC suivi par AstraHub : HDR pour un jeu HDR, SDR pour les autres (le jeu lit le
    /// mode de l'écran à son démarrage). Message pour la barre d'état ("" : rien à changer).
    /// </summary>
    public string BeforeGame(Game game)
    {
        if (Opt.Active != Faithful || !GameProfiles.Allowed(game)) return "";
        bool? wants = WantsHdr(game);
        lock (_playGate)
        {
            if (!_playing.TryGetValue(game.Id, out var p)) _playing[game.Id] = p = new Playing { Id = game.Id, Name = game.Name, Game = game };
            p.Hdr = wants == true;
            p.Launched = true;
            p.Since = DateTime.UtcNow;
        }
        var (changed, hdr) = Reconcile();
        if (!changed) return "";
        bool done = LastReport.Any(r => r.StartsWith("✓ HDR activé") || r.StartsWith("✓ HDR désactivé"));
        return !done ? "Auto IA : Windows a refusé de changer le mode HDR."
            : hdr == 1 ? $"Auto IA : HDR activé pour {game.Name} (jeu HDR{(Opt.HdrGames.ContainsKey(game.Id) ? ", votre choix" : "")})."
            : $"Auto IA : SDR pour {game.Name} ({(wants == true ? "le HDR de cet écran l'abîmerait" : wants == false ? "HDR coupé dans le jeu" : "jeu SDR")}).";
    }

    /// <summary>Fin d'une partie lancée par AstraHub : retour au SDR exact du bureau si plus aucun jeu HDR ne tourne.</summary>
    public void AfterGame(Game game)
    {
        lock (_playGate) { if (!_playing.Remove(game.Id)) return; }
        Reconcile();
    }

    /// <summary>
    /// Met l'écran dans le mode voulu par ce qui tourne : HDR tant qu'un jeu HDR est en cours, SDR exact sinon.
    /// Ne fait rien si l'écran y est déjà. (changé, HDR voulu : 1 activé, 2 coupé, 0 tel quel)
    /// </summary>
    private (bool Changed, int Hdr) Reconcile()
    {
        if (Opt.Active != Faithful) return (false, 0);
        bool hdrGame;
        lock (_playGate) hdrGame = _playing.Values.Any(p => p.Hdr);
        var plans = LastPlans.Count > 0 ? LastPlans : AnalyzeFidelity();
        int hdr = FaithfulHdr(plans, hdrGame);
        if (hdr == 0 || (hdr == 1) == Screens.GetHdr().Enabled) return (false, hdr);
        Apply(Faithful);
        return (true, hdr);
    }

    /// <summary>
    /// Auto IA, chaque seconde : repère les jeux de la bibliothèque qui démarrent ou se ferment, même lancés par Steam,
    /// Epic ou un raccourci. Seuls les nouveaux processus sont examinés (chemin de l'exécutable).
    /// </summary>
    private void Watch()
    {
        if (Interlocked.Exchange(ref _watching, 1) == 1) return;
        try
        {
            if (Opt.Active != Faithful)
            {
                if (_watchedOnce) lock (_playGate) { _playing.Clear(); _seenPids.Clear(); _background.Clear(); _watchedOnce = false; }
                return;
            }
            var alive = ProcessUtil.Pids();
            if (alive.Count == 0) return;
            bool changed = false, hdrChanged = false;
            (Game Game, bool Safe)[]? games = null;
            var found = new List<(int Pid, string Id, string Name, Game? Game, string Path)>();
            bool first;
            lock (_playGate)
            {
                first = !_watchedOnce;
                _watchedOnce = true;
                foreach (int pid in _seenPids.Keys.Where(p => !alive.Contains(p)).ToList()) _seenPids.Remove(pid);
                foreach (int pid in alive)
                {
                    if (_seenPids.ContainsKey(pid) || pid <= 4 || pid == Environment.ProcessId) continue;
                    _seenPids[pid] = "";
                    string? path = ProcessUtil.GetPath(pid);
                    if (path == null) continue;
                    // Liste des jeux préparée une fois par relevé (dossier d'installation vérifié une seule fois par jeu).
                    try { games ??= App.Library.Snapshot().Where(g => !g.Hidden && GameProfiles.Allowed(g)).Select(g => (g, ProcessUtil.IsSafeGameDir(g.InstallDir))).ToArray(); }
                    catch (InvalidOperationException) { _seenPids.Remove(pid); continue; }   // bibliothèque en cours d'actualisation
                    var game = games.FirstOrDefault(x => x.Game.ExePath.Equals(path, StringComparison.OrdinalIgnoreCase)
                        || x.Safe && ProcessUtil.IsUnder(path, x.Game.InstallDir)).Game;
                    string key = path.ToLowerInvariant();
                    if (game != null) found.Add((pid, game.Id, game.Name, game, key));
                    else if (Opt.HdrApps.ContainsKey(key)) found.Add((pid, "app:" + key, AppName(path), null, key));
                    else continue;
                    _seenPids[pid] = found[^1].Id;
                }
            }
            // Réglages du jeu lus hors du verrou (fichiers) ; puis le jeu ou l'appli est ajouté à ce qui tourne.
            var wants = found.DistinctBy(f => f.Id).Where(f => { lock (_playGate) return !_playing.ContainsKey(f.Id); })
                .ToDictionary(f => f.Id, f => f.Game != null ? WantsHdr(f.Game) == true : Opt.HdrApps.GetValueOrDefault(f.Path));
            var now = DateTime.UtcNow;
            lock (_playGate)
            {
                foreach (var (pid, id, name, game, path) in found)
                {
                    if (!_playing.TryGetValue(id, out var p))
                    {
                        // Ouvert dès le premier relevé (Wallpaper Engine…) : il le reste s'il redémarre dans les 30 s (changement
                        // de mode HDR) ; rouvert plus tard, c'est un vrai lancement.
                        bool initial = first || _background.TryGetValue(id, out var gone) && now - gone < TimeSpan.FromSeconds(30);
                        if (initial) _background[id] = DateTime.MaxValue;
                        _playing[id] = p = new Playing { Id = id, Name = name, Game = game, Path = path, Hdr = wants.GetValueOrDefault(id), Initial = initial };
                        changed |= !p.Initial || p.Hdr;
                        hdrChanged |= p.Hdr;
                        if (!p.Initial || p.Hdr) Log.Info($"Auto IA : {name} a démarré ({(p.Hdr ? "HDR" : "SDR")}).");
                    }
                    p.Pids.Add(pid);
                }
                foreach (var p in _playing.Values.ToList())
                {
                    p.Pids.RemoveWhere(x => !alive.Contains(x));
                    if (p.Pids.Count > 0) { p.Seen = now; continue; }
                    // Fermé : plus aucun processus depuis 4 s (le temps qu'un lanceur passe la main au jeu).
                    // Lancé par AstraHub : c'est le lanceur qui signale la fin.
                    if (!p.Launched && now - p.Seen > TimeSpan.FromSeconds(4))
                    {
                        _playing.Remove(p.Id);
                        if (p.Initial) _background[p.Id] = now;
                        changed |= !p.Initial || p.Hdr;
                        hdrChanged |= p.Hdr;
                        if (!p.Initial || p.Hdr) Log.Info($"Auto IA : {p.Name} est fermé.");
                    }
                }
            }
            // Seul un jeu ou une appli HDR change le mode de l'écran ; l'affichage suit ce qui est visible.
            if (hdrChanged) Reconcile();
            if (changed) ThreadPool.QueueUserWorkItem(_ => Changed?.Invoke());
        }
        catch (Exception e) { Log.Error("Auto IA / jeux en cours", e); }
        finally { _watching = 0; }
    }

    /// <summary>Jeux et applis en cours vus par Auto IA, avec le HDR voulu pour chacun.</summary>
    public List<(string Name, bool Hdr, bool App)> NowPlaying()
    {
        lock (_playGate)
            return _playing.Values.Where(p => (p.Pids.Count > 0 || p.Launched) && (!p.Initial || p.Hdr || p.Launched))
                .OrderByDescending(p => p.Since).Select(p => (p.Name, p.Hdr, p.Game == null)).ToList();
    }

    /// <summary>Applis au HDR retenu (nom, HDR).</summary>
    public static List<(string Name, bool Hdr)> AppsHdr() =>
        Opt.HdrApps.ToList().Select(kv => (AppName(kv.Key), kv.Value)).OrderBy(a => a.Item1, StringComparer.CurrentCultureIgnoreCase).ToList();

    // Lanceurs et messageries ouverts en permanence : leur retenir le HDR le laisserait allumé toute la journée.
    private static readonly HashSet<string> AlwaysOpen = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "EpicGamesLauncher", "EpicWebHelper", "upc", "UbisoftConnect", "Battle.net", "Agent", "EADesktop",
        "EABackgroundService", "GalaxyClient", "GalaxyClient Helper", "Discord", "XboxPcApp", "GamingServices", "RiotClientServices",
        "RiotClientUx", "RadeonSoftware", "AMDRSServ", "cncmd", "NVIDIA app", "Spotify", "Teams", "ms-teams", "WhatsApp", "Telegram",
    };

    private static string AppName(string path)
    {
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
            if (!string.IsNullOrWhiteSpace(info.ProductName)) return info.ProductName.Trim();
        }
        catch { }
        return Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>
    /// Jeu ou appli au premier plan. Une appli encore inconnue est ajoutée (pour retenir son HDR), sauf Windows lui-même
    /// (bureau, explorateur…) et AstraHub. Null : rien à retenir.
    /// </summary>
    private Playing? ForegroundPlaying()
    {
        int pid = ProcessUtil.ForegroundPid();
        if (pid <= 4 || pid == Environment.ProcessId) return null;
        lock (_playGate)
            if (_seenPids.TryGetValue(pid, out string? id) && id.Length > 0 && _playing.TryGetValue(id, out var known)) return known;
        // Appli encore inconnue : retenue seulement quand le HDR vient d'être activé (le SDR est déjà son rendu par défaut).
        if (!Screens.GetHdr().Enabled) return null;
        string? path = ProcessUtil.GetPath(pid);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (path == null || ProcessUtil.IsUnder(path, windows) || path.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
            || AlwaysOpen.Contains(Path.GetFileNameWithoutExtension(path))) return null;
        string key = path.ToLowerInvariant(), appId = "app:" + key;
        var same = ProcessUtil.Pids().Where(p => ProcessUtil.GetPath(p)?.Equals(path, StringComparison.OrdinalIgnoreCase) == true).ToList();
        lock (_playGate)
        {
            if (!_playing.TryGetValue(appId, out var p))
                _playing[appId] = p = new Playing { Id = appId, Name = AppName(path), Path = key, Hdr = false };
            foreach (int x in same.Append(pid)) { p.Pids.Add(x); _seenPids[x] = appId; }
            return p;
        }
    }

    /// <summary>Jeux PC de la bibliothèque et HDR voulu (choix retenu ou réglages du jeu). Lecture seule, lent.</summary>
    /// <remarks>Gardé une minute : la page se rafraîchit à chaque jeu qui démarre ou se ferme, sans relire tous les réglages.</remarks>
    public static List<(Game Game, bool? Hdr, bool Chosen)> GamesHdr()
    {
        if (_gamesCache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(1)) return c.Games;
        var games = App.Library.Snapshot().Where(g => !g.Hidden && GameProfiles.Allowed(g))
            .Select(g => (g, WantsHdr(g), Opt.HdrGames.ContainsKey(g.Id))).ToList();
        _gamesCache = (DateTime.UtcNow, games);
        return games;
    }

    /// <summary>Oublie les choix HDR retenus : chaque jeu suit de nouveau ses propres réglages, chaque appli reste en SDR.</summary>
    public void ForgetHdrGames()
    {
        _gamesCache = null;
        Opt.HdrGames.Clear();
        Opt.HdrApps.Clear();
        lock (_playGate)
        {
            foreach (var p in _playing.Values.Where(p => p.Game == null).ToList()) _playing.Remove(p.Id);
            foreach (var p in _playing.Values) p.Hdr = p.Game != null && WantsHdr(p.Game) == true;
            _seenPids.Clear();   // réexamen des processus au prochain relevé
        }
        Task.Run(() => Reconcile());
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
        if (st.Vcp.Count > 0)
        {
            var present = Screens.ReadVcp().Select(m => m.Key).ToHashSet();
            foreach (var (id, value) in st.Vcp.ToList())
            {
                int bar = id.LastIndexOf('|');
                if (bar < 0 || !byte.TryParse(id[(bar + 1)..], System.Globalization.NumberStyles.HexNumber, null, out byte code)) { st.Vcp.Remove(id); continue; }
                if (!present.Contains(id[..bar])) continue;   // moniteur débranché : à refaire quand il reviendra
                if (Screens.SetVcp(id[..bar], code, value)) st.Vcp.Remove(id); else ok = false;
            }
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
            if (faithful == null && (st.Wide.Count > 0 || st.AutoHdr != null || st.Sharpening.Count > 0 || st.Vcp.Count > 0))
            {
                if (!RestoreExtras(st)) report.Add("✗ réglages du profil Auto IA pas tous rétablis : nouvel essai plus tard");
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
                _hdrSwitched = DateTime.UtcNow;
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

                // 7) Moniteur (DDC/CI) en SDR : blanc 6500 K et gamma 2.2, les références des jeux et du bureau.
                // En HDR, beaucoup de moniteurs verrouillent ces réglages ou en gardent d'autres : ils ne sont pas touchés.
                var sdrDevices = HdrDisplays.List().Where(d => !d.Active).Select(d => d.Device).ToList();
                foreach (var m in Screens.ReadVcp(PictureFidelity.VcpPreset, PictureFidelity.VcpGamma)
                             .Where(m => sdrDevices.Any(dev => m.Key.StartsWith(dev + "#", StringComparison.OrdinalIgnoreCase))))
                {
                    foreach (var (code, value, label) in PictureFidelity.MonitorFixes(m))
                    {
                        string id = m.Key + "|" + code.ToString("X2");
                        if (!st.Vcp.ContainsKey(id)) { st.Vcp[id] = m.Current[code]; Persist(); }
                        bool asked = Screens.SetVcp(m.Key, code, value);
                        if (asked) Thread.Sleep(300);   // le moniteur applique le réglage
                        bool done = asked && Screens.ReadVcp(code).FirstOrDefault(x => x.Key == m.Key)?.Current.TryGetValue(code, out uint now) == true
                                    && PictureFidelity.Same(code, now, value);
                        if (!asked) { st.Vcp.Remove(id); Persist(); }
                        string was = code == PictureFidelity.VcpPreset ? PictureFidelity.PresetName(m.Current[code]) : $"gamma {PictureFidelity.GammaOf(m.Current[code]):0.0}";
                        report.Add(done ? $"✓ moniteur {m.Name} : {label} (au lieu de {was})"
                                        : $"✗ le moniteur {m.Name} n'a pas pris le réglage {label} : réglez-le dans son menu");
                    }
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
        if (ok && (st.HdrProfiles.Count > 0 || st.Wide.Count > 0 || st.Vcp.Count > 0))
        {
            // Écran débranché : son profil HDR, sa gestion des couleurs et ses réglages d'origine restent à remettre quand il reviendra.
            _state = new PictureState { HdrProfiles = st.HdrProfiles, Wide = st.Wide, Vcp = st.Vcp };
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
            // Pas encore d'application (démarrage, analyse en cours) : état noté, rien à réappliquer.
            if (_hdrSeen.Count == 0) _hdrSeen = hdr;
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
                    // Auto IA : HDR basculé par l'utilisateur (pas par AstraHub) avec un jeu ou une appli au premier plan :
                    // retenu pour ce jeu ou cette appli (bureau et AstraHub exclus).
                    bool on = hdr.Values.Any(x => x);
                    if (Opt.Active == Faithful && DateTime.UtcNow - _hdrSwitched > TimeSpan.FromSeconds(10) && ForegroundPlaying() is { } g && g.Hdr != on)
                    {
                        lock (_playGate) g.Hdr = on;
                        if (g.Game != null) Opt.HdrGames[g.Id] = on; else Opt.HdrApps[g.Path] = on;
                        _gamesCache = null;
                        if (_state != null) _state.HdrSet = on;   // bascule voulue pour ce jeu : l'état HDR d'origine reste à rendre
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(App.SaveSettings);
                        Log.Info($"Auto IA : HDR {(on ? "activé" : "coupé")} avec {g.Name}, retenu.");
                    }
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
