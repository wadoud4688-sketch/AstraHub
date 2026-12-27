using System.Runtime.InteropServices;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Lit la progression de l'histoire sur ce PC, en lecture seule : les petites fiches des sauvegardes de Cyberpunk 2077 (celles que
/// Steam a mises de côté en changeant de compte comprises), et les succès que Steam garde ici. Rien n'est demandé sur Internet. Un fichier inchangé n'est pas relu.
/// </summary>
internal static class StoryReader
{
    /// <summary>Dossier des sauvegardes de Cyberpunk 2077 imposé par un test.</summary>
    internal static string? CyberOverride;
    /// <summary>« Ce jeu Steam se joue seul », imposé par un test.</summary>
    internal static Func<string, bool>? SoloOverride;

    private const string CyberApp = "1091500", CyberExe = "Cyberpunk2077.exe", CyberFile = "metadata.9.json";
    private const int MaxMetadata = 1 << 20;

    private static readonly object Gate = new();
    private static Dictionary<string, (DateTime Written, CyberSave? Save)> _saves = new();

    /// <summary>Progression d'un jeu, ou null si rien de sûr ne la donne. À appeler hors du fil d'interface.</summary>
    /// <param name="played">Le journal a du temps de jeu : un jeu solo montre sa barre même avant sa première étape.</param>
    internal static Story? Of(string steamPath, string appId, string exe, bool played = false)
    {
        Story? story = null;
        if (appId == CyberApp || Path.GetFileName(exe).Equals(CyberExe, StringComparison.OrdinalIgnoreCase)) story = Cyber(steamPath);
        if (story == null && appId.Length > 0) story = SteamAchievements.StoryOf(steamPath, appId);
        // Les succès d'un jeu en ligne ne disent pas où l'on en est : ils ne servent de barre qu'aux jeux qui se jouent seul.
        if (story is null or { Trophies: false, Done: > 0 }) return story;
        return Solo(steamPath, appId) ? story with { Started = played } : story.Trophies ? null : story;
    }

    // Plusieurs joueurs, coopération, JcJ, sur le même écran ou en ligne, MMO : catégories des fiches de Steam.
    private static readonly int[] Together = [1, 9, 20, 27, 36, 37, 38, 39, 47, 48, 49];

    /// <summary>Un vrai jeu (pas un logiciel) qui ne se joue que seul, d'après la fiche que Steam garde sur ce PC.</summary>
    private static bool Solo(string steamPath, string appId) => SoloOverride is { } forced ? forced(appId)
        : uint.TryParse(appId, out uint id) && SteamAppInfo.Read(steamPath).TryGetValue(id, out var e) && e.Type == "game" && e.Categories.Contains(2) && !e.Categories.Overlaps(Together);

    private static readonly string CyberFolder = Path.Combine("CD Projekt Red", "Cyberpunk 2077");

    /// <summary>
    /// Dossiers de sauvegardes de Cyberpunk 2077 : celui de Windows, et ceux où Steam met de côté les parties d'un compte quand un
    /// autre se connecte (« userdata\compte\1091500\ac »). La partie sauvegardée en dernier compte, où qu'elle soit.
    /// </summary>
    private static List<string> CyberFolders(string steamPath)
    {
        var folders = new List<string> { CyberOverride ?? Path.Combine(SavedGames(), CyberFolder) };
        string users = Path.Combine(steamPath, "userdata");
        if (steamPath.Length > 0 && Directory.Exists(users))
            folders.AddRange(Directory.EnumerateDirectories(users).Select(user => Path.Combine(user, CyberApp, "ac", "WinSavedGames", CyberFolder)));
        return folders.Where(Directory.Exists).ToList();
    }

    private static Story? Cyber(string steamPath)
    {
        try
        {
            var folders = CyberFolders(steamPath);
            if (folders.Count == 0) return null;
            lock (Gate)
            {
                var now = new Dictionary<string, (DateTime, CyberSave?)>();
                foreach (string save in folders.SelectMany(Directory.EnumerateDirectories))
                {
                    var file = new FileInfo(Path.Combine(save, CyberFile));
                    if (!file.Exists || file.Length > MaxMetadata) continue;
                    DateTime written = file.LastWriteTimeUtc;
                    if (_saves.TryGetValue(file.FullName, out var known) && known.Written == written) { now[file.FullName] = known; continue; }
                    try
                    {
                        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var reader = new StreamReader(stream);
                        now[file.FullName] = (written, StoryRules.ReadCyber(reader.ReadToEnd(), file.LastWriteTime));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (known.Save != null) now[file.FullName] = known; }   // le jeu l'écrit : ancienne lecture gardée, relue la prochaine fois
                }
                _saves = now;
                return StoryRules.Cyber(now.Values.Select(v => v.Item2).OfType<CyberSave>().ToList());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Histoire de Cyberpunk 2077", e); return null; }
    }

    // ───────────── Bibliothèque ─────────────
    private static bool _busy, _again;

    /// <summary>Met à jour la progression de tous les jeux de la bibliothèque. À appeler sur le fil d'interface ; la lecture se fait en dehors.</summary>
    public static async void Refresh()
    {
        if (_busy) { _again = true; return; }
        _busy = true;
        try
        {
            do
            {
                _again = false;
                var games = App.Library.Snapshot();
                string configured = App.Settings.SteamPath;
                bool[] played = games.Select(g => Views.PlayedText.Stats(g).Minutes >= 1).ToArray();
                var stories = await Task.Run(() =>
                {
                    string steam = SteamScanner.FindSteamPath(configured) ?? "";
                    return games.Select((g, i) => Of(steam, g.SteamAppId, g.ExePath, played[i])).ToArray();
                });
                for (int i = 0; i < games.Length; i++) games[i].Story = stories[i];
            }
            while (_again);
        }
        catch (Exception e) { Log.Error("Progression des histoires", e); }
        finally { _busy = false; }
    }

    // ───────────── Dossier « Parties enregistrées » (il peut avoir été déplacé) ─────────────
    private static string SavedGames()
    {
        var id = new Guid("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4");
        if (SHGetKnownFolderPath(ref id, 0, 0, out nint path) == 0)
            try { if (Marshal.PtrToStringUni(path) is { Length: > 0 } found) return found; }
            finally { Marshal.FreeCoTaskMem(path); }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, nint token, out nint path);
}
