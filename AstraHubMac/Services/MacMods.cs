using System.IO.Compression;

namespace AstraHubMac.Services;

public class ModEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    /// <summary>Sous-dossier du jeu où copier le mod (vide : dossier du jeu).</summary>
    public string Target { get; set; } = "";
    public int Files { get; set; }
    public long Bytes { get; set; }
}

public class ModFile { public string Rel { get; set; } = ""; public string Mod { get; set; } = ""; public bool HadOriginal { get; set; } }
public class ModState { public List<ModEntry> Mods { get; set; } = new(); public List<ModFile> Deployed { get; set; } = new(); }

/// <summary>
/// Mods d'un jeu, comme sur Windows : chaque mod est rangé à part, copié dans le jeu à l'activation ; tout fichier d'origine
/// remplacé est d'abord gardé et remis à la désactivation. Sur Mac, modifier l'intérieur d'une application .app peut casser
/// sa signature : si le jeu refuse alors de s'ouvrir, désactiver le mod le remet exactement comme avant.
/// </summary>
public class MacMods
{
    public Game Game { get; }
    public ModState State { get; }
    private string Root => Path.Combine(AppPaths.Mods, Game.Id);
    private string StateFile => Path.Combine(Root, "mods.json");
    private string StoreDir(ModEntry m) => Path.Combine(Root, "store", m.Id);
    private string Backup => Path.Combine(Root, "backup");
    /// <summary>Dossier du jeu ; pour une application .app, l'intérieur de son paquet.</summary>
    public string GameDir => Game.InstallDir;

    public MacMods(Game game) { Game = game; State = Store.Load<ModState>(StateFile); }
    private void Save() => Store.Save(StateFile, State);

    private static string Clean(string sub)
    {
        sub = (sub ?? "").Trim().Replace('\\', '/').Trim('/');
        if (sub.Split('/').Any(p => p == ".." || p == ".") || Path.IsPathRooted(sub)) throw new InvalidOperationException("Le sous-dossier doit être un chemin à l'intérieur du jeu.");
        return sub;
    }

    public ModEntry AddZip(string zip, string name, string target)
    {
        var mod = new ModEntry { Name = name, Target = Clean(target) };
        string store = StoreDir(mod), root = Path.GetFullPath(store) + "/";
        Directory.CreateDirectory(store);
        using (var archive = ZipFile.OpenRead(zip))
        {
            var files = archive.Entries.Where(e => !e.FullName.EndsWith('/') && e.Name.Length > 0 && !e.FullName.StartsWith("__MACOSX/")).ToList();
            var tops = files.Select(e => e.FullName.Replace('\\', '/')).Select(n => n.Contains('/') ? n[..n.IndexOf('/')] : "").Distinct().ToList();
            bool strip = tops.Count == 1 && tops[0].Length > 0;   // un seul dossier racine dans l'archive : son contenu est le mod
            foreach (var e in files)
            {
                string rel = e.FullName.Replace('\\', '/');
                if (strip) rel = rel[(rel.IndexOf('/') + 1)..];
                string dest = Path.GetFullPath(Path.Combine(store, rel));
                if (!dest.StartsWith(root, StringComparison.Ordinal)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
            }
        }
        return Register(mod);
    }

    public ModEntry AddFolder(string folder, string name, string target)
    {
        var mod = new ModEntry { Name = name, Target = Clean(target) };
        foreach (string src in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(StoreDir(mod), Path.GetRelativePath(folder, src));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(src, dest, true);
        }
        return Register(mod);
    }

    private ModEntry Register(ModEntry mod)
    {
        var files = Directory.Exists(StoreDir(mod)) ? Directory.GetFiles(StoreDir(mod), "*", SearchOption.AllDirectories) : Array.Empty<string>();
        if (files.Length == 0) throw new InvalidOperationException("Le mod ne contient aucun fichier.");
        mod.Files = files.Length;
        mod.Bytes = files.Sum(f => new FileInfo(f).Length);
        State.Mods.Add(mod);
        Save();
        return mod;
    }

    /// <summary>Copie le mod dans le jeu ; un fichier d'origine remplacé est gardé d'abord.</summary>
    public void Enable(ModEntry mod)
    {
        if (mod.Enabled) return;
        string store = StoreDir(mod);
        foreach (string src in Directory.EnumerateFiles(store, "*", SearchOption.AllDirectories))
        {
            string rel = Path.Combine(mod.Target, Path.GetRelativePath(store, src)).Replace('\\', '/');
            string dest = Path.Combine(GameDir, rel);
            bool had = File.Exists(dest) && !State.Deployed.Any(d => d.Rel == rel);
            if (had)
            {
                string keep = Path.Combine(Backup, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(keep)!);
                if (!File.Exists(keep)) File.Copy(dest, keep);
            }
            State.Deployed.RemoveAll(d => d.Rel == rel);
            State.Deployed.Add(new ModFile { Rel = rel, Mod = mod.Id, HadOriginal = had || File.Exists(Path.Combine(Backup, rel)) });
            Save();   // noté avant d'écrire : une coupure ne fait rien perdre
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(src, dest, true);
        }
        mod.Enabled = true;
        Save();
        Log.Info($"Mod « {mod.Name} » activé pour {Game.Name}.");
    }

    /// <summary>Retire le mod : ses fichiers partent, ceux d'origine reviennent.</summary>
    public void Disable(ModEntry mod)
    {
        foreach (var f in State.Deployed.Where(d => d.Mod == mod.Id).ToList())
        {
            string dest = Path.Combine(GameDir, f.Rel), keep = Path.Combine(Backup, f.Rel);
            if (File.Exists(dest)) File.Delete(dest);
            if (f.HadOriginal && File.Exists(keep)) { File.Move(keep, dest, true); }
            State.Deployed.Remove(f);
        }
        mod.Enabled = false;
        Save();
        Log.Info($"Mod « {mod.Name} » désactivé pour {Game.Name} : fichiers d'origine remis.");
    }

    public void Remove(ModEntry mod)
    {
        if (mod.Enabled) Disable(mod);
        try { Directory.Delete(StoreDir(mod), true); } catch { }
        State.Mods.Remove(mod);
        Save();
    }
}
