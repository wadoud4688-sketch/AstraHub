using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using static AstraHub.Core.Com;

namespace AstraHub.Core;

/// <summary>
/// Fond animé du mode canapé, dessiné en Direct3D 11 (livré avec Windows) dans ses propres fenêtres, juste derrière celles du
/// mode canapé qui deviennent transparentes à cet endroit. Il a son fil et sa cadence : dans la même fenêtre que la boîte 3D,
/// WPF devait tout repeindre à chaque image et tombait de 280 à 140 images par seconde (mesuré).
/// Deux fenêtres jointives, comme le mode canapé : une seule, grande comme l'écran, peut être prise pour un jeu par le pilote.
/// </summary>
internal sealed unsafe class SceneWindow : IDisposable
{
    /// <summary>Durée de l'arrivée dans un menu.</summary>
    private const double ArrivalSeconds = 1.7;

    private sealed class Part { public IntPtr Window, Chain, Target; public int Y, Width, Height, DrawnWidth, DrawnHeight; }

    private readonly Part[] _parts = { new(), new() };
    private readonly ManualResetEvent _go = new(false);
    private readonly Action _ready, _failed, _ended;
    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _closing, _dead;
    private bool _half, _shown;
    private string? _wanted;
    private int _screenWidth, _screenHeight, _placed, _rate = 60;

    /// <param name="ready">Première image d'une scène affichée (appelé depuis le fil du rendu).</param>
    /// <param name="failed">La carte graphique ne peut pas dessiner la scène (appelé depuis le fil du rendu).</param>
    /// <param name="ended">Le démarrage d'une console est fini ; sa dernière image reste affichée (appelé depuis le fil du rendu).</param>
    public SceneWindow(Action ready, Action failed, Action ended)
    {
        (_ready, _failed, _ended) = (ready, failed, ended);
        IntPtr instance = GetModuleHandle(null);
        fixed (char* name = ClassName)
        {
            var c = new WndClass { Procedure = GetProcAddress(GetModuleHandle("user32.dll"), "DefWindowProcW"), Instance = instance, Background = GetStockObject(4 /*BLACK_BRUSH*/), Name = name };
            RegisterClass(ref c);   // déjà connue après la première ouverture : sans conséquence
        }
        // Chacune appartient à la précédente, et le mode canapé à la dernière : Windows les garde dans cet ordre, du fond vers l'avant.
        IntPtr below = IntPtr.Zero;
        foreach (var part in _parts)
            below = part.Window = CreateWindowEx(0x08000000 | 0x00000080 /*NOACTIVATE | TOOLWINDOW*/, ClassName, "AstraHub", 0x80000000 /*POPUP*/, 0, 0, 1, 1, below, IntPtr.Zero, instance, IntPtr.Zero);
    }

    private const string ClassName = "AstraHubScene";

    /// <summary>Fenêtre à donner comme propriétaire à celle du mode canapé.</summary>
    public IntPtr Handle => _parts[^1].Window;

    /// <summary>
    /// Rend une fenêtre WPF transparente là où elle ne dessine rien (transparence de Windows, sans fenêtre « layered » lente).
    /// À réserver aux moments où un fond animé est derrière : elle ralentit le défilement (mesuré : 210 images par seconde au lieu de 270).
    /// </summary>
    public static bool SeeThrough(IntPtr window, bool on)
    {
        IntPtr nowhere = on ? CreateRectRgn(0, 0, -1, -1) : IntPtr.Zero;   // région vide : aucun flou, la transparence seule
        var blur = new BlurBehind { Flags = on ? 1u | 2u /*ENABLE | BLURREGION*/ : 1u, Enable = on ? 1 : 0, Region = nowhere };
        int hr = DwmEnableBlurBehindWindow(window, ref blur);
        if (on) DeleteObject(nowhere);
        return hr >= 0;
    }

    public void Place(System.Drawing.Rectangle screen, int cut, int rate)
    {
        lock (_gate)
        {
            _screenWidth = screen.Width;
            _screenHeight = screen.Height;
            _rate = rate;
            (_parts[0].Y, _parts[0].Height) = (0, cut);
            (_parts[1].Y, _parts[1].Height) = (cut, screen.Height - cut);
            foreach (var part in _parts) part.Width = screen.Width;
            _placed++;
        }
        foreach (var part in _parts) SetWindowPos(part.Window, IntPtr.Zero, screen.X, screen.Y + part.Y, part.Width, part.Height, 0x0004 | 0x0010);   // SWP_NOZORDER | SWP_NOACTIVATE
    }

    /// <summary>Affiche une scène (Assets/scenes). Faux si la carte graphique ne le permet pas.</summary>
    public bool Play(string scene)
    {
        if (_dead || _closing) return false;
        lock (_gate) _wanted = scene;
        Show(true);
        if (_thread == null)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Fond du mode canapé" };
            _thread.Start();
        }
        if (!_paused) _go.Set();   // sinon la scène démarrera quand le mode canapé reviendra au premier plan
        return true;
    }

    /// <summary>Fige ou relance la scène, sans la cacher.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (value) _go.Reset();
            else if (_wanted != null) _go.Set();
        }
    }
    private bool _paused;

    /// <summary>Retire la scène de l'écran.</summary>
    public void Stop()
    {
        lock (_gate) _wanted = null;
        _go.Reset();
        Show(false);
    }

    public void Show(bool visible)
    {
        visible &= _wanted != null;
        if (visible == _shown) return;
        _shown = visible;
        foreach (var part in _parts) ShowWindow(part.Window, visible ? 8 /*SHOWNA*/ : 0);
    }

    /// <summary>Carte graphique qui ne suit pas : la scène est calculée à la moitié de la définition, puis agrandie.</summary>
    public void Lighten() { lock (_gate) { if (_half) return; _half = true; _placed++; } }

    public void Dispose()
    {
        if (_closing) return;
        _closing = true;
        _go.Set();
        _thread?.Join(1000);
        for (int i = _parts.Length - 1; i >= 0; i--) DestroyWindow(_parts[i].Window);
    }

    // ───────────── Rendu ─────────────
    private IntPtr _factory, _device, _context, _vertex, _constants;
    private readonly Dictionary<string, IntPtr> _pixels = new(), _vertices = new();
    /// <summary>Scène en 3D en cours : elle prépare les images que la passe finale assemble.</summary>
    private Stage? _stage;
    private string? _staged;
    /// <summary>Valeurs données aux scènes : temps, arrivée, passage de la fenêtre à la scène (commun.hlsl).</summary>
    private const int Constants = 8;

    private void Run()
    {
        try
        {
            Open();
            var clock = Stopwatch.StartNew();
            string? scene = null;
            int placed = -1, frames = 0;
            bool over = false;
            double started = 0, since = 0;
            while (true)
            {
                if (!_go.WaitOne(0)) { _go.WaitOne(); since = clock.Elapsed.TotalSeconds; frames = 0; }
                if (_closing) return;
                string? wanted; int width, height, rate, now; bool half;
                lock (_gate) (wanted, width, height, rate, now, half) = (_wanted, _screenWidth, _screenHeight, _rate, _placed, _half);
                if (wanted == null) { Thread.Sleep(5); continue; }
                if (now != placed) { foreach (var part in _parts) Resize(part, half); placed = now; }
                double time = clock.Elapsed.TotalSeconds;
                bool first = scene == null || wanted != scene;
                if (scene == null || first)
                {
                    // L'allumage de la PS3 finit sur l'image de son menu : celui-ci la continue. Passé avant la fin, le menu arrive sans repartir du noir.
                    started = scene == "boot3" && wanted == "ps3" ? time - ArrivalSeconds * (over ? 1 : .35) : time;
                    scene = wanted;
                    since = time;
                    frames = 0;
                    over = false;
                }
                // La moitié d'un écran très rapide suffit à des mouvements lents (280 Hz : 140 images par seconde).
                int every = Math.Clamp((int)Math.Round(rate / 140.0), 1, 4);
                Draw(scene, time, Math.Min(1, (time - started) / ArrivalSeconds), width, height, half);
                Check(Present(_parts[0].Chain, 0));
                Check(Present(_parts[1].Chain, (uint)every));
                if (first) _ready();
                if (!over && _stage?.Finished == true) { over = true; _ended(); }
                if (++frames < 2.0 * rate / every) continue;
                double reached = frames / (clock.Elapsed.TotalSeconds - since);
                if (!half && reached < 0.7 * rate / every)
                {
                    Log.Info($"Mode canapé : fond animé allégé ({reached:0} images par seconde au lieu de {rate / every}).");
                    Lighten();
                }
                since = clock.Elapsed.TotalSeconds;
                frames = 0;
            }
        }
        catch (Exception ex)
        {
            _dead = true;
            Log.Error("Mode canapé : fond animé", ex);
            if (!_closing) _failed();
        }
        finally { Close(); }
    }

    private void Open()
    {
        Guid factory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0"), device1 = new("77db970f-6276-48ba-ba28-070143b4392c");
        Check(CreateDXGIFactory2(0, ref factory2, out _factory));
        IntPtr adapter = AdapterOf(MonitorFromWindow(_parts[0].Window, 2));
        int* levels = stackalloc int[] { 0xb000, 0xa100, 0xa000 };
        int hr = D3D11CreateDevice(adapter, adapter == IntPtr.Zero ? 1 : 0, IntPtr.Zero, 0, levels, 3, 7, out _device, out _, out _context);
        Release(ref adapter);
        Check(hr);
        IntPtr made, dxgi;
        if (((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Method(_device, 0))(_device, &device1, &dxgi) >= 0)
        {
            ((delegate* unmanaged<IntPtr, uint, int>)Method(dxgi, 12))(dxgi, 1);   // une image d'avance au plus
            Release(ref dxgi);
        }
        foreach (var part in _parts)
        {
            (part.DrawnWidth, part.DrawnHeight) = (Math.Max(1, part.Width), Math.Max(1, part.Height));
            var desc = new SwapChainDesc { Width = (uint)part.DrawnWidth, Height = (uint)part.DrawnHeight, Format = 87 /*B8G8R8A8*/, SampleCount = 1, Usage = 0x20, Buffers = 2, SwapEffect = 4 /*FLIP_DISCARD*/, Alpha = 3 /*IGNORE*/ };
            Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, SwapChainDesc*, void*, void*, IntPtr*, int>)Method(_factory, 15))(_factory, _device, part.Window, &desc, null, null, &made));
            part.Chain = made;
            ((delegate* unmanaged<IntPtr, IntPtr, uint, int>)Method(_factory, 8))(_factory, part.Window, 3);   // DXGI ne touche ni à Alt+Entrée ni aux fenêtres
        }
        _vertex = Vertex("plein");
        var buffer = new BufferDesc { Bytes = Constants * 4, Bind = 4 /*CONSTANT*/ };
        Check(((delegate* unmanaged<IntPtr, BufferDesc*, void*, IntPtr*, int>)Method(_device, 3))(_device, &buffer, null, &made));
        _constants = made;
    }

    /// <summary>Carte graphique qui pilote cet écran (un PC portable ou un écran virtuel peut en avoir plusieurs).</summary>
    private IntPtr AdapterOf(IntPtr monitor)
    {
        byte* desc = stackalloc byte[96];
        IntPtr adapter, output;
        for (uint a = 0; ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Method(_factory, 7))(_factory, a, &adapter) >= 0; a++)
        {
            for (uint o = 0; ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Method(adapter, 7))(adapter, o, &output) >= 0; o++)
            {
                int hr = ((delegate* unmanaged<IntPtr, byte*, int>)Method(output, 7))(output, desc);
                Release(ref output);
                if (hr >= 0 && *(IntPtr*)(desc + 88) == monitor) return adapter;
            }
            Release(ref adapter);
        }
        return IntPtr.Zero;
    }

    private IntPtr Pixel(string name) => Shader(_pixels, 15, name);
    private IntPtr Vertex(string name) => Shader(_vertices, 12, name);

    private IntPtr Shader(Dictionary<string, IntPtr> known, int method, string name)
    {
        if (known.TryGetValue(name, out var shader)) return shader;
        byte[] code = Asset(name);
        IntPtr made;
        fixed (byte* p = code) Check(((delegate* unmanaged<IntPtr, void*, nint, IntPtr, IntPtr*, int>)Method(_device, method))(_device, p, code.Length, IntPtr.Zero, &made));
        return known[name] = made;
    }

    private void Resize(Part part, bool half)
    {
        Release(ref part.Target);
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, 0, null, IntPtr.Zero);
        int by = half ? 2 : 1;
        (part.DrawnWidth, part.DrawnHeight) = (Math.Max(1, part.Width / by), Math.Max(1, part.Height / by));
        Check(((delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, int>)Method(part.Chain, 13))(part.Chain, 0, (uint)part.DrawnWidth, (uint)part.DrawnHeight, 0, 0));
    }

    private void Draw(string scene, double time, double arrival, int width, int height, bool half)
    {
        // Même règle que les Viewbox du mode canapé : scène 1920 x 1080 centrée, à la plus grande échelle qui tient.
        double scale = Math.Min(width / 1920.0, height / 1080.0), left = -(width / scale - 1920) / 2, top = -(height / scale - 1080) / 2;
        if (scene != _staged)
        {
            _stage?.Dispose();
            _stage = null;
            _stage = scene switch
            {
                "ps2" => new Ps2Stage(_device, _context, Vertex, Pixel),
                "ps3" => new Ps3Stage(_device, _context, Vertex, Pixel),
                "boot2" => new Ps2BootStage(_device, _context, Vertex, Pixel, Ps2Opening.Load() ?? throw new FileNotFoundException("BIOS PlayStation 2 retiré entre-temps")),
                "boot3" => new Ps3BootStage(_device, _context, Vertex, Pixel, Ps3Opening.Load() ?? throw new FileNotFoundException("Firmware PlayStation 3 retiré entre-temps")),
                _ => null
            };
            _staged = scene;
        }
        int wide = _parts[0].DrawnWidth, high = _parts[0].DrawnHeight + _parts[1].DrawnHeight;
        _stage?.Draw(wide, high, new((float)(width / scale / wide), (float)(height / scale / high), (float)left, (float)top));
        IntPtr pixel = Pixel(scene), constants = _constants;
        ((delegate* unmanaged<IntPtr, int, void>)Method(_context, 24))(_context, 4 /*TRIANGLELIST*/);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Method(_context, 11))(_context, _vertex, null, 0);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Method(_context, 9))(_context, pixel, null, 0);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 16))(_context, 0, 1, &constants);
        float* values = stackalloc float[Constants];
        float* viewport = stackalloc float[6];
        Guid texture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        foreach (var part in _parts)
        {
            if (part.Target == IntPtr.Zero)
            {
                IntPtr surface, made;
                Check(((delegate* unmanaged<IntPtr, uint, Guid*, IntPtr*, int>)Method(part.Chain, 9))(part.Chain, 0, &texture, &surface));
                int hr = ((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 9))(_device, surface, null, &made);
                Release(ref surface);
                Check(hr);
                part.Target = made;
            }
            values[0] = (float)time;
            values[1] = (float)arrival;
            values[2] = part == _parts[0] ? 0 : _parts[0].DrawnHeight;   // première ligne de cette fenêtre dans l'image entière
            values[3] = _stage?.Fade ?? 1;
            values[4] = (float)(part.Width / scale / part.DrawnWidth);
            values[5] = (float)(part.Height / scale / part.DrawnHeight);
            values[6] = (float)left;
            values[7] = (float)(part.Y / scale + top);
            ((delegate* unmanaged<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Method(_context, 48))(_context, constants, 0, null, values, 0, 0);
            (viewport[0], viewport[1], viewport[2], viewport[3], viewport[4], viewport[5]) = (0, 0, part.DrawnWidth, part.DrawnHeight, 0, 1);
            IntPtr target = part.Target;
            ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, 1, &target, IntPtr.Zero);
            ((delegate* unmanaged<IntPtr, uint, float*, void>)Method(_context, 44))(_context, 1, viewport);
            ((delegate* unmanaged<IntPtr, uint, uint, void>)Method(_context, 13))(_context, 3, 0);
        }
        _stage?.Done();
    }

    private static int Present(IntPtr chain, uint interval) => ((delegate* unmanaged<IntPtr, uint, uint, int>)Method(chain, 8))(chain, interval, 0);

    private void Close()
    {
        if (_context != IntPtr.Zero) ((delegate* unmanaged<IntPtr, void>)Method(_context, 110))(_context);   // ClearState
        _stage?.Dispose();
        _stage = null;
        foreach (var part in _parts) { Release(ref part.Target); Release(ref part.Chain); }
        foreach (var shader in _pixels.Values.Concat(_vertices.Values)) { var p = shader; Release(ref p); }
        _pixels.Clear();
        _vertices.Clear();
        Release(ref _constants);
        Release(ref _context);
        Release(ref _device);
        Release(ref _factory);
    }

    // ───────────── Outils ─────────────
    private static readonly Dictionary<string, byte[]> Assets = new();

    private static byte[] Asset(string name)
    {
        lock (Assets)
        {
            if (Assets.TryGetValue(name, out var code)) return code;
            using var from = System.Windows.Application.GetResourceStream(new Uri($"/AstraHub;component/Assets/scenes/{name}.cso", UriKind.Relative)).Stream;
            using var copy = new MemoryStream();
            from.CopyTo(copy);
            return Assets[name] = copy.ToArray();
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct WndClass { public uint Style; public IntPtr Procedure; public int ClassExtra, WindowExtra; public IntPtr Instance, Icon, Cursor, Background; public char* Menu, Name; }
    [StructLayout(LayoutKind.Sequential)] private struct BlurBehind { public uint Flags; public int Enable; public IntPtr Region; public int Maximized; }
    [StructLayout(LayoutKind.Sequential)] private struct SwapChainDesc { public uint Width, Height; public int Format, Stereo; public uint SampleCount, SampleQuality, Usage, Buffers; public int Scaling, SwapEffect, Alpha; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct BufferDesc { public uint Bytes; public int Usage; public uint Bind, Access, Misc, Stride; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int i);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll", EntryPoint = "RegisterClassW")] private static extern ushort RegisterClass(ref WndClass c);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint ex, string name, string title, uint style, int x, int y, int w, int h, IntPtr owner, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(IntPtr h, ref BlurBehind blur);
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory2(uint flags, ref Guid iid, out IntPtr factory);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, int* levels, uint count, uint sdk, out IntPtr device, out int level, out IntPtr context);
}
