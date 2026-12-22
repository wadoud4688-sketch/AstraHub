using System.Numerics;
using System.Runtime.InteropServices;
using static AstraHub.Core.Com;

namespace AstraHub.Core;

/// <summary>Une scène en 3D du fond du mode canapé, dessinée sur la carte graphique de <see cref="SceneWindow"/> avant la passe finale (Assets/scenes).</summary>
internal abstract unsafe class Stage : IDisposable
{
    private readonly IntPtr _device, _context;
    private readonly Func<string, IntPtr> _vertexShader, _pixelShader;
    private readonly List<IntPtr> _made = new();
    protected IntPtr ClampSampler, WrapSampler, OverBlend, AddBlend;
    private IntPtr _everySide;
    protected sealed class Surface { public IntPtr Texture, View, Target; public int Width, Height; }
    private readonly List<Surface> _surfaces = new();
    protected int Width, Height;

    protected Stage(IntPtr device, IntPtr context, Func<string, IntPtr> vertexShader, Func<string, IntPtr> pixelShader)
    {
        (_device, _context, _vertexShader, _pixelShader) = (device, context, vertexShader, pixelShader);
        ClampSampler = Sampler(3);
        WrapSampler = Sampler(1);
        OverBlend = Blend(5 /*SRC_ALPHA*/, 6 /*INV_SRC_ALPHA*/);
        AddBlend = Blend(2, 2);
        int* raster = stackalloc int[10] { 3 /*SOLID*/, 1 /*CULL_NONE*/, 0, 0, 0, 0, 0 /*sans découpe en profondeur*/, 0, 1 /*lissage, si l'image s'y prête*/, 0 };
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, void*, IntPtr*, int>)Method(_device, 22))(_device, raster, &made));
        _everySide = made;
    }

    /// <summary>Dessine la scène ; la passe finale la lit ensuite dans les textures laissées en place.</summary>
    /// <param name="toStage">Passage d'un pixel de l'image à la scène 1920 x 1080 : pixel * XY + ZW.</param>
    public void Draw(int width, int height, Vector4 toStage)
    {
        if (width != Width || height != Height) { (Width, Height) = (width, height); Resize(); }
        IntPtr* samplers = stackalloc IntPtr[2] { ClampSampler, WrapSampler };
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 10))(_context, 0, 2, samplers);
        ((delegate* unmanaged<IntPtr, IntPtr, void>)Method(_context, 43))(_context, _everySide);
        Paint(toStage);
        Mix(IntPtr.Zero);
        Topology(4);
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, 0, null, IntPtr.Zero);
        Leave();
    }

    /// <summary>À appeler après l'affichage : les images redeviennent disponibles pour le dessin suivant.</summary>
    public void Done() => Read(IntPtr.Zero, IntPtr.Zero);

    /// <summary>Scène qui a une fin (démarrage d'une console), et elle est passée.</summary>
    public virtual bool Finished => false;
    /// <summary>Clarté de l'image, donnée à la passe finale (Etat.w).</summary>
    public virtual float Fade => 1;

    protected abstract void Resize();
    protected abstract void Paint(Vector4 toStage);
    /// <summary>Donne à la passe finale les textures qu'elle lit.</summary>
    protected abstract void Leave();

    /// <summary>(Re)crée une image de travail.</summary>
    /// <param name="samples">Points par pixel (lissage des bords) ; l'image n'est alors pas lisible directement, voir <see cref="Resolve"/>.</param>
    protected void Make(Surface s, int width, int height, int format, int samples = 1, bool mips = false)
    {
        if (!_surfaces.Contains(s)) _surfaces.Add(s);
        Free(s);
        (s.Width, s.Height) = (Math.Max(1, width), Math.Max(1, height));
        var desc = new TextureDesc { Width = (uint)s.Width, Height = (uint)s.Height, Mips = mips ? 0u : 1, Array = 1, Format = format, Samples = (uint)samples, Bind = samples > 1 ? 0x20u : 0x28 /*SHADER_RESOURCE | RENDER_TARGET*/, Misc = mips ? 1u /*GENERATE_MIPS*/ : 0 };
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, TextureDesc*, void*, IntPtr*, int>)Method(_device, 5))(_device, &desc, null, &made));
        s.Texture = made;
        if (samples == 1)
        {
            Check(((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 7))(_device, s.Texture, null, &made));
            s.View = made;
        }
        Check(((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 9))(_device, s.Texture, null, &made));
        s.Target = made;
    }

    private static void Free(Surface s)
    {
        Release(ref s.Target);
        Release(ref s.View);
        Release(ref s.Texture);
    }

    /// <summary>Vrai si la carte graphique sait lisser les bords (4 points par pixel) dans ce format.</summary>
    protected bool CanSmooth(int format)
    {
        uint quality = 0;
        return ((delegate* unmanaged<IntPtr, int, uint, uint*, int>)Method(_device, 30))(_device, format, 4, &quality) >= 0 && quality > 0;
    }

    /// <summary>Réunit les points d'une image lissée, puis calcule ses réductions successives.</summary>
    protected void Resolve(Surface from, Surface to, int format)
    {
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, 0, null, IntPtr.Zero);
        ((delegate* unmanaged<IntPtr, IntPtr, uint, IntPtr, uint, int, void>)Method(_context, 57))(_context, to.Texture, 0, from.Texture, 0, format);
        Reduce(to);
    }

    protected void Reduce(Surface s) => ((delegate* unmanaged<IntPtr, IntPtr, void>)Method(_context, 54))(_context, s.View);

    /// <summary>Recopie une image dans une autre, de même taille et de même format.</summary>
    protected void Copy(Surface from, Surface to)
    {
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, 0, null, IntPtr.Zero);
        Read(IntPtr.Zero);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)Method(_context, 47))(_context, to.Texture, from.Texture);
    }

    protected void Onto(params ReadOnlySpan<Surface> surfaces)
    {
        Read(IntPtr.Zero);   // une image ne peut pas être lue et dessinée à la fois
        IntPtr* targets = stackalloc IntPtr[3];
        for (int i = 0; i < surfaces.Length; i++) targets[i] = surfaces[i].Target;
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, (uint)surfaces.Length, targets, IntPtr.Zero);
        float* viewport = stackalloc float[6] { 0, 0, surfaces[0].Width, surfaces[0].Height, 0, 1 };
        ((delegate* unmanaged<IntPtr, uint, float*, void>)Method(_context, 44))(_context, 1, viewport);
    }

    protected void Clear(Surface s)
    {
        float* black = stackalloc float[4] { 0, 0, 0, 1 };
        ((delegate* unmanaged<IntPtr, IntPtr, float*, void>)Method(_context, 50))(_context, s.Target, black);
    }

    protected void Read(params ReadOnlySpan<IntPtr> views)
    {
        fixed (IntPtr* p = views) ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 8))(_context, 0, (uint)views.Length, p);
    }

    protected void Shaders(string vertex, string pixel)
    {
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Method(_context, 11))(_context, _vertexShader(vertex), null, 0);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Method(_context, 9))(_context, _pixelShader(pixel), null, 0);
    }

    protected void Mix(IntPtr blend) => ((delegate* unmanaged<IntPtr, IntPtr, float*, uint, void>)Method(_context, 35))(_context, blend, null, 0xFFFFFFFF);
    protected void Topology(int kind) => ((delegate* unmanaged<IntPtr, int, void>)Method(_context, 24))(_context, kind);
    protected void Paint(int vertices) { if (vertices > 0) ((delegate* unmanaged<IntPtr, uint, uint, void>)Method(_context, 13))(_context, (uint)vertices, 0); }
    protected void Paint(int vertices, int times) => ((delegate* unmanaged<IntPtr, uint, uint, uint, uint, void>)Method(_context, 21))(_context, (uint)vertices, (uint)times, 0, 0);

    protected void Start(uint x, uint y = 0)
    {
        uint* values = stackalloc uint[4] { x, y, 0, 0 };
        ((delegate* unmanaged<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Method(_context, 48))(_context, _start, 0, null, values, 0, 0);
    }

    /// <summary>Donne aux scènes leurs constantes, à partir de b1 ; <see cref="Start"/> remplit celles qui suivent.</summary>
    protected void Constants(params ReadOnlySpan<IntPtr> buffers)
    {
        IntPtr* all = stackalloc IntPtr[buffers.Length + 1];
        for (int i = 0; i < buffers.Length; i++) all[i] = buffers[i];
        if (_start == IntPtr.Zero) _start = Buffer(4);
        all[buffers.Length] = _start;
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 7))(_context, 1, (uint)buffers.Length + 1, all);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 16))(_context, 1, (uint)buffers.Length + 1, all);
    }
    private IntPtr _start;

    protected void Update(IntPtr buffer, float[] values)
    {
        fixed (float* p = values) ((delegate* unmanaged<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Method(_context, 48))(_context, buffer, 0, null, p, 0, 0);
    }

    protected IntPtr Buffer(int floats)
    {
        uint* desc = stackalloc uint[6] { (uint)floats * 4, 0, 4 /*CONSTANT*/, 0, 0, 0 };
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, void*, void*, IntPtr*, int>)Method(_device, 3))(_device, desc, null, &made));
        _made.Add(made);
        return made;
    }

    private IntPtr Sampler(int address)
    {
        var desc = new SamplerDesc { Filter = 0x15 /*MIN_MAG_MIP_LINEAR*/, U = address, V = address, W = address, Anisotropy = 1, Compare = 1, MaxLod = float.MaxValue };
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, SamplerDesc*, IntPtr*, int>)Method(_device, 23))(_device, &desc, &made));
        _made.Add(made);
        return made;
    }

    private IntPtr Blend(int source, int destination)
    {
        // Deux entiers, puis 8 cibles de 8 entiers ; la première vaut pour toutes.
        int* desc = stackalloc int[2 + 8 * 8];
        new Span<int>(desc, 66).Clear();
        (desc[2], desc[3], desc[4], desc[5], desc[6], desc[7], desc[8], desc[9]) = (1, source, destination, 1 /*ADD*/, 1 /*ZERO*/, 2 /*ONE*/, 1, 0x0F);
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, void*, IntPtr*, int>)Method(_device, 20))(_device, desc, &made));
        _made.Add(made);
        return made;
    }

    /// <summary>Texture carrée, avec ses réductions successives (sans elles, le fond du tunnel scintille).</summary>
    protected IntPtr Picture(byte[] pixels)
    {
        int size = (int)Math.Sqrt(pixels.Length / 4), levels = (int)Math.Log2(size) + 1;
        var data = new SubresourceData[levels];
        var pins = new GCHandle[levels];
        IntPtr texture = IntPtr.Zero, view;
        try
        {
            for (int l = 0, s = size; l < levels; l++, s /= 2)
            {
                pins[l] = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                data[l] = new SubresourceData { Data = pins[l].AddrOfPinnedObject(), Pitch = (uint)s * 4 };
                if (s == 1) break;
                var half = new byte[s * s];
                for (int y = 0; y < s / 2; y++)
                    for (int x = 0; x < s / 2; x++)
                        for (int c = 0; c < 4; c++)
                        {
                            int at = (y * 2 * s + x * 2) * 4 + c;
                            half[(y * s / 2 + x) * 4 + c] = (byte)((pixels[at] + pixels[at + 4] + pixels[at + s * 4] + pixels[at + s * 4 + 4] + 2) / 4);
                        }
                pixels = half;
            }
            var desc = new TextureDesc { Width = (uint)size, Height = (uint)size, Mips = (uint)levels, Array = 1, Format = 28 /*R8G8B8A8*/, Samples = 1, Usage = 1 /*IMMUTABLE*/, Bind = 8 };
            fixed (SubresourceData* d = data) Check(((delegate* unmanaged<IntPtr, TextureDesc*, void*, IntPtr*, int>)Method(_device, 5))(_device, &desc, d, &texture));
            Check(((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 7))(_device, texture, null, &view));
            _made.Add(view);
            return view;
        }
        finally
        {
            Release(ref texture);   // la vue la garde
            foreach (var pin in pins) if (pin.IsAllocated) pin.Free();
        }
    }

    /// <summary>Petite image en couleurs à virgule flottante (rouge, vert, bleu, alpha), à libérer par l'appelant : agrandie à tout l'écran, elle reste sans paliers.</summary>
    protected IntPtr Picture(Half[] pixels, int width, int height)
    {
        IntPtr texture = IntPtr.Zero, view;
        fixed (Half* p = pixels)
        {
            var data = new SubresourceData { Data = (IntPtr)p, Pitch = (uint)width * 8 };
            var desc = new TextureDesc { Width = (uint)width, Height = (uint)height, Mips = 1, Array = 1, Format = 10 /*R16G16B16A16_FLOAT*/, Samples = 1, Usage = 1 /*IMMUTABLE*/, Bind = 8 };
            Check(((delegate* unmanaged<IntPtr, TextureDesc*, void*, IntPtr*, int>)Method(_device, 5))(_device, &desc, &data, &texture));
        }
        int hr = ((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 7))(_device, texture, null, &view);
        Release(ref texture);   // la vue la garde
        Check(hr);
        return view;
    }

    public virtual void Dispose()
    {
        foreach (var s in _surfaces) Free(s);
        foreach (var made in _made) { var p = made; Release(ref p); }
        _made.Clear();
        Release(ref _everySide);
    }

    [StructLayout(LayoutKind.Sequential)] private struct TextureDesc { public uint Width, Height, Mips, Array; public int Format; public uint Samples, Quality; public int Usage; public uint Bind, Access, Misc; }
    [StructLayout(LayoutKind.Sequential)] private struct SubresourceData { public IntPtr Data; public uint Pitch, SlicePitch; }
    [StructLayout(LayoutKind.Sequential)] private struct SamplerDesc { public int Filter, U, V, W; public float Bias; public uint Anisotropy; public int Compare; public float B0, B1, B2, B3, MinLod, MaxLod; }
}
