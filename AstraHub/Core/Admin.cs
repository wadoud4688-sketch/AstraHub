using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace AstraHub.Core;

/// <summary>Gestion de l'élévation UAC et lancement de processus NON élevés depuis une application élevée.</summary>
public static class Admin
{
    public static bool IsElevated { get; } = CheckElevated();

    private static bool CheckElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>Relance l'application avec une invite UAC. Retourne false si l'utilisateur refuse.</summary>
    public static bool RelaunchElevated(bool background = false)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = background ? "--elevated --background" : "--elevated"
            });
            return true;
        }
        catch (Win32Exception) { return false; }   // UAC refusé
        catch (Exception e) { Log.Error("Relance élevée", e); return false; }
    }

    /// <summary>Active les privilèges nécessaires au nettoyage mémoire (uniquement si élevé).</summary>
    public static void EnablePrivileges()
    {
        if (!IsElevated) return;
        Native.RtlAdjustPrivilege(Native.SE_DEBUG_PRIVILEGE, true, false, out _);
        Native.RtlAdjustPrivilege(Native.SE_PROF_SINGLE_PROCESS_PRIVILEGE, true, false, out _);
        Native.RtlAdjustPrivilege(Native.SE_INCREASE_QUOTA_PRIVILEGE, true, false, out _);
    }

    /// <summary>
    /// Démarre un programme avec les droits normaux de l'utilisateur, même si AstraHub est élevé
    /// (les jeux ne doivent pas tourner en administrateur). Utilise le jeton de l'Explorateur.
    /// </summary>
    public static bool StartUnelevated(string file, string? args, string? workingDir)
    {
        if (!IsElevated) return StartNormal(file, args, workingDir, false);

        string ext = Path.GetExtension(file).ToLowerInvariant();
        string comspec = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        string commandLine; uint flags = 0;
        if (ext == ".exe") commandLine = $"\"{file}\" {args}".TrimEnd();
        else if (ext is ".bat" or ".cmd")
        {
            // Script : exécuté directement par cmd /c (« start » laisserait une console ouverte après la fin du script).
            commandLine = $"\"{comspec}\" /c \"\"{file}\" {args}".TrimEnd() + "\"";
            flags = 0x00000010; // CREATE_NEW_CONSOLE : la console se ferme avec le script
        }
        else
        {
            // Raccourci (.lnk, .url…) : ouvert par l'association de fichiers, sans console visible.
            commandLine = $"\"{comspec}\" /c start \"\" \"{file}\" {args}".TrimEnd();
            flags = 0x08000000; // CREATE_NO_WINDOW
        }

        IntPtr hProc = IntPtr.Zero, hTok = IntPtr.Zero, hDup = IntPtr.Zero;
        try
        {
            IntPtr shell = Native.GetShellWindow();
            if (shell == IntPtr.Zero) throw new InvalidOperationException("Explorateur introuvable");
            Native.GetWindowThreadProcessId(shell, out uint pid);
            hProc = Native.OpenProcess(Native.PROCESS_QUERY_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!Native.OpenProcessToken(hProc, 0x0002 /*TOKEN_DUPLICATE*/, out hTok)) throw new Win32Exception(Marshal.GetLastWin32Error());
            // TOKEN_QUERY | ASSIGN_PRIMARY | DUPLICATE | ADJUST_DEFAULT | ADJUST_SESSIONID
            if (!Native.DuplicateTokenEx(hTok, 0x018B, IntPtr.Zero, 2 /*SecurityImpersonation*/, 1 /*TokenPrimary*/, out hDup))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var si = new Native.STARTUPINFO { cb = Marshal.SizeOf<Native.STARTUPINFO>() };
            if (!Native.CreateProcessWithTokenW(hDup, 0, null, new StringBuilder(commandLine), flags, IntPtr.Zero,
                    string.IsNullOrWhiteSpace(workingDir) ? null : workingDir, ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Native.CloseHandle(pi.hThread);
            Native.CloseHandle(pi.hProcess);
            return true;
        }
        catch (Exception e)
        {
            // Erreur 740 = le programme exige lui-même l'élévation : on le lance normalement.
            Log.Info($"Lancement non élevé impossible ({e.Message}) → lancement direct : {file}");
            return StartNormal(file, args, workingDir, false);
        }
        finally
        {
            if (hDup != IntPtr.Zero) Native.CloseHandle(hDup);
            if (hTok != IntPtr.Zero) Native.CloseHandle(hTok);
            if (hProc != IntPtr.Zero) Native.CloseHandle(hProc);
        }
    }

    /// <summary>Explorateur et Bloc-notes de Windows, par leur chemin complet : jamais un programme du même nom posé ailleurs.</summary>
    public static string Explorer => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
    public static string Notepad => Path.Combine(Environment.SystemDirectory, "notepad.exe");

    /// <summary>Argument du petit lanceur qui demande l'élévation à Windows (voir <see cref="StartWithUacPrompt"/>).</summary>
    public const string AdminLaunchArg = "--lancer-admin";

    /// <summary>
    /// Lance un programme en administrateur en passant TOUJOURS par la demande UAC de Windows, même quand AstraHub est
    /// déjà administrateur. Avant, un AstraHub administrateur le lançait directement, sans rien montrer : il suffisait qu'un
    /// autre programme modifie la bibliothèque (fichier de l'utilisateur) pour faire lancer n'importe quoi en administrateur.
    /// La demande de Windows montre le vrai programme et son éditeur. C'est un petit AstraHub sans droits
    /// (AstraHub.exe --lancer-admin) qui la fait.
    /// </summary>
    public static bool StartWithUacPrompt(string file, string? args, string? workingDir)
    {
        if (!IsElevated) return StartNormal(file, args, workingDir, true);
        // Chaque valeur en base 64 précédée d'une lettre : jamais d'argument vide (perdu à la lecture de la ligne de commande).
        static string B64(char tag, string? s) => tag + Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
        return StartUnelevated(Environment.ProcessPath!, $"{AdminLaunchArg} {B64('f', file)} {B64('a', args)} {B64('d', workingDir)}",
            Path.GetDirectoryName(Environment.ProcessPath));
    }

    /// <summary>Le petit lanceur sans droits : demande l'élévation à Windows pour le programme reçu, puis se termine.</summary>
    public static int RunAdminLaunch(string[] a)
    {
        try
        {
            static string Text(string b) => Encoding.UTF8.GetString(Convert.FromBase64String(b[1..]));
            string file = Text(a[1]), args = Text(a[2]), dir = Text(a[3]);
            // Lancé lui-même en administrateur (cas de secours) : il ne lance rien, la demande de Windows ne serait pas affichée.
            if (IsElevated) { Log.Info($"Lancement en administrateur refusé sans demande de Windows : {file}"); return 2; }
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas", Arguments = args, WorkingDirectory = dir })?.Dispose();
            return 0;
        }
        catch (Win32Exception) { return 1; }   // demande refusée par l'utilisateur
        catch (Exception e) { Log.Error("Lancement en administrateur", e); return 1; }
    }

    /// <summary>
    /// Ouvre un dossier, un site ou un programme sans droits administrateur, en arrière-plan : le lancement non élevé passe
    /// par un service de Windows qui peut mettre près d'une seconde à répondre, l'interface ne doit pas l'attendre.
    /// </summary>
    public static void OpenInBackground(string file, string? args, string? workingDir) =>
        Task.Run(() => { try { StartUnelevated(file, args, workingDir); } catch (Exception e) { Log.Error("Ouverture de " + file, e); } });

    public static bool StartNormal(string file, string? args, string? workingDir, bool asAdmin)
    {
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = true,
                Arguments = args ?? "",
                WorkingDirectory = string.IsNullOrWhiteSpace(workingDir) ? "" : workingDir
            };
            if (asAdmin && !IsElevated) psi.Verb = "runas";
            Process.Start(psi);
            return true;
        }
        catch (Exception e)
        {
            Log.Error("Lancement de " + file, e);
            return false;
        }
    }
}

public static class ProcessUtil
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "K32EnumProcesses", SetLastError = true)]
    private static extern bool EnumProcesses([System.Runtime.InteropServices.Out] uint[] ids, uint size, out uint needed);

    /// <summary>Identifiants de tous les processus, sans les ouvrir (léger, appelable chaque seconde).</summary>
    public static HashSet<int> Pids()
    {
        var ids = new uint[2048];
        while (true)
        {
            if (!EnumProcesses(ids, (uint)ids.Length * 4, out uint needed)) return new HashSet<int>();
            if (needed < ids.Length * 4u) return ids.Take((int)(needed / 4)).Select(x => (int)x).ToHashSet();
            ids = new uint[ids.Length * 2];
        }
    }

    /// <summary>Chemin complet de l'exécutable d'un processus (null si inaccessible).</summary>
    public static string? GetPath(int pid)
    {
        IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return Native.QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString(0, (int)size) : null;
        }
        finally { Native.CloseHandle(h); }
    }

    public static bool IsUnder(string? path, string dir)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
        string d = dir.TrimEnd('\\', '/') + "\\";
        return path.StartsWith(d, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Vrai si le dossier peut être traité comme « le dossier d'un jeu » (suivi des processus, mods).
    /// Faux pour une racine de lecteur, Windows, Program Files lui-même, le profil utilisateur, etc. :
    /// on ne doit jamais considérer tous les programmes de ces emplacements comme faisant partie d'un jeu.
    /// </summary>
    public static bool IsSafeGameDir(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        string d;
        try { d = Path.GetFullPath(dir).TrimEnd('\\'); } catch { return false; }
        if (d.Length <= 3) return false;
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        if (d.Equals(win, StringComparison.OrdinalIgnoreCase) || IsUnder(d + "\\", win)) return false;
        var shared = new[]
        {
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonProgramFiles,
            Environment.SpecialFolder.CommonProgramFilesX86, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.System,
        };
        foreach (var f in shared)
        {
            string p = Environment.GetFolderPath(f).TrimEnd('\\');
            if (p.Length > 0 && d.Equals(p, StringComparison.OrdinalIgnoreCase)) return false;
        }
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return !d.Equals(downloads, StringComparison.OrdinalIgnoreCase);
    }

    public static int ForegroundPid() => PidOf(Native.GetForegroundWindow());

    public static int PidOf(IntPtr window)
    {
        if (window == IntPtr.Zero) return 0;
        Native.GetWindowThreadProcessId(window, out uint pid);
        return (int)pid;
    }

    /// <summary>
    /// Processus de l'application au premier plan. Pour une appli du Store (fenêtre « ApplicationFrameWindow » tenue par
    /// ApplicationFrameHost), celui qui l'affiche vraiment : sa fenêtre CoreWindow ; 0 s'il n'y en a pas.
    /// </summary>
    public static int ForegroundAppPid()
    {
        IntPtr w = Native.GetForegroundWindow();
        if (w == IntPtr.Zero) return 0;
        Native.GetWindowThreadProcessId(w, out uint pid);
        var cls = new System.Text.StringBuilder(64);
        if (Native.GetClassNameW(w, cls, cls.Capacity) > 0 && cls.ToString() == "ApplicationFrameWindow")
        {
            IntPtr core = Native.FindWindowExW(w, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (core == IntPtr.Zero) return 0;
            Native.GetWindowThreadProcessId(core, out uint app);
            return (int)app;
        }
        return (int)pid;
    }

    /// <summary>Exécute une commande console masquée et attend sa fin.</summary>
    public static int RunHidden(string file, string args, int timeoutMs = 15000)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true });
            if (p == null) return -1;
            if (!p.WaitForExit(timeoutMs)) return -1;
            return p.ExitCode;
        }
        catch (Exception e) { Log.Error(file + " " + args, e); return -1; }
    }
}
