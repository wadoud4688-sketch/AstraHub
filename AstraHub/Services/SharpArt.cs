using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>
/// Images de Steam deux fois plus fines, pour le mode canapé. Le cache local de Steam ne garde que des jaquettes de 300 × 450 et des
/// fonds de 1920 × 620 : en grand, ils sont flous. Les serveurs publics de Steam ont les mêmes images en double, à la même adresse
/// suivie de « _2x ». Chacune est téléchargée une fois, pour les jeux regardés seulement, et gardée dans covers\hd. Seul le numéro
/// public du jeu est envoyé (son nom, s'il vient d'ailleurs que Steam, comme pour sa pochette).
/// </summary>
internal static class SharpArt
{
    /// <summary>Place gardée sur le disque : au-delà, les plus anciennes images sont effacées.</summary>
    private const long Budget = 300L << 20;
    private const int MaxImage = 12 << 20;
    /// <summary>Une image d'au moins cette largeur est déjà assez fine pour une jaquette.</summary>
    private const int SmallCover = 400;

    private static readonly ConcurrentDictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Task<bool>> Running = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Slots = new(3);
    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(App.WebAgent() + " (Windows)");
        return client;
    });

    /// <summary>Remplace le téléchargement dans un test : adresse → octets, ou null.</summary>
    internal static Func<string, Task<byte[]?>>? FetchOverride;

    /// <summary>Dossier imposé par un test.</summary>
    internal static string? FolderOverride;

    private static string Folder => FolderOverride ?? Path.Combine(AppPaths.Covers, "hd");
    private static string FileOf(string path) => Path.Combine(Folder, Fmt.ShortHash(path.ToLowerInvariant()) + Path.GetExtension(path).ToLowerInvariant());

    /// <summary>L'image fine si elle est déjà là, sinon l'image d'origine. Le disque n'est consulté que la première fois.</summary>
    public static string Best(string path) => path.Length == 0 ? path : Known.GetOrAdd(path, p => FileOf(p) is var file && File.Exists(file) ? file : p);

    // « 1091500\6399de…\library_capsule.jpg », « 730\library_600x900.jpg », ou l'ancien « 730_library_600x900.jpg ».
    private static readonly Regex Cached = new(@"\\librarycache\\(?<app>\d+)(?:\\(?:(?<hash>[0-9a-f]{40})\\)?|_)(?<name>library_600x900|library_capsule|library_hero|logo)\.(?<ext>jpg|png)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    /// <summary>Adresse publique de la version fine d'une image du cache de Steam, ou null.</summary>
    internal static string? UrlOf(string path)
    {
        if (Cached.Match(path) is not { Success: true } m) return null;
        string end = m.Groups["name"].Value.ToLowerInvariant() + "_2x." + m.Groups["ext"].Value.ToLowerInvariant();
        return m.Groups["hash"].Success ? $"https://shared.steamstatic.com/store_item_assets/steam/apps/{m.Groups["app"].Value}/{m.Groups["hash"].Value.ToLowerInvariant()}/{end}" : CoverUrl(m.Groups["app"].Value, end);
    }

    private static string CoverUrl(string app, string end = "library_600x900_2x.jpg") => $"https://cdn.cloudflare.steamstatic.com/steam/apps/{app}/{end}";

    /// <summary>
    /// Va chercher la version fine d'une image. Vrai si elle vient d'arriver. <paramref name="name"/> : nom du jeu, pour une pochette
    /// trouvée par son nom (jeu installé hors de Steam).
    /// </summary>
    public static Task<bool> FetchAsync(string path, string name = "")
    {
        if (path.Length == 0 || !App.Settings.DownloadCovers || !Best(path).Equals(path, StringComparison.OrdinalIgnoreCase)) return Task.FromResult(false);
        // Une seule demande par image et par session : la suivante reçoit la même réponse, « déjà vu ».
        bool first = false;
        var task = Running.GetOrAdd(path, p => { first = true; return Task.Run(() => Fetch(p, name)); });
        return first || !task.IsCompleted ? task : Task.FromResult(false);
    }

    private static async Task<bool> Fetch(string path, string name)
    {
        await Slots.WaitAsync();
        try
        {
            string file = FileOf(path), none = Path.ChangeExtension(file, ".non");
            if (File.Exists(none) && DateTime.UtcNow - File.GetLastWriteTimeUtc(none) < TimeSpan.FromDays(30)) return false;
            int width = WidthOf(path);
            if (width == 0) return false;
            string? url = UrlOf(path);
            if (url == null)
            {
                if (name.Length == 0 || width >= SmallCover || !path.StartsWith(AppPaths.Covers, StringComparison.OrdinalIgnoreCase)) return false;
                if (await LibraryService.SteamAppIdByNameAsync(Http.Value, name) is not { } app) return false;
                url = CoverUrl(app);
            }
            Directory.CreateDirectory(Folder);
            string part = file + ".part";
            if (!await Download(url, part)) { File.WriteAllText(none, ""); return false; }   // Steam ne l'a pas : redemandée dans un mois
            if (WidthOf(part) <= width) { File.Delete(part); File.WriteAllText(none, ""); return false; }
            File.Move(part, file, true);
            Known[path] = file;
            Trim();
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { return false; }   // hors ligne : l'image d'origine reste
        catch (Exception e) { Log.Error("Image fine de Steam", e); return false; }
        finally { Slots.Release(); }
    }

    /// <summary>
    /// Faux : l'image n'existe pas chez Steam. Une panne passagère lève une erreur : elle sera redemandée à la prochaine ouverture.
    /// Écrite au fil de l'eau : une image entière en mémoire de .NET déclenchait un nettoyage complet.
    /// </summary>
    private static async Task<bool> Download(string url, string part)
    {
        if (FetchOverride != null)
        {
            if (await FetchOverride(url) is not { } data) return false;
            await File.WriteAllBytesAsync(part, data);
            return true;
        }
        using var reply = await Http.Value.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if ((int)reply.StatusCode is 403 or 404) return false;
        reply.EnsureSuccessStatusCode();
        if (reply.Content.Headers.ContentType?.MediaType?.StartsWith("image", StringComparison.OrdinalIgnoreCase) != true || reply.Content.Headers.ContentLength is null or > MaxImage) return false;
        await using var target = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1, true);
        await reply.Content.CopyToAsync(target);
        return true;
    }

    private static int WidthOf(string path) => SizeOf(path).Width;

    /// <summary>Taille d'une image sans la décoder ; zéro si elle est illisible.</summary>
    internal static (int Width, int Height) SizeOf(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0] is var frame ? (frame.PixelWidth, frame.PixelHeight) : default;
        }
        catch { return default; }
    }

    private static void Trim()
    {
        var files = new DirectoryInfo(Folder).GetFiles().Where(f => f.Extension is ".jpg" or ".png").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        long total = 0;
        foreach (var f in files)
            if ((total += f.Length) > Budget)
                try { f.Delete(); foreach (var k in Known.Where(k => k.Value == f.FullName)) Known.TryRemove(k); } catch (IOException) { }
    }
}
