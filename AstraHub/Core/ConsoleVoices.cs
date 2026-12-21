namespace AstraHub.Core;

/// <summary>
/// Sons des menus de console, synthétisés par AstraHub pour se rapprocher de ceux de chaque machine : aucun enregistrement ni
/// fichier de console. Qui veut les siens au détail près met ses propres fichiers à la place (<see cref="OwnSounds"/>).
/// </summary>
internal static class ConsoleVoices
{
    private const int Rate = 44100;

    /// <summary>Le son de cette console, ou null si elle n'en a pas pour ce geste (le son habituel est joué, ou rien).</summary>
    public static short[]? Make(string console, UiSounds.Kind kind) => (console, kind) switch
    {
        // PlayStation 2 : verre frappé.
        ("ps2", UiSounds.Kind.Move) => Glass(0.17, 0.05, (880, 0, 0.050, 0.17)),
        ("ps2", UiSounds.Kind.Select) => Glass(0.75, 0.11, (587.33, 0, 0.16, 0.10), (1174.66, 0.055, 0.22, 0.11)),
        ("ps2", UiSounds.Kind.Back) => Glass(0.60, 0.11, (1174.66, 0, 0.12, 0.09), (587.33, 0.060, 0.18, 0.11)),
        ("ps2", UiSounds.Kind.Shelf) => Arrival(),
        ("ps2", UiSounds.Kind.Launch) => Plunge(),

        // PlayStation 3 : le menu en croix fait un « tic » sec et court ; la console démarre sur un orchestre qui s'accorde.
        ("ps3", UiSounds.Kind.Move) => Mix(0.07, Tick(0, 1250, 0.17)),
        ("ps3", UiSounds.Kind.Select) => Mix(0.26, Tick(0, 1250, 0.13), Tone(0.045, 1870, 0.055, 0.13), Tone(0.045, 935, 0.040, 0.05)),
        ("ps3", UiSounds.Kind.Back) => Mix(0.20, Tick(0, 1050, 0.13), Tone(0.040, 700, 0.045, 0.13)),
        ("ps3", UiSounds.Kind.Shelf) => Orchestra(3.4, 0.17),
        ("ps3", UiSounds.Kind.Launch) => Orchestra(2.2, 0.15),

        // Switch : petits claquements boisés, très courts ; une étagère s'ouvre sur le double « clac » d'une manette qui se clipse.
        ("switch", UiSounds.Kind.Move) => Mix(0.06, Pop(0, 1750, 1180, 0.007, 0.011, 0.20), Snap(0, 3400, 0.0022, 0.05)),
        ("switch", UiSounds.Kind.Select) => Mix(0.30, Pop(0, 780, 1175, 0.022, 0.035, 0.16), Pop(0.060, 1568, 1760, 0.012, 0.060, 0.14)),
        ("switch", UiSounds.Kind.Back) => Mix(0.18, Pop(0, 1320, 800, 0.028, 0.034, 0.18)),
        ("switch", UiSounds.Kind.Shelf) => Mix(0.24, Snap(0, 2300, 0.0060, 0.19), Pop(0, 420, 300, 0.010, 0.014, 0.16), Snap(0.068, 2900, 0.0075, 0.26), Pop(0.068, 520, 340, 0.010, 0.020, 0.20)),
        ("switch", UiSounds.Kind.Launch) => Mix(0.95, Pop(0, 700, 1046.5, 0.018, 0.045, 0.14), Pop(0.075, 1046.5, 1318.5, 0.018, 0.050, 0.14), Pop(0.150, 1318.5, 1568, 0.018, 0.17, 0.16), Tone(0.150, 2093, 0.13, 0.05), Tone(0.150, 784, 0.16, 0.05)),
        ("switch", UiSounds.Kind.Limit) => Mix(0.12, Pop(0, 230, 150, 0.018, 0.030, 0.30), Snap(0, 700, 0.004, 0.06)),

        // PS Vita : des bulles qu'on touche.
        ("vita", UiSounds.Kind.Move) => Mix(0.14, Pop(0, 500, 830, 0.040, 0.026, 0.19)),
        ("vita", UiSounds.Kind.Select) => Mix(0.34, Pop(0, 520, 780, 0.035, 0.032, 0.17), Pop(0.085, 780, 1170, 0.035, 0.050, 0.16)),
        ("vita", UiSounds.Kind.Back) => Mix(0.32, Pop(0, 900, 620, 0.035, 0.032, 0.16), Pop(0.085, 600, 400, 0.035, 0.050, 0.17)),
        ("vita", UiSounds.Kind.Shelf) => Mix(1.6, Chime(0, 698.46, 0.10), Chime(0.10, 880, 0.10), Chime(0.20, 1046.5, 0.10), Chime(0.32, 1396.9, 0.11)),
        ("vita", UiSounds.Kind.Launch) => Mix(1.4, Pop(0, 420, 900, 0.090, 0.060, 0.16), Chime(0.11, 1046.5, 0.10), Chime(0.21, 1318.5, 0.10), Chime(0.31, 1568, 0.11)),
        _ => null,
    };

    // ───────────── Outils ─────────────
    private delegate void Voice(double[] mix);

    /// <summary>Superpose des voix ; les derniers 8 ms s'éteignent en douceur.</summary>
    private static short[] Mix(double length, params Voice[] voices)
    {
        var mix = new double[(int)(length * Rate)];
        foreach (var voice in voices) voice(mix);
        int fade = Math.Min(mix.Length, Rate / 125);
        for (int i = 0; i < fade; i++) mix[mix.Length - 1 - i] *= (double)i / fade;
        return UiSounds.Pcm(mix);
    }

    private static void Each(double[] mix, double start, Func<double, double> value)
    {
        for (int i = Math.Max(0, (int)(start * Rate)), from = i; i < mix.Length; i++) mix[i] += value((double)(i - from) / Rate);
    }

    private static Voice Tone(double start, double hz, double decay, double gain) => mix =>
        Each(mix, start, t => gain * Math.Min(1, t / 0.002) * Math.Sin(2 * Math.PI * hz * t) * Math.Exp(-t / decay));

    /// <summary>« Tic » sec : une note, son octave à peine audible, un corps grave.</summary>
    private static Voice Tick(double start, double hz, double gain) => mix => Each(mix, start, t => gain * Math.Min(1, t / 0.0008) *
        (Math.Sin(2 * Math.PI * hz * t) * Math.Exp(-t / 0.0085) + 0.30 * Math.Sin(4 * Math.PI * hz * t) * Math.Exp(-t / 0.0035) + 0.45 * Math.Sin(2 * Math.PI * hz * 0.34 * t) * Math.Exp(-t / 0.012)));

    /// <summary>Note dont la hauteur glisse de <paramref name="from"/> à <paramref name="to"/> : bouchon, bulle.</summary>
    private static Voice Pop(double start, double from, double to, double glide, double decay, double gain) => mix =>
    {
        double phase = 0;
        Each(mix, start, t =>
        {
            phase += 2 * Math.PI * (to + (from - to) * Math.Exp(-t / glide)) / Rate;
            return gain * Math.Min(1, t / 0.0015) * (Math.Sin(phase) + 0.12 * Math.Sin(2 * phase)) * Math.Exp(-t / decay);
        });
    };

    /// <summary>Claquement : bruit très bref autour d'une fréquence.</summary>
    private static Voice Snap(double start, double hz, double decay, double gain) => mix =>
    {
        double low = 0, band = 0, f = 2 * Math.Sin(Math.PI * hz / Rate);
        uint r = 0x9E3779B9;
        Each(mix, start, t =>
        {
            r ^= r << 13; r ^= r >> 17; r ^= r << 5;
            low += f * band;
            band += f * ((r / 2147483648.0 - 1) * Math.Exp(-t / decay) - low - 0.55 * band);
            return gain * band;
        });
    };

    /// <summary>Lame douce avec un petit écho.</summary>
    private static Voice Chime(double start, double hz, double gain) => mix =>
    {
        for (int k = 0; k < 3; k++)
        {
            double level = gain * Math.Pow(0.32, k);
            Each(mix, start + k * 0.21, t => level * Math.Min(1, t / 0.004) * (Math.Sin(2 * Math.PI * hz * t) * Math.Exp(-t / 0.26) + 0.22 * Math.Sin(2 * Math.PI * hz * 3.9 * t) * Math.Exp(-t / 0.045)));
        }
    };

    /// <summary>
    /// Orchestre qui s'accorde : un la, puis les cordes à vide des autres (ré, sol, do, mi) entrent l'une après l'autre, chacune
    /// jouée par quatre archets à peine faux qui se rejoignent. L'ensemble enfle puis se retire.
    /// </summary>
    private static short[] Orchestra(double length, double level)
    {
        var mix = new double[(int)(length * Rate)];
        (double Hz, double At, double Gain)[] strings = { (440, 0, 1), (220, 0.05, 0.9), (293.66, 0.16, 0.8), (146.83, 0.22, 0.8), (659.26, 0.30, 0.45), (196, 0.38, 0.7), (130.81, 0.46, 0.6), (880, 0.42, 0.28) };
        for (int s = 0; s < strings.Length; s++)
            for (int bow = 0; bow < 4; bow++)
            {
                var (hz, at, gain) = strings[s];
                double off = (bow - 1.5) * 0.0042 * (s % 2 == 0 ? 1 : -1), phase = s * 1.7 + bow * 2.1, sway = 4.8 + 0.31 * bow + 0.17 * s;
                var weight = new double[(int)Math.Min(9, 5200 / hz)];
                for (int n = 0; n < weight.Length; n++) weight[n] = gain * 0.05 / Math.Pow(n + 1, 1.35);
                double step = 0, swell = 0;
                for (int i = (int)(at * length / 3.4 * Rate), k = 0; i < mix.Length; i++, k++)
                {
                    if ((k & 63) == 0)
                    {
                        // Faux au départ, juste ensuite ; vibrato léger qui arrive avec le son.
                        double t = (double)k / Rate;
                        step = 2 * Math.PI * hz * (1 + off * (0.35 + Math.Exp(-t / 0.7)) + 0.0022 * Math.Sin(2 * Math.PI * sway * t + bow)) / Rate;
                    }
                    swell += (1 - swell) / (0.28 * Rate);
                    phase += step;
                    // sin(nθ) = 2 cos θ · sin((n-1)θ) - sin((n-2)θ) : un seul sinus par échantillon.
                    var (s1, c1) = Math.SinCos(phase);
                    double before = 0, now = s1, v = 0;
                    foreach (double w in weight) { v += w * now; (before, now) = (now, 2 * c1 * now - before); }
                    mix[i] += v * swell;
                }
            }
        double peak = 1e-9;
        for (int i = 0; i < mix.Length; i++)
        {
            double u = (double)i / mix.Length;
            mix[i] *= Math.Pow(Math.Sin(Math.PI * Math.Pow(u, 0.72)), 1.3);
            peak = Math.Max(peak, Math.Abs(mix[i]));
        }
        for (int i = 0; i < mix.Length; i++) mix[i] *= level / peak;
        return UiSounds.Pcm(mix);
    }

    /// <summary>Verre frappé : (fréquence, départ s, extinction s, volume), les modes d'une lame (1 ; 2,76 ; 5,40) et un petit écho.</summary>
    private static short[] Glass(double length, double echo, params (double Freq, double Start, double Decay, double Gain)[] notes)
    {
        var mix = new double[(int)(length * Rate)];
        foreach (var (f, start, decay, gain) in notes)
            for (int k = 0; k < 4; k++)
            {
                double level = gain * Math.Pow(0.34, k), bright = 1.0 / (1 + k);
                Each(mix, start + k * echo, t =>
                {
                    double a = 2 * Math.PI * f * t;
                    return level * Math.Min(1, t / 0.002) * (Math.Sin(a) * Math.Exp(-t / decay)
                        + bright * (0.42 * Math.Sin(2.76 * a) * Math.Exp(-t / (decay * 0.38)) + 0.16 * Math.Sin(5.40 * a) * Math.Exp(-t / (decay * 0.14))));
                });
            }
        int fade = Math.Min(mix.Length, Rate / 50);
        for (int i = 0; i < fade; i++) mix[mix.Length - 1 - i] *= (double)i / fade;
        return UiSounds.Pcm(mix);
    }

    /// <summary>Arrivée dans le menu PS2 : une vague grave qui se soulève, puis un accord de verre qui s'ouvre.</summary>
    private static short[] Arrival() => Swell(0.42, 0.55, 0.12, Glass(2.3, 0.23, (587.33, 0.38, 0.55, 0.050), (880, 0.46, 0.55, 0.045), (1318.51, 0.56, 0.60, 0.040), (1760, 0.68, 0.50, 0.022)));

    /// <summary>Lancement d'un jeu PS2 : la même vague, plus brève et plus profonde, qui emporte une seule note.</summary>
    private static short[] Plunge() => Swell(0.20, 0.62, 0.17, Glass(1.9, 0.26, (440, 0.04, 0.42, 0.060), (587.33, 0.10, 0.46, 0.055)));

    private static short[] Swell(double rise, double fall, double level, short[] glass)
    {
        var mix = new double[glass.Length];
        for (int i = 0; i < mix.Length; i++)
        {
            double t = (double)i / Rate, swell = t < rise ? Math.Pow(t / rise, 2) : Math.Exp(-(t - rise) / fall);
            double low = Math.Sin(2 * Math.PI * 73.42 * t) + 0.55 * Math.Sin(2 * Math.PI * 110 * t + 0.4) + 0.30 * Math.Sin(2 * Math.PI * 146.83 * t + 1);
            mix[i] = glass[i] / 32000.0 + low * swell * level * Math.Min(1, (mix.Length - i) / (Rate * 0.05));
        }
        return UiSounds.Pcm(mix);
    }
}
