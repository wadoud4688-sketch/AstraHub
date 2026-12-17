using AstraHub.Core;
using AstraHub.Services;

// dotnet test utilise son propre hôte. Seul le processus enfant entre ici.
internal static class CrashWorker
{
    public static int Main(string[] args)
    {
        if (args is not ["--interrupt", "apply" or "active" or "restore"]) return 2;
        Log.Redirect = Path.Combine(Environment.CurrentDirectory, "worker.log");
        var boost = new BoostService(Path.GetFullPath("boost.json"));
        Amd.Value = -5;
        if (args[1] == "apply") Amd.AfterWrite = Pause;
        boost.Apply();
        if (boost.Status != BoostStatus.Active) return 3;
        if (args[1] == "active") Pause(Amd.Value);
        Amd.AfterWrite = Pause;
        boost.Restore();
        return 4;
    }

    // Transmettre l'état du pilote simulé puis attendre l'arrêt forcé par le parent.
    private static void Pause(int value)
    {
        Console.WriteLine(value);
        Console.Out.Flush();
        Console.ReadLine();
        Environment.Exit(5);
    }
}
