namespace AstraHub.Core;

/// <summary>
/// Les six textures de l'horloge PlayStation 2 : celles du BIOS de l'utilisateur, lues en mémoire, sinon des équivalents calculés
/// par AstraHub. Rien n'est fourni ni écrit sur le disque.
/// </summary>
internal static class Ps2Textures
{
    private const int Size = 64;
    private static readonly string[] Names = ["TEXCKABE", "TEXCBUMP", "TEXCBINV", "TEXCFLOW", "TEXCBLUR", "TEXCNAVI"];

    /// <summary>Mur, relief, relief inversé, reflet, lueur et cœur des orbes : 64 x 64 pixels, rouge vert bleu alpha.</summary>
    public static byte[][] Load()
    {
        if (ConsoleFiles.Ps2() is { } bios)
        {
            var found = Names.Select((name, i) => Convert(bios.Item("TEXIMAGE", name), i)).ToArray();
            if (found.All(p => p != null)) return found!;
        }
        return Own();
    }

    /// <summary>Le mur est en couleurs, le reste en gris ; les transparences de la console vont de 0 à 128.</summary>
    private static byte[]? Convert(byte[] raw, int which)
    {
        int channels = which == 0 ? 3 : 1;
        if (raw.Length != Size * Size * channels) return null;
        var to = new byte[Size * Size * 4];
        for (int i = 0; i < Size * Size; i++)
            for (int c = 0; c < 4; c++)
                to[i * 4 + c] = c == 3 ? (byte)255 : (byte)Math.Min(255, raw[i * channels + (channels == 3 ? c : 0)] * (which >= 4 ? 255 / 128.0 : 1));
        return to;
    }

    private static byte[][] Own()
    {
        var wall = Noise(1, 4);
        var bump = Noise(2, 8);
        var flow = Noise(3, 3);
        byte[] Paint(Func<int, int, (double R, double G, double B)> at)
        {
            var to = new byte[Size * Size * 4];
            for (int y = 0, i = 0; y < Size; y++)
                for (int x = 0; x < Size; x++, i += 4)
                {
                    var (r, g, b) = at(x, y);
                    (to[i], to[i + 1], to[i + 2], to[i + 3]) = ((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255), 255);
                }
            return to;
        }
        byte[] Grey(Func<int, int, double> at) => Paint((x, y) => { double v = at(x, y); return (v, v, v); });
        double Away(int x, int y) => Math.Sqrt((x - 31.5) * (x - 31.5) + (y - 31.5) * (y - 31.5)) / 31.5;
        double Relief(int x, int y) => 96 + 230 * (bump[y * Size + x] - .5);
        return
        [
            Paint((x, y) => { double n = 46 * (wall[y * Size + x] - .5); return (160 + n, 166 + n, 200 + n); }),
            Grey(Relief),
            Grey((x, y) => 255 - Relief(x, y)),
            Grey((x, y) => 126 + 300 * (flow[y * Size + x] - .5)),
            Grey((x, y) => 255 * Math.Pow(Math.Max(0, 1 - Away(x, y)), 2.6)),
            Grey((x, y) => 255 * Math.Clamp((1 - Away(x, y)) * 6, 0, 1))
        ];
    }

    /// <summary>Bruit doux qui se raccorde sur ses bords, de 0 à 1.</summary>
    private static double[] Noise(int seed, int cells)
    {
        var random = new Random(seed);
        var sum = new double[Size * Size];
        double weight = .5, total = 0;
        for (int n = cells; n <= Size / 2; n *= 2, weight /= 2)
        {
            var grid = new double[n * n];
            for (int i = 0; i < grid.Length; i++) grid[i] = random.NextDouble();
            total += weight;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    double u = (double)x * n / Size, v = (double)y * n / Size;
                    int i = (int)u, j = (int)v;
                    double fx = u - i, fy = v - j;
                    fx *= fx * (3 - 2 * fx);
                    fy *= fy * (3 - 2 * fy);
                    double At(int a, int b) => grid[(j + b) % n * n + (i + a) % n];
                    sum[y * Size + x] += weight * ((At(0, 0) * (1 - fx) + At(1, 0) * fx) * (1 - fy) + (At(0, 1) * (1 - fx) + At(1, 1) * fx) * fy);
                }
        }
        for (int i = 0; i < sum.Length; i++) sum[i] /= total;
        return sum;
    }
}
