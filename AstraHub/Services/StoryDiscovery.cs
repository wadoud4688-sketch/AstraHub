using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using AstraHub.Models;

namespace AstraHub.Services;

// Lecture locale uniquement. Aucun script ni contenu exécutable fourni par les jeux.
internal static class StoryDiscovery
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly string[] PercentKeys = ["completionpercentage", "completionpercent", "progresspercentage", "progresspercent", "percentage", "percent"];
    internal static StoryProgress? Find(Game game)
    {
        try
        {
            if (StoryProgress.IsCyberpunk(game)) return StoryProgress.ReadLatest(StoryProgress.CyberpunkFolder);
            return Read(SaveFinder.Find(SaveTarget.Of(game)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or NotSupportedException or System.Security.SecurityException) { return null; }
    }

    internal static StoryProgress? Read(IEnumerable<SaveSource> sources)
    {
        FileInfo? latest = null;
        int visited = 0;
        bool tied = false;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.System };
        foreach (var source in sources)
        {
            if (!Path.IsPathFullyQualified(source.Path) || source.Path.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            FileSystemInfo root = source.IsDir ? new DirectoryInfo(source.Path) : new FileInfo(source.Path);
            if (!root.Exists || (root.Attributes & options.AttributesToSkip) != 0) continue;
            IEnumerable<FileSystemInfo> entries = root is DirectoryInfo dir ? dir.EnumerateFileSystemInfos("*", options) : [root];
            foreach (var entry in entries)
            {
                if (++visited > 1024) return null;
                if (entry is not FileInfo f || f.Extension.ToLowerInvariant() is not (".json" or ".xml" or ".ini" or ".sav" or ".save" or ".dat")
                    || SaveBackup.IsSettingsFile(f.FullName)) continue;
                if (latest == null || f.LastWriteTimeUtc > latest.LastWriteTimeUtc) { latest = f; tied = false; }
                else if (f.LastWriteTimeUtc == latest.LastWriteTimeUtc &&
                    !f.FullName.Equals(latest.FullName, StringComparison.OrdinalIgnoreCase)) tied = true;
            }
        }
        if (tied || latest == null || latest.Length is 0 or > MaxBytes) return null;
        using var stream = latest.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true);
        return Parse(reader.ReadToEnd(), latest.Extension.Equals(".ini", StringComparison.OrdinalIgnoreCase));
    }

    private static string Key(string name) => name.Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
    private static bool Campaign(string name) => name is "mainstory" or "story" or "campaign" or "maincampaign" or "singleplayercampaign";
    private static bool Container(string name) => name is "data" or "save" or "savedata" or "gamedata" or "player"
        or "playerdata" or "profile" or "stats" or "statistics" or "metadata" or "progress" or "progression";

    internal static StoryProgress? Parse(string text, bool ini = false)
    {
        text = text.Trim();
        if (text.Length is 0 or > MaxBytes || text.Contains('\0')) return null;
        StoryProgress? found = null, chapters = null;
        bool invalid = false;
        void Field(string name, string value, bool campaign)
        {
            if (name.Length > 96) return;
            string key = Key(name);
            bool explicitPercent = false;
            foreach (string suffix in PercentKeys)
            {
                if (!key.EndsWith(suffix, StringComparison.Ordinal)) continue;
                if (Campaign(key[..^suffix.Length]) || campaign && key.Length == suffix.Length) explicitPercent = true;
            }
            value = value.Trim();
            if (!explicitPercent && !(value.EndsWith('%') && (key is "storyprogress" or "campaignprogress" or "mainstoryprogress"
                || campaign && key is "progress" or "completion"))) return;
            if (value.EndsWith('%')) value = value[..^1].Trim();
            if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var pct) ||
                pct is < 0 or > 100) { invalid = true; return; }
            int amount = (int)decimal.Round(pct * 100, 0, MidpointRounding.AwayFromZero);
            if (found != null && found.Completed != amount) invalid = true;
            found = new(amount, 10000) { Source = "Progression de l’histoire indiquée par la sauvegarde du jeu." };
        }
        void Json(JsonElement obj, bool campaign)
        {
            int? completed = null, total = null;
            foreach (var p in obj.EnumerateObject())
            {
                if (p.Name.Length > 96) continue;
                string k = Key(p.Name);
                if (campaign && k is "completedchapters" or "chapterscompleted" or "totalchapters" or "chapterstotal")
                {
                    if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out int n)) continue;
                    if (k is "completedchapters" or "chapterscompleted")
                    {
                        if (completed != null && completed != n) invalid = true;
                        completed = n;
                    }
                    else
                    {
                        if (total != null && total != n) invalid = true;
                        total = n;
                    }
                }
                if (p.Value.ValueKind == JsonValueKind.Object && (Campaign(k) || Container(k)))
                    Json(p.Value, campaign || Campaign(k));
                else if (p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    Field(k, p.Value.ToString(), campaign);
            }
            if (completed is int c && total is int t)
            {
                if (t <= 0 || c < 0 || c > t || chapters != null && (chapters.Completed != c || chapters.Total != t))
                    invalid = true;
                else chapters = new(c, t) { Source = $"Histoire · {c} chapitres terminés sur {t} selon la sauvegarde." };
            }
        }
        void Xml(XElement node, bool campaign, int depth)
        {
            if (depth > 12) return;
            campaign |= Campaign(Key(node.Name.LocalName));
            foreach (var a in node.Attributes()) Field(a.Name.LocalName, a.Value, campaign);
            foreach (var child in node.Elements())
            {
                string k = Key(child.Name.LocalName);
                if (!child.HasElements) Field(k, child.Value, campaign);
                if (Campaign(k) || Container(k)) Xml(child, campaign, depth + 1);
            }
        }
        try
        {
            if (text.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
                Json(doc.RootElement, false);
            }
            else if (text.StartsWith('<'))
            {
                using var xml = XmlReader.Create(new StringReader(text), new XmlReaderSettings
                    { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes });
                var root = XElement.Load(xml);
                string key = Key(root.Name.LocalName);
                if (Container(key) || Campaign(key) || key is "root" or "game") Xml(root, false, 0);
            }
            else if (ini)
            {
                bool campaign = false, allowed = true;
                using var input = new StringReader(text);
                while (input.ReadLine() is { } line)
                {
                    line = line.Trim();
                    if (line.StartsWith('[') && line.EndsWith(']'))
                    {
                        string k = Key(line[1..^1]);
                        campaign = Campaign(k);
                        allowed = campaign || Container(k) || k == "general";
                    }
                    else if (allowed)
                    {
                        int split = line.IndexOf('=');
                        if (split > 0) Field(line[..split], line[(split + 1)..], campaign);
                    }
                }
            }
        }
        catch (Exception e) when (e is JsonException or XmlException) { return null; }
        return invalid ? null : found ?? chapters;
    }
}
