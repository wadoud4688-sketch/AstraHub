using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AstraHub.Controls;

/// <summary>
/// Lumière des verres du mode canapé, calculée une fois pour toutes point par point d'après la distance au bord : le trait, la lueur
/// qui entre dans l'image, le halo autour, et les deux éclats chauds. Intensités relevées sur la maquette.
/// Les distances sont en unités de l'affichage (1920 × 1080), les images à la résolution de l'écran.
/// </summary>
internal static class GlassLight
{
    /// <summary>Place laissée autour du verre pour son halo.</summary>
    internal const double Around = 30;
    /// <summary>Points par unité de l'affichage : l'échelle de l'écran.</summary>
    internal static double Density { get; set; } = 1;

    /// <summary>Éclats d'une jaquette, mesurés depuis son bord gauche : l'un part du coin du haut, l'autre luit sur le bord du bas.</summary>
    internal const double CardTop = 16, CardBottom = 36;

    private static readonly ConcurrentDictionary<(string, int, int, int, int), BitmapSource> Made = new();

    /// <summary>Un point : distance au bord (négative à l'intérieur), place dans le verre de 0 à 1, direction du bord ; donne l'opacité et la chaleur.</summary>
    private delegate (double Light, double Warm) Shine(double d, double x, double y, double u, double v, double up);

    /// <summary>
    /// Jaquette choisie, au repos : trait blanc, lueur vers l'intérieur qui descend loin à gauche, halo plus fort à gauche et en bas.
    /// Dans le coin en haut à gauche, le trait s'affine et un second arc le double : la tranche du verre.
    /// </summary>
    internal static BitmapSource Card(double w, double h, double r) => Draw("carte", w, h, r, (d, x, y, u, v, _) =>
    {
        double line = (.98 - .30 * Spot(x - 2, y - 9, 6, 7)) * Line(d, 1.1);
        double light = d > 0
            ? Mix(u, v, .15, .09, .10, .13, .10, .075, .33, .27, .22) * Math.Exp(-Math.Pow(d / 10.3, 1.6)) * (1 - .5 * v * Bump(d, 2.3, .8))
            : Over(Mix(u, v, .30, .30, .36, .25, .26, .28, .28, .28, .28) * Math.Exp(d / (5.6 + 2.6 * Math.Max(0, 1 - u * 5))), .3 * Math.Exp(-d * d / 3));
        double slice = d > 0 ? 0 : .46 * Bump(d, -3.7, 1) * Spot(x - 7, y - 6.5, 6.5, 6.5);
        return (Over(Over(light, slice), line), .05);
    });

    /// <summary>
    /// Ses deux éclats. Celui du haut épouse l'arrondi du coin, court le long du bord et descend dans l'image ; celui du bas déborde
    /// un peu sous la jaquette.
    /// </summary>
    internal static BitmapSource CardSparks(double w, double h, double r) => Draw("éclats", w, h, r, (d, x, y, _, _, _) =>
    {
        double along = x - CardTop, top = Spot(along, y, along > 0 ? 38 : 9, 30)
            * (d > 0 ? .30 * Math.Exp(-d / 2.2) : Over(.58 * Math.Exp(d / 8.6), .3 * Math.Exp(-d * d / 9)));
        double low = Spot(x - CardBottom, y - h, 30, 26) * (d > 0 ? Math.Exp(-Math.Pow(d / 2.9, 1.2)) : .97 * Math.Exp(-Math.Pow(-d / 4.8, 1.6)));
        return (Over(top, low), d > 0 ? 1 : .62);
    });

    /// <summary>Tout son bord allumé : montré par morceaux, c'est la lumière qui court autour du verre.</summary>
    internal static BitmapSource CardEdge(double w, double h, double r) => Draw("bord", w, h, r, (d, _, _, _, _, _) =>
        (Over(d > 0 ? .75 * Math.Exp(-d / 5) : Over(.62 * Math.Exp(d / 8.6), .4 * Math.Exp(-d * d / 9)), Line(d, 1.7)), d > 0 ? .9 : .5));

    /// <summary>Tranche d'une jaquette voisine : le bord du haut prend la lumière, les autres à peine.</summary>
    internal static BitmapSource Bevel(double w, double h, double r) => Draw("tranche", w, h, r, (d, _, _, _, _, up) =>
        d > .6 ? (0, 0) : (Over((.12 + .34 * Math.Pow(Math.Max(0, up), 1.5)) * Line(d + 1, 1), .07 * Math.Exp(d / 5)), .05));

    /// <summary>Pilule de verre : le corps translucide, plus clair vers ses bords, et son liseré.</summary>
    internal static BitmapSource Pill(double w, double h, double r) => Draw("verre", w, h, r, (d, _, _, _, v, _) =>
    {
        double k = Math.Clamp(h / 80, .6, 1);
        double body = d > 0 ? 0 : Over(.15, (.20 + .08 * (1 - v)) * Math.Exp(d / (k * (5 + 5.5 * (1 - v)))));
        return (Over(body * Math.Clamp(.5 - d * Density, 0, 1), .58 * Line(d, 1)), .04);
    });

    /// <summary>Ses deux éclats : en haut à gauche et en bas à droite.</summary>
    internal static BitmapSource PillSparks(double w, double h, double r) => Draw("verre-éclats", w, h, r, (d, x, y, _, _, _) =>
    {
        double k = Math.Clamp(h / 80, .6, 1);
        double top = Spot(x - Math.Min(74 * k, w * .3), y, 44 * k, 26 * k) * (d > 0 ? .24 * Math.Exp(-d / (4.5 * k)) : .56 * Math.Exp(d / (10 * k)));
        double low = Spot(x - w + Math.Min(50 * k, w * .25), y - h, 40 * k, 22 * k) * (d > 0 ? .5 * Math.Exp(-d / (2.8 * k)) : .74 * Math.Exp(d / (4.8 * k)));
        double line = Line(d, 1) * Math.Max(Spot(x - Math.Min(74 * k, w * .3), y, 58 * k, 34 * k), Spot(x - w + Math.Min(50 * k, w * .25), y - h, 58 * k, 34 * k));
        return (Over(Over(top, low), .92 * line), d > 0 ? 1 : .6);
    });

    /// <summary>Prépare d'avance les images d'une taille de jaquette, hors du fil d'interface.</summary>
    internal static void Prepare(double w, double h, double r) { Card(w, h, r); CardSparks(w, h, r); CardEdge(w, h, r); }

    private static double Line(double d, double half) => Math.Clamp((half - Math.Abs(d)) * Density + .5, 0, 1);
    private static double Bump(double d, double at, double wide) => Math.Exp(-(d - at) * (d - at) / (wide * wide));
    private static double Spot(double dx, double dy, double wx, double wy) => Math.Exp(-(dx * dx / (wx * wx) + dy * dy / (wy * wy)) / 2);
    private static double Over(double a, double b) => a + b - a * b;

    /// <summary>Intensité relevée en neuf points (coins, milieux des bords, centre), adoucie entre eux.</summary>
    private static double Mix(double u, double v, double a, double b, double c, double d, double e, double f, double g, double h, double i)
    {
        static double Row(double t, double p, double q, double r) => t < .5 ? p + (q - p) * Ease(t * 2) : q + (r - q) * Ease(t * 2 - 1);
        static double Ease(double t) => t * t * (3 - 2 * t);
        return Row(v, Row(u, a, b, c), Row(u, d, e, f), Row(u, g, h, i));
    }

    private static unsafe BitmapSource Draw(string kind, double w, double h, double r, Shine shine)
    {
        double k = Density;
        var key = (kind, (int)Math.Round(w * 4), (int)Math.Round(h * 4), (int)Math.Round(r * 4), (int)Math.Round(k * 1000));
        if (Made.TryGetValue(key, out var made)) return made;
        int pw = (int)Math.Ceiling((w + 2 * Around) * k), ph = (int)Math.Ceiling((h + 2 * Around) * k);
        var image = new WriteableBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32, null);
        image.Lock();
        for (int py = 0; py < ph; py++)
        {
            byte* row = (byte*)image.BackBuffer + py * image.BackBufferStride;
            double y = (py + .5) / ph * (h + 2 * Around) - Around;
            for (int px = 0; px < pw; px++, row += 4)
            {
                double x = (px + .5) / pw * (w + 2 * Around) - Around;
                // Distance au rectangle arrondi, négative à l'intérieur.
                double qx = Math.Abs(x - w / 2) - w / 2 + r, qy = Math.Abs(y - h / 2) - h / 2 + r;
                double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0), far = Math.Sqrt(ox * ox + oy * oy);
                double d = far + Math.Min(Math.Max(qx, qy), 0) - r;
                double up = (far > 0 ? oy / far : qy > qx ? 1 : 0) * (y < h / 2 ? 1 : -1);
                var (light, warm) = shine(d, x, y, Math.Clamp(x / w, 0, 1), Math.Clamp(y / h, 0, 1), up);
                double fade = Math.Clamp((Around - d) / 8, 0, 1);   // rien ne reste au bord de l'image
                double a = Math.Clamp(light, 0, 1) * fade;
                if (a < .002) { *(uint*)row = 0; continue; }
                double tint = warm * (1 - a);   // le cœur de la lumière est blanc, ses franges tirent sur le cuivre
                row[0] = (byte)(255 * a * (1 - .36 * tint));
                row[1] = (byte)(255 * a * (1 - .19 * tint));
                row[2] = (byte)(255 * a);
                row[3] = (byte)(255 * a);
            }
        }
        image.AddDirtyRect(new Int32Rect(0, 0, pw, ph));
        image.Unlock();
        image.Freeze();
        return Made[key] = image;
    }
}
