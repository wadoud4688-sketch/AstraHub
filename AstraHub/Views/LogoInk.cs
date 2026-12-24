using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AstraHub.Views;

/// <summary>
/// Logo aux lettres noires (Counter-Strike 2, Cyberpunk 2077, Mafia…) : illisible sur le fond sombre du mode canapé. Ses lettres
/// deviennent blanches, ses couleurs restent. Un contour ou une plaque sombre derrière des lettres claires n'est pas touché :
/// l'encre d'une lettre donne surtout sur le vide, celle d'un contour sur d'autres couleurs.
/// </summary>
internal static class LogoInk
{
    /// <summary>Part du logo couverte par l'encre, et part de ses bords qui donnent sur le vide (vérifié sur 259 logos de Steam).</summary>
    private const double Share = .40, Free = .66;
    private const int Near = 26, Darkest = 72, White = 246;

    /// <summary>Le logo aux lettres blanches, ou null s'il n'en a pas besoin. À appeler hors du fil d'interface.</summary>
    internal static BitmapSource? Lighten(BitmapSource logo)
    {
        double k = Math.Min(1, 240.0 / Math.Max(logo.PixelWidth, logo.PixelHeight));
        var small = new FormatConvertedBitmap(k < 1 ? new TransformedBitmap(logo, new ScaleTransform(k, k)) : logo, PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        return Ink(px, w, h) is { } ink ? Repaint(logo, ink) : null;
    }

    /// <summary>Couleur de l'encre (bleu, vert, rouge) si le logo est écrit en sombre, sinon null.</summary>
    internal static (int B, int G, int R)? Ink(byte[] px, int w, int h)
    {
        var tones = new Dictionary<int, (int N, long B, long G, long R)>();
        int solid = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] < 128) continue;
            solid++;
            if (Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) > Darkest) continue;
            int tone = px[i] >> 4 << 8 | px[i + 1] >> 4 << 4 | px[i + 2] >> 4;
            var t = tones.GetValueOrDefault(tone);
            tones[tone] = (t.N + 1, t.B + px[i], t.G + px[i + 1], t.R + px[i + 2]);
        }
        if (solid < 100 || tones.Count == 0) return null;
        var most = tones.Values.MaxBy(t => t.N);
        var ink = (B: (int)(most.B / most.N), G: (int)(most.G / most.N), R: (int)(most.R / most.N));
        bool Inked(int x, int y)
        {
            int i = (y * w + x) * 4;
            return px[i + 3] >= 128 && Math.Max(Math.Abs(px[i] - ink.B), Math.Max(Math.Abs(px[i + 1] - ink.G), Math.Abs(px[i + 2] - ink.R))) <= Near;
        }
        int inked = 0, free = 0, held = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!Inked(x, y)) continue;
                inked++;
                foreach (var (dx, dy) in Ways)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && nx < w && ny >= 0 && ny < h && Inked(nx, ny)) continue;
                    // Trois points plus loin : passé le bord adouci de la lettre.
                    (nx, ny) = (x + 3 * dx, y + 3 * dy);
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h || px[(ny * w + nx) * 4 + 3] < 128) free++;
                    else if (!Inked(nx, ny)) held++;
                }
            }
        return inked >= solid * Share && free >= (free + held) * Free ? ink : null;
    }

    private static readonly (int, int)[] Ways = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    private static unsafe BitmapSource Repaint(BitmapSource logo, (int B, int G, int R) ink)
    {
        var image = new WriteableBitmap(new FormatConvertedBitmap(logo, PixelFormats.Bgra32, null, 0));
        image.Lock();
        for (int y = 0; y < image.PixelHeight; y++)
        {
            byte* p = (byte*)image.BackBuffer + y * image.BackBufferStride;
            for (int x = 0; x < image.PixelWidth; x++, p += 4)
            {
                if (p[3] == 0) continue;
                int far = Math.Max(Math.Abs(p[0] - ink.B), Math.Max(Math.Abs(p[1] - ink.G), Math.Abs(p[2] - ink.R)));
                double t = 1 - Math.Clamp((far - Near) / 50.0, 0, 1), much = t * t * (3 - 2 * t);
                for (int c = 0; c < 3; c++) p[c] = (byte)(p[c] + (White - p[c]) * much);
            }
        }
        image.AddDirtyRect(new Int32Rect(0, 0, image.PixelWidth, image.PixelHeight));
        image.Unlock();
        image.Freeze();
        return image;
    }
}
