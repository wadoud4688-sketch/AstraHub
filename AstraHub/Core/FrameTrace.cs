using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AstraHub.Core;

/// <summary>
/// Moteur de mesure des images, écrit pour AstraHub (aucun outil externe) : il écoute les
/// événements d'affichage que Windows publie déjà (ETW : DXGI, D3D9, noyau graphique DxgKrnl,
/// Win32k) et reconstitue, image par image, quand le jeu l'a présentée et quand elle est
/// réellement apparue à l'écran.
///
/// Ce qu'on en tire, par processus :
///  - FPS et temps d'image (écart entre deux Present du jeu) → 1 % low ;
///  - latence d'affichage (ms) : début du travail CPU de l'image (fin du Present précédent)
///    → moment où l'image s'affiche (bascule matérielle ou balayage vertical).
///
/// Modes d'affichage suivis :
///  - plein écran / bascule indépendante (le jeu bascule lui-même l'écran) : MMIOFlip → VSync ;
///  - fenêtré composé (DWM assemble l'image) : jeton Win32k « dans l'image » → Present de DWM
///    → bascule de DWM.
/// Les anciens modes « copie » (blit) ne donnent que les FPS (pas de latence) : c'est dit tel quel.
///
/// Lecture seule, nécessite les droits de journalisation ETW. Les champs sont décodés par
/// nom via le schéma que Windows fournit (TDH) : pas d'offsets figés qui casseraient d'une
/// version de Windows à l'autre.
/// </summary>
public sealed unsafe class FrameTrace : IDisposable
{
    public const string SessionName = "AstraHub-Images";
    private readonly string _name;
    public FrameTrace() : this(false) { }
    internal FrameTrace(bool isolated) => _name = isolated ? $"{SessionName}-Check-{Environment.ProcessId}" : SessionName;

    // ───────────── Fournisseurs et événements utiles ─────────────
    private static readonly Guid DxgiId = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3d9Id = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid DxgKrnlId = new("802EC45A-1E99-4B83-9920-87C98277BA9D");
    private static readonly Guid Win32kId = new("8C416C79-D49B-4F01-A467-E56D3AA8234C");

    private const int DxgiPresentStart = 42, DxgiPresentStop = 43, DxgiMpoStart = 55, DxgiMpoStop = 56;
    private const int D3d9PresentStart = 1, D3d9PresentStop = 2;
    private const int KVSyncDpc = 17, KMmioFlip = 116, KQueuePacketStart = 178, KMmioFlipMpo = 259, KVSyncDpcMpo = 273;
    private const int WTokenSurface = 201, WTokenState = 301;

    // ───────────── Résultats publics ─────────────
    /// <summary>
    /// Statistiques d'un processus sur une fenêtre de temps. <paramref name="Jitter"/> : écart moyen entre deux temps d'image
    /// successifs, rapporté au temps d'image moyen (0 : cadence parfaitement régulière ; une image sur deux en retard le fait
    /// bondir, ce que le 1 % low voit mal).
    /// </summary>
    public sealed record Stats(int Frames, double Fps, double FrameMs, double Low1Fps, double LatencyMs, int Displayed, string Mode, double Jitter = 0);

    /// <summary>Événements reçus depuis le départ (diagnostic).</summary>
    public long Events => _events;
    /// <summary>Message d'erreur si la session n'a pas pu démarrer.</summary>
    public string Error { get; private set; } = "";
    public bool Running => _thread != null && Error.Length == 0;

    // ───────────── État ─────────────
    private sealed class Frame
    {
        public int Pid, Tid;
        public ulong Swap;
        public long Start, Stop, CpuStart, Screen;
        public uint Seq;
        public bool Runtime, Composed, WaitVsync, HasSeq, HasToken;
        public (ulong, ulong, ulong) Token;
        public List<Frame>? Dependents;
        public Sample? Sample;
        public string Mode = "";
    }

    /// <summary>Une image comptée : temps d'image, puis latence quand elle s'affiche.</summary>
    internal sealed class Sample
    {
        public long T;
        public ulong Swap;
        public double Ft, Lat = double.NaN;
        public string Mode = "";
    }

    private sealed class Proc
    {
        public readonly Queue<Sample> Samples = new();
        public readonly Dictionary<ulong, (long LastStart, long LastStop)> Swaps = new();
        public readonly Queue<Frame> Open = new();   // Present runtime pas encore reliés au noyau (thread pilote)
        public bool HasRuntime;
        public long LastSeen, LastSample;
    }

    private readonly object _gate = new();
    private readonly Dictionary<int, Frame> _inPresent = new();            // par thread
    private readonly Dictionary<uint, Frame> _bySeq = new();               // SubmitSequence → image
    private readonly Dictionary<(ulong, ulong, ulong), Frame> _byToken = new();
    private readonly List<Frame> _waitingDwm = new();
    // Utilisé uniquement sous _gate, le temps de traiter un événement VSync MPO.
    private readonly List<ulong> _flipSequences = new();
    private readonly Dictionary<int, Proc> _procs = new();
    // Utilisés uniquement sous _gate. Les résultats renvoyés au journal restent indépendants.
    private readonly Dictionary<ulong, int> _swapCounts = new();
    private readonly Dictionary<string, int> _modes = new();
    private readonly List<double> _times = new();
    private readonly HashSet<int> _dwm = new();
    // Programmes déjà vus en train d'afficher. Un inconnu peut être DWM qui vient de redémarrer : on ne le cherche qu'à ce moment-là.
    private readonly HashSet<int> _seen = new();
    private bool _stranger = true;
    private readonly long _freq = Stopwatch.Frequency;
    private long _events, _lastPrune, _lastDwmScan;

    private ulong _session, _trace = ulong.MaxValue;
    private Thread? _thread;
    private static FrameTrace? _current;

    // ───────────── Démarrage / arrêt ─────────────
    public bool Start()
    {
        if (_thread != null) return Running;
        _current = this;
        try
        {
            StopSession();                       // une session restée ouverte après un plantage
            int nameBytes = (_name.Length + 1) * 2;
            int size = sizeof(EventTraceProperties) + nameBytes;
            var buf = stackalloc byte[size];
            new Span<byte>(buf, size).Clear();
            var p = (EventTraceProperties*)buf;
            p->Wnode.BufferSize = (uint)size;
            p->Wnode.Flags = 0x00020000;          // WNODE_FLAG_TRACED_GUID
            p->Wnode.ClientContext = 1;           // horodatage QPC
            p->BufferSize = 64;                   // Ko
            p->MinimumBuffers = 8;
            p->MaximumBuffers = 64;
            p->LogFileMode = 0x100;               // temps réel
            p->FlushTimer = 1;
            p->LoggerNameOffset = (uint)sizeof(EventTraceProperties);
            int err = StartTraceW(out _session, _name, p);
            if (err != 0) { Error = $"session ETW refusée ({err})" + (err == 5 ? " : administrateur requis" : ""); return false; }

            int dxgi = Enable(DxgiId, 5, 0x8000000000000003, DxgiPresentStart, DxgiPresentStop, DxgiMpoStart, DxgiMpoStop);
            int d3d9 = Enable(D3d9Id, 5, 0x8000000000000002, D3d9PresentStart, D3d9PresentStop);
            if (dxgi != 0 && d3d9 != 0)
            {
                Error = $"Sources ETW indisponibles (DXGI {dxgi}, D3D9 {d3d9})";
                StopSession();
                return false;
            }
            Enable(DxgKrnlId, 5, 0x4000000008000001, KVSyncDpc, KMmioFlip, KQueuePacketStart, KMmioFlipMpo, KVSyncDpcMpo);
            Enable(Win32kId, 4, 0x8000000400001000, WTokenSurface, WTokenState);

            var log = stackalloc byte[LogFileSize];
            new Span<byte>(log, LogFileSize).Clear();
            fixed (char* name = _name)
            {
                *(char**)(log + 8) = name;                                       // LoggerName
                *(uint*)(log + 28) = 0x100 | 0x10000000 | 0x1000;                // temps réel | EVENT_RECORD | horodatage brut
                *(delegate* unmanaged<EventRecord*, void>*)(log + 424) = &OnEvent;
                _trace = OpenTraceW(log);
            }
            if (_trace == ulong.MaxValue) { Error = $"lecture ETW refusée ({Marshal.GetLastWin32Error()})"; StopSession(); return false; }
            // Derrière le jeu : Windows date les images et les garde dans ses tampons, les lire un peu plus tard ne fausse rien.
            _thread = new Thread(() => { ulong h = _trace; ProcessTrace(&h, 1, null, null); }) { IsBackground = true, Name = "AstraHub images", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
            return true;
        }
        catch (Exception ex) { Error = ex.Message; StopSession(); return false; }
    }

    public void Dispose()
    {
        if (_trace != ulong.MaxValue) { CloseTrace(_trace); _trace = ulong.MaxValue; }
        if (_current == this) StopSession();
        _thread?.Join(2000);
        if (_current == this) _current = null;
    }

    private int Enable(Guid provider, byte level, ulong keywords, params int[] ids)
    {
        // Filtre par numéro d'événement : le noyau graphique n'envoie que ce qu'on lit (charge minimale).
        int fsize = 4 + 2 * ids.Length;
        var f = stackalloc byte[fsize];
        f[0] = 1; f[1] = 0; *(ushort*)(f + 2) = (ushort)ids.Length;
        for (int i = 0; i < ids.Length; i++) ((ushort*)(f + 4))[i] = (ushort)ids[i];
        var desc = new EventFilterDescriptor { Ptr = (ulong)f, Size = (uint)fsize, Type = 0x80000200 };
        var prm = new EnableTraceParameters { Version = 2, EnableFilterDesc = &desc, FilterDescCount = 1 };
        int err = EnableTraceEx2(_session, &provider, 1, level, keywords, 0, 0, &prm);
        if (err != 0) err = EnableTraceEx2(_session, &provider, 1, level, keywords, 0, 0, null);   // Windows sans filtre
        return err;
    }

    private void StopSession()
    {
        int size = sizeof(EventTraceProperties) + 1024;
        var buf = stackalloc byte[size];
        new Span<byte>(buf, size).Clear();
        var p = (EventTraceProperties*)buf;
        p->Wnode.BufferSize = (uint)size;
        p->LoggerNameOffset = (uint)sizeof(EventTraceProperties);
        ControlTraceW(0, _name, p, 1);   // EVENT_TRACE_CONTROL_STOP
    }

    // ───────────── Lecture des statistiques ─────────────
    internal static (ulong Swap, int Count, long Last) MainChain(Queue<Sample> samples,
        long from, long until, Dictionary<ulong, int> counts)
    {
        counts.Clear();
        long last = 0;
        foreach (var s in samples)
        {
            if (s.T < from || s.T > until) continue;
            counts[s.Swap] = counts.GetValueOrDefault(s.Swap) + 1;
            last = s.T;
        }
        // À égalité, conserver la première chaîne rencontrée, comme le GroupBy initial.
        ulong main = 0;
        int count = 0;
        foreach (var pair in counts)
            if (pair.Value > count) { main = pair.Key; count = pair.Value; }
        return (main, count, last);
    }

    /// <summary>Statistiques du processus sur les <paramref name="seconds"/> dernières secondes (null si aucune image).
    /// Seule la chaîne d'images la plus active compte (un lanceur ou un menu secondaire ne fausse pas la mesure).</summary>
    public Stats? Read(int pid, double seconds = 1.0)
    {
        lock (_gate)
        {
            if (!_procs.TryGetValue(pid, out var pr) || pr.Samples.Count == 0) return null;
            // Les événements arrivent par paquets (tampons ETW) : la fenêtre se termine à la dernière image reçue.
            if (Stopwatch.GetTimestamp() - pr.LastSample > _freq * 3) return null;
            long from = pr.LastSample - (long)(seconds * _freq);
            var (main, count, _) = MainChain(pr.Samples, from, long.MaxValue, _swapCounts);
            if (count == 0) return null;
            _times.Clear();
            _modes.Clear();
            double latSum = 0;
            int latN = 0;
            foreach (var s in pr.Samples)
            {
                if (s.T < from || s.Swap != main) continue;
                _times.Add(s.Ft);
                if (!double.IsNaN(s.Lat)) { latSum += s.Lat; latN++; _modes[s.Mode] = _modes.GetValueOrDefault(s.Mode) + 1; }
            }
            double avg = _times.Average(), jitter = Jitter(_times);
            _times.Sort(); // seulement après le calcul de la régularité en ordre chronologique
            return new Stats(count, 1000.0 / avg, avg, SortedLow1(_times), latN > 0 ? latSum / latN : double.NaN, latN,
                _modes.Count > 0 ? _modes.MaxBy(m => m.Value).Key : "", jitter);
        }
    }

    /// <summary>Régularité de la cadence : moyenne des écarts entre temps d'image successifs, rapportée au temps d'image moyen.</summary>
    public static double Jitter(List<double> frameMs)
    {
        if (frameMs.Count < 3) return 0;
        double sum = 0;
        for (int i = 1; i < frameMs.Count; i++) sum += Math.Abs(frameMs[i] - frameMs[i - 1]);
        double avg = frameMs.Average();
        return avg > 0 ? sum / (frameMs.Count - 1) / avg : 0;
    }

    /// <summary>
    /// Images de la chaîne principale reçues depuis <paramref name="cursor"/> (temps d'image ms, latence ms ou NaN).
    /// Les 300 dernières ms sont laissées de côté : leur latence n'est pas encore connue.
    /// </summary>
    public List<(double Ft, double Lat)> Take(int pid, ref long cursor) => Take(pid, ref cursor, new());

    // Horodatages QPC des présentations pour la mesure de navigation isolée.
    internal long[] Starts(int pid, long from, long until)
    {
        lock (_gate)
        {
            if (!_procs.TryGetValue(pid, out var proc)) return [];
            var (chain, _, _) = MainChain(proc.Samples, from, until, _swapCounts);
            return proc.Samples.Where(s => s.T >= from && s.T <= until && s.Swap == chain).Select(s => s.T).Order().ToArray();
        }
    }

    internal List<(double Ft, double Lat)> Take(int pid, ref long cursor, List<(double Ft, double Lat)> list)
    {
        list.Clear();
        lock (_gate)
        {
            if (!_procs.TryGetValue(pid, out var pr) || pr.Samples.Count == 0) return list;
            long until = pr.LastSample - _freq * 3 / 10;
            if (cursor >= until) return list;
            var (main, count, last) = MainChain(pr.Samples, cursor + 1, until, _swapCounts);
            if (count == 0) return list;
            list.EnsureCapacity(count);
            foreach (var s in pr.Samples)
                if (s.T > cursor && s.T <= until && s.Swap == main) list.Add((s.Ft, s.Lat));
            cursor = last;
        }
        return list;
    }

    /// <summary>1 % low : FPS correspondant au 99e centile des temps d'image (les 1 % d'images les plus lentes).</summary>
    public static double Low1(List<double> frameMs)
    {
        if (frameMs.Count == 0) return 0;
        var s = new List<double>(frameMs);
        s.Sort();
        return SortedLow1(s);
    }

    private static double SortedLow1(List<double> s)
    {
        double p99 = s[Math.Clamp((int)Math.Ceiling(s.Count * 0.99) - 1, 0, s.Count - 1)];
        return p99 > 0 ? 1000.0 / p99 : 0;
    }

    /// <summary>Processus qui ont présenté des images récemment (pid, nombre d'images sur 1 s), DWM exclu.</summary>
    public List<(int Pid, int Frames)> Active()
    {
        lock (_gate)
        {
            long now = Stopwatch.GetTimestamp();
            return _procs.Where(p => !_dwm.Contains(p.Key) && now - p.Value.LastSample < _freq * 3)
                .Select(p => (p.Key, p.Value.Samples.Count(s => s.T >= p.Value.LastSample - _freq)))
                .Where(p => p.Item2 > 0).OrderByDescending(p => p.Item2).ToList();
        }
    }

    // ───────────── Traitement des événements ─────────────
    [UnmanagedCallersOnly]
    private static void OnEvent(EventRecord* r)
    {
        try { _current?.Handle(r); } catch { }
    }

    private void Handle(EventRecord* r)
    {
        _events++;
        ref var h = ref r->Header;
        int id = h.Id;
        Guid prov = h.ProviderId;
        int pid = (int)h.ProcessId, tid = (int)h.ThreadId;
        long ts = h.TimeStamp;
        // Liste des processus DWM lue hors du verrou (elle prend quelques ms) : la lecture des mesures n'attend jamais.
        List<int>? dwm = null;
        if (_stranger && ts - _lastDwmScan > _freq * 5)
        {
            _lastDwmScan = ts; _stranger = false; dwm = new();
            foreach (var d in Process.GetProcessesByName("dwm")) { dwm.Add(d.Id); d.Dispose(); }
        }
        lock (_gate)
        {
            if (dwm != null) { _dwm.Clear(); _dwm.UnionWith(dwm); }
            if (ts - _lastPrune > _freq) { _lastPrune = ts; Prune(ts); }

            if (prov == DxgiId || prov == D3d9Id)
            {
                bool dxgi = prov == DxgiId;
                if ((dxgi && id is DxgiPresentStart or DxgiMpoStart) || (!dxgi && id == D3d9PresentStart))
                {
                    var ev = Decode(r, stackalloc FieldSlot[InlineFields]);
                    ulong swap = ev.At(0);
                    if (dxgi && (ev.Get("Flags") & 1) != 0) return;      // DXGI_PRESENT_TEST : pas une vraie image
                    var pr = ProcOf(pid, ts); pr.HasRuntime = true;
                    var f = new Frame { Pid = pid, Tid = tid, Swap = swap, Start = ts, Runtime = true };
                    if (pr.Swaps.TryGetValue(swap, out var sw)) f.CpuStart = sw.LastStop;
                    _inPresent[tid] = f;
                    pr.Open.Enqueue(f);
                    Count(f, pr);
                }
                else if ((dxgi && id is DxgiPresentStop or DxgiMpoStop) || (!dxgi && id == D3d9PresentStop))
                {
                    if (!_inPresent.Remove(tid, out var f)) return;
                    f.Stop = ts;
                    var pr = ProcOf(pid, ts);
                    pr.Swaps[f.Swap] = (f.Start, ts);
                }
                return;
            }

            if (prov == DxgKrnlId)
            {
                switch (id)
                {
                    case KQueuePacketStart:
                    {
                        var ev = Decode(r, stackalloc FieldSlot[InlineFields]);
                        if (ev.Get("bPresent") == 0) return;
                        uint seq = (uint)ev.Get("SubmitSequence");
                        var pr = ProcOf(pid, ts);
                        var f = Owner(tid, pr, ts, x => !x.HasSeq);
                        if (f == null)
                        {
                            if (pr.HasRuntime && !_dwm.Contains(pid)) return;        // paquet interne d'un jeu DXGI déjà relié
                            // Présentation sans runtime DXGI/D3D9 (Vulkan, OpenGL, DWM) : l'image naît ici.
                            f = new Frame { Pid = pid, Tid = tid, Start = ts, Stop = ts };
                            if (_dwm.Contains(pid))
                            {
                                if (_waitingDwm.Count != 0)
                                {
                                    f.Dependents = new List<Frame>(_waitingDwm);
                                    _waitingDwm.Clear();
                                }
                            }
                            else
                            {
                                if (pr.Swaps.TryGetValue(0, out var sw)) f.CpuStart = sw.LastStop;
                                pr.Swaps[0] = (ts, ts);
                                f.Runtime = true;
                                Count(f, pr);
                            }
                        }
                        f.Seq = seq; f.HasSeq = true;
                        _bySeq[seq] = f;
                        return;
                    }
                    case KMmioFlip:
                    case KMmioFlipMpo:
                    {
                        var ev = Decode(r, stackalloc FieldSlot[InlineFields]);
                        uint seq = (uint)(ev.Get("FlipSubmitSequence") >> 32);
                        if (!_bySeq.TryGetValue(seq, out var f)) return;
                        if (ev.Get("FlipEntryStatusAfterFlip") == 11) Display(f, ts, "Bascule immédiate");   // FlipWaitComplete : à l'écran tout de suite
                        else f.WaitVsync = true;                                                              // attend le prochain balayage
                        return;
                    }
                    case KVSyncDpc:
                    {
                        var ev = Decode(r, stackalloc FieldSlot[InlineFields]);
                        uint seq = (uint)(ev.Get("FlipFenceId") >> 32);
                        if (seq != 0 && _bySeq.TryGetValue(seq, out var f) && f.WaitVsync) Display(f, ts, "VSync");
                        return;
                    }
                    case KVSyncDpcMpo:
                    {
                        var ev = Decode(r, stackalloc FieldSlot[InlineFields]);
                        ev.ReadArray("FlipSubmitSequence", _flipSequences);
                        foreach (ulong v in _flipSequences)
                        {
                            uint seq = (uint)(v >> 32);
                            if (seq != 0 && _bySeq.TryGetValue(seq, out var f) && f.WaitVsync) Display(f, ts, "VSync");
                        }
                        return;
                    }
                }
                return;
            }

            if (prov == Win32kId)
            {
                var ev = Decode(r, stackalloc FieldSlot[InlineFields]);
                var key = (ev.Get("CompositionSurfaceLuid"), ev.Get("PresentCount"), ev.Get("BindId"));
                if (id == WTokenSurface)
                {
                    if (!_procs.TryGetValue(pid, out var pr)) return;
                    var f = Owner(tid, pr, ts, x => !x.HasToken);
                    if (f != null) { f.Token = key; f.HasToken = true; _byToken[key] = f; }
                }
                else if (id == WTokenState && _byToken.TryGetValue(key, out var f))
                {
                    ulong state = ev.Get("NewState");
                    if (state == 3 && ev.Get("IndependentFlip") == 0 && !f.Composed && f.Screen == 0)   // InFrame : DWM l'assemble
                    {
                        f.Composed = true;
                        _waitingDwm.Add(f);
                    }
                    else if (state is 5 or 6) _byToken.Remove(key);                                    // Retired / Discarded
                }
            }
        }
    }

    /// <summary>Image à laquelle rattacher un événement noyau : celle du Present en cours sur ce thread,
    /// sinon (pilote qui soumet depuis son propre thread) la plus ancienne image ouverte du processus.</summary>
    private Frame? Owner(int tid, Proc pr, long ts, Func<Frame, bool> needs)
    {
        if (_inPresent.TryGetValue(tid, out var f) && needs(f)) return f;
        while (pr.Open.Count > 0 && (ts - pr.Open.Peek().Start > _freq / 4 || (pr.Open.Peek().HasSeq && pr.Open.Peek().HasToken))) pr.Open.Dequeue();
        foreach (var o in pr.Open) if (needs(o)) return o;
        return null;
    }

    private Proc ProcOf(int pid, long ts)
    {
        if (!_procs.TryGetValue(pid, out var p))
        {
            _procs[pid] = p = new Proc();
            if (_seen.Add(pid)) _stranger = true;
        }
        p.LastSeen = ts;
        return p;
    }

    /// <summary>Image présentée : temps d'image par rapport à la précédente de la même chaîne.</summary>
    private void Count(Frame f, Proc pr)
    {
        // LastStart de la chaîne, mémorisé à part pour ne pas dépendre de l'ordre Start/Stop.
        _lastStart.TryGetValue((f.Pid, f.Swap), out long last);
        _lastStart[(f.Pid, f.Swap)] = f.Start;
        if (last == 0) return;
        double ft = (f.Start - last) * 1000.0 / _freq;
        if (ft <= 0 || ft > 1000) return;
        f.Sample = new Sample { T = f.Start, Swap = f.Swap, Ft = ft };
        pr.Samples.Enqueue(f.Sample);
        if (f.Start > pr.LastSample) pr.LastSample = f.Start;
    }

    private readonly Dictionary<(int, ulong), long> _lastStart = new();

    private void Display(Frame f, long ts, string how)
    {
        _bySeq.Remove(f.Seq);
        if (f.Screen != 0) return;
        f.Screen = ts; f.Mode = how;
        if (f.Dependents != null)
        {
            foreach (var d in f.Dependents) if (d.Screen == 0) { d.Screen = ts; d.Mode = "Composée par Windows"; Latency(d); }
            return;
        }
        Latency(f);
    }

    private void Latency(Frame f)
    {
        if (f.Sample == null || f.CpuStart == 0 || !f.Runtime) return;
        double lat = (f.Screen - f.CpuStart) * 1000.0 / _freq;
        if (lat <= 0 || lat > 500) return;
        f.Sample.Lat = lat;
        f.Sample.Mode = f.Mode;
    }

    internal static void PruneSwaps(Dictionary<ulong, (long LastStart, long LastStop)> swaps, long keep)
    {
        foreach (var pair in swaps)
            if (pair.Value.LastStop < keep) swaps.Remove(pair.Key);
    }

    private void Prune(long now)
    {
        long keep = now - _freq * 30;
        // Dictionary.Remove conserve la validité de l'énumérateur depuis .NET Core 3.
        foreach (var (pid, p) in _procs)
        {
            while (p.Samples.Count > 0 && p.Samples.Peek().T < keep) p.Samples.Dequeue();
            while (p.Open.Count > 0 && now - p.Open.Peek().Start > _freq) p.Open.Dequeue();
            PruneSwaps(p.Swaps, keep);
            if (now - p.LastSeen > _freq * 30) _procs.Remove(pid);
        }
        foreach (var k in _lastStart) if (k.Value < keep) _lastStart.Remove(k.Key);
        long old = now - _freq * 2;
        foreach (var k in _bySeq) if (k.Value.Start < old) _bySeq.Remove(k.Key);
        foreach (var k in _byToken) if (k.Value.Start < old) _byToken.Remove(k.Key);
        foreach (var k in _inPresent) if (k.Value.Start < old) _inPresent.Remove(k.Key);
        _waitingDwm.RemoveAll(f => f.Start < old);
    }

    // ───────────── Décodage des champs par nom (schéma TDH) ─────────────
    internal sealed class Schema
    {
        public required Prop[] Props;
        public required int Top;
        public readonly Dictionary<string, int> Index = new();
    }

    internal struct Prop
    {
        public string Name;
        public ushort InType, Flags, Count, Length, StructStart, StructCount;
        public bool IsStruct => (Flags & 1) != 0;
    }

    private static readonly Dictionary<(Guid, int, int, bool), Schema?> Schemas = new();

    private static Schema? SchemaOf(EventRecord* r)
    {
        bool is32 = (r->Header.Flags & 0x20) != 0;
        var key = (r->Header.ProviderId, (int)r->Header.Id, (int)r->Header.Version, is32);
        if (Schemas.TryGetValue(key, out var s)) return s;
        uint size = 0;
        int err = TdhGetEventInformation(r, 0, null, null, &size);
        if (err != 122 || size == 0) { Schemas[key] = null; return null; }   // ERROR_INSUFFICIENT_BUFFER attendu
        var buf = new byte[size];
        fixed (byte* b = buf)
        {
            if (TdhGetEventInformation(r, 0, null, b, &size) != 0) { Schemas[key] = null; return null; }
            int count = *(int*)(b + 100), top = *(int*)(b + 104);
            var props = new Prop[count];
            for (int i = 0; i < count; i++)
            {
                byte* p = b + 112 + i * 24;
                uint flags = *(uint*)p, nameOff = *(uint*)(p + 4);
                props[i] = new Prop
                {
                    Name = nameOff > 0 && nameOff < size ? new string((char*)(b + nameOff)) : "",
                    Flags = (ushort)flags,
                    InType = *(ushort*)(p + 8),
                    StructStart = *(ushort*)(p + 8),
                    StructCount = *(ushort*)(p + 10),
                    Count = *(ushort*)(p + 16),
                    Length = *(ushort*)(p + 18),
                };
            }
            s = new Schema { Props = props, Top = top };
            for (int i = 0; i < top; i++) s.Index.TryAdd(props[i].Name, i);
        }
        Schemas[key] = s;
        return s;
    }

    // Un événement est décodé puis consommé dans le même rappel ETW. Garder la taille
    // sur la pile bornée, même si un pilote expose un schéma plus grand que prévu.
    internal const int InlineFields = 32;
    internal struct FieldSlot
    {
        public int Offset, Size, Count;
        public ulong Value;
    }

    private static Fields Decode(EventRecord* r, Span<FieldSlot> scratch) =>
        new(SchemaOf(r), new ReadOnlySpan<byte>((void*)r->UserData, r->UserDataLength),
            (r->Header.Flags & 0x20) != 0 ? 4 : 8, scratch);

    /// <summary>Champs d'un événement : position de chaque propriété de premier niveau.</summary>
    internal readonly ref struct Fields
    {
        private readonly ReadOnlySpan<byte> _data;
        private readonly int _ptr;
        private readonly Schema? _s;
        private readonly Span<FieldSlot> _slots;

        public Fields(Schema? schema, ReadOnlySpan<byte> data, int pointerSize, Span<FieldSlot> scratch)
        {
            _data = data;
            _ptr = pointerSize;
            _s = schema;
            int top = _s?.Top ?? 0;
            _slots = top <= scratch.Length ? scratch[..top] : new FieldSlot[top];
            _slots.Clear();
            if (_s == null) return;
            int pos = 0;
            for (int i = 0; i < top; i++)
            {
                ref var pr = ref _s.Props[i];
                int n = (pr.Flags & 4) != 0 ? (int)_slots[pr.Count].Value : Math.Max((int)pr.Count, 1);
                int elem = ElemSize(_s, i, pos);
                if (elem < 0 || n < 0 || (long)elem * n > _data.Length - pos) return;
                ref var slot = ref _slots[i];
                slot.Offset = pos;
                slot.Size = elem;
                slot.Count = n;
                if (n == 1) slot.Value = Read(pos, elem);
                pos += elem * n;
            }
        }

        private int ElemSize(Schema s, int i, int pos)
        {
            ref var p = ref s.Props[i];
            if (p.IsStruct)
            {
                int sum = 0;
                for (int k = p.StructStart; k < p.StructStart + p.StructCount; k++)
                {
                    ref var m = ref s.Props[k];
                    if (m.IsStruct || (m.Flags & 6) != 0) return -1;
                    int e = Fixed(m.InType);
                    if (e < 0) return -1;
                    sum += e * Math.Max((int)m.Count, 1);
                }
                return sum;
            }
            int f = Fixed(p.InType);
            if (f >= 0) return f;
            int len = (p.Flags & 2) != 0 ? (int)_slots[p.Length].Value : p.Length;
            switch (p.InType)
            {
                case 14: return len;                                              // binaire
                case 1:                                                           // chaîne UTF-16
                    if (len > 0) return len * 2;
                    for (int k = pos; k + 1 < _data.Length; k += 2) if (MemoryMarshal.Read<ushort>(_data[k..]) == 0) return k - pos + 2;
                    return -1;
                case 2:                                                           // chaîne ANSI
                    if (len > 0) return len;
                    for (int k = pos; k < _data.Length; k++) if (_data[k] == 0) return k - pos + 1;
                    return -1;
                default: return -1;
            }
        }

        private int Fixed(ushort inType) => inType switch
        {
            3 or 4 => 1,
            5 or 6 => 2,
            7 or 8 or 11 or 13 or 20 => 4,
            9 or 10 or 12 or 17 or 21 => 8,
            15 or 18 => 16,
            16 => _ptr,
            _ => -1,
        };

        private ulong Read(int pos, int size) => size switch
        {
            1 => _data[pos],
            2 => MemoryMarshal.Read<ushort>(_data[pos..]),
            4 => MemoryMarshal.Read<uint>(_data[pos..]),
            8 => MemoryMarshal.Read<ulong>(_data[pos..]),
            _ => 0,
        };

        /// <summary>Valeur entière du champ nommé (0 s'il manque).</summary>
        public ulong Get(string name) => _s != null && _s.Index.TryGetValue(name, out int i) ? At(i) : 0;

        /// <summary>Valeur entière du i-ème champ.</summary>
        public ulong At(int i)
        {
            if ((uint)i >= (uint)_slots.Length) return 0;
            ref readonly var slot = ref _slots[i];
            return slot.Count switch { 0 => 0, 1 => slot.Value, _ => Read(slot.Offset, slot.Size) };
        }

        /// <summary>Éléments d'un tableau d'entiers nommé.</summary>
        public void ReadArray(string name, List<ulong> list)
        {
            list.Clear();
            if (_s == null || !_s.Index.TryGetValue(name, out int i)) return;
            ref readonly var slot = ref _slots[i];
            if (slot.Size is not (4 or 8)) return;
            for (int k = 0; k < slot.Count; k++) list.Add(Read(slot.Offset + k * slot.Size, slot.Size));
        }
    }

    // ───────────── Win32 / ETW ─────────────
    private const int LogFileSize = 448;   // sizeof(EVENT_TRACE_LOGFILEW) en 64 bits

    [StructLayout(LayoutKind.Sequential)]
    private struct WnodeHeader
    {
        public uint BufferSize, ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTraceProperties
    {
        public WnodeHeader Wnode;
        public uint BufferSize, MinimumBuffers, MaximumBuffers, MaximumFileSize, LogFileMode, FlushTimer, EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers, FreeBuffers, EventsLost, BuffersWritten, LogBuffersLost, RealTimeBuffersLost;
        public IntPtr LoggerThreadId;
        public uint LogFileNameOffset, LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventFilterDescriptor { public ulong Ptr; public uint Size, Type; }

    [StructLayout(LayoutKind.Sequential)]
    private struct EnableTraceParameters
    {
        public uint Version, EnableProperty, ControlFlags;
        public Guid SourceId;
        public EventFilterDescriptor* EnableFilterDesc;
        public uint FilterDescCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventHeader
    {
        public ushort Size, HeaderType, Flags, EventProperty;
        public uint ThreadId, ProcessId;
        public long TimeStamp;
        public Guid ProviderId;
        public ushort Id;
        public byte Version, Channel, Level, Opcode;
        public ushort Task;
        public ulong Keyword;
        public ulong ProcessorTime;
        public Guid ActivityId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventRecord
    {
        public EventHeader Header;
        public uint BufferContext;
        public ushort ExtendedDataCount, UserDataLength;
        public IntPtr ExtendedData, UserData, UserContext;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int StartTraceW(out ulong handle, string name, EventTraceProperties* props);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int ControlTraceW(ulong handle, string name, EventTraceProperties* props, uint code);

    [DllImport("advapi32.dll")]
    private static extern int EnableTraceEx2(ulong handle, Guid* provider, uint control, byte level, ulong any, ulong all, uint timeout, EnableTraceParameters* prm);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern ulong OpenTraceW(byte* logfile);

    [DllImport("advapi32.dll")]
    private static extern int ProcessTrace(ulong* handles, uint count, void* start, void* end);

    [DllImport("advapi32.dll")]
    private static extern int CloseTrace(ulong handle);

    [DllImport("tdh.dll")]
    private static extern int TdhGetEventInformation(EventRecord* r, uint ctxCount, void* ctx, byte* info, uint* size);
}
