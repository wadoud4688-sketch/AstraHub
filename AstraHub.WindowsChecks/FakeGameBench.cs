// Banc du Super Boost : un faux jeu 3D sans fenêtre (vraie charge carte et processeur), de fausses applications de fond,
// et chaque réglage coupé puis remis par blocs. Seuls les processus lancés par ce banc sont modifiés, et il s'arrête
// dès qu'un vrai jeu passe devant. Résultats dans PERFORMANCE.md, « Faux jeu 3D ».
//   --faux-jeu calib                                                      vitesse de la carte, en boucles par ms
//   --faux-jeu mesure <scène> <fond> <boucles/ms> <répétitions> <réglage,réglage+réglage…>
//   --faux-jeu moteur <scène> <fond> <boucles/ms> <secondes max> <réglage>   le vrai moteur d'essais, sur ce réglage
//   --faux-jeu bruit <scène> <fond> <boucles/ms> <secondes> <fichier>    un relevé par seconde, sans rien changer
//   --faux-jeu etat         réglages de la carte et plan d'alimentation, en lecture seule
//   --faux-jeu plan <scène> <fond> <boucles/ms> <paires> <journal>
//        CHANGE LE PLAN D'ALIMENTATION pendant la mesure : seulement avec l'accord de l'utilisateur. Aucun réglage de la carte.
//        Le retour passe par le journal de Super Boost ; après un arrêt brutal, « rendre <journal> » remet tout.
//   --faux-jeu minuteur    durée réelle d'une attente de 1 ms dans un jeu, avec et sans le minuteur de Latency
// Scènes : carte, chaude (carte et mémoire vidéo chargées, environ 310 W), processeur, tout, mixte. Fonds : leger, lourd, enorme, glouton, aucun. Réglages : voir Set.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using AstraHub;
using AstraHub.Core;
using AstraHub.Services;
using static AstraHub.Core.Com;

internal static unsafe class FakeGameBench
{
    const int Ring = 1 << 18;
    static readonly double Tick = 1000.0 / Stopwatch.Frequency;

    internal static int Run(string[] a)
    {
        Console.OutputEncoding = Encoding.UTF8;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            switch (a[0])
            {
                case "calib": Calib(); return 0;
                case "jeu": Tied(a[1]); new Game(a[2], double.Parse(a[3]), double.Parse(a[4]), int.Parse(a[5]), int.Parse(a[6]), a[7] == "chaude").Run(); return 0;
                case "fond": Tied(a[1]); Background(a[2], a[3], int.Parse(a[4]), a.Skip(5).Select(double.Parse).ToArray()); return 0;
                case "mesure": Measure(a[1], a[2], double.Parse(a[3]), int.Parse(a[4]), a[5].Split(',')); return 0;
                case "etat": Console.WriteLine(Tuning()); return 0;
                case "plan": return Plan(a[1], a[2], double.Parse(a[3]), int.Parse(a[4]), a[5]);
                case "rendre": return GiveBack(a[1]);
                case "minuteur": Timers(); return 0;
                case "attente": Tied(a[1]); Wait(int.Parse(a[2])); return 0;
                case "bruit": Noise(a[1], a[2], double.Parse(a[3]), int.Parse(a[4]), a[5]); return 0;
                case "moteur": Engine(a[1], a[2], double.Parse(a[3]), int.Parse(a[4]), a[5]); return 0;
            }
            return 2;
        }
        catch (Exception ex) { Console.WriteLine("ERREUR " + ex); return 1; }
    }

    /// <summary>Un enfant ne survit jamais au banc.</summary>
    static void Tied(string parent)
    {
        var p = Process.GetProcessById(int.Parse(parent));
        new Thread(() => { p.WaitForExit(); Environment.Exit(0); }) { IsBackground = true }.Start();
    }

    // ───────────── Carte graphique ─────────────
    sealed class Gpu
    {
        internal readonly IntPtr Dev, Ctx, Fence;
        readonly IntPtr _cb, _ctx4;
        readonly AutoResetEvent _done = new(false);
        ulong _value;
        const string Code = """
            cbuffer C : register(b0) { uint loops; float seed; float2 pad; };
            float4 vs(uint i : SV_VertexID) : SV_Position { return float4(i == 2 ? 3 : -1, i == 1 ? 3 : -1, 0, 1); }
            float4 ps(float4 p : SV_Position) : SV_Target
            {
                float4 v = float4(p.xy * .001 + seed, seed, 1);
                [loop] for (uint k = 0; k < loops; k++) v = frac(sin(v * 1.7 + v.yzwx) * 1.3 + v.zwxy * .7);
                return v;
            }
            // Multiplications enchaînées sur seize valeurs : la carte chauffe comme dans un gros jeu.
            float4 hot(float4 p : SV_Position) : SV_Target
            {
                float4 a = float4(p.xy * .001 + seed, seed, 1), b = a.yzwx, c = a.zwxy + .1, d = a.wxyz + .2;
                [loop] for (uint k = 0; k < loops; k++)
                {
                    a = mad(a, .8, b * .6); b = mad(b, .8, a * -.6); c = mad(c, .8, d * .6); d = mad(d, .8, c * -.6);
                    a = mad(a, .6, c * .8); c = mad(c, .6, a * -.8); b = mad(b, .6, d * .8); d = mad(d, .6, b * -.8);
                    a = saturate(a) + .01; b = saturate(b) + .01; c = saturate(c) + .01; d = saturate(d) + .01;
                }
                return a + b + c + d;
            }
            """;

        internal Gpu(bool hot = false)
        {
            int* lv = stackalloc int[] { 0xb100, 0xb000 };
            Check(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0, lv, 2, 7, out Dev, out _, out Ctx));
            IntPtr vs = Shader("vs", "vs_5_0", 12), ps = Shader(hot ? "hot" : "ps", "ps_5_0", 15), tex, rtv, cb;
            // Scène chaude : image 4K en 64 bits par pixel, pour charger aussi la mémoire.
            uint* d = stackalloc uint[11] { hot ? 3840u : 1920, hot ? 2160u : 1080, 1, 1, hot ? 10u : 28, 1, 0, 0, 0x20, 0, 0 };
            Check(((delegate* unmanaged<IntPtr, void*, void*, IntPtr*, int>)Method(Dev, 5))(Dev, d, null, &tex));
            Check(((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(Dev, 9))(Dev, tex, null, &rtv));
            uint* b = stackalloc uint[6] { 16, 0, 4, 0, 0, 0 };
            Check(((delegate* unmanaged<IntPtr, void*, void*, IntPtr*, int>)Method(Dev, 3))(Dev, b, null, &cb));
            _cb = cb;
            float* vp = stackalloc float[6] { 0, 0, d[0], d[1], 0, 1 };
            ((delegate* unmanaged<IntPtr, uint, void*, void>)Method(Ctx, 44))(Ctx, 1, vp);
            ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(Ctx, 33))(Ctx, 1, &rtv, IntPtr.Zero);
            ((delegate* unmanaged<IntPtr, int, void>)Method(Ctx, 24))(Ctx, 4);
            ((delegate* unmanaged<IntPtr, IntPtr, void*, uint, void>)Method(Ctx, 11))(Ctx, vs, null, 0);
            ((delegate* unmanaged<IntPtr, IntPtr, void*, uint, void>)Method(Ctx, 9))(Ctx, ps, null, 0);
            ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(Ctx, 16))(Ctx, 0, 1, &cb);
            Guid dev5 = new("8ffde202-a0e7-45df-9e01-e837801b5ea0"), ctx4 = new("917600da-f58c-4c33-98d8-3e15b390fa24"), fence = new("affde9d1-1df7-4bb7-8a34-0f46251dab80");
            Check(Marshal.QueryInterface(Dev, in dev5, out var five));
            Check(Marshal.QueryInterface(Ctx, in ctx4, out _ctx4));
            IntPtr f;
            Check(((delegate* unmanaged<IntPtr, ulong, int, Guid*, IntPtr*, int>)Method(five, 68))(five, 0, 0, &fence, &f));
            Fence = f;
        }

        internal string Name()
        {
            Guid dxgi = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Check(Marshal.QueryInterface(Dev, in dxgi, out var d));
            IntPtr ad;
            Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Method(d, 7))(d, &ad));
            byte* desc = stackalloc byte[512];
            Check(((delegate* unmanaged<IntPtr, void*, int>)Method(ad, 8))(ad, desc));
            return new string((char*)desc);
        }

        IntPtr Shader(string entry, string profile, int slot)
        {
            byte[] src = Encoding.ASCII.GetBytes(Code);
            int hr = D3DCompile(src, src.Length, null, IntPtr.Zero, IntPtr.Zero, entry, profile, 1 << 15, 0, out var blob, out var err);
            if (hr < 0) throw new Exception(err == IntPtr.Zero ? "shader" : Marshal.PtrToStringAnsi(((delegate* unmanaged<IntPtr, IntPtr>)Method(err, 3))(err)));
            IntPtr p = ((delegate* unmanaged<IntPtr, IntPtr>)Method(blob, 3))(blob), made;
            nint n = ((delegate* unmanaged<IntPtr, nint>)Method(blob, 4))(blob);
            Check(((delegate* unmanaged<IntPtr, IntPtr, nint, IntPtr, IntPtr*, int>)Method(Dev, slot))(Dev, p, n, IntPtr.Zero, &made));
            return made;
        }

        /// <summary>Une image : le travail est coupé en 40 dessins, comme un jeu, pour que Windows puisse passer d'un programme à l'autre.</summary>
        internal ulong Draw(double loops, int draws = 40)
        {
            uint* c = stackalloc uint[4] { (uint)Math.Max(1, loops / draws), 0, 0, 0 };
            *(float*)(c + 1) = _value % 1000 * .001f;
            ((delegate* unmanaged<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Method(Ctx, 48))(Ctx, _cb, 0, null, c, 0, 0);
            for (int i = 0; i < draws; i++) ((delegate* unmanaged<IntPtr, uint, uint, void>)Method(Ctx, 13))(Ctx, 3, 0);
            Check(((delegate* unmanaged<IntPtr, IntPtr, ulong, int>)Method(_ctx4, 147))(_ctx4, Fence, ++_value));
            ((delegate* unmanaged<IntPtr, void>)Method(Ctx, 111))(Ctx);
            return _value;
        }

        internal void Wait(ulong value, AutoResetEvent? done = null)
        {
            if (((delegate* unmanaged<IntPtr, ulong>)Method(Fence, 8))(Fence) >= value) return;
            done ??= _done;
            Check(((delegate* unmanaged<IntPtr, ulong, IntPtr, int>)Method(Fence, 9))(Fence, value, done.SafeWaitHandle.DangerousGetHandle()));
            done.WaitOne();
        }
    }

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, int* levels, uint count, uint sdk, out IntPtr device, out int level, out IntPtr context);
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)] static extern int D3DCompile(byte[] src, nint size, string? name, IntPtr defines, IntPtr include, string entry, string profile, uint f1, uint f2, out IntPtr code, out IntPtr errors);

    static void Calib()
    {
        var g = new Gpu();
        Console.WriteLine("carte : " + g.Name());
        double loops = 4000, per = 0;
        for (int pass = 0; pass < 6; pass++)
        {
            var sw = Stopwatch.StartNew();
            int n = 0;
            while (sw.ElapsedMilliseconds < 700) { g.Wait(g.Draw(loops)); n++; }
            double ms = sw.Elapsed.TotalMilliseconds / n;
            per = loops / ms;
            Console.WriteLine($"passe {pass} : {ms:0.00} ms pour {loops:0} boucles");
            loops = Math.Clamp(per * 7, 200, 4_000_000);
        }
        Console.WriteLine($"boucles par ms : {per:0}");
    }

    // ───────────── Travail du processeur (toujours la même quantité) ─────────────
    static readonly int[] Memory = MakeMemory();
    static int[] MakeMemory() { var m = new int[12 << 20]; var r = new Random(7); for (int i = 0; i < m.Length; i++) m[i] = r.Next(m.Length); return m; }
    static double Work(int units, int seed)
    {
        double x = 1.0001; int p = seed & (Memory.Length - 1);
        for (int u = 0; u < units; u++)
        {
            for (int k = 0; k < 400; k++) x = x * 1.0000001 + .5 / (x + k);
            p = Memory[p]; p = Memory[p]; x += p & 1;
        }
        return x;
    }

    // ───────────── Le faux jeu ─────────────
    sealed class Game(string map, double gpuLoops, double cpuUnits, int workers, int inFlight, bool hot)
    {
        readonly Gpu _gpu = new(hot);
        int _jobs, _left;
        readonly SemaphoreSlim _go = new(0);
        readonly ManualResetEventSlim _all = new(false);
        int _unit;
        static double _sink;

        void Jobs()
        {
            int j;
            while ((j = Interlocked.Decrement(ref _jobs)) >= 0)
            {
                _sink = Work(_unit, j * 7919);
                if (Interlocked.Decrement(ref _left) == 0) _all.Set();
            }
        }

        internal void Run()
        {
            using var file = MemoryMappedFile.OpenExisting(map);
            using var view = file.CreateViewAccessor();
            byte* p = null; view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
            long* head = (long*)p;
            const int jobs = 32;
            _unit = Math.Max(1, (int)(cpuUnits * .8 / jobs));
            for (int i = 0; i < workers; i++) new Thread(() => { while (true) { _go.Wait(); Jobs(); } }) { IsBackground = true }.Start();
            var starts = new long[1024];
            var ready = new SemaphoreSlim(0);
            var slots = new SemaphoreSlim(inFlight);
            // Fil qui note la fin réelle de chaque image sur la carte.
            new Thread(() =>
            {
                var done = new AutoResetEvent(false);
                long last = 0;
                for (ulong f = 1; ; f++)
                {
                    ready.Wait();
                    _gpu.Wait(f, done);
                    long now = Stopwatch.GetTimestamp();
                    if (last != 0)
                    {
                        long n = *head; double* e = (double*)(p + 64 + n % Ring * 24);
                        *(long*)e = now; e[1] = (now - last) * Tick; e[2] = (now - starts[f % 1024]) * Tick;
                        Volatile.Write(ref *head, n + 1);
                    }
                    last = now;
                    slots.Release();
                }
            }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
            for (ulong f = 1; ; f++)
            {
                slots.Wait();
                starts[f % 1024] = Stopwatch.GetTimestamp();
                _sink = Work((int)(cpuUnits * .2), (int)f * 31);
                _left = jobs; _all.Reset(); Volatile.Write(ref _jobs, jobs);
                _go.Release(workers);
                Jobs(); _all.Wait();
                _gpu.Draw(gpuLoops);
                ready.Release();
            }
        }
    }

    // ───────────── Les fausses applications de fond ─────────────
    static void Background(string kind, string map, int slot, double[] v)
    {
        var file = MemoryMappedFile.OpenExisting(map); var view = file.CreateViewAccessor();
        byte* p = null; view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        long* count = (long*)p + slot;
        if (kind == "carte")
        {
            // v : images par seconde, boucles par image (fond animé, lanceur, page web)
            var g = new Gpu();
            var sw = Stopwatch.StartNew();
            for (long n = 1; ; n++)
            {
                g.Wait(g.Draw(v[1], 4)); Interlocked.Increment(ref *count);
                double late = n * 1000 / v[0] - sw.Elapsed.TotalMilliseconds;
                if (late > 1) Thread.Sleep((int)late); else if (late < -200) { sw.Restart(); n = 0; }
            }
        }
        // v : fils, part du temps occupée
        for (int i = 0; i < (int)v[0]; i++)
            new Thread(() =>
            {
                var sw = new Stopwatch(); double s = 0;
                while (true) { sw.Restart(); while (sw.Elapsed.TotalMilliseconds < 20 * v[1]) { s += Work(40, (int)s + 3); Interlocked.Increment(ref *count); } if (v[1] < 1) Thread.Sleep((int)Math.Max(1, 20 * (1 - v[1]))); }
            }) { IsBackground = false }.Start();
        Thread.Sleep(Timeout.Infinite);
    }

    // ───────────── Mise en scène ─────────────
    sealed class Stage : IDisposable
    {
        internal readonly Process Game;
        internal readonly List<Process> Back = new();
        internal readonly Dictionary<int, GameBooster.Saved> Saved = new();
        readonly MemoryMappedFile _file; readonly MemoryMappedViewAccessor _view; readonly byte* _p;
        long _read;

        internal Stage(string scene, string back, double perMs)
        {
            string map = "banc-" + Environment.ProcessId;
            _file = MemoryMappedFile.CreateNew(map, 64 + Ring * 24L);
            _view = _file.CreateViewAccessor();
            _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _p);
            var (gpu, cpu, workers) = scene switch
            {
                "chaude" => (7.0, 900.0, 5),      // carte au maximum, calcul et mémoire vidéo chargés
                "carte" => (7.0, 900.0, 5),       // carte au maximum, processeur tranquille
                "tout" => (.6, 14000.0, 15),      // les seize fils pris par le jeu
                "processeur" => (.6, 9000.0, 7),  // tous les cœurs pris, carte presque vide
                _ => (3.2, 3800.0, 7)
            };
            if (back != "aucun")
            {
                bool heavy = back == "lourd";
                Back.Add(Child("fond", "processeur", map, "1", back == "enorme" ? "16" : heavy ? "6" : "1", back == "enorme" ? "1" : heavy ? ".8" : ".5"));
                Back.Add(Child("fond", "carte", map, "2", back == "glouton" ? "2000" : "60", (perMs * (heavy || back == "glouton" ? 3 : .5)).ToString("0")));
            }
            Game = Child("jeu", map, (gpu * perMs).ToString("0"), cpu.ToString("0"), workers.ToString(), "2", scene);
        }

        internal static Process Child(string mode, params string[] args)
        {
            var i = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            i.RedirectStandardOutput = mode == "attente";
            i.ArgumentList.Add("--faux-jeu"); i.ArgumentList.Add(mode); i.ArgumentList.Add(Environment.ProcessId.ToString());
            foreach (var x in args) i.ArgumentList.Add(x);
            return Process.Start(i)!;
        }

        internal void Skip() { _read = Volatile.Read(ref *(long*)_p); _c = Count(1); _g = Count(2); }
        long _c, _g;
        long Count(int i) => Volatile.Read(ref *((long*)_p + i));
        internal List<double> Last = new();
        internal (double Cpu, double Gpu) Others() => (Count(1) - _c, Count(2) - _g);

        /// <summary>Images terminées depuis le dernier appel : FPS, 1 % low, délai moyen.</summary>
        internal (double Fps, double Low, double Lat, int N) Take()
        {
            long end = Volatile.Read(ref *(long*)_p); var ft = new List<double>(); double lat = 0;
            for (; _read < end; _read++) { double* e = (double*)(_p + 64 + _read % Ring * 24); ft.Add(e[1]); lat += e[2]; }
            if (ft.Count == 0) return default;
            Last = ft; ft.Sort(); int worst = Math.Max(1, ft.Count / 100);
            return (1000 / ft.Average(), 1000 / ft.TakeLast(worst).Average(), lat / ft.Count, ft.Count);
        }

        internal bool Alive => !Game.HasExited && Back.All(b => !b.HasExited);
        public void Dispose()
        {
            // Uniquement les processus lancés par ce banc.
            foreach (var p in Back.Append(Game)) try { p.Kill(); } catch { }
            _view.Dispose(); _file.Dispose();
        }
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    static readonly HashSet<string> Desk = new(StringComparer.OrdinalIgnoreCase) { "explorer", "chrome", "msedge", "claude", "SearchHost", "ShellExperienceHost", "StartMenuExperienceHost", "LockApp", "WindowsTerminal", "Taskmgr", "Discord", "Spotify", "AstraHub", "steam", "steamwebhelper", "ApplicationFrameHost", "TextInputHost", "dwm" };

    /// <summary>Un vrai jeu passe devant : le banc s'arrête tout de suite.</summary>
    static bool RealGame()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero || !GetWindowRect(h, out var r)) return false;
        if (r.R - r.L < GetSystemMetrics(0) * .95 || r.B - r.T < GetSystemMetrics(1) * .95) return false;
        GetWindowThreadProcessId(h, out int pid);
        try { using var p = Process.GetProcessById(pid); if (Desk.Contains(p.ProcessName)) return false; Console.WriteLine($"ARRET : {p.ProcessName} est passé devant en plein écran."); return true; }
        catch { return false; }
    }

    // ───────────── Réglages ─────────────
    [DllImport("gdi32.dll")] static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr process, int priority);
    [DllImport("kernel32.dll")] static extern bool SetProcessDefaultCpuSets(IntPtr process, uint[]? ids, uint count);
    [DllImport("kernel32.dll")] static extern bool GetSystemCpuSetInformation(byte* info, uint size, out uint length, IntPtr process, uint flags);

    static uint[] LastCores(int logical)
    {
        GetSystemCpuSetInformation(null, 0, out uint n, IntPtr.Zero, 0);
        byte* b = stackalloc byte[(int)n];
        GetSystemCpuSetInformation(b, n, out n, IntPtr.Zero, 0);
        var ids = new List<uint>();
        for (uint o = 0; o < n; o += *(uint*)(b + o)) ids.Add(*(uint*)(b + o + 8));
        return ids.TakeLast(logical).ToArray();
    }

    static bool Set(Stage s, string setting, bool on)
    {
        bool ok = true;
        foreach (string one in setting.Split('+'))
            switch (one)
            {
                case "rien": break;
                case "final":       // le retrait livré : GameBooster.Quiet puis Release
                    foreach (var p in s.Back)
                        if (on) { p.Refresh(); s.Saved[p.Id] = GameBooster.Quiet(p); } else if (s.Saved.Remove(p.Id, out var saved)) { p.Refresh(); GameBooster.Release(p, saved); }
                    break;
                case "basse":       // priorité seulement
                    foreach (var p in s.Back) p.PriorityClass = on ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Normal;
                    break;
                case "eco":         // mode efficacité seulement
                    foreach (var p in s.Back) if (on) ok &= GameBooster.SetEco(p, true); else GameBooster.ClearEco(p);
                    break;
                case "oisif":       // tout en bas sur la carte
                    foreach (var p in s.Back) ok &= D3DKMTSetProcessSchedulingPriorityClass(p.Handle, on ? 0 : 2) == 0;
                    break;
                case "alim": if (on) ok &= GameBooster.SetEco(s.Game, false); else GameBooster.ClearEco(s.Game); break;
                case "haute": s.Game.PriorityClass = on ? ProcessPriorityClass.High : ProcessPriorityClass.Normal; break;
                case "dessus": s.Game.PriorityClass = on ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal; break;
                case "jeucarte": ok &= D3DKMTSetProcessSchedulingPriorityClass(s.Game.Handle, on ? 3 : 2) == 0; break;
                case "coeurs":      // applications de fond tenues sur les deux derniers cœurs
                    foreach (var p in s.Back) ok &= on ? SetProcessDefaultCpuSets(p.Handle, LastCores(4), 4) : SetProcessDefaultCpuSets(p.Handle, null, 0);
                    break;
                case "mesures":     // ce qu'AstraHub fait lui-même pendant une partie : trace des images, sonde des saccades, capteurs
                case "trace": case "sonde":   // la trace seule, ou les relevés seuls
                    if (on) Own.Start(s.Game.Id, one); else Own.Stop();
                    break;
                case "vue": case "vue8000":     // écoute de la vue (Radeon Boost en mouvement), avec une souris à 1000 ou 8000 Hz qui ne s'arrête jamais
                    if (on) View.Start(s.Game.Id, one == "vue" ? 1000 : 8000); else View.Stop();
                    break;
                default: throw new Exception("réglage inconnu " + one);
            }
        return ok;
    }

    /// <summary>Mesures en jeu d'AstraHub, au même rythme et avec les mêmes classes que <see cref="GameStats"/>, sur le faux jeu.</summary>
    static class Own
    {
        static readonly object Gate = new();
        static FrameTrace? _trace; static StutterProbe? _probe; static Timer? _timer; static GameStats? _stats; static int _tick;
        internal static readonly List<double> Cost = new();
        internal static void Start(int pid, string part)
        {
            if (part != "sonde") { _trace = new FrameTrace(true); if (!_trace.Start()) throw new Exception("trace refusée : " + _trace.Error); }
            if (part != "trace") _probe = new StutterProbe();
            _stats = new GameStats(); _tick = 0;
            _timer = new Timer(_ =>
            {
                if (!Monitor.TryEnter(Gate)) return;
                try
                {
                    if (_timer == null) return;
                    var sw = Stopwatch.StartNew();
                    if (_trace != null) { _trace.Active(); _trace.Read(pid, 1.0); }
                    if (++_tick % 2 == 0) { _stats!.ReadSensors(); _probe?.Sample(new HashSet<int> { pid }, 50, 90, pidGame: pid); }
                    Cost.Add(sw.Elapsed.TotalMilliseconds);
                }
                finally { Monitor.Exit(Gate); }
            }, null, 100, 500);
        }
        internal static void Stop()
        {
            lock (Gate) { _timer?.Dispose(); _timer = null; _trace?.Dispose(); _probe?.Dispose(); _trace = null; _probe = null; }
        }
    }

    /// <summary>
    /// Écoute de la vue telle que livrée : <see cref="MotionProbe"/> relevé une fois par seconde et mouvements comparés. Les
    /// messages de souris sont envoyés à la seule fenêtre d'écoute de ce banc : le pointeur de l'utilisateur ne bouge pas.
    /// </summary>
    static class View
    {
        static volatile bool _on; static Thread? _mouse, _judge;
        internal static long Sent, Refused; internal static readonly List<double> Cost = new();
        internal static void Start(int pid, int rate)
        {
            _on = true;
            var probe = new MotionProbe(); probe.Take(pid);
            Thread.Sleep(60);
            var windows = new List<IntPtr>();
            for (IntPtr h = IntPtr.Zero; (h = FindWindowEx(-3, h, "STATIC", null)) != IntPtr.Zero;) { GetWindowThreadProcessId(h, out int owner); if (owner == Environment.ProcessId) windows.Add(h); }
            if (windows.Count == 0) throw new Exception("fenêtre d'écoute introuvable");
            _mouse = new Thread(() =>
            {
                var sw = Stopwatch.StartNew(); long n = 0;
                while (_on) { for (long due = (long)(sw.Elapsed.TotalSeconds * rate); n < due; n++) if (PostMessage(windows[0], 0xFF, 1, 0)) Sent++; else Refused++; Thread.Sleep(1); }
            }) { IsBackground = true };
            _mouse.Start();
            _judge = new Thread(() =>
            {
                var gain = new MotionGain(Stopwatch.Frequency); var images = Enumerable.Range(0, 2000).Select(i => i * Stopwatch.Frequency / 280).ToArray();
                for (int i = 0; _on; i++)
                {
                    if (i % 20 == 19)
                    {
                        var sw = Stopwatch.StartNew(); var slots = probe.Take(pid);
                        // Un mouvement rapide par seconde : bien plus que dans une vraie partie.
                        gain.Add(slots.Select((s, k) => s with { Speed = k % 16 < 6 ? 5000 : 0, View = true }).ToList(), true);
                        gain.Judge((a, b) => images.Select(t => a + t).Where(t => t <= b).ToArray());
                        Cost.Add(sw.Elapsed.TotalMilliseconds);
                    }
                    Thread.Sleep(50);
                }
                probe.Dispose();
            }) { IsBackground = true };
            _judge.Start();
        }
        internal static void Stop() { _on = false; _mouse?.Join(); _judge?.Join(); }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? name);
        [DllImport("user32.dll", EntryPoint = "PostMessageW")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    }

    static double Mean(IEnumerable<double> v) => v.Average();
    static double Err(List<double> v) { double m = v.Average(); return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / Math.Max(1, v.Count - 1) / v.Count); }

    static void Measure(string scene, string back, double perMs, int reps, string[] settings)
    {
        using var s = new Stage(scene, back, perMs);
        Thread.Sleep(4000);
        const int rest = 700, take = 2600;
        (double Fps, double Low, double Lat, int N, List<double> Ft, (double Cpu, double Gpu) Oth) Block() { Thread.Sleep(rest); s.Skip(); Thread.Sleep(take); var o = s.Others(); var m = s.Take(); return (m.Fps, m.Low, m.Lat, m.N, s.Last, o); }
        static double Pct(List<double> v, double q) { v.Sort(); return v.Count == 0 ? 0 : 1000 / v[(int)Math.Min(v.Count - 1, v.Count * q)]; }
        var pool = settings.ToDictionary(x => x, _ => (On: new List<double>(), Off: new List<double>()));
        var oth = settings.ToDictionary(x => x, _ => (C: new List<double>(), G: new List<double>()));
        var res = settings.ToDictionary(x => x, _ => (F: new List<double>(), L: new List<double>(), M: new List<double>()));
        var refused = new HashSet<string>(); var classes = new Dictionary<string, string>(); var all = new List<(double Fps, double Low, double Lat, int N, List<double> Ft, (double Cpu, double Gpu) Oth)>();
        var before = Block(); all.Add(before);
        for (int r = 0; r < reps; r++)
            foreach (string x in r % 2 == 0 ? settings : settings.Reverse().ToArray())
            {
                if (!s.Alive) { Console.WriteLine("ARRET : un processus du banc s'est fermé."); return; }
                if (RealGame()) return;
                if (!Set(s, x, true)) refused.Add(x);
                classes[x] = string.Join("/", s.Back.Append(s.Game).Select(p => { p.Refresh(); return p.PriorityClass.ToString()[..2]; }));
                var on = Block();
                Set(s, x, false);
                var after = Block(); all.Add(after);
                if (on.N > 0 && before.N > 0 && after.N > 0)
                {
                    res[x].F.Add(Math.Log(on.Fps) - (Math.Log(before.Fps) + Math.Log(after.Fps)) / 2);
                    res[x].L.Add(Math.Log(on.Low) - (Math.Log(before.Low) + Math.Log(after.Low)) / 2);
                    res[x].M.Add(on.Lat - (before.Lat + after.Lat) / 2);
                    pool[x].On.AddRange(on.Ft); pool[x].Off.AddRange(before.Ft); pool[x].Off.AddRange(after.Ft);
                    oth[x].C.Add(on.Oth.Cpu / Math.Max(1, (before.Oth.Cpu + after.Oth.Cpu) / 2)); oth[x].G.Add(on.Oth.Gpu / Math.Max(1, (before.Oth.Gpu + after.Oth.Gpu) / 2));
                }
                before = after;
            }
        if (Own.Cost.Count > 0) { var c = Own.Cost.Order().ToList(); Console.WriteLine($"relevé d'AstraHub : {c[c.Count / 2]:0.0} ms en général, {c[(int)(c.Count * .95)]:0.0} ms au plus long, deux fois par seconde"); }
        if (View.Cost.Count > 0) { var c = View.Cost.Order().ToList(); Console.WriteLine($"écoute de la vue : {View.Sent} messages de souris lus, {View.Refused} perdus ; relevé {c[c.Count / 2]:0.00} ms en général, {c[(int)(c.Count * .95)]:0.0} ms au plus long, une fois par seconde"); }
        Console.WriteLine($"== {scene}, fond {back} : sans réglage {Mean(all.Select(x => x.Fps)):0.0} FPS, 1 % low {Mean(all.Select(x => x.Low)):0.0}, délai {Mean(all.Select(x => x.Lat)):0.00} ms, fond carte {Mean(all.Select(x => x.Oth.Gpu)) / take * 1000:0} images/s");
        foreach (var (k, v) in res)
            Console.WriteLine($"{k,-18} FPS {100 * Mean(v.F),5:+0.0;-0.0} % (±{200 * Err(v.F):0.0})  1 % bas {100 * (Pct(pool[k].On, .99) / Pct(pool[k].Off, .99) - 1),5:+0.0;-0.0} %  0,2 % bas {100 * (Pct(pool[k].On, .998) / Pct(pool[k].Off, .998) - 1),5:+0.0;-0.0} %  délai {Mean(v.M),5:+0.00;-0.00} ms (±{2 * Err(v.M):0.00})  fond : cpu x{Mean(oth[k].C):0.00}, carte x{Mean(oth[k].G):0.00}  [{classes[k]}]{(refused.Contains(k) ? " REFUSÉ" : "")}");
    }

    // ───────────── Plan d'alimentation Super Boost, le seul essai qui change un réglage du PC ─────────────
    static void* Slot(IntPtr o, int i) => (*(void***)o)[i];
    static void Drop(IntPtr o) { if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(o, 1))(o); }

    /// <summary>Tout ce que le pilote AMD laisse régler, relu avant et après (lecture seule) : rien ne doit bouger.</summary>
    static string Tuning()
    {
        var text = new StringBuilder($"plan {PowerPlan.GetActive()} « {(PowerPlan.GetActive() is Guid g ? PowerPlan.Name(g) : "?")} » sur {PowerPlan.List().Count} plans");
        foreach (var c in Amd.ReadPowerLimits()) text.Append($" · {c.Target} : puissance {c.Value} % (de {c.Min} à {c.Max})");
        var system = (IntPtr)typeof(Amd).GetField("_system", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        if (system == IntPtr.Zero) return text + " · pilote AMD absent";
        IntPtr tuning = IntPtr.Zero, list = IntPtr.Zero;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(system, 8))(system, &tuning);
        foreach (var (get, name, slots) in new[] { (14, "IADLXManualGraphicsTuning2", new[] { ("fréquence min", 4), ("fréquence max", 7), ("tension", 10) }), (15, "IADLXManualVRAMTuning2", new[] { ("mémoire", 8) }) })
        {
            var gpu = FirstCard(system, out list);
            IntPtr raw = IntPtr.Zero, two = IntPtr.Zero;
            if (gpu != IntPtr.Zero && ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(tuning, get))(tuning, gpu, &raw) == 0 && raw != IntPtr.Zero)
                fixed (char* iid = name) ((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)Slot(raw, 2))(raw, iid, &two);
            foreach (var (label, slot) in slots)
            {
                int v = 0;
                text.Append(two != IntPtr.Zero && ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(two, slot))(two, &v) == 0 ? $" · {label} {v}" : $" · {label} illisible");
            }
            Drop(two); Drop(raw); Drop(gpu); Drop(list);
        }
        Drop(tuning);
        return text.ToString();
    }

    static IntPtr FirstCard(IntPtr system, out IntPtr list)
    {
        IntPtr all = IntPtr.Zero, gpu = IntPtr.Zero;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(system, Constant("SysGetGpus")))(system, &all);
        list = all;
        uint n = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(all, Constant("ListSize")))(all);
        for (uint i = 0; i < n; i++)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(all, Constant("ListAt")))(all, i, &gpu);
            int type = 0;
            ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(gpu, Constant("GpuType")))(gpu, &type);
            if (type != 1) return gpu;
            Drop(gpu); gpu = IntPtr.Zero;
        }
        return gpu;
    }
    static int Constant(string name) => (int)typeof(Amd).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!;

    static int Plan(string scene, string back, double perMs, int pairs, string journal)
    {
        if (File.Exists(journal)) { Console.WriteLine("Un journal existe déjà : « rendre » d'abord."); return 1; }
        if (Process.GetProcessesByName("AstraHub").Length > 0) { Console.WriteLine("AstraHub est ouvert : mesure non lancée."); return 1; }
        string before = Tuning();
        Console.WriteLine("avant : " + before);
        var o = App.Settings.Boost;
        o.Adaptive = true; o.GameFocus = o.BackgroundEco = o.PowerPlan = o.StandbyPurge = false;
        var service = new BoostService(journal);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; service.Restore(); };
        try
        {
            service.Apply();
            App.GameBoost.Stop("boost");   // aucune surveillance : le banc pose et retire lui-même
            if (!service.IsActive) { Console.WriteLine("Service refusé : " + service.ResultText); return 1; }
            using var s = new Stage(scene, back, perMs);
            Thread.Sleep(10000);
            var blocks = new List<(bool On, double Fps, double Low, double Lat, double Watts, double Clock, double Hot, double Volt)>();
            for (int i = 0; i <= pairs * 2; i++)
            {
                bool on = i % 2 == 1;
                if (!service.TrialPlan(on)) { Console.WriteLine($"Bloc {i} : réglage {(on ? "refusé" : "non rendu")}."); return 1; }
                Thread.Sleep(2000);
                s.Skip();
                var seen = new List<GpuReading>();
                for (int t = 0; t < 3; t++)
                {
                    Thread.Sleep(2000);
                    if (Amd.ReadCards().FirstOrDefault(c => !c.Integrated) is { } r) seen.Add(r);
                }
                var m = s.Take();
                if (!s.Alive || RealGame()) return 1;
                double Avg(Func<GpuReading, double?> f) => seen.Select(f).OfType<double>().DefaultIfEmpty(0).Average();
                blocks.Add((on, m.Fps, m.Low, m.Lat, Avg(r => r.Watts), Avg(r => r.Clock), Avg(r => r.Hotspot), Avg(r => r.Millivolts)));
                if (seen.Any(r => r.Hotspot >= 100)) { Console.WriteLine($"ARRET : point chaud à {seen.Max(r => r.Hotspot):0} °C."); break; }
            }
            List<double> Gap(Func<(bool On, double Fps, double Low, double Lat, double Watts, double Clock, double Hot, double Volt), double> f, bool on) =>
                Enumerable.Range(1, Math.Max(0, blocks.Count - 2)).Where(i => blocks[i].On == on).Select(i => f(blocks[i]) - (f(blocks[i - 1]) + f(blocks[i + 1])) / 2).ToList();
            var fps = Gap(b => Math.Log(b.Fps), true);
            if (fps.Count < 2) { Console.WriteLine("Trop peu de blocs."); return 1; }
            var low = Gap(b => Math.Log(b.Low), true); var lat = Gap(b => b.Lat, true);
            Console.WriteLine($"== plan, {scene}, fond {back} : FPS {100 * Mean(fps):+0.0;-0.0} % (±{200 * Err(fps):0.0}) · 1 % low {100 * Mean(low):+0.0;-0.0} % (±{200 * Err(low):0.0}) · délai {Mean(lat):+0.00;-0.00} ms (±{2 * Err(lat):0.00}) · {fps.Count} comparaisons");
            foreach (bool on in new[] { false, true })
            {
                var g = blocks.Where(b => b.On == on).ToList();
                Console.WriteLine($"   {(on ? "avec" : "sans")} : {g.Average(b => b.Fps):0.0} FPS, 1 % low {g.Average(b => b.Low):0.0}, {g.Average(b => b.Lat):0.00} ms, {g.Average(b => b.Watts):0} W, {g.Average(b => b.Clock):0} MHz, {g.Average(b => b.Volt):0} mV, point chaud {g.Average(b => b.Hot):0} °C");
            }
            return 0;
        }
        finally
        {
            if (service.NeedsRestore) service.Restore();
            string after = Tuning();
            Console.WriteLine("après : " + after);
            Console.WriteLine(after == before && !service.NeedsRestore && !File.Exists(journal) ? "Tout est revenu comme avant." : "À VÉRIFIER : l'état diffère, ou le journal existe encore.");
        }
    }

    static int GiveBack(string journal)
    {
        var service = new BoostService(journal);
        if (!service.RecoverIfNeeded()) { Console.WriteLine("Rien à rendre. " + Tuning()); return 0; }
        for (int i = 0; i < 200 && service.Status == BoostStatus.Restoring; i++) Thread.Sleep(100);
        Console.WriteLine(string.Join(" | ", service.LastReport) + " · " + Tuning());
        return service.NeedsRestore ? 1 : 0;
    }

    [DllImport("ntdll.dll")] static extern int NtSetTimerResolution(uint desired, bool set, out uint current);

    /// <summary>Un autre programme (comme AstraHub) demande 0,5 ms : le jeu en profite-t-il ?</summary>
    static void Timers()
    {
        object? global = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", null);
        Console.WriteLine($"Demandes globales autorisées dans Windows : {(global is 1 ? "oui" : "non")}");
        foreach (var (own, name) in new[] { (0, "jeu qui ne demande rien"), (10000, "jeu qui demande 1 ms"), (5000, "jeu qui demande 0,5 ms") })
            foreach (bool astra in new[] { false, true, false, true })
            {
                if (astra) NtSetTimerResolution(5000, true, out _);
                using var p = Stage.Child("attente", own.ToString());
                string text = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit();
                if (astra) NtSetTimerResolution(5000, false, out _);
                Console.WriteLine($"{name,-26} {(astra ? "avec" : "sans")} Latency : {text}");
            }
    }

    static void Wait(int own)
    {
        // Windows 11 ignore la demande d'un programme sans fenêtre : le faux jeu réclame ici le traitement d'un jeu au premier plan.
        var front = new Native.PROCESS_POWER_THROTTLING_STATE { Version = 1, ControlMask = 4 /* IGNORE_TIMER_RESOLUTION */, StateMask = 0 };
        Native.SetProcessInformation(Process.GetCurrentProcess().Handle, Native.ProcessPowerThrottling, ref front, Marshal.SizeOf(front));
        if (own > 0) NtSetTimerResolution((uint)own, true, out _);
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        var all = new List<double>();
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 1000)
        {
            long t = Stopwatch.GetTimestamp();
            Thread.Sleep(1);
            all.Add((Stopwatch.GetTimestamp() - t) * Tick);
        }
        all.Sort();
        Console.WriteLine($"{all.Average():0.00} ms en moyenne, {all[(int)(all.Count * .99)]:0.00} ms au pire (1 %)");
    }

    /// <summary>Le jeu laissé tranquille : ce que le moteur d'essais doit savoir ne pas prendre pour un gain.</summary>
    static void Noise(string scene, string back, double perMs, int seconds, string file)
    {
        using var s = new Stage(scene, back, perMs);
        Thread.Sleep(4000);
        s.Skip();
        var clock = Stopwatch.StartNew();
        using var output = new StreamWriter(file);
        for (int t = 1; t <= seconds; t++)
        {
            Thread.Sleep(Math.Max(0, (int)(t * 1000 - clock.ElapsedMilliseconds)));
            if (!s.Alive || RealGame()) return;
            var m = s.Take();
            output.WriteLine($"{m.Fps:0.000} {m.Low:0.000}");
        }
        var r = Amd.ReadCards().FirstOrDefault(c => !c.Integrated);
        Console.WriteLine($"== bruit, {scene}, fond {back} : {seconds} relevés · {1000 / s.Last.DefaultIfEmpty(0).Average():0} FPS · {r?.Watts:0} W, {r?.Clock} MHz, point chaud {r?.Hotspot:0} °C");
    }

    // ───────────── Le vrai moteur d'essais, en boucle fermée ─────────────
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    static void Engine(string scene, string back, double perMs, int max, string setting)
    {
        using var s = new Stage(scene, back, perMs);
        Thread.Sleep(4000);
        var trial = new AdaptiveTrial([BoostAction.Plan]);   // le plan de Windows reste intact : c'est « setting » qui est posé à sa place
        var on = new HashSet<BoostAction>(); int seen = 0;
        GetSystemTimes(out long i0, out long k0, out long u0);
        s.Skip();
        var clock = Stopwatch.StartNew(); double first = 0; var free = new List<double>(); var kept = new List<double>();
        for (int t = 1; t <= max && !trial.Finished; t++)
        {
            Thread.Sleep(Math.Max(0, (int)(t * 1000 - clock.ElapsedMilliseconds)));
            if (!s.Alive || RealGame()) return;
            var m = s.Take();
            GetSystemTimes(out long i1, out long k1, out long u1);
            double cpu = 100 * (1 - (double)(i1 - i0) / Math.Max(1, k1 - k0 + u1 - u0)); (i0, k0, u0) = (i1, k1, u1);
            trial.Observe(new(m.Fps, Math.Min(m.Low, m.Fps), Math.Clamp(cpu, 0, 100), scene == "carte" ? 99 : scene == "processeur" ? 35 : 80));
            if (t <= 8) free.Add(m.Fps);
            var want = trial.Desired.ToHashSet();
            foreach (var x in on.Except(want).ToList()) { Set(s, setting, false); on.Remove(x); }
            foreach (var x in want.Except(on).ToList()) { if (!Set(s, setting, true)) Console.WriteLine($"{t} s : {setting} refusé"); on.Add(x); }
            foreach (var e in trial.Decided.Skip(seen)) Console.WriteLine($"{t,4} s : {setting} {(e.Answer == AdaptiveTrial.Answer.Kept ? "GARDÉ" : "écarté")} {AdaptiveTrial.Percent(e)} après {e.Fps.Count} comparaisons");
            seen = trial.Decided.Count;
            first = m.Fps;
        }
        Console.WriteLine($"== moteur, {scene}, fond {back}, réglage {setting} : {trial.Diagnosis} · {(trial.Finished ? "tranché" : "pas tranché")} · {free.DefaultIfEmpty(0).Average():0} FPS au départ, {clock.Elapsed.TotalSeconds:0} s d'essais");
    }
}
