using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Barre des tâches transparente, floue ou teintée (page Esthétique).
///
/// Windows 11 dessine le fond de sa barre à l'intérieur de l'Explorateur : AstraHub y charge un petit module maison
/// (tools/barre, Assets/barre/AstraBarre.dll) par l'interface de diagnostic XAML de Windows. Le module ne change que le
/// pinceau du fond ; il ne modifie ni fichier ni registre, et tout redevient normal au redémarrage de l'Explorateur.
/// Windows 10 dessine sa barre autrement : un appel de Windows suffit.
/// </summary>
public sealed class TaskbarLook : IDisposable
{
    public const string Normal = "normal", Clear = "transparent", Blur = "flou";

    private const string WindowClass = "AstraHub.Barre", ModuleVersion = "3", ModuleFile = "AstraBarre.dll";
    private const uint AskState = 0x8001, CopyData = 0x4A;
    private const nint Order = 0x41535431;
    private static readonly Guid ModuleId = new("6C0C9B1E-5B0B-4C57-9B7E-2D4A61F0A3C8");
    /// <summary>Première version de Windows 11 dont la barre est entièrement en XAML.</summary>
    private static readonly bool Modern = Environment.OSVersion.Version.Build >= 22000;

    private readonly object _gate = new();
    private Timer? _watch;
    private uint _shell;                 // Explorateur dans lequel le module a été chargé
    private DateTime _loadedAt;
    private int _crashes;
    private (string Look, uint Color)? _sent;

    private static TaskbarOptions Opt => App.Settings.Taskbar;

    /// <summary>Dernier résultat, montré dans la page.</summary>
    public string Status { get; private set; } = "";
    public bool Failed { get; private set; }
    public event Action? Changed;

    public static bool Supported => RuntimeInformation.OSArchitecture == Architecture.X64;
    /// <summary>TranslucentTB repeint la même barre : les deux ensemble se contredisent.</summary>
    public static bool RivalRunning
    {
        get
        {
            var found = Process.GetProcessesByName("TranslucentTB");
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }
    }

    /// <summary>Au démarrage d'AstraHub : reprend le réglage enregistré.</summary>
    public void Start() { if (Opt.Look != Normal) _ = ApplyAsync(); }

    public Task ApplyAsync() => Task.Run(() =>
    {
        lock (_gate)
        {
            try { Apply(); }
            catch (Exception ex) { Log.Error("Barre des tâches", ex); Say("La barre n'a pas pu être changée : " + ex.Message, true); }
        }
        Changed?.Invoke();
    });

    private void Apply()
    {
        _sent = null;
        if (Opt.Look == Normal)
        {
            _watch?.Dispose();
            _watch = null;
            Send(Normal, 0, load: false);
            Say("Barre de Windows d'origine.", false);
            return;
        }
        if (!Supported) { Say("La barre transparente demande un Windows 64 bits classique (x64).", true); return; }
        if (!Refresh()) return;
        _watch ??= new Timer(_ => Tick(), null, 500, 500);
    }

    /// <summary>
    /// Deux fois par seconde, seulement quand un effet est choisi : fenêtre agrandie ou non, et Explorateur relancé ou non.
    /// Rien n'est envoyé tant que rien ne change. En pause pendant une partie.
    /// </summary>
    private void Tick()
    {
        if (App.Quitting || !Monitor.TryEnter(_gate)) return;
        try
        {
            if (Opt.Look == Normal || _watch == null || App.Play.Current.Length > 0) return;
            string before = Status;
            Refresh();
            if (before != Status) Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("Barre des tâches", ex); }
        finally { Monitor.Exit(_gate); }
    }

    private bool Refresh()
    {
        IntPtr bar = FindWindowW("Shell_TrayWnd", null);
        if (bar == IntPtr.Zero) return true;    // Explorateur en cours de redémarrage : on repasse dans un instant
        GetWindowThreadProcessId(bar, out uint shell);
        if (shell != _shell)
        {
            // Explorateur tombé peu après le chargement du module, deux fois : le réglage est retiré, pas de boucle.
            if (_shell != 0 && DateTime.UtcNow - _loadedAt < TimeSpan.FromSeconds(30) && ++_crashes >= 2)
            {
                Opt.Look = Normal;
                App.SaveSettings();
                _watch?.Dispose();
                _watch = null;
                Say("L'Explorateur a redémarré deux fois juste après l'effet : AstraHub l'a désactivé.", true);
                Log.Info("Barre des tâches : effet désactivé, Explorateur instable.");
                return false;
            }
            _sent = null;
        }
        string look = Opt.OnlyOnDesktop && MaximizedWindow() ? Normal : Opt.Look;
        uint color = Color(Opt);
        // Windows 10 repeint sa barre de lui-même (menu Démarrer, bureau) : l'effet est redonné à chaque passage.
        if (_sent == (look, color) && (Modern || look == Normal)) return true;
        bool ok = Send(look, color, load: true);
        if (ok)
        {
            _sent = (look, color);
            if (shell != _shell) { _shell = shell; _loadedAt = DateTime.UtcNow; Log.Info($"Barre des tâches : effet « {Opt.Look} » appliqué."); }
            Say("Effet appliqué.", false);
        }
        else
        {
            _watch?.Dispose();
            _watch = null;
        }
        return ok;
    }

    /// <summary>Teinte et opacité réunies : AARRVVBB.</summary>
    internal static uint Color(TaskbarOptions o)
    {
        uint rgb = uint.TryParse(o.Color.TrimStart('#'), System.Globalization.NumberStyles.HexNumber, null, out uint v) ? v & 0xFFFFFF : 0;
        return (uint)Math.Round(Math.Clamp(o.Tint, 0, 100) * 2.55) << 24 | rgb;
    }

    private bool Send(string look, uint color, bool load) => Modern ? SendModern(look, color, load) : SendClassic(look, color);

    // ───────────── Windows 11 ─────────────
    private bool SendModern(string look, uint color, bool load)
    {
        GetWindowThreadProcessId(FindWindowW("Shell_TrayWnd", null), out uint shell);
        if (shell == 0) return !load;
        IntPtr window = Find(shell);
        if (window == IntPtr.Zero)
        {
            if (!load) return true;     // rien n'a été chargé : la barre est déjà celle de Windows
            string? dll = Install();
            if (dll == null) { Say("Le module de la barre n'a pas pu être préparé.", true); return false; }
            if (!Load(shell, dll))
            {
                Say("Windows a refusé l'effet. Un antivirus peut le bloquer.", true);
                return false;
            }
            for (int i = 0; i < 80 && (window = Find(shell)) == IntPtr.Zero; i++) Thread.Sleep(100);
            if (window == IntPtr.Zero)
            {
                Log.Info("Barre des tâches : module sans réponse dans l'Explorateur.");
                Say("L'effet n'a pas pu s'installer : bloqué par un antivirus, ou version de Windows pas encore prise en charge.", true);
                return false;
            }
        }
        uint kind = look switch { Clear => 1u, Blur => 2u, _ => 0u };
        if (Post(window, kind, color)) return true;
        Say("L'Explorateur n'a pas répondu.", true);
        return false;
    }

    /// <summary>
    /// Fenêtre d'ordres du module dans cet Explorateur. Un module d'une ancienne version, encore chargé après une mise à
    /// jour d'AstraHub, rend la main : il remet le fond d'origine.
    /// </summary>
    private static IntPtr Find(uint shell)
    {
        IntPtr h = IntPtr.Zero, mine = IntPtr.Zero;
        while ((h = FindWindowExW(new IntPtr(-3), h, WindowClass, null)) != IntPtr.Zero)
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (pid != shell) continue;
            var title = new char[16];
            int n = GetWindowTextW(h, title, title.Length);
            if (new string(title, 0, n) == ModuleVersion) mine = h; else Post(h, 0, 0);
        }
        return mine;
    }

    private static unsafe bool Post(IntPtr window, uint look, uint color)
    {
        uint* order = stackalloc uint[2] { look, color };
        var data = new CopyDataStruct { Kind = Order, Size = 8, Data = (IntPtr)order };
        return SendMessageTimeoutW(window, CopyData, IntPtr.Zero, ref data, 2, 2000, out IntPtr done) != IntPtr.Zero && done == 1;
    }

    /// <summary>Argument du petit AstraHub sans droits qui charge le module.</summary>
    public const string LoadArg = "--barre";

    /// <summary>
    /// L'Explorateur tourne sans droits administrateur : un AstraHub administrateur confie le chargement à un petit
    /// AstraHub qui a les mêmes droits que lui. Le résultat se voit à la fenêtre d'ordres du module.
    /// </summary>
    private static bool Load(uint shell, string dll)
    {
        if (Admin.IsElevated) return Admin.StartUnelevated(Environment.ProcessPath!, $"{LoadArg} {shell} \"{dll}\"", Path.GetDirectoryName(Environment.ProcessPath));
        return RunLoader([LoadArg, shell.ToString(), dll]) == 0;
    }

    public static int RunLoader(string[] args)
    {
        try
        {
            if (!uint.TryParse(args[1], out uint shell) || !File.Exists(args[2])) return 2;
            int code = Inject(shell, args[2]);
            if (code >= 0) return 0;
            Log.Info($"Barre des tâches : chargement refusé (0x{code:X8}).");
            return 1;
        }
        catch (Exception ex) { Log.Error("Barre des tâches", ex); return 3; }
    }

    private static int Inject(uint shell, string dll)
    {
        const int notFound = unchecked((int)0x80070490);    // ce nom de connexion n'est pas libre dans l'Explorateur
        int code = notFound;
        for (int i = 1; i < 60 && code == notFound; i++)
            code = InitializeXamlDiagnosticsEx("VisualDiagConnection" + i, shell, null, dll, ModuleId, null);
        return code;
    }

    /// <summary>
    /// Copie le module hors de l'exécutable. Le nom du dossier vient de son contenu : une mise à jour n'essaie jamais de
    /// remplacer le fichier que l'Explorateur tient ouvert. En administrateur, le dossier est protégé en écriture.
    /// </summary>
    private static string? Install()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AstraHub.barre." + ModuleFile);
        if (s == null) return null;
        using var m = new MemoryStream();
        s.CopyTo(m);
        byte[] want = m.ToArray(), hash = SHA256.HashData(want);
        string root = Shield.WorkDir("barre") ?? Path.Combine(AppPaths.Root, "barre");
        string dir = Path.Combine(root, Convert.ToHexString(hash)[..12]), path = Path.Combine(dir, ModuleFile);
        Directory.CreateDirectory(dir);
        if (File.Exists(path) && SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(hash)) return path;
        File.Delete(path);
        File.WriteAllBytes(path, want);
        return path;
    }

    // ───────────── Windows 10 ─────────────
    private static bool SendClassic(string look, uint color)
    {
        // Transparent = 2, acrylique = 4 ; la couleur attendue est AABBVVRR. Sans effet, Windows repeint sa barre à l'annonce du thème.
        int state = look switch { Clear => 2, Blur => 4, _ => 0 };
        uint swapped = color & 0xFF00FF00 | (color & 0xFF) << 16 | color >> 16 & 0xFF;
        if (state == 4 && swapped >> 24 == 0) swapped |= 0x01000000;    // opacité nulle : l'acrylique serait ignoré
        bool done = false;
        foreach (IntPtr bar in Bars())
        {
            if (state == 0) done |= SendNotifyMessageW(bar, 0x031E, new IntPtr(1), IntPtr.Zero);
            else done |= Accent(bar, state, swapped);
        }
        return done;
    }

    /// <summary>Barre principale, puis celles des autres écrans.</summary>
    private static List<IntPtr> Bars()
    {
        var bars = new List<IntPtr>();
        IntPtr h = FindWindowW("Shell_TrayWnd", null);
        if (h != IntPtr.Zero) bars.Add(h);
        for (h = IntPtr.Zero; (h = FindWindowExW(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;) bars.Add(h);
        return bars;
    }

    private static unsafe bool Accent(IntPtr window, int state, uint color)
    {
        int* policy = stackalloc int[4] { state, 2, unchecked((int)color), 0 };
        var data = new CompositionData { Attribute = 19, Data = (IntPtr)policy, Size = 16 };
        return SetWindowCompositionAttribute(window, ref data) != 0;
    }

    // ───────────── Fenêtre agrandie ─────────────
    /// <summary>Une fenêtre visible est agrandie sur l'écran principal.</summary>
    private static bool MaximizedWindow()
    {
        IntPtr screen = MonitorFromWindow(FindWindowW("Shell_TrayWnd", null), 2);
        bool found = false;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || !IsZoomed(h) || IsIconic(h) || MonitorFromWindow(h, 2) != screen) return true;
            // Applications du Store en veille et autres bureaux virtuels : visibles pour Windows, pas à l'écran.
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            found = true;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private void Say(string text, bool failed) { Status = text; Failed = failed; }

    /// <summary>Fermeture d'AstraHub : l'effet reste (le module vit dans l'Explorateur) ou s'en va, selon l'option.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _watch?.Dispose();
            _watch = null;
            if (Opt.Look != Normal && !Failed) Send(Opt.KeepAfterExit ? Opt.Look : Normal, Color(Opt), load: false);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct CopyDataStruct { public nint Kind; public int Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] private struct CompositionData { public int Attribute; public IntPtr Data; public int Size; }
    private delegate bool WindowCallback(IntPtr window, IntPtr data);

    [DllImport("Windows.UI.Xaml.dll", CharSet = CharSet.Unicode)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int InitializeXamlDiagnosticsEx(string endPoint, uint pid, string? diagnosticsDll, string moduleDll, Guid module, string? data);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowW(string? type, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? type, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr window, [Out] char[] text, int max);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32")] private static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr w, ref CopyDataStruct l, uint flags, uint wait, out IntPtr result);
    [DllImport("user32")] private static extern bool SendNotifyMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32")] private static extern int SetWindowCompositionAttribute(IntPtr window, ref CompositionData data);
    [DllImport("user32")] private static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("dwmapi")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
