using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Sons de navigation et du mode canapé, fabriqués par AstraHub lui-même (aucun fichier, aucun outil extérieur) :
/// de courtes notes synthétisées en mémoire, jouées sur la sortie audio par défaut au volume de Windows.
/// La sortie (waveOut) est ouverte une fois et ses sons préparés à l'avance : un son part tout de suite, sans le délai
/// d'ouverture de PlaySound (gardé en secours). Joués depuis un fil à part : l'interface n'attend jamais le son.
/// </summary>
public static class UiSounds
{
    public enum Kind { Move, Shelf, Select, Back, Launch, Page, Tab, GlassMove, GlassShelf, GlassSelect, GlassBack }

    [DllImport("winmm.dll")] private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004;
    private const int Rate = 44100;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat { public ushort Tag, Channels; public uint SamplesPerSec, AvgBytesPerSec; public ushort BlockAlign, BitsPerSample, Size; }
    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr { public IntPtr Data; public uint BufferLength, BytesRecorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }
    [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr handle, uint device, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr handle);
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr handle);
    private const uint WAVE_MAPPER = 0xFFFFFFFF;
    private static readonly int HdrSize = Marshal.SizeOf<WaveHdr>();
    /// <summary>Sortie audio ouverte (suit la sortie par défaut de Windows), et un en-tête préparé par son.</summary>
    private static IntPtr _out;
    private static readonly Dictionary<Kind, IntPtr> Headers = new();
    private static bool _outFailed;

    /// <summary>Sons prêts à jouer, gardés en mémoire fixe pendant toute la vie de l'application (Windows les lit pendant qu'ils jouent).</summary>
    private static readonly Dictionary<Kind, IntPtr> Ready = new();
    private static readonly BlockingCollection<Kind?> Queue = new(8);   // null : ouvrir la sortie à l'avance
    private static long _lastMove;

    private static void Prepare()
    {
        Ready[Kind.Page] = Pin(Tone((554, 0, .085, .055), (831, .028, .105, .042)));
        Ready[Kind.Tab] = Pin(Tone((740, 0, .075, .047), (370, 0, .055, .025)));
        Ready[Kind.Move] = Pin(Creamy());
        Ready[Kind.Shelf] = Pin(Tone((988, 0, 0.060, 0.09), (1319, 0.045, 0.080, 0.09)));
        Ready[Kind.Select] = Pin(Tone((880, 0, 0.200, 0.10), (1319, 0.010, 0.220, 0.07), (1760, 0.020, 0.160, 0.03)));
        Ready[Kind.Back] = Pin(Tone((1319, 0, 0.060, 0.08), (880, 0.045, 0.110, 0.08)));
        Ready[Kind.Launch] = Pin(Launch());
        Ready[Kind.GlassMove] = Pin(Glass(0.17, 0.05, (880, 0, 0.050, 0.17)));
        Ready[Kind.GlassSelect] = Pin(Glass(0.75, 0.11, (587.33, 0, 0.16, 0.10), (1174.66, 0.055, 0.22, 0.11)));
        Ready[Kind.GlassBack] = Pin(Glass(0.60, 0.11, (1174.66, 0, 0.12, 0.09), (587.33, 0.060, 0.18, 0.11)));
        Ready[Kind.GlassShelf] = Pin(Arrival());
    }

    static UiSounds()
    {
        var worker = new Thread(() =>
        {
            try { Prepare(); } catch (Exception ex) { Log.Error("Synthèse audio", ex); return; }
            bool desktop = false;
            while (true)
            {
                if (!Queue.TryTake(out var k, desktop && _out != IntPtr.Zero ? 15000 : Timeout.Infinite))
                {
                    Close();
                    continue;
                }
                try
                {
                    desktop = k is Kind.Page or Kind.Tab;
                    if (desktop && !App.Settings.NavigationSounds) continue;
                    if (k is not { } kind) { if (_out == IntPtr.Zero) Open(); }
                    else if (Write(kind) || PlaySound(Ready[kind], IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT))
                    {
                        if (desktop) Interlocked.Increment(ref _accepted);
                    }
                }
                catch { }
            }
        }) { IsBackground = true, Name = "Sons de l'interface" };
        worker.Start();
    }

    private static long _lastNavigation = -100;
    private static int _accepted;
    internal static int Accepted => Volatile.Read(ref _accepted);
    internal static void Navigate(bool tab)
    {
        long now = Environment.TickCount64;
        if (!App.Settings.NavigationSounds || now - _lastNavigation < 100) return;
        _lastNavigation = now;
        Queue.TryAdd(tab ? Kind.Tab : Kind.Page);
    }

    /// <summary>Menu PlayStation 2 du mode canapé : la navigation sonne comme du verre.</summary>
    public static volatile bool GlassMenu;

    /// <summary>Joue un son si l'utilisateur les a laissés activés. Les déplacements rapides ne s'empilent pas.</summary>
    public static void Play(Kind kind)
    {
        if (!App.Settings.Couch.Sounds) return;
        if (GlassMenu) kind = kind switch { Kind.Move => Kind.GlassMove, Kind.Shelf => Kind.GlassShelf, Kind.Select => Kind.GlassSelect, Kind.Back => Kind.GlassBack, _ => kind };
        long now = Environment.TickCount64;
        if (kind is Kind.Move or Kind.GlassMove) { if (now - _lastMove < 45) return; _lastMove = now; }
        Queue.TryAdd(kind);
    }

    /// <summary>Ouvre la sortie audio à l'avance (elle met environ 0,3 s à s'ouvrir) : le premier son part sans délai.</summary>
    public static void Warm() { if (App.Settings.Couch.Sounds) Queue.TryAdd(null); }

    /// <summary>Joue un son sur la sortie gardée ouverte (coupe le son précédent). Faux si la sortie n'est pas utilisable.</summary>
    private static bool Write(Kind kind)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (_out == IntPtr.Zero && !Open()) return false;
            waveOutReset(_out);
            if (waveOutWrite(_out, Headers[kind], HdrSize) == 0) return true;
            Close();   // sortie perdue (casque débranché…) : rouverte une fois
        }
        return false;
    }

    private static bool Open()
    {
        if (_outFailed) return false;
        var format = new WaveFormat { Tag = 1, Channels = 1, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 2, BlockAlign = 2, BitsPerSample = 16 };
        if (waveOutOpen(out var h, WAVE_MAPPER, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0) { _outFailed = true; return false; }
        foreach (var (kind, wav) in Ready)
        {
            var hdr = Marshal.AllocHGlobal(HdrSize);
            Marshal.StructureToPtr(new WaveHdr { Data = wav + 44, BufferLength = (uint)Marshal.ReadInt32(wav, 40) }, hdr, false);
            if (waveOutPrepareHeader(h, hdr, HdrSize) != 0) { Marshal.FreeHGlobal(hdr); waveOutClose(h); _outFailed = true; return false; }
            Headers[kind] = hdr;
        }
        _out = h;
        return true;
    }

    private static void Close()
    {
        if (_out == IntPtr.Zero) return;
        waveOutReset(_out);
        foreach (var hdr in Headers.Values) { waveOutUnprepareHeader(_out, hdr, HdrSize); Marshal.FreeHGlobal(hdr); }
        Headers.Clear();
        waveOutClose(_out);
        _out = IntPtr.Zero;
    }

    // ───────────── Synthèse ─────────────

    /// <summary>
    /// Défilement : le « toc » d'avant (même note, 740 Hz), en plus crémeux : attaque adoucie, plus de clic aigu,
    /// une sous-note qui l'arrondit, et un filtre qui retire le brillant.
    /// </summary>
    private static short[] Creamy()
    {
        const double length = 0.10;
        var mix = new double[(int)(length * Rate)];
        double low = 0;
        for (int i = 0; i < mix.Length; i++)
        {
            double t = (double)i / Rate;
            double attack = Math.Min(1, t / 0.005);
            double v = Math.Sin(2 * Math.PI * 740 * t) * Math.Exp(-t / 0.021) * 0.22
                     + Math.Sin(2 * Math.PI * 1480 * t) * Math.Exp(-t / 0.008) * 0.035
                     + Math.Sin(2 * Math.PI * 370 * t) * Math.Exp(-t / 0.016) * 0.07;
            low += 0.35 * (v * attack - low);   // filtre doux (environ 3 kHz) : le son est rond, pas brillant
            mix[i] = low;
        }
        return Pcm(mix);
    }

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

    /// <summary>Lancement : un arpège clair qui monte (do, mi, sol, do), posé sur une note grave qui résonne. Aucun bruit de souffle.</summary>
    private static short[] Launch() => Tone(
        (523.25, 0.00, 0.50, 0.09), (659.25, 0.08, 0.50, 0.09), (783.99, 0.16, 0.55, 0.09), (1046.50, 0.24, 0.90, 0.11),
        (1567.98, 0.24, 0.60, 0.03), (2093.00, 0.24, 0.40, 0.02),
        (261.63, 0.00, 1.10, 0.06), (392.00, 0.12, 1.00, 0.04));

    /// <summary>Verre frappé : (fréquence, départ s, extinction s, volume), les modes d'une lame (1 ; 2,76 ; 5,40) et un petit écho.</summary>
    private static short[] Glass(double length, double echo, params (double Freq, double Start, double Decay, double Gain)[] notes)
    {
        var mix = new double[(int)(length * Rate)];
        foreach (var (f, start, decay, gain) in notes)
            for (int k = 0; k < 4; k++)
            {
                double level = gain * Math.Pow(0.34, k), bright = 1.0 / (1 + k);
                for (int i = (int)((start + k * echo) * Rate), from = i; i < mix.Length; i++)
                {
                    double t = (double)(i - from) / Rate, a = 2 * Math.PI * f * t;
                    mix[i] += level * Math.Min(1, t / 0.002) * (Math.Sin(a) * Math.Exp(-t / decay)
                        + bright * (0.42 * Math.Sin(2.76 * a) * Math.Exp(-t / (decay * 0.38)) + 0.16 * Math.Sin(5.40 * a) * Math.Exp(-t / (decay * 0.14))));
                }
            }
        int fade = Math.Min(mix.Length, Rate / 50);
        for (int i = 0; i < fade; i++) mix[mix.Length - 1 - i] *= (double)i / fade;
        return Pcm(mix);
    }

    /// <summary>Arrivée dans le menu : une vague grave qui se soulève, puis un accord de verre qui s'ouvre.</summary>
    private static short[] Arrival()
    {
        var glass = Glass(2.3, 0.23, (587.33, 0.38, 0.55, 0.050), (880, 0.46, 0.55, 0.045), (1318.51, 0.56, 0.60, 0.040), (1760, 0.68, 0.50, 0.022));
        var mix = new double[glass.Length];
        for (int i = 0; i < mix.Length; i++)
        {
            double t = (double)i / Rate, swell = t < 0.42 ? Math.Pow(t / 0.42, 2) : Math.Exp(-(t - 0.42) / 0.55);
            double low = Math.Sin(2 * Math.PI * 73.42 * t) + 0.55 * Math.Sin(2 * Math.PI * 110 * t + 0.4) + 0.30 * Math.Sin(2 * Math.PI * 146.83 * t + 1);
            mix[i] = glass[i] / 32000.0 + low * swell * 0.12 * Math.Min(1, (mix.Length - i) / (Rate * 0.05));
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
