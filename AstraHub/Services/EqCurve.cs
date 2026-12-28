using System.Globalization;
using System.Numerics;

namespace AstraHub.Services;

/// <summary>
/// Filtre d'égalisation paramétrique, au format d'Equalizer APO : « PK » (en cloche), « LSC » (plateau grave),
/// « HSC » (plateau aigu), « LS » (plateau grave noté par sa fréquence de coin, comme dans les réglages publiés). Le libellé décrit ce que le filtre vise (pas, dialogues…).
/// </summary>
public record EqFilter(string Type, double Freq, double Gain, double Q, string Label)
{
    public EqFilter Scaled(double factor) => this with { Gain = Math.Round(Gain * factor, 1) };

    /// <summary>
    /// « LS » ramené à « LSC » : même plateau, noté par sa fréquence centrale, la seule que connaît le moteur. Formule d'Equalizer APO
    /// (BiQuadFilter.cpp) ; prendre 70 Hz pour le centre couperait nettement moins de graves que ce que l'auteur du réglage entendait.
    /// </summary>
    public EqFilter Centered()
    {
        if (Type != "LS") return this;
        double a = Math.Pow(10, Gain / 40), slope = 1 / ((1 / (Q * Q) - 2) / (a + 1 / a) + 1);
        return this with { Type = "LSC", Freq = Freq * Math.Pow(10, Math.Abs(Gain) / 80 / slope) };
    }

    public string ToApo()
    {
        var inv = CultureInfo.InvariantCulture;
        return $"Filter: ON {Type} Fc {Freq.ToString("0.#", inv)} Hz Gain {Gain.ToString("0.0", inv)} dB Q {Q.ToString("0.00", inv)}";
    }

    public string Describe()
    {
        string hz = Freq >= 1000 ? (Freq / 1000).ToString("0.#", CultureInfo.CurrentCulture) + " kHz" : Freq.ToString("0") + " Hz";
        string where = Type switch { "LSC" or "LS" => "sous " + hz, "HSC" => "dès " + hz, _ => hz };
        string gain = (Gain > 0 ? "+" : Gain < 0 ? "−" : "") + Math.Abs(Gain).ToString("0.#", CultureInfo.CurrentCulture) + " dB";
        return $"{where} {gain}" + (Label.Length > 0 ? $" ({Label})" : "");
    }
}

/// <summary>Réponse en fréquence d'un réglage : égaliseur 10 bandes + filtres paramétriques, comme les calcule Equalizer APO.</summary>
public static class EqCurve
{
    private const double SampleRate = 48000;
    /// <summary>Marge acceptée au-dessus de 0 dB avant compensation : garde du volume, la saturation restant improbable.</summary>
    public const double Headroom = 3;

    /// <summary>Gain (dB) d'un filtre biquad à la fréquence f (formules RBJ, celles d'Equalizer APO).</summary>
    public static double FilterDb(EqFilter filter, double f)
    {
        if (filter.Gain == 0) return 0;
        filter = filter.Centered();
        double a = Math.Pow(10, filter.Gain / 40), w0 = 2 * Math.PI * filter.Freq / SampleRate;
        double cos = Math.Cos(w0), alpha = Math.Sin(w0) / (2 * filter.Q), sqrtA2 = 2 * Math.Sqrt(a) * alpha;
        double b0, b1, b2, a0, a1, a2;
        switch (filter.Type)
        {
            case "LSC":
                b0 = a * ((a + 1) - (a - 1) * cos + sqrtA2); b1 = 2 * a * ((a - 1) - (a + 1) * cos); b2 = a * ((a + 1) - (a - 1) * cos - sqrtA2);
                a0 = (a + 1) + (a - 1) * cos + sqrtA2; a1 = -2 * ((a - 1) + (a + 1) * cos); a2 = (a + 1) + (a - 1) * cos - sqrtA2;
                break;
            case "HSC":
                b0 = a * ((a + 1) + (a - 1) * cos + sqrtA2); b1 = -2 * a * ((a - 1) + (a + 1) * cos); b2 = a * ((a + 1) + (a - 1) * cos - sqrtA2);
                a0 = (a + 1) - (a - 1) * cos + sqrtA2; a1 = 2 * ((a - 1) - (a + 1) * cos); a2 = (a + 1) - (a - 1) * cos - sqrtA2;
                break;
            default:   // PK
                b0 = 1 + alpha * a; b1 = -2 * cos; b2 = 1 - alpha * a;
                a0 = 1 + alpha / a; a1 = -2 * cos; a2 = 1 - alpha / a;
                break;
        }
        return Db(b0, b1, b2, a0, a1, a2, f);
    }

    private static double Db(double b0, double b1, double b2, double a0, double a1, double a2, double f)
    {
        var z1 = Complex.FromPolarCoordinates(1, -2 * Math.PI * f / SampleRate);
        var z2 = z1 * z1;
        return 20 * Math.Log10((b0 + b1 * z1 + b2 * z2).Magnitude / (a0 + a1 * z1 + a2 * z2).Magnitude);
    }

    /// <summary>
    /// Les dix bandes en filtres. Deux bandes voisines se mêlent toujours un peu : les gains sont corrigés pour que la courbe passe
    /// exactement par chaque curseur. Le moteur reçoit ces filtres-là, donc la courbe dessinée est bien celle qu'on entend.
    /// </summary>
    public static EqFilter[] BandFilters(double[] bands)
    {
        var freqs = EqualizerApo.Frequencies;
        if (bands.All(b => b == 0)) return Array.Empty<EqFilter>();
        double Wanted(int i) => i < bands.Length ? bands[i] : 0;
        var f = freqs.Select((hz, i) => new EqFilter("PK", hz, Wanted(i), 1.41, "")).ToArray();
        for (int turn = 0; turn < 12; turn++)
            for (int i = 0; i < f.Length; i++)
                f[i] = f[i] with { Gain = Math.Clamp(f[i].Gain + Wanted(i) - f.Sum(x => FilterDb(x, freqs[i])), -24, 24) };
        return f.Select(x => x with { Gain = Math.Round(x.Gain, 2) }).ToArray();
    }

    /// <summary>Fréquences de 20 Hz à 20 kHz, réparties sur une échelle logarithmique.</summary>
    public static double[] Grid(int points = 240) =>
        Enumerable.Range(0, points).Select(i => 20 * Math.Pow(1000, i / (double)(points - 1))).ToArray();

    public static double[] Response(double[] bands, IReadOnlyList<EqFilter> filters, int points = 240) =>
        Response(filters.Concat(BandFilters(bands)).ToArray(), points);

    private static double[] Response(EqFilter[] all, int points) => Grid(points).Select(f => all.Sum(x => FilterDb(x, f))).ToArray();

    /// <summary>Ce qu'un thème bien marqué ajoute au volume perçu, en dB : assez pour qu'il ait de l'élan, trop peu pour crier.</summary>
    private const double Lift = 2;

    /// <summary>
    /// Poids de chaque fréquence dans le volume perçu : l'oreille selon la norme BS.1770 (celle de la télévision et de YouTube), sur un
    /// programme moyen, plat par octave jusqu'à 1 kHz puis de moins en moins fort.
    /// </summary>
    private static readonly (double Freq, double Weight)[] Heard = Grid(120).Where(f => f is >= 40 and <= 14000).Select(f => (f, Math.Pow(10, (
        Db(1.53512485958697, -2.69169619938640, 1.19839281085285, 1, -1.69065929318241, 0.73248077421585, f) + Db(1, -2, 1, 1, -1.99004745483398, 0.99007225036621, f)
        - 4 * Math.Max(0, Math.Log2(f / 1000))) / 10))).ToArray();

    /// <summary>
    /// Compensation du moteur d'AstraHub : le volume perçu reste celui du son d'origine, plus un léger élan qui grandit avec le réglage
    /// (rien pour une retouche minuscule, 2 dB pour un thème entier). Le limiteur retient les pointes. À volume strictement égal, les
    /// thèmes passaient inaperçus (28/12).
    /// </summary>
    public static double LoudnessPreamp(double[] bands, IReadOnlyList<EqFilter> filters)
    {
        var all = filters.Concat(BandFilters(bands)).ToArray();
        if (all.Length == 0) return 0;
        var gains = Heard.Select(h => all.Sum(x => FilterDb(x, h.Freq))).ToArray();
        double louder = 10 * Math.Log10(Heard.Zip(gains, (h, g) => h.Weight * Math.Pow(10, g / 10)).Sum() / Heard.Sum(h => h.Weight));
        return Math.Round(Math.Clamp(Math.Min(Lift, gains.Average(Math.Abs)) - louder, -12, 6), 1);
    }

    /// <summary>
    /// Préampli automatique d'Equalizer APO, qui n'a pas de limiteur : retire l'excédent au-delà de la marge, pour que les fortes amplifications ne
    /// saturent pas. Les réglages qui ne font que baisser des fréquences ne coûtent donc aucun volume.
    /// </summary>
    public static double AutoPreamp(double[] bands, IReadOnlyList<EqFilter> filters)
    {
        double max = Response(bands, filters).Max();
        return max > Headroom ? -Math.Round(max - Headroom, 1) : 0;
    }
}
