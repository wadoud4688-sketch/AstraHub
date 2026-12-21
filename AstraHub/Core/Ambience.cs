using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Fond sonore des menus de console du mode canapé, composé et synthétisé par AstraHub (aucun son de console) : des vagues qui
/// se brisent et des grondements sourds pour la PlayStation 2, une nappe claire pour la PS Vita. La PS3 et la Switch n'en ont
/// pas, comme les vraies. Une musique mise par l'utilisateur (<see cref="OwnSounds"/>) prend la place. Joué sur sa propre sortie :
/// les sons de navigation passent par-dessus. Montée et descente en douceur ; éteint, il ne coûte rien (ni fil, ni sortie audio).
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
    private static volatile string? _wanted;
    private static bool _running;

    /// <summary>Fait entrer le fond sonore de cette console, ou l'éteint (null), en douceur.</summary>
    public static void Set(string? console)
    {
        lock (Gate)
        {
            _wanted = console;
            if (console == null || _running) return;
            _running = true;
            new Thread(Run) { IsBackground = true, Name = "Ambiance du mode canapé" }.Start();
        }
    }

    /// <summary>Un fond sonore joue, ou finit de s'éteindre.</summary>
    public static bool Running { get { lock (Gate) return _running; } }

    private static void Run()
    {
        string? playing = null;
        OwnSounds.Sound? loop = null;   // hors du ramasse-miettes : pas de pause pendant l'affichage
        int position = 0;
        double gain = 0;
        try
        {
            while (true)
            {
                string? next = _wanted;
                if (next != null && next != playing)
                {
                    loop?.Dispose();
                    loop = null;
                    (loop, playing, position) = (Load(next), next, 0);
                }
                if (next == null || loop == null)
                {
                    lock (Gate) if (_wanted == next) { _running = false; return; }   // éteint, ou console silencieuse
                    continue;
                }
                if (!Play(loop, next, ref position, ref gain)) Thread.Sleep(2000);   // sortie perdue (casque débranché) : nouvel essai
            }
        }
        catch (Exception ex)
        {
            Log.Error("Ambiance du mode canapé", ex);
            lock (Gate) _running = false;
        }
        finally { loop?.Dispose(); }
    }

    private static OwnSounds.Sound? Load(string console)
    {
        if (OwnSounds.LoadMusic(console) is { } own) return own;
        if (console is not ("ps2" or "vita")) return null;
        var loop = new OwnSounds.Sound(Length);
        Compose(console, loop.Data);
        return loop;
    }

    /// <summary>Joue jusqu'à l'extinction. Faux si la sortie audio a été perdue ou n'a pas pu s'ouvrir.</summary>
    private static bool Play(OwnSounds.Sound loop, string console, ref int position, ref double gain)
    {
        using var done = new AutoResetEvent(false);
        var format = new WaveFormat { Tag = 1, Channels = 2, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 4, BlockAlign = 4, BitsPerSample = 16 };
        if (waveOutOpen(out var h, 0xFFFFFFFF, ref format, done.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x00050000 /*CALLBACK_EVENT*/) != 0) return _wanted != console;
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
                    bool on = _wanted == console;
                    if (!on && gain <= 0) return true;
                    var to = (short*)headers[i].Data;
                    for (int k = 0; k < Block; k++)
                    {
                        gain = Math.Clamp(gain + (on ? step : -step), 0, 1);
                        double soft = gain * gain * (3 - 2 * gain);
                        to[k * 2] = (short)(loop.Data[position * 2] * soft);
                        to[k * 2 + 1] = (short)(loop.Data[position * 2 + 1] * soft);
                        if (++position == loop.Frames) position = 0;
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
    public static void Compose(string console, short* to)
    {
        var mix = (float*)NativeMemory.AllocZeroed(Length * 2, sizeof(float));
        try
        {
            if (console == "ps2") Shore(mix); else Haze(mix);
            float peak = 1e-6f;
            for (int i = 0; i < Length * 2; i++) peak = Math.Max(peak, Math.Abs(mix[i]));
            float scale = (console == "ps2" ? 0.20f : 0.13f) * 32767 / peak;   // discret : les sons de navigation restent devant
            for (int i = 0; i < Length * 2; i++) to[i] = (short)MathF.Round(mix[i] * scale);
        }
        finally { NativeMemory.Free(mix); }
    }

    /// <summary>PlayStation 2 : grondements très graves, et des vagues qui montent, se brisent et se retirent.</summary>
    private static void Shore(float* mix)
    {
        (double Hz, double Gain, int Swell, double Depth)[] drone = { (36.71, 0.30, 1, 0.30), (55.00, 0.22, 3, 0.60), (73.42, 0.30, 2, 0.40), (110.00, 0.10, 3, 0.75) };
        for (int n = 0; n < drone.Length; n++)
            for (int ear = 0; ear < 2; ear++)   // une paire à peine désaccordée d'une oreille à l'autre : battement lent
            {
                var (hz, gain, swell, depth) = drone[n];
                Oscillate(mix + ear, Math.Round(hz * Seconds) + (ear == 0 ? -1 : 1) * (1 + n % 3), gain, swell, depth, n * 1.7 + ear * 0.9, n * 2.3 + ear * 0.6);
            }
        for (int ear = 0; ear < 2; ear++)
        {
            Breath(mix, ear, 1 + ear, 0x5EEDu + (uint)ear * 977, 85, 30, 0.60);     // roulement sous les vagues
            Breath(mix, ear, 2 + ear, 0xCAFEu + (uint)ear * 977, 380, 180, 0.030);   // vent lointain
        }
        // Vagues : départ (s), force, côté (0 gauche, 1 droite), durée de la montée et du retrait (s).
        (double At, double Gain, double Side, double Rise, double Fall)[] waves = { (0.4, 0.34, 0.35, 2.8, 2.2), (6.1, 0.24, 0.72, 2.2, 1.8), (12.0, 0.40, 0.55, 3.3, 2.6), (19.2, 0.26, 0.22, 2.4, 1.9), (24.9, 0.33, 0.66, 2.9, 2.3) };
        uint seed = 0x1D872B41;
        foreach (var w in waves)
            for (int ear = 0; ear < 2; ear++)
                Wave(mix + ear, w.At + ear * 0.09, w.Gain * Math.Sqrt(ear == 0 ? 1 - w.Side : w.Side), w.Rise, w.Fall, seed += 0x9E3779B9);
    }

    private static void Wave(float* mix, double at, double gain, double rise, double fall, uint r)
    {
        int start = (int)(at * Rate), count = (int)((rise + fall * 4.5) * Rate);
        double low = 0, band = 0, deep = 0;
        for (int i = 0; i < count; i++)
        {
            r ^= r << 13; r ^= r >> 17; r ^= r << 5;
            double t = (double)i / Rate, noise = r / 2147483648.0 - 1;
            double level = t < rise ? Math.Pow(t / rise, 2.6) : Math.Exp(-(t - rise) / fall);
            // Sourde en montant, claire quand elle se brise, puis l'écume qui file vers l'aigu.
            double hz = t < rise ? 160 + 900 * Math.Pow(t / rise, 3) : 1060 + 900 * (1 - Math.Exp(-(t - rise) / 0.8)), f = 2 * Math.Sin(Math.PI * hz / Rate);
            low += f * band;
            band += f * (noise - low - 0.95 * band);
            deep += 0.018 * (noise - deep);
            double end = Math.Min(1, (count - i) / (Rate * 0.5));
            mix[(start + i) % Length * 2] += (float)(gain * level * end * (0.62 * band + 0.38 * low + 1.7 * deep));
        }
    }

    /// <summary>PS Vita : quatre accords clairs qui se fondent l'un dans l'autre. Pas de mélodie : celle de la console n'est pas reprise.</summary>
    private static void Haze(float* mix)
    {
        double[][] chords = { new[] { 174.61, 261.63, 329.63, 440.00 }, new[] { 146.83, 261.63, 349.23, 440.00 }, new[] { 116.54, 233.08, 293.66, 440.00 }, new[] { 130.81, 261.63, 329.63, 392.00 } };
        const double each = Seconds / 4.0, over = 3.0;
        for (int c = 0; c < chords.Length; c++)
            for (int n = 0; n < chords[c].Length; n++)
                for (int ear = 0; ear < 2; ear++)
                {
                    double hz = chords[c][n] * (1 + (ear == 0 ? -1 : 1) * 0.0012), gain = (n == 0 ? 0.30 : 0.20) * (0.8 + 0.4 * ((n + ear) % 2));
                    int start = (int)(c * each * Rate), count = (int)((each + over) * Rate);
                    double w = 2 * Math.PI * hz / Rate;
                    for (int i = 0; i < count; i++)
                    {
                        double t = (double)i / Rate, u = Math.Min(1, Math.Min(t, each + over - t) / over), a = w * i;
                        mix[(start + i) % Length * 2 + ear] += (float)(gain * u * u * (3 - 2 * u) * (1 + 0.12 * Math.Sin(2 * Math.PI * 0.23 * t + n + ear)) * (Math.Sin(a) + 0.16 * Math.Sin(2 * a) + 0.05 * Math.Sin(3 * a)));
                    }
                }
        Breath(mix, 0, 1, 0xBEEF, 1500, 500, 0.010);
        Breath(mix, 1, 2, 0xF00D, 1500, 500, 0.010);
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
    private static void Breath(float* mix, int ear, int waves, uint seed, double centre, double width, double gain)
    {
        double low = 0, band = 0;
        for (int pass = 0; pass < 2; pass++)   // premier tour à vide : le filtre finit dans l'état où il commence
        {
            uint r = seed;
            for (int i = 0; i < Length; i++)
            {
                r ^= r << 13; r ^= r >> 17; r ^= r << 5;
                double noise = r / 2147483648.0 - 1, turn = 2 * Math.PI * i / Length;
                double hz = centre + width * Math.Sin(turn * waves + ear * 1.3), f = 2 * Math.Sin(Math.PI * hz / Rate);
                low += f * band;
                double high = noise - low - 0.42 * band;
                band += f * high;
                if (pass == 1) mix[i * 2 + ear] += (float)(band * gain * (0.55 + 0.45 * Math.Sin(turn * (waves + 1) + ear * 2)));
            }
        }
    }
}
