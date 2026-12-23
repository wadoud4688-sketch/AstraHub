using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Un exemplaire jouable d'un jeu : un fichier (ou dossier) et un émulateur qui sait le lancer.</summary>
public record GameCopy(Emulator Emulator, RomEntry Rom);

/// <summary>Jeu de la bibliothèque des émulateurs : un même jeu vu par plusieurs émulateurs ou en plusieurs fichiers n'apparaît qu'une fois.</summary>
public class EmuGame : Observable
{
    public const double ShelfHeight = 232;

    private ImageSource? _cover;
    private bool _hasArt;
    private double _caseWidth;

    public required string Key { get; init; }
    public required ConsoleDef Console { get; init; }
    private string _title = "";
    /// <summary>Nom du fichier nettoyé, remplacé par le titre officiel dès qu'il est connu.</summary>
    public required string Title { get => _title; set => Set(ref _title, value); }
    public required CoverQuery Query { get; init; }
    public List<GameCopy> Copies { get; } = new();

    public ImageSource? Cover { get => _cover; private set => Set(ref _cover, value); }
    /// <summary>Vraie jaquette (téléchargée ou choisie) et non jaquette provisoire.</summary>
    public bool HasArt { get => _hasArt; private set => Set(ref _hasArt, value); }
    public double CaseWidth { get => _caseWidth; private set => Set(ref _caseWidth, value); }
    public double CaseHeight => ShelfHeight;
    public Brush SpineBrush { get; private set; } = Brushes.Black;

    private ImageSource? _spineImage, _backImage;
    /// <summary>Tranche et dos officiels (boîtier modélisé) ; null tant qu'ils ne sont pas trouvés.</summary>
    public ImageSource? SpineImage { get => _spineImage; private set => Set(ref _spineImage, value); }
    public ImageSource? BackImage { get => _backImage; private set => Set(ref _backImage, value); }
    /// <summary>Épaisseur du boîtier (fraction de la largeur) : réelle pour une console modélisée.</summary>
    public double CaseDepth => CaseShape?.Depth ?? 0.1;
    /// <summary>Forme du boîtier réel (coins, arêtes, encoche, liserés) ; null : boîtier simple.</summary>
    public AstraHub.Controls.CaseShape? CaseShape
    {
        get
        {
            if (!Modeled) return null;
            var (spine, front) = RomCovers.CaseRatios(Key);
            return Console.Case!.ShapeFor(spine, front);   // proportions mesurées sur le scan de ce jeu
        }
    }
    /// <summary>Plastique du boîtier réel (dessus, dessous, côté d'ouverture) ; null : tranches de la couleur de la console.</summary>
    public Brush? PlasticBrush => Modeled ? _plastic : null;
    /// <summary>Liseré transparent autour de la jaquette, s'il diffère des côtés du boîtier.</summary>
    public Color? RimColor => Modeled && Console.Case!.Rim is string rim ? CoverArt.ColorOf(rim) : null;
    private Brush? _plastic;
    private double _artAspect;

    /// <summary>Boîtier réel seulement avec la vraie tranche officielle : sans illustration, la jaquette reste simple.</summary>
    public bool Modeled => Console.Case != null && SpineImage != null;

    private double Aspect => CaseShape?.Aspect ?? (_artAspect > 0 ? _artAspect : Console.Aspect);

    private void ShowCase(string? spine, string? back)
    {
        if (spine == null) return;
        SpineImage = Image(spine);
        BackImage = back == null ? null : Image(back);
        CaseWidth = Math.Round(ShelfHeight * Aspect);
        Raise(nameof(CaseDepth)); Raise(nameof(CaseShape)); Raise(nameof(PlasticBrush)); Raise(nameof(Modeled)); Raise(nameof(RimColor));
    }

    /// <summary>Boîte complète en 3D, à la demande : scan officiel complet (GameTDB), sinon rien (aucune invention).</summary>
    public async Task<bool> InstallCaseAsync()
    {
        if (Console.Case == null) return false;
        var (spine, back) = await RomCovers.ResolveCaseAsync(Query, force: true);
        ShowCase(spine, back);
        return spine != null;
    }

    /// <summary>Retire la boîte 3D : la jaquette redevient simple.</summary>
    public void RemoveCase()
    {
        // Boîte faite d'un scan choisi à la main : la face découpée part aussi, la jaquette d'origine revient.
        string? scanFace = RomCovers.IsScanFace(Key) ? RomCovers.Cached(Key) : null;
        RomCovers.ForgetCase(Key);
        if (scanFace != null)
        {
            RomCovers.Forget(Key);
            try { File.Delete(scanFace); } catch { }
            _ = ResolveAsync(force: true);
        }
        SpineImage = null;
        BackImage = null;
        CaseWidth = Math.Round(ShelfHeight * Aspect);
        Raise(nameof(CaseDepth)); Raise(nameof(CaseShape)); Raise(nameof(PlasticBrush)); Raise(nameof(Modeled)); Raise(nameof(RimColor));
    }
    public Brush AccentBrush { get; private set; } = Brushes.Gray;

    public DateTime? LastPlayed => App.Settings.RomPlays.TryGetValue(Key, out var p) ? p.Last : null;
    public string Subtitle
    {
        get
        {
            string played = LastPlayed is DateTime d ? Ago(d) : "Jamais lancé";
            int files = Copies.Select(c => c.Rom.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            return files > 1 ? $"{played} · {files} versions" : played;
        }
    }

    public void RefreshPlayed() { Raise(nameof(LastPlayed)); Raise(nameof(Subtitle)); }

    /// <summary>
    /// Décode à l'avance, hors du fil d'interface, les images que <see cref="Prepare"/> affichera (jaquette, tranche et dos
    /// du boîtier) : Prepare les retrouve en mémoire au lieu de les décoder pendant l'animation d'ouverture du mode canapé.
    /// </summary>
    public void Warm()
    {
        try
        {
            var warm = new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
            void Keep(string? file) { if (!string.IsNullOrEmpty(file)) warm[file] = CoverArt.Load(file); }
            Keep(RomCovers.Cached(Key));
            if (Console.Case != null && RomCovers.CachedCase(Key) is (string spine, var back)) { Keep(spine); Keep(back); }
            _warm = warm;
        }
        catch { }
    }

    /// <summary>
    /// Images décodées par <see cref="Warm"/>, gardées par le jeu lui-même jusqu'à <see cref="Prepare"/> : une grande
    /// bibliothèque qui dépasse le cache des jaquettes ne les fait pas décoder une deuxième fois sur le fil d'interface.
    /// </summary>
    private Dictionary<string, BitmapSource?>? _warm;

    private BitmapSource? Image(string? file) =>
        file != null && _warm != null && _warm.TryGetValue(file, out var image) ? image : CoverArt.Load(file);

    public void Prepare()
    {
        var spine = new SolidColorBrush(CoverArt.ColorOf(Console.Spine)); spine.Freeze();
        var accent = new SolidColorBrush(CoverArt.ColorOf(Console.Accent)); accent.Freeze();
        SpineBrush = spine;
        AccentBrush = accent;
        if (Console.Case is CaseModel model)
        {
            // Plastique transparent vu par la tranche : clair au centre, plus sombre aux arêtes.
            // Plastique vu par la tranche (de la face vers le dos) : arêtes claires, corps translucide de la couleur du
            // boîtier (clair pour PS3 / PSP, bleu pour PS4), jointure sombre des deux coques au milieu.
            var body = CoverArt.ColorOf(model.Plastic);
            var edge = CoverArt.ColorOf(model.PlasticEdge);
            Color Light(Color c, double t) => Color.FromRgb((byte)(c.R + (255 - c.R) * t), (byte)(c.G + (255 - c.G) * t), (byte)(c.B + (255 - c.B) * t));
            Color Alpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
            var seam = Color.FromArgb(0xF0, (byte)(edge.R * 0.3), (byte)(edge.G * 0.3), (byte)(edge.B * 0.3));
            var plastic = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 0) };
            foreach (var (c, o) in new[] { (Alpha(Light(body, 0.6), 0xF0), 0.0), (Alpha(body, 0xB8), 0.16), (Alpha(edge, 0x9C), 0.44), (seam, 0.49), (seam, 0.51),
                                          (Alpha(edge, 0x9C), 0.56), (Alpha(body, 0xB8), 0.84), (Alpha(Light(body, 0.6), 0xF0), 1.0) })
                plastic.GradientStops.Add(new GradientStop(c, o));
            plastic.Freeze();
            _plastic = plastic;
            // Jaquette choisie à la main avant la 1.25 qui est en fait un scan complet : découpée une fois en boîte 3D.
            RomCovers.UpgradeManualScan(Query);
            var (cachedSpine, cachedBack) = RomCovers.CachedCase(Key);
            ShowCase(cachedSpine, cachedBack);
        }
        ApplyOfficialTitle();
        string? cached = RomCovers.Cached(Key);
        if (cached == null || !ShowArt(cached)) ShowPlaceholder();
        _warm = null;
    }

    private void ShowPlaceholder()
    {
        Cover = CoverArt.Generate(Console, Title, Console.Aspect);
        _artAspect = Console.Aspect;
        CaseWidth = Math.Round(ShelfHeight * Aspect);
        HasArt = false;
    }

    /// <summary>Affiche une jaquette ; sa largeur suit les proportions de l'image (boîtier Switch étroit, PS3 plus large…).</summary>
    public bool ShowArt(string file)
    {
        var image = Image(file);
        if (image == null || image.PixelHeight == 0) return false;
        double aspect = Math.Clamp((double)image.PixelWidth / image.PixelHeight, 0.5, 1.5);
        // Boîtier réel : ses propres proportions (la jaquette se place dedans, avec les liserés de plastique).
        _artAspect = aspect;
        CaseWidth = Math.Round(ShelfHeight * Aspect);
        Cover = image;
        HasArt = true;
        return true;
    }

    public async Task ResolveAsync(bool force = false)
    {
        if (force) RomCovers.Forget(Key);
        string? file = await RomCovers.ResolveAsync(Query, force) ?? ComposeFromGameArt();
        ApplyOfficialTitle();
        if (file != null) ShowArt(file);
        else if (force) ShowPlaceholder();
    }

    /// <summary>
    /// Jeux PS4 / PS Vita sans jaquette publique : boîtier composé avec les illustrations officielles que le jeu
    /// contient (sce_sys\icon0.png, pic1.png). À appeler sur le fil d'interface (dessin WPF).
    /// </summary>
    private string? ComposeFromGameArt()
    {
        foreach (var copy in Copies)
        {
            var (icon, background) = DiscIds.SceArt(copy.Rom.Path);
            if (icon == null && background == null) continue;
            string target = RomCovers.LocalArtFile(Query);
            if (!CoverArt.ComposeFromGameArt(Console, Title, icon, background, target)) continue;
            RomCovers.RememberLocal(Query, target);
            return target;
        }
        return null;
    }

    private void ApplyOfficialTitle()
    {
        string official = RomCovers.TitleOf(Key);
        if (official.Length > 0) Title = official;
    }

    /// <summary>Boîte 3D depuis un scan complet choisi ; faux (et rien de changé) si l'image n'en est pas un.</summary>
    public bool InstallCaseFromFile(string imagePath)
    {
        if (RomCovers.SetManualCase(Query, imagePath) is not var (front, spine, back)) return false;
        ShowArt(front);
        ShowCase(spine, back);
        return true;
    }

    /// <summary>Image choisie à la main. Retourne vrai si c'était un scan complet, découpé en boîte 3D.</summary>
    public bool SetManual(string imagePath)
    {
        // Scan complet (dos + tranche + face) aux proportions du boîtier : boîte 3D, comme avec un scan GameTDB.
        if (RomCovers.SetManualCase(Query, imagePath) is var (front, spine, back))
        {
            ShowArt(front);
            ShowCase(spine, back);
            return true;
        }
        string file = RomCovers.SetManual(Query, imagePath);
        ShowArt(file);
        return false;
    }

    /// <summary>Exemplaire à lancer : celui de la dernière partie s'il existe encore, sinon le premier dont l'émulateur est présent.</summary>
    public GameCopy? DefaultCopy()
    {
        if (App.Settings.RomPlays.TryGetValue(Key, out var p))
        {
            var last = Copies.FirstOrDefault(c => c.Emulator.Id == p.EmulatorId && c.Rom.Path.Equals(p.RomPath, StringComparison.OrdinalIgnoreCase) && c.Emulator.Exists);
            if (last != null) return last;
        }
        return Copies.FirstOrDefault(c => c.Emulator.Exists) ?? Copies.FirstOrDefault();
    }

    /// <summary>
    /// Meilleur émulateur pour ce jeu, parmi ceux qui sont présents : d'abord celui avec lequel vos parties ont
    /// réussi (au moins 5 minutes) et qui n'a pas planté au lancement ; à égalité, la version la plus récente.
    /// </summary>
    public (GameCopy? Copy, string Reason) Best()
    {
        var candidates = Copies.Where(c => c.Emulator.Exists).GroupBy(c => c.Emulator.Id).Select(g => g.First()).ToList();
        if (candidates.Count == 0) return (Copies.FirstOrDefault(), "aucun émulateur présent");
        if (candidates.Count == 1) return (candidates[0], "seul émulateur disponible pour ce jeu");
        var ranked = candidates.Select(c => (Copy: c, Score: Score(c), Built: EmuLibrary.BuildDate(c.Emulator.ExePath)))
            .OrderByDescending(x => x.Score).ThenByDescending(x => x.Built).ToList();
        var top = ranked[0];
        if (top.Score > ranked[1].Score)
        {
            var t = Track(top.Copy);
            return (top.Copy, t is { Ok: > 0 } ? $"{t.Ok} partie{(t.Ok > 1 ? "s" : "")} réussie{(t.Ok > 1 ? "s" : "")} avec cet émulateur" : "les autres ont échoué au lancement");
        }
        return (top.Copy, "version la plus récente (" + top.Built.ToString("d MMM yyyy") + ")");
    }

    private EmuTrack? Track(GameCopy c) => App.Settings.Emu.Tracks.TryGetValue(Key + "|" + c.Emulator.Id, out var t) ? t : null;

    private double Score(GameCopy c) => Track(c) is EmuTrack t ? t.Ok * 3 - t.Fail * 4 + Math.Min(t.Minutes / 30, 5) : 0;

    /// <summary>Exemplaire à lancer : le meilleur si l'option est active, sinon celui de la dernière partie.</summary>
    public GameCopy? PlayCopy() => App.Settings.Emu.AutoBest ? Best().Copy : DefaultCopy();

    public static string Ago(DateTime when)
    {
        var span = DateTime.Now - when;
        if (span.TotalMinutes < 2) return "Joué à l'instant";
        if (span.TotalHours < 1) return $"Joué il y a {(int)span.TotalMinutes} min";
        if (span.TotalDays < 1 && when.Date == DateTime.Today) return $"Joué aujourd'hui";
        if (when.Date == DateTime.Today.AddDays(-1)) return "Joué hier";
        if (span.TotalDays < 30) return $"Joué il y a {(int)Math.Ceiling(span.TotalDays)} jours";
        return "Joué le " + when.ToString("d MMMM yyyy");
    }
}

/// <summary>Étagère d'une console : ses jeux, triés par titre.</summary>
public class ConsoleShelf
{
    public required ConsoleDef Console { get; init; }
    public required List<EmuGame> Games { get; init; }
    public Brush AccentBrush => Games.FirstOrDefault()?.AccentBrush ?? Brushes.Gray;
    public string CountText => Games.Count == 1 ? "1 jeu" : $"{Games.Count} jeux";
}

public static class EmuLibrary
{
    internal static readonly Regex NotAGame = new(@"[\[(](upd(ate)?|dlc|patch|demo)[^\])]*[\])]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Regroupe les jeux de tous les émulateurs : même console + même identifiant (ou même titre) = un seul jeu.
    /// Les mises à jour et contenus additionnels Switch ne sont pas des jeux : ils restent dans la liste de l'émulateur.
    /// À appeler hors du fil d'interface (lecture des en-têtes de disques).
    /// </summary>
    public static List<EmuGame> Build(IEnumerable<(Emulator Emulator, List<RomEntry> Roms)> sources)
    {
        var games = BuildCore(sources);
        foreach (var g in games) foreach (var c in g.Copies) KnownRoms[c.Rom.Path] = (g.Key, g.Title, g.Console.Name);
        Last = games;
        return games;
    }

    /// <summary>Jeux de la dernière lecture (journal, sauvegardes).</summary>
    public static List<EmuGame> Last { get; private set; } = new();
    /// <summary>Fichier de jeu → jeu (clé, titre, console).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Key, string Title, string Console)> KnownRoms = new(StringComparer.OrdinalIgnoreCase);

    private static List<EmuGame> BuildCore(IEnumerable<(Emulator Emulator, List<RomEntry> Roms)> sources)
    {
        var games = new Dictionary<string, EmuGame>();
        var order = new List<EmuGame>();
        var isoConsoles = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (emu, roms) in sources)
            foreach (var rom in roms)
            {
                string file = Path.GetFileName(rom.Path.TrimEnd('\\'));
                if (NotAGame.IsMatch(file)) continue;
                var console = ConsoleCatalog.For(emu, rom.Path);
                // Image ISO d'une autre console (ISO PS3 vue par PCSX2, ISO PS2 vue par RPCS3…) : pas un jeu de cet émulateur.
                if (rom.Path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) && console.Id is "ps2" or "ps3" or "psp")
                {
                    if (!isoConsoles.TryGetValue(rom.Path, out var real)) isoConsoles[rom.Path] = real = DiscIds.IsoConsole(rom.Path);
                    if (real != null && real != console.Id) continue;
                }
                string? id = null, mergeId = null;
                if (console == ConsoleCatalog.Switch)
                {
                    mergeId = DiscIds.SwitchTitleId(file);
                    if (mergeId != null && !DiscIds.IsSwitchBase(mergeId)) continue;
                }
                else if (console == ConsoleCatalog.Ps3)
                {
                    id = DiscIds.Ps3InText(rom.Detail + " " + rom.Path);
                    if (id == null && rom.Path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
                        id = DiscIds.Ps3Iso(rom.Path)?.GetValueOrDefault("TITLE_ID");
                }
                else if (console == ConsoleCatalog.Wii || console == ConsoleCatalog.GameCube) id = DiscIds.Nintendo(rom.Path)?.Id;
                else if (console == ConsoleCatalog.Nds || console == ConsoleCatalog.N3ds) id = DiscIds.Handheld(rom.Path);
                else if (console == ConsoleCatalog.Ps4 || console == ConsoleCatalog.Vita || console == ConsoleCatalog.Ps5) id = mergeId = DiscIds.SceTitleId(rom.Detail + " " + rom.Path);
                string title = rom.Name;
                if (console == ConsoleCatalog.Ps2)
                {
                    // Numéro de série (SLES-53309) : dans le nom du fichier, sinon dans SYSTEM.CNF de l'image ISO.
                    id = DiscIds.Ps2SerialInText(file) ?? (rom.Path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ? DiscIds.Ps2Serial(rom.Path) : null);
                }
                else if (console == ConsoleCatalog.Psp)
                {
                    id = DiscIds.PspIdInText(file);
                    if (rom.Path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) && DiscIds.PspIso(rom.Path) is { } sfo)
                    {
                        id ??= DiscIds.PspIdInText(sfo.GetValueOrDefault("DISC_ID", ""));
                        if (sfo.GetValueOrDefault("TITLE", "").Trim() is { Length: > 0 } t) title = t.Replace("™", "").Replace("®", "").Replace('\n', ' ').Trim();
                    }
                }
                else if (console == ConsoleCatalog.WiiU && DiscIds.WiiUMeta(rom.Path) is { } meta)
                {
                    // Jeu décompressé : identifiant exact et titre officiel lus dans meta\meta.xml.
                    id = meta.TdbId;
                    mergeId = meta.TitleId;
                    if (meta.Title != null) title = meta.Title;
                }
                if (string.IsNullOrWhiteSpace(id)) id = null;

                string key = console.Id + ":" + (mergeId ?? id ?? RomCovers.Norm(title));
                if (!games.TryGetValue(key, out var game))
                {
                    game = new EmuGame
                    {
                        Key = key,
                        Console = console,
                        Title = title,
                        Query = new CoverQuery(console, title, id, RomCovers.RegionFromTags(file), key),
                    };
                    games[key] = game;
                    order.Add(game);
                }
                game.Copies.Add(new GameCopy(emu, rom));
            }
        return order;
    }

    /// <summary>Lit les dossiers de tous les émulateurs (hors du fil d'interface) et regroupe les jeux.</summary>
    public static async Task<List<EmuGame>> ScanAsync(IReadOnlyList<Emulator> emulators)
    {
        var sources = new List<(Emulator, List<RomEntry>)>();
        foreach (var emu in emulators)
        {
            var roms = await Task.Run(() => { try { return EmulatorService.ScanRoms(emu); } catch (Exception ex) { Log.Error("Analyse des ROM", ex); return new List<RomEntry>(); } });
            emu.RomCount = roms.Count;
            sources.Add((emu, roms));
        }
        return await Task.Run(() => Build(sources));
    }

    /// <summary>Étagères par console : la console la plus fournie d'abord.</summary>
    public static List<ConsoleShelf> Shelves(IEnumerable<EmuGame> games) =>
        games.GroupBy(g => g.Console.Id)
            .Select(g => new ConsoleShelf { Console = g.First().Console, Games = g.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList() })
            .OrderByDescending(s => s.Games.Count).ThenBy(s => s.Console.Name)
            .ToList();

    private static readonly Dictionary<string, DateTime> BuildDates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Date de compilation de l'exécutable (en-tête PE), sinon date du fichier.</summary>
    public static DateTime BuildDate(string exe)
    {
        lock (BuildDates)
        {
            if (BuildDates.TryGetValue(exe, out var known)) return known;
            DateTime date = DateTime.MinValue;
            try
            {
                using var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var head = new byte[4096];
                int n = fs.Read(head, 0, head.Length);
                int pe = n >= 0x40 ? BitConverter.ToInt32(head, 0x3C) : -1;
                if (pe > 0 && pe + 12 <= n && head[pe] == 'P' && head[pe + 1] == 'E')
                {
                    var stamp = DateTimeOffset.FromUnixTimeSeconds(BitConverter.ToUInt32(head, pe + 8)).UtcDateTime;
                    // Certaines compilations « reproductibles » mettent une valeur sans rapport avec la date.
                    if (stamp.Year >= 2015 && stamp <= DateTime.UtcNow.AddDays(1)) date = stamp.ToLocalTime();
                }
                if (date == DateTime.MinValue) date = File.GetLastWriteTime(exe);
            }
            catch { }
            return BuildDates[exe] = date;
        }
    }

    /// <summary>
    /// Résultat d'une partie : au moins 5 minutes = réussie ; émulateur jamais apparu ou fermé en moins d'une minute
    /// = lancement raté. Entre les deux, seul le temps de jeu compte.
    /// </summary>
    public static void RecordResult(EmuGame game, GameCopy copy, bool started, TimeSpan duration, bool save = true)
    {
        string key = game.Key + "|" + copy.Emulator.Id;
        if (!App.Settings.Emu.Tracks.TryGetValue(key, out var t)) App.Settings.Emu.Tracks[key] = t = new EmuTrack();
        if (!started || duration < TimeSpan.FromMinutes(1)) t.Fail++;
        else if (duration >= TimeSpan.FromMinutes(5)) t.Ok++;
        t.Minutes += Math.Round(duration.TotalMinutes, 1);
        t.Last = DateTime.Now;
        if (save) App.SaveSettings();
        Log.Info($"Partie de {game.Title} avec {copy.Emulator.Name} : {(started ? $"{duration.TotalMinutes:0.0} min" : "jamais démarrée")} → réussies {t.Ok}, ratées {t.Fail}.");
    }

    public static void RecordPlay(EmuGame game, GameCopy copy)
    {
        App.Settings.RomPlays[game.Key] = new RomPlay { EmulatorId = copy.Emulator.Id, RomPath = copy.Rom.Path, Last = DateTime.Now };
        App.SaveSettings();
        game.RefreshPlayed();
    }
}
