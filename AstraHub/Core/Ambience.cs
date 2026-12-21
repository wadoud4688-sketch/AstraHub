using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Ambiance sonore du menu PlayStation 2 du mode canapé : une nappe grave, un souffle lent et quelques gouttes de verre,
/// composés et synthétisés par AstraHub (aucun son de console). Une boucle de 32 s, sans raccord audible, jouée sur sa
/// propre sortie : les sons de navigation passent par-dessus. Montée et descente en douceur ; éteinte, elle ne coûte rien
/// (ni fil, ni sortie audio ouverte).
/// </summary>
public static unsafe class Ambience
{
    public const int Rate = 44100, Seconds = 32, Length = Rate * Seconds;
    private const int Block = Rate / 25, Blocks = 4;   // 4 tampons de 40 ms
    private const double FadeSeconds = 1.4;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat { public ushort Tag, Channels; public uint SamplesPerSec, AvgBytesPerSec; public ushort BlockAlign, BitsPerSample, Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr { public IntPtr Data; public uint BufferLength, BytesRecorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }
    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr handle, uint device, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr handle, WaveHdr* header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr handle, WaveHdr* header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr handle, WaveHdr* header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr handle);

    private static readonly object Gate = new();
    private static volatile bool _on;
    private static bool _running;

    /// <summary>Fait entrer ou sortir l'ambiance, en douceur.</summary>
    public static void Set(bool on)
    {
        lock (Gate)
        {
            _on = on;
            if (!on || _running) return;
            _running = true;
            new Thread(Run) { IsBackground = true, Name = "Ambiance du mode canapé" }.Start();
        }
    }

    /// <summary>L'ambiance joue, ou finit de s'éteindre.</summary>
    public static bool Running { get { lock (Gate) return _running; } }

    private static void Run()
    {
        short* loop = null;
        int position = 0;
        double gain = 0;
        try
        {
            loop = (short*)NativeMemory.Alloc(Length * 2, sizeof(short));   // hors du ramasse-miettes : pas de pause pendant l'affichage
            Compose(loop);
            while (true)
            {
                bool ended = Play(loop, ref position, ref gain);
                lock (Gate) if (ended && !_on) { _running = false; return; }
                if (!ended) Thread.Sleep(2000);   // sortie perdue (casque débranché) : nouvel essai
            }
        }
        catch (Exception ex)
        {
            Log.Error("Ambiance du mode canapé", ex);
            lock (Gate) _running = false;
        }
        finally { NativeMemory.Free(loop); }
    }

    /// <summary>Joue jusqu'à l'extinction. Faux si la sortie audio a été perdue ou n'a pas pu s'ouvrir.</summary>
    private static bool Play(short* loop, ref int position, ref double gain)
    {
        if (!_on) return true;
        using var done = new AutoResetEvent(false);
        var format = new WaveFormat { Tag = 1, Channels = 2, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 4, BlockAlign = 4, BitsPerSample = 16 };
        if (waveOutOpen(out var h, 0xFFFFFFFF, ref format, done.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x00050000 /*CALLBACK_EVENT*/) != 0) return !_on;
        int size = sizeof(WaveHdr);
        var headers = (WaveHdr*)NativeMemory.AllocZeroed(Blocks, (nuint)size);
        var data = (short*)NativeMemory.Alloc(Block * Blocks * 2, sizeof(short));
        try
        {
            for (int i = 0; i < Blocks; i++)
            {
                headers[i].Data = (IntPtr)(data + i * Block * 2);
                headers[i].BufferLength = Block * 4;
                if (waveOutPrepareHeader(h, headers + i, size) != 0) return false;
                headers[i].Flags |= 1;   // WHDR_DONE : à remplir
            }
            const double step = 1 / (FadeSeconds * Rate);
            while (true)
            {
                for (int i = 0; i < Blocks; i++)
                {
                    if ((headers[i].Flags & 1) == 0) continue;
                    if (!_on && gain <= 0) return true;
                    var to = (short*)headers[i].Data;
                    for (int k = 0; k < Block; k++)
                    {
                        gain = Math.Clamp(gain + (_on ? step : -step), 0, 1);
                        double soft = gain * gain * (3 - 2 * gain);
                        to[k * 2] = (short)(loop[position * 2] * soft);
                        to[k * 2 + 1] = (short)(loop[position * 2 + 1] * soft);
                        if (++position == Length) position = 0;
                    }
                    headers[i].Flags &= ~1u;
                    if (waveOutWrite(h, headers + i, size) != 0) return false;
                }
                if (!done.WaitOne(1000)) return false;
            }
        }
        finally
        {
            waveOutReset(h);
            for (int i = 0; i < Blocks; i++) waveOutUnprepareHeader(h, headers + i, size);
            waveOutClose(h);
            NativeMemory.Free(data);
            NativeMemory.Free(headers);
        }
    }

    // ───────────── Composition ─────────────

    /// <summary>
    /// Écrit la boucle (stéréo entrelacée). Chaque fréquence fait un nombre entier de tours en 32 s, les filtres sont lancés un
    /// tour à vide et les échos débordent sur le début : la fin rejoint donc exactement le début.
    /// </summary>
    public static void Compose(short* to)
    {
        var mix = (float*)NativeMemory.AllocZeroed(Length * 2, sizeof(float));
        try
        {
            // Nappe : ré et la, très graves, en paires à peine désaccordées d'une oreille à l'autre (battement lent).
            (double Hz, double Gain, int Swell, double Depth)[] drone =
            {
                (36.71, 0.30, 1, 0.30), (73.42, 0.34, 2, 0.35), (110.00, 0.20, 3, 0.55), (146.83, 0.15, 2, 0.70),
                (220.00, 0.075, 5, 0.85), (293.66, 0.045, 3, 0.95), (329.63, 0.030, 4, 1.00), (440.00, 0.016, 7, 1.00),
            };
            for (int n = 0; n < drone.Length; n++)
                for (int ear = 0; ear < 2; ear++)
                {
                    var (hz, gain, swell, depth) = drone[n];
                    double turns = Math.Round(hz * Seconds) + (ear == 0 ? -1 : 1) * (1 + n % 3);
                    Oscillate(mix + ear, turns, gain, swell, depth, n * 1.7 + ear * 0.9, n * 2.3 + ear * 0.6);
                }
            Breath(mix, 0, 2, 0x5EED);
            Breath(mix, 1, 3, 0xCAFE);
            // Gouttes de verre : départ (s), note (Hz), force, côté (0 gauche, 1 droite).
            (double At, double Hz, double Gain, double Side)[] drops =
            {
                (1.6, 1174.66, 0.050, 0.25), (4.9, 880.00, 0.040, 0.80), (7.3, 1760.00, 0.022, 0.55), (10.8, 1318.51, 0.038, 0.15), (13.1, 587.33, 0.048, 0.65),
                (16.7, 1567.98, 0.026, 0.90), (18.2, 1174.66, 0.034, 0.35), (21.9, 783.99, 0.044, 0.70), (24.4, 1975.53, 0.018, 0.20), (27.0, 880.00, 0.040, 0.45), (29.8, 1318.51, 0.030, 0.85),
            };
            foreach (var d in drops)
                for (int echo = 0; echo < 6; echo++)   // l'écho passe d'un côté à l'autre et perd son brillant
                    Drop(mix, d.At + echo * 0.43, d.Hz, d.Gain * Math.Pow(0.56, echo), echo % 2 == 0 ? d.Side : 1 - d.Side, 1.0 / (1 + echo * 0.8));
            float peak = 1e-6f;
            for (int i = 0; i < Length * 2; i++) peak = Math.Max(peak, Math.Abs(mix[i]));
            float scale = 0.20f * 32767 / peak;   // ambiance discrète : les sons de navigation restent devant
            for (int i = 0; i < Length * 2; i++) to[i] = (short)MathF.Round(mix[i] * scale);
        }
        finally { NativeMemory.Free(mix); }
    }

    private static void Oscillate(float* mix, double turns, double gain, int swell, double depth, double phase, double swellPhase)
    {
        double w = 2 * Math.PI * turns / Length, v = 2 * Math.PI * swell / Length;
        double c = Math.Cos(phase), s = Math.Sin(phase), cw = Math.Cos(w), sw = Math.Sin(w);
        double c2 = Math.Cos(swellPhase), s2 = Math.Sin(swellPhase), cv = Math.Cos(v), sv = Math.Sin(v);
        for (int i = 0; i < Length; i++)
        {
            double level = gain * (1 - depth * (0.5 + 0.5 * c2));
            mix[i * 2] += (float)(level * (s + 0.18 * 2 * s * c));   // une pointe d'octave : la note se fond, sans bourdonner
            (c, s) = (c * cw - s * sw, s * cw + c * sw);
            (c2, s2) = (c2 * cv - s2 * sv, s2 * cv + c2 * sv);
        }
    }

    /// <summary>Souffle : bruit filtré dont la hauteur monte et descend lentement.</summary>
    private static void Breath(float* mix, int ear, int waves, uint seed)
    {
        double low = 0, band = 0;
        for (int pass = 0; pass < 2; pass++)   // premier tour à vide : le filtre finit dans l'état où il commence
        {
            uint r = seed;
            for (int i = 0; i < Length; i++)
            {
                r ^= r << 13; r ^= r >> 17; r ^= r << 5;
                double noise = r / 2147483648.0 - 1, turn = 2 * Math.PI * i / Length;
                double hz = 420 + 260 * Math.Sin(turn * waves + ear * 1.3), f = 2 * Math.Sin(Math.PI * hz / Rate);
                low += f * band;
                double high = noise - low - 0.42 * band;
                band += f * high;
                if (pass == 1) mix[i * 2 + ear] += (float)(band * 0.050 * (0.55 + 0.45 * Math.Sin(turn * (waves + 1) + ear * 2)));
            }
        }
    }

    /// <summary>Goutte de verre : les modes d'une lame frappée (1 ; 2,76 ; 5,40), qui s'éteignent chacun à leur vitesse.</summary>
    private static void Drop(float* mix, double at, double hz, double gain, double side, double bright)
    {
        int start = (int)(at * Rate), count = (int)(2.4 * Rate);
        double left = gain * Math.Cos(side * Math.PI / 2), right = gain * Math.Sin(side * Math.PI / 2);
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / Rate, a = 2 * Math.PI * hz * t;
            double v = Math.Min(1, t / 0.004) * (Math.Sin(a) * Math.Exp(-t / 0.55) + bright * (0.35 * Math.Sin(2.76 * a) * Math.Exp(-t / 0.20) + 0.12 * Math.Sin(5.40 * a) * Math.Exp(-t / 0.07)));
            if (i > count - 2000) v *= (count - i) / 2000.0;
            int k = (start + i) % Length;
            mix[k * 2] += (float)(v * left);
            mix[k * 2 + 1] += (float)(v * right);
        }
    }
}
