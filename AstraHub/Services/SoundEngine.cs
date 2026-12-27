using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using AstraHub.Core;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>Ce que le moteur de son fait réellement sur une sortie, publié par le module dans le moteur audio de Windows.</summary>
/// <param name="Number">Numéro du dernier réglage pris en compte.</param>
/// <param name="AgeMs">Temps écoulé depuis le dernier son passé par le moteur.</param>
/// <param name="Held">Gain du limiteur : 1 = il ne retient rien, 0,5 = il baisse le son de moitié.</param>
public sealed record SoundState(int Rate, int Channels, uint Number, ulong Frames, double AgeMs, float In, float Out, float Held, float Leveling);

/// <summary>Réglage envoyé au moteur pour une sortie.</summary>
/// <param name="BoostDb">Amplificateur, en dB (0 à 12).</param>
/// <param name="Leveling">Volume régulier, de 0 à 1.</param>
public sealed record SoundSettings(double BoostDb, double PreampDb, double Leveling, IReadOnlyList<EqFilter> Filters)
{
    public static readonly SoundSettings Off = new(0, 0, 0, Array.Empty<EqFilter>());
    public bool Neutral => BoostDb == 0 && PreampDb == 0 && Leveling == 0 && Filters.All(f => f.Gain == 0);
}

/// <summary>
/// Moteur de son d'AstraHub : un petit module (tools/son, Assets/son/AstraSon.dll) que Windows charge dans son propre moteur
/// audio, comme ceux de Dolby, DTS ou Realtek (« APO »). Il applique l'égaliseur, l'amplificateur et le limiteur à tout ce
/// que joue le PC, sans pilote, sans sortie virtuelle et sans retard notable (1,5 ms).
///
/// Windows désigne les effets d'une sortie dans HKLM, clé « FxProperties ». AstraHub ajoute le sien à la fin de la chaîne : les
/// effets déjà en place restent. Chaque valeur est notée avant d'être changée, et remise telle quelle au débranchement.
/// </summary>
public static class SoundEngine
{
    public const string ModuleId = "{B3A7F0C2-6E1D-4C58-9A44-7D2E90C1A5F6}";
    public const string RemoveArg = "--son-retirer";
    private const string ModuleFile = "AstraSon.dll", CommonFile = "reglages.bin";
    private const string MapName = @"Global\AstraHub.Son";
    /// <summary>Nom sous lequel le module s'annonce à Windows (GetEffectsList de son.cpp).</summary>
    private static readonly Guid Announced = new("5D0C2B7E-93F4-4B1A-8E60-1F7A3CD84E29");

    // Clés de Windows
    private const string Render = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    private const string AudioKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio", Unsigned = "DisableProtectedAudioDG";
    private const string ClassKey = @"SOFTWARE\Classes\CLSID\" + ModuleId, ApoKey = @"SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\" + ModuleId;
    private const string Fx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}", Modes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b}";
    private const string DefaultMode = "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}";
    private const string NoEffects = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    // Ce qu'AstraHub a trouvé et posé, pour pouvoir tout remettre.
    private const string Notes = @"SOFTWARE\AstraHub\Son";

    private const int StreamSlot = 0, ModeSlot = 1, EndSlot = 2;
    /// <summary>Places possibles dans la chaîne de Windows, de la meilleure à la moins bonne.</summary>
    public enum Place
    {
        /// <summary>Tout à la fin : le son entier du PC, une seule fois.</summary>
        End = EndSlot,
        /// <summary>Juste avant le mélange final.</summary>
        Mode = ModeSlot,
        /// <summary>Sur chaque son avant le mélange : dernier recours.</summary>
        Stream = StreamSlot
    }
    private static string Single(int slot) => $"{Fx},{5 + slot}";
    private static string Chain(int slot) => $"{Fx},{13 + slot}";
    private static string ModesOf(int slot) => $"{Modes},{5 + slot}";

    /// <summary>Registre fictif (contrôles). Null : HKLM.</summary>
    internal static Func<RegistryKey>? TestRoot { get; set; }
    /// <summary>Dossier du module imposé (contrôles).</summary>
    internal static string? TestFolder { get; set; }
    /// <summary>Avec un registre fictif, ce qui tient lieu de relance du son : le vrai service n'est alors jamais touché.</summary>
    internal static Func<bool>? TestRestart { get; set; }
    /// <summary>Nom de l'état lu à la place du vrai (contrôles).</summary>
    internal static string? TestMap { get; set; }
    /// <summary>Temps laissé à Windows pour rouvrir la sortie avant de conclure, en ms.</summary>
    internal static int Patience { get; set; } = 8000;

    private static readonly object Gate = new();

    private static RegistryKey Root() => TestRoot?.Invoke() ?? RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    // ───────────── État ─────────────
    public enum Link
    {
        /// <summary>AstraHub n'agit pas sur cette sortie.</summary>
        None,
        /// <summary>Branché : Windows fait passer le son de cette sortie par AstraHub.</summary>
        Ours,
        /// <summary>Branché, mais Windows ne peut pas le charger (effets coupés, module absent…).</summary>
        Blocked
    }

    /// <summary>« {0.0.0.00000000}.{…} » → « {…} », la clé de la sortie dans le registre. Null si l'identifiant est d'une autre forme.</summary>
    public static string? KeyOf(string? deviceId) =>
        deviceId != null && deviceId.Length >= 38 && deviceId[^38] == '{' && Guid.TryParseExact(deviceId[^38..], "B", out var id) ? id.ToString("B") : null;

    public static Link LinkOf(string? deviceId) => LinkOf(deviceId, out _);

    /// <param name="why">Pourquoi le module branché ne peut pas agir.</param>
    public static Link LinkOf(string? deviceId, out string why)
    {
        why = "";
        if (KeyOf(deviceId) is not { } key) return Link.None;
        try
        {
            using var root = Root();
            using var fx = root.OpenSubKey($@"{Render}\{key}\FxProperties");
            if (fx == null || !Contains(fx, ModuleId)) return Link.None;
            if (fx.GetValue(NoEffects) is int off && off != 0) { why = "Les améliorations audio de Windows sont coupées pour cette sortie."; return Link.Blocked; }
            if (Folder(root) == null) { why = "Le module d'AstraHub a disparu du disque."; return Link.Blocked; }
            if (!UnsignedAllowed(root)) { why = "Windows refuse de nouveau les modules non signés par Microsoft."; return Link.Blocked; }
            return Link.Ours;
        }
        catch (Exception e) { Log.Error("État du moteur de son", e); return Link.None; }
    }

    /// <summary>Equalizer APO est-il réellement branché sur cette sortie ? Être installé ne suffit pas : il ne l'est que sur les sorties cochées à son installation.</summary>
    public static bool HasEqualizerApo(string? deviceId)
    {
        if (KeyOf(deviceId) is not { } key) return false;
        try
        {
            using var root = Root();
            using var fx = root.OpenSubKey($@"{Render}\{key}\FxProperties");
            return fx != null && EqualizerApoIds.Any(id => Contains(fx, id));
        }
        catch { return false; }
    }
    private static readonly string[] EqualizerApoIds = { "{EACD2258-FCAC-4FF4-B36D-419E924A6D79}", "{EC1CC9CE-FAED-4822-828A-82A81A6F018F}" };

    /// <summary>Sorties où AstraHub est branché (identifiants du registre).</summary>
    public static List<string> Plugged()
    {
        var list = new List<string>();
        try
        {
            using var root = Root();
            using var notes = root.OpenSubKey(Notes);
            foreach (string key in notes?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var fx = root.OpenSubKey($@"{Render}\{key}\FxProperties");
                if (fx != null && Contains(fx, ModuleId)) list.Add(key);
            }
        }
        catch (Exception e) { Log.Error("Sorties branchées", e); }
        return list;
    }

    /// <summary>Le module figure dans la chaîne que Windows lit vraiment : dès qu'une chaîne existe, les valeurs simples sont ignorées.</summary>
    private static bool Contains(RegistryKey fx, string id)
    {
        bool chained = Slots.Any(s => fx.GetValue(Chain(s)) is string[] { Length: > 0 });
        return Slots.Any(s => chained
            ? fx.GetValue(Chain(s)) is string[] list && list.Contains(id, StringComparer.OrdinalIgnoreCase)
            : fx.GetValue(Single(s)) is string one && one.Equals(id, StringComparison.OrdinalIgnoreCase));
    }
    private static readonly int[] Slots = { StreamSlot, ModeSlot, EndSlot };

    private static bool UnsignedAllowed(RegistryKey root)
    {
        using var k = root.OpenSubKey(AudioKey);
        return k?.GetValue(Unsigned) is int v && v != 0;
    }

    /// <summary>Vrai si brancher AstraHub demande de changer aussi la règle de Windows sur les modules non signés.</summary>
    public static bool NeedsUnsigned { get { try { using var root = Root(); return !UnsignedAllowed(root); } catch { return true; } } }

    /// <summary>Dossier du module enregistré auprès de Windows, ou null.</summary>
    private static string? Folder(RegistryKey root)
    {
        using var k = root.OpenSubKey(ClassKey + @"\InprocServer32");
        return k?.GetValue("") is string path && File.Exists(path) ? Path.GetDirectoryName(path) : null;
    }

    // ───────────── Brancher, débrancher ─────────────

    /// <summary>
    /// Branche AstraHub sur une sortie. Le son n'y passe qu'après <see cref="RestartAudio"/>. Droits administrateur requis.
    /// <paramref name="place"/> : plus tôt dans la chaîne, pour les sorties qui n'appellent pas les effets de fin de chaîne.
    /// </summary>
    public static (bool Ok, string Message) Plug(string deviceId, Place place = Place.End)
    {
        if (KeyOf(deviceId) is not { } key) return (false, "Cette sortie n'a pas d'identifiant Windows reconnu.");
        lock (Gate)
        {
            try
            {
                using var root = Root();
                Unplug(root, key);   // un branchement précédent est d'abord entièrement défait : jamais deux fois le module
                Register(root);
                using var notes = root.CreateSubKey($@"{Notes}\{key}");
                using var fx = OpenFx(root, key);
                int slot = (int)place;
                bool chained = Slots.Any(s => fx.GetValue(Chain(s)) is string[] { Length: > 0 });
                if (!chained && fx.GetValue(Single(slot)) is string taken && taken.Length > 0)
                {
                    // Place déjà prise par un autre effet : les valeurs simples deviennent des chaînes, où il garde sa place.
                    foreach (int s in Slots)
                        if (fx.GetValue(Single(s)) is string one && one.Length > 0) Put(fx, notes, Chain(s), new[] { one }, RegistryValueKind.MultiString);
                    chained = true;
                }
                if (chained)
                {
                    var before = fx.GetValue(Chain(slot)) as string[] ?? Array.Empty<string>();
                    Put(fx, notes, Chain(slot), before.Append(ModuleId).ToArray(), RegistryValueKind.MultiString);
                }
                else Put(fx, notes, Single(slot), ModuleId, RegistryValueKind.String);
                if (fx.GetValue(ModesOf(slot)) is not string[] modes || modes.Length == 0) Put(fx, notes, ModesOf(slot), new[] { DefaultMode }, RegistryValueKind.MultiString);
                else if (!modes.Contains(DefaultMode, StringComparer.OrdinalIgnoreCase)) Put(fx, notes, ModesOf(slot), modes.Append(DefaultMode).ToArray(), RegistryValueKind.MultiString);
                if (fx.GetValue(NoEffects) is int off && off != 0) Put(fx, notes, NoEffects, 0, RegistryValueKind.DWord);
                Log.Info($"Moteur de son branché sur {key} ({place switch { Place.End => "fin de chaîne", Place.Mode => "avant le mélange final", _ => "sur chaque son" }}, {(chained ? "chaîne" : "place libre")}).");
                return (true, "");
            }
            catch (Exception e)
            {
                Log.Error("Branchement du moteur de son", e);
                try
                {
                    using var root = Root();
                    Unplug(root, key);
                    int left; using (var notes = root.OpenSubKey(Notes)) left = notes?.SubKeyCount ?? 0;
                    if (left == 0) Unregister(root);
                }
                catch (Exception e2) { Log.Error("Annulation du branchement", e2); }
                return (false, e is UnauthorizedAccessException or System.Security.SecurityException ? "Windows a refusé le changement (droits administrateur requis)." : e.Message);
            }
        }
    }

    /// <summary>Débranche une sortie et lui rend ses effets d'origine. La dernière débranchée, le module est retiré de Windows.</summary>
    public static (bool Ok, string Message) Unplug(string deviceId)
    {
        if (KeyOf(deviceId) is not { } key) return (true, "");
        lock (Gate)
        {
            try
            {
                using var root = Root();
                Unplug(root, key);
                int left; using (var notes = root.OpenSubKey(Notes)) left = notes?.SubKeyCount ?? 0;
                if (left == 0) Unregister(root);
                return (true, "");
            }
            catch (Exception e)
            {
                Log.Error("Débranchement du moteur de son", e);
                return (false, e is UnauthorizedAccessException or System.Security.SecurityException ? "Windows a refusé le changement (droits administrateur requis)." : e.Message);
            }
        }
    }

    /// <summary>Débranche tout (désinstallation d'AstraHub). Vrai si quelque chose était branché.</summary>
    public static bool UnplugAll()
    {
        lock (Gate)
        {
            using var root = Root();
            string[] keys;
            using (var notes = root.OpenSubKey(Notes)) { if (notes == null) return false; keys = notes.GetSubKeyNames(); }
            foreach (string key in keys) Unplug(root, key);
            Unregister(root);
            return keys.Length > 0;
        }
    }

    /// <summary>Désinstallation : tout est remis, puis le son redémarre pour que le module quitte la mémoire de Windows.</summary>
    public static int RunRemove()
    {
        try { if (UnplugAll()) RestartAudio(); DeleteFiles(); return 0; }
        catch (Exception e) { Log.Error("Retrait du moteur de son", e); return 1; }
    }

    private static RegistryKey OpenFx(RegistryKey root, string key)
    {
        string path = $@"{Render}\{key}\FxProperties";
        var fx = root.OpenSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.QueryValues | RegistryRights.SetValue);
        if (fx != null) return fx;
        using (var device = root.OpenSubKey($@"{Render}\{key}")) if (device == null) throw new IOException("Windows ne connaît plus cette sortie.");
        // Sortie sans aucun effet : la clé manque, et seul Windows peut la créer. Le droit « restauration » des administrateurs le permet.
        if (TestRoot != null) root.CreateSubKey(path).Dispose();
        else CreateKey(path);
        return root.OpenSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.QueryValues | RegistryRights.SetValue)
            ?? throw new UnauthorizedAccessException("Windows refuse d'ajouter un effet à cette sortie.");
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegCreateKeyExW(UIntPtr key, string path, int reserved, string? cls, int options, int access, IntPtr security, out IntPtr result, out int disposition);
    [DllImport("advapi32.dll")] private static extern int RegCloseKey(IntPtr key);

    private static void CreateKey(string path)
    {
        const int restore = 18;   // SeRestorePrivilege, le temps de créer la clé
        Native.RtlAdjustPrivilege(restore, true, false, out bool had);
        int code = RegCreateKeyExW(0x80000002 /*HKLM*/, path, 0, null, 4 /*REG_OPTION_BACKUP_RESTORE*/, 0x20119 /*lecture, 64 bits*/, IntPtr.Zero, out IntPtr h, out _);
        if (!had) Native.RtlAdjustPrivilege(restore, false, false, out _);
        if (code != 0) throw new UnauthorizedAccessException($"Windows refuse d'ajouter un effet à cette sortie (code {code}).");
        RegCloseKey(h);
    }

    /// <summary>Change une valeur en notant d'abord celle qu'elle remplace (« avant »), puis celle posée (« pose »).</summary>
    private static void Put(RegistryKey fx, RegistryKey notes, string name, object value, RegistryValueKind kind)
    {
        using var before = notes.CreateSubKey("avant");
        using var set = notes.CreateSubKey("pose");
        if (set.GetValue(name) == null)
        {
            if (fx.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is { } old) before.SetValue(name, old, fx.GetValueKind(name));
            else before.DeleteValue(name, false);
        }
        set.SetValue(name, value, kind);
        fx.SetValue(name, value, kind);
    }

    private static void Unplug(RegistryKey root, string key)
    {
        string path = $@"{Notes}\{key}";
        using (var notes = root.OpenSubKey(path))
        {
            if (notes == null) return;
            using var before = notes.OpenSubKey("avant");
            using var set = notes.OpenSubKey("pose");
            using var fx = root.OpenSubKey($@"{Render}\{key}\FxProperties", RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.QueryValues | RegistryRights.SetValue);
            foreach (string name in fx == null || set == null ? Array.Empty<string>() : set.GetValueNames())
            {
                object? now = fx!.GetValue(name), ours = set!.GetValue(name);
                if (now == null) continue;
                if (!Same(now, ours))
                {
                    // Changée depuis par un pilote ou un autre logiciel : son choix reste, seul le module d'AstraHub en est retiré.
                    if (now is string[] list && list.Contains(ModuleId, StringComparer.OrdinalIgnoreCase))
                        fx.SetValue(name, list.Where(x => !x.Equals(ModuleId, StringComparison.OrdinalIgnoreCase)).ToArray(), RegistryValueKind.MultiString);
                    else if (now is string one && one.Equals(ModuleId, StringComparison.OrdinalIgnoreCase)) fx.DeleteValue(name, false);
                    continue;
                }
                if (before?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is { } old) fx.SetValue(name, old, before.GetValueKind(name));
                else fx.DeleteValue(name, false);
            }
        }
        root.DeleteSubKeyTree(path, false);
    }

    private static bool Same(object a, object? b) => a is string[] x && b is string[] y ? x.SequenceEqual(y) : a.Equals(b);

    /// <summary>Déclare le module à Windows (COM et liste des effets audio) et autorise les modules non signés si besoin.</summary>
    private static void Register(RegistryKey root)
    {
        string path = Install();
        using (var k = root.CreateSubKey(ClassKey)) k.SetValue("", "AstraHub Son");
        using (var k = root.CreateSubKey(ClassKey + @"\InprocServer32")) { k.SetValue("", path); k.SetValue("ThreadingModel", "Both"); }
        using (var k = root.CreateSubKey(ApoKey))
        {
            k.SetValue("FriendlyName", "AstraHub Son");
            k.SetValue("Copyright", "AstraHub");
            foreach (var (name, value) in new[] { ("MajorVersion", 1), ("MinorVersion", 0), ("Flags", 15), ("MinInputConnections", 1), ("MaxInputConnections", 1),
                ("MinOutputConnections", 1), ("MaxOutputConnections", 1), ("MaxInstances", -1), ("NumAPOInterfaces", 1) }) k.SetValue(name, value, RegistryValueKind.DWord);
            k.SetValue("APOInterface0", "{FD7F2B29-24D0-4B5C-B177-592C39F9CA10}");   // IAudioProcessingObject
        }
        if (UnsignedAllowed(root)) return;
        using var audio = root.CreateSubKey(AudioKey);
        using var notes = root.CreateSubKey(Notes);
        notes.SetValue(Unsigned, audio.GetValue(Unsigned) is int old ? old : -1, RegistryValueKind.DWord);   // -1 : la valeur n'existait pas
        audio.SetValue(Unsigned, 1, RegistryValueKind.DWord);
    }

    private static void Unregister(RegistryKey root)
    {
        root.DeleteSubKeyTree(ClassKey, false);
        root.DeleteSubKeyTree(ApoKey, false);
        using (var notes = root.OpenSubKey(Notes))
            // La règle de Windows n'est remise que si AstraHub l'avait changée, et si Equalizer APO, qui en a aussi besoin, n'est pas là.
            if (notes?.GetValue(Unsigned) is int old && !HasOther(root))
            {
                using var audio = root.CreateSubKey(AudioKey);
                if (old < 0) audio.DeleteValue(Unsigned, false); else audio.SetValue(Unsigned, old, RegistryValueKind.DWord);
            }
        root.DeleteSubKeyTree(Notes, false);
    }

    private static bool HasOther(RegistryKey root) { using var k = root.OpenSubKey(@"SOFTWARE\EqualizerAPO"); return k != null; }

    /// <summary>Relance le service audio de Windows : le son est coupé une à deux secondes, puis tous les effets sont relus.</summary>
    public static bool RestartAudio()
    {
        if (TestRoot != null) return TestRestart?.Invoke() ?? false;
        // Certains pilotes (Realtek…) ont un service qui s'appuie sur lui : arrêté avant, relancé après.
        var around = ServiceControl.RunningDependents("Audiosrv");
        foreach (string s in around) ServiceControl.Stop(s);
        bool stopped = ServiceControl.Stop("Audiosrv");
        bool started = ServiceControl.Start("Audiosrv");
        foreach (string s in Enumerable.Reverse(around)) if (!ServiceControl.Start(s)) Log.Info("Service non relancé : " + s);
        Log.Info($"Service audio de Windows : arrêt {(stopped ? "fait" : "refusé")}, démarrage {(started ? "fait" : "refusé")}" + (around.Count > 0 ? ", avec " + string.Join(", ", around) : "") + ".");
        return stopped && started;
    }

    /// <summary>
    /// Preuve que le son de cette sortie passe par AstraHub : un son inaudible (-80 dB) y est joué, et le module doit annoncer l'avoir
    /// traité avec ce réglage ou un plus récent. Jusqu'à huit secondes, le temps que Windows rouvre la sortie.
    /// </summary>
    /// <param name="why">En cas d'échec, ce que Windows a fait du module, pour savoir où chercher.</param>
    public static bool Proof(string deviceId, uint number, out string why)
    {
        const int enough = 3000;   // l'effet est créé à l'ouverture et tourne dès le premier son : au bout de trois secondes, il ne viendra plus
        using var monitor = new Monitor();
        Audio.Whisper? sound = null;
        SoundState? last = null;
        int code = 0;
        why = "";
        try
        {
            long now = Environment.TickCount64, end = now + Patience, since = 0, retry = 0;
            for (; now < end && !(sound != null && now - since > enough); Thread.Sleep(40), now = Environment.TickCount64)
            {
                if (sound != null && !sound.Feed()) { sound.Dispose(); sound = null; retry = now + 200; }
                if (sound == null && now >= retry)
                {
                    sound = new Audio.Whisper(deviceId);
                    code = sound.Code;
                    since = now;
                    if (!sound.Playing) { sound.Dispose(); sound = null; retry = now + 300; }
                }
                if (monitor.Read(deviceId) is not { AgeMs: < 400 } s) continue;
                last = s;
                if (Reached(s.Number, number)) return true;
            }
            var effects = sound?.Effects();
            why = last != null ? "le son y passe, mais le réglage n'arrive pas"
                : sound == null ? $"la sortie ne s'ouvre plus (code {code:X8})"
                : Loaded() switch { false => "Windows n'a pas chargé le module", true => "Windows a chargé le module, mais aucun son n'y passe", null => "aucun son n'y passe" };
            Log.Info($"Moteur de son : {why}{(last != null ? $" (n° {last.Number}, attendu : {number} à {Volatile.Read(ref _number)})" : "")}. Effets annoncés par Windows : {(effects == null ? "inconnus" : effects.Count == 0 ? "aucun" : string.Join(", ", effects.Select(e => e == Announced ? "AstraHub" : e.ToString())))}.");
            return false;
        }
        finally { sound?.Dispose(); }
    }

    /// <summary>Le réglage vu par le module est-il celui-là, ou un autre envoyé depuis (curseur déplacé, thème renvoyé à toutes les sorties) ?</summary>
    private static bool Reached(uint seen, uint number) => number == 0 || seen - number <= Volatile.Read(ref _number) - number;

    /// <summary>Le moteur audio de Windows a-t-il le module en mémoire ? Null : impossible à savoir.</summary>
    private static bool? Loaded()
    {
        try
        {
            using var root = Root();
            if (Folder(root) is not { } folder || FileUse.Pids(Path.Combine(folder, ModuleFile)) is not { } pids) return null;
            var hosts = System.Diagnostics.Process.GetProcessesByName("audiodg");
            try { return hosts.Any(h => pids.Contains(h.Id)); }
            finally { foreach (var h in hosts) h.Dispose(); }
        }
        catch (Exception e) { Log.Error("Module de son en mémoire", e); return null; }
    }

    // ───────────── Module et réglages ─────────────
    private static string BaseFolder => TestFolder ?? Shield.WorkDir("son") ?? throw new UnauthorizedAccessException("Droits administrateur requis.");
    private static string ReadFolder => TestFolder ?? Path.Combine(Shield.DataRoot, "son");

    private static byte[] Module()
    {
        using var s = typeof(SoundEngine).Assembly.GetManifestResourceStream("AstraHub.son." + ModuleFile) ?? throw new FileNotFoundException("Module de son absent d'AstraHub.");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>
    /// Copie le module dans un dossier que seuls les administrateurs peuvent modifier. Le nom du dossier vient de son contenu : une
    /// mise à jour n'essaie jamais de remplacer le fichier que Windows tient ouvert.
    /// </summary>
    private static string Install()
    {
        byte[] want = Module(), hash = SHA256.HashData(want);
        string root = BaseFolder, dir = Path.Combine(root, Convert.ToHexString(hash)[..12]), path = Path.Combine(dir, ModuleFile);
        Directory.CreateDirectory(dir);
        if (!File.Exists(path) || !SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(hash)) { File.Delete(path); File.WriteAllBytes(path, want); }
        foreach (string other in Directory.GetDirectories(root).Where(d => !d.Equals(dir, StringComparison.OrdinalIgnoreCase)))
        {
            foreach (string f in Directory.GetFiles(other, "*.bin")) { string to = Path.Combine(dir, Path.GetFileName(f)); if (!File.Exists(to)) { File.Copy(f, to); Open(to); } }
            try { File.Delete(Path.Combine(other, ModuleFile)); Directory.Delete(other, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // encore chargé par Windows : retiré la prochaine fois
        }
        return path;
    }

    /// <summary>Après une mise à jour d'AstraHub : la nouvelle version du module prend la place de l'ancienne au prochain démarrage du son.</summary>
    public static void Refresh()
    {
        if (!Admin.IsElevated && TestRoot == null) return;
        lock (Gate)
        {
            try
            {
                using var root = Root();
                using (var notes = root.OpenSubKey(Notes)) if (notes?.SubKeyCount is null or 0) return;
                Register(root);
            }
            catch (Exception e) { Log.Error("Mise à jour du module de son", e); }
        }
    }

    private static void DeleteFiles()
    {
        string dir = Path.Combine(Shield.DataRoot, "son");
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Module de son encore chargé par Windows : son dossier reste jusqu'au redémarrage."); }
    }

    /// <summary>Le module et son dossier sont réservés aux administrateurs, mais ces quelques nombres, vérifiés un par un par le
    /// module, restent modifiables par tous : AstraHub sans droits administrateur garde ainsi ses curseurs.</summary>
    private static void Open(string file)
    {
        var info = new FileInfo(file);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Write | FileSystemRights.Read, AccessControlType.Allow));
        info.SetAccessControl(acl);
    }

    private static uint _number = (uint)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond);

    /// <summary>Envoie un réglage à une sortie branchée : pris en compte tout de suite, sans couper le son. Rend son numéro, ou 0.</summary>
    public static uint Write(string key, SoundSettings settings)
    {
        lock (Gate)
        {
            uint number = ++_number == 0 ? ++_number : _number;
            byte[] data = Encode(settings, number);
            bool done = false;
            try
            {
                foreach (string dir in Directory.Exists(ReadFolder) ? Directory.GetDirectories(ReadFolder) : Array.Empty<string>())
                    if (File.Exists(Path.Combine(dir, ModuleFile)))
                    {
                        // Le fichier commun sert si Windows ne dit pas au module sur quelle sortie il se trouve.
                        done |= Save(Path.Combine(dir, key + ".bin"), data);
                        Save(Path.Combine(dir, CommonFile), data);
                    }
            }
            catch (Exception e) { Log.Error("Réglage du moteur de son", e); }
            return done ? number : 0;
        }
    }

    private static bool Save(string path, byte[] data)
    {
        try
        {
            if (File.Exists(path))
            {
                // D'un seul bloc et sur place : le module lit toujours un réglage entier (une somme de contrôle le garantit).
                using var f = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 0);
                if (f.Length == data.Length) { f.Write(data); return true; }
                f.SetLength(0);
                f.Write(data);
                return true;
            }
            File.WriteAllBytes(path, data);
            Open(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Réglage de son non écrit : " + e.Message); return false; }
    }

    internal const int SettingsSize = 428, MaxFilters = 24;

    /// <summary>Forme binaire attendue par le module (structure « Reglages » de tools/son/moteur.h).</summary>
    internal static byte[] Encode(SoundSettings s, uint number)
    {
        var b = new byte[SettingsSize];
        var filters = s.Filters.Where(f => f.Gain != 0).Take(MaxFilters).Select(f => f.Centered()).ToArray();
        void U(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
        void F(int at, double v, double min, double max) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at), (float)Math.Clamp(double.IsFinite(v) ? v : 0, min, max));
        U(0, 0x4E4F5341); U(4, 1); U(8, SettingsSize); U(12, number);
        U(16, s.Neutral ? 0u : 1u);
        F(20, s.BoostDb, 0, 12); F(24, s.PreampDb, -40, 6); F(28, s.Leveling, 0, 1); F(32, -0.5, -12, 0);
        U(36, (uint)filters.Length);
        for (int i = 0; i < filters.Length; i++)
        {
            int at = 40 + i * 16;
            U(at, filters[i].Type switch { "LSC" => 1u, "HSC" => 2u, _ => 0u });
            F(at + 4, filters[i].Freq, 10, 24000); F(at + 8, filters[i].Gain, -30, 30); F(at + 12, filters[i].Q, 0.1, 20);
        }
        uint sum = 2166136261;
        for (int i = 0; i < SettingsSize - 4; i++) sum = (sum ^ b[i]) * 16777619;
        U(SettingsSize - 4, sum);
        return b;
    }

    // ───────────── Ce que fait le moteur, en direct ─────────────

    /// <summary>Lecture de l'état publié par le module. Gardée ouverte le temps d'un affichage, puis libérée.</summary>
    public sealed class Monitor : IDisposable
    {
        private MemoryMappedFile? _map;
        private MemoryMappedViewAccessor? _view;
        private long _retry;
        private readonly string _name;
        public Monitor(string? name = null) => _name = name ?? TestMap ?? MapName;

        /// <summary>Null : le moteur ne tourne pas sur cette sortie en ce moment (Windows l'arrête quand rien ne joue).</summary>
        public SoundState? Read(string? deviceId)
        {
            if (deviceId == null || !Open()) return null;
            var v = _view!;
            if (v.ReadUInt32(0) != 0x4E4F5341) return null;
            SoundState? best = null;
            long now = Environment.TickCount64;
            for (int i = 0, n = Math.Min(16, v.ReadInt32(8)); i < n; i++)
            {
                long at = 16 + i * 240;
                if (v.ReadUInt32(at) != 1) continue;
                var name = new char[96];
                v.ReadArray(at + 48, name, 0, 96);
                string id = new string(name).TrimEnd('\0');
                int end = id.IndexOf('\0');
                if (end >= 0) id = id[..end];
                if (id.Length > 0 && !id.Equals(deviceId, StringComparison.OrdinalIgnoreCase)) continue;
                var s = new SoundState(v.ReadInt32(at + 4), v.ReadInt32(at + 8), v.ReadUInt32(at + 12), v.ReadUInt64(at + 16),
                    Math.Max(0, now - (long)v.ReadUInt64(at + 24)), v.ReadSingle(at + 32), v.ReadSingle(at + 36), v.ReadSingle(at + 40), v.ReadSingle(at + 44));
                if (best == null || s.AgeMs < best.AgeMs) best = s;
            }
            return best;
        }

        private bool Open()
        {
            if (_view != null) return true;
            if (Environment.TickCount64 < _retry) return false;
            try
            {
                _map = MemoryMappedFile.OpenExisting(_name, MemoryMappedFileRights.Read);
                _view = _map.CreateViewAccessor(0, 16 + 16 * 240, MemoryMappedFileAccess.Read);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _map?.Dispose(); _map = null;
                _retry = Environment.TickCount64 + 500;
                return false;
            }
        }

        public void Dispose() { _view?.Dispose(); _map?.Dispose(); _view = null; _map = null; }
    }
}
