using System.IO;
using System.Text.Json;
using AstraHub.Models;

namespace AstraHub.Services;

public sealed record StoryProgress(int Completed, int Total)
{
    public double Fraction => Total > 0 ? Math.Clamp((double)Completed / Total, 0, 1) : 0;
    public string Label => $"Histoire · {Fraction * 100:0} %";
    internal string? Source { get; init; }
    public string Detail => Source ?? $"Campagne principale · {Completed} jalons sur {Total} dans la dernière sauvegarde. Chaque jalon compte autant, quelle que soit sa durée.";

    internal static bool IsCyberpunk(Game game) => game.SteamAppId == "1091500" ||
        string.Equals(Path.GetFileName(game.ExePath), "Cyberpunk2077.exe", StringComparison.OrdinalIgnoreCase);

    internal static string CyberpunkFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Saved Games", "CD Projekt Red", "Cyberpunk 2077");

    internal static StoryProgress? ReadLatest(string folder)
    {
        try
        {
            var root = new DirectoryInfo(folder);
            if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            FileInfo? newest = null;
            foreach (var slot in root.EnumerateDirectories())
            {
                if (slot.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                foreach (var file in slot.EnumerateFiles("metadata*.json"))
                    if (newest == null || file.LastWriteTimeUtc > newest.LastWriteTimeUtc) newest = file;
            }
            // Ne pas se rabattre sur une ancienne partie si la dernière est illisible.
            if (newest == null || newest.Name != "metadata.9.json" ||
                newest.Attributes.HasFlag(FileAttributes.ReparsePoint) || newest.Length is 0 or > 1048576) return null;
            using var input = newest.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var doc = JsonDocument.Parse(input);
            return FromMetadata(doc.RootElement);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    // Groupes de quêtes de base, indépendants de l'ordre des branches. Les variantes
    // de l'introduction et les épilogues alternatifs comptent chacun pour un seul jalon.
    private static readonly string[] Groups =
        ["q000", "q001", "q003", "q004", "q005", "q101", "q103", "q104", "q105", "q110", "q112"];

    internal static StoryProgress? FromMetadata(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Data", out var data) ||
            data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("metadata", out var meta) ||
            meta.ValueKind != JsonValueKind.Object || !meta.TryGetProperty("finishedQuests", out var quests) ||
            quests.ValueKind != JsonValueKind.String) return null;
        var done = quests.GetString()!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        if (!done.Contains("q000")) return null;
        int count = Groups.Count(done.Contains);
        if (done.Overlaps(["q201", "q202", "q203", "q204"])) count++;
        return new(count, Groups.Length + 1);
    }
}
