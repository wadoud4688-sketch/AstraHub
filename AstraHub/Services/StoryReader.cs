using System.Runtime.InteropServices;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>
/// Lit la progression de l'histoire sur ce PC, en lecture seule : les petites fiches des sauvegardes de Cyberpunk 2077, et les
/// succès que Steam garde ici. Rien n'est demandé sur Internet. Un fichier inchangé n'est pas relu.
/// </summary>
internal static class StoryReader
{
    /// <summary>Dossier des sauvegardes de Cyberpunk 2077 imposé par un test.</summary>
    internal static string? CyberOverride;

    private const string CyberApp = "1091500", CyberExe = "Cyberpunk2077.exe", CyberFile = "metadata.9.json";
    private const int MaxMetadata = 1 << 20;

    private static readonly object Gate = new();
    private static Dictionary<string, (DateTime Written, CyberSave? Save)> _saves = new();

    /// <summary>Progression d'un jeu, ou null si rien de sûr ne la donne. À appeler hors du fil d'interface.</summary>
    internal static Story? Of(string steamPath, string appId, string exe)
    {
        if (appId == CyberApp || Path.GetFileName(exe).Equals(CyberExe, StringComparison.OrdinalIgnoreCase)) return Cyber();
        return appId.Length > 0 ? SteamAchievements.StoryOf(steamPath, appId) : null;
    }

    private static Story? Cyber()
    {
        try
        {
            string folder = CyberOverride ?? Path.Combine(SavedGames(), "CD Projekt Red", "Cyberpunk 2077");
            if (!Directory.Exists(folder)) return null;
            lock (Gate)
            {
                var now = new Dictionary<string, (DateTime, CyberSave?)>();
                foreach (string save in Directory.EnumerateDirectories(folder))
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
                var stories = await Task.Run(() =>
                {
                    string steam = SteamScanner.FindSteamPath(configured) ?? "";
                    return games.Select(g => Of(steam, g.SteamAppId, g.ExePath)).ToArray();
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
