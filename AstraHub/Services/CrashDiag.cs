using System.Collections.Concurrent;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Cause probable d'un jeu fermé brutalement, d'après les journaux de Windows.</summary>
public class CrashReport
{
    /// <summary>gpu (pilote graphique bloqué), driver, whea, memory, disk, cpu, overlay, game, hang.</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    /// <summary>Ce qui a été lu : « Journal Système : Display 4101 à 21:14:03 · … ».</summary>
    public string Evidence { get; set; } = "";
    public DateTime When { get; set; }
}

/// <summary>Événement des journaux de Windows (Application, Système).</summary>
public record SysEvent(string Log, string Provider, int Id, DateTime Time, string[] Props);

/// <summary>
/// Diagnostic des plantages : quand un jeu se ferme, lit les journaux Application et Système de Windows autour de ce
/// moment (rapport d'erreur du jeu, pilote graphique relancé, erreur matérielle WHEA, mémoire épuisée, disque), le code
/// de sortie du jeu et les rapports de plantage d'Unreal et d'Unity, puis donne la cause la plus probable. Lecture seule.
/// </summary>
public static class CrashDiag
{
    // ───────────── Codes de sortie ─────────────
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private sealed record Watched(IntPtr Handle, string Path, DateTime Since);
    private static readonly ConcurrentDictionary<int, Watched> _watched = new();

    /// <summary>
    /// Garde un accès en lecture au processus d'un jeu : son code de sortie reste lisible après sa fermeture
    /// (0xC0000005… : plantage). Ne permet rien d'autre que lire son état.
    /// </summary>
    public static void Watch(int pid)
    {
        if (pid <= 4 || _watched.ContainsKey(pid)) return;
        string path = ProcessUtil.GetPath(pid) ?? "";
        IntPtr h = OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/ | 0x100000 /*SYNCHRONIZE*/, false, pid);
        if (h == IntPtr.Zero) return;   // jeu protégé par un anti-triche : pas de code de sortie
        if (!_watched.TryAdd(pid, new Watched(h, path, DateTime.UtcNow))) CloseHandle(h);
        // Accès oubliés (jeu jamais diagnostiqué) : fermés au bout de 12 h.
        foreach (var kv in _watched.Where(kv => DateTime.UtcNow - kv.Value.Since > TimeSpan.FromHours(12) && WaitForSingleObject(kv.Value.Handle, 0) == 0).ToList())
            if (_watched.TryRemove(kv.Key, out var old)) CloseHandle(old.Handle);
    }

    /// <summary>Codes de sortie des processus du jeu déjà fermés (dossier ou exécutable du jeu) ; leurs accès sont rendus.</summary>
    public static List<(string Exe, uint Code)> TakeExitCodes(IReadOnlyList<string> dirs, IReadOnlyList<string> exes)
    {
        var codes = new List<(string, uint)>();
        foreach (var kv in _watched.ToList())
        {
            var w = kv.Value;
            if (!Matches(w.Path, Path.GetFileName(w.Path), dirs, exes)) continue;
            if (WaitForSingleObject(w.Handle, 0) != 0) continue;   // encore en cours
            if (GetExitCodeProcess(w.Handle, out uint code)) codes.Add((Path.GetFileName(w.Path), code));
            if (_watched.TryRemove(kv.Key, out var gone)) CloseHandle(gone.Handle);
        }
        return codes;
    }

    // ───────────── Journaux de Windows ─────────────
    /// <summary>Événements utiles au diagnostic entre deux instants (heure locale). Lecture seule.</summary>
    public static List<SysEvent> Read(DateTime from, DateTime to)
    {
        var list = new List<SysEvent>();
        string t0 = from.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), t1 = to.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        string time = $"TimeCreated[@SystemTime>='{t0}' and @SystemTime<='{t1}']";
        Query(list, "Application", $"*[System[Provider[@Name='Application Error' or @Name='Application Hang' or @Name='Windows Error Reporting'] "
            + $"and (EventID=1000 or EventID=1001 or EventID=1002) and {time}]]");
        Query(list, "System", $"*[System[Provider[@Name='Display' or @Name='nvlddmkm' or @Name='Microsoft-Windows-WHEA-Logger' or @Name='Microsoft-Windows-Resource-Exhaustion-Detector' "
            + $"or @Name='disk' or @Name='Ntfs' or @Name='stornvme' or @Name='storahci'] and {time}]]");
        return list.OrderBy(e => e.Time).ToList();
    }

    internal static void Query(List<SysEvent> list, string log, string xpath)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath));
            for (int n = 0; n < 500; n++)
            {
                using var r = reader.ReadEvent();
                if (r == null) break;
                string[] props;
                try { props = r.Properties.Select(p => p.Value?.ToString() ?? "").ToArray(); } catch { props = Array.Empty<string>(); }
                list.Add(new SysEvent(log, r.ProviderName ?? "", r.Id, r.TimeCreated ?? DateTime.MinValue, props));
            }
        }
        catch (Exception e) { Log.Error("Journal Windows " + log, e); }
    }

    // ───────────── Rapports de plantage des moteurs ─────────────
    /// <summary>
    /// Rapports écrits par le moteur du jeu pendant la partie : Unreal (« Saved\Crashes » : message d'erreur et type de
    /// plantage) et Unity (« Crashes\Crash_… » : début du journal d'erreur).
    /// </summary>
    public static List<(string Engine, string Message, DateTime When)> EngineReports(DateTime from, DateTime to, IReadOnlyList<string> dirs)
    {
        var found = new List<(string, string, DateTime)>();
        var roots = new List<string>();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        try { roots.AddRange(Directory.EnumerateDirectories(local).Select(d => Path.Combine(d, "Saved", "Crashes"))); } catch { }
        foreach (string dir in dirs)
            try { roots.AddRange(Directory.EnumerateDirectories(dir).Select(d => Path.Combine(d, "Saved", "Crashes"))); } catch { }
        foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
            foreach (string crash in SafeDirs(root).Where(d => InWindow(Stamp(d), from, to)))
            {
                string msg = "", type = "";
                try
                {
                    string? xml = Directory.EnumerateFiles(crash, "CrashContext.runtime-xml").FirstOrDefault();
                    if (xml != null)
                    {
                        string text = File.ReadAllText(xml);
                        string Tag(string t) => Regex.Match(text, $"<{t}>(.*?)</{t}>", RegexOptions.Singleline) is { Success: true } m ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : "";
                        type = Tag("CrashType");
                        msg = (type + " " + Tag("ErrorMessage")).Trim();
                    }
                }
                catch { }
                // « Ensure » et « Stall » : alertes internes envoyées pendant que le jeu continue, pas des plantages.
                if (type.Equals("Ensure", StringComparison.OrdinalIgnoreCase) || type.Equals("Stall", StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(("Unreal", msg, Stamp(crash)));
            }
        // Unity : %TEMP%\Éditeur\Jeu\Crashes\Crash_… (au plus 3000 dossiers examinés).
        int budget = 3000;
        foreach (string company in SafeDirs(Path.GetTempPath()))
            foreach (string product in SafeDirs(company))
            {
                if (--budget < 0) break;
                string crashes = Path.Combine(product, "Crashes");
                if (!Directory.Exists(crashes)) continue;
                foreach (string crash in SafeDirs(crashes).Where(d => Path.GetFileName(d).StartsWith("Crash_") && InWindow(Stamp(d), from, to)))
                {
                    string msg = "";
                    try
                    {
                        string log = Path.Combine(crash, "error.log");
                        if (File.Exists(log)) msg = string.Join(" ", File.ReadLines(log).Take(6)).Trim();
                    }
                    catch { }
                    found.Add(("Unity", msg, Stamp(crash)));
                }
            }
        return found;
    }

    /// <summary>Date d'un dossier de plantage : création ou dernier ajout de fichier.</summary>
    private static DateTime Stamp(string dir)
    {
        try { var c = Directory.GetCreationTime(dir); var w = Directory.GetLastWriteTime(dir); return c > w ? c : w; } catch { return DateTime.MinValue; }
    }

    private static IEnumerable<string> SafeDirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); } catch { return Array.Empty<string>(); }
    }

    private static bool InWindow(DateTime t, DateTime from, DateTime to) => t >= from && t <= to;

    // ───────────── Diagnostic ─────────────
    /// <summary>Délai avant la lecture des journaux : le rapport d'erreur de Windows arrive quelques secondes après la fermeture.</summary>
    public static TimeSpan Delay { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>Diagnostic complet d'une partie (début et fin en heure locale), ou null si rien n'indique un plantage.</summary>
    public static CrashReport? Diagnose(DateTime start, DateTime end, IReadOnlyList<string> dirs, IReadOnlyList<string> exes)
    {
        var exits = TakeExitCodes(dirs, exes);
        var events = Read(start.AddSeconds(-5), DateTime.Now.AddSeconds(5));
        var engines = EngineReports(start, DateTime.Now.AddSeconds(5), dirs);
        long? freeC = null;
        try { freeC = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").AvailableFreeSpace; } catch { }
        return Classify(events, start, end, dirs, exes, exits, engines, freeC);
    }

    public static bool Matches(string path, string name, IReadOnlyList<string> dirs, IReadOnlyList<string> exes) =>
        (path.Length > 0 && dirs.Any(d => d.Length > 0 && ProcessUtil.IsUnder(path, d)))
        || (name.Length > 0 && exes.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)));

    private static string P(SysEvent e, int i) => i < e.Props.Length ? e.Props[i].Trim() : "";

    /// <summary>Code d'exception écrit « 0xc0000005 » ou « c0000005 » → valeur.</summary>
    public static uint? Code(string s)
    {
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out uint v) ? v : null;
    }

    /// <summary>Signification d'un code de plantage, ou null si le code n'en est pas un (0, 1… : sortie normale ou fermeture forcée).</summary>
    public static string? CodeMeaning(uint code) => code switch
    {
        0xC0000005 => "accès mémoire invalide",
        0xC0000409 => "arrêt d'urgence du jeu (erreur interne détectée)",
        0xC000001D => "instruction refusée par le processeur",
        0xC00000FD => "débordement de pile",
        0xE06D7363 => "erreur interne du jeu non gérée",
        0xC0000374 => "mémoire du jeu corrompue",
        0x80000003 => "arrêt volontaire du jeu",
        0xC0000006 => "lecture impossible d'un fichier sur le disque",
        0xC0000017 or 0xC000012D => "mémoire insuffisante",
        0xE0434352 => "erreur .NET non gérée",
        0xC0000142 => "échec au démarrage (bibliothèque)",
        0xC0000135 => "fichier DLL manquant",
        0x887A0005 => "carte graphique retirée par le pilote (DEVICE_REMOVED)",
        0x887A0006 => "carte graphique bloquée (DEVICE_HUNG)",
        0x887A0007 => "carte graphique réinitialisée (DEVICE_RESET)",
        0x887A0020 => "erreur interne du pilote graphique",
        0xC000013A => null,   // fenêtre de console fermée : fermeture normale
        _ when (code & 0xF0000000) == 0xC0000000 => $"erreur système 0x{code:X8}",
        _ => null,
    };

    private static readonly Regex GpuModule = new(@"^(amdxx64|amdxc64|amdxn64|atidxx64|atiumd64|atiuxp64|amdvlk64|amd_ags_x64|nvwgf2umx|nvd3dumx|nvoglv64|nvcuda64|nvgpucomp64|nvlddmkm|igd10iumd64|igd12umd64|igdumdim64|igc64|igxelpicd64|igd9dxva64)\.dll$", RegexOptions.IgnoreCase);
    private static readonly Regex DirectXModule = new(@"^(d3d12|d3d12core|d3d11|dxgi|d3d9|vulkan-1|dxcore)\.dll$", RegexOptions.IgnoreCase);
    private static readonly (Regex Module, string Name)[] Overlays =
    {
        (new(@"^GameOverlayRenderer(64)?\.dll$", RegexOptions.IgnoreCase), "l'overlay de Steam"),
        (new(@"^DiscordHook(64)?\.dll$", RegexOptions.IgnoreCase), "l'overlay de Discord"),
        (new(@"^RTSSHooks(64)?\.dll$", RegexOptions.IgnoreCase), "RivaTuner Statistics Server (affichage de MSI Afterburner)"),
        (new(@"^ReShade(64)?\.dll$", RegexOptions.IgnoreCase), "ReShade"),
        (new(@"^EOSOVH-Win64-Shipping\.dll$", RegexOptions.IgnoreCase), "l'overlay d'Epic Games"),
        (new(@"^igo(64|32)\.dll$", RegexOptions.IgnoreCase), "l'overlay de l'EA app"),
        (new(@"^(nvspcap64|nvinject|nvcontainer)\.dll$", RegexOptions.IgnoreCase), "l'overlay de NVIDIA (GeForce Experience / NVIDIA App)"),
        (new(@"^(uplay_r1_loader64|upc_r2_loader64|overlay64)\.dll$", RegexOptions.IgnoreCase), "l'overlay d'Ubisoft Connect"),
        (new(@"^(OWClient|OverwolfHelper64|OWExplorer)\.dll$", RegexOptions.IgnoreCase), "Overwolf"),
        (new(@"^(MSIAfterburner|bdcamvk|obs-vulkan64|graphics-hook64)\.dll$", RegexOptions.IgnoreCase), "un logiciel de capture (OBS, Bandicam…)"),
    };

    /// <summary>Cause probable d'après les événements lus (testable sans les journaux réels).</summary>
    public static CrashReport? Classify(List<SysEvent> events, DateTime start, DateTime end, IReadOnlyList<string> dirs, IReadOnlyList<string> exes,
        List<(string Exe, uint Code)> exits, List<(string Engine, string Message, DateTime When)> engines, long? freeSystemBytes)
    {
        var evidence = new List<string>();
        string At(DateTime t) => t.ToString("HH:mm:ss");
        // Seuls comptent les événements de la partie, jusqu'à une minute après la fermeture (le rapport d'erreur arrive après).
        events = events.Where(e => e.Time >= start.AddSeconds(-5) && e.Time <= end.AddSeconds(60)).ToList();

        // Rapport d'erreur du jeu lui-même (Application Error 1000, ou WER 1001 APPCRASH / BEX sans 1000).
        var app = events.LastOrDefault(e => e.Provider == "Application Error" && e.Id == 1000 && e.Time >= start && Matches(P(e, 10), P(e, 0), dirs, exes));
        string module = "", modulePath = "";
        uint? code = null;
        if (app != null) { module = P(app, 3); modulePath = P(app, 11); code = Code(P(app, 6)); }
        else if (events.LastOrDefault(e => e.Provider == "Windows Error Reporting" && e.Id == 1001 && e.Time >= start && P(e, 2) is "APPCRASH" or "BEX64" or "BEX"
                     && Matches("", P(e, 5), dirs, exes)) is { } wer)
        {
            app = wer;
            module = P(wer, 8);
            code = Code(P(wer, P(wer, 2) == "APPCRASH" ? 11 : 12));
        }
        if (app != null) evidence.Add($"rapport d'erreur Windows à {At(app.Time)} : {(module.Length > 0 ? $"module {module}" : "module inconnu")}{(code is uint c0 ? $", code 0x{c0:X8}" : "")}");
        var hang = events.LastOrDefault(e => e.Provider == "Application Hang" && e.Id == 1002 && e.Time >= start && Matches(P(e, 5), P(e, 0), dirs, exes));
        if (hang != null) evidence.Add($"jeu signalé « ne répond plus » à {At(hang.Time)}");

        // Pilote graphique bloqué puis relancé (TDR), dans la minute qui précède la fin.
        bool NearEnd(SysEvent e, int before = 90) => e.Time >= end.AddSeconds(-before) && e.Time >= start;
        var tdr = events.LastOrDefault(e => NearEnd(e) && ((e.Provider == "Display" && e.Id == 4101) || (e.Provider == "nvlddmkm" && e.Id is 13 or 14 or 153)
            || (e.Provider == "Windows Error Reporting" && e.Id == 1001 && P(e, 2) == "LiveKernelEvent" && P(e, 5) is "141" or "117")));
        if (tdr != null) evidence.Add($"pilote graphique relancé par Windows à {At(tdr.Time)} ({(tdr.Provider == "Windows Error Reporting" ? "LiveKernelEvent " + P(tdr, 5) : tdr.Provider + " " + tdr.Id)})");

        var whea = events.Where(e => e.Provider == "Microsoft-Windows-WHEA-Logger" && e.Time >= start).ToList();
        if (whea.Count > 0) evidence.Add($"{whea.Count} erreur{(whea.Count > 1 ? "s" : "")} matérielle{(whea.Count > 1 ? "s" : "")} WHEA pendant la partie (dernière à {At(whea[^1].Time)}, n° {whea[^1].Id})");
        var oom = events.LastOrDefault(e => e.Provider == "Microsoft-Windows-Resource-Exhaustion-Detector" && e.Id == 2004 && e.Time >= end.AddMinutes(-5) && e.Time >= start);
        if (oom != null) evidence.Add($"Windows a signalé un manque de mémoire à {At(oom.Time)}");
        var disk = events.Where(e => e.Time >= start && ((e.Provider == "disk" && e.Id is 7 or 51 or 153) || (e.Provider == "Ntfs" && e.Id == 55) || (e.Provider is "stornvme" or "storahci" && e.Id is 11 or 129))).ToList();
        if (disk.Count > 0) evidence.Add($"{disk.Count} erreur{(disk.Count > 1 ? "s" : "")} de disque pendant la partie ({disk[^1].Provider} {disk[^1].Id})");

        var crashExit = exits.FirstOrDefault(x => CodeMeaning(x.Code) != null);
        if (crashExit.Exe != null) { code ??= crashExit.Code; evidence.Add($"{crashExit.Exe} fermé avec le code 0x{crashExit.Code:X8}"); }
        var engine = engines.LastOrDefault();
        if (engine.Engine != null) evidence.Add($"rapport de plantage {engine.Engine} à {At(engine.When)}{(engine.Message.Length > 0 ? " : " + Short(engine.Message, 160) : "")}");

        // Plantage établi : un signal propre au jeu, ou le pilote graphique / la mémoire qui lâchent juste avant la fin.
        bool crashed = app != null || hang != null || crashExit.Exe != null || engine.Engine != null || tdr != null || (oom != null && oom.Time >= end.AddSeconds(-90));
        if (!crashed) return null;

        var r = new CrashReport { When = end, Evidence = string.Join(" · ", evidence) };
        string engineMsg = engine.Message ?? "";
        bool gpuModule = module.Length > 0 && (GpuModule.IsMatch(module) || DirectXModule.IsMatch(module));
        bool gpuEngine = Regex.IsMatch(engineMsg, @"GPUCrash|GPU crash|DEVICE_REMOVED|DEVICE_HUNG|Device Removed|D3D Device Lost|VK_ERROR_DEVICE_LOST", RegexOptions.IgnoreCase);
        bool memEngine = Regex.IsMatch(engineMsg, @"OutOfMemory|Out of memory|Ran out of", RegexOptions.IgnoreCase);
        bool vramEngine = Regex.IsMatch(engineMsg, @"video memory|VRAM", RegexOptions.IgnoreCase);
        bool lowDisk = freeSystemBytes is long f && f < 6L << 30;
        string wheaNote = whea.Count > 0 ? " Des erreurs matérielles WHEA ont aussi été relevées pendant la partie : un réglage instable (EXPO / XMP, overclocking, undervolting) est probable." : "";
        var overlay = module.Length > 0 ? Overlays.FirstOrDefault(o => o.Module.IsMatch(module)) : default;

        if (tdr != null || (code is uint g && g >> 16 == 0x887A) || gpuEngine && !vramEngine)
        {
            r.Kind = "gpu";
            r.Title = "Le pilote graphique a lâché";
            r.Detail = "La carte graphique a cessé de répondre : Windows a relancé son pilote et le jeu s'est fermé. Causes les plus fréquentes : overclocking ou undervolting de la carte "
                + "(Adrenalin, MSI Afterburner : revenez aux réglages d'usine pour tester), pilote à réinstaller proprement, alimentation ou câbles PCIe mal branchés, température trop haute." + wheaNote;
        }
        else if (oom != null || memEngine || code is 0xC0000017 or 0xC000012D)
        {
            r.Kind = "memory";
            r.Title = "Mémoire épuisée";
            r.Detail = "Le jeu a manqué de mémoire. Fermez les programmes lourds pendant la partie (navigateur aux nombreux onglets…) et laissez Windows gérer la taille du fichier d'échange."
                + (lowDisk ? $" Le disque système n'a plus que {freeSystemBytes!.Value / (double)(1L << 30):0.#} Go libres : Windows ne peut plus agrandir le fichier d'échange, libérez de la place." : "");
        }
        else if (vramEngine)
        {
            r.Kind = "memory";
            r.Title = "Mémoire vidéo épuisée";
            r.Detail = "La mémoire de la carte graphique était pleine. Baissez la qualité des textures ou la définition dans le jeu.";
        }
        else if (code == 0xC0000006 || disk.Count > 0)
        {
            r.Kind = "disk";
            r.Title = "Lecture du disque impossible";
            r.Detail = "Le jeu n'a pas pu lire ses fichiers sur le disque. Vérifiez l'intégrité des fichiers du jeu depuis son lanceur, puis l'état du disque (Entretien > Contrôle). "
                + "Si le jeu est sur un disque externe ou un câble SATA ancien, essayez un autre port ou un autre câble.";
        }
        else if (gpuModule)
        {
            r.Kind = "driver";
            r.Title = "Plantage dans le pilote graphique";
            r.Detail = $"Le jeu s'est arrêté dans {module}, un fichier du pilote graphique ou de DirectX. Mettez à jour le pilote (ou revenez à la version précédente si le problème est récent) "
                + "et désactivez tout overclocking de la carte pour tester." + wheaNote;
        }
        else if (whea.Count > 0)
        {
            r.Kind = "whea";
            r.Title = "Erreur matérielle juste avant le plantage";
            r.Detail = "Windows a relevé des erreurs matérielles (WHEA) pendant la partie. C'est le signe classique d'un réglage instable : profil EXPO / XMP de la mémoire, overclocking ou "
                + "undervolting du processeur (PBO, Curve Optimizer) ou de la carte graphique. Testez avec les réglages d'usine : si les plantages cessent, le réglage était en cause.";
        }
        else if (overlay.Name != null)
        {
            r.Kind = "overlay";
            r.Title = "Un logiciel incrusté dans le jeu a planté";
            r.Detail = $"Le plantage vient de {overlay.Name} ({module}), qui s'affiche par-dessus le jeu. Désactivez-le pour ce jeu et relancez : si les plantages cessent, c'était lui.";
        }
        else if (code == 0xC000001D)
        {
            r.Kind = "cpu";
            r.Title = "Instruction refusée par le processeur";
            r.Detail = "Le processeur a refusé une instruction du jeu : processeur instable (overclocking, undervolting, Curve Optimizer) ou trop ancien pour ce jeu (instructions AVX manquantes).";
        }
        else if (app != null || crashExit.Exe != null || engine.Engine != null)
        {
            r.Kind = "game";
            string what = code is uint c && CodeMeaning(c) is string m ? m : "";
            bool own = modulePath.Length > 0 ? dirs.Any(d => ProcessUtil.IsUnder(modulePath, d)) : module.Length > 0 && exes.Any(x => x.Equals(module, StringComparison.OrdinalIgnoreCase));
            r.Title = "Le jeu a planté";
            r.Detail = (what.Length > 0 ? $"Cause technique : {what}" + (module.Length > 0 ? $", dans {module}" + (own ? " (fichier du jeu)" : "") : "") + ". " : "")
                + "Vérifiez l'intégrité des fichiers depuis le lanceur du jeu et installez ses mises à jour ; désactivez les mods s'il en a. "
                + "Si le plantage revient toujours au même moment, c'est probablement un bogue du jeu à signaler à ses développeurs.";
        }
        else
        {
            r.Kind = "hang";
            r.Title = "Le jeu ne répondait plus";
            r.Detail = "Le jeu était figé et a été fermé. Au premier lancement ou après une mise à jour du pilote, la compilation des shaders peut figer l'image un long moment : laissez-lui le temps. "
                + "Si cela se répète en pleine partie, mettez à jour le pilote graphique et vérifiez la place libre sur le disque.";
        }
        return r;
    }

    private static string Short(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd() + "…";
}
