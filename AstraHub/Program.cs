namespace AstraHub;

/// <summary>Point d'entrée d'AstraHub.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Lancé par Chrome, Edge ou Brave comme hôte du pont AstraBlocker : un message lu, une réponse, puis fin.
        // Rien d'autre ne démarre (ni fenêtre, ni élévation, ni contact avec l'AstraHub déjà ouvert).
        if (Services.BlockerBridge.IsHostCall(args)) return Services.BlockerBridge.RunHost(args);
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
