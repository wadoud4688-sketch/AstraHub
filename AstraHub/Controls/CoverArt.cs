using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Core;
using AstraHub.Services;

namespace AstraHub.Controls;

/// <summary>
/// Jaquettes : chargement des images téléchargées, et jaquette provisoire dessinée aux couleurs de la console
/// (bandeau, titre) pour un jeu dont la jaquette officielle est introuvable ou pas encore téléchargée.
/// </summary>
public static class CoverArt
{
    private readonly record struct ImageKey(string Path, long Modified, int Size, bool ByWidth);

    /// <summary>
    /// Images déjà décodées, les plus récentes d'abord, dans une enveloppe de mémoire fixe : les grandes jaquettes du mode
    /// canapé (2 à 6 Mo chacune une fois décodées) ne s'accumulent plus pendant toute la vie d'AstraHub.
    /// </summary>
    private static readonly Dictionary<ImageKey, LinkedListNode<(ImageKey Key, BitmapSource Image, long Bytes)>> Loaded = new();
    private static readonly LinkedList<(ImageKey Key, BitmapSource Image, long Bytes)> Recent = new();
    private static long _loadedBytes;
    internal static long CacheBytes { get { lock (Loaded) return _loadedBytes; } }
    internal const long LoadedBudget = 48L * 1024 * 1024;

    private static BitmapSource? Cached(ImageKey key)
    {
        lock (Loaded)
        {
            if (!Loaded.TryGetValue(key, out var node)) return null;
            Recent.Remove(node);
            Recent.AddFirst(node);
            return node.Value.Image;
        }
    }

    private static void Keep(ImageKey key, BitmapSource image)
    {
        long bytes = (long)image.PixelWidth * image.PixelHeight * Math.Max(4, (image.Format.BitsPerPixel + 7) / 8);
        if (bytes > LoadedBudget / 4) return;   // très grande image : gardée par celui qui l'affiche, pas ici
        lock (Loaded)
        {
            if (bytes > _budget || Loaded.ContainsKey(key)) return;
            Loaded[key] = Recent.AddFirst((key, image, bytes));
            _loadedBytes += bytes;
            TrimLocked();
        }
    }

    internal const long BackgroundBudget = 8L * 1024 * 1024;
    private static long _budget = LoadedBudget;

    internal static void SetBackground(bool background)
    {
        lock (Loaded)
        {
            _budget = background ? BackgroundBudget : LoadedBudget;
            TrimLocked();
        }
    }

    internal static void ReleaseBackgroundCache()
    {
        lock (Loaded)
        {
            if (_budget != BackgroundBudget) return;
            Loaded.Clear();
            Recent.Clear();
            _loadedBytes = 0;
        }
    }

    /// <summary>Oublie les grandes images (fiches et mode canapé) : une page qui en montre une la garde de son côté.</summary>
    internal static void ReleaseLarge()
    {
        lock (Loaded)
            for (var node = Recent.First; node != null;)
            {
                var next = node.Next;
                if (node.Value.Bytes > 1024 * 1024)
                {
                    Recent.Remove(node);
                    Loaded.Remove(node.Value.Key);
                    _loadedBytes -= node.Value.Bytes;
                }
                node = next;
            }
    }

    /// <summary>Oublie les images les plus anciennes jusqu'à ne garder que <paramref name="keep"/> octets.</summary>
    internal static void Trim(long keep) { lock (Loaded) TrimLocked(keep); }

    private static void TrimLocked() => TrimLocked(_budget);

    private static void TrimLocked(long budget)
    {
        while (_loadedBytes > budget && Recent.Last is { } old)
        {
            Recent.RemoveLast();
            Loaded.Remove(old.Value.Key);
            _loadedBytes -= old.Value.Bytes;
        }
    }

    /// <summary>Image décodée à la hauteur utile (nette sur écran haute densité), sans verrouiller le fichier.</summary>
    /// <param name="keep">Faux : l'appelant en garde sa propre copie, inutile de la retenir ici aussi.</param>
    public static BitmapSource? Load(string? path, int decodeHeight = 420, bool keep = true) => Decode(path, decodeHeight, false, keep);

    internal static BitmapSource? Thumbnail(string? path, int width, bool keep = true) => Decode(path, width, true, keep);

    /// <summary>
    /// Copie au format natif du rendu (Pbgra32), figée, sans aucun lien avec l'image d'origine. Un CachedBitmap garde sa source
    /// en vie : chaque image pesait le double de ses pixels (mesuré : 168 Mo pour 82 Mo d'images, 83 avec cette copie). Les
    /// pixels ne passent jamais par un tableau .NET, qui déclencherait un nettoyage complet.
    /// </summary>
    internal static BitmapSource Detach(BitmapSource source)
    {
        BitmapSource from = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        int width = from.PixelWidth, height = from.PixelHeight, stride = width * 4, size = stride * height;
        nint pixels = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
        try
        {
            from.CopyPixels(new Int32Rect(0, 0, width, height), pixels, size, stride);
            var copy = BitmapSource.Create(width, height, source.DpiX, source.DpiY, PixelFormats.Pbgra32, null, pixels, size, stride);
            copy.Freeze();
            return copy;
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(pixels); }
    }

    private static BitmapSource? Decode(string? path, int size, bool byWidth, bool keep)
    {
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            // Une seule consultation du disque sur le chemin courant. Un fichier absent
            // renvoie l'origine FILETIME, également possible sur un vrai fichier.
            var modified = File.GetLastWriteTimeUtc(path);
            if (modified == DateTime.FromFileTimeUtc(0) && !File.Exists(path)) return null;
            var key = new ImageKey(path, modified.Ticks, size, byWidth);
            if (Cached(key) is { } cached) return cached;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
            if (byWidth) bmp.DecodePixelWidth = size; else bmp.DecodePixelHeight = size;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            if (keep) Keep(key, bmp);
            return bmp;
        }
        catch (Exception e) { Log.Error("Jaquette " + Path.GetFileName(path), e); return null; }
    }

    public static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static readonly Dictionary<string, (Color, Color)?> Tints = new();

    /// <summary>Couleurs d'une jaquette (fichier), gardées en mémoire. À appeler hors du fil d'interface.</summary>
    public static (Color Main, Color Second)? TintOf(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        lock (Tints) if (Tints.TryGetValue(path, out var known)) return known;
        var tint = Load(path, 48) is { } small ? TintOf(small) : null;
        lock (Tints) { if (Tints.Count > 500) Tints.Clear(); Tints[path] = tint; }
        return tint;
    }

    /// <summary>
    /// Couleurs dominantes et vives d'une jaquette, pour l'ambiance : la teinte la plus présente parmi les pixels colorés
    /// (les gris, noirs et blancs ne comptent pas), rendue lumineuse ; la seconde est une teinte voisine, pour un dégradé.
    /// Null si la jaquette est presque sans couleur (le thème garde alors ses couleurs).
    /// </summary>
    public static (Color Main, Color Second)? TintOf(BitmapSource source) => TintOf(source, false);

    internal static (Color Main, Color Second)? TintOf(BitmapSource source, bool allowMuted)
    {
        BitmapSource small = source.PixelHeight > 64 ? new TransformedBitmap(source, new ScaleTransform(48.0 / source.PixelHeight, 48.0 / source.PixelHeight)) : source;
        var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var px = new byte[w * h * 4];
        bgra.CopyPixels(px, w * 4, 0);
        var weight = new double[36];
        var sum = new (double H, double S, double V)[36];
        double total = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] < 128) continue;
            double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            double s = max == 0 ? 0 : d / max;
            if (s < (allowMuted ? 0.18 : 0.28) || max < (allowMuted ? 0.16 : 0.22)) continue;
            double hue = d == 0 ? 0 : max == r ? 60 * (((g - b) / d + 6) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            double wgt = s * s * max;
            int bin = (int)(hue / 10) % 36;
            weight[bin] += wgt;
            sum[bin] = (sum[bin].H + hue * wgt, sum[bin].S + s * wgt, sum[bin].V + max * wgt);
            total += wgt;
        }
        if (total < w * h * (allowMuted ? 0.004 : 0.02)) return null;
        // Teinte gagnante, lissée avec ses deux voisines.
        int best = Enumerable.Range(0, 36).Where(k => weight[k] > 0)
            .OrderByDescending(k => weight[k] + 0.5 * (weight[(k + 35) % 36] + weight[(k + 1) % 36])).First();
        double hMain = sum[best].H / weight[best], sMain = sum[best].S / weight[best];
        if (allowMuted)
        {
            double saturation = Math.Min(0.40, sMain);
            return (FromHsv(hMain, saturation, 0.68), FromHsv(hMain, saturation, 0.30));
        }
        // Jaunes et verts clairs assombris : le texte blanc des boutons reste lisible dessus.
        double Dim(double h) => h is >= 40 and <= 150 ? 0.80 : 0.92;
        Color main = FromHsv(hMain, Math.Clamp(sMain, 0.55, 0.85), Dim(hMain));
        Color second = FromHsv((hMain + 32) % 360, Math.Clamp(sMain, 0.5, 0.8), Dim((hMain + 32) % 360));
        return (main, second);
    }

    private static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = h switch { < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x) };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    private static bool IsLight(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 165;

    /// <summary>
    /// Boîtier composé avec les illustrations officielles d'un jeu PS4 / PS Vita (sce_sys : icône et fond fournis par
    /// l'éditeur) : bandeau de la console, fond du jeu, icône au centre, titre. Enregistré en PNG dans <paramref name="target"/>.
    /// </summary>
    public static bool ComposeFromGameArt(ConsoleDef console, string title, string? iconPath, string? backgroundPath, string target, int height = 520)
    {
        try
        {
            BitmapSource? Read(string? p)
            {
                if (p == null || !File.Exists(p)) return null;
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                b.UriSource = new Uri(p);
                b.EndInit();
                b.Freeze();
                return b;
            }
            var icon = Read(iconPath);
            var bg = Read(backgroundPath);
            if (icon == null && bg == null) return false;
            double aspect = console.Aspect;
            int width = (int)Math.Round(height * aspect);
            double w = width, h = height;
            Color spine = ColorOf(console.Spine), accent = ColorOf(console.Accent);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x10, 0x13, 0x1C)), null, new Rect(0, 0, w, h));
                double band = Math.Round(h * 0.085);
                var art = new Rect(0, band, w, h - band);
                // Fond : l'illustration plein cadre du jeu (recadrée), sinon l'icône agrandie et assombrie.
                var fill = bg ?? icon!;
                double scale = Math.Max(art.Width / fill.PixelWidth, art.Height / fill.PixelHeight);
                double fw = fill.PixelWidth * scale, fh = fill.PixelHeight * scale;
                dc.PushClip(new RectangleGeometry(art));
                dc.DrawImage(fill, new Rect(art.X + (art.Width - fw) / 2, art.Y + (art.Height - fh) / 2, fw, fh));
                var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(bg == null ? (byte)0xB0 : (byte)0x30, 0, 0, 0), 0));
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(0xE0, 0x08, 0x0A, 0x10), 1));
                dc.DrawRectangle(shade, null, art);
                dc.Pop();
                // Icône officielle au centre, arrondie, avec une ombre.
                if (icon != null)
                {
                    double size = w * 0.62;
                    var box = new Rect((w - size) / 2, band + (h - band) * 0.36 - size / 2, size, size);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), null, new Rect(box.X + 3, box.Y + 6, size, size), size * 0.08, size * 0.08);
                    dc.PushClip(new RectangleGeometry(box, size * 0.08, size * 0.08));
                    dc.DrawImage(icon, box);
                    dc.Pop();
                }
                // Bandeau de la console.
                dc.DrawRectangle(new SolidColorBrush(spine), null, new Rect(0, 0, w, band));
                dc.DrawRectangle(new SolidColorBrush(accent), null, new Rect(0, band, w, Math.Max(2, h * 0.006)));
                var bandText = Text(console.Name.ToUpperInvariant(), band * 0.42, FontWeights.Bold, IsLight(spine) ? Color.FromRgb(0x20, 0x22, 0x28) : Colors.White, w - band);
                bandText.TextAlignment = TextAlignment.Left;
                dc.DrawText(bandText, new Point(band * 0.45, (band - bandText.Height) / 2));
                // Titre en bas.
                double fontSize = Math.Clamp(w * 0.085, 12, 34);
                var titleText = Text(title, fontSize, FontWeights.Bold, Colors.White, w * 0.86);
                titleText.MaxTextHeight = h * 0.22;
                titleText.Trimming = TextTrimming.WordEllipsis;
                dc.DrawText(titleText, new Point(w * 0.07, h - titleText.Height - h * 0.06));
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var fs = File.Create(target)) encoder.Save(fs);
            return true;
        }
        catch (Exception e) { Log.Error("Boîtier composé pour " + title, e); return false; }

        static FormattedText Text(string text, double size, FontWeight weight, Color color, double maxWidth) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
                size, new SolidColorBrush(color), 1.0) { MaxTextWidth = Math.Max(10, maxWidth), TextAlignment = TextAlignment.Center };
    }

    /// <summary>Jaquette provisoire : bandeau de la console en haut, titre du jeu, éclair d'AstraHub en filigrane.</summary>
    public static BitmapSource Generate(ConsoleDef console, string title, double aspect, int height = 420)
    {
        int width = (int)Math.Round(height * aspect);
        double w = width, h = height;
        Color spine = ColorOf(console.Spine), accent = ColorOf(console.Accent);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Fond : nuit bleutée vers la couleur de la console.
            var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x14, 0x17, 0x22), 0));
            bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x1C, 0x20, 0x2E), 0.55));
            bg.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, (byte)(accent.R * 0.55), (byte)(accent.G * 0.55), (byte)(accent.B * 0.55)), 1));
            dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));

            // Halo de lumière et rayures diagonales discrètes.
            var halo = new RadialGradientBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B))
            { Center = new Point(0.75, 0.8), GradientOrigin = new Point(0.75, 0.8), RadiusX = 0.8, RadiusY = 0.55 };
            dc.DrawRectangle(halo, null, new Rect(0, 0, w, h));
            var stripe = new Pen(new SolidColorBrush(Color.FromArgb(0x10, 255, 255, 255)), w * 0.012);
            for (double x = -h; x < w; x += w * 0.09) dc.DrawLine(stripe, new Point(x, h), new Point(x + h, 0));

            // Éclair d'AstraHub en filigrane.
            var bolt = Geometry.Parse("M58,14 L27,56 L47,56 L41,86 L73,43 L53,43 Z").Clone();
            double s = w * 0.9 / 100;
            bolt.Transform = new MatrixTransform(s, 0, 0, s, w * 0.32, h - 92 * s);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x16, 255, 255, 255)), null, bolt);

            // Bandeau de la console, comme sur les vrais boîtiers.
            double band = Math.Round(h * 0.085);
            dc.DrawRectangle(new SolidColorBrush(spine), null, new Rect(0, 0, w, band));
            dc.DrawRectangle(new SolidColorBrush(accent), null, new Rect(0, band, w, Math.Max(2, h * 0.006)));
            var bandText = Text(console.Name.ToUpperInvariant(), band * 0.42, FontWeights.Bold, IsLight(spine) ? Color.FromRgb(0x20, 0x22, 0x28) : Colors.White, w - band);
            bandText.TextAlignment = TextAlignment.Left;
            dc.DrawText(bandText, new Point(band * 0.45, (band - bandText.Height) / 2));

            // Titre.
            double size = Math.Clamp(w * 0.11, 14, 46);
            var titleText = Text(title, size, FontWeights.Black, Colors.White, w * 0.84);
            titleText.MaxTextHeight = h * 0.5;
            titleText.Trimming = TextTrimming.WordEllipsis;
            titleText.LineHeight = size * 1.1;
            double y = band + (h - band) * 0.42 - titleText.Height / 2;
            var shadow = Text(title, size, FontWeights.Black, Color.FromArgb(0x90, 0, 0, 0), w * 0.84);
            shadow.MaxTextHeight = h * 0.5;
            shadow.Trimming = TextTrimming.WordEllipsis;
            shadow.LineHeight = size * 1.1;
            dc.DrawText(shadow, new Point(w * 0.08 + size * 0.06, y + size * 0.08));
            dc.DrawText(titleText, new Point(w * 0.08, y));
            dc.DrawRectangle(new SolidColorBrush(accent), null, new Rect(w * 0.42, y + titleText.Height + size * 0.5, w * 0.16, Math.Max(2, size * 0.12)));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;

        static FormattedText Text(string text, double size, FontWeight weight, Color color, double maxWidth) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
                size, new SolidColorBrush(color), 1.0) { MaxTextWidth = Math.Max(10, maxWidth), TextAlignment = TextAlignment.Center };
    }
}
