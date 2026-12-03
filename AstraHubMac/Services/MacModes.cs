using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AstraHubMac.Services;

/// <summary>État d'origine gardé avant chaque changement (rétabli à la désactivation).</summary>
public class ModeState
{
    public bool BoostOn { get; set; }
    public DateTime BoostSince { get; set; }
    public int? LowPower { get; set; }
    public int? PowerMode { get; set; }
    public bool SpotlightPaused { get; set; }
    public List<string> ClosedApps { get; set; } = new();

    public bool LatencyOn { get; set; }
    public DateTime LatencySince { get; set; }
    public string? DelayedAck { get; set; }
    public string? MouseScaling { get; set; }
    public bool MouseScalingWasSet { get; set; }
    public bool AwdlDown { get; set; }

    public string Picture { get; set; } = "defaut";
}

/// <summary>
/// Super Boost et Latency pour macOS. Tout passe par les réglages officiels du système (pmset, mdutil, sysctl, defaults) ;
/// l'état d'origine est gardé et remis à la désactivation. Les jeux en plein écran ont déjà la priorité du Mode Jeu de macOS
/// (processeur et carte graphique) : AstraHub retire ce qui le freine autour.
/// </summary>
public static class MacModes
{
    public static ModeState State { get; private set; } = new();
    private static string File => Path.Combine(AppPaths.Root, "modes.json");
    public static void Load() => State = Store.Load<ModeState>(File);
    private static void Save() => Store.Save(File, State);
    public static event Action? Changed;

    /// <summary>Applications de fond fermées pendant le boost (rouvertes ensuite), si elles tournent.</summary>
    public static readonly string[] BackgroundApps = { "OneDrive", "Dropbox", "Google Drive", "Creative Cloud", "Microsoft Teams", "Microsoft Outlook", "Adobe Creative Cloud" };

    private static int? PmsetValue(string output, string key)
    {
        var m = Regex.Match(output, @"^\s*" + key + @"\s+(\d+)", RegexOptions.Multiline);
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    // ───────────── Super Boost ─────────────
    public static List<string> BoostSteps()
    {
        var pm = Shell.Exec("/usr/bin/pmset", "-g").Output;
        var steps = new List<string> { "Mode Économie d'énergie coupé (le processeur n'est plus bridé)" };
        if (PmsetValue(pm, "powermode") != null) steps.Add("Mode Haute puissance (Mac qui le proposent)");
        steps.Add("Spotlight mis en pause (plus d'indexation pendant les parties)");
        steps.Add("Mémoire inactive libérée");
        steps.Add("Applications de synchronisation fermées puis rouvertes : " + string.Join(", ", BackgroundApps.Take(3)) + "…");
        return steps;
    }

    public static string EnableBoost()
    {
        if (State.BoostOn) return "• Déjà actif.";
        var pm = Shell.Exec("/usr/bin/pmset", "-g").Output;
        int? low = PmsetValue(pm, "lowpowermode"), mode = PmsetValue(pm, "powermode");
        var script = new List<string> { "/usr/bin/pmset -a lowpowermode 0" };
        if (mode != null) script.Add("/usr/bin/pmset -a powermode 2");
        script.Add("/usr/bin/mdutil -a -i off >/dev/null 2>&1");
        script.Add("/usr/sbin/purge");
        var r = Shell.Admin(string.Join("; ", script), "activer le Super Boost");
        if (!r.Ok) return "✗ " + (r.Error.Contains("-128") ? "Annulé." : "macOS a refusé : " + r.Error.Trim());
        State.LowPower = low;
        State.PowerMode = mode;
        State.SpotlightPaused = true;
        State.ClosedApps = BackgroundApps.Where(Running).ToList();
        foreach (string app in State.ClosedApps) Shell.Exec("/usr/bin/osascript", "-e", $"tell application \"{app}\" to quit");
        State.BoostOn = true;
        State.BoostSince = DateTime.Now;
        Save();
        Changed?.Invoke();
        Log.Info("Super Boost activé.");
        return "✓ Super Boost activé.";
    }

    public static string DisableBoost()
    {
        if (!State.BoostOn) return "• Déjà inactif.";
        var script = new List<string> { $"/usr/bin/pmset -a lowpowermode {State.LowPower ?? 0}" };
        if (State.PowerMode is int mode) script.Add($"/usr/bin/pmset -a powermode {mode}");
        if (State.SpotlightPaused) script.Add("/usr/bin/mdutil -a -i on >/dev/null 2>&1");
        var r = Shell.Admin(string.Join("; ", script), "rétablir les réglages d'origine");
        if (!r.Ok) return "✗ " + (r.Error.Contains("-128") ? "Annulé : le Super Boost reste actif." : "macOS a refusé : " + r.Error.Trim());
        foreach (string app in State.ClosedApps) Shell.Exec("/usr/bin/open", "-g", "-a", app);
        State.BoostOn = false;
        State.ClosedApps.Clear();
        State.SpotlightPaused = false;
        Save();
        Changed?.Invoke();
        Log.Info("Super Boost désactivé.");
        return "✓ Réglages d'origine rétablis.";
    }

    private static bool Running(string app) => Shell.Exec("/usr/bin/pgrep", "-x", app).Ok;

    // ───────────── Latency ─────────────
    public static string EnableLatency(bool awdl)
    {
        if (State.LatencyOn) return "• Déjà actif.";
        string ack = Shell.Exec("/usr/sbin/sysctl", "-n", "net.inet.tcp.delayed_ack").Output.Trim();
        var script = new List<string> { "/usr/sbin/sysctl -w net.inet.tcp.delayed_ack=0" };
        if (awdl) script.Add("/sbin/ifconfig awdl0 down");
        var r = Shell.Admin(string.Join("; ", script), "activer le mode Latency");
        if (!r.Ok) return "✗ " + (r.Error.Contains("-128") ? "Annulé." : "macOS a refusé : " + r.Error.Trim());
        var mouse = Shell.Exec("/usr/bin/defaults", "read", "-g", "com.apple.mouse.scaling");
        State.MouseScalingWasSet = mouse.Ok;
        State.MouseScaling = mouse.Ok ? mouse.Output.Trim() : null;
        Shell.Exec("/usr/bin/defaults", "write", "-g", "com.apple.mouse.scaling", "-float", "-1");
        State.DelayedAck = ack.Length > 0 ? ack : "3";
        State.AwdlDown = awdl;
        State.LatencyOn = true;
        State.LatencySince = DateTime.Now;
        Save();
        Changed?.Invoke();
        return "✓ Mode Latency activé. L'accélération de la souris s'arrête à la prochaine ouverture de session.";
    }

    public static string DisableLatency()
    {
        if (!State.LatencyOn) return "• Déjà inactif.";
        var script = new List<string> { $"/usr/sbin/sysctl -w net.inet.tcp.delayed_ack={State.DelayedAck ?? "3"}" };
        if (State.AwdlDown) script.Add("/sbin/ifconfig awdl0 up");
        var r = Shell.Admin(string.Join("; ", script), "rétablir les réglages réseau d'origine");
        if (!r.Ok) return "✗ " + (r.Error.Contains("-128") ? "Annulé : le mode Latency reste actif." : "macOS a refusé : " + r.Error.Trim());
        if (State.MouseScalingWasSet && State.MouseScaling != null) Shell.Exec("/usr/bin/defaults", "write", "-g", "com.apple.mouse.scaling", "-float", State.MouseScaling);
        else Shell.Exec("/usr/bin/defaults", "delete", "-g", "com.apple.mouse.scaling");
        State.LatencyOn = false;
        State.AwdlDown = false;
        Save();
        Changed?.Invoke();
        return "✓ Réglages d'origine rétablis.";
    }

    /// <summary>Au démarrage : sysctl et awdl0 sont remis par macOS à chaque redémarrage ; le mode Latency les réapplique.</summary>
    public static void Resume()
    {
        if (!State.LatencyOn || !Platform.Mac) return;
        string ack = Shell.Exec("/usr/sbin/sysctl", "-n", "net.inet.tcp.delayed_ack").Output.Trim();
        if (ack != "0") Log.Info("Latency : réglages réseau remis par macOS au redémarrage ; à réactiver depuis la page Latency.");
    }

    // ───────────── Image (courbes de l'écran, CoreGraphics) ─────────────
    private const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(CG)] private static extern int CGGetActiveDisplayList(uint max, uint[] displays, out uint count);
    [DllImport(CG)] private static extern int CGSetDisplayTransferByFormula(uint display, float redMin, float redMax, float redGamma, float greenMin, float greenMax, float greenGamma, float blueMin, float blueMax, float blueGamma);
    [DllImport(CG)] private static extern void CGDisplayRestoreColorSyncSettings();

    public record PictureProfile(string Id, string Name, string Description, float R, float G, float B, float Gamma, float Black);

    public static readonly PictureProfile[] Profiles =
    {
        new("defaut", "Défaut", "L'image d'origine de l'écran.", 1, 1, 1, 1, 0),
        new("fps", "FPS", "Ombres éclaircies pour repérer les adversaires, blanc neutre.", 1, 1, 1, 0.78f, 0.015f),
        new("film", "Film", "Tons chauds et noirs profonds.", 1, 0.95f, 0.86f, 1.08f, 0),
        new("lecture", "Lecture", "Moins de lumière bleue, plus doux pour les yeux.", 1, 0.9f, 0.74f, 1, 0),
        new("nuit", "Nuit", "Très peu de bleu, pour jouer tard.", 1, 0.78f, 0.52f, 1.05f, 0),
    };

    /// <summary>Applique un profil à tous les écrans. macOS le retire quand AstraHub se ferme : il reste actif tant qu'AstraHub est ouvert (barre des menus).</summary>
    public static bool ApplyPicture(string id)
    {
        if (!Platform.Mac) return false;
        var p = Profiles.FirstOrDefault(x => x.Id == id) ?? Profiles[0];
        State.Picture = p.Id;
        Save();
        if (p.Id == "defaut") { CGDisplayRestoreColorSyncSettings(); return true; }
        var displays = new uint[16];
        if (CGGetActiveDisplayList(16, displays, out uint count) != 0) return false;
        bool ok = true;
        for (int i = 0; i < count; i++)
            ok &= CGSetDisplayTransferByFormula(displays[i], p.Black, p.R, p.Gamma, p.Black, p.G, p.Gamma, p.Black, p.B, p.Gamma) == 0;
        return ok;
    }

    /// <summary>macOS peut remettre la courbe d'origine (veille, écran rebranché) : réappliquée régulièrement.</summary>
    public static void KeepPicture() { if (State.Picture != "defaut") ApplyPicture(State.Picture); }
}
