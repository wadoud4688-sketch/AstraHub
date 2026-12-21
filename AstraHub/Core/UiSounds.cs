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
    public enum Kind { Move, Shelf, Select, Back, Launch, Limit, Page, Tab }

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
    private static readonly Dictionary<(string Set, Kind), IntPtr> Headers = new();
    private static bool _outFailed;

    /// <summary>Sons prêts à jouer, gardés en mémoire fixe pendant toute la vie de l'application (Windows les lit pendant qu'ils jouent).</summary>
    private static readonly Dictionary<(string Set, Kind), IntPtr> Ready = new();
    /// <summary>État des fichiers de l'utilisateur quand les sons d'une console ont été préparés.</summary>
    private static readonly Dictionary<string, string> Stamps = new();
    /// <summary>Son à jouer (console, geste) ; sans geste : préparer les sons de cette console et ouvrir la sortie à l'avance.</summary>
    private static readonly BlockingCollection<(string Set, Kind? Kind)> Queue = new(8);
    private static long _lastMove;

    private static void Prepare()
    {
        Ready[("", Kind.Page)] = Pin(Tone((554, 0, .085, .055), (831, .028, .105, .042)));
        Ready[("", Kind.Tab)] = Pin(Tone((740, 0, .075, .047), (370, 0, .055, .025)));
        Ready[("", Kind.Move)] = Pin(Creamy());
        Ready[("", Kind.Shelf)] = Pin(Tone((988, 0, 0.060, 0.09), (1319, 0.045, 0.080, 0.09)));
        Ready[("", Kind.Select)] = Pin(Tone((880, 0, 0.200, 0.10), (1319, 0.010, 0.220, 0.07), (1760, 0.020, 0.160, 0.03)));
        Ready[("", Kind.Back)] = Pin(Tone((1319, 0, 0.060, 0.08), (880, 0.045, 0.110, 0.08)));
        Ready[("", Kind.Launch)] = Pin(Launch());
    }

    /// <summary>Sons d'une console : ceux de l'utilisateur, sinon ceux d'AstraHub. Refaits seulement si ses fichiers ont changé.</summary>
    /// <param name="look">Regarder si ses fichiers ont changé (à l'arrivée sur la console, pas à chaque son).</param>
    private static void Prepare(string set, bool look)
    {
        if (set.Length == 0 || !look && Stamps.ContainsKey(set)) return;
        string stamp = OwnSounds.Stamp(set);
        if (Stamps.TryGetValue(set, out var known) && known == stamp) return;
        if (known != null) Close();   // la sortie tient encore les anciens
        foreach (var kind in new[] { Kind.Move, Kind.Shelf, Kind.Select, Kind.Back, Kind.Launch, Kind.Limit })
        {
            if (Ready.Remove((set, kind), out var old)) Marshal.FreeHGlobal(old);
            if ((OwnSounds.Load(set, kind) ?? ConsoleVoices.Make(set, kind)) is { } sound) Ready[(set, kind)] = Pin(sound);
        }
        Stamps[set] = stamp;
    }

    static UiSounds()
    {
        var worker = new Thread(() =>
        {
            try { Prepare(); } catch (Exception ex) { Log.Error("Synthèse audio", ex); return; }
            bool desktop = false;
            while (true)
            {
                if (!Queue.TryTake(out var next, desktop && _out != IntPtr.Zero ? 15000 : Timeout.Infinite))
                {
                    Close();
                    continue;
                }
                try
                {
                    desktop = next.Kind is Kind.Page or Kind.Tab;
                    if (desktop && !App.Settings.NavigationSounds) continue;
                    Prepare(next.Set, next.Kind == null);
                    if (next.Kind is not { } kind) { if (_out == IntPtr.Zero) Open(); continue; }
                    var key = (next.Set, kind);
                    if (!Ready.ContainsKey(key)) key = ("", kind);
                    if (!Ready.TryGetValue(key, out var sound)) continue;   // geste muet sur cette console
                    if (Write(key) || PlaySound(sound, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT))
                    {
                        if (desktop) Interlocked.Increment(ref _accepted);
                    }
                }
                catch (Exception ex) { Log.Error("Sons de l'interface", ex); }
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
        Queue.TryAdd(("", tab ? Kind.Tab : Kind.Page));
    }

    private static volatile string _console = "";
    /// <summary>Menu de console affiché dans le mode canapé (« ps2 », « switch »…) : la navigation prend ses sons. Null : sons habituels.</summary>
    public static string? Console
    {
        get => _console.Length > 0 ? _console : null;
        set
        {
            if (_console == (value ?? "")) return;
            _console = value ?? "";
            if (value != null && App.Settings.Couch.Sounds) Queue.TryAdd((value, null));
        }
    }

    /// <summary>Joue un son si l'utilisateur les a laissés activés. Les déplacements rapides ne s'empilent pas.</summary>
    public static void Play(Kind kind)
    {
        if (!App.Settings.Couch.Sounds) return;
        long now = Environment.TickCount64;
        if (kind is Kind.Move) { if (now - _lastMove < 45) return; _lastMove = now; }
        Queue.TryAdd((_console, kind));
    }

    /// <summary>Ouvre la sortie audio à l'avance (elle met environ 0,3 s à s'ouvrir) : le premier son part sans délai.</summary>
    public static void Warm() { if (App.Settings.Couch.Sounds) Queue.TryAdd((_console, null)); }

    /// <summary>Joue un son sur la sortie gardée ouverte (coupe le son précédent). Faux si la sortie n'est pas utilisable.</summary>
    private static bool Write((string Set, Kind) key)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (_out == IntPtr.Zero && !Open()) return false;
            waveOutReset(_out);
            if (Header(key) is var hdr && hdr != IntPtr.Zero && waveOutWrite(_out, hdr, HdrSize) == 0) return true;
            Close();   // sortie perdue (casque débranché…) : rouverte une fois
        }
        return false;
    }

    private static bool Open()
    {
        if (_outFailed) return false;
        var format = new WaveFormat { Tag = 1, Channels = 1, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 2, BlockAlign = 2, BitsPerSample = 16 };
        if (waveOutOpen(out var h, WAVE_MAPPER, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0) { _outFailed = true; return false; }
        _out = h;
        return true;
    }

    /// <summary>En-tête d'un son pour la sortie ouverte, préparé à sa première lecture.</summary>
    private static IntPtr Header((string Set, Kind) key)
    {
        if (Headers.TryGetValue(key, out var hdr)) return hdr;
        IntPtr wav = Ready[key];
        hdr = Marshal.AllocHGlobal(HdrSize);
        Marshal.StructureToPtr(new WaveHdr { Data = wav + 44, BufferLength = (uint)Marshal.ReadInt32(wav, 40) }, hdr, false);
        if (waveOutPrepareHeader(_out, hdr, HdrSize) != 0) { Marshal.FreeHGlobal(hdr); return IntPtr.Zero; }
        return Headers[key] = hdr;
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

    internal static short[] Pcm(double[] mix)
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
