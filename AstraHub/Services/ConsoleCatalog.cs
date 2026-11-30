using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Console émulée : nom, couleurs de son boîtier, proportions de sa jaquette et sources de jaquettes officielles.
/// <para><b>Tdb</b> : base GameTDB (art.gametdb.com : jaquettes scannées, par identifiant du jeu).
/// <b>Libretro</b> : dossier du serveur de vignettes de RetroArch (thumbnails.libretro.com, par nom No-Intro / Redump).
/// <b>IdCovers</b> : adresse d'une boîte officielle d'après l'identifiant du jeu ({id}), essayée en premier.</para>
/// </summary>
public record ConsoleDef(string Id, string Name, string Spine, string Accent, double Aspect, string? Tdb = null, string? Libretro = null,
    string? IdCovers = null, string? IdCoversName = null, CaseModel? Case = null)
{
    public override string ToString() => Name;
}

/// <summary>
/// Boîtier réel d'une console. Les proportions de la jaquette et l'épaisseur viennent du <b>scan officiel complet</b> de
/// chaque jeu (dos + tranche + face, GameTDB « coverfull ») : la tranche y est repérée, puis mesurée. Seuls le plastique
/// autour de la jaquette (liserés, coins, arêtes, encoche) vient des dimensions du boîtier de la console, en mm.
/// </summary>
/// <param name="FrontMm">Largeur de la face de la jaquette (mm), référence des autres cotes.</param>
/// <param name="SpineMm">Tranche attendue (mm) : sert à chercher la tranche dans le scan, et faute de mieux.</param>
/// <param name="InsertHeightMm">Hauteur attendue de la jaquette (mm), idem.</param>
public record CaseModel(double FrontMm, double SpineMm, double InsertHeightMm, double RimOpenMm, double RimVerticalMm,
    double CornerMm, double BevelMm, double NotchLengthMm, double NotchDepthMm, string Plastic, string PlasticEdge, string? Rim = null)
{
    /// <summary>Tranche / largeur de face attendues.</summary>
    public double ExpectedSpine => SpineMm / FrontMm;
    /// <summary>Largeur / hauteur de face attendues.</summary>
    public double ExpectedFront => FrontMm / InsertHeightMm;
    /// <summary>Part de la tranche dans la largeur du scan complet, et rapport largeur / hauteur du scan, attendus.</summary>
    public double ExpectedSpineShare => ExpectedSpine / (2 + ExpectedSpine);
    public double ExpectedScanAspect => (2 + ExpectedSpine) * ExpectedFront;

    /// <summary>
    /// Forme 3D (en fraction de la largeur du boîtier) d'après les mesures du scan de ce jeu : tranche / face et
    /// largeur / hauteur de la face (0 : valeurs attendues).
    /// </summary>
    public AstraHub.Controls.CaseShape ShapeFor(double spineRatio, double frontAspect)
    {
        if (spineRatio <= 0) spineRatio = ExpectedSpine;
        if (frontAspect <= 0) frontAspect = ExpectedFront;
        double front = FrontMm, height = front / frontAspect;                      // cotes de la jaquette de ce jeu
        double width = front + RimOpenMm, caseHeight = height + 2 * RimVerticalMm;  // boîtier en plastique autour
        return new(width / caseHeight, spineRatio * front / width, CornerMm / width, BevelMm / width,
            RimOpenMm / width, RimVerticalMm / width, NotchLengthMm / width, NotchDepthMm / width);
    }
}

public static class ConsoleCatalog
{
    /// <summary>
    /// PS3 (type Blu-ray) : plastique transparent de 133 × 167 mm, tranche de 14 mm, jaquette de 129,5 × 150 mm par face ;
    /// liseré clair en haut, en bas et côté ouverture, coins arrondis, encoche pour le pouce sur la coque avant.
    /// </summary>
    public static readonly CaseModel Ps3Case = new(129.5, 14, 150, 3.5, 8.5, 5, 2.6, 86.4, 2.4, "#E3E7EE", "#AEB5C2");
    /// <summary>
    /// Switch : boîtier d'environ 105 × 170 × 11 mm ; la jaquette est sous un plastique transparent qui la dépasse
    /// d'environ 2,5 mm tout autour ; côtés du boîtier transparents eux aussi (seule la tranche de la jaquette est en couleur) ; fente rectangulaire pour le pouce au milieu du côté d'ouverture.
    /// </summary>
    public static readonly CaseModel SwitchCase = new(103.5, 11, 167, 2.5, 2.5, 5, 2.4, 69.1, 2.2, "#E3E7EE", "#AEB5C2", Rim: "#E3E7EE");
    /// <summary>Wii (format DVD) : boîtier blanc de 135 × 190 × 14 mm, jaquette de 129,5 × 181 mm par face.</summary>
    public static readonly CaseModel WiiCase = new(129.5, 14, 181, 5.5, 4.5, 5, 2.6, 0, 0, "#F1F2F4", "#C4C8CE");
    /// <summary>Wii U (format DVD) : boîtier bleu translucide de 135 × 190 × 14 mm.</summary>
    public static readonly CaseModel WiiUCase = new(129.5, 14, 181, 5.5, 4.5, 5, 2.6, 0, 0, "#39A9DE", "#16648C");
    /// <summary>
    /// PS2 (format DVD) : boîtier de 135 × 190 × 14 mm, plastique bleu, jaquette de 129,5 × 183 mm par face sous la pochette
    /// transparente. Pas de base publique de scans complets PS2 : la boîte 3D se fait avec un scan complet choisi à la main.
    /// </summary>
    public static readonly CaseModel Ps2Case = new(129.5, 14, 183, 5.5, 3.5, 5, 2.6, 0, 0, "#2350C8", "#12307E");
    /// <summary>DS / 3DS : boîtier transparent d'environ 137 × 125 × 14 mm (plus large que haut), jaquette sur toute la face.</summary>
    public static readonly CaseModel HandheldCase = new(135, 14, 120, 2, 2.5, 4.5, 2.4, 0, 0, "#E3E7EE", "#AEB5C2");

    public static readonly ConsoleDef Switch = new("switch", "Nintendo Switch", "#E60012", "#FF3B4A", 0.62, Tdb: "switch", Case: SwitchCase);
    public static readonly ConsoleDef Ps3 = new("ps3", "PlayStation 3", "#15171C", "#3D7BEA", 0.86, Tdb: "ps3", Libretro: "Sony - PlayStation 3", Case: Ps3Case);
    public static readonly ConsoleDef Ps2 = new("ps2", "PlayStation 2", "#0E1118", "#2F5BD3", 0.71, Libretro: "Sony - PlayStation 2",
        IdCovers: "https://raw.githubusercontent.com/xlenore/ps2-covers/main/covers/default/{id}.jpg", IdCoversName: "base de PCSX2 (xlenore)", Case: Ps2Case);
    public static readonly ConsoleDef Ps1 = new("ps1", "PlayStation", "#26272B", "#A0A4B0", 0.98, Libretro: "Sony - PlayStation");
    public static readonly ConsoleDef Ps4 = new("ps4", "PlayStation 4", "#0B2C6B", "#2F6FE4", 0.81, Libretro: "Sony - PlayStation 4");
    public static readonly ConsoleDef Psp = new("psp", "PSP", "#101114", "#9AA0AD", 0.58, Libretro: "Sony - PlayStation Portable",
        IdCovers: "https://raw.githubusercontent.com/jimbob4000/hexflow-covers/main/Covers/PSP/{id}.png", IdCoversName: "base HexFlow");
    public static readonly ConsoleDef Vita = new("vita", "PS Vita", "#1A2A55", "#3E7BFA", 0.78, Libretro: "Sony - PlayStation Vita",
        IdCovers: "https://raw.githubusercontent.com/jimbob4000/hexflow-covers/main/Covers/PSVita/{id}.png", IdCoversName: "base HexFlow");
    /// <summary>Prête pour l'avenir : aucun émulateur PS5 ne fait tourner les jeux du commerce aujourd'hui, et il n'existe pas de base publique de jaquettes PS5.</summary>
    public static readonly ConsoleDef Ps5 = new("ps5", "PlayStation 5", "#EEF1F6", "#2F6FE4", 0.81);
    public static readonly ConsoleDef Wii = new("wii", "Wii", "#E9EBEF", "#2BB6E8", 0.71, Tdb: "wii", Libretro: "Nintendo - Wii", Case: WiiCase);
    public static readonly ConsoleDef GameCube = new("gc", "GameCube", "#17151F", "#7B5CD6", 0.71, Tdb: "wii", Libretro: "Nintendo - GameCube");
    public static readonly ConsoleDef WiiU = new("wiiu", "Wii U", "#0F9AD6", "#27B4F0", 0.71, Tdb: "wiiu", Libretro: "Nintendo - Wii U", Case: WiiUCase);
    public static readonly ConsoleDef N3ds = new("3ds", "Nintendo 3DS", "#C8161D", "#F0444B", 1.08, Tdb: "3ds", Libretro: "Nintendo - Nintendo 3DS", Case: HandheldCase);
    public static readonly ConsoleDef Nds = new("ds", "Nintendo DS", "#D9DBE0", "#9AA3B5", 1.08, Tdb: "ds", Libretro: "Nintendo - Nintendo DS", Case: HandheldCase);
    public static readonly ConsoleDef N64 = new("n64", "Nintendo 64", "#1B1B1F", "#E8B21A", 1.38, Libretro: "Nintendo - Nintendo 64");
    public static readonly ConsoleDef Snes = new("snes", "Super Nintendo", "#4D3E86", "#8E7BE0", 1.38, Libretro: "Nintendo - Super Nintendo Entertainment System");
    public static readonly ConsoleDef Nes = new("nes", "NES", "#1E1E22", "#D33A2C", 0.72, Libretro: "Nintendo - Nintendo Entertainment System");
    public static readonly ConsoleDef Gb = new("gb", "Game Boy", "#7C7F86", "#8BAC0F", 1.0, Libretro: "Nintendo - Game Boy");
    public static readonly ConsoleDef Gbc = new("gbc", "Game Boy Color", "#5B2B91", "#B048E0", 1.0, Libretro: "Nintendo - Game Boy Color");
    public static readonly ConsoleDef Gba = new("gba", "Game Boy Advance", "#3B2E8A", "#6E5BE6", 1.0, Libretro: "Nintendo - Game Boy Advance");
    public static readonly ConsoleDef MegaDrive = new("md", "Mega Drive", "#141414", "#E23A2F", 0.72, Libretro: "Sega - Mega Drive - Genesis");
    public static readonly ConsoleDef MasterSystem = new("sms", "Master System", "#E9E9EA", "#D63E2E", 0.72, Libretro: "Sega - Master System - Mark III");
    public static readonly ConsoleDef GameGear = new("gg", "Game Gear", "#1C1C1E", "#2E6CE0", 0.72, Libretro: "Sega - Game Gear");
    public static readonly ConsoleDef Dreamcast = new("dc", "Dreamcast", "#E8E8EA", "#F26522", 1.0, Libretro: "Sega - Dreamcast");
    public static readonly ConsoleDef Saturn = new("saturn", "Saturn", "#1C1C20", "#4B6CD1", 1.0, Libretro: "Sega - Saturn");
    public static readonly ConsoleDef Pce = new("pce", "PC Engine", "#E4E4E6", "#E05A2B", 0.85, Libretro: "NEC - PC Engine - TurboGrafx 16");
    public static readonly ConsoleDef Xbox = new("xbox", "Xbox", "#0F1A0F", "#53B83A", 0.71, Libretro: "Microsoft - Xbox");
    public static readonly ConsoleDef Xbox360 = new("x360", "Xbox 360", "#E9ECEF", "#5DC21E", 0.71, Libretro: "Microsoft - Xbox 360");
    public static readonly ConsoleDef Arcade = new("arcade", "Arcade", "#18181C", "#F2C230", 0.75, Libretro: "MAME");
    public static ConsoleDef Other(string name) => new("autre:" + name.ToLowerInvariant(), name.Length > 0 ? name : "Autres jeux", "#2A2F3D", "#8C93A8", 0.71);

    public static readonly ConsoleDef[] All =
        { Switch, Ps3, Ps2, Ps1, Ps5, Ps4, Psp, Vita, Wii, GameCube, WiiU, N3ds, Nds, N64, Snes, Nes, Gb, Gbc, Gba, MegaDrive, MasterSystem, GameGear, Dreamcast, Saturn, Pce, Xbox, Xbox360, Arcade };

    /// <summary>Extension → console, pour les émulateurs multi-systèmes et les fichiers sans ambiguïté.</summary>
    private static readonly Dictionary<string, ConsoleDef> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".nsp"] = Switch, [".xci"] = Switch, [".nsz"] = Switch, [".xcz"] = Switch,
        [".nes"] = Nes, [".fds"] = Nes, [".sfc"] = Snes, [".smc"] = Snes,
        [".n64"] = N64, [".z64"] = N64, [".v64"] = N64,
        [".gb"] = Gb, [".gbc"] = Gbc, [".gba"] = Gba,
        [".nds"] = Nds, [".dsi"] = Nds, [".3ds"] = N3ds, [".cci"] = N3ds, [".cia"] = N3ds, [".3dsx"] = N3ds,
        [".md"] = MegaDrive, [".gen"] = MegaDrive, [".smd"] = MegaDrive, [".sms"] = MasterSystem, [".gg"] = GameGear,
        [".pce"] = Pce, [".gdi"] = Dreamcast, [".cdi"] = Dreamcast,
        [".wbfs"] = Wii, [".wad"] = Wii, [".gcm"] = GameCube, [".wua"] = WiiU, [".wud"] = WiiU, [".wux"] = WiiU, [".rpx"] = WiiU,
    };

    /// <summary>Console d'un jeu : d'après la plateforme de l'émulateur, puis l'extension pour les émulateurs multi-systèmes.</summary>
    public static ConsoleDef For(Emulator emu, string romPath)
    {
        string p = (emu.Platform ?? "").ToLowerInvariant();
        string ext = Path.GetExtension(romPath.TrimEnd('\\'));
        if (p.Contains("switch")) return Switch;
        if (p.Contains("playstation 3") || p.Contains("ps3") || emu.Family == "rpcs3") return Ps3;
        if (p.Contains("playstation 5") || p.Contains("ps5")) return Ps5;
        if (p.Contains("playstation 4") || p.Contains("ps4")) return Ps4;
        if (p.Contains("playstation 2") || p.Contains("ps2")) return Ps2;
        if (p.Contains("vita")) return Vita;
        if (p.Contains("psp")) return Psp;
        if (p.Contains("playstation") || p.Contains("psx") || p.Contains("ps1")) return Ps1;
        if (p.Contains("wii u")) return WiiU;
        if (p.Contains("gamecube") || p.Contains("wii")) return WiiOrGameCube(romPath, p);
        if (p.Contains("3ds")) return N3ds;
        if (p.Contains("nintendo 64") || p.Contains("n64")) return N64;
        if (p.Contains("dreamcast")) return Dreamcast;
        if (p.Contains("xbox 360")) return Xbox360;
        if (p.Contains("xbox")) return Xbox;
        if (p.Contains("arcade")) return Arcade;
        if (p.Contains("saturn")) return Saturn;
        if (ByExtension.TryGetValue(ext, out var byExt)) return byExt;
        if (p.Contains("nintendo ds") || p == "ds") return Nds;
        if (p.Contains("super nintendo") || p.Contains("snes")) return Snes;
        if (p.Contains("nes")) return Nes;
        if (p.Contains("mega drive") || p.Contains("genesis")) return MegaDrive;
        return Other(emu.Platform ?? "");
    }

    /// <summary>Dolphin lit les deux : l'en-tête du disque dit lequel (« type de disque » des images RVZ/WIA).</summary>
    private static ConsoleDef WiiOrGameCube(string romPath, string platform)
    {
        var id = DiscIds.Nintendo(romPath);
        if (id != null) return id.Value.Wii ? Wii : GameCube;
        string ext = Path.GetExtension(romPath);
        if (ext.Equals(".wbfs", StringComparison.OrdinalIgnoreCase) || ext.Equals(".wad", StringComparison.OrdinalIgnoreCase)) return Wii;
        return platform.Contains("gamecube") ? GameCube : Wii;
    }
}
