namespace AstraHub.Core;

/// <summary>
/// Son d'ouverture d'AstraHub, entièrement calculé : un souffle qui monte, un impact quand le logo s'allume, un accord et quatre
/// cloches, puis le passage vers l'accueil. Création d'AstraHub, sans aucun enregistrement.
/// </summary>
internal static class StartSound
{
    private const int Rate = 44100;
    private const double Length = 8.0, Room = 2.6;

    /// <summary>Environ un quart de seconde de calcul : à appeler hors du fil d'interface.</summary>
    internal static Clip Make()
    {
        var pcm = Render();
        return new Clip(pcm, 2, Rate);
    }

    internal static short[] Render()
    {
        int n = (int)(Length * Rate);
        double[] dry = new double[n], wet = new double[n];   // le second passe aussi par la réverbération
        uint seed = 0x9E3779B9;
        double Random() { seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5; return seed / 2147483648.0 - 1; }

        void Tone(double from, double at, double length, double volume, char shape, double to = 0, bool room = true)
        {
            int start = (int)(at * Rate), count = Math.Min((int)(length * Rate), n - start);
            double rise = Math.Min(.03, length / 4), phase = 0;
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate, step = (to > 0 ? from * Math.Pow(to / from, t / length) : from) / Rate;
                double gain = t < rise ? volume * t / rise : volume * Math.Pow(.0004 / volume, (t - rise) / (length - rise));
                double v = shape switch
                {
                    's' => Math.Sin(Math.Tau * phase),
                    't' => 1 - 4 * Math.Abs((phase + .25) % 1 - .5),
                    _ => 2 * ((phase + .5) % 1) - 1 - Step((phase + .5) % 1, step),
                };
                phase = (phase + step) % 1;
                (room ? wet : dry)[start + i] += v * gain;
            }
        }

        void Noise(double at, double length, double volume, double from, double to, double q)
        {
            int start = (int)(at * Rate), count = Math.Min((int)(length * Rate), n - start);
            double b0 = 0, a1 = 0, a2 = 0, x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate;
                if (i % 16 == 0)
                {
                    // Filtre passe-bande qui balaie le bruit.
                    double w = Math.Tau * from * Math.Pow(to / from, t / length) / Rate, alpha = Math.Sin(w) / (2 * q), a0 = 1 + alpha;
                    (b0, a1, a2) = (alpha / a0, -2 * Math.Cos(w) / a0, (1 - alpha) / a0);
                }
                double x = Random(), y = b0 * (x - x2) - a1 * y1 - a2 * y2;
                (x2, x1, y2, y1) = (x1, x, y1, y);
                double peak = length * .7, gain = t < peak ? .0001 * Math.Pow(volume / .0001, t / peak) : volume * Math.Pow(.0001 / volume, (t - peak) / (length - peak));
                wet[start + i] += y * gain;
            }
        }

        Noise(0, 1.55, .5, 180, 5200, .8);
        Tone(55, 0, 1.5, .22, 'w', 110);
        int[] scale = [0, 3, 7, 10, 12, 15, 19, 22, 24];
        for (int i = 0; i < scale.Length; i++) Tone(660 * Math.Pow(2, scale[i] / 12.0), .35 + i * .12, .35, .035, 't');
        Tone(92, 1.5, 1.7, .95, 's', 34, room: false);
        Noise(1.42, .5, .35, 3000, 200, .6);
        foreach (double f in new[] { 130.8, 196, 293.7, 329.6, 493.9 }) { Tone(f, 1.5, 3.6, .13, 't'); Tone(f * 1.004, 1.5, 3.6, .06, 'w'); }
        double[] bells = [987.8, 1318.5, 1568, 1975.5];
        for (int i = 0; i < bells.Length; i++) Tone(bells[i], 1.95 + i * .13, 1.6, .07, 's');
        Noise(3.3, 1, .3, 300, 3800, .7);
        Tone(196, 4.05, 2.2, .12, 't');
        Tone(392, 4.05, 2.2, .08, 't');

        var (left, right) = Reverb(wet, Random);
        for (int i = 0; i < n; i++) { double d = dry[i] + wet[i]; left[i] = d + .32 * left[i]; right[i] = d + .32 * right[i]; }
        Compress(left, right, n);

        double top = 1e-9;
        for (int i = 0; i < n; i++) top = Math.Max(top, Math.Max(Math.Abs(left[i]), Math.Abs(right[i])));
        var pcm = new short[n * 2];
        for (int i = 0; i < n; i++)
        {
            double k = .7 / top * Math.Min(1, (n - i) / (.8 * Rate)) * 32767;   // fin éteinte en douceur
            pcm[i * 2] = (short)(left[i] * k);
            pcm[i * 2 + 1] = (short)(right[i] * k);
        }
        return pcm;
    }

    /// <summary>Arrondit le saut de la dent de scie, qui sifflerait dans les aigus.</summary>
    private static double Step(double phase, double step)
    {
        if (phase < step) { double t = phase / step; return t + t - t * t - 1; }
        if (phase > 1 - step) { double t = (phase - 1) / step; return t * t + t + t + 1; }
        return 0;
    }

    /// <summary>Grande salle : le son est mélangé à un bruit qui s'éteint, différent à gauche et à droite. Calcul par transformée de Fourier.</summary>
    private static (double[] Left, double[] Right) Reverb(double[] sound, Func<double> random)
    {
        int tail = (int)(Room * Rate), size = 1;
        while (size < sound.Length + tail) size <<= 1;
        double[] re = new double[size], im = new double[size], hr = new double[size], hi = new double[size];
        sound.CopyTo(re, 0);
        double power = 0;
        for (int i = 0; i < tail; i++)
        {
            double fall = Math.Pow(1 - (double)i / tail, 3);
            (hr[i], hi[i]) = (random() * fall, random() * fall);   // gauche dans la partie réelle, droite dans l'imaginaire
            power += hr[i] * hr[i] + hi[i] * hi[i];
        }
        double gain = .00125 / Math.Sqrt(power / (2.0 * tail));
        Fourier(re, im);
        Fourier(hr, hi);
        for (int i = 0; i < size; i++)
        {
            double a = re[i] * hr[i] - im[i] * hi[i], b = re[i] * hi[i] + im[i] * hr[i];
            (re[i], im[i]) = (a, -b);   // conjugué : la même transformée fait le retour
        }
        Fourier(re, im);
        for (int i = 0; i < size; i++) { re[i] *= gain / size; im[i] *= -gain / size; }
        return (re, im);
    }

    private static void Fourier(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        double[] cos = new double[n / 2], sin = new double[n / 2];
        for (int i = 0; i < n / 2; i++) (sin[i], cos[i]) = Math.SinCos(-Math.Tau * i / n);
        for (int half = 1; half < n; half <<= 1)
        {
            int stride = n / (half * 2);
            for (int start = 0; start < n; start += half * 2)
                for (int k = 0, w = 0; k < half; k++, w += stride)
                {
                    int a = start + k, b = a + half;
                    double r = re[b] * cos[w] - im[b] * sin[w], i = re[b] * sin[w] + im[b] * cos[w];
                    (re[b], im[b]) = (re[a] - r, im[a] - i);
                    (re[a], im[a]) = (re[a] + r, im[a] + i);
                }
        }
    }

    /// <summary>Resserre l'écart entre les passages doux et l'impact : seuil -24 dB, rapport 12, attaque 3 ms, relâche 250 ms.</summary>
    private static void Compress(double[] left, double[] right, int n)
    {
        const double threshold = -24, knee = 30, ratio = 12;
        double attack = 1 - Math.Exp(-1 / (.003 * Rate)), release = 1 - Math.Exp(-1 / (.25 * Rate)), cut = 0;
        for (int i = 0; i < n; i++)
        {
            int ahead = Math.Min(n - 1, i + Rate * 6 / 1000);   // regarde 6 ms devant : l'impact est retenu avant d'arriver
            double level = 20 * Math.Log10(Math.Max(1e-6, Math.Max(Math.Abs(left[ahead]), Math.Abs(right[ahead])))), over = level - threshold;
            double want = over <= 0 ? 0 : over < knee ? (1 - 1 / ratio) * over * over / (2 * knee) : (1 - 1 / ratio) * (over - knee / 2);
            cut += (want - cut) * (want > cut ? attack : release);
            double gain = Math.Pow(10, -cut / 20);
            left[i] *= gain;
            right[i] *= gain;
        }
    }
}
