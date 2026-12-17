using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AstraHub.Core;

/// <summary>
/// Blindage d'AstraHub. AstraHub tourne en administrateur : un programme sans droits (cheval de Troie, virus) qui
/// arriverait à lui faire charger une bibliothèque ou ouvrir un fichier préparé obtiendrait l'administrateur. Donc :
/// - au démarrage, les bibliothèques ne sont cherchées que dans System32 et le dossier d'AstraHub (ni le dossier courant
///   ni le PATH), celles venues du réseau ou écrites par un processus « bas niveau » sont refusées, et les points
///   d'injection hérités de Windows (AppInit_DLLs, crochets globaux, fournisseurs Winsock) sont fermés ;
/// - ce qu'AstraHub télécharge puis lance (setup de mise à jour, installateurs de pilotes) ou charge (module AMD) est rangé
///   dans %ProgramData%\AstraHub, où seuls les administrateurs et Windows écrivent ;
/// - le dossier d'AstraHub lui-même est contrôlé : modifiable sans droits, il est signalé, et la mise à jour suivante
///   installe AstraHub dans Program Files.
/// Ces protections ne remplacent pas un antivirus : elles empêchent qu'AstraHub serve de porte d'entrée.
/// </summary>
public static class Shield
{
    // ───────── Processus ─────────
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetDllDirectoryW(string? path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr AddDllDirectory(string path);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetSearchPathMode(uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessMitigationPolicy(int policy, ref uint buffer, IntPtr length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessMitigationPolicy(IntPtr process, int policy, ref uint buffer, IntPtr length);

    private const uint SearchDefaultDirs = 0x1000;             // LOAD_LIBRARY_SEARCH_DEFAULT_DIRS : dossier de l'application, System32, dossiers ajoutés
    private const int ExtensionPointPolicy = 6;                // ProcessExtensionPointDisablePolicy
    private const int ImageLoadPolicy = 10;                    // ProcessImageLoadPolicy
    /// <summary>NoRemoteImages | NoLowMandatoryLabelImages. (PreferSystem32Images n'agit pas avec la recherche ci-dessus,
    /// qui passe le dossier de l'application avant System32 : ce dossier est protégé à part, voir <see cref="AppFolderRisk"/>.)</summary>
    public const uint ImageLoadFlags = 0x1 | 0x2;

    /// <summary>Bilan du blindage du processus, consigné au démarrage.</summary>
    public static string Report { get; private set; } = "";

    /// <summary>À appeler une fois, en tout premier (Program.Main), avant que WPF ne charge ses bibliothèques.</summary>
    public static void Harden()
    {
        var ok = new List<string>();
        var ko = new List<string>();
        void Step(string what, Func<bool> act) { bool done; try { done = act(); } catch { done = false; } (done ? ok : ko).Add(what); }

        Step("bibliothèques cherchées dans System32 et le dossier d'AstraHub seulement", () =>
        {
            if (!SetDefaultDllDirectories(SearchDefaultDirs)) return false;
            SetDllDirectoryW("");   // retire aussi le dossier courant de l'ancienne recherche
            // nvml.dll des anciens pilotes NVIDIA : dans NVSMI (Program Files, réservé aux administrateurs), autrefois trouvé par le PATH.
            string nvsmi = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI");
            if (Directory.Exists(nvsmi)) AddDllDirectory(nvsmi);
            return true;
        });
        Step("recherche de fichiers sans le dossier courant", () => SetSearchPathMode(0x1 | 0x8000));   // SAFE_SEARCHMODE | PERMANENT
        Step("bibliothèques venues du réseau ou d'un processus « bas niveau » refusées", () => SetPolicy(ImageLoadPolicy, ImageLoadFlags));
        Step("injection par AppInit_DLLs, crochets globaux et Winsock fermée", () => SetPolicy(ExtensionPointPolicy, 0x1));
        Report = $"Blindage : {ok.Count}/{ok.Count + ko.Count} protections actives" + (ko.Count > 0 ? " (non disponibles : " + string.Join(", ", ko) + ")" : "") + ".";
    }

    private static bool SetPolicy(int policy, uint flags) => SetProcessMitigationPolicy(policy, ref flags, (IntPtr)sizeof(uint));

    /// <summary>Valeur actuelle d'une politique de protection du processus (contrôle).</summary>
    public static uint Policy(int policy)
    {
        uint v = 0;
        return GetProcessMitigationPolicy((IntPtr)(-1), policy, ref v, (IntPtr)sizeof(uint)) ? v : 0;
    }
    public static uint ImageLoad => Policy(ImageLoadPolicy);
    public static uint ExtensionPoints => Policy(ExtensionPointPolicy);

    // ───────── Dossiers réservés aux administrateurs ─────────
    public static readonly string DataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AstraHub");
    private static readonly object Gate = new();
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    /// <summary>
    /// Sous-dossier de %ProgramData%\AstraHub où seuls les administrateurs et Windows écrivent, créé ou remis en état
    /// (un dossier déposé là par un autre programme, ou un lien vers ailleurs, est retiré). Null sans droits administrateur.
    /// Exception si la protection échoue : rien ne doit alors y être posé.
    /// </summary>
    public static string? WorkDir(string name)
    {
        if (!Admin.IsElevated) return null;
        lock (Gate)
        {
            Protect(DataRoot, keepContent: true);
            string dir = Path.Combine(DataRoot, name);
            Protect(dir, keepContent: false);
            return dir;
        }
    }

    /// <summary>Droits du dossier : propriétaire Administrateurs ; administrateurs et Windows en contrôle total, utilisateurs en lecture.</summary>
    public static DirectorySecurity AdminAcl()
    {
        var acl = new DirectorySecurity();
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        acl.SetOwner(admins);
        acl.SetAccessRuleProtection(true, false);
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        acl.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
        return acl;
    }

    /// <param name="keepContent">Faux : un dossier existant qui n'est pas réservé aux administrateurs est vidé et recréé
    /// (ce qu'il contient a pu être déposé par n'importe qui). Vrai (dossier racine) : seuls ses droits sont refaits.</param>
    internal static void Protect(string path, bool keepContent)
    {
        var info = new DirectoryInfo(path);
        // Lien (jonction) posé à la place du dossier : seul le lien est retiré, sa cible n'est pas touchée.
        if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)) { info.Delete(); info.Refresh(); }
        if (info.Exists && !keepContent && !AdminOnly(path, out _)) { info.Delete(true); info.Refresh(); }
        if (!info.Exists) info.Create(AdminAcl());
        else if (!AdminOnly(path, out _)) info.SetAccessControl(AdminAcl());
        if (!AdminOnly(path, out string why)) throw new UnauthorizedAccessException($"{path} n'a pas pu être protégé ({why})");
    }

    /// <summary>
    /// Seuls les administrateurs et Windows (SYSTEM, TrustedInstaller) peuvent y créer, remplacer ou supprimer des fichiers :
    /// pas un lien vers ailleurs, propriétaire de confiance (un propriétaire peut toujours changer les droits), et aucun
    /// autre compte autorisé à écrire. <paramref name="why"/> : la raison sinon.
    /// </summary>
    public static bool AdminOnly(string path, out string why)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (!info.Exists) { why = "dossier absent"; return false; }
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) { why = "lien vers un autre dossier"; return false; }
            var sec = info.GetAccessControl();
            var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (owner == null || !Trusted(owner)) { why = "propriétaire : " + Name(owner); return false; }
            foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (r.AccessControlType != AccessControlType.Allow || r.IdentityReference is not SecurityIdentifier sid) continue;
                if (Trusted(sid) || sid.IsWellKnown(WellKnownSidType.CreatorOwnerSid)) continue;   // créateur : seulement s'il peut créer, vu ci-dessus
                if (((int)r.FileSystemRights & WriteMask) != 0) { why = Name(sid) + " peut y écrire"; return false; }
            }
            why = "";
            return true;
        }
        catch (Exception e) { why = e.Message; return false; }
    }

    // Créer un fichier ou un dossier, supprimer, changer les droits ou le propriétaire (droits génériques compris).
    private const int WriteMask = 0x2 | 0x4 | 0x40 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

    private static bool Trusted(SecurityIdentifier s) =>
        s.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || s.IsWellKnown(WellKnownSidType.LocalSystemSid) || s.Value == TrustedInstaller;

    private static string Name(SecurityIdentifier? s)
    {
        if (s == null) return "inconnu";
        try { return s.Translate(typeof(NTAccount)).Value; } catch { return s.Value; }
    }

    /// <summary>
    /// Dossier d'AstraHub modifiable sans droits administrateur (installé hors de Program Files, copie portable) : un autre
    /// programme pourrait y glisser une bibliothèque qu'AstraHub chargerait en administrateur. Null si le dossier est sûr.
    /// </summary>
    public static string? AppFolderRisk()
    {
        string dir = AppContext.BaseDirectory.TrimEnd('\\');
        return AdminOnly(dir, out string why) ? null : why;
    }
}
