using System.Runtime.CompilerServices;

/// <summary>
/// Aucun test n'écrit dans le vrai journal de l'utilisateur : dès le chargement, tout part dans un fichier temporaire. Un test
/// qui a son propre fichier remet <see cref="Default"/> à la fin, jamais null.
/// </summary>
static class TestLog
{
    internal static readonly string Default = Path.Combine(Path.GetTempPath(), $"astrahub-tests-{Environment.ProcessId}.log");

    [ModuleInitializer]
    internal static void Start() => AstraHub.Core.Log.Redirect = Default;
}
