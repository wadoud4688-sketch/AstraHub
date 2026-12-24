using System.Runtime.CompilerServices;
using AstraHub.Core;

namespace AstraHub.Tests;

/// <summary>Avant le premier test : les messages vont dans un fichier temporaire, jamais dans le journal de l'utilisateur.</summary>
internal static class TestLog
{
    [ModuleInitializer]
    internal static void Redirect() => Log.Redirect = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"astrahub-tests-{Environment.ProcessId}.log");
}
