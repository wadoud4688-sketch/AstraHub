using AstraHub.Core;
using Xunit;

public class WordingTests
{
    [Theory]
    [InlineData(0, "0 fichier oublié")]
    [InlineData(1, "1 fichier oublié")]
    [InlineData(2, "2 fichiers oubliés")]
    [InlineData(1200, "1200 fichiers oubliés")]
    public void TextAgreesWithItsNumber(long count, string expected) => Assert.Equal(expected, Fmt.Agree(count, $"{count} fichier(s) oublié(s)"));

    [Fact]
    public void PluralInXAndProgramFilesAreKeptApart()
    {
        Assert.Equal("3 jeux dans C:\\Program Files (x86)", Fmt.Agree(3, "3 jeu(x) dans C:\\Program Files (x86)"));
        Assert.Equal("1 jeu dans la bibliothèque.", Fmt.Agree(1, "1 jeu(x) dans la bibliothèque."));
    }
}
