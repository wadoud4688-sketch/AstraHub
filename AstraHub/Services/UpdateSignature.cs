using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AstraHub.Services;

/// <summary>
/// Signature des mises à jour. L'empreinte donnée par GitHub prouve que le téléchargement est intact, pas qui l'a publié : avec le
/// compte GitHub, n'importe qui pourrait remplacer le setup et son empreinte. Chaque version est donc signée sur l'ordinateur de
/// l'auteur, avec une clé qui n'est jamais sur GitHub (tools/AstraBlockerYouTube/signer.cjs). Sans signature valable pour cette version, cette
/// taille et cette empreinte, rien n'est proposé, téléchargé ni installé.
/// </summary>
public static class UpdateSignature
{
    /// <summary>Clé publique acceptée (ECDSA P-256), en base64url.</summary>
    public sealed record Key(string Id, string X, string Y);

    /// <summary>Ce que l'auteur a signé.</summary>
    public sealed record Signed(string Version, long Size, string Sha256, string KeyId);

    /// <summary>Changer de clé : une version signée par l'ancienne apporte la nouvelle, l'ancienne est retirée à la version suivante.</summary>
    public static readonly IReadOnlyList<Key> Keys = [new("fc0a9c76", "BMPeSwgPyEWnZ2jO07wVfWYADHcw3WXMr1aK_32wbfE", "7iz5AN1u-vWzDaFzkUjghUpLlu0W_x41YkuukgCC06A")];

    /// <summary>Fichier joint à la release : le nom du setup suivi de « .sig ».</summary>
    public const string Suffix = ".sig";
    public const int MaxLength = 2048;

    /// <summary>Texte signé. Son en-tête empêche de réutiliser ici une signature faite pour autre chose (réparations d'AstraBlocker).</summary>
    public static byte[] Message(string version, long size, string sha256) =>
        Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"AstraHub/maj/1\n{version}\n{size}\n{sha256}"));

    /// <summary>Lit et vérifie un fichier .sig ; null s'il est mal formé ou si aucune clé acceptée ne l'a signé.</summary>
    public static Signed? Read(string text, IReadOnlyList<Key>? keys = null)
    {
        if (text.Length is 0 or > MaxLength) return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.GetProperty("v").GetInt32() != 1) return null;
            string version = root.GetProperty("version").GetString() ?? "", sha256 = root.GetProperty("sha256").GetString() ?? "", sig = root.GetProperty("sig").GetString() ?? "";
            long size = root.GetProperty("taille").GetInt64();
            if (!Regex.IsMatch(version, @"\A[0-9]{1,4}\.[0-9]{1,4}(\.[0-9]{1,4})?\z") || !Regex.IsMatch(sha256, @"\A[0-9a-f]{64}\z") || !Regex.IsMatch(sig, @"\A[A-Za-z0-9_-]{86}\z") || size <= 0) return null;
            byte[] signature = FromBase64Url(sig), message = Message(version, size, sha256);
            foreach (var key in keys ?? Keys)
            {
                using var ec = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = FromBase64Url(key.X), Y = FromBase64Url(key.Y) } });
                if (ec.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return new Signed(version, size, sha256, key.Id);
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or CryptographicException) { }
        return null;
    }

    private static byte[] FromBase64Url(string text) => Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='));
}
