using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Sons d'interface du mode canapé, fabriqués par AstraHub lui-même (aucun fichier, aucun outil extérieur) :
/// de courtes notes synthétisées en mémoire au format WAV, jouées par Windows (PlaySound) sur la sortie audio par défaut,
/// au volume de Windows. Joués depuis un fil à part : l'interface n'attend jamais le son.
/// </summary>
public static class UiSounds
{
    public enum Kind { Move, Shelf, Select, Back, Launch }

    [DllImport("winmm.dll")] private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004;
    private const int Rate = 44100;

    /// <summary>Sons prêts à jouer, gardés en mémoire fixe pendant toute la vie de l'application (Windows les lit pendant qu'ils jouent).</summary>
    private static readonly Dictionary<Kind, IntPtr> Ready = new();
    private static readonly BlockingCollection<Kind> Queue = new(8);
    private static long _lastMove;

    static UiSounds()
    {
        Ready[Kind.Move] = Pin(Tone((1760, 0, 0.034, 0.10), (3520, 0, 0.020, 0.025)));
        Ready[Kind.Shelf] = Pin(Tone((988, 0, 0.060, 0.09), (1319, 0.045, 0.080, 0.09)));
        Ready[Kind.Select] = Pin(Tone((880, 0, 0.200, 0.10), (1319, 0.010, 0.220, 0.07), (1760, 0.020, 0.160, 0.03)));
        Ready[Kind.Back] = Pin(Tone((1319, 0, 0.060, 0.08), (880, 0.045, 0.110, 0.08)));
        Ready[Kind.Launch] = Pin(Launch());
        var worker = new Thread(() =>
        {
            foreach (var k in Queue.GetConsumingEnumerable())
                try { PlaySound(Ready[k], IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT); } catch { }
        }) { IsBackground = true, Name = "Sons de l'interface" };
        worker.Start();
    }

    /// <summary>Joue un son si l'utilisateur les a laissés activés. Les déplacements rapides ne s'empilent pas.</summary>
    public static void Play(Kind kind)
    {
        if (!App.Settings.Couch.Sounds) return;
        long now = Environment.TickCount64;
        if (kind == Kind.Move) { if (now - _lastMove < 45) return; _lastMove = now; }
        Queue.TryAdd(kind);
    }

    /// <summary>Prépare les sons à l'avance (première lecture sans délai).</summary>
    public static void Warm() { _ = Ready.Count; }

    // ───────────── Synthèse ─────────────

    /// <summary>Notes douces : (fréquence, départ s, durée s, volume). Attaque de 3 ms, extinction exponentielle.</summary>
    private static short[] Tone(params (double Freq, double Start, double Length, double Gain)[] notes)
    {
        double end = notes.Max(n => n.Start + n.Length) + 0.01;
        var mix = new double[(int)(end * Rate)];
        foreach (var (f, start, length, gain) in notes)
        {
            int from = (int)(start * Rate), count = (int)(length * Rate);
            for (int i = 0; i < count && from + i < mix.Length; i++)
            {
                double t = (double)i / Rate;
                double env = Math.Min(1, t / 0.003) * Math.Exp(-t / (length / 4.5));
                mix[from + i] += Math.Sin(2 * Math.PI * f * t) * env * gain;
            }
        }
        return Pcm(mix);
    }

    /// <summary>Lancement : un souffle qui monte (bruit filtré qui s'éclaircit) et une note claire qui s'ouvre au sommet.</summary>
    private static short[] Launch()
    {
        const double length = 0.75;
        var mix = new double[(int)(length * Rate)];
        var rnd = new Random(7);
        double low = 0;
        for (int i = 0; i < mix.Length; i++)
        {
            double t = (double)i / Rate, p = t / length;
            double cut = 0.02 + 0.25 * p;                       // filtre qui s'ouvre : le souffle monte
            low += cut * ((rnd.NextDouble() * 2 - 1) - low);
            double swell = Math.Sin(Math.PI * Math.Min(1, p / 0.75)) * (p < 0.75 ? 1 : Math.Exp(-(p - 0.75) * 12));
            mix[i] = low * swell * 0.22;
            double f = 440 * Math.Pow(2, p * 1.2);              // glissé vers le haut, une octave et un peu plus
            mix[i] += Math.Sin(2 * Math.PI * f * t) * 0.035 * swell;
        }
        // Note d'arrivée (accord clair) à 0,45 s.
        foreach (var (f, g) in new[] { (1047.0, 0.08), (1568.0, 0.05), (2093.0, 0.025) })
            for (int i = 0, from = (int)(0.45 * Rate); from + i < mix.Length; i++)
            {
                double t = (double)i / Rate;
                mix[from + i] += Math.Sin(2 * Math.PI * f * t) * Math.Min(1, t / 0.004) * Math.Exp(-t / 0.09) * g;
            }
        return Pcm(mix);
    }

    private static short[] Pcm(double[] mix)
    {
        var pcm = new short[mix.Length];
        for (int i = 0; i < mix.Length; i++) pcm[i] = (short)(Math.Clamp(mix[i], -1, 1) * 32000);
        return pcm;
    }

    /// <summary>Fichier WAV (PCM 16 bits mono) en mémoire fixe.</summary>
    private static IntPtr Pin(short[] pcm)
    {
        int data = pcm.Length * 2;
        using var ms = new MemoryStream(44 + data);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(data);
            foreach (var s in pcm) w.Write(s);
        }
        var bytes = ms.ToArray();
        IntPtr p = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, p, bytes.Length);
        return p;
    }
}
