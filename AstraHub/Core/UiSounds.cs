using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Sons de navigation et du mode canapé, fabriqués par AstraHub lui-même (aucun fichier, aucun outil extérieur) :
/// de courtes notes synthétisées en mémoire, jouées sur la sortie audio par défaut au volume de Windows.
/// La sortie (waveOut) est ouverte une fois et ses sons préparés à l'avance : un son part tout de suite, sans le délai
/// d'ouverture de PlaySound (gardé en secours). Joués depuis un fil à part : l'interface n'attend jamais le son.
/// Dans le menu d'une console, ses sons passent devant : fichiers de l'utilisateur (<see cref="OwnSounds"/>), sinon ceux de son
/// BIOS ou de son firmware (<see cref="ConsoleSounds"/>), sinon ceux qu'AstraHub synthétise (<see cref="ConsoleVoices"/>).
/// Hors de ces menus, le mode canapé a les siens (<see cref="CouchVoices"/>).
/// </summary>
public static class UiSounds
{
    public enum Kind { Move, Shelf, Select, Back, Launch, Limit, Page, Tab, Boot, Trophy, Start, Left }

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
    [DllImport("winmm.dll")] private static extern int waveOutGetPosition(IntPtr handle, ref MmTime time, int size);
    [StructLayout(LayoutKind.Sequential)] private struct MmTime { public uint Type, Value, Rest; }
    [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr handle);
    private const uint WAVE_MAPPER = 0xFFFFFFFF;
    private static readonly int HdrSize = Marshal.SizeOf<WaveHdr>();
    /// <summary>Sortie audio ouverte (elle suit la sortie par défaut de Windows), avec un en-tête préparé par son.</summary>
    private sealed class Output(IntPtr handle, int channels, int rate)
    {
        public readonly IntPtr Handle = handle;
        public readonly int Channels = channels, Rate = rate;
        public readonly Dictionary<Clip, IntPtr> Headers = new();
        public IntPtr Last;
        public long Since;
        public Clip? Playing, Tail;
        public bool Busy => Last != IntPtr.Zero && (Marshal.PtrToStructure<WaveHdr>(Last).Flags & 0x10 /*WHDR_INQUEUE*/) != 0;
    }
    /// <summary>Une seule sortie suffit d'habitude ; les sons d'origine d'une console, qui résonnent, en ont plusieurs.</summary>
    private static readonly List<Output> Outputs = new();
    private const int MostOutputs = 4;
    private static bool _outFailed;

    /// <summary>Sons prêts à jouer, gardés en mémoire fixe (Windows les lit pendant qu'ils jouent).</summary>
    private static readonly Dictionary<(string Set, Kind), Clip> Ready = new();
    /// <summary>État des fichiers de l'utilisateur quand les sons d'une console ont été préparés.</summary>
    private static readonly Dictionary<string, string> Stamps = new();
    /// <summary>Son à jouer (console, geste) ; sans geste : préparer les sons de cette console et ouvrir la sortie à l'avance.</summary>
    private static readonly BlockingCollection<(string Set, Kind? Kind)> Queue = new(8);
    private static long _lastMove;
    /// <summary>Sons de l'affichage habituel du mode canapé.</summary>
    private const string Couch = "canapé";

    private static readonly Kind[] Kinds = { Kind.Move, Kind.Select, Kind.Back, Kind.Shelf, Kind.Launch, Kind.Limit, Kind.Boot };

    private static void Prepare()
    {
        Ready[("", Kind.Page)] = new Clip(Tone((554, 0, .085, .055), (831, .028, .105, .042)), 1, Rate);
        Ready[("", Kind.Tab)] = new Clip(Tone((740, 0, .075, .047), (370, 0, .055, .025)), 1, Rate);
        Ready[("", Kind.Move)] = new Clip(Creamy(), 1, Rate);
        Ready[("", Kind.Shelf)] = new Clip(Tone((988, 0, 0.060, 0.09), (1319, 0.045, 0.080, 0.09)), 1, Rate);
        Ready[("", Kind.Select)] = new Clip(Tone((880, 0, 0.200, 0.10), (1319, 0.010, 0.220, 0.07), (1760, 0.020, 0.160, 0.03)), 1, Rate);
        Ready[("", Kind.Back)] = new Clip(Tone((1319, 0, 0.060, 0.08), (880, 0.045, 0.110, 0.08)), 1, Rate);
        Ready[("", Kind.Launch)] = new Clip(Launch(), 1, Rate);
    }

    /// <summary>Sons d'une console : ceux de l'utilisateur, sinon ceux d'AstraHub. Refaits seulement si ses fichiers ont changé.</summary>
    /// <param name="look">Regarder si ses fichiers ont changé (à l'arrivée sur la console, pas à chaque son).</param>
    private static void Prepare(string set, bool look)
    {
        if (set == Couch)
        {
            if (Ready.ContainsKey((Couch, Kind.Move))) return;
            foreach (var kind in CouchVoices.Kinds)
            {
                var pcm = CouchVoices.Render(kind);
                var clip = new Clip(pcm.Length / 2, 2, CouchVoices.Rate, true);
                pcm.CopyTo(clip.Samples);
                Ready[(Couch, kind)] = clip;
            }
            return;
        }
        if (set.Length == 0 || !look && Stamps.ContainsKey(set)) return;
        string stamp = OwnSounds.Stamp(set) + "*" + ConsoleSounds.Stamp(set);
        if (Stamps.TryGetValue(set, out var known) && known == stamp) return;
        if (known != null) Close();   // la sortie tient encore les anciens
        foreach (var kind in Kinds) if (Ready.Remove((set, kind), out var old)) old.Dispose();
        foreach (var kind in Kinds)
        {
            if (kind == Kind.Boot && OwnSounds.Has(set, Kind.Shelf)) continue;   // son d'arrivée choisi par l'utilisateur
            if ((OwnSounds.Load(set, kind) ?? ConsoleSounds.Make(set, kind)) is { } real) Ready[(set, kind)] = real;
            else if (!stamp.EndsWith('*') && kind == Kind.Limit) continue;       // la vraie console n'a pas de son pour ce geste
            else if (ConsoleVoices.Make(set, kind) is { } made) Ready[(set, kind)] = new Clip(made, 1, Rate);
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
                if (!Queue.TryTake(out var next, _more != null ? 60 : desktop && Outputs.Count > 0 ? 15000 : Timeout.Infinite))
                {
                    if (_more is { } more) { _more = null; Open(more.Channels, more.Rate); }   // rien à jouer : une sortie de plus pour la suite
                    else { Close(); _trophy?.Dispose(); _start?.Dispose(); _trophy = _start = null; }
                    continue;
                }
                try
                {
                    if (next.Kind == Kind.Start)
                    {
                        desktop = true;   // la sortie se refermera d'elle-même
                        if (next.Set == "fin") { Hush(); continue; }
                        _start ??= StartSound.Make();
                        if (next.Set.Length == 0) { if (!Write(_start)) PlaySound(_start.Wav, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT); }
                        else { if (!Outputs.Any(o => Fits(o, _start))) Open(_start.Channels, _start.Rate); StartReady.Set(); }
                        continue;
                    }
                    if (next.Kind == Kind.Trophy)
                    {
                        // En pleine partie, mode canapé fermé : la sortie se referme ensuite d'elle-même.
                        desktop |= Outputs.Count == 0;
                        if ((_trophy ??= ConsoleSounds.Trophy()) is { } won && !Write(won)) PlaySound(won.Wav, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT);
                        continue;
                    }
                    desktop = next.Kind is Kind.Page or Kind.Tab;
                    if (desktop && !App.Settings.NavigationSounds) continue;
                    if (next.Set == "-") { Leave(); continue; }
                    if (next.Set == "!") { Hush(); continue; }
                    Prepare(next.Set, next.Kind == null);
                    if (next.Kind is not { } kind)
                    {
                        var first = Ready.GetValueOrDefault((next.Set, Kind.Move)) ?? Ready[("", Kind.Move)];
                        if (!Outputs.Any(o => Fits(o, first))) Open(first.Channels, first.Rate);
                        continue;
                    }
                    if (kind == Kind.Shelf && next.Set.Length > 0 && App.Settings.Couch.ConsoleBoot && Booted.Add(next.Set) && Ready.ContainsKey((next.Set, Kind.Boot))) kind = Kind.Boot;
                    if (!Ready.TryGetValue((next.Set, kind), out var sound) && !Ready.TryGetValue(("", kind), out sound)) continue;   // geste muet sur cette console
                    if (kind is Kind.Shelf or Kind.Boot) Hush();
                    if (kind == Kind.Boot) (_bootSet, _bootAt) = (next.Set, Environment.TickCount64);
                    if (Write(sound) || PlaySound(sound.Wav, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT))
                    {
                        if (desktop) Interlocked.Increment(ref _accepted);
                    }
                }
                catch (Exception ex) { Log.Error("Sons de l'interface", ex); }
                finally { if (next.Kind == Kind.Shelf) Interlocked.Decrement(ref _arrivals); }
            }
        }) { IsBackground = true, Name = "Sons de l'interface" };
        worker.Start();
    }

    private static Clip? _trophy;
    /// <summary>Trophée PlayStation 3 débloqué. Il a son propre réglage : il sonne même si les sons du mode canapé sont coupés.</summary>
    internal static void Trophy() => Queue.TryAdd(("", Kind.Trophy));

    private static Clip? _start;
    private static readonly ManualResetEventSlim StartReady = new();
    /// <summary>Son d'ouverture d'AstraHub : calculé et sortie audio ouverte d'avance, pendant que l'application se charge.</summary>
    internal static void WarmStart() => Queue.TryAdd(("prêt", Kind.Start));
    /// <summary>Joue le son d'ouverture ; attend au plus <paramref name="patience"/> qu'il soit prêt. Rend la main quand il part.</summary>
    internal static void PlayStart(TimeSpan patience)
    {
        StartReady.Wait(patience);
        Queue.TryAdd(("", Kind.Start));
    }
    /// <summary>Ouverture passée : le son s'éteint sans claquement.</summary>
    internal static void EndStart() => Queue.TryAdd(("fin", Kind.Start));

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

    /// <summary>Consoles déjà « allumées » depuis l'ouverture du mode canapé : la première arrivée joue leur allumage, les suivantes non.</summary>
    private static readonly HashSet<string> Booted = new();
    private static volatile string _bootSet = "";
    private static long _bootAt;
    /// <summary>Arrivées demandées et pas encore jouées.</summary>
    private static int _arrivals;
    /// <summary>Temps passé (ms) depuis le début de l'allumage de cette console (0 s'il est sur le point de partir), ou null si elle ne s'est pas allumée ici.</summary>
    internal static long? SinceBoot(string console) =>
        Volatile.Read(ref _arrivals) > 0 ? 0 : _bootSet == console ? Environment.TickCount64 - Interlocked.Read(ref _bootAt) : null;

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
        if (_console.Length > 0 && kind == Kind.Left) kind = Kind.Move;   // une console n'a qu'un son de déplacement
        if (kind is Kind.Move or Kind.Left) { if (now - _lastMove < 45) return; _lastMove = now; }
        if (kind == Kind.Shelf) Interlocked.Increment(ref _arrivals);
        if (!Queue.TryAdd((Set, kind)) && kind == Kind.Shelf) Interlocked.Decrement(ref _arrivals);
    }

    private static string Set => _console is { Length: > 0 } console ? console : Couch;

    /// <summary>Ouvre la sortie audio à l'avance (elle met environ 0,3 s à s'ouvrir) : le premier son part sans délai.</summary>
    public static void Warm()
    {
        if (!App.Settings.Couch.Sounds) return;
        Queue.TryAdd((Set, null));
        if (!App.Settings.Couch.ConsoleMenus) return;
        // Les sons d'origine demandent une demi-seconde de calcul : faits d'avance, pas à l'arrivée sur la console.
        Queue.TryAdd(("ps3", null));
        Queue.TryAdd(("ps2", null));
    }

    /// <summary>Fermeture du mode canapé : les sons d'origine sont oubliés, les consoles se rallumeront à la prochaine ouverture.</summary>
    public static void Done() { Console = null; Queue.TryAdd(("-", null)); }

    /// <summary>Allumage passé par l'utilisateur : son son s'éteint, et la musique du menu n'attend plus.</summary>
    public static void EndBoot()
    {
        Interlocked.Add(ref _bootAt, -60_000);
        Queue.TryAdd(("!", null));
    }

    private static void Leave()
    {
        Close();
        foreach (var key in Ready.Keys.Where(k => k.Set.Length > 0).ToList()) { Ready[key].Dispose(); Ready.Remove(key); }
        Stamps.Clear();
        Booted.Clear();
        _bootSet = "";
        ConsoleSounds.Forget();
    }

    private static bool Fits(Output o, Clip clip) => o.Channels == clip.Channels && o.Rate == clip.Rate;
    /// <summary>Sortie à ouvrir dès que rien n'est à jouer.</summary>
    private static (int Channels, int Rate)? _more;

    /// <summary>Joue un son sur une sortie gardée ouverte. Il coupe le précédent, sauf les sons d'origine d'une console, qui se mêlent.</summary>
    private static bool Write(Clip clip)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var fits = Outputs.Where(o => Fits(o, clip)).ToList();
            if (fits.Count == 0) { if (Open(clip.Channels, clip.Rate) is not { } opened) return false; fits.Add(opened); }
            Output to;
            if (clip.Overlaps)
            {
                // Une sortie libre, sinon celle dont le son court est le plus avancé : l'allumage et l'arrivée ne sont pas coupés par un curseur.
                to = fits.FirstOrDefault(o => !o.Busy) ?? fits.OrderBy(o => o.Playing is { Seconds: > 3 }).ThenBy(o => o.Since).First();
                if (fits.Count < MostOutputs && fits.Count(o => o.Busy) >= fits.Count - 1) _more = (clip.Channels, clip.Rate);
            }
            else
            {
                to = fits[0];
                foreach (var other in Outputs) if (other != to && other.Busy) waveOutReset(other.Handle);
            }
            waveOutReset(to.Handle);
            if (Header(to, clip) is var hdr && hdr != IntPtr.Zero && waveOutWrite(to.Handle, hdr, HdrSize) == 0)
            {
                (to.Last, to.Since, to.Playing) = (hdr, Environment.TickCount64, clip);
                return true;
            }
            Close();   // sortie perdue (casque débranché…) : rouverte une fois
        }
        return false;
    }

    /// <summary>
    /// On change de console : les longs sons de la précédente s'éteignent en 25 ms, sans claquement. (Le volume d'une sortie
    /// Windows est en fait celui de toute l'application dans le mélangeur : on n'y touche pas.)
    /// </summary>
    private static void Hush()
    {
        foreach (var o in Outputs)
        {
            if (!o.Busy || o.Playing is not { } clip) { if (o.Busy) waveOutReset(o.Handle); continue; }
            var time = new MmTime { Type = 2 /*TIME_SAMPLES*/ };
            int from = waveOutGetPosition(o.Handle, ref time, 12) == 0 && time.Type == 2 ? (int)Math.Min(time.Value, int.MaxValue) : int.MaxValue;
            waveOutReset(o.Handle);   // remet aussi le compteur de position à zéro
            int frames = Math.Min(clip.Rate / 40, clip.Frames - from);
            if (frames <= 0) continue;
            if (o.Tail != null && o.Headers.Remove(o.Tail, out var old)) { waveOutUnprepareHeader(o.Handle, old, HdrSize); Marshal.FreeHGlobal(old); }
            o.Tail?.Dispose();
            o.Tail = new Clip(frames, clip.Channels, clip.Rate, true);
            var source = clip.Samples.Slice(from * clip.Channels, frames * clip.Channels);
            var to = o.Tail.Samples;
            for (int i = 0; i < to.Length; i++) to[i] = (short)(source[i] * (1 - (i / clip.Channels + 1f) / frames));
            if (Header(o, o.Tail) is var hdr && hdr != IntPtr.Zero && waveOutWrite(o.Handle, hdr, HdrSize) == 0) (o.Last, o.Since, o.Playing) = (hdr, Environment.TickCount64, o.Tail);
        }
    }

    private static Output? Open(int channels, int rate)
    {
        if (_outFailed) return null;
        var format = new WaveFormat { Tag = 1, Channels = (ushort)channels, SamplesPerSec = (uint)rate, AvgBytesPerSec = (uint)(rate * channels * 2), BlockAlign = (ushort)(channels * 2), BitsPerSample = 16 };
        if (waveOutOpen(out var h, WAVE_MAPPER, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0) { _outFailed = Outputs.Count == 0; return null; }
        var output = new Output(h, channels, rate);
        Outputs.Add(output);
        return output;
    }

    /// <summary>En-tête d'un son pour cette sortie, préparé à sa première lecture.</summary>
    private static IntPtr Header(Output to, Clip clip)
    {
        if (to.Headers.TryGetValue(clip, out var hdr)) return hdr;
        hdr = Marshal.AllocHGlobal(HdrSize);
        Marshal.StructureToPtr(new WaveHdr { Data = clip.Data, BufferLength = (uint)clip.Bytes }, hdr, false);
        if (waveOutPrepareHeader(to.Handle, hdr, HdrSize) != 0) { Marshal.FreeHGlobal(hdr); return IntPtr.Zero; }
        return to.Headers[clip] = hdr;
    }

    private static void Close()
    {
        _more = null;
        foreach (var o in Outputs)
        {
            waveOutReset(o.Handle);
            foreach (var hdr in o.Headers.Values) { waveOutUnprepareHeader(o.Handle, hdr, HdrSize); Marshal.FreeHGlobal(hdr); }
            waveOutClose(o.Handle);
            o.Tail?.Dispose();
        }
        Outputs.Clear();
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
}
