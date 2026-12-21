using System.Text;
using AstraHub.Services;
using Xunit;

public sealed class ExtensionVersionTests
{
    [Theory]
    [InlineData("1.7.2", "1.4.3", false)]
    [InlineData("1.7.3", "1.7.2", false)]
    [InlineData("1.7.1", "1.7.2", true)]
    [InlineData(null, "1.5.1", true)]       // dossier vide : on écrit
    [InlineData("1.4.3", "1.5.1", true)]    // mise à jour
    [InlineData("1.5.1", "1.5.1", true)]    // même version : on resynchronise
    [InlineData("1.5.1", "1.4.3", false)]   // le cas de l'écran noir : jamais de retour à la 1.4.3
    [InlineData("1.10", "1.9.9", false)]    // comparaison nombre par nombre, pas en texte
    [InlineData("1.5.1.1", "1.5.1", false)]
    [InlineData("1.5", "1.5.0", true)]
    [InlineData("2.0-beta", "1.5.1", false)] // version inconnue : on n'y touche pas
    [InlineData("1.4.3", "?", false)]        // manifeste embarqué illisible : on n'écrit rien
    public void NeverDowngrades(string? there, string ours, bool expected) =>
        Assert.Equal(expected, ExtensionVersion.MayReplace(there, ours));

    [Fact]
    public void ReadsTheFolderManifest()
    {
        var dir = Directory.CreateTempSubdirectory("astra-ext-");
        try
        {
            Assert.Null(ExtensionVersion.ReadIn(dir.FullName));
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), "{ \"manifest_version\": 3, \"version\": \"1.5.1\" }", Encoding.UTF8);
            Assert.Equal("1.5.1", ExtensionVersion.ReadIn(dir.FullName));   // avec marque d'ordre (Bloc-notes)
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), "{ \"version\": \"1.5.2\" }", new UTF8Encoding(false));
            Assert.Equal("1.5.2", ExtensionVersion.ReadIn(dir.FullName));
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), "{ abîmé");
            Assert.Null(ExtensionVersion.ReadIn(dir.FullName));
        }
        finally { dir.Delete(true); }
    }
}
