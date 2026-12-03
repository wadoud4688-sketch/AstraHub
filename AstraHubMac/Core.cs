using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstraHubMac;

/// <summary>Système d'exploitation. « Mac » est modifiable pour que les tests exécutent la logique Mac sur un autre système.</summary>
public static class Platform
{
    public static bool Mac { get; set; } = OperatingSystem.IsMacOS();
    public static bool Windows => OperatingSystem.IsWindows();
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    /// <summary>Même numéro que la version Windows (releases GitHub communes).</summary>
    public static string Version => typeof(Platform).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0";
}

/// <summary>Données de l'application : ~/Library/Application Support/AstraHub sur Mac.</summary>
public static class AppPaths
{
    public static string Root { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        OperatingSystem.IsMacOS() ? "AstraHub" : "AstraHubMac");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Mods => Path.Combine(Root, "mods");
    public static string Icons => Path.Combine(Root, "icons");
    public static string LogFile => Path.Combine(Root, "astrahub.log");

    public static void Ensure()
    {
        foreach (string dir in new[] { Root, Mods, Icons }) Directory.CreateDirectory(dir);
    }
}

public static class Store
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static T Load<T>(string path) where T : new()
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T() : new T(); }
        catch (Exception e) { Log.Error("Lecture de " + path, e); return new T(); }
    }

    /// <summary>Écriture atomique : fichier temporaire puis remplacement.</summary>
    public static void Save<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options), new UTF8Encoding(false));
            File.Move(tmp, path, true);
        }
        catch (Exception e) { Log.Error("Écriture de " + path, e); }
    }
}

public static class Log
{
    private static readonly object Gate = new();
    public static void Info(string message) => Write("INFO", message);
    public static void Error(string context, Exception e) => Write("ERREUR", $"{context} : {e.GetType().Name} : {e.Message}");

    private static void Write(string level, string message)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                if (File.Exists(AppPaths.LogFile) && new FileInfo(AppPaths.LogFile).Length > 1_000_000) File.Delete(AppPaths.LogFile);
                File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}");
            }
            catch { }
        }
    }
}

public static class Fmt
{
    /// <summary>Tailles comme le Finder (unités décimales) sur Mac, comme l'Explorateur (binaires) ailleurs.</summary>
    public static string Bytes(double bytes)
    {
        double k = Platform.Mac ? 1000 : 1024, a = Math.Abs(bytes);
        if (a >= k * k * k * k) return $"{bytes / (k * k * k * k):0.00} To";
        if (a >= k * k * k) return $"{bytes / (k * k * k):0.0} Go";
        if (a >= k * k) return $"{bytes / (k * k):0} Mo";
        if (a >= k) return $"{bytes / k:0} Ko";
        return $"{bytes:0} o";
    }

    public static string ShortHash(string text)
    {
        uint h = 2166136261;
        foreach (char c in text) { h ^= c; h *= 16777619; }
        return h.ToString("x8");
    }
}

public class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

// ───────────── Modèles ─────────────
public class Game
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Identifiant Steam, ou vide pour un jeu ajouté à la main.</summary>
    public string SteamAppId { get; set; } = "";
    public string InstallDir { get; set; } = "";
    /// <summary>Application ou exécutable à ouvrir (jeux ajoutés à la main).</summary>
    public string LaunchPath { get; set; } = "";
    public string CoverPath { get; set; } = "";
    public DateTime LastPlayed { get; set; }
    [JsonIgnore] public bool IsSteam => SteamAppId.Length > 0;
}

public class Emulator
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    public string Platform { get; set; } = "";
    /// <summary>Sur Mac : le paquet « .app » ; ailleurs : l'exécutable.</summary>
    public string AppPath { get; set; } = "";
    /// <summary>Arguments ; {rom} = chemin du jeu, {romname} = nom sans extension, {romdir} = son dossier, {emudir} = dossier de l'émulateur.</summary>
    public string Args { get; set; } = "\"{rom}\"";
    public string Extensions { get; set; } = "";
    public string Family { get; set; } = "";
    public string IconPath { get; set; } = "";
    /// <summary>Mac : passe le jeu à l'application comme un document à ouvrir, sans arguments.</summary>
    public bool OpenAsDocument { get; set; }
    public List<string> RomFolders { get; set; } = new();
    [JsonIgnore] public int RomCount { get; set; } = -1;
    [JsonIgnore] public bool Exists => Directory.Exists(AppPath) || File.Exists(AppPath);
    [JsonIgnore] public string Summary => Platform + (RomCount < 0 ? "" : RomCount == 0 ? "  ·  aucun jeu" : $"  ·  {RomCount} jeu{(RomCount > 1 ? "x" : "")}");
}

public class AppSettings
{
    public string Theme { get; set; } = "nebuleuse";
    /// <summary>Dossier de Steam s'il n'est pas à l'emplacement habituel.</summary>
    public string SteamPath { get; set; } = "";
    public List<Game> ManualGames { get; set; } = new();
    public List<Emulator> Emulators { get; set; } = new();
    public bool EmulatorsScanned { get; set; }
    public bool AutoUpdate { get; set; }
}
