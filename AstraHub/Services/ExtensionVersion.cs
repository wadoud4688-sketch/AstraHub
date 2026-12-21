using System.Text.Json;

namespace AstraHub.Services;

/// <summary>
/// Versions d'AstraBlocker. AstraHub réécrit l'extension dans chaque dossier que les navigateurs chargent : il ne doit
/// jamais y remettre une version plus ancienne que celle qui s'y trouve (une 1.5.1 installée à la main était remplacée
/// par la 1.4.3 embarquée à chaque démarrage, et l'écran noir de YouTube revenait). Sans dépendance, pour les tests.
/// </summary>
public static class ExtensionVersion
{
    /// <summary>Version d'un manifeste, ou null s'il est illisible.</summary>
    public static string? Read(byte[] manifest)
    {
        // Un manifeste enregistré avec une marque d'ordre (Bloc-notes) reste lisible : sinon il passerait pour abîmé et
        // serait remplacé, même par une version plus ancienne.
        ReadOnlyMemory<byte> data = manifest is [0xEF, 0xBB, 0xBF, ..] ? manifest.AsMemory(3) : manifest;
        try { return JsonDocument.Parse(data).RootElement.GetProperty("version").GetString(); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { return null; }
    }

    /// <summary>Version de l'extension présente dans un dossier, ou null (dossier vide, manifeste absent ou illisible).</summary>
    public static string? ReadIn(string dir)
    {
        try
        {
            string path = Path.Combine(dir, "manifest.json");
            return File.Exists(path) ? Read(File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Vrai si la version embarquée (<paramref name="ours"/>) peut remplacer le code d'un dossier qui contient
    /// <paramref name="there"/> : dossier vide ou manifeste illisible (on le répare), version égale ou plus ancienne.
    /// Une version plus récente, ou une version qu'on ne sait pas comparer, est laissée telle quelle.
    /// </summary>
    public static bool MayReplace(string? there, string? ours)
    {
        if (string.IsNullOrWhiteSpace(there)) return true;
        if (Parse(ours) is not { } mine) return false;
        return Parse(there) is { } theirs && theirs <= mine;
    }

    // Chrome accepte de 1 à 4 nombres (« 1 », « 1.5 », « 1.5.1 », « 1.5.1.2 »), comparés nombre par nombre.
    private static Version? Parse(string? value)
    {
        var parts = (value ?? "").Trim().Split('.');
        if (parts.Length is < 1 or > 4) return null;
        var numbers = new int[4];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out numbers[i])) return null;
        return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
    }
}
