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
        var app = new App();
        // Les ressources XAML sont chargées au premier affichage, y compris pour un overlay.
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        return app.Run();
    }
}
