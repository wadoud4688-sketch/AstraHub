using System.Collections.Concurrent;
using System.Diagnostics;
using AstraHub.Core;
using AstraHub.Models;

namespace AstraHub.Services;

/// <summary>Étape d'un lancement, annoncée au moment où elle a lieu.</summary>
internal enum LaunchStep
{
    /// <summary>Le lancement commence.</summary>
    Started,
    /// <summary>Super Boost ou libération de la RAM terminés.</summary>
    Boost,
    /// <summary>Profil appliqué ; le détail est vide sans profil.</summary>
    Profile,
    /// <summary>Le jeu a été demandé à Windows ou à son lanceur.</summary>
    Opening,
    /// <summary>Son premier programme tourne.</summary>
    Running,
    /// <summary>Priorité réglée ; le détail dit pourquoi elle ne l'est pas.</summary>
    Priority,
    /// <summary>Le jeu n'a pas démarré.</summary>
    Failed,
    /// <summary>Plus rien à suivre.</summary>
    Ended,
}

/// <summary>
/// Lanceur : démarre le jeu (Steam ou exécutable), applique priorité et affinité CPU à ses processus,
/// surveille sa fermeture et restaure le boost si c'est le lancement qui l'a activé.
/// </summary>
public class GameLauncher
{
    /// <summary>PID des jeux en cours (jamais touchés par le nettoyage RAM).</summary>
    public ConcurrentDictionary<int, string> RunningPids { get; } = new();
    public event Action<Game, string>? Status;
    /// <summary>Premier processus du jeu détecté / dernier processus du jeu terminé.</summary>
    public event Action<Game>? GameStarted;
    public event Action<Game>? GameExited;
    /// <summary>Fin du suivi : le jeu a-t-il démarré, et combien de temps a-t-il tourné.</summary>
    public event Action<Game, bool, TimeSpan>? Finished;
    /// <summary>Étapes du lancement en cours, sur le fil qui les exécute.</summary>
    internal event Action<Game, LaunchStep, string>? Step;

    private void Announce(Game game, LaunchStep step, string detail = "")
    {
        try { Step?.Invoke(game, step, detail); } catch (Exception e) { Log.Error("Étape du lancement", e); }
    }

    public async Task<bool> LaunchAsync(Game game)
    {
        if (game.IsRunning) { Status?.Invoke(game, $"{game.Name} est déjà en cours."); return false; }
        var s = game.Settings;
        bool isSteam = game.Source == GameSource.Steam && game.SteamAppId.Length > 0;
        // Epic, Ubisoft, Battle.net, Xbox : lancé par son lanceur (connexion au compte, droits du jeu).
        var store = isSteam ? null : StoreScanner.LaunchTarget(game);

        if (!isSteam && store == null && (game.ExePath.Length == 0 || !File.Exists(game.ExePath)))
        {
            Status?.Invoke(game, $"Exécutable introuvable pour {game.Name}. Indiquez-le dans les réglages du jeu.");
            return false;
        }

        Announce(game, LaunchStep.Started);
        // 1) Préparation : boost et/ou RAM
        bool boostedByLaunch = false;
        if (s.BoostOnLaunch && !App.Boost.NeedsRestore)
        {
            Status?.Invoke(game, "Activation du Super Boost…");
            await Task.Run(() => App.Boost.Apply());
            boostedByLaunch = App.Boost.IsActive;
        }
        else if (s.FreeRamBeforeLaunch)
        {
            Status?.Invoke(game, "Libération de la RAM…");
            await Task.Run(() => App.CleanRam());
        }
        Announce(game, LaunchStep.Boost);

        // Profil de lancement (jeux PC) : réglages du jeu, puis du pilote pour la durée de la partie.
        bool tracked = isSteam || store != null || Path.GetExtension(game.ExePath).Equals(".exe", StringComparison.OrdinalIgnoreCase);
        string prepared = "";
        try
        {
            prepared = await Task.Run(() => GameProfiles.Prepare(game, tracked));
            if (prepared.Length > 0) Status?.Invoke(game, prepared);
        }
        catch (Exception e) { Log.Error("Profil de lancement de " + game.Name, e); }

        Announce(game, LaunchStep.Profile, prepared);

        // Image fidèle : HDR pour un jeu HDR, SDR pour les autres, avant que le jeu lise le mode de l'écran.
        if (tracked)
        {
            try
            {
                string picture = await Task.Run(() => App.Picture.BeforeGame(game));
                if (picture.Length > 0) Status?.Invoke(game, picture);
            }
            catch (Exception e) { Log.Error("Auto IA pour " + game.Name, e); }
        }

        // 2) Démarrage, hors du fil d'interface : lancer sans droits administrateur passe par un service de Windows
        // (ouverture de session secondaire) qui met souvent près d'une seconde à répondre ; l'interface ne se fige plus.
        string steamPath = isSteam ? SteamScanner.FindSteamPath(App.Settings.SteamPath) : "";
        bool ok = await Task.Run(() =>
        {
            if (isSteam)
            {
                string steamExe = Path.Combine(steamPath, "steam.exe");
                return File.Exists(steamExe)
                    ? Admin.StartUnelevated(steamExe, $"-applaunch {game.SteamAppId} {s.LaunchArgs}".Trim(), Path.GetDirectoryName(steamExe))
                    : Admin.StartNormal("steam://rungameid/" + game.SteamAppId, null, null, false);
            }
            if (store is { } t) return Admin.StartUnelevated(t.File, t.Args, null);
            string dir = Path.GetDirectoryName(game.ExePath) ?? game.InstallDir;
            string args = $"{game.StoreArgs} {s.LaunchArgs}".Trim();
            return s.RunAsAdmin
                ? Admin.StartWithUacPrompt(game.ExePath, args, dir)
                : Admin.StartUnelevated(game.ExePath, args, dir);
        });

        if (!ok)
        {
            Status?.Invoke(game, $"Impossible de lancer {game.Name}.");
            Announce(game, LaunchStep.Failed, "Windows a refusé de le lancer");
            await Task.Run(() => GameProfiles.After(game));
            try { await Task.Run(() => App.Picture.AfterGame(game)); } catch (Exception e) { Log.Error("Auto IA pour " + game.Name, e); }
            if (boostedByLaunch) await Task.Run(() => App.Boost.Restore());
            return false;
        }

        game.LastPlayed = DateTime.Now;
        if (!isSteam && store == null && !Path.GetExtension(game.ExePath).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            // Raccourci ou script : impossible de savoir quel processus est le jeu.
            Status?.Invoke(game, $"{game.Name} lancé. Suivi, priorité et affinité indisponibles pour un raccourci ou un script"
                + (boostedByLaunch ? " — pensez à désactiver le Super Boost après la partie." : "."));
            Announce(game, LaunchStep.Ended);
            App.Library.Save();
            return true;
        }
        game.IsRunning = true;
        Status?.Invoke(game, $"Lancement de {game.Name}…");
        Announce(game, LaunchStep.Opening);
        _ = MonitorAsync(game, boostedByLaunch);
        return true;
    }

    private async Task MonitorAsync(Game game, bool boostedByLaunch)
    {
        var tuned = new HashSet<int>();
        var known = new Dictionary<int, bool>();   // processus déjà examinés : appartient au jeu ou non
        bool seen = false; int misses = 0;
        string? priority = null;   // vide : réglée ; sinon la raison du refus
        var started = DateTime.UtcNow;
        var firstSeen = DateTime.UtcNow;
        var lastSeen = DateTime.UtcNow;
        try
        {
            while (true)
            {
                await Task.Delay(1500);
                var pids = await Task.Run(() => FindProcesses(game, known));
                foreach (int pid in pids)
                {
                    RunningPids[pid] = game.Id;
                    if (!tuned.Add(pid)) continue;
                    if (Tune(pid, game) is { } refused) priority = refused;
                    CrashDiag.Watch(pid);
                }
                foreach (var gone in RunningPids.Where(kv => kv.Value == game.Id && !pids.Contains(kv.Key)).ToList())
                    RunningPids.TryRemove(gone.Key, out _);

                if (pids.Count > 0)
                {
                    lastSeen = DateTime.UtcNow;
                    if (!seen)
                    {
                        seen = true;
                        firstSeen = lastSeen;   // même instant : une durée jamais négative (« -0,0 min » au journal)
                        Status?.Invoke(game, $"{game.Name} est en cours — réglages appliqués.");
                        Announce(game, LaunchStep.Running);
                        try { GameStarted?.Invoke(game); } catch (Exception e) { Log.Error("GameStarted", e); }
                    }
                    if (priority != null) { Announce(game, LaunchStep.Priority, priority); priority = null; }
                    misses = 0;
                }
                else if (seen) { if (++misses >= 3) break; }                        // jeu fermé
                else if ((DateTime.UtcNow - started).TotalMinutes > 4) break;       // jamais démarré
            }
        }
        catch (Exception e) { Log.Error("Surveillance de " + game.Name, e); }
        finally
        {
            foreach (var kv in RunningPids.Where(kv => kv.Value == game.Id).ToList()) RunningPids.TryRemove(kv.Key, out _);
            game.IsRunning = false;
            try { await Task.Run(() => GameProfiles.After(game)); } catch (Exception e) { Log.Error("Fin du profil de " + game.Name, e); }
            try { await Task.Run(() => App.Picture.AfterGame(game)); } catch (Exception e) { Log.Error("Auto IA pour " + game.Name, e); }
            if (!seen) Announce(game, LaunchStep.Failed, "aucun programme du jeu détecté");
            else Announce(game, LaunchStep.Ended);
            if (seen) { try { GameExited?.Invoke(game); } catch (Exception e) { Log.Error("GameExited", e); } }
            try { Finished?.Invoke(game, seen, seen ? lastSeen - firstSeen : TimeSpan.Zero); } catch (Exception e) { Log.Error("Finished", e); }
            if (boostedByLaunch && App.Boost.IsActive)
            {
                await Task.Run(() => App.Boost.Restore());
                Status?.Invoke(game, $"{game.Name} fermé — {App.Boost.ResultText}");
            }
            else Status?.Invoke(game, seen ? $"{game.Name} fermé." : $"{game.Name} n'a pas démarré (aucun processus détecté).");
            App.Library.Save();
        }
    }

    /// <summary>
    /// Processus dont l'exécutable se trouve dans le dossier du jeu. <paramref name="known"/> retient la réponse pour
    /// chaque processus déjà examiné (son exécutable ne change pas) : seuls les nouveaux processus sont ouverts, au lieu
    /// de tous toutes les 1,5 seconde pendant la partie.
    /// </summary>
    private static HashSet<int> FindProcesses(Game game, Dictionary<int, bool> known)
    {
        var result = new HashSet<int>();
        // Dossier partagé (Windows, Program Files, Bureau…) : on ne suit que l'exécutable exact du jeu.
        string dir = ProcessUtil.IsSafeGameDir(game.InstallDir) ? game.InstallDir : "";
        if (dir.Length == 0 && game.ExePath.Length == 0) return result;
        var alive = new HashSet<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                alive.Add(p.Id);
                if (known.TryGetValue(p.Id, out bool mine)) { if (mine) result.Add(p.Id); continue; }
                bool match = false;
                try
                {
                    if (p.Id > 4 && p.Id != Environment.ProcessId && !RamCleaner.Critical.Contains(p.ProcessName)
                        && ProcessUtil.GetPath(p.Id) is string path)
                        match = (dir.Length > 0 && ProcessUtil.IsUnder(path, dir)) || path.Equals(game.ExePath, StringComparison.OrdinalIgnoreCase);
                }
                catch { }
                known[p.Id] = match;
                if (match) result.Add(p.Id);
            }
        }
        // Processus terminés oubliés : un numéro réutilisé plus tard sera examiné de nouveau.
        foreach (int pid in known.Keys.Where(k => !alive.Contains(k)).ToList()) known.Remove(pid);
        return result;
    }

    /// <summary>Priorité et cœurs d'un programme du jeu. Vide : réglés ; texte : refusés ; null : rien à dire (programme déjà fermé).</summary>
    private static string? Tune(int pid, Game game)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            var s = game.Settings;
            if (s.Priority != GamePriority.Normal)
                p.PriorityClass = s.Priority == GamePriority.High ? ProcessPriorityClass.High : ProcessPriorityClass.AboveNormal;
            if (s.AffinityMask != 0)
            {
                ulong all = Environment.ProcessorCount >= 64 ? ulong.MaxValue : (1UL << Environment.ProcessorCount) - 1;
                ulong mask = s.AffinityMask & all;
                if (mask != 0 && mask != all) p.ProcessorAffinity = (IntPtr)(long)mask;
            }
            return "";
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }   // processus déjà terminé (lanceur intermédiaire, jeu fermé aussitôt) : rien à régler
        catch (Exception e)
        {
            // Typiquement : jeu protégé par un anti-triche, ou jeu élevé alors qu'AstraHub ne l'est pas.
            Log.Info($"Réglages non appliqués au PID {pid} ({game.Name}) : {e.Message}");
            return "refusée par le jeu";
        }
    }
}
