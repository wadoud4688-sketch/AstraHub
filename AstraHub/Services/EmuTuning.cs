using System.Runtime.InteropServices;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Puissance du PC pour l'émulation : carte graphique (mémoire vidéo), processeur, définition de l'écran.</summary>
public record PcProfile(string Gpu, long Vram, string Cpu, int Cores, int Threads, int ScreenWidth, int ScreenHeight)
{
    /// <summary>Gamme de la carte graphique : 0 intégrée, 1 modeste (&lt; 6 Go), 2 milieu (6 à 12 Go), 3 haut de gamme (12 Go et plus).</summary>
    public int Tier
    {
        get
        {
            string g = Gpu.ToUpperInvariant();
            bool dedicated = g.Contains("RTX") || g.Contains("GTX") || g.Contains(" RX ") || g.Contains("RADEON RX") || g.Contains("ARC ") || g.Contains("QUADRO") || g.Contains("RADEON PRO");
            if (Vram < 2L << 30 || !dedicated && (g.Contains("GRAPHICS") || g.Contains("UHD") || g.Contains("IRIS") || g.Contains("VEGA"))) return 0;
            if (Vram < 6L << 30) return 1;
            if (Vram < 12L << 30) return 2;
            return 3;
        }
    }

    public string TierName => Tier switch { 0 => "graphique intégré", 1 => "carte graphique modeste", 2 => "carte graphique milieu de gamme", _ => "carte graphique haut de gamme" };

    /// <summary>Échelle de rendu Switch (multiple de la définition d'origine) : de quoi remplir l'écran, sans dépasser ce que la carte tient.</summary>
    public double SwitchScale => Pick(ScreenHeight / 900.0, new[] { 1, 1.5, 2, 3, 4 }, Tier switch { 0 or 1 => 1, 2 => 2, _ => 3 });
    /// <summary>Échelle de rendu PS3 en % (les jeux PS3 tournent en 720p).</summary>
    public int Ps3Scale => (int)(100 * Pick(ScreenHeight / 720.0, new[] { 1, 1.5, 2, 3 }, Tier switch { 0 or 1 => 1, 2 => 2, _ => 3 }));

    /// <summary>3DS : l'écran du haut (240 lignes) occupe environ la moitié de la hauteur de la fenêtre.</summary>
    public int N3dsScale => (int)Pick(ScreenHeight / 2.0 / 240, new double[] { 1, 2, 3, 4, 5, 6 }, Tier switch { 0 => 1, 1 => 2, 2 => 3, _ => 5 });
    /// <summary>PS2 : jeux en 448 lignes environ.</summary>
    public int Ps2Scale => (int)Pick(ScreenHeight / 448.0, new double[] { 1, 2, 3, 4, 5, 6 }, Tier switch { 0 => 1, 1 => 2, 2 => 3, _ => 4 });
    /// <summary>PSP : 272 lignes.</summary>
    public int PspScale => (int)Pick(ScreenHeight / 272.0, new double[] { 1, 2, 3, 4, 5, 6, 7, 8 }, Tier switch { 0 => 2, 1 => 3, 2 => 5, _ => 8 });
    /// <summary>PS Vita : 544 lignes.</summary>
    public double VitaScale => Pick(ScreenHeight / 544.0, new[] { 1, 1.5, 2, 3, 4 }, Tier switch { 0 or 1 => 1, 2 => 2, _ => 3 });

    private static double Pick(double wanted, double[] steps, double cap) =>
        Math.Min(steps.FirstOrDefault(s => s >= wanted - 0.05, steps[^1]), cap);

    public string Summary =>
        $"{ShortGpu} ({Math.Round(Vram / (double)(1L << 30))} Go) · {ShortCpu} ({Cores} cœurs) · écran {ScreenWidth}×{ScreenHeight}";

    private string ShortGpu => Gpu.Replace("AMD ", "").Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("(R)", "").Trim();
    private string ShortCpu => System.Text.RegularExpressions.Regex.Replace(Cpu.Replace("AMD ", "").Replace("Intel(R) Core(TM) ", ""), @"\s*(\d+-Core\s+)?Processor\s*$", "").Trim();

    private static PcProfile? _cached;
    public static PcProfile Current => _cached ??= Detect();

    public static PcProfile Detect()
    {
        var (gpu, vram) = ReadGpu();
        string cpu = "";
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpu = (k?.GetValue("ProcessorNameString") as string ?? "").Trim();
        }
        catch { }
        int w = 0, h = 0;
        try
        {
            // L'écran le plus grand : c'est là que les jeux s'affichent en plein écran.
            foreach (string d in Screens.ActiveDevices())
                if (Screens.GetMode(d) is DisplayMode m && (long)m.Width * m.Height > (long)w * h) { w = m.Width; h = m.Height; }
        }
        catch { }
        if (w <= 0 || h <= 0) (w, h) = (1920, 1080);
        return new PcProfile(gpu, vram, cpu, PhysicalCores(), Environment.ProcessorCount, w, h);
    }

    private static (string, long) ReadGpu()
    {
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            string best = ""; long bestMem = 0;
            foreach (var sub in cls?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (sub.Length != 4 || !int.TryParse(sub, out _)) continue;
                try
                {
                    using var k = cls!.OpenSubKey(sub);
                    if (k?.GetValue("DriverDesc") is not string name) continue;
                    long mem = k.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long l => l,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                        _ => k.GetValue("HardwareInformation.MemorySize") switch { int i => (uint)i, byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b, 0), _ => 0 }
                    };
                    if (mem > bestMem || best.Length == 0) { bestMem = mem; best = name; }
                }
                catch { }
            }
            return (best, bestMem);
        }
        catch { return ("", 0); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint length);

    /// <summary>Cœurs physiques (sans l'hyperthreading).</summary>
    private static int PhysicalCores()
    {
        try
        {
            uint len = 0;
            GetLogicalProcessorInformation(IntPtr.Zero, ref len);
            if (len == 0) return Math.Max(1, Environment.ProcessorCount / 2);
            IntPtr buffer = Marshal.AllocHGlobal((int)len);
            try
            {
                if (!GetLogicalProcessorInformation(buffer, ref len)) return Math.Max(1, Environment.ProcessorCount / 2);
                int size = IntPtr.Size == 8 ? 32 : 24, cores = 0;
                for (int offset = 0; offset + size <= len; offset += size)
                    if (Marshal.ReadInt32(buffer, offset + IntPtr.Size) == 0) cores++;   // RelationProcessorCore
                return cores > 0 ? cores : Math.Max(1, Environment.ProcessorCount / 2);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { return Math.Max(1, Environment.ProcessorCount / 2); }
    }
}

/// <summary>Un réglage d'émulateur : section, clé, valeur, et sa description en clair.</summary>
public record Tweak(string Section, string Key, string Value, string Label);

/// <summary>Résultat de la préparation d'un jeu.</summary>
public record TuneResult(bool Applied, string Message, string? File = null);

/// <summary>
/// Réglages optimisés par jeu, d'après la puissance du PC. Ils sont écrits dans les réglages <b>propres à chaque jeu</b>
/// de l'émulateur (les réglages généraux de l'émulateur ne sont pas modifiés) :
/// <list type="bullet">
/// <item>Eden et ses variantes (yuzu, Citron, Sudachi, Lichii, Eglantine…) : config\custom\&lt;identifiant&gt;.ini ;</item>
/// <item>RPCS3 : config\custom_configs\config_&lt;identifiant&gt;.yml.</item>
/// </list>
/// Chaque valeur d'origine est notée (emu_reglages.json) : désactiver l'option remet chaque clé comme elle était,
/// sauf celles que vous avez changées vous-même entre-temps dans l'émulateur.
/// </summary>
public static class EmuTuning
{
    /// <summary>Fichier d'état propre aux tests (ils ne doivent jamais lire ni modifier celui de l'utilisateur).</summary>
    public static string? StateFileOverride { get; set; }
    private static string StateFile => StateFileOverride ?? Path.Combine(AppPaths.Root, "emu_reglages.json");
    private static readonly object Gate = new();

    public class KeyRecord
    {
        /// <summary>Lignes d'origine (null : absente).</summary>
        public string? UseGlobal { get; set; }
        public string? Default { get; set; }
        public string? Value { get; set; }
        /// <summary>Valeur écrite par AstraHub.</summary>
        public string Written { get; set; } = "";
    }

    public class FileRecord
    {
        public bool Existed { get; set; }
        public string Kind { get; set; } = "";
        public string Game { get; set; } = "";
        /// <summary>Fichier créé à partir d'un profil fourni par l'émulateur (supprimé au retour à l'origine).</summary>
        public bool Seeded { get; set; }
        /// <summary>Profil de départ copié (pour ne supprimer le fichier que s'il n'a pas été modifié depuis).</summary>
        public string? SeedPath { get; set; }
        public Dictionary<string, KeyRecord> Keys { get; set; } = new();
    }

    // ───────────── Profils ─────────────
    /// <summary>Émulateurs dont les réglages ont été vérifiés dans leur code source.</summary>
    public static bool Supports(Emulator e) => EmuImport.FamilyOf(e) is "yuzu" or "rpcs3" or "citra" or "cemu" or "pcsx2" or "ppsspp" or "vita3k";

    /// <summary>3DS — Azahar / Lime3DS / Citra (settings.h et configure_enhancements.ui d'Azahar).</summary>
    public static List<Tweak> N3dsTweaks(PcProfile pc) => new()
    {
        new("Renderer", "graphics_api", "2", "Rendu Vulkan"),
        new("Renderer", "resolution_factor", pc.N3dsScale.ToString(), $"Résolution ×{pc.N3dsScale}"),
        new("Renderer", "use_disk_shader_cache", "true", "Cache des shaders sur le disque"),
        new("Renderer", "async_shader_compilation", "true", "Shaders compilés en arrière-plan"),
        new("Renderer", "async_presentation", "true", "Affichage asynchrone"),
    };

    /// <summary>Wii U — Cemu, profil de jeu (GameProfile.cpp). La définition se règle dans Cemu par les « graphic packs ».</summary>
    public static List<Tweak> WiiUTweaks(PcProfile pc)
    {
        var list = new List<Tweak> { new("Graphics", "graphics_api", "1", "Rendu Vulkan") };
        if (pc.Cores >= 4) list.Add(new("CPU", "cpuMode", "Multi-core recompiler", "Processeur multicœur recompilé"));
        return list;
    }

    /// <summary>PS2 — PCSX2 (Pcsx2Config.cpp et Config.h) ; réglages généraux, PCSX2 n'ayant de réglages par jeu qu'avec la somme de contrôle du jeu.</summary>
    public static List<Tweak> Ps2Tweaks(PcProfile pc)
    {
        var list = new List<Tweak>
        {
            new("EmuCore/GS", "Renderer", "14", "Rendu Vulkan"),
            new("EmuCore/GS", "upscale_multiplier", pc.Ps2Scale.ToString(), $"Résolution ×{pc.Ps2Scale}"),
            new("EmuCore/GS", "texture_preloading", "2", "Textures préchargées"),
            new("EmuCore", "SaveStateOnShutdown", "true", "Partie enregistrée en fermant la fenêtre, pour la reprendre"),
        };
        if (pc.Tier >= 2) list.Add(new("EmuCore/GS", "MaxAnisotropy", "16", "Filtrage anisotrope ×16"));
        if (pc.Cores >= 4) list.Add(new("EmuCore/Speedhacks", "vuThread", "true", "VU1 sur un cœur séparé (MTVU)"));
        return list;
    }

    /// <summary>PSP — PPSSPP (Config.cpp) ; réglages généraux de ppsspp.ini.</summary>
    public static List<Tweak> PspTweaks(PcProfile pc) => new()
    {
        new("Graphics", "InternalResolution", pc.PspScale.ToString(), $"Résolution ×{pc.PspScale}"),
        new("Graphics", "AnisotropyLevel", "4", "Filtrage anisotrope ×16"),
    };

    /// <summary>PS Vita — Vita3K (config.h) ; réglages généraux de config.yml.</summary>
    public static List<Tweak> VitaTweaks(PcProfile pc) => new()
    {
        new("", "backend-renderer", "Vulkan", "Rendu Vulkan"),
        new("", "resolution-multiplier", pc.VitaScale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), "Résolution " + ScaleLabel(pc.VitaScale)),
        new("", "shader-cache", "true", "Cache des shaders"),
        new("", "async-pipeline-compilation", "true", "Pipelines compilés en arrière-plan"),
    };

    public static string ScaleLabel(double s) => s switch { 1 => "×1 (d'origine)", 1.5 => "×1,5", _ => $"×{s:0}" };

    /// <summary>Réglages Eden / yuzu (noms et valeurs vérifiés dans le code source d'Eden, settings_enums.h).</summary>
    public static List<Tweak> SwitchTweaks(PcProfile pc)
    {
        int res = pc.SwitchScale switch { 1 => 3, 1.5 => 5, 2 => 6, 3 => 7, _ => 8 };   // Res1X, Res3_2X, Res2X, Res3X, Res4X
        var list = new List<Tweak>
        {
            new("Renderer", "backend", "1", "Rendu Vulkan"),
            new("Renderer", "resolution_setup", res.ToString(), "Résolution " + ScaleLabel(pc.SwitchScale)),
            new("Renderer", "use_asynchronous_shaders", "true", "Shaders compilés en arrière-plan (moins de saccades)"),
            new("Renderer", "use_disk_shader_cache", "true", "Cache des shaders sur le disque"),
            new("Renderer", "use_vulkan_driver_pipeline_cache", "true", "Cache des pipelines du pilote"),
            new("Renderer", "gpu_accuracy", "0", "Précision GPU rapide"),
            new("Renderer", "nvdec_emulation", "2", "Vidéos décodées par la carte graphique"),
            new("Renderer", "accelerate_astc", "1", "Textures ASTC décodées par la carte graphique"),
            new("Core", "use_multi_core", "true", "Processeur multicœur"),
            new("System", "use_docked_mode", "1", "Mode TV (définition la plus haute des jeux)"),
        };
        if (pc.Vram >= 8L << 30) list.Add(new("Renderer", "vram_usage_mode", "1", "Mémoire vidéo utilisée largement"));
        return list;
    }

    /// <summary>Réglages RPCS3 (noms des clés relevés dans le config.yml de RPCS3).</summary>
    public static List<Tweak> Ps3Tweaks(PcProfile pc)
    {
        var list = new List<Tweak>
        {
            new("Core", "PPU Decoder", "Recompiler (LLVM)", "Processeur PPU recompilé (LLVM)"),
            new("Core", "SPU Decoder", "Recompiler (LLVM)", "Processeur SPU recompilé (LLVM)"),
            new("Video", "Renderer", "Vulkan", "Rendu Vulkan"),
            new("Video", "Resolution Scale", pc.Ps3Scale.ToString(), $"Résolution {pc.Ps3Scale} %"),
            new("Video", "Shader Mode", "Async Recompiler (multi-threaded)", "Shaders compilés en arrière-plan"),
        };
        if (pc.Tier >= 2) list.Add(new("Video", "Anisotropic Filter Override", "16", "Filtrage anisotrope ×16"));
        if (pc.Cores >= 8) list.Add(new("Video", "Multithreaded RSX", "true", "Rendu RSX sur plusieurs cœurs"));
        return list;
    }

    public static List<Tweak> TweaksFor(Emulator e, PcProfile pc) => EmuImport.FamilyOf(e) switch
    {
        "yuzu" => SwitchTweaks(pc),
        "rpcs3" => Ps3Tweaks(pc),
        "citra" => N3dsTweaks(pc),
        "cemu" => WiiUTweaks(pc),
        "pcsx2" => Ps2Tweaks(pc),
        "ppsspp" => PspTweaks(pc),
        "vita3k" => VitaTweaks(pc),
        _ => new(),
    };

    /// <summary>
    /// Fichier à modifier : <b>Kind</b> qt (Eden, Azahar : clé\use_global), yaml (RPCS3 : sections), plain (Cemu, PCSX2,
    /// PPSSPP : « clé = valeur »), flat (Vita3K : « clé: valeur ») ; <b>Insert</b> faux : on ne remplace que des clés déjà
    /// écrites par l'émulateur (réglages généraux) ; <b>Seed</b> : fichier de départ (profil fourni avec Cemu).
    /// </summary>
    public record Target(string? File, string Kind, bool Insert, string? Seed, string Reason, bool Global);

    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    private static string? FirstWith(string file, params string[] dirs) => dirs.FirstOrDefault(d => File.Exists(Path.Combine(d, file)));

    public static Target TargetFor(Emulator e, RomEntry rom)
    {
        string exeDir = Path.GetDirectoryName(e.ExePath) ?? "";
        string family = EmuImport.FamilyOf(e);
        string Missing() => $"configuration de {e.Name} introuvable (lancez-le une fois)";
        switch (family)
        {
            case "yuzu":
            case "rpcs3":
            {
                var (file, reason) = GameConfigFile(e, rom);
                return new(file, family == "yuzu" ? "qt" : "yaml", true, null, reason, false);
            }
            case "citra":
            {
                string? id = DiscIds.N3dsTitleId(rom.Path);
                if (id == null) return new(null, "qt", true, null, "identifiant du jeu illisible (cartouche .3ds / .cci non chiffrée nécessaire)", false);
                string? dir = FirstWith("qt-config.ini", Path.Combine(exeDir, "user", "config"), Path.Combine(AppData, "Azahar", "config"),
                    Path.Combine(AppData, "Lime3DS", "config"), Path.Combine(AppData, "Citra", "config"));
                return dir == null ? new(null, "qt", true, null, Missing(), false) : new(Path.Combine(dir, "custom", id + ".ini"), "qt", true, null, "", false);
            }
            case "cemu":
            {
                if (DiscIds.WiiUMeta(rom.Path) is not { } meta) return new(null, "plain", true, null, "identifiant du jeu introuvable (jeu décompressé avec meta\\meta.xml nécessaire)", false);
                // CemuApp.cpp : dossier « portable » à côté de l'exécutable, ancien mode portable (settings.xml à côté), sinon %APPDATA%\Cemu.
                string? cfg = FirstWith("settings.xml", Path.Combine(exeDir, "portable"), exeDir, Path.Combine(AppData, "Cemu"));
                if (cfg == null) return new(null, "plain", true, null, Missing(), false);
                string seed = Path.Combine(exeDir, "gameProfiles", "default", meta.TitleId + ".ini");
                return new(Path.Combine(cfg, "gameProfiles", meta.TitleId + ".ini"), "plain", true, File.Exists(seed) ? seed : null, "", false);
            }
            case "pcsx2":
                return Pcsx2Ini(e) is { } pcsx2Ini ? new(pcsx2Ini, "plain", false, null, "", true) : new(null, "plain", false, null, Missing(), true);
            case "ppsspp":
            {
                // Windows/main.cpp : première ligne de installed.txt, sinon « memstick » à côté de l'exécutable, sinon Documents\PPSSPP.
                var roots = new List<string>();
                string installed = Path.Combine(exeDir, "installed.txt");
                if (File.Exists(installed) && File.ReadLines(installed).FirstOrDefault()?.Trim() is { Length: > 0 } first) roots.Add(first);
                roots.Add(Path.Combine(exeDir, "memstick"));
                roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PPSSPP"));
                string? ini = roots.Select(r => Path.Combine(r, "PSP", "SYSTEM", "ppsspp.ini")).FirstOrDefault(File.Exists);
                return ini != null ? new(ini, "plain", false, null, "", true) : new(null, "plain", false, null, Missing(), true);
            }
            case "vita3k":
            {
                string yml = Path.Combine(exeDir, "config.yml");
                return File.Exists(yml) ? new(yml, "flat", false, null, "", true) : new(null, "flat", false, null, Missing(), true);
            }
        }
        return new(null, "", false, null, $"réglages optimisés non disponibles pour {e.Name}", false);
    }

    // ───────────── Emplacements ─────────────
    /// <summary>
    /// PCSX2.ini (Pcsx2Config.cpp) : portable.ini / portable.txt → dossier de l'exécutable (+ contenu de portable.txt),
    /// sinon Documents\PCSX2. Null tant que PCSX2 n'a pas été lancé une fois.
    /// </summary>
    public static string? Pcsx2Ini(Emulator e)
    {
        string exeDir = Path.GetDirectoryName(e.ExePath) ?? "";
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2");
        if (File.Exists(Path.Combine(exeDir, "portable.ini")) || File.Exists(Path.Combine(exeDir, "portable.txt")))
        {
            string sub = File.Exists(Path.Combine(exeDir, "portable.txt")) ? File.ReadAllText(Path.Combine(exeDir, "portable.txt")).Trim() : "";
            root = sub.Length > 0 ? Path.Combine(exeDir, sub) : exeDir;
        }
        string ini = Path.Combine(root, "inis", "PCSX2.ini");
        return File.Exists(ini) ? ini : null;
    }

    /// <summary>Dossier de configuration d'un émulateur de la famille Eden / yuzu (mode portable, puis AppData).</summary>
    public static string? YuzuConfigDir(Emulator e)
    {
        string exeDir = Path.GetDirectoryName(e.ExePath) ?? "";
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var candidates = new[]
        {
            Path.Combine(exeDir, "user", "config"),
            Path.Combine(appData, Path.GetFileNameWithoutExtension(e.ExePath).ToLowerInvariant(), "config"),
            Path.Combine(appData, "eden", "config"),
            Path.Combine(appData, "citron", "config"),
            Path.Combine(appData, "sudachi", "config"),
            Path.Combine(appData, "suyu", "config"),
            Path.Combine(appData, "yuzu", "config"),
        };
        return candidates.FirstOrDefault(d => File.Exists(Path.Combine(d, "qt-config.ini")));
    }

    /// <summary>Fichier de réglages propres à ce jeu, ou la raison pour laquelle il n'y en a pas.</summary>
    public static (string? File, string Reason) GameConfigFile(Emulator e, RomEntry rom)
    {
        string name = Path.GetFileName(rom.Path.TrimEnd('\\'));
        if (e.Family == "yuzu")
        {
            string? id = DiscIds.SwitchTitleId(name);
            if (id == null) return (null, "identifiant du jeu absent du nom du fichier ([0100…])");
            string? dir = YuzuConfigDir(e);
            if (dir == null) return (null, $"configuration de {e.Name} introuvable (lancez-le une fois)");
            return (Path.Combine(dir, "custom", id + ".ini"), "");
        }
        if (e.Family == "rpcs3")
        {
            string? id = DiscIds.Ps3InText(rom.Detail + " " + rom.Path);
            if (id == null && rom.Path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) id = DiscIds.Ps3Iso(rom.Path)?.GetValueOrDefault("TITLE_ID");
            if (id == null) return (null, "identifiant du jeu PS3 introuvable");
            string config = Path.Combine(Path.GetDirectoryName(e.ExePath) ?? "", "config");
            if (!File.Exists(Path.Combine(config, "config.yml"))) return (null, $"configuration de {e.Name} introuvable (lancez-le une fois)");
            return (Path.Combine(config, "custom_configs", $"config_{id}.yml"), "");
        }
        return (null, $"réglages optimisés non disponibles pour {e.Name}");
    }

    // ───────────── Application ─────────────
    private static Dictionary<string, FileRecord> Load() => Store.Load<Dictionary<string, FileRecord>>(StateFile);

    public static int AppliedCount { get { lock (Gate) return Load().Count; } }

    /// <summary>Écrit les réglages optimisés de ce PC dans les réglages propres au jeu (avant son lancement).</summary>
    public static TuneResult Apply(Emulator e, RomEntry rom, string gameTitle, PcProfile? pc = null)
    {
        if (!Supports(e)) return new(false, $"Réglages optimisés non disponibles pour {e.Name}.");
        var target = TargetFor(e, rom);
        string? file = target.File;
        if (file == null) return new(false, "Réglages optimisés non appliqués : " + target.Reason + ".");
        var tweaks = TweaksFor(e, pc ?? PcProfile.Current);
        lock (Gate)
        {
            try
            {
                var state = Load();
                bool first = !state.TryGetValue(file, out var record);
                if (record == null)
                    record = new FileRecord { Existed = File.Exists(file), Seeded = !File.Exists(file) && target.Seed != null, SeedPath = File.Exists(file) ? null : target.Seed, Kind = target.Kind, Game = target.Global ? "réglages généraux de " + e.Name : gameTitle };
                var lines = File.Exists(file) ? File.ReadAllLines(file).ToList()
                    : target.Seed != null ? File.ReadAllLines(target.Seed).ToList()      // profil fourni avec Cemu : gardé comme base
                    : new List<string>();
                int applied = target.Kind switch
                {
                    "qt" or "yuzu" => IniApply(lines, tweaks, record),
                    "yaml" or "rpcs3" => YamlApply(lines, tweaks, record),
                    "plain" => PlainApply(lines, tweaks, record, target.Insert),
                    _ => FlatApply(lines, tweaks, record),
                };
                if (applied == 0) return new(false, $"Réglages optimisés non appliqués : clés introuvables dans la configuration de {e.Name}.");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                // Copie de sûreté du fichier tel que l'émulateur l'avait écrit : seulement la première fois, avant toute
                // modification (jamais d'un fichier qu'AstraHub a lui-même créé ou déjà modifié).
                if (first && record.Existed && File.Exists(file) && !File.Exists(file + ".astrahub-origine")) File.Copy(file, file + ".astrahub-origine");
                // Valeurs d'origine enregistrées AVANT d'écrire dans l'émulateur : une coupure ne les fait pas perdre.
                state[file] = record;
                if (!Store.Save(StateFile, state)) return new(false, "Réglages optimisés non appliqués : état d'origine impossible à enregistrer.");
                File.WriteAllLines(file, lines);
                return new(true, $"{applied} réglages optimisés appliqués ({e.Name}{(target.Global ? ", réglages généraux" : "")}).", file);
            }
            catch (Exception ex)
            {
                Log.Error("Réglages optimisés " + file, ex);
                return new(false, "Réglages optimisés non appliqués : " + ex.Message);
            }
        }
    }

    /// <summary>Remet toutes les clés écrites par AstraHub comme elles étaient. Retourne le nombre de fichiers traités.</summary>
    public static int RestoreAll()
    {
        lock (Gate)
        {
            var state = Load();
            int done = 0;
            foreach (var (file, record) in state.ToList())
            {
                try
                {
                    if (File.Exists(file))
                    {
                        var lines = File.ReadAllLines(file).ToList();
                        bool yaml = record.Kind is "yaml" or "rpcs3";
                        switch (record.Kind)
                        {
                            case "qt" or "yuzu": IniRestore(lines, record); break;
                            case "yaml" or "rpcs3": YamlRestore(lines, record); break;
                            case "plain": PlainRestore(lines, record); break;
                            default: FlatRestore(lines, record); break;
                        }
                        bool onlyHeaders = lines.All(l => l.Trim().Length == 0 || (yaml ? !l.StartsWith(' ') && l.TrimEnd().EndsWith(':') : l.TrimStart().StartsWith('[')));
                        // Profil Cemu créé à partir de son modèle : supprimé seulement s'il est redevenu identique au modèle
                        // (modifié depuis dans Cemu : vos changements sont gardés).
                        bool seedIntact = record.Seeded && (record.SeedPath == null || !File.Exists(record.SeedPath)
                            || Content(File.ReadAllLines(record.SeedPath)).SequenceEqual(Content(lines)));
                        if (!record.Existed && (onlyHeaders || seedIntact)) File.Delete(file);   // fichier créé par AstraHub : l'émulateur reprend ses propres réglages
                        else File.WriteAllLines(file, lines);
                    }
                    try { File.Delete(file + ".astrahub-origine"); } catch { }
                    state.Remove(file);
                    done++;
                }
                catch (Exception ex) { Log.Error("Restauration des réglages " + file, ex); }
            }
            Store.Save(StateFile, state);
            return done;
        }
    }

    // ── INI (Qt) : « clé\use_global=false », « clé\default=false », « clé=valeur » dans la section du réglage ──
    /// <summary>Contenu utile d'un INI : sans lignes vides ni sections restées vides.</summary>
    private static List<string> Content(IEnumerable<string> lines)
    {
        var list = lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return list.Where((l, i) => !l.StartsWith('[') || i + 1 < list.Count && !list[i + 1].StartsWith('[')).ToList();
    }

    private static (int Start, int End) Section(List<string> lines, string name, bool yaml)
    {
        int start = yaml ? lines.FindIndex(l => l.TrimEnd() == name + ":") : lines.FindIndex(l => l.Trim() == "[" + name + "]");
        if (start < 0) return (-1, -1);
        int end = start + 1;
        while (end < lines.Count && !(yaml ? lines[end].Length > 0 && !char.IsWhiteSpace(lines[end][0]) : lines[end].TrimStart().StartsWith('['))) end++;
        // Les lignes vides de fin de section restent après nos ajouts.
        while (end > start + 1 && lines[end - 1].Trim().Length == 0) end--;
        return (start, end);
    }

    private static int FindKey(List<string> lines, int start, int end, string prefix)
    {
        for (int i = start + 1; i < end; i++) if (lines[i].StartsWith(prefix, StringComparison.Ordinal)) return i;
        return -1;
    }

    private static void SetLine(List<string> lines, string section, bool yaml, string prefix, string? line)
    {
        var (start, end) = Section(lines, section, yaml);
        if (start < 0)
        {
            if (line == null) return;
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            lines.Add(yaml ? section + ":" : "[" + section + "]");
            (start, end) = (lines.Count - 1, lines.Count);
        }
        int i = FindKey(lines, start, end, prefix);
        if (line == null) { if (i >= 0) lines.RemoveAt(i); return; }
        if (i >= 0) lines[i] = line;
        else lines.Insert(end, line);
    }

    private static string? GetLine(List<string> lines, string section, bool yaml, string prefix)
    {
        var (start, end) = Section(lines, section, yaml);
        if (start < 0) return null;
        int i = FindKey(lines, start, end, prefix);
        return i >= 0 ? lines[i] : null;
    }

    private static int IniApply(List<string> lines, List<Tweak> tweaks, FileRecord record)
    {
        foreach (var t in tweaks)
        {
            string id = t.Section + "/" + t.Key;
            if (!record.Keys.ContainsKey(id))
                record.Keys[id] = new KeyRecord
                {
                    UseGlobal = GetLine(lines, t.Section, false, t.Key + "\\use_global="),
                    Default = GetLine(lines, t.Section, false, t.Key + "\\default="),
                    Value = GetLine(lines, t.Section, false, t.Key + "="),
                };
            record.Keys[id].Written = t.Value;
            SetLine(lines, t.Section, false, t.Key + "\\use_global=", t.Key + "\\use_global=false");
            SetLine(lines, t.Section, false, t.Key + "\\default=", t.Key + "\\default=false");
            SetLine(lines, t.Section, false, t.Key + "=", t.Key + "=" + t.Value);
        }
        return tweaks.Count;
    }

    private static void IniRestore(List<string> lines, FileRecord record)
    {
        foreach (var (id, k) in record.Keys)
        {
            string section = id[..id.IndexOf('/')], key = id[(id.IndexOf('/') + 1)..];
            // Valeur changée depuis dans l'émulateur : c'est votre choix, on n'y touche pas.
            if (GetLine(lines, section, false, key + "=") != key + "=" + k.Written) continue;
            SetLine(lines, section, false, key + "\\use_global=", k.UseGlobal);
            SetLine(lines, section, false, key + "\\default=", k.Default);
            SetLine(lines, section, false, key + "=", k.Value);
        }
    }

    // ── YAML (RPCS3) : « Section: » puis « ␣␣Clé: valeur » ──
    private static int YamlApply(List<string> lines, List<Tweak> tweaks, FileRecord record)
    {
        foreach (var t in tweaks)
        {
            string id = t.Section + "/" + t.Key, prefix = "  " + t.Key + ":";
            if (!record.Keys.ContainsKey(id)) record.Keys[id] = new KeyRecord { Value = GetLine(lines, t.Section, true, prefix) };
            record.Keys[id].Written = t.Value;
            SetLine(lines, t.Section, true, prefix, prefix + " " + t.Value);
        }
        return tweaks.Count;
    }

    private static void YamlRestore(List<string> lines, FileRecord record)
    {
        foreach (var (id, k) in record.Keys)
        {
            string section = id[..id.IndexOf('/')], prefix = "  " + id[(id.IndexOf('/') + 1)..] + ":";
            if (GetLine(lines, section, true, prefix) != prefix + " " + k.Written) continue;
            SetLine(lines, section, true, prefix, k.Value);
        }
    }

    // ── INI simple (Cemu, PCSX2, PPSSPP) : « [Section] » puis « Clé = valeur » ; identifiant interne « Section|Clé » ──
    private static int PlainIndex(List<string> lines, string section, string key)
    {
        var (start, end) = Section(lines, section, false);
        if (start < 0) return -1;
        var rx = new System.Text.RegularExpressions.Regex(@"^\s*" + System.Text.RegularExpressions.Regex.Escape(key) + @"\s*=");
        for (int i = start + 1; i < end; i++) if (rx.IsMatch(lines[i])) return i;
        return -1;
    }

    private static int PlainApply(List<string> lines, List<Tweak> tweaks, FileRecord record, bool insert)
    {
        int count = 0;
        foreach (var t in tweaks)
        {
            int i = PlainIndex(lines, t.Section, t.Key);
            if (i < 0 && !insert) continue;   // réglages généraux : seulement des clés que l'émulateur a lui-même écrites
            string id = t.Section + "|" + t.Key;
            if (!record.Keys.ContainsKey(id)) record.Keys[id] = new KeyRecord { Value = i >= 0 ? lines[i] : null };
            string line = t.Key + (i >= 0 && !lines[i].Contains(" = ") ? "=" : " = ") + t.Value;   // même présentation que le fichier
            if (i >= 0) lines[i] = line;
            else
            {
                var (start, end) = Section(lines, t.Section, false);
                if (start < 0)
                {
                    if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
                    lines.Add("[" + t.Section + "]");
                    end = lines.Count;
                }
                lines.Insert(end, line);
            }
            record.Keys[id].Written = line;
            count++;
        }
        return count;
    }

    private static void PlainRestore(List<string> lines, FileRecord record)
    {
        foreach (var (id, k) in record.Keys)
        {
            int bar = id.IndexOf('|');
            if (bar < 0) continue;
            int i = PlainIndex(lines, id[..bar], id[(bar + 1)..]);
            if (i < 0 || lines[i] != k.Written) continue;   // changé depuis par vous : gardé
            if (k.Value == null) lines.RemoveAt(i); else lines[i] = k.Value;
        }
    }

    // ── YAML à plat (Vita3K) : « clé: valeur » en début de ligne ; jamais d'ajout ──
    private static int FlatApply(List<string> lines, List<Tweak> tweaks, FileRecord record)
    {
        int count = 0;
        foreach (var t in tweaks)
        {
            int i = lines.FindIndex(l => l.StartsWith(t.Key + ":", StringComparison.Ordinal));
            if (i < 0) continue;
            string id = "|" + t.Key;
            if (!record.Keys.ContainsKey(id)) record.Keys[id] = new KeyRecord { Value = lines[i] };
            lines[i] = t.Key + ": " + t.Value;
            record.Keys[id].Written = lines[i];
            count++;
        }
        return count;
    }

    private static void FlatRestore(List<string> lines, FileRecord record)
    {
        foreach (var (id, k) in record.Keys)
        {
            string key = id.TrimStart('|');
            int i = lines.FindIndex(l => l.StartsWith(key + ":", StringComparison.Ordinal));
            if (i < 0 || lines[i] != k.Written || k.Value == null) continue;
            lines[i] = k.Value;
        }
    }
}
