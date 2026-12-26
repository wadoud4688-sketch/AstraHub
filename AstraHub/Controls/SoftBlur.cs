using System.Buffers;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AstraHub.Controls;

/// <summary>
/// Flou calculé une seule fois, en petit, puis simplement agrandi : même image qu'un BlurEffect, sans ses surfaces de travail.
/// Mesuré sur la vitrine des émulateurs : 10 Mo de carte graphique en moins, et plus aucun flou à refaire pendant le zoom lent.
/// </summary>
internal static class SoftBlur
{
    private const double Step = 4;   // un pixel calculé pour quatre affichés : le flou a déjà effacé les détails

    /// <param name="width">Largeur de l'image à l'écran.</param>
    /// <param name="height">Hauteur de l'image à l'écran.</param>
    /// <param name="radius">Rayon du BlurEffect remplacé.</param>
    /// <param name="fade">Vrai : les bords s'estompent comme avec l'effet, l'image rendue dépasse alors de <paramref name="radius"/> de chaque côté.</param>
    public static BitmapSource Of(BitmapSource source, double width, double height, double radius, bool fade)
    {
        BitmapSource bgra = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        var small = new TransformedBitmap(bgra, new ScaleTransform(Math.Max(2, width / Step) / bgra.PixelWidth, Math.Max(2, height / Step) / bgra.PixelHeight));
        int sw = small.PixelWidth, sh = small.PixelHeight, edge = fade ? (int)Math.Round(radius / Step) : 0, w = sw + 2 * edge, h = sh + 2 * edge, stride = w * 4;
        byte[] a = ArrayPool<byte>.Shared.Rent(stride * h);
        float[] x = ArrayPool<float>.Shared.Rent(stride * h), y = ArrayPool<float>.Shared.Rent(stride * h);
        try
        {
            Array.Clear(a, 0, stride * h);
            small.CopyPixels(new Int32Rect(0, 0, sw, sh), a, stride, edge * stride + edge * 4);
            for (int i = 0; i < stride * h; i++) x[i] = a[i];
            // Trois moyennes glissantes à la suite donnent un flou gaussien.
            double sigma = radius / 3 / Step, span = (Math.Sqrt(4 * sigma * sigma + 1) - 1) / 2;
            for (int pass = 0; pass < 3; pass++)
            {
                Average(x, y, w, h, 4, stride, span);
                Average(y, x, h, w, stride, 4, span);
            }
            for (int i = 0; i < stride * h; i++) a[i] = (byte)Math.Clamp(x[i] + .5f, 0, 255);
            var soft = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, a, stride);
            soft.Freeze();
            return soft;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(a);
            ArrayPool<float>.Shared.Return(x);
            ArrayPool<float>.Shared.Return(y);
        }
    }

    /// <summary>Moyenne glissante sur 2 × span + 1 pixels (span peut être fractionnaire), bords prolongés.</summary>
    private static void Average(float[] from, float[] to, int length, int lines, int step, int next, double span)
    {
        int r = (int)span;
        float part = (float)(span - r), k = (float)(1 / (2 * span + 1));
        for (int line = 0; line < lines; line++)
            for (int c = 0; c < 4; c++)
            {
                int start = line * next + c;
                float At(int i) => from[start + Math.Clamp(i, 0, length - 1) * step];
                float sum = 0;
                for (int i = -r; i <= r; i++) sum += At(i);
                for (int i = 0; i < length; i++)
                {
                    to[start + i * step] = (sum + part * (At(i - r - 1) + At(i + r + 1))) * k;
                    sum += At(i + r + 1) - At(i - r);
                }
            }
    }
}
