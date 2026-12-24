// Adaptateurs de test. Aucune option Windows active, aucun accès au pilote ou aux données de l'utilisateur.
namespace AstraHub.Models
{
    public class Observable { protected void Set(ref bool field, bool value) => field = value; }
    public record Game(string Id, string InstallDir)
    {
        public string ExePath => "";
        public string[] Executables => [];
        public bool IsRunning => false;
    }
}

namespace AstraHub.Services
{
    using Models;
    public record SaveSource(string Path, bool IsDir, string Name);
    public record SaveTarget(string Key, string Name)
    {
        public Game? Game => null;
        public EmuGame? Emu => null;
        public static SaveTarget Of(object game) => throw new NotSupportedException();
    }
    public record EmuGame(string Key, List<Copy> Copies);
    public record Copy(Game Emulator);
    static class EmuLibrary { public static List<EmuGame> Last => []; }
    static class SaveFinder
    {
        public static List<SaveSource> Sources = [];
        public static List<SaveSource> Find(SaveTarget t) => Sources;
        public static bool TooBroad(string path, SaveTarget t) => true;
        public static Task PrepareAsync(List<Game> games, bool use) => Task.CompletedTask;
    }
    static class ProcessUtil
    {
        public static bool IsUnder(string path, string root) => path.StartsWith(root + Path.DirectorySeparatorChar);
        public static bool IsSafeGameDir(string path) => IsUnder(path, Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar));
        public static string? GetPath(int id) => null;
    }
    static class App
    {
        public static readonly Options Settings = new();
        public static readonly LibraryStub Library = new();
        public static readonly MonitorStub GameBoost = new();
        public static readonly LauncherStub Launcher = new();
        public static void Toast(string message, bool error = false) { }
        public static (long Freed, int Trimmed) CleanRam() => throw new NotSupportedException();
    }
    class LibraryStub { public Game[] Snapshot() => []; }
    class LauncherStub { public Dictionary<int,string> RunningPids => []; }
    class MonitorStub { public Action? Starting; public void Start(string owner, BoostService service) { if (!service.Adaptive) throw new NotSupportedException(); Starting?.Invoke(); } public void Stop(string owner) {} }
    record Option(string Name, bool Enabled);
    class Options
    {
        public bool Adaptive { get; set; }
        public Options Boost => this;
        public Options Saves => this;
        public bool GameFocus => false;
        public bool BackgroundEco => false;
        public bool StandbyPurge => false;
        public bool PowerPlan => false;
        public bool GameMode => false;
        public bool DisableGameDvr => false;
        public bool GpuPreference => false;
        public bool FreeRam => false;
        public bool StopServices => false;
        public bool CloseApps => false;
        public bool RelaunchApps => false;
        public Option[] Services => [];
        public Option[] Apps => [];
        public string Folder = "";
        public int Keep => 4;
        public int MaxMb => 10;
        public string[] Excluded => [];
        public bool Auto => false;
        public bool UseList => false;
    }
    static class Admin
    {
        public static bool IsElevated => false;
        public static bool StartUnelevated(string path, string args, string? folder) => throw new NotSupportedException();
    }
    record PcProfile(string Cpu) { public static PcProfile Current => new(""); }
    static class RamCleaner { public static string[] Critical => []; }
    class PlaySession { public string Key = "", Name = ""; public DateTime Start; public PerfReport? Perf; }
    class PerfReport { public double Minutes, Fps, LatencyMs; public string? Display, FrameGenOn; public bool Latency; }
    record Card(string Key, string Target, int Value, int Max);
    static class Amd
    {
        public static bool Available => true;
        public static int Value;
        public static bool Offline;
        public static bool DisconnectAfterWrite;
        public static Action<int>? AfterWrite;
        public static List<Card> ReadPowerLimits() => Offline ? [] : [new("gpu", "Test", Value, 15)];
        public static bool WritePowerLimit(string key, int value)
        {
            Value = value;
            AfterWrite?.Invoke(value);
            Offline = DisconnectAfterWrite;
            return true;
        }
    }
}
