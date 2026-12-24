using AstraHub.Core;
using AstraHub.Services;

// dotnet test utilise son propre hôte. Seul le processus enfant entre ici.
internal static class CrashWorker
{
    public static int Main(string[] args)
    {
        if (args is ["--mods", "copy" or "restore"]) return Mods(args[1] == "restore");
        if (args is not ["--interrupt", "apply" or "active" or "restore"]) return 2;
        Log.Redirect = Path.Combine(Environment.CurrentDirectory, "worker.log");
        string journal = Path.GetFullPath("boost.json");
        Amd.Value = -5;
        if (args[1] == "apply")
        {
            App.Settings.Adaptive = true;
            App.GameBoost.Starting = () => Pause(Amd.Value);
            new BoostService(journal).Apply();
            return 3;
        }
        OldJournal(journal);
        if (args[1] == "active") Pause(Amd.Value);
        Amd.AfterWrite = Pause;
        new BoostService(journal).RecoverIfNeeded();
        Thread.Sleep(Timeout.Infinite);
        return 4;
    }

    /// <summary>Super Boost resté actif depuis la 2.32, qui avait monté la puissance de la carte de -5 à +15 %.</summary>
    internal static void OldJournal(string journal, bool adaptive = false)
    {
        Store.SaveJournal(journal, new BoostState { AppliedAt = DateTime.Now, Adaptive = adaptive, GpuPower = [new() { Key = "gpu", Name = "Test", Value = -5 }] });
        Amd.Value = 15;
    }

    // Le premier fichier est écrit à moitié, puis le parent tue le processus.
    private static int Mods(bool restore)
    {
        Log.Redirect = Path.Combine(Environment.CurrentDirectory, "worker.log");
        var manager = new ModManager(new AstraHub.Models.Game("test", Path.GetFullPath("game")), Environment.CurrentDirectory);
        if (restore) manager.SetEnabled(manager.State.Mods[0], true);
        Recovery.Copy = (source, dest) =>
        {
            // Les sauvegardes passent aussi par ici : seul le dossier du jeu est interrompu.
            if (!dest.StartsWith(Path.GetFullPath("game"))) { File.Copy(source, dest, true); return; }
            byte[] bytes = File.ReadAllBytes(source);
            File.WriteAllBytes(dest, bytes[..(bytes.Length / 2)]);
            Pause(1);
        };
        if (restore) manager.RestoreOriginal(); else manager.SetEnabled(manager.State.Mods[0], true);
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
