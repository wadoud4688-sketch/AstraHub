using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AstraHub.Core;

/// <summary>
/// Température du processeur. Windows ne la donne pas aux applications : on passe par le module de mesure officiel d'AMD
/// (Ryzen Master Monitoring SDK, lecture seule), qui s'appuie sur le pilote que AMD Software installe déjà.
///
/// - Processeurs AMD Ryzen seulement (Intel ne fournit pas d'équivalent sans pilote tiers : la valeur reste « indisponible »).
/// - Le module est sous licence AMD : il n'est utilisé qu'après acceptation de cette licence dans AstraHub.
/// - Il tourne dans un petit processus à part (AstraHub.exe --capteur-cpu) : une erreur dans le module ne peut pas
///   fermer AstraHub. Il ne lit qu'une fois par seconde et ne change aucun réglage du processeur.
/// - Les deux bibliothèques sont copiées depuis AstraHub dans un dossier que seuls les administrateurs peuvent modifier,
///   et leur empreinte est vérifiée avant chaque chargement.
/// </summary>
public static class CpuTemp
{
    public const string HelperArg = "--capteur-cpu";
    private static readonly string[] Files = { "Platform.dll", "Device.dll" };
    private static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AstraHub", "amd");

    /// <summary>Dernière température lue (°C), null si indisponible.</summary>
    public static double? Value { get; private set; }
    /// <summary>État lisible : « », « Processeur Intel : … », « Pilote AMD absent », …</summary>
    public static string Status { get; private set; } = "";

    private static Process? _helper;

    /// <summary>Le module de mesure tourne (lancé par les mesures en jeu, l'incrustation ou le contrôle technique).</summary>
    public static bool Running { get { lock (Gate) return _helper is { HasExited: false }; } }
    private static int _restarts;
    private static long _lastLine;
    private static readonly object Gate = new();

    public static bool IsAmd => (App.Sys.CpuName ?? "").Contains("AMD", StringComparison.OrdinalIgnoreCase);

    /// <summary>Texte de la licence AMD, à faire accepter avant la première utilisation.</summary>
    public static string LicenseText()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AstraHub.amd.Licence-AMD.txt");
        return s == null ? "" : new StreamReader(s).ReadToEnd();
    }

    // Mesures en jeu, onglet Monitoring, contrôle technique : chacun demande la température quand il en a besoin.
    // Le module s'arrête quand plus personne ne la demande, jamais sous les pieds d'un autre.
    private static readonly HashSet<string> Users = new();

    /// <summary>Demande la température pour <paramref name="user"/> et lance le module (si la licence est acceptée).</summary>
    public static void Start(string user)
    {
        lock (Gate) Users.Add(user);
        StartCore(retry: false);
    }

    /// <summary>Licence tout juste acceptée : le module démarre si quelqu'un attend la température.</summary>
    public static void Retry()
    {
        lock (Gate) if (Users.Count == 0) return;
        StartCore(retry: false);
    }

    /// <param name="retry">Relance après un arrêt inattendu : 3 au plus d'affilée. Un démarrage voulu (mesures
    /// rallumées, licence acceptée) repart de zéro, sinon la température disparaîtrait après quelques parties.</param>
    private static void StartCore(bool retry)
    {
        lock (Gate)
        {
            if (_helper is { HasExited: false }) return;
            if (!retry) _restarts = 0;
            else if (_restarts >= 3) { Status = "Module AMD arrêté (trop d'échecs)"; return; }
            if (!IsAmd) { Status = "Processeur Intel : Windows ne donne pas sa température sans pilote tiers"; return; }
            if (!App.Settings.Stats.AmdLicense) { Status = "Licence AMD à accepter"; return; }
            if (!Admin.IsElevated) { Status = "AstraHub doit être ouvert en administrateur"; return; }
            try
            {
                if (!Install()) { Status = "Module AMD impossible à copier"; return; }
                var psi = new ProcessStartInfo(Environment.ProcessPath!, $"{HelperArg} {Environment.ProcessId}")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true,
                };
                var p = Process.Start(psi)!;
                _helper = p;
                if (retry) _restarts++;
                _lastLine = Stopwatch.GetTimestamp();
                var reader = new Thread(() => Read(p)) { IsBackground = true, Name = "Température CPU" };
                reader.Start();
            }
            catch (Exception e) { Status = "Module AMD indisponible"; Log.Error("Température du processeur", e); }
        }
    }

    /// <summary><paramref name="user"/> n'a plus besoin de la température : le module s'arrête s'il était le dernier.</summary>
    public static void Stop(string user)
    {
        lock (Gate)
        {
            Users.Remove(user);
            if (Users.Count > 0) return;
            try { if (_helper is { HasExited: false }) { _helper.StandardInput.Close(); if (!_helper.WaitForExit(1500)) _helper.Kill(); } } catch { }
            _helper = null;
            Value = null;
        }
    }

    private static void Read(Process p)
    {
        try
        {
            string? line;
            while ((line = p.StandardOutput.ReadLine()) != null)
            {
                _lastLine = Stopwatch.GetTimestamp();
                if (line.StartsWith("T ") && double.TryParse(line[2..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t))
                { Value = t; Status = ""; }
                else if (line.StartsWith("E ")) { Status = line[2..]; Value = null; Log.Info("Température du processeur : " + Status); }
            }
        }
        catch { }
        Value = null;
        if (Status.Length == 0) Status = "Module AMD arrêté";
    }

    /// <summary>Copie les bibliothèques dans %ProgramData%\AstraHub\amd (écriture réservée aux administrateurs).</summary>
    private static bool Install()
    {
        // Dossier protégé : un programme sans droits ne peut pas y glisser une autre bibliothèque (ni un lien vers ailleurs).
        if (!string.Equals(Shield.WorkDir("amd"), Dir, StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var f in Files)
        {
            byte[] want = Embedded(f);
            string path = Path.Combine(Dir, f);
            if (File.Exists(path) && SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(SHA256.HashData(want))) continue;
            File.Delete(path);   // fichier recréé (et non réécrit) : il appartient aux administrateurs, pas à qui l'aurait déposé
            File.WriteAllBytes(path, want);
        }
        return true;
    }

    private static byte[] Embedded(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AstraHub.amd." + name) ?? throw new FileNotFoundException(name);
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    // ───────────── Processus de mesure (AstraHub.exe --capteur-cpu <pid parent>) ─────────────
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
    [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    private static readonly List<FileStream> Held = new();
    private static unsafe IntPtr Slot(IntPtr obj, int i) => ((IntPtr*)*(IntPtr*)obj)[i];

    /// <summary>
    /// Le module AMD demande à Windows le nom du poste de travail (NetWkstaGetInfo) et renonce s'il ne l'obtient pas. Or
    /// netapi32 charge pour cela wkscli.dll d'une façon que le blindage refuse (voir <see cref="Shield.Harden"/>) : de la
    /// version 2.23 à la 2.30, la température ne s'affichait plus. Chargée ici d'avance depuis System32, elle est trouvée
    /// et le blindage reste entier.
    /// </summary>
    internal static bool Prepare() => LoadLibraryExW("wkscli.dll", IntPtr.Zero, 0x800) != IntPtr.Zero;

    /// <summary>Le pilote de mesure d'AMD (AMDRyzenMasterDriverV…) est enregistré dans Windows.</summary>
    private static bool DriverInstalled()
    {
        try
        {
            using var services = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            return services?.GetSubKeyNames().Any(n => n.StartsWith("AMDRyzenMasterDriver", StringComparison.OrdinalIgnoreCase)) == true;
        }
        catch { return false; }
    }

    /// <summary>Boucle du processus de mesure : une ligne « T 45.25 » par seconde sur la sortie, « E message » en cas d'échec.</summary>
    public static unsafe int RunHelper(string[] args)
    {
        var output = Console.Out;
        void Say(string s) { try { output.WriteLine(s); output.Flush(); } catch { Environment.Exit(0); } }
        int parent = args.SkipWhile(a => a != HelperArg).Skip(1).Select(a => int.TryParse(a, out int v) ? v : 0).FirstOrDefault();
        // Fermeture d'AstraHub (entrée fermée) : on s'arrête aussitôt.
        new Thread(() => { try { while (Console.In.Read() >= 0) { } } catch { } Environment.Exit(0); }) { IsBackground = true }.Start();
        // Une température par seconde n'est jamais pressée : ce petit programme passe derrière le jeu.
        try { using var me = Process.GetCurrentProcess(); me.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        try
        {
            // Empreintes vérifiées juste avant le chargement : seules les bibliothèques livrées avec AstraHub sont chargées.
            // Les fichiers restent ouverts sans partage en écriture ni suppression jusqu'à la fin du processus : personne
            // ne peut les remplacer entre la vérification et le chargement.
            foreach (var f in Files)
            {
                var fs = new FileStream(Path.Combine(Dir, f), FileMode.Open, FileAccess.Read, FileShare.Read);
                Held.Add(fs);
                if (!SHA256.HashData(fs).AsSpan().SequenceEqual(SHA256.HashData(Embedded(f)))) { Say("E Module AMD modifié : non chargé"); return 1; }
            }
            Prepare();
            IntPtr h = LoadLibraryExW(Path.Combine(Dir, "Platform.dll"), IntPtr.Zero, 0x100 | 0x800);   // dossier de la DLL | System32
            if (h == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                Say(err == 126 ? "E Microsoft Visual C++ 2015-2022 (x64) manquant : installé avec AMD Software" : $"E Module AMD non chargé ({err})");
                return 1;
            }
            IntPtr gp = GetProcAddress(h, "GetPlatform");
            if (gp == IntPtr.Zero) { Say("E Module AMD incomplet"); return 1; }
            IntPtr platform = ((delegate* unmanaged<IntPtr>)gp)();
            if (platform == IntPtr.Zero || ((delegate* unmanaged[Thiscall]<IntPtr, IntPtr, byte, byte>)Slot(platform, 0))(platform, IntPtr.Zero, 0) == 0)
            {
                Say(DriverInstalled() ? "E Le module AMD n'a pas pu s'ouvrir, son pilote est pourtant installé" : "E Pilote AMD absent : installez AMD Software (Adrenalin) ou Ryzen Master");
                return 1;
            }
            IntPtr mgr = ((delegate* unmanaged[Thiscall]<IntPtr, IntPtr>)Slot(platform, 2))(platform);
            IntPtr cpu = IntPtr.Zero;
            for (int s = 2; s <= 3 && cpu == IntPtr.Zero; s++)
            {
                IntPtr dev = ((delegate* unmanaged[Thiscall]<IntPtr, int, uint, IntPtr>)Slot(mgr, s))(mgr, 0, 0);
                if (dev != IntPtr.Zero && ((delegate* unmanaged[Thiscall]<IntPtr, int>)Slot(dev, 7))(dev) == 0) cpu = dev;   // dtCPU
            }
            if (cpu == IntPtr.Zero) { Say("E Processeur non reconnu par le module AMD"); return 1; }
            var buf = new byte[1024];
            fixed (byte* p = buf)
            {
                while (true)
                {
                    if (parent > 0) { try { using var pp = Process.GetProcessById(parent); if (pp.HasExited) return 0; } catch { return 0; } }
                    int r = ((delegate* unmanaged[Thiscall]<IntPtr, byte*, int>)Slot(cpu, 17))(cpu, p);   // GetCPUParameters
                    double t = *(double*)(p + 72);
                    if (r == 0 && t > 5 && t < 125) Say("T " + t.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                    Thread.Sleep(1000);
                }
            }
        }
        catch (Exception e) { Say("E " + e.Message); return 1; }
    }

    /// <summary>Surveille le processus de mesure : relancé s'il s'est arrêté sans message (3 fois au plus).</summary>
    public static void Watch()
    {
        lock (Gate)
        {
            if (_helper == null) return;
            bool dead = _helper.HasExited || Stopwatch.GetElapsedTime(_lastLine).TotalSeconds > 10;
            if (!dead) return;
            try { if (!_helper.HasExited) _helper.Kill(); } catch { }
            _helper = null;
            Value = null;
        }
        if (Status.StartsWith("Pilote") || Status.StartsWith("Processeur") || Status.StartsWith("Module AMD modifié")) return;
        StartCore(retry: true);
    }
}
