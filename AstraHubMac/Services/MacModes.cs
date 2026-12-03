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
    public PictureValues Custom { get; set; } = new();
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
        bool mouseNow = MouseAccelerationNow(-1);
        State.DelayedAck = ack.Length > 0 ? ack : "3";
        State.AwdlDown = awdl;
        State.LatencyOn = true;
        State.LatencySince = DateTime.Now;
        Save();
        Changed?.Invoke();
        return "✓ Mode Latency activé." + (mouseNow ? " Souris sans accélération dès maintenant." : " L'accélération de la souris s'arrête à la prochaine ouverture de session (macOS n'a pas accepté le changement immédiat).");
    }

    public static string DisableLatency()
    {
        if (!State.LatencyOn) return "• Déjà inactif.";
        var script = new List<string> { $"/usr/sbin/sysctl -w net.inet.tcp.delayed_ack={State.DelayedAck ?? "3"}" };
        if (State.AwdlDown) script.Add("/sbin/ifconfig awdl0 up");
        var r = Shell.Admin(string.Join("; ", script), "rétablir les réglages réseau d'origine");
        if (!r.Ok) return "✗ " + (r.Error.Contains("-128") ? "Annulé : le mode Latency reste actif." : "macOS a refusé : " + r.Error.Trim());
        RestoreMouse();
        State.LatencyOn = false;
        State.AwdlDown = false;
        Save();
        Changed?.Invoke();
        return "✓ Réglages d'origine rétablis.";
    }

    private static void RestoreMouse()
    {
        if (State.MouseScalingWasSet && State.MouseScaling != null)
        {
            Shell.Exec("/usr/bin/defaults", "write", "-g", "com.apple.mouse.scaling", "-float", State.MouseScaling);
            if (double.TryParse(State.MouseScaling, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) MouseAccelerationNow(v);
        }
        else Shell.Exec("/usr/bin/defaults", "delete", "-g", "com.apple.mouse.scaling");   // réglage par défaut à la prochaine session
    }

    /// <summary>
    /// Au démarrage : macOS remet les réglages réseau (sysctl, AWDL) à chaque redémarrage. Plutôt que d'afficher un mode
    /// Latency actif qui ne l'est plus, AstraHub le coupe proprement (souris remise) et prévient : à réactiver d'un clic.
    /// </summary>
    public static string? Resume()
    {
        if (!State.LatencyOn || !Platform.Mac) return null;
        string ack = Shell.Exec("/usr/sbin/sysctl", "-n", "net.inet.tcp.delayed_ack").Output.Trim();
        if (ack == "0") return null;
        RestoreMouse();
        State.LatencyOn = false;
        State.AwdlDown = false;
        Save();
        Log.Info("Latency : réglages réseau remis par macOS au redémarrage ; mode coupé, à réactiver.");
        return "Le redémarrage du Mac a remis les réglages réseau : mode Latency coupé, réactivez-le depuis Performances.";
    }

    // ───────────── Souris : changement immédiat (IOKit) ─────────────
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(IOKit)] private static extern IntPtr IOHIDEventSystemClientCreateSimpleClient(IntPtr allocator);
    [DllImport(IOKit)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool IOHIDEventSystemClientSetProperty(IntPtr client, IntPtr key, IntPtr value);
    [DllImport(IOKit)] private static extern IntPtr IOHIDEventSystemClientCopyProperty(IntPtr client, IntPtr key);
    [DllImport(CF)] private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string text, uint encoding);
    [DllImport(CF)] private static extern IntPtr CFNumberCreate(IntPtr allocator, int type, ref int value);
    [DllImport(CF)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CFNumberGetValue(IntPtr number, int type, out int value);
    [DllImport(CF)] private static extern void CFRelease(IntPtr p);

    /// <summary>
    /// Change l'accélération de la souris tout de suite, comme le font les utilitaires de souris pour Mac (service HID de
    /// macOS ; -1 = coupée). Vrai seulement si macOS relit bien la nouvelle valeur ; sinon elle s'applique à la prochaine session.
    /// </summary>
    public static bool MouseAccelerationNow(double scale)
    {
        if (!Platform.Mac) return false;
        try
        {
            IntPtr client = IOHIDEventSystemClientCreateSimpleClient(IntPtr.Zero);
            if (client == IntPtr.Zero) return false;
            IntPtr key = CFStringCreateWithCString(IntPtr.Zero, "HIDMouseAcceleration", 0x08000100);
            int value = (int)Math.Round(scale * 65536);
            IntPtr number = CFNumberCreate(IntPtr.Zero, 3, ref value);
            bool ok = IOHIDEventSystemClientSetProperty(client, key, number);
            IntPtr back = IOHIDEventSystemClientCopyProperty(client, key);
            if (back == IntPtr.Zero) ok = false;
            else { ok &= CFNumberGetValue(back, 3, out int read) && read == value; CFRelease(back); }
            CFRelease(number); CFRelease(key); CFRelease(client);
            return ok;
        }
        catch (Exception e) { Log.Error("Souris", e); return false; }
    }

    // ───────────── Image : profils Dolby Vision (MacPicture) ─────────────
    public static PictureValues Values(string id) => id == "perso" ? State.Custom : (MacPicture.Profiles.FirstOrDefault(x => x.Id == id) ?? MacPicture.Profiles[0]).Values;

    /// <summary>Applique un profil à tous les écrans. macOS le retire quand AstraHub se ferme : il reste actif tant qu'AstraHub est ouvert (barre des menus).</summary>
    public static bool ApplyPicture(string id)
    {
        if (!Platform.Mac) return false;
        State.Picture = MacPicture.Profiles.Any(x => x.Id == id) ? id : "defaut";
        Save();
        if (State.Picture == "defaut") { MacPicture.Restore(); return true; }
        return MacPicture.Apply(Values(State.Picture));
    }

    public static void SaveCustom(PictureValues v) { State.Custom = v.Clone(); Save(); }

    /// <summary>macOS peut remettre la courbe d'origine (veille, écran rebranché) : réappliquée régulièrement.</summary>
    public static void KeepPicture() { if (State.Picture != "defaut") ApplyPicture(State.Picture); }
}
