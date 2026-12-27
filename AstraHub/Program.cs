namespace AstraHub;

/// <summary>Point d'entrée d'AstraHub.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Blindage contre les bibliothèques et injections étrangères, avant que quoi que ce soit d'autre ne se charge.
        Core.Shield.Harden();
        // Lancé par Chrome, Edge ou Brave comme hôte du pont AstraBlocker : un message lu, une réponse, puis fin.
        // Rien d'autre ne démarre (ni fenêtre, ni élévation, ni contact avec l'AstraHub déjà ouvert).
        if (Services.BlockerBridge.IsHostCall(args)) return Services.BlockerBridge.RunHost(args);
        // Jeu à lancer en administrateur : demande UAC de Windows faite par un petit AstraHub sans droits (voir Admin.StartWithUacPrompt).
        if (args.Length == 4 && args[0] == Core.Admin.AdminLaunchArg) return Core.Admin.RunAdminLaunch(args);
        // Module de la barre des tâches : chargé dans l'Explorateur par un petit AstraHub sans droits (voir TaskbarLook.Load).
        if (args.Length == 3 && args[0] == Services.TaskbarLook.LoadArg) return Services.TaskbarLook.RunLoader(args);
        // Désinstallation : le moteur de son quitte Windows et tout ce qu'il avait changé est remis.
        if (args.Length == 1 && args[0] == Services.SoundEngine.RemoveArg) return Services.SoundEngine.RunRemove();
        // Pendant l'initialisation de WPF, lire uniquement les réglages d'une nouvelle session.
        // Les auxiliaires et la relance après incident gardent leur propre ordre de démarrage.
        Task<Models.AppSettings>? settings = null;
        if (args.All(arg => arg is "--no-elevate" or "--elevated" or "--background") &&
            !Core.InstanceSignal.MainRunning())
            settings = Task.Run(() => Core.Store.LoadProfile<Models.AppSettings>(Core.AppPaths.Settings));
        var app = new App { StartupSettings = settings };
        // Les ressources XAML sont chargées au premier affichage, y compris pour un overlay.
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        return app.Run();
    }
}
