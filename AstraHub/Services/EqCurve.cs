using System.Globalization;
using System.Numerics;

namespace AstraHub.Services;

/// <summary>
/// Filtre d'égalisation paramétrique, au format d'Equalizer APO : « PK » (en cloche), « LSC » (plateau grave),
/// « HSC » (plateau aigu). Le libellé décrit ce que le filtre vise (pas, dialogues…).
/// </summary>
public record EqFilter(string Type, double Freq, double Gain, double Q, string Label)
{
    public EqFilter Scaled(double factor) => this with { Gain = Math.Round(Gain * factor, 1) };

    public string ToApo()
    {
        var inv = CultureInfo.InvariantCulture;
        return $"Filter: ON {Type} Fc {Freq.ToString("0", inv)} Hz Gain {Gain.ToString("0.0", inv)} dB Q {Q.ToString("0.00", inv)}";
    }

    public string Describe()
    {
        string hz = Freq >= 1000 ? (Freq / 1000).ToString("0.#", CultureInfo.CurrentCulture) + " kHz" : Freq.ToString("0") + " Hz";
        string where = Type switch { "LSC" => "sous " + hz, "HSC" => "dès " + hz, _ => hz };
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
        var z1 = Complex.FromPolarCoordinates(1, -2 * Math.PI * f / SampleRate);
        var z2 = z1 * z1;
        return 20 * Math.Log10((b0 + b1 * z1 + b2 * z2).Magnitude / (a0 + a1 * z1 + a2 * z2).Magnitude);
    }

    /// <summary>Égaliseur graphique : interpolation linéaire en dB sur une échelle de fréquence logarithmique.</summary>
    public static double GraphicDb(double[] bands, double f)
    {
        var freqs = EqualizerApo.Frequencies;
        if (bands.Length == 0) return 0;
        if (f <= freqs[0]) return bands[0];
        for (int i = 1; i < freqs.Length && i < bands.Length; i++)
            if (f <= freqs[i])
            {
                double t = (Math.Log(f) - Math.Log(freqs[i - 1])) / (Math.Log(freqs[i]) - Math.Log(freqs[i - 1]));
                return bands[i - 1] + (bands[i] - bands[i - 1]) * t;
            }
        return bands[Math.Min(bands.Length, freqs.Length) - 1];
    }

    public static double TotalDb(double[] bands, IEnumerable<EqFilter> filters, double f) => GraphicDb(bands, f) + filters.Sum(x => FilterDb(x, f));

    /// <summary>Fréquences de 20 Hz à 20 kHz, réparties sur une échelle logarithmique.</summary>
    public static double[] Grid(int points = 240) =>
        Enumerable.Range(0, points).Select(i => 20 * Math.Pow(1000, i / (double)(points - 1))).ToArray();

    public static double[] Response(double[] bands, IReadOnlyList<EqFilter> filters, int points = 240) =>
        Grid(points).Select(f => TotalDb(bands, filters, f)).ToArray();

    /// <summary>
    /// Préampli automatique : retire l'excédent au-delà de la marge, pour que les fortes amplifications ne
    /// saturent pas. Les réglages qui ne font que baisser des fréquences ne coûtent donc aucun volume.
    /// </summary>
    public static double AutoPreamp(double[] bands, IReadOnlyList<EqFilter> filters)
    {
        double max = Response(bands, filters).Max();
        return max > Headroom ? -Math.Round(max - Headroom, 1) : 0;
    }
}
