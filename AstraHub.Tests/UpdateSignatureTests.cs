using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AstraHub.Services;
using Xunit;

/// <summary>Une mise à jour n'est acceptée que signée par l'auteur, pour cette version, cette taille et cette empreinte.</summary>
public sealed class UpdateSignatureTests
{
    private static readonly string Sha = new('a', 64);
    private readonly ECDsa _secret = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private static UpdateSignature.Key Public(ECDsa secret)
    {
        var q = secret.ExportParameters(false).Q;
        return new("essai", Base64Url.EncodeToString(q.X), Base64Url.EncodeToString(q.Y));
    }

    private static string Sign(ECDsa secret, byte[] text) => Base64Url.EncodeToString(secret.SignData(text, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    private static string File(string version, long size, string sha, string sig, int v = 1) => JsonSerializer.Serialize(new { v, version, taille = size, sha256 = sha, sig });
    private UpdateSignature.Signed? Read(string text) => UpdateSignature.Read(text, [Public(_secret)]);

    [Fact]
    public void AcceptsWhatTheAuthorSigned()
    {
        var signed = Read(File("2.33", 70_000_000, Sha, Sign(_secret, UpdateSignature.Message("2.33", 70_000_000, Sha))));
        Assert.Equal(new UpdateSignature.Signed("2.33", 70_000_000, Sha, "essai"), signed);
    }

    /// <summary>Fichier produit par le vrai outil (signer.cjs maj), avec une clé jetable : les deux côtés signent le même texte.</summary>
    [Fact]
    public void ReadsTheFileMadeByTheSigningTool()
    {
        var keys = new UpdateSignature.Key[] { new("311b41b5", "Hc4MEWiKZL0Uu6_tt5XL29jC3XWpXFQ0IDhCEJgf0TE", "XV3LZ8ifASnS1CWNDMmwYoAYsae4RJk7XqXUz7dPLRw") };
        string text = File("2.32.2", 5, "8fb6d5f37e8055ce720bd0b1d56587f88c0071f285966ba17e72b2b12672aa73", "y30gydiQRKdW-gMLD5lKBqO8oRZhhr_1aq-kNX-s7E1hcCwC1o8nuZ69GyEfEaKCtSB6eztXsFyBYPYYSxB7yQ");
        Assert.Equal("2.32.2", UpdateSignature.Read(text, keys)?.Version);
        Assert.Null(UpdateSignature.Read(text));   // la clé jetable n'est pas celle d'AstraHub
    }

    [Fact]
    public void RefusesAnyChange()
    {
        string sig = Sign(_secret, UpdateSignature.Message("2.33", 1000, Sha));
        Assert.NotNull(Read(File("2.33", 1000, Sha, sig)));
        Assert.Null(Read(File("2.34", 1000, Sha, sig)));
        Assert.Null(Read(File("2.33", 1001, Sha, sig)));
        Assert.Null(Read(File("2.33", 1000, new('b', 64), sig)));
        Assert.Null(Read(File("2.33", 1000, Sha, (sig[0] == 'A' ? "B" : "A") + sig[1..])));
        Assert.Null(Read(File("2.33", 1000, Sha, sig, v: 2)));
    }

    [Fact]
    public void RefusesAnotherKeyOrAnotherPurpose()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] text = UpdateSignature.Message("2.33", 1000, Sha);
        Assert.Null(Read(File("2.33", 1000, Sha, Sign(other, text))));
        // Même clé, mais signature faite pour les réparations d'AstraBlocker.
        byte[] repairs = Encoding.UTF8.GetBytes("AstraBlocker/reparations/1" + Encoding.UTF8.GetString(text)["AstraHub/maj/1".Length..]);
        Assert.Null(Read(File("2.33", 1000, Sha, Sign(_secret, repairs))));
    }

    [Fact]
    public void RefusesUnreadableFiles()
    {
        string sig = Sign(_secret, UpdateSignature.Message("2.33", 1000, Sha));
        foreach (string text in new[] { "", "null", "[]", "{}", "{", "\"2.33\"", "Not Found", File("2.33\n", 1000, Sha, sig), File("2.33", -1, Sha, sig), File("2.33", 1000, Sha.ToUpperInvariant(), sig),
                     File("2.33", 1000, Sha, ""), File("2.33", 1000, Sha, new('A', 86)), File("2.33", 1000, Sha, sig) + new string(' ', UpdateSignature.MaxLength),
                     "{\"v\":\"1\"}", "{\"v\":1,\"version\":2.33,\"taille\":\"1\",\"sha256\":null,\"sig\":[]}", "{\"v\":1,\"version\":\"2.33\",\"taille\":1e99,\"sha256\":\"\",\"sig\":\"\"}" })
            Assert.Null(Read(text));
    }

    [Fact]
    public void ReadsTheSameInEveryLanguage()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "fr-FR", "ar-SA", "fa-IR", "sv-SE" })
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                Assert.Equal($"AstraHub/maj/1\n2.33\n70000000\n{Sha}", Encoding.UTF8.GetString(UpdateSignature.Message("2.33", 70_000_000, Sha)));
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>Changement de clé : les deux sont acceptées le temps d'une version.</summary>
    [Fact]
    public void AcceptsEveryListedKey()
    {
        using var next = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string text = File("2.33", 1000, Sha, Sign(next, UpdateSignature.Message("2.33", 1000, Sha)));
        Assert.Null(Read(text));
        Assert.NotNull(UpdateSignature.Read(text, [Public(_secret), Public(next)]));
        Assert.All(UpdateSignature.Keys, k => { Assert.Equal(43, k.X.Length); Assert.Equal(43, k.Y.Length); });
    }
}
