using System.Runtime.InteropServices;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Mode hardcore : couper l'« Intégrité de la mémoire » de Windows (HVCI, isolation du noyau). C'est le réglage logiciel
/// qui rend le plus de FPS dans les jeux limités par le processeur, au prix d'une protection en moins contre les
/// logiciels malveillants qui visent le noyau et les pilotes vulnérables. Il demande un redémarrage dans les deux sens.
/// La valeur d'origine est sauvegardée avant tout changement et remise à l'identique quand on désactive le mode.
/// Indépendant du Super Boost (qui, lui, s'active sans redémarrer).
/// </summary>
public static class HardcoreMode
{
    private const string SetId = "hardcore-integrite-memoire";
    private const string Key = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";

    /// <summary>Le mode est demandé (valeur modifiée par AstraHub), qu'il soit déjà effectif ou en attente de redémarrage.</summary>
    public static bool Requested => RegTweaks.IsApplied(SetId);

    /// <summary>L'intégrité de la mémoire tourne en ce moment (état réel du noyau, pas du registre). null : inconnu.</summary>
    public static bool? RunningNow
    {
        get
        {
            var info = new CodeIntegrity { Length = (uint)Marshal.SizeOf<CodeIntegrity>() };
            if (NtQuerySystemInformation(103 /*SystemCodeIntegrityInformation*/, ref info, (int)info.Length, out _) != 0) return null;
            return (info.Options & 0x400 /*CODEINTEGRITY_OPTION_HVCI_KMCI_ENABLED*/) != 0;
        }
    }

    /// <summary>
    /// Verrouillage par stratégie ou par le micrologiciel (UEFI) : dans ce cas, Windows ignore la valeur du registre et
    /// l'intégrité de la mémoire ne peut pas être coupée depuis une application.
    /// </summary>
    public static bool Locked
    {
        get
        {
            using var k = Registry.LocalMachine.OpenSubKey(Key);
            using var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard");
            return k?.GetValue("Locked") is int locked && locked == 1
                || policy?.GetValue("HypervisorEnforcedCodeIntegrity") is int p && p != 0;
        }
    }

    /// <summary>Texte d'état pour l'interface.</summary>
    /// <param name="justRestored">Le mode vient d'être annulé dans cette session (protection rétablie au redémarrage).</param>
    public static string Describe(bool justRestored)
    {
        bool? running = RunningNow;
        bool requested = Requested;
        if (running == null) return "État de l'intégrité de la mémoire inconnu sur ce PC.";
        if (requested) return running == true
            ? "Demandé : redémarrez Windows pour couper l'intégrité de la mémoire."
            : "Actif : l'intégrité de la mémoire est coupée.";
        if (running == true) return "Intégrité de la mémoire active (protection normale de Windows).";
        return justRestored
            ? "Annulé : redémarrez Windows pour rétablir l'intégrité de la mémoire."
            : "L'intégrité de la mémoire est déjà désactivée sur ce PC (réglage de Windows) : ce mode n'apportera rien de plus.";
    }

    /// <summary>Coupe l'intégrité de la mémoire au prochain démarrage. Retourne un message, ou lève une erreur lisible.</summary>
    public static string Enable()
    {
        if (!Admin.IsElevated) throw new InvalidOperationException("droits administrateur requis.");
        if (Locked) throw new InvalidOperationException("l'intégrité de la mémoire est verrouillée par une stratégie ou par le micrologiciel (UEFI) de ce PC : Windows ignorerait le changement.");
        RegTweaks.Apply(SetId, new[] { new RegValue("HKLM", Key, "Enabled", 0) });
        Log.Info("Mode hardcore : intégrité de la mémoire coupée au prochain démarrage (valeur d'origine sauvegardée).");
        return "Intégrité de la mémoire coupée au prochain démarrage.";
    }

    /// <summary>Remet la valeur d'origine (effective au prochain démarrage).</summary>
    public static string Disable()
    {
        if (!Admin.IsElevated) throw new InvalidOperationException("droits administrateur requis.");
        RegTweaks.Restore(SetId);
        Log.Info("Mode hardcore : intégrité de la mémoire rétablie au prochain démarrage.");
        return "Intégrité de la mémoire rétablie au prochain démarrage.";
    }

    /// <summary>Redémarrage de Windows dans 10 secondes (les applications ont le temps de se fermer proprement).</summary>
    public static void RestartWindows()
    {
        string shutdown = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(shutdown, "/r /t 10 /c \"AstraHub : redémarrage pour le mode hardcore\"")
        { UseShellExecute = false, CreateNoWindow = true });
    }

    [StructLayout(LayoutKind.Sequential)] private struct CodeIntegrity { public uint Length, Options; }
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, ref CodeIntegrity info, int length, out int returned);
}

/// <summary>
/// Mode hardcore de Latency : processeur jamais en veille (états de repos « C-states » interdits) pendant la partie
/// seulement. Les cœurs ne s'endorment plus : aucun délai de réveil, latence système la plus basse et la plus stable.
/// Contrepartie : consommation et chaleur bien plus élevées tant que la partie dure. La valeur d'origine du plan actif est
/// écrite sur disque avant le changement et remise à la fin de la partie, à la fermeture d'AstraHub, ou au démarrage
/// suivant si AstraHub s'est arrêté brutalement (jamais de processeur bloqué éveillé en dehors d'une partie).
/// </summary>
public static class NoIdleMode
{
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid IdleDisable = new("5d76a2ca-e8c0-402f-a133-2158492d58ad");   // 1 = repos du processeur interdit
    private static string StateFile => Path.Combine(AppPaths.Root, "sans_veille_cpu.json");

    public class Saved { public string Scheme { get; set; } = ""; public uint Ac { get; set; } public uint Dc { get; set; } }

    public static bool Active => File.Exists(StateFile);

    /// <summary>Interdit le repos du processeur dans le plan actif. Retourne faux si impossible.</summary>
    public static bool Enable()
    {
        if (Active) return true;
        if (PowerPlan.GetActive() is not Guid plan || PowerPlan.Read(plan, Processor, IdleDisable) is not var (ac, dc)) return false;
        // Sauvegarde écrite AVANT la modification.
        if (!Store.Save(StateFile, new Saved { Scheme = plan.ToString(), Ac = ac, Dc = dc })) return false;
        bool ok = PowerPlan.WriteBoth(plan, Processor, IdleDisable, 1, 1) && PowerPlan.SetActive(plan);
        if (!ok) { Restore(); return false; }
        Log.Info("Latency hardcore : processeur jamais en veille pendant la partie.");
        return true;
    }

    /// <summary>Remet la valeur d'origine (fin de partie, fermeture, ou reprise après un arrêt brutal).</summary>
    public static void Restore()
    {
        if (!File.Exists(StateFile)) return;
        var s = Store.Load<Saved>(StateFile);
        if (Guid.TryParse(s.Scheme, out Guid plan) && PowerPlan.List().Contains(plan))
        {
            if (!PowerPlan.WriteBoth(plan, Processor, IdleDisable, s.Ac, s.Dc))
            {
                // Sauvegarde gardée : nouvel essai à la fin de la prochaine partie, à la fermeture ou au démarrage suivant.
                Log.Info("Latency hardcore : Windows a refusé de rétablir le repos du processeur, nouvel essai plus tard.");
                return;
            }
            if (PowerPlan.GetActive() == plan) PowerPlan.SetActive(plan);
        }
        try { File.Delete(StateFile); } catch { }
        Log.Info("Latency hardcore : repos du processeur rétabli.");
    }
}
