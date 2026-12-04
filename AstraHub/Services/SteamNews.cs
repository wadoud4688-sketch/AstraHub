using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Une annonce officielle d'un jeu Steam (mise à jour, correctif, événement…).</summary>
public sealed record NewsItem(string Title, DateTime Date, string Text, string Url, bool Patch)
{
    public string When
    {
        get
        {
            var days = (DateTime.Now - Date).TotalDays;
            return days < 1 ? "aujourd'hui" : days < 2 ? "hier" : days < 30 ? $"il y a {(int)days} jours" : Date.ToString("d MMMM yyyy");
        }
    }
}

/// <summary>
/// Annonces officielles des développeurs sur Steam (notes de mise à jour comprises), par le service public de Steam :
/// aucun compte ni clé. Seul le numéro du jeu sur Steam est envoyé. Gardées 30 minutes en mémoire.
/// Les annonces sont écrites par les développeurs, le plus souvent en anglais.
/// </summary>
public static class SteamNews
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, (DateTime At, List<NewsItem> Items)> Cache = new();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"AstraHub/{App.VersionLabel} (Windows)");
        return client;
    }

    /// <summary>Dernières annonces d'un jeu (les plus récentes d'abord). Lève une exception si Steam ne répond pas.</summary>
    public static async Task<List<NewsItem>> GetAsync(string appId, int count = 8)
    {
        if (!Regex.IsMatch(appId, @"^\d{1,10}$")) return new();
        lock (Cache)
            if (Cache.TryGetValue(appId, out var hit) && DateTime.Now - hit.At < TimeSpan.FromMinutes(30)) return hit.Items;
        string url = $"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appId}&count={count}&maxlength=700&feeds=steam_community_announcements&format=json";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        var items = new List<NewsItem>();
        if (doc.RootElement.TryGetProperty("appnews", out var news) && news.TryGetProperty("newsitems", out var list))
            foreach (var n in list.EnumerateArray())
            {
                string title = Clean(n.TryGetProperty("title", out var t) ? t.GetString() : null);
                if (title.Length == 0) continue;
                var date = DateTimeOffset.FromUnixTimeSeconds(n.TryGetProperty("date", out var d) ? d.GetInt64() : 0).LocalDateTime;
                string link = n.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                if (!link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) link = $"https://store.steampowered.com/news/app/{appId}";
                bool patch = n.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array
                    && tags.EnumerateArray().Any(x => x.GetString() is "patchnotes")
                    || Regex.IsMatch(title, @"\b(patch|hotfix|mise à jour|correctif)\b", RegexOptions.IgnoreCase);
                items.Add(new NewsItem(title, date, Clean(n.TryGetProperty("contents", out var c) ? c.GetString() : null), link, patch));
            }
        items = items.OrderByDescending(i => i.Date).ToList();
        lock (Cache) Cache[appId] = (DateTime.Now, items);
        return items;
    }

    /// <summary>Annonces déjà chargées (sans réseau), ou null.</summary>
    public static List<NewsItem>? Cached(string appId)
    {
        lock (Cache) return Cache.TryGetValue(appId, out var hit) && DateTime.Now - hit.At < TimeSpan.FromMinutes(30) ? hit.Items : null;
    }

    /// <summary>Texte brut : balises (HTML, BBCode de Steam) et images retirées, espaces resserrés.</summary>
    private static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = Regex.Replace(text, @"\{STEAM_CLAN_IMAGE\}\S*|\[img\].*?\[/img\]", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"<[^>]+>|\[/?[a-z0-9*]+(=[^\]]*)?\]", " ", RegexOptions.IgnoreCase);
        text = WebUtility.HtmlDecode(text).Replace(' ', ' ');
        return Regex.Replace(text, @"\s+", " ").Trim();
    }
}
