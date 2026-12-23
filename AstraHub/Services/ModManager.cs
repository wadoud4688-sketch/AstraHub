using System.IO.Compression;
using System.Text.Json.Serialization;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

public class ModEntry : Observable
{
    private bool _enabled;
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    /// <summary>Sous-dossier du jeu où copier le mod (vide = racine du jeu).</summary>
    public string TargetSubDir { get; set; } = "";
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public int FileCount { get; set; }
    public long SizeBytes { get; set; }

    [JsonIgnore]
    public string Info => Fmt.Agree(FileCount, $"{FileCount} fichier(s)") + $" · {Fmt.Bytes(SizeBytes)} · cible : {(TargetSubDir.Length == 0 ? "racine du jeu" : TargetSubDir)}";
}

public class DeployedFile
{
    public string RelPath { get; set; } = "";
    public string ModId { get; set; } = "";
    /// <summary>Vrai si un fichier d'origine du jeu existait à cet endroit (il est alors dans la sauvegarde).</summary>
    public bool HadOriginal { get; set; }
}

public sealed record ModProfile(string Name, List<string> Active)
{
    public override string ToString() => $"{Name}   ·   " + Fmt.Agree(Active.Count, $"{Active.Count} mod(s) actif(s)");
}

internal sealed record ModConflict(string Path, List<ModEntry> Owners)
{
    public ModEntry Winner => Owners[^1];
}

public class ModState
{
    public List<ModProfile> Profiles { get; set; } = new();
    public List<ModProfile> History { get; set; } = new();
    public List<ModEntry> Mods { get; set; } = new();
    public List<DeployedFile> Deployed { get; set; } = new();
    public List<string> CreatedDirs { get; set; } = new();
    /// <summary>Copie ou retrait commencé et jamais terminé : le jeu contient un mélange de fichiers.</summary>
    public bool Interrupted { get; set; }
}

/// <summary>
/// Gestionnaire de mods d'un jeu. Les mods sont stockés à part (%LOCALAPPDATA%\AstraHub\mods\&lt;jeu&gt;\store)
/// puis copiés dans le dossier du jeu à l'activation. Tout fichier d'origine écrasé est d'abord sauvegardé
/// (…\backup) et remis en place à la désactivation : le jeu revient exactement à son état d'origine.
/// </summary>
public class ModManager
{
    public Game Game { get; }
    public ModState State { get; }

    private string Root { get; }
    private string StateFile => Path.Combine(Root, "mods.json");
    private string StoreDir(ModEntry m) => Path.Combine(Root, "store", m.Id);
    private string BackupDir => Path.Combine(Root, "backup");
    private string GameDir => Game.InstallDir;

    public ModManager(Game game) : this(game, AppPaths.Mods) { }

    internal ModManager(Game game, string mods)
    {
        Root = Path.Combine(mods, game.Id);
        Game = game;
        State = Store.ReadJournal<ModState>(StateFile);
    }

    private void SaveState() => Store.SaveJournal(StateFile, State);

    public int BackupCount => Directory.Exists(BackupDir) ? Directory.EnumerateFiles(BackupDir, "*", SearchOption.AllDirectories).Count() : 0;

    // ───────────── Ajout ─────────────
    public static bool ZipHasSingleRoot(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var roots = zip.Entries.Where(e => !e.FullName.EndsWith('/'))
            .Select(e => e.FullName.Replace('\\', '/')).Select(n => n.Contains('/') ? n[..n.IndexOf('/')] : "")
            .Distinct().ToList();
        return roots.Count == 1 && roots[0].Length > 0;
    }

    public ModEntry AddFromZip(string zipPath, string name, string targetSubDir, bool stripRoot)
    {
        var mod = new ModEntry { Name = name, TargetSubDir = CleanSubDir(targetSubDir) };
        string store = StoreDir(mod);
        Directory.CreateDirectory(store);
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            string storeRoot = Path.GetFullPath(store) + Path.DirectorySeparatorChar;
            foreach (var entry in zip.Entries)
            {
                string rel = entry.FullName.Replace('\\', '/');
                if (rel.EndsWith('/') || entry.Name.Length == 0) continue;
                if (stripRoot && rel.Contains('/')) rel = rel[(rel.IndexOf('/') + 1)..];
                string dest = Path.GetFullPath(Path.Combine(store, rel));
                if (!dest.StartsWith(storeRoot, StringComparison.OrdinalIgnoreCase)) continue; // protection « zip slip »
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
            }
            return Register(mod);
        }
        catch
        {
            TryDeleteDir(store);
            throw;
        }
    }

    public ModEntry AddFromFolder(string folder, string name, string targetSubDir)
    {
        var mod = new ModEntry { Name = name, TargetSubDir = CleanSubDir(targetSubDir) };
        string store = StoreDir(mod);
        try
        {
            foreach (string src in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                string dest = Path.Combine(store, Path.GetRelativePath(folder, src));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(src, dest, true);
            }
            return Register(mod);
        }
        catch
        {
            TryDeleteDir(store);
            throw;
        }
    }

    private ModEntry Register(ModEntry mod)
    {
        var files = Directory.Exists(StoreDir(mod)) ? Directory.GetFiles(StoreDir(mod), "*", SearchOption.AllDirectories) : Array.Empty<string>();
        if (files.Length == 0) { TryDeleteDir(StoreDir(mod)); throw new InvalidOperationException("Le mod ne contient aucun fichier."); }
        mod.FileCount = files.Length;
        mod.SizeBytes = files.Sum(f => new FileInfo(f).Length);
        State.Mods.Add(mod);
        try { SaveState(); } catch { State.Mods.Remove(mod); throw; }
        return mod;
    }

    private static string CleanSubDir(string sub)
    {
        sub = (sub ?? "").Trim().Replace('/', '\\').Trim('\\');
        if (sub.Length == 0) return "";
        if (Path.IsPathRooted(sub) || sub.Split('\\').Any(p => p == ".." || p == "."))
            throw new InvalidOperationException("Le sous-dossier cible doit être un chemin relatif au dossier du jeu.");
        return sub;
    }

    public List<string> ListFiles(ModEntry mod)
    {
        string store = StoreDir(mod);
        if (!Directory.Exists(store)) return new();
        return Directory.EnumerateFiles(store, "*", SearchOption.AllDirectories)
            .Select(f => Path.Combine(mod.TargetSubDir, Path.GetRelativePath(store, f))).OrderBy(f => f).ToList();
    }

    internal List<ModConflict> Conflicts(IEnumerable<ModEntry> ordered)
    {
        var first = new Dictionary<string, ModEntry>(StringComparer.OrdinalIgnoreCase);
        var shared = new Dictionary<string, ModConflict>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in ordered)
        {
            var files = ListFiles(mod);
            if (files.Count == 0) throw new IOException($"Fichiers introuvables pour « {mod.Name} ».");
            foreach (var path in files)
            {
                string destination = Path.GetRelativePath(GameDir, Path.GetFullPath(Path.Combine(GameDir, path)));
                if (first.TryAdd(destination, mod)) continue;
                if (!shared.TryGetValue(destination, out var item))
                    shared[destination] = item = new ModConflict(destination, new List<ModEntry> { first[destination] });
                item.Owners.Add(mod);
            }
        }
        return shared.Values.OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal void SaveProfile(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 60 || State.Profiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Choisissez un nom unique de 1 à 60 caractères.");
        var profile = new ModProfile(name, State.Mods.Where(m => m.Enabled).Select(m => m.Id).ToList());
        State.Profiles.Add(profile);
        try { SaveState(); }
        catch { State.Profiles.Remove(profile); throw; }
    }

    internal void DeleteProfile(ModProfile profile)
    {
        if (!State.Profiles.Remove(profile)) return;
        try { SaveState(); }
        catch { State.Profiles.Add(profile); throw; }
    }

    internal List<ModEntry> Resolve(ModProfile profile)
    {
        var installed = State.Mods.ToDictionary(m => m.Id);
        return profile.Active.Select(id => installed.TryGetValue(id, out var mod) ? mod :
            throw new InvalidOperationException("Ce profil contient un mod supprimé. Aucun changement appliqué.")).ToList();
    }

    // Vérification en lecture seule avant de modifier la liste active ou le journal.
    // Un fichier absent, d’origine ou à moitié copié vient d’une opération interrompue : le retirer ne perd rien.
    private void CheckDeployment()
    {
        var deployed = State.Deployed.ToDictionary(d => d.RelPath, StringComparer.OrdinalIgnoreCase);
        if (deployed.Count == 0) return;
        // Après un retrait interrompu, un propriétaire peut déjà être désactivé.
        foreach (var mod in State.Mods)
        {
            string directory = StoreDir(mod);
            if (!Directory.Exists(directory)) continue;
            foreach (string source in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                string path = Path.Combine(mod.TargetSubDir, Path.GetRelativePath(directory, source));
                if (!deployed.TryGetValue(path, out var item) || item.ModId != mod.Id) continue;
                string target = Path.Combine(GameDir, path);
                string backup = Path.Combine(BackupDir, path);
                if (item.HadOriginal && !File.Exists(backup))
                    throw new IOException($"Sauvegarde originale introuvable pour « {path} ». Aucun changement.");
                if (File.Exists(target) || Directory.Exists(target))
                {
                    using var installed = File.OpenRead(target);
                    if (!Recovery.IsCopyOf(installed, source) && !(item.HadOriginal && Recovery.IsCopyOf(installed, backup)))
                        throw new IOException($"« {path} » a été modifié dans le jeu. Conservez votre copie et rétablissez le fichier du mod avant de poursuivre.");
                }
                deployed.Remove(path);
            }
        }
        if (deployed.Count > 0) throw new IOException("Certains fichiers déployés sont introuvables dans les mods. Aucun changement.");
    }

    private void Remember(string action)
    {
        var ids = State.Mods.Where(m => m.Enabled).Select(m => m.Id).ToList();
        var snapshot = new ModProfile($"{DateTime.Now:dd/MM HH:mm:ss} · Avant {action}", ids);
        State.History = State.History.Prepend(snapshot).Take(20).ToList();
    }

    internal string ApplyProfile(ModProfile profile)
    {
        EnsureGameDir();
        var active = Resolve(profile);
        return Change(active.Concat(State.Mods.Except(active)).ToList(), active, "chargement du profil");
    }

    private string Change(List<ModEntry> order, List<ModEntry> active, string action)
    {
        EnsureGameDir();
        if (active.Distinct().Count() != active.Count || active.Any(m => !Directory.Exists(StoreDir(m)) || ListFiles(m).Count != m.FileCount))
            throw new IOException("Un mod du profil est incomplet. Aucun changement appliqué.");
        CheckDeployment();
        var previous = State.Mods;
        var history = State.History;
        var enabled = previous.Where(m => m.Enabled).ToHashSet();
        if (!previous.Where(m => m.Enabled).SequenceEqual(active)) Remember(action);
        State.Mods = order;
        var wanted = active.ToHashSet();
        foreach (var mod in previous) mod.Enabled = wanted.Contains(mod);
        try { return Redeploy(); }
        catch
        {
            State.Mods = previous;
            State.History = history;
            foreach (var mod in previous) mod.Enabled = enabled.Contains(mod);
            try { Redeploy(); } catch (Exception ex) { Log.Error("Rétablissement du profil de mods", ex); }
            throw;
        }
    }

    // ───────────── Actions ─────────────
    public string SetEnabled(ModEntry mod, bool enabled)
    {
        if (!State.Mods.Contains(mod) || mod.Enabled == enabled) return "";
        var active = State.Mods.Where(m => m == mod ? enabled : m.Enabled).ToList();
        return Change(State.Mods, active, (enabled ? "activation de " : "désactivation de ") + mod.Name);
    }

    public string Move(ModEntry mod, int delta)
    {
        int i = State.Mods.IndexOf(mod), j = i + delta;
        if (i < 0 || j < 0 || j >= State.Mods.Count) return "";
        var order = State.Mods.ToList();
        order.RemoveAt(i);
        order.Insert(j, mod);
        var active = order.Where(m => m.Enabled).ToList();
        if (!active.SequenceEqual(State.Mods.Where(m => m.Enabled)))
            return Change(order, active, "changement de priorité");
        var previous = State.Mods;
        State.Mods = order;
        try { SaveState(); }
        catch { State.Mods = previous; throw; }
        return "";
    }

    public void Remove(ModEntry mod)
    {
        if (!State.Mods.Contains(mod)) return;
        if (mod.Enabled) SetEnabled(mod, false);
        if (State.Deployed.Any(d => d.ModId == mod.Id)) throw new IOException("Terminez d’abord la restauration.");
        int index = State.Mods.IndexOf(mod);
        State.Mods.RemoveAt(index);
        try { SaveState(); }
        catch { State.Mods.Insert(index, mod); throw; }
        TryDeleteDir(StoreDir(mod));
    }

    /// <summary>Termine une copie coupée par un arrêt du PC ou d’AstraHub.</summary>
    public string Resume()
    {
        EnsureGameDir();
        CheckDeployment();
        return Redeploy();
    }

    /// <summary>Désactive tous les mods et remet tous les fichiers d'origine.</summary>
    public string RestoreOriginal()
    {
        EnsureGameDir();
        CheckDeployment();
        if (State.Mods.Any(m => m.Enabled)) Remember("restauration du jeu");
        int restored = Undeploy();
        foreach (var m in State.Mods) m.Enabled = false;
        SaveState();
        return Fmt.Agree(restored, $"État d'origine restauré ({restored} fichier(s) d'origine remis en place).");
    }

    /// <summary>Retire tout ce qui est déployé puis recopie les mods actifs, dans l'ordre de la liste (le dernier l'emporte).</summary>
    public string Redeploy()
    {
        EnsureGameDir();
        Undeploy(thenCopy: State.Mods.Any(m => m.Enabled));

        // Phase 1 : plan + sauvegarde des originaux, enregistrés AVANT toute copie.
        var plan = new Dictionary<string, (DeployedFile info, string source)>(StringComparer.OrdinalIgnoreCase);
        string gameRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(GameDir)) + Path.DirectorySeparatorChar;
        foreach (var mod in State.Mods.Where(m => m.Enabled))
        {
            string store = StoreDir(mod);
            if (!Directory.Exists(store)) continue;
            foreach (string src in Directory.EnumerateFiles(store, "*", SearchOption.AllDirectories))
            {
                string rel = Path.Combine(mod.TargetSubDir, Path.GetRelativePath(store, src));
                string dest = Path.GetFullPath(Path.Combine(GameDir, rel));
                if (!dest.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase)) continue;
                if (plan.TryGetValue(rel, out var existing)) { existing.info.ModId = mod.Id; plan[rel] = (existing.info, src); continue; }
                bool hadOriginal = File.Exists(dest);
                if (hadOriginal)
                {
                    string backup = Path.Combine(BackupDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    // Undeploy a validé le retrait précédent. Une copie résiduelle peut être périmée.
                    Recovery.CopyDurable(dest, backup);
                }
                plan[rel] = (new DeployedFile { RelPath = rel, ModId = mod.Id, HadOriginal = hadOriginal }, src);
            }
        }
        State.Deployed = plan.Values.Select(v => v.info).ToList();
        // Dossiers à créer et copie en cours : inscrits au journal avant de toucher au jeu.
        foreach (string rel in plan.Keys) TrackMissingDirs(Path.GetDirectoryName(Path.Combine(GameDir, rel))!);
        State.Interrupted = plan.Count > 0;
        SaveState();

        // Phase 2 : copie.
        try
        {
            foreach (var (rel, (info, src)) in plan)
            {
                string dest = Path.Combine(GameDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (File.Exists(dest)) File.SetAttributes(dest, FileAttributes.Normal);
                Recovery.Copy(src, dest);
            }
            State.Interrupted = false;
        }
        catch
        {
            Undeploy();   // jamais d'état à moitié appliqué
            throw;
        }
        finally { SaveState(); }

        int overwritten = State.Deployed.Count(d => d.HadOriginal);
        return State.Deployed.Count == 0
            ? "Aucun mod actif : le jeu est dans son état d'origine."
            : Fmt.Agree(State.Deployed.Count, $"{State.Deployed.Count} fichier(s) déployé(s), dont {overwritten} remplaçant un fichier d'origine (sauvegardé).");
    }

    /// <summary>Supprime les fichiers déployés et remet les originaux. Retourne le nombre d'originaux restaurés.</summary>
    private int Undeploy(bool thenCopy = false)
    {
        State.Interrupted = thenCopy || State.Deployed.Count > 0;
        SaveState(); // Confirmer le journal avant de toucher au jeu.
        var completed = new List<string>();
        int restored = 0;
        var remaining = new List<DeployedFile>();
        foreach (var d in State.Deployed)
        {
            try
            {
                string dest = Path.Combine(GameDir, d.RelPath);
                string backup = Path.Combine(BackupDir, d.RelPath);
                Recovery.RestoreFile(dest, backup, d.HadOriginal);
                if (d.HadOriginal) { completed.Add(backup); restored++; }
            }
            catch (Exception e)
            {
                Log.Error("Retrait de " + d.RelPath, e);
                remaining.Add(d);   // on réessaiera ; la sauvegarde est conservée
            }
        }
        State.Deployed = remaining;

        // Dossiers créés par les mods : retirés s'ils sont vides (du plus profond au moins profond).
        var keptDirs = new List<string>();
        foreach (string dir in State.CreatedDirs.OrderByDescending(d => d.Length))
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                else if (Directory.Exists(dir)) keptDirs.Add(dir);
            }
            catch { keptDirs.Add(dir); }
        }
        State.CreatedDirs = keptDirs;
        State.Interrupted = thenCopy || remaining.Count > 0;
        SaveState();
        foreach (string file in completed)
            try { File.Delete(file); } catch (Exception e) { Log.Error("Nettoyage des originaux", e); }
        CleanEmptyDirs(BackupDir);
        if (remaining.Count > 0)
            throw new IOException((remaining.Count == 1 ? "1 fichier n'a pas pu être retiré" : $"{remaining.Count} fichiers n'ont pas pu être retirés") + " (jeu en cours ou droits insuffisants). Fermez le jeu puis réessayez.");
        return restored;
    }

    private void TrackMissingDirs(string dir)
    {
        for (string? current = dir; current != null && !Directory.Exists(current); current = Path.GetDirectoryName(current))
            if (!State.CreatedDirs.Contains(current, StringComparer.OrdinalIgnoreCase)) State.CreatedDirs.Add(current);
    }

    private void EnsureGameDir()
    {
        if (string.IsNullOrEmpty(GameDir) || !Directory.Exists(GameDir))
            throw new InvalidOperationException("Dossier du jeu introuvable.");
        if (!ProcessUtil.IsSafeGameDir(GameDir))
            throw new InvalidOperationException("Ce jeu se trouve dans un dossier partagé (Windows, Program Files, Bureau…) : les mods y sont désactivés par sécurité.");
        if (Game.IsRunning)
            throw new InvalidOperationException("Fermez le jeu avant de modifier ses mods.");
    }

    private static void CleanEmptyDirs(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        }
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception e) { Log.Error("Suppression de " + dir, e); }
    }
}
