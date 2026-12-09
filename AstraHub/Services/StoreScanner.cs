using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AstraHub.Core;
using AstraHub.Models;
using Microsoft.Win32;

namespace AstraHub.Services;

/// <summary>
/// Jeux des autres lanceurs (Epic Games, GOG, Ubisoft Connect, EA app, Battle.net, Xbox) : lus dans les fichiers et le
/// registre que chaque lanceur tient sur ce PC, sans rien envoyer. Le jeu est ensuite lancé par son lanceur.
/// </summary>
public static class StoreScanner
{
    // Essais : emplacements à lire à la place des vrais (null : ceux du PC).
    public static string? EpicManifestsOverride { get; set; }
    public static string? EpicCatalogOverride { get; set; }
    public static string? BattleNetDbOverride { get; set; }
    public static List<string>? XboxRootsOverride { get; set; }
    /// <summary>Essais : ne lit pas le registre (GOG, Ubisoft, EA, noms Battle.net).</summary>
    public static bool SkipRegistry { get; set; }

    public static List<Game> Scan()
    {
        _uninstall = null;
        var all = new List<Game>();
        void Add(string what, Func<IEnumerable<Game>> scan)
        {
            try { all.AddRange(scan()); }
            catch (Exception e) { Log.Error("Jeux " + what, e); }
        }
        Add("Epic Games", Epic);
        if (!SkipRegistry) { Add("GOG", Gog); Add("Ubisoft", Ubisoft); Add("EA", Ea); }
        Add("Battle.net", BattleNet);
        Add("Xbox", Xbox);
        // Dossier absent : jeu désinstallé dont le lanceur garde une trace.
        return all.Where(g => g.InstallDir.Length > 0 && Directory.Exists(g.InstallDir))
                  .GroupBy(g => g.Id).Select(x => x.First()).ToList();
    }

    /// <summary>
    /// Lancement par le lanceur de la boutique (programme et arguments), ou null : l'exécutable du jeu est lancé directement
    /// (GOG, EA : le jeu ouvre lui-même l'EA app s'il en a besoin).
    /// </summary>
    public static (string File, string Args)? LaunchTarget(Game g)
    {
        if (g.StoreId.Length == 0) return null;
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        return g.Source switch
        {
            // Même adresse que les raccourcis créés par Epic ; « silent » : sans ouvrir la fenêtre du lanceur.
            GameSource.Epic => (explorer, $"\"com.epicgames.launcher://apps/{Uri.EscapeDataString(g.StoreId)}?action=launch&silent=true\""),
            GameSource.Ubisoft => (explorer, $"\"uplay://launch/{g.StoreId}/0\""),
            GameSource.Xbox => (explorer, "shell:AppsFolder\\" + g.StoreId),
            GameSource.BattleNet => BattleNetExe() is string bnet ? (bnet, $"--exec=\"launch {g.StoreId}\"") : (explorer, $"\"battlenet://{g.StoreId}\""),
            _ => null,
        };
    }

    // ───────────── Epic Games ─────────────
    public static string EpicManifestsDir()
    {
        if (EpicManifestsOverride != null) return EpicManifestsOverride;
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(@"SOFTWARE\Epic Games\EpicGamesLauncher");
            if (k?.GetValue("AppDataPath") is string p && p.Length > 0) return Path.Combine(p, "Manifests");
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
    }

    private static IEnumerable<Game> Epic()
    {
        string dir = EpicManifestsDir();
        if (!Directory.Exists(dir)) yield break;
        foreach (string file in Directory.EnumerateFiles(dir, "*.item"))
        {
            Game? g = null;
            try { g = ParseEpic(File.ReadAllText(file)); }
            catch (Exception e) { Log.Error("Manifeste Epic " + Path.GetFileName(file), e); }
            if (g != null) yield return g;
        }
    }

    /// <summary>Manifeste d'installation d'Epic (« .item », JSON) ; null pour un contenu additionnel, un outil ou une installation inachevée.</summary>
    public static Game? ParseEpic(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        string app = S("AppName"), name = S("DisplayName"), dir = S("InstallLocation"), exe = S("LaunchExecutable");
        if (app.Length == 0 || dir.Length == 0 || exe.Length == 0) return null;
        if (r.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.ValueKind == JsonValueKind.True) return null;
        // Contenu additionnel : rattaché à un autre jeu.
        string main = S("MainGameAppName");
        if (main.Length > 0 && !main.Equals(app, StringComparison.OrdinalIgnoreCase)) return null;
        // Moteurs, outils, plug-ins : seulement ce qu'Epic range dans les jeux.
        if (r.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array
            && !cats.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "games")) return null;
        dir = Path.GetFullPath(dir.Replace('/', '\\')).TrimEnd('\\');
        string ns = S("CatalogNamespace"), item = S("CatalogItemId");
        return new Game
        {
            Id = "epic_" + Safe(app),
            Name = name.Length > 0 ? name : app,
            Source = GameSource.Epic,
            InstallDir = dir,
            ExePath = Path.GetFullPath(Path.Combine(dir, exe.Replace('/', '\\'))),
            StoreId = ns.Length > 0 && item.Length > 0 ? $"{ns}:{item}:{app}" : app,
        };
    }

    private static Dictionary<string, string>? _epicArt;
    private static DateTime _epicArtRead;

    /// <summary>
    /// Adresse de la pochette verticale d'un jeu Epic, d'après le catalogue que le lanceur garde sur ce PC
    /// (« catcache.bin » : JSON en base 64). Null si le jeu n'y est pas.
    /// </summary>
    public static string? EpicCoverUrl(Game g)
    {
        string[] parts = g.StoreId.Split(':');
        if (parts.Length != 3) return null;
        if (_epicArt == null || DateTime.UtcNow - _epicArtRead > TimeSpan.FromMinutes(10))
        {
            _epicArtRead = DateTime.UtcNow;
            _epicArt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string file = EpicCatalogOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"EpicGamesLauncher\Saved\Data\Catalog\catcache.bin");
                if (File.Exists(file))
                {
                    using var doc = JsonDocument.Parse(Convert.FromBase64String(File.ReadAllText(file).Trim()));
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        foreach (var it in doc.RootElement.EnumerateArray())
                        {
                            if (!it.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                            if (!it.TryGetProperty("keyImages", out var imgs) || imgs.ValueKind != JsonValueKind.Array) continue;
                            string? url = null;
                            foreach (string kind in new[] { "DieselGameBoxTall", "OfferImageTall", "DieselGameBox" })
                            {
                                url = imgs.EnumerateArray().Where(i => i.TryGetProperty("type", out var t) && t.GetString() == kind)
                                    .Select(i => i.TryGetProperty("url", out var u) ? u.GetString() : null).FirstOrDefault(u => u != null);
                                if (url != null) break;
                            }
                            if (url != null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                                && (uri.Host.EndsWith("epicgames.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("unrealengine.com", StringComparison.OrdinalIgnoreCase)))
                                _epicArt[id.GetString()!] = url;
                        }
                }
            }
            catch (Exception e) { Log.Error("Catalogue Epic", e); }
        }
        return _epicArt.TryGetValue(parts[1], out var hit) ? hit : null;
    }

    // ───────────── GOG ─────────────
    private static IEnumerable<Game> Gog()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(@"SOFTWARE\GOG.com\Games");
        if (root == null) yield break;
        foreach (string key in root.GetSubKeyNames())
        {
            Game? g = null;
            using (var k = root.OpenSubKey(key))
                if (k != null) g = GogEntry(key, n => Str(k, n));
            if (g != null) yield return g;
        }
    }

    /// <summary>Clé d'un jeu GOG (HKLM\SOFTWARE\GOG.com\Games\numéro) ; null pour un contenu additionnel (« dependsOn »).</summary>
    public static Game? GogEntry(string key, Func<string, string> value)
    {
        if (value("dependsOn").Length > 0) return null;
        string path = value("path").TrimEnd('\\'), exe = value("exe"), name = value("gameName"), id = value("gameID");
        if (id.Length == 0) id = key;
        if (path.Length == 0 || exe.Length == 0) return null;
        return new Game
        {
            Id = "gog_" + Safe(id),
            Name = name.Length > 0 ? name : Path.GetFileName(path),
            Source = GameSource.Gog,
            InstallDir = path,
            ExePath = Path.IsPathRooted(exe) ? exe : Path.Combine(path, exe),
            StoreId = id,
            StoreArgs = value("launchParam"),
        };
    }

    // ───────────── Ubisoft Connect ─────────────
    private static IEnumerable<Game> Ubisoft()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs");
        if (root == null) yield break;
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var u in Uninstalls())
            if (u.Key.StartsWith("Uplay Install ", StringComparison.OrdinalIgnoreCase) && u.Name.Length > 0) names.TryAdd(u.Key[14..].Trim(), u.Name);
        foreach (string id in root.GetSubKeyNames())
        {
            string dir;
            using (var k = root.OpenSubKey(id)) dir = k == null ? "" : Str(k, "InstallDir");
            if (UbisoftEntry(id, dir, names.TryGetValue(id, out var n) ? n : null) is { } g) yield return g;
        }
    }

    /// <summary>Jeu Ubisoft : numéro (clé « Installs »), dossier (chemin écrit avec des « / ») et nom affiché dans les programmes installés.</summary>
    public static Game? UbisoftEntry(string id, string installDir, string? name)
    {
        string dir = installDir.Replace('/', '\\').TrimEnd('\\');
        if (id.Length == 0 || dir.Length == 0) return null;
        return new Game
        {
            Id = "ubi_" + Safe(id),
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(dir) : name,
            Source = GameSource.Ubisoft,
            InstallDir = dir,
            StoreId = id,
        };
    }

    // ───────────── EA app ─────────────
    private static IEnumerable<Game> Ea()
    {
        foreach (var u in Uninstalls())
            if (EaEntry(u.Name, u.Location, u.Command) is { } g) yield return g;
    }

    /// <summary>Jeu installé par l'EA app (ou Origin) : son désinstalleur est rangé dans « EAInstaller ». Null pour tout autre programme.</summary>
    public static Game? EaEntry(string name, string location, string uninstallCommand)
    {
        if (uninstallCommand.IndexOf(@"\EAInstaller\", StringComparison.OrdinalIgnoreCase) < 0 || name.Trim().Length == 0) return null;
        string dir = location.Trim().Trim('"').TrimEnd('\\');
        if (dir.Length == 0) return null;
        return new Game { Id = "ea_" + Fmt.ShortHash(dir), Name = name.Trim(), Source = GameSource.Ea, InstallDir = dir };
    }

    // ───────────── Battle.net ─────────────
    public static string BattleNetDb() => BattleNetDbOverride
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Battle.net\Agent\product.db");

    private static IEnumerable<Game> BattleNet()
    {
        string db = BattleNetDb();
        if (!File.Exists(db)) yield break;
        byte[] data;
        using (var fs = new FileStream(db, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            data = new byte[Math.Min(fs.Length, 16 << 20)];
            fs.ReadExactly(data);
        }
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!SkipRegistry)
            foreach (var u in Uninstalls())
                if (u.Name.Length > 0 && Regex.Match(u.Command, @"--uid=([\w.-]+)") is { Success: true } m) names.TryAdd(m.Groups[1].Value, u.Name);
        foreach (var (uid, code, path) in ParseBattleNet(data))
        {
            // L'agent et l'application Battle.net figurent aussi dans la liste.
            if (uid.Length == 0 || code.Length == 0 || path.Length == 0 || uid is "agent" or "battle.net" or "bna") continue;
            string dir;
            try { dir = Path.GetFullPath(path.Replace('/', '\\')).TrimEnd('\\'); } catch { continue; }
            yield return new Game
            {
                Id = "bnet_" + Safe(uid),
                Name = names.TryGetValue(uid, out var n) ? n : Path.GetFileName(dir),
                Source = GameSource.BattleNet,
                InstallDir = dir,
                StoreId = code,
            };
        }
    }

    /// <summary>
    /// Produits installés d'après la base de l'agent Battle.net (protobuf) : product_install = 1 { uid = 1,
    /// product_code = 2, settings = 3 { install_path = 1 } }.
    /// </summary>
    public static List<(string Uid, string Code, string Path)> ParseBattleNet(byte[] data)
    {
        var list = new List<(string, string, string)>();
        foreach (var (field, install) in Fields(data))
        {
            if (field != 1 || install == null) continue;
            string uid = "", code = "", path = "";
            foreach (var (f, v) in Fields(install))
            {
                if (v == null) continue;
                if (f == 1) uid = Encoding.UTF8.GetString(v);
                else if (f == 2) code = Encoding.UTF8.GetString(v);
                else if (f == 3) foreach (var (f2, v2) in Fields(v)) if (f2 == 1 && v2 != null) path = Encoding.UTF8.GetString(v2);
            }
            list.Add((uid, code, path));
        }
        return list;
    }

    /// <summary>Champs d'un message protobuf : numéro et contenu (null pour un nombre). S'arrête net sur un contenu illisible.</summary>
    private static List<(int Field, byte[]? Bytes)> Fields(byte[] d)
    {
        var list = new List<(int, byte[]?)>();
        int p = 0;
        while (p < d.Length)
        {
            ulong key = Varint(d, ref p);
            int field = (int)(key >> 3);
            switch ((int)(key & 7))
            {
                case 0: Varint(d, ref p); list.Add((field, null)); break;
                case 1: p += 8; list.Add((field, null)); break;
                case 2:
                    ulong len = Varint(d, ref p);
                    if (len > (ulong)(d.Length - p)) return list;
                    list.Add((field, d[p..(p + (int)len)]));
                    p += (int)len;
                    break;
                case 5: p += 4; list.Add((field, null)); break;
                default: return list;
            }
        }
        return list;
    }

    private static ulong Varint(byte[] d, ref int p)
    {
        ulong v = 0;
        for (int shift = 0; p < d.Length && shift < 64; shift += 7)
        {
            byte b = d[p++];
            v |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
        }
        return v;
    }

    private static string? BattleNetExe()
    {
        foreach (var u in Uninstalls())
            if (u.Key.Equals("Battle.net", StringComparison.OrdinalIgnoreCase) && u.Location.Length > 0)
            {
                string p = Path.Combine(u.Location.Trim().Trim('"'), "Battle.net.exe");
                if (File.Exists(p)) return p;
            }
        string def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Battle.net\Battle.net.exe");
        return File.Exists(def) ? def : null;
    }

    // ───────────── Xbox (Game Pass, Microsoft Store) ─────────────
    /// <summary>Dossiers de jeux Xbox : « XboxGames » à la racine des lecteurs, et ceux qu'indique leur fichier « .GamingRoot ».</summary>
    public static List<string> XboxRoots()
    {
        if (XboxRootsOverride != null) return XboxRootsOverride;
        var roots = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                string top = drive.RootDirectory.FullName;
                string marker = Path.Combine(top, ".GamingRoot");
                if (File.Exists(marker)) roots.AddRange(ParseGamingRoot(File.ReadAllBytes(marker)).Select(r => Path.Combine(top, r)));
                roots.Add(Path.Combine(top, "XboxGames"));
            }
            catch { }
        }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
    }

    /// <summary>« .GamingRoot » : « RGBX », nombre de dossiers, puis leurs chemins depuis la racine (UTF-16, terminés par un zéro).</summary>
    public static List<string> ParseGamingRoot(byte[] b)
    {
        var list = new List<string>();
        if (b.Length < 8 || b[0] != 'R' || b[1] != 'G' || b[2] != 'B' || b[3] != 'X') return list;
        int count = Math.Clamp(BitConverter.ToInt32(b, 4), 0, 64);
        foreach (string s in Encoding.Unicode.GetString(b, 8, (b.Length - 8) & ~1).Split('\0'))
            if (s.Trim().Length > 0 && list.Count < count) list.Add(s.Trim().TrimStart('\\'));
        return list;
    }

    private static IEnumerable<Game> Xbox()
    {
        foreach (string root in XboxRoots())
        {
            List<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root).ToList(); } catch { continue; }
            foreach (string dir in dirs)
            {
                string content = Path.Combine(dir, "Content");
                Game? g = null;
                try
                {
                    string config = Path.Combine(content, "MicrosoftGame.config");
                    if (File.Exists(config)) g = ParseXbox(File.ReadAllText(config), content, Path.GetFileName(dir));
                }
                catch (Exception e) { Log.Error("Jeu Xbox " + dir, e); }
                if (g != null) yield return g;
            }
        }
    }

    private static XElement? Child(XElement? parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);
    private static string Attr(XElement? e, string name) => e?.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value ?? "";

    /// <summary>« MicrosoftGame.config » d'un jeu Xbox pour PC : identité du paquet, nom affiché et exécutable du jeu.</summary>
    public static Game? ParseXbox(string xml, string content, string folderName)
    {
        var game = XDocument.Parse(xml).Root;
        var identity = Child(game, "Identity");
        string pkg = Attr(identity, "Name"), publisher = Attr(identity, "Publisher");
        if (pkg.Length == 0 || publisher.Length == 0) return null;
        string name = Attr(Child(game, "ShellVisuals"), "DefaultDisplayName");
        if (name.Length == 0 || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) name = folderName;
        var exes = Child(game, "ExecutableList")?.Elements().Where(e => e.Name.LocalName == "Executable").ToList() ?? new();
        var exe = exes.FirstOrDefault(e => Attr(e, "TargetDeviceFamily") is "" or "PC") ?? exes.FirstOrDefault();
        string exeName = Attr(exe, "Name"), appId = Attr(exe, "Id");
        return new Game
        {
            Id = "xbox_" + Safe(pkg),
            Name = name,
            Source = GameSource.Xbox,
            InstallDir = content.TrimEnd('\\'),
            ExePath = exeName.Length > 0 ? Path.Combine(content, exeName.Replace('/', '\\')) : "",
            // Lancement : shell:AppsFolder\famille du paquet!application
            StoreId = $"{pkg}_{PublisherId(publisher)}!{(appId.Length > 0 ? appId : "Game")}",
        };
    }

    /// <summary>Logo carré du paquet d'un jeu Xbox (fichier du jeu), ou null.</summary>
    public static string? XboxLogo(Game g)
    {
        try
        {
            string config = Path.Combine(g.InstallDir, "MicrosoftGame.config");
            if (!File.Exists(config)) return null;
            var visuals = Child(XDocument.Parse(File.ReadAllText(config)).Root, "ShellVisuals");
            foreach (string kind in new[] { "Square480x480Logo", "Square150x150Logo", "StoreLogo" })
            {
                string v = Attr(visuals, kind);
                if (v.Length == 0) continue;
                string p = Path.GetFullPath(Path.Combine(g.InstallDir, v.Replace('/', '\\')));
                if (ProcessUtil.IsUnder(p, g.InstallDir) && File.Exists(p)) return p;
            }
        }
        catch (Exception e) { Log.Error("Logo Xbox de " + g.Name, e); }
        return null;
    }

    /// <summary>
    /// Identifiant d'éditeur d'un paquet Windows (13 caractères, comme « 8wekyb3d8bbwe ») : les 8 premiers octets du SHA-256
    /// du nom d'éditeur (UTF-16), plus un bit nul, écrits en base 32.
    /// </summary>
    public static string PublisherId(string publisher)
    {
        const string Digits = "0123456789abcdefghjkmnpqrstvwxyz";
        ulong v = BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.Unicode.GetBytes(publisher)));
        var sb = new StringBuilder(13);
        for (int i = 0; i < 12; i++) sb.Append(Digits[(int)((v >> (59 - 5 * i)) & 31)]);
        sb.Append(Digits[(int)((v << 1) & 31)]);
        return sb.ToString();
    }

    // ───────────── Outils ─────────────
    private record Uninstall(string Key, string Name, string Location, string Command);
    private static List<Uninstall>? _uninstall;
    private static DateTime _uninstallRead;

    /// <summary>Programmes installés (registre de désinstallation 32 et 64 bits, machine et utilisateur), relus au plus une fois par minute.</summary>
    private static List<Uninstall> Uninstalls()
    {
        if (_uninstall != null && DateTime.UtcNow - _uninstallRead < TimeSpan.FromMinutes(1)) return _uninstall;
        var list = new List<Uninstall>();
        if (!SkipRegistry)
            foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.CurrentUser, RegistryView.Default) })
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (root == null) continue;
                    foreach (string key in root.GetSubKeyNames())
                    {
                        using var k = root.OpenSubKey(key);
                        if (k != null) list.Add(new Uninstall(key, Str(k, "DisplayName").Trim(), Str(k, "InstallLocation"), Str(k, "UninstallString")));
                    }
                }
                catch (Exception e) { Log.Error("Programmes installés", e); }
            }
        _uninstallRead = DateTime.UtcNow;
        return _uninstall = list;
    }

    private static string Str(RegistryKey k, string name) => k.GetValue(name) as string ?? "";

    /// <summary>Identifiant utilisable tel quel dans un nom de fichier ; sinon son empreinte.</summary>
    private static string Safe(string s) => Regex.IsMatch(s, @"^[\w.-]{1,80}$") ? s : Fmt.ShortHash(s);
}
