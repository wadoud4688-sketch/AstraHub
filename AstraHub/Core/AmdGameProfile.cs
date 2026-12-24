using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AstraHub.Core;

/// <summary>
/// Profil d'un jeu dans AMD Software (zone « 3D_User » du pilote, fichier %LOCALAPPDATA%\ATI\ACE\APL\User.blb). Un profil
/// de jeu passe avant les réglages généraux : s'il coupe Anti-Lag ou active Chill, le mode Latency ne change rien dans ce
/// jeu. Le jeu est alors rattaché à une copie de son profil sans les réglages en cause, tant que le mode Latency est actif ;
/// le fichier d'origine revient à l'octet près quand il est coupé. Le pilote prend chaque changement quand il relit le fichier (User_Load),
/// même en pleine partie (mesuré dans Diablo IV : Chill sans effet, puis réglé normalement après la relecture).
/// Méthode mesurée sûre avec l'API ADL (d'autres appels vident les profils) : copie du fichier, chargement complet
/// (User_Load), nouveau profil, entrée de garde qui garde le profil d'origine rattaché, jeu rattaché au nouveau profil ;
/// contrôle des profils et des jeux du fichier après chaque appel, copie remise au moindre écart. Jamais de suppression.
/// </summary>
public static class AmdGameProfile
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr Malloc(int size);
    private static readonly Malloc Alloc = s => Marshal.AllocCoTaskMem(s);
    [DllImport("atiadlxx.dll")] private static extern int ADL2_Main_Control_Create(Malloc cb, int connected, out IntPtr ctx);
    [DllImport("atiadlxx.dll")] private static extern int ADL2_Main_Control_Destroy(IntPtr ctx);
    [DllImport("atiadlxx.dll")] private static extern int ADL2_ApplicationProfiles_User_Load(IntPtr ctx);
    [DllImport("atiadlxx.dll", CharSet = CharSet.Unicode)] private static extern int ADL2_ApplicationProfiles_ProfileOfAnApplicationX2_Search(IntPtr ctx, string file, string path, string version, string area, out IntPtr profile);
    [DllImport("atiadlxx.dll", CharSet = CharSet.Unicode)] private static extern int ADL2_ApplicationProfiles_PropertyType_Get(IntPtr ctx, string area, string prop, out int type);
    [DllImport("atiadlxx.dll", CharSet = CharSet.Unicode)] private static extern int ADL2_ApplicationProfiles_Applications_Get(IntPtr ctx, string area, out int num, out IntPtr apps);
    [DllImport("atiadlxx.dll", CharSet = CharSet.Unicode)] private static extern int ADL2_ApplicationProfiles_ProfileApplicationX2_Assign(IntPtr ctx, string file, string path, string version, string title, string area, string profile);
    [DllImport("atiadlxx.dll", CharSet = CharSet.Unicode)] private static extern int ADL2_ApplicationProfiles_Profile_Create(IntPtr ctx, string area, string name, int count, [In] Rec[] recs);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Rec { [MarshalAs(UnmanagedType.LPWStr)] public string Name; public int Type; [MarshalAs(UnmanagedType.LPWStr)] public string Value; }
    private sealed record Prop(string Name, string Value);
    private sealed record Inv(long Size, string Hash, SortedSet<string> Guids, SortedSet<string> Apps);

    /// <summary>Jeu libéré : son entrée dans les profils, son profil d'origine, la copie qu'AstraHub lui a donnée.</summary>
    public sealed class Entry
    {
        public string Exe { get; set; } = "";
        public string File { get; set; } = "";
        public string Path { get; set; } = "";
        public string Original { get; set; } = "";
        public string Ours { get; set; } = "";
        public DateTime At { get; set; }
    }

    /// <summary>Jeux libérés et empreinte du fichier écrit par AstraHub (vide : écriture en cours).</summary>
    public sealed class State
    {
        public List<Entry> Games { get; set; } = new();
        public string Written { get; set; } = "";
        /// <summary>Libération faite pour Latency intelligent (le cas de toutes celles d'avant la 2.33) : rendue quand il est coupé.</summary>
        public bool Smart { get; set; } = true;
    }

    private const string Area = "3D_User";
    private const string Prefix = "{a57a4b00-c4a1-4e6b-9d1e-", GuardName = "AstraHub-garde";
    private static string Blob => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ATI", "ACE", "APL", "User.blb");
    private static string Backup => System.IO.Path.Combine(AppPaths.Root, "amd_profile_backup.blb");
    private static string StatePath => System.IO.Path.Combine(AppPaths.Root, "amd_profile_state.json");
    private static readonly object Gate = new();

    /// <summary>Réglages du profil AMD Software du jeu, tels que le pilote les garde (lecture seule). Vide : aucun profil.</summary>
    public static Dictionary<string, string> Settings(string exe)
    {
        try
        {
            if (ADL2_Main_Control_Create(Alloc, 1, out var ctx) != 0) return new();
            try { return Read(ctx, exe).GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First().Value); }
            finally { ADL2_Main_Control_Destroy(ctx); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return new(); }
    }

    /// <summary>
    /// Valeurs d'un réglage pour ces cartes : « 0x0300::1;;0x1200::0;; » donne une valeur par carte, un nombre seul vaut pour
    /// toutes. Vide : le profil ne le fixe pas.
    /// </summary>
    internal static List<int> Values(string? raw, IReadOnlyCollection<int> cards)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new();
        if (int.TryParse(raw, out int alone)) return new() { alone };
        return Regex.Matches(raw, @"0x([0-9a-fA-F]+)::(-?\d+)").Where(m => cards.Count == 0 || cards.Contains(Convert.ToInt32(m.Groups[1].Value, 16)))
            .Select(m => int.Parse(m.Groups[2].Value)).ToList();
    }

    /// <summary>Réglages qui empêchent Latency intelligent de régler Chill quand un profil de jeu les contient.</summary>
    public static bool Locked(string name) => name.StartsWith("Chil_") || name == "Dlg_PFEnable" || name == "Bst_PFEnable";

    /// <summary>Réglages du profil AMD Software du jeu qui passent avant le mode Latency (lecture seule). Vide : aucun.</summary>
    public static List<string> Overrides(string exe)
    {
        try
        {
            if (ADL2_Main_Control_Create(Alloc, 1, out var ctx) != 0) return new();
            try { return Read(ctx, exe).Where(p => Locked(p.Name)).Select(p => p.Name).ToList(); }
            finally { ADL2_Main_Control_Destroy(ctx); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return new(); }
    }

    /// <summary>Jeux dont le profil est libéré en ce moment (vide : aucun).</summary>
    public static List<Entry> Released()
    {
        lock (Gate)
        {
            if (!System.IO.File.Exists(StatePath)) return new();
            try { return Store.Load<State>(StatePath).Games; } catch { return new(); }
        }
    }

    /// <summary>
    /// Rattache le jeu à une copie de son profil sans les réglages désignés par <paramref name="drop"/>. true si c'est fait et
    /// vérifié ; sinon le fichier d'avant est remis et <paramref name="detail"/> dit pourquoi. Le pilote relit aussitôt le fichier.
    /// </summary>
    /// <param name="smart">Pour Latency intelligent : rendu quand il est coupé, même si le mode Latency reste actif.</param>
    public static bool Release(string exe, Func<string, bool> drop, bool smart, out string detail)
    {
        lock (Gate)
        {
            detail = "";
            if (!System.IO.File.Exists(Blob)) { detail = "fichier des profils AMD introuvable"; return false; }
            State? st = null;
            if (System.IO.File.Exists(StatePath))
            {
                st = Store.Load<State>(StatePath);
                if (st.Written.Length == 0 || !System.IO.File.Exists(Backup)) { RestoreLocked(); st = null; }
                else if (st.Games.Any(g => g.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!Settings(exe).Keys.Any(drop)) { detail = "déjà libéré"; return true; }
                    // Copie faite pour moins de réglages : tout est rendu, puis ce jeu reçoit une copie complète.
                    RestoreLocked();
                    if (System.IO.File.Exists(StatePath)) { detail = "remise du profil d'origine non vérifiée, rien n'est touché"; return false; }
                    st = null;
                }
                else if (Hash(System.IO.File.ReadAllBytes(Blob)) != st.Written) { detail = "profils AMD modifiés dans AMD Software depuis la dernière libération, rien n'est touché"; return false; }
            }
            byte[] before = System.IO.File.ReadAllBytes(Blob);
            var inv0 = Inventory(before);
            if (st == null && (inv0.Guids.Any(g => g.StartsWith(Prefix)) || inv0.Apps.Any(a => a.Contains(GuardName))))
            { detail = "profils AMD déjà modifiés par un essai précédent, rien n'est touché"; return false; }
            Directory.CreateDirectory(AppPaths.Root);
            if (st == null) System.IO.File.WriteAllBytes(Backup, before);
            var pending = new State { Games = st?.Games ?? new(), Written = "", Smart = smart || st?.Smart == true };
            if (!Store.Save(StatePath, pending)) { if (st == null) Discard(); detail = "sauvegarde impossible, rien n'est touché"; return false; }
            if (ADL2_Main_Control_Create(Alloc, 1, out var ctx) != 0) { Undo(before, st); detail = "ADL indisponible"; return false; }
            string step = "chargement";
            string hex = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            string guid = Prefix + hex + "}", guard = $"{GuardName}-{hex}.exe", guardPath = $@"C:\{GuardName}-{hex}*";
            Entry entry;
            try
            {
                bool Same(bool created, bool guarded)
                {
                    var b = Inventory(System.IO.File.ReadAllBytes(Blob));
                    var g = new SortedSet<string>(inv0.Guids);
                    if (created) g.Add(guid);
                    var a = new SortedSet<string>(inv0.Apps);
                    if (guarded) { a.Add(guard); a.Add(guardPath); }
                    return b.Guids.SetEquals(g) && b.Apps.SetEquals(a) && b.Size >= inv0.Size - 64;
                }
                if (ADL2_ApplicationProfiles_User_Load(ctx) != 0 || !Same(false, false)) return Back(before, st, step, out detail);
                var app = Find(ctx, exe);
                var props = Read(ctx, exe);
                if (app == null || !props.Any(p => drop(p.Name))) { Undo(before, st); detail = "le profil du jeu ne fixe aucun de ces réglages"; return false; }
                var recs = props.Where(p => !drop(p.Name)).Select(p =>
                {
                    ADL2_ApplicationProfiles_PropertyType_Get(ctx, Area, p.Name, out int t);
                    return new Rec { Name = p.Name, Type = t == 3 ? 2 : 5, Value = p.Value };
                }).ToArray();
                step = "création du profil";
                if (ADL2_ApplicationProfiles_Profile_Create(ctx, Area, guid, recs.Length, recs) != 0 || !Same(true, false)) return Back(before, st, step, out detail);
                // Entrée de garde : le profil d'origine reste rattaché, sinon le pilote le vide quand le jeu le quitte.
                step = "entrée de garde";
                if (ADL2_ApplicationProfiles_ProfileApplicationX2_Assign(ctx, guard, guardPath, "", "", Area, app.Value.Profile) != 0 || !Same(true, true)) return Back(before, st, step, out detail);
                step = "rattachement du jeu";
                if (ADL2_ApplicationProfiles_ProfileApplicationX2_Assign(ctx, app.Value.File, app.Value.Path, "", "", Area, guid) != 0 || !Same(true, true)) return Back(before, st, step, out detail);
                var now = Read(ctx, exe);
                if (now.Count != recs.Length || now.Any(p => drop(p.Name)) || now.Any(p => props.FirstOrDefault(o => o.Name == p.Name)?.Value != p.Value))
                    return Back(before, st, "vérification du profil", out detail);
                entry = new Entry { Exe = exe, File = app.Value.File, Path = app.Value.Path, Original = app.Value.Profile, Ours = guid, At = DateTime.Now };
            }
            catch (Exception e) { Log.Error("Profil AMD du jeu", e); return Back(before, st, step, out detail); }
            finally { ADL2_Main_Control_Destroy(ctx); }
            pending.Games.Add(entry);
            pending.Written = Hash(System.IO.File.ReadAllBytes(Blob));
            Store.Save(StatePath, pending);
            Reload();
            detail = !Settings(exe).Keys.Any(drop) ? "copie sans ces réglages rattachée au jeu, prise par le pilote"
                : "copie sans ces réglages rattachée au jeu, pas encore prise par le pilote";
            return true;
        }
    }

    /// <summary>
    /// Mode Latency coupé : chaque jeu libéré retrouve son profil d'origine.
    /// Fichier inchangé depuis AstraHub : remis à l'octet près. Modifié entre-temps dans AMD Software : chaque jeu est
    /// seulement rattaché de nouveau à son profil d'origine, les autres changements sont gardés.
    /// </summary>
    /// <param name="smartOnly">Seulement ce qui a été libéré pour Latency intelligent.</param>
    public static void Restore(bool smartOnly = false)
    {
        lock (Gate)
        {
            if (smartOnly && System.IO.File.Exists(StatePath) && !Store.Load<State>(StatePath).Smart) return;
            RestoreLocked();
        }
    }

    private static void RestoreLocked()
    {
        if (!System.IO.File.Exists(StatePath)) return;
        try
        {
            var st = Store.Load<State>(StatePath);
            string now = System.IO.File.Exists(Blob) ? Hash(System.IO.File.ReadAllBytes(Blob)) : "";
            string games = string.Join(", ", st.Games.Select(g => System.IO.Path.GetFileNameWithoutExtension(g.Exe)));
            if ((st.Written.Length == 0 || now == st.Written) && System.IO.File.Exists(Backup))
            {
                byte[] orig = System.IO.File.ReadAllBytes(Backup);
                System.IO.File.WriteAllBytes(Blob, orig);
                Reload();
                if (Hash(System.IO.File.ReadAllBytes(Blob)) != Hash(orig)) { Log.Info("Profils AMD : remise non vérifiée, nouvel essai au prochain démarrage."); return; }
                Log.Info($"Profils AMD remis à l'identique{(games.Length > 0 ? $" ({games})" : "")}.");
            }
            else
            {
                if (ADL2_Main_Control_Create(Alloc, 1, out var ctx) != 0) return;
                try
                {
                    ADL2_ApplicationProfiles_User_Load(ctx);
                    foreach (var g in st.Games)
                    {
                        int r = ADL2_ApplicationProfiles_ProfileApplicationX2_Assign(ctx, g.File, g.Path, "", "", Area, g.Original);
                        Log.Info($"Profil AMD de {System.IO.Path.GetFileNameWithoutExtension(g.Exe)} : modifié dans AMD Software entre-temps, jeu rattaché de nouveau à son profil d'origine ({(r == 0 ? "fait" : "refusé " + r)}).");
                    }
                }
                finally { ADL2_Main_Control_Destroy(ctx); }
                if (System.IO.File.Exists(Backup)) System.IO.File.Move(Backup, Backup + $".{DateTime.Now:yyyyMMdd-HHmmss}", true);
            }
            Discard();
        }
        catch (Exception e) { Log.Error("Profil AMD du jeu / remise", e); }
    }

    /// <summary>Le pilote relit le fichier des profils.</summary>
    private static void Reload()
    {
        if (ADL2_Main_Control_Create(Alloc, 1, out var ctx) != 0) return;
        try { ADL2_ApplicationProfiles_User_Load(ctx); }
        finally { ADL2_Main_Control_Destroy(ctx); }
    }

    /// <summary>Écart pendant une libération : le fichier d'avant est remis, l'état d'avant aussi.</summary>
    private static bool Back(byte[] before, State? st, string step, out string detail)
    {
        System.IO.File.WriteAllBytes(Blob, before);
        Reload();
        Undo(before, st);
        detail = $"écart à l'étape « {step} » : profils AMD remis comme avant, rien n'a changé";
        Log.Info("Profil AMD du jeu : " + detail);
        return false;
    }

    private static void Undo(byte[] before, State? st)
    {
        if (st == null) Discard();
        else Store.Save(StatePath, new State { Games = st.Games.Where(g => g.Ours.Length > 0).ToList(), Written = Hash(before), Smart = st.Smart });
    }

    private static void Discard()
    {
        try { System.IO.File.Delete(StatePath); System.IO.File.Delete(Backup); } catch { }
    }

    /// <summary>Entrée du jeu dans les profils (nom de l'exécutable, chemin tel qu'enregistré, profil rattaché).</summary>
    private static (string File, string Path, string Profile)? Find(IntPtr ctx, string exe)
    {
        if (ADL2_ApplicationProfiles_Applications_Get(ctx, Area, out int n, out var a) != 0 || a == IntPtr.Zero) return null;
        try
        {
            string file = System.IO.Path.GetFileName(exe), dir = System.IO.Path.GetDirectoryName(exe) ?? "";
            for (int i = 0; i < n && i < 5000; i++)
            {
                var b = a + i * 64;   // 7 pointeurs + 1 entier : 64 octets en x64
                string S(int k) => Marshal.PtrToStringUni(Marshal.ReadIntPtr(b + k * 8)) ?? "";
                string path = S(1);
                if (S(2).Equals(file, StringComparison.OrdinalIgnoreCase)
                    && (path.Length == 0 || dir.StartsWith(path.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)))
                    return (S(2), path, S(6));
            }
            return null;
        }
        finally { Marshal.FreeCoTaskMem(a); }
    }

    /// <summary>Réglages du profil qui s'applique au jeu.</summary>
    private static List<Prop> Read(IntPtr ctx, string exe)
    {
        var list = new List<Prop>();
        if (ADL2_ApplicationProfiles_ProfileOfAnApplicationX2_Search(ctx, System.IO.Path.GetFileName(exe), System.IO.Path.GetDirectoryName(exe) ?? "", "", Area, out var p) != 0 || p == IntPtr.Zero) return list;
        try
        {
            int count = Marshal.ReadInt32(p), off = 4;
            for (int i = 0; i < count && i < 1000; i++)
            {
                var nb = new byte[64];
                Marshal.Copy(p + off, nb, 0, 64);
                int z = Array.IndexOf(nb, (byte)0);
                string name = Encoding.ASCII.GetString(nb, 0, z < 0 ? 64 : z);
                int size = Marshal.ReadInt32(p + off + 68);
                var data = new byte[size];
                Marshal.Copy(p + off + 72, data, 0, size);
                ADL2_ApplicationProfiles_PropertyType_Get(ctx, Area, name, out int t);
                list.Add(new Prop(name, t == 3 && size == 4 ? BitConverter.ToInt32(data).ToString() : Encoding.Unicode.GetString(data).TrimEnd('\0')));
                off += 72 + size;
            }
        }
        finally { Marshal.FreeCoTaskMem(p); }
        return list;
    }

    private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    /// <summary>Profils (GUID) et entrées de jeux du fichier, pour vérifier qu'un appel n'a rien vidé ni effacé.</summary>
    private static Inv Inventory(byte[] b)
    {
        string t = Encoding.Unicode.GetString(b);
        var guids = new SortedSet<string>(Regex.Matches(t, @"\{[0-9a-f\-]{36}\}").Select(m => m.Value));
        var apps = new SortedSet<string>(Regex.Matches(t, @"[\x20-\x7e]{3,}").Select(m => m.Value)
            .Where(s => s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || s.StartsWith("steamappid:") || s.StartsWith("C:\\")));
        return new Inv(b.Length, Hash(b), guids, apps);
    }
}
