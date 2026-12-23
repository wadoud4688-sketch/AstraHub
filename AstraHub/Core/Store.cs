using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstraHub.Core;

/// <summary>Emplacements des données : %LOCALAPPDATA%\AstraHub.</summary>
public static class AppPaths
{
    public static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraHub");

    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Library => Path.Combine(Root, "library.json");
    public static string BoostState => Path.Combine(Root, "boost_state.json");
    public static string TweaksState => Path.Combine(Root, "tweaks_state.json");
    public static string PictureState => Path.Combine(Root, "picture_state.json");
    /// <summary>Ce que le Super Boost adaptatif a mesuré dans chaque jeu.</summary>
    public static string BoostMemory => Path.Combine(Root, "boost_memoire.json");
    public static string LatencyState => Path.Combine(Root, "latency_state.json");
    public static string Covers => Path.Combine(Root, "covers");
    public static string Mods => Path.Combine(Root, "mods");
    public static string AdBlock => Path.Combine(Root, "adblock");
    public static string LogFile => Path.Combine(Root, "astrahub.log");

    public static void Ensure()
    {
        foreach (var d in new[] { Root, Covers, Mods, AdBlock }) Directory.CreateDirectory(d);
    }
}

/// <summary>Lecture/écriture JSON atomique.</summary>
public static class Store
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    // Un profil illisible ne doit jamais être remplacé par les valeurs par défaut à la fermeture.
    private static readonly JsonSerializerOptions ProfileOptions = new(Options) { RespectNullableAnnotations = true };

    public static T LoadProfile<T>(string path) where T : class, new()
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), ProfileOptions)
                ?? throw new InvalidDataException("Profil vide.");
        }
        catch (FileNotFoundException) { return new T(); }
        catch (DirectoryNotFoundException) { return new T(); }
    }

    public static T ReadJournal<T>(string path) where T : class, new()
    {
        lock (SaveGate)
        {
            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Options)
                    ?? throw new InvalidDataException("Journal vide.");
            }
            catch (FileNotFoundException) { return new T(); }
            catch (DirectoryNotFoundException) { return new T(); }
        }
    }

    public static void SaveJournal<T>(string path, T state)
    {
        lock (SaveGate)
        {
            try { Recovery.Commit(path, JsonSerializer.SerializeToUtf8Bytes(state, Options)); }
            catch (Exception ex) { throw new JournalException("Enregistrement impossible de " + Path.GetFileName(path), ex); }
        }
    }

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (Exception e)
        {
            Log.Error("Lecture de " + path, e);
            try { File.Copy(path, path + ".corrompu", true); } catch { }
        }
        return new T();
    }

    /// <summary>
    /// Écriture sûre : fichier temporaire écrit jusqu'au disque, puis remplacement. Si Windows refuse le remplacement, plusieurs
    /// solutions de repli sont tentées ; chaque échec est consigné (journal, ou journal de secours).
    /// Retourne vrai si le fichier contient bien la nouvelle valeur.
    /// </summary>
    public static bool Save<T>(string path, T value)
    {
        // Deux enregistrements simultanés du même fichier se partageraient le même « .tmp » : l'un après l'autre.
        lock (SaveGate) return SaveCore(path, value);
    }

    private static readonly object SaveGate = new();

    private static bool SaveCore<T>(string path, T value)
    {
        string json;
        try { json = JsonSerializer.Serialize(value, Options); }
        catch (Exception e) { Log.Error("Préparation de " + Path.GetFileName(path), e); return false; }

        string tmp = path + ".tmp";
        var failures = new List<string>();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Contenu forcé sur le disque AVANT le renommage : sans cela, une coupure de courant ou un écran bleu juste
            // après peut laisser un fichier à la bonne taille mais rempli de zéros (Windows écrit le renommage d'abord),
            // et des valeurs d'origine à remettre (Super Boost, Latency, profils) seraient perdues. Environ 2 ms.
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(Encoding.UTF8.GetBytes(json));   // UTF-8 sans BOM, comme File.WriteAllText
                fs.Flush(flushToDisk: true);
            }
        }
        catch (Exception e)
        {
            Log.Error("Écriture de " + Path.GetFileName(tmp), e);
            try { File.WriteAllText(path, json); return true; }   // dernier recours : écriture directe
            catch (Exception e2) { Log.Error("Écriture directe de " + Path.GetFileName(path), e2); return false; }
        }

        var attempts = new (string Name, Action Run)[]
        {
            ("remplacement", () => File.Move(tmp, path, true)),
            ("remplacement Windows", () => { if (File.Exists(path)) File.Replace(tmp, path, null, true); else File.Move(tmp, path); }),
            ("suppression puis renommage", () => { if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } File.Move(tmp, path); }),
            ("écriture directe", () => { File.WriteAllText(path, json); File.Delete(tmp); }),
        };
        foreach (var (name, run) in attempts)
        {
            try
            {
                run();
                if (failures.Count > 0) Log.Info($"{Path.GetFileName(path)} enregistré par « {name} » après échec de : {string.Join(" ; ", failures)}");
                return true;
            }
            catch (Exception e) { failures.Add($"{name} → {e.GetType().Name} (0x{e.HResult:X8}) {e.Message}"); }
        }
        Log.Info($"ÉCHEC d'enregistrement de {path} : {string.Join(" ; ", failures)}");
        try { File.Delete(tmp); } catch { }
        return false;
    }
}

public sealed class JournalException(string message, Exception cause) : IOException(message, cause);

public static class Log
{
    private static readonly object Gate = new();

    /// <summary>Essais : journal écrit ailleurs que dans celui de l'utilisateur.</summary>
    public static string? Redirect { get; set; }

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string context, Exception e) => Write("ERREUR", $"{context} : {e.GetType().Name} - {e.Message}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                if (Redirect != null) { File.AppendAllText(Redirect, $"{DateTime.Now:HH:mm:ss} [{level}] {message}{Environment.NewLine}"); return; }
                Directory.CreateDirectory(AppPaths.Root);
                var fi = new FileInfo(AppPaths.LogFile);
                // Au-delà de 1 Mo, l'ancien journal est gardé à côté (astrahub.old.log) au lieu d'être perdu.
                if (fi.Exists && fi.Length > 1_000_000) fi.MoveTo(Path.ChangeExtension(AppPaths.LogFile, ".old.log"), overwrite: true);
                File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch (Exception e)
        {
            // Le journal ne doit jamais faire planter l'application ; si son fichier est inaccessible, on écrit
            // dans un journal de secours, hors du dossier de données, pour garder la trace du problème.
            Fallback($"{level} {message}  [journal principal inaccessible : {e.GetType().Name} (0x{e.HResult:X8}) {e.Message}]");
        }
    }

    public static string FallbackFile => Path.Combine(Path.GetTempPath(), "AstraHub-diagnostic.log");

    public static void Fallback(string message)
    {
        try { lock (Gate) File.AppendAllText(FallbackFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}"); }
        catch { }
    }
}

public static class Fmt
{
    /// <summary>Accorde un texte avec son nombre : « 1 fichier(s) oublié(s) » devient « 1 fichier oublié », « 3 jeu(x) » devient « 3 jeux ».</summary>
    public static string Agree(long count, string text) => text.Replace("(s)", count > 1 ? "s" : "").Replace("(x)", count > 1 ? "x" : "");

    public static string Bytes(double bytes)
    {
        double a = Math.Abs(bytes);
        if (a >= 1L << 40) return $"{bytes / (1L << 40):0.00} To";
        if (a >= 1L << 30) return $"{bytes / (1L << 30):0.0} Go";
        if (a >= 1L << 20) return $"{bytes / (1L << 20):0} Mo";
        if (a >= 1L << 10) return $"{bytes / (1L << 10):0} Ko";
        return $"{bytes:0} o";
    }

    public static string ShortHash(string text)
    {
        byte[] h = SHA1.HashData(Encoding.UTF8.GetBytes(text.ToLowerInvariant()));
        return Convert.ToHexString(h, 0, 6).ToLowerInvariant();
    }
}
