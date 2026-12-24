using System.Runtime.InteropServices;
using AstraHub.Services;
using static AstraHub.Core.Com;

namespace AstraHub.Core;

/// <summary>
/// Suit les images qui arrivent à l'écran, avec la copie d'écran de Windows (Desktop Duplication, celle des logiciels de
/// capture) : l'heure de chacune, et ce qui a changé depuis la précédente. Rien n'est lu ni écrit dans le jeu. L'écran est
/// suivi sans son quart du haut ni son quart de gauche (viseur, arme et munitions sont dans le reste), réduit à une soixantaine
/// de pavés de large, en mémoire vive : aucune image n'est enregistrée.
/// Les images inventées par le jeu (FSR, XeSS) sont vues comme les autres ; celles du pilote (AFMF) ne passent pas par Windows.
/// </summary>
internal sealed unsafe class ScreenWatch : IDisposable
{
    /// <summary>Réduction par la carte graphique (3 fois par deux), puis moyenne de pavés de 4 × 4 : 32 pixels d'écran de côté.</summary>
    private const int Level = 3, Block = 4, Ring = 4;

    private IntPtr _device, _context, _duplication, _small, _smallView;
    private readonly IntPtr[] _staging = new IntPtr[Ring];
    private readonly (long Time, int Merged)[] _waiting = new (long, int)[Ring];
    private int _first, _pending;
    private int _left, _topEdge, _width, _height, _cellsX, _cellsY;
    private ushort[] _now = [], _before = [];
    private bool _known;
    private Thread? _thread;
    private volatile bool _closing;

    /// <summary>Raison de l'arrêt, vide tant que tout va bien.</summary>
    public string Error { get; private set; } = "";
    /// <summary>Image suivie (appelé depuis le fil de la capture).</summary>
    public event Action<ClickLatency.Shot>? Seen;

    /// <param name="device">Écran à suivre (\\.\DISPLAY1).</param>
    public ScreenWatch(string device)
    {
        try { Open(device); }
        catch (Exception e) { Error = Explain(e.HResult); Close(); }
    }

    private static string Explain(int code) => (uint)code switch
    {
        0x80070005 => "Windows refuse la capture de cet écran en ce moment (écran verrouillé ou contenu protégé)",
        0x887A0004 => "ce pilote graphique ne permet pas la capture de l'écran",
        0x887A0022 => "trop de logiciels capturent déjà cet écran",
        0x887A0026 => "l'affichage a changé (définition, HDR ou plein écran)",
        _ => $"capture de l'écran impossible (0x{(uint)code:X8})",
    };

    private void Open(string device)
    {
        Guid factoryId = new("770aae78-f26f-4dba-a829-253c83d1b387"), output1 = new("00cddea8-939b-4b83-a340-a685226666cc"), dxgiId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        Check(CreateDXGIFactory1(ref factoryId, out IntPtr factory));
        IntPtr adapter = IntPtr.Zero, output = IntPtr.Zero;
        try
        {
            byte* desc = stackalloc byte[96];
            for (uint a = 0; output == IntPtr.Zero && ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Method(factory, 7))(factory, a, &adapter) >= 0; a++)
            {
                IntPtr candidate;
                for (uint o = 0; ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Method(adapter, 7))(adapter, o, &candidate) >= 0; o++)
                {
                    if (((delegate* unmanaged<IntPtr, byte*, int>)Method(candidate, 7))(candidate, desc) >= 0
                        && new string((char*)desc, 0, 32).Split('\0')[0].Equals(device, StringComparison.OrdinalIgnoreCase)) { output = candidate; break; }
                    Release(ref candidate);
                }
                if (output == IntPtr.Zero) Release(ref adapter);
            }
            if (output == IntPtr.Zero) { Error = "écran introuvable"; return; }

            Check(D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0, null, 0, 7, out _device, out _, out _context));
            IntPtr dxgi, one;
            if (((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Method(_device, 0))(_device, &dxgiId, &dxgi) >= 0)
            {
                // Copie minuscule, mais à faire passer devant les images d'un jeu qui sature la carte : sinon des images seraient sautées.
                ((delegate* unmanaged<IntPtr, int, int>)Method(dxgi, 10))(dxgi, 7);
                Release(ref dxgi);
            }
            Check(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Method(output, 0))(output, &output1, &one));
            IntPtr made = IntPtr.Zero;
            int hr = ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)Method(one, 22))(one, _device, &made);
            Release(ref one);
            Check(hr);
            _duplication = made;
            uint* mode = stackalloc uint[9];
            ((delegate* unmanaged<IntPtr, uint*, void>)Method(_duplication, 7))(_duplication, mode);
            Prepare((int)mode[0], (int)mode[1]);
        }
        finally { Release(ref output); Release(ref adapter); Release(ref factory); }
    }

    private void Prepare(int screenWidth, int screenHeight)
    {
        (_width, _height) = (screenWidth * 3 / 4 & ~31, screenHeight * 3 / 4 & ~31);
        (_left, _topEdge) = (screenWidth - _width, screenHeight - _height);
        (_cellsX, _cellsY) = ((_width >> Level) / Block, (_height >> Level) / Block);
        _now = new ushort[_cellsX * _cellsY * 3];
        _before = new ushort[_now.Length];
        _small = Texture(_width, _height, 0, 0, 8 | 0x20 /*SHADER_RESOURCE | RENDER_TARGET*/, 0, 1 /*GENERATE_MIPS*/);
        IntPtr view;
        Check(((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 7))(_device, _small, null, &view));
        _smallView = view;
        for (int i = 0; i < Ring; i++) _staging[i] = Texture(_width >> Level, _height >> Level, 1, 3 /*STAGING*/, 0, 0x20000 /*READ*/, 0);
    }

    private IntPtr Texture(int width, int height, uint levels, uint usage, uint bind, uint access, uint misc)
    {
        uint* desc = stackalloc uint[11] { (uint)width, (uint)height, levels, 1, 87 /*B8G8R8A8*/, 1, 0, usage, bind, access, misc };
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, uint*, void*, IntPtr*, int>)Method(_device, 5))(_device, desc, null, &made));
        return made;
    }

    public void Start()
    {
        if (Error.Length > 0 || _thread != null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Du clic à l'écran", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    private void Loop()
    {
        try
        {
            FrameInfo info;
            while (!_closing)
            {
                IntPtr image = IntPtr.Zero;
                int hr = ((delegate* unmanaged<IntPtr, uint, FrameInfo*, IntPtr*, int>)Method(_duplication, 8))(_duplication, _pending > 0 ? 2u : 50u, &info, &image);
                if ((uint)hr == 0x887A0027 /*WAIT_TIMEOUT*/) { Drain(false); continue; }
                Check(hr);
                try { if (info.LastPresentTime != 0) Copy(image, info.LastPresentTime, (int)Math.Max(1, info.AccumulatedFrames)); }   // 0 : seul le pointeur de la souris a bougé
                finally
                {
                    Release(ref image);
                    ((delegate* unmanaged<IntPtr, int>)Method(_duplication, 14))(_duplication);
                }
                Drain(_pending == Ring);
            }
        }
        catch (Exception e) { if (!_closing) Error = Explain(e.HResult); }
    }

    /// <summary>Partie suivie de l'image, réduite par la carte graphique, puis demandée en lecture ; le jeu n'attend jamais.</summary>
    private void Copy(IntPtr image, long time, int merged)
    {
        Guid textureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        IntPtr texture;
        Check(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Method(image, 0))(image, &textureId, &texture));
        try { Reduce(texture, _left, _topEdge, time, merged); }
        finally { Release(ref texture); }
    }

    private void Reduce(IntPtr texture, int left, int top, long time, int merged)
    {
        uint* box = stackalloc uint[6] { (uint)left, (uint)top, 0, (uint)(left + _width), (uint)(top + _height), 1 };
        var copy = (delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, uint*, void>)Method(_context, 46);
        copy(_context, _small, 0, 0, 0, 0, texture, 0, box);
        ((delegate* unmanaged<IntPtr, IntPtr, void>)Method(_context, 54))(_context, _smallView);
        int slot = (_first + _pending) % Ring;
        copy(_context, _staging[slot], 0, 0, 0, 0, _small, Level, null);
        ((delegate* unmanaged<IntPtr, void>)Method(_context, 111))(_context);   // Flush
        _waiting[slot] = (time, merged);
        _pending++;
    }

    /// <summary>Lit les images déjà prêtes ; <paramref name="wait"/> : attend la plus ancienne s'il n'y a plus de place.</summary>
    private void Drain(bool wait)
    {
        Mapped map;
        while (_pending > 0)
        {
            IntPtr staging = _staging[_first];
            int hr = ((delegate* unmanaged<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Method(_context, 14))(_context, staging, 0, 1 /*READ*/, wait ? 0 : 0x100000u, &map);
            if ((uint)hr == 0x887A000A /*WAS_STILL_DRAWING*/) return;
            Check(hr);
            Read((byte*)map.Data, (int)map.RowPitch);
            ((delegate* unmanaged<IntPtr, IntPtr, uint, void>)Method(_context, 15))(_context, staging, 0);
            var (time, merged) = _waiting[_first];
            _first = (_first + 1) % Ring;
            _pending--;
            wait = false;
            if (_known)
            {
                var cells = new byte[_cellsX * _cellsY];
                ClickLatency.Diff(_now, _before, Block * Block, cells);
                Seen?.Invoke(new(time, cells, merged));
            }
            _known = true;
            (_now, _before) = (_before, _now);
        }
    }

    private void Read(byte* pixels, int pitch)
    {
        for (int cy = 0, at = 0; cy < _cellsY; cy++)
            for (int cx = 0; cx < _cellsX; cx++, at += 3)
            {
                int b = 0, g = 0, r = 0;
                for (int y = 0; y < Block; y++)
                {
                    byte* p = pixels + (cy * Block + y) * pitch + cx * Block * 4;
                    for (int x = 0; x < Block; x++, p += 4) { b += p[0]; g += p[1]; r += p[2]; }
                }
                (_now[at], _now[at + 1], _now[at + 2]) = ((ushort)b, (ushort)g, (ushort)r);
            }
    }

    public void Dispose()
    {
        _closing = true;
        if (_thread != null && !_thread.Join(2000)) return;   // la capture ne rend pas la main : rien n'est libéré sous ses pieds
        Close();
    }

    private void Close()
    {
        Release(ref _duplication);
        for (int i = 0; i < Ring; i++) Release(ref _staging[i]);
        Release(ref _smallView);
        Release(ref _small);
        Release(ref _context);
        Release(ref _device);
    }

    /// <summary>Contrôle sans écran : deux images fabriquées passent par la vraie carte graphique (réduction, lecture, comparaison).</summary>
    internal static List<ClickLatency.Shot> SelfCheck(int width, int height, int flash, byte light)
    {
        var watch = new ScreenWatch();
        var seen = new List<ClickLatency.Shot>();
        IntPtr screen = IntPtr.Zero;
        try
        {
            Check(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0, null, 0, 7, out watch._device, out _, out watch._context));
            watch.Prepare(width, height);
            watch.Seen += seen.Add;
            screen = watch.Texture(width, height, 1, 0, 8, 0, 0);
            byte[] pixels = new byte[width * height * 4];
            for (int i = 0; i < 4; i++)
            {
                if (i == 2)
                    for (int y = height / 2; y < height / 2 + flash; y++) pixels.AsSpan((y * width + width / 2) * 4, flash * 4).Fill(light);
                fixed (byte* p = pixels) ((delegate* unmanaged<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Method(watch._context, 48))(watch._context, screen, 0, null, p, (uint)width * 4, 0);
                watch.Reduce(screen, watch._left, watch._topEdge, i + 1, 1);
                watch.Drain(true);
            }
            return seen;
        }
        finally { Release(ref screen); watch.Close(); }
    }

    private ScreenWatch() { }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameInfo
    {
        public long LastPresentTime, LastMouseUpdateTime;
        public uint AccumulatedFrames;
        public int RectsCoalesced, ProtectedContentMaskedOut, PointerX, PointerY, PointerVisible;
        public uint TotalMetadataBufferSize, PointerShapeBufferSize;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, int* levels, uint count, uint sdk, out IntPtr device, out int level, out IntPtr context);
}
