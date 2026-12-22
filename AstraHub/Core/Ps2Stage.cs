using System.Numerics;
using System.Runtime.InteropServices;
using static AstraHub.Core.Com;

namespace AstraHub.Core;

/// <summary>
/// L'horloge du menu de la PlayStation 2, à l'heure du PC : mêmes formes, mêmes mouvements et mêmes passes de dessin que la console,
/// relevés sur ses propres ordres de dessin. Les textures sont lues en mémoire dans le BIOS que l'utilisateur a mis à PCSX2 ;
/// sans BIOS, AstraHub dessine les siennes.
/// Douze prismes de verre forment un cadran qui fait un tour par minute autour de celui de l'heure, lequel se vide au fil de l'heure.
/// Sept orbes tournent autour de l'aiguille des heures, la première à 21 tours par minute, la dernière à 27 : elles se rejoignent
/// toutes au début de chaque minute.
/// </summary>
internal sealed unsafe class Ps2Stage : IDisposable
{
    private const int Rods = 12, Sides = 6, RodFaces = 2 + 2 * Sides, FaceFloats = 48, RodFloats = 24, Orbs = 7, TrailPoints = 97;
    private const float Inner = 10236, Outer = 23546, Tip = 23746, Radius = 1331, TipRadius = 1197;
    private const float Heart = (Inner + Outer + Tip) / 3, TrailSeconds = 2.58f;
    private static readonly Vector2 Focal = new(512, 518.92f), Middle = new(320, 240);
    /// <summary>Repère du cadran vu par la caméra de la console : vers la droite, vers le bas, vers le fond.</summary>
    private static readonly Vector3 Dial = new(-5346.7f, -7.1f, 52736), Right = new(.989386f, .004449f, .145243f), Down = new(-.00024f, .99958f, -.028981f), Far = new(-.145311f, .028639f, .988971f);

    /// <summary>Place du cadran dans la scène 1920 x 1080 et agrandissement : entre les textes et la boîte 3D, qui cacherait les orbes. Changés par les bancs de test.</summary>
    internal static Vector2 Place = new(1062, 412);
    internal static float Zoom = 1.55f;
    /// <summary>Heure imposée par un banc de test.</summary>
    internal static DateTime? Override;

    /// <summary>Teinte du verre, seconde par seconde ou presque : le cycle recommence toutes les 26,28 s.</summary>
    private static readonly byte[] Tints =
    [
        51, 88, 113, 51, 93, 113, 51, 99, 113, 51, 104, 113, 51, 111, 113, 47, 108, 110, 44, 102, 103, 45, 96, 102, 45, 90, 102, 45, 85, 102, 50, 81, 102, 56, 74, 102, 61, 69, 102,
        67, 64, 102, 68, 57, 102, 68, 52, 102, 68, 47, 102, 63, 52, 97, 57, 58, 96, 52, 63, 96, 45, 69, 96, 45, 73, 98, 51, 73, 104, 51, 73, 110, 51, 75, 113, 51, 82, 113
    ];
    private const double TintSeconds = 26.28;

    // ───────────── Positions ─────────────
    private readonly float[] _scene = new float[12], _rods = new float[Rods * RodFloats + Rods * RodFaces * FaceFloats], _orbs = new float[Orbs * TrailPoints * 4 + Orbs * 4];
    /// <summary>Ordre de dessin, du fond vers l'avant : prisme (0 à 11) ou orbe (12 et plus).</summary>
    private readonly (float Depth, int What)[] _order = new (float, int)[Rods + Orbs];
    private readonly (int First, int Back, int Front)[] _faces = new (int, int, int)[Rods];

    /// <summary>Direction d'une heure (une fraction est permise) sur le cadran vu de face.</summary>
    private static Vector3 Hand(double hour)
    {
        var (s, c) = Math.SinCos(hour * Math.PI / 6);
        return Right * (float)s - Down * (float)c;
    }

    private Vector2 Pixel(Vector3 p) => (Middle + Focal * new Vector2(p.X, p.Y) / p.Z - new Vector2(_scene[2], _scene[3])) / new Vector2(_scene[0], _scene[1]);

    /// <param name="toStage">Passage d'un pixel de l'image à la scène 1920 x 1080 : pixel * XY + ZW.</param>
    private void Compute(int width, int height, Vector4 toStage)
    {
        var now = (Override ?? DateTime.Now).TimeOfDay;
        // Le temps de la console avance par petites vagues de 6 s.
        double clock = now.TotalSeconds, time = clock + .0533 * Math.Sin(2 * Math.PI * clock / 6 + 4.245), second = time % 60, hours = now.TotalHours % 12;
        int hour = (int)hours;
        Vector2 dial = Middle + Focal * new Vector2(Dial.X, Dial.Y) / Dial.Z, zoom = new Vector2(toStage.X, toStage.Y) / Zoom;
        (_scene[0], _scene[1]) = (zoom.X, zoom.Y);
        (_scene[2], _scene[3]) = (dial.X + (toStage.Z - Place.X) / Zoom, dial.Y + (toStage.W - Place.Y) / Zoom);
        (_scene[4], _scene[5], _scene[6], _scene[7]) = (width, height, 1f / width, 1f / height);
        _scene[8] = (float)((clock - 2946.4) % 157272);   // multiple commun, à peu près, des deux mouvements du mur : repart sans saut visible

        // Cadran.
        Vector3 hand = Hand(hour), side = Vector3.Cross(Far, hand);
        double turn = (181.1 - 6 * second) * Math.PI / 180, spin = 29.7 * Math.PI / 180 - 4 * turn;
        var other = side * (float)Math.Cos(turn) + Far * (float)Math.Sin(turn);
        var normal = Vector3.Normalize(Vector3.Cross(hand, other));
        double tint = clock % TintSeconds / TintSeconds * 26 + 23.77;
        Vector3 Key(int i) => new(Tints[i % 26 * 3], Tints[i % 26 * 3 + 1], Tints[i % 26 * 3 + 2]);
        var glass = Vector3.Lerp(Key((int)tint), Key((int)tint + 1), (float)(tint % 1));
        for (int i = 0; i < Rods; i++)
        {
            var (s, c) = MathF.SinCos((i - hour) * MathF.PI / 6);
            var axis = hand * c + other * s;
            Rod(i, axis, normal, (float)spin, i == hour, (float)(1 - hours % 1), glass);
            _order[i] = ((Dial + axis * Heart).Z, i);
        }

        // Orbes : autour de l'aiguille des heures, qui avance en continu ; leur cercle bascule de 104 degrés par seconde et grandit au fil de l'heure.
        Vector3 along = Hand(hours), across = Vector3.Cross(Far, along);
        float radius = (float)(4540 + 4400 * (hours % 1));
        fixed (float* orbs = _orbs)
        {
            float* to = orbs, halo = orbs + Orbs * TrailPoints * 4;
            for (int j = 0; j < Orbs; j++)
                for (int k = 0; k < TrailPoints; k++, to += 4)
                {
                    float age = k / (TrailPoints - 1f);
                    double back = age * TrailSeconds, round = (21 + j) * 6 * (second - back) * Math.PI / 180, tilt = ((104 * (time - back) + 91.3) % 360) * Math.PI / 180;
                    var plane = across * (float)Math.Cos(tilt) + Far * (float)Math.Sin(tilt);
                    var p = Dial + radius * (along * (float)Math.Cos(round) + plane * (float)Math.Sin(round));
                    var at = Pixel(p);
                    (to[0], to[1], to[2], to[3]) = (at.X, at.Y, p.Z, age);
                    if (k > 0) continue;
                    _order[Rods + j] = (p.Z, Rods + j);
                    float half = 6532.76f * 256 / p.Z;   // demi-largeur de la lueur, en pixels de la console
                    (halo[0], halo[1], halo[2], halo[3]) = (at.X, at.Y, half / _scene[0], half * .9375f / _scene[1]);
                    halo += 4;
                }
        }
        Array.Sort(_order, (a, b) => b.Depth.CompareTo(a.Depth));
    }

    private void Rod(int rod, Vector3 axis, Vector3 normal, float spin, bool lit, float left, Vector3 glass)
    {
        Vector3 aside = Vector3.Cross(axis, normal), heart = Dial + axis * Heart;
        var (ss, cs) = MathF.SinCos(spin);
        Vector3 e1 = normal * cs + aside * ss, e2 = aside * cs - normal * ss;
        // Prisme de l'heure : le liquide clair, côté centre, est ce qui reste de l'heure ; au-dessus, le verre est à mi-chemin.
        var liquid = new Vector3(167, 217, 255);
        fixed (float* rods = _rods)
        {
            var body = (Vector4*)(rods + rod * RodFloats);
            body[0] = new(heart, 2.4f - .1f * rod);
            body[1] = new(axis, lit ? Inner + (Outer - Inner) * left - Heart : 1e6f);
            body[2] = new(e1, 0);
            body[3] = new(e2, 0);
            body[4] = new(lit ? liquid : glass, 0);
            body[5] = new(lit ? (liquid + glass) / 2 : glass, 0);

            Vector3* corners = stackalloc Vector3[3 * Sides];
            Vector2* flat = stackalloc Vector2[3 * Sides];
            for (int k = 0; k < Sides; k++)
            {
                var (s, c) = MathF.SinCos(k * MathF.PI / 3);
                var way = e1 * c + e2 * s;
                corners[k] = Dial + axis * Inner + way * Radius;
                corners[Sides + k] = Dial + axis * Outer + way * Radius;
                corners[2 * Sides + k] = Dial + axis * Tip + way * TipRadius;
            }
            for (int k = 0; k < 3 * Sides; k++) flat[k] = Pixel(corners[k]);

            // Faces : bout plat, bout biseauté, six côtés, six biseaux. Pour chaque bord, la face voisine.
            int* around = stackalloc int[RodFaces * 6];
            int* next = stackalloc int[RodFaces * 6];
            Vector3* outward = stackalloc Vector3[RodFaces];
            bool* front = stackalloc bool[RodFaces];
            for (int k = 0; k < Sides; k++)
            {
                int l = (k + 1) % Sides, m = (k + Sides - 1) % Sides;
                (around[k], next[k]) = (k, 2 + k);
                (around[6 + k], next[6 + k]) = (2 * Sides + k, 8 + k);
                Quad(2 + k, k, l, Sides + l, Sides + k, 0, 2 + l, 8 + k, 2 + m);
                Quad(8 + k, 2 * Sides + k, Sides + k, Sides + l, 2 * Sides + l, 8 + m, 2 + k, 8 + l, 1);
            }
            void Quad(int face, int a, int b, int c, int d, int ab, int bc, int cd, int da)
            {
                int* v = around + face * 6, n = next + face * 6;
                (v[0], v[1], v[2], v[3], v[4], v[5]) = (a, b, c, d, d, d);
                (n[0], n[1], n[2], n[3], n[4], n[5]) = (ab, bc, cd, da, -1, -1);
            }
            for (int f = 0; f < RodFaces; f++)
            {
                int* v = around + f * 6;
                outward[f] = f == 0 ? -axis : f == 1 ? axis : Vector3.Normalize(Vector3.Cross(corners[v[1]] - corners[v[0]], corners[v[2]] - corners[v[0]]));
                if (Vector3.Dot(outward[f], corners[v[0]] - heart) < 0) outward[f] = -outward[f];
                front[f] = Vector3.Dot(outward[f], corners[v[0]]) < 0;
            }

            int first = rod * RodFaces, written = first, backs = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int f = 0; f < RodFaces; f++)
                    if (front[f] == (pass == 1) && Write(f, (Vector4*)(rods + Rods * RodFloats + written * FaceFloats))) written++;
                if (pass == 0) backs = written - first;
            }
            _faces[rod] = (first, backs, written - first - backs);

            bool Write(int f, Vector4* to)
            {
                int* v = around + f * 6, n = next + f * 6;
                int count = f < 2 ? 6 : 4;
                float area = 0;
                for (int i = 0; i < count; i++) { Vector2 a = flat[v[i]], b = flat[v[(i + 1) % count]]; area += a.X * b.Y - a.Y * b.X; }
                if (MathF.Abs(area) < .2f) return false;   // vue par la tranche
                float sign = MathF.Sign(area);
                Vector2* inside = stackalloc Vector2[6];
                for (int i = 0; i < 6; i++)
                {
                    if (i >= count) { to[i] = new(0, 0, 1e6f, 0); continue; }
                    Vector2 a = flat[v[i]], along = flat[v[(i + 1) % count]] - a;
                    float length = along.Length();
                    inside[i] = length < 1e-3f ? Vector2.Zero : new Vector2(-along.Y, along.X) * (sign / length);
                    // Entre deux faces vues du même côté, la première déborde sous la seconde : le fond ne paraît pas dans le joint.
                    float spare = n[i] > f && front[n[i]] == front[f] ? 1 : 0;
                    to[i] = length < 1e-3f ? new(0, 0, 1e6f, 0) : new(inside[i], -Vector2.Dot(inside[i], a) + spare, 0);
                }
                var spots = (Vector2*)(to + 6);
                for (int i = 0; i < 6; i++)
                {
                    int here = Math.Min(i, count - 1);
                    Vector2 a = inside[(here + count - 1) % count], b = inside[here], push = -(a + b) / Math.Max(1 + Vector2.Dot(a, b), .05f) * 2.5f;
                    if (push.Length() is var far && far > 16) push *= 16 / far;
                    spots[i] = flat[v[here]] + push;
                }
                int kind = f < 2 ? 0 : f < 8 ? 1 : 2, number = f < 2 ? 0 : (f - 2) % Sides;
                var facing = outward[f];
                if (kind == 2) facing = (facing - axis * Vector3.Dot(facing, axis)) is var level ? Vector3.Normalize(level) * .70711f : facing;   // la console éclaire les biseaux ainsi
                to[9] = new(outward[f], Vector3.Dot(outward[f], corners[v[0]]));
                to[10] = new(facing, rod | kind << 4 | number << 6);
                var seen = Vector3.Normalize(corners[kind == 1 ? v[3] : v[0]]);
                to[11] = new(1590 * MathF.Pow(1 - MathF.Abs(Vector3.Dot(facing, seen)), 4), 0, 0, 0);
                return true;
            }
        }
    }

    // ───────────── Dessin ─────────────
    private readonly IntPtr _device, _context;
    private readonly Func<string, IntPtr> _vertexShader, _pixelShader;
    private readonly IntPtr[] _views = new IntPtr[6];   // textures : mur, relief, creux, reflet, lueur, cœur
    private readonly List<IntPtr> _made = new();
    private IntPtr _bufferScene, _bufferRods, _bufferOrbs, _bufferStart, _clampSampler, _wrapSampler, _over, _add, _everySide;
    private sealed class Surface { public IntPtr Texture, View, Target; public int Width, Height; }
    private readonly Surface _image = new(), _behind = new(), _work = new(), _shine = new(), _wallA = new(), _wallB = new();
    private Surface[] Surfaces => [_image, _behind, _work, _shine, _wallA, _wallB];

    public Ps2Stage(IntPtr device, IntPtr context, Func<string, IntPtr> vertexShader, Func<string, IntPtr> pixelShader)
    {
        (_device, _context, _vertexShader, _pixelShader) = (device, context, vertexShader, pixelShader);
        try
        {
            _bufferScene = Buffer(_scene.Length);
            _bufferRods = Buffer(_rods.Length);
            _bufferOrbs = Buffer(_orbs.Length);
            _bufferStart = Buffer(4);
            _clampSampler = Sampler(3);
            _wrapSampler = Sampler(1);
            _over = Blend(5 /*SRC_ALPHA*/, 6 /*INV_SRC_ALPHA*/);
            _add = Blend(2, 2);
            int* raster = stackalloc int[10] { 3 /*SOLID*/, 1 /*CULL_NONE*/, 0, 0, 0, 0, 0 /*sans découpe en profondeur*/, 0, 0, 0 };
            IntPtr made;
            Check(((delegate* unmanaged<IntPtr, void*, IntPtr*, int>)Method(_device, 22))(_device, raster, &made));
            _everySide = made;
            var pictures = Ps2Textures.Load();
            for (int i = 0; i < pictures.Length; i++) _views[i] = Picture(pictures[i]);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Dessine l'horloge ; le résultat est dans <see cref="Result"/>.</summary>
    public void Draw(int width, int height, Vector4 toStage)
    {
        Resize(width, height);
        Compute(width, height, toStage);
        Update(_bufferRods, _rods);
        Update(_bufferOrbs, _orbs);
        IntPtr* buffers = stackalloc IntPtr[4] { _bufferScene, _bufferRods, _bufferOrbs, _bufferStart };
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 7))(_context, 1, 4, buffers);
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 16))(_context, 1, 4, buffers);
        IntPtr* samplers = stackalloc IntPtr[2] { _clampSampler, _wrapSampler };
        ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 10))(_context, 0, 2, samplers);
        ((delegate* unmanaged<IntPtr, IntPtr, void>)Method(_context, 43))(_context, _everySide);

        // Le mur, à demi-définition puisqu'il finit flou.
        var full = (_scene[0], _scene[1], _scene[2], _scene[3]);
        float shrinkX = (float)width / _wallA.Width, shrinkY = (float)height / _wallA.Height;
        (_scene[0], _scene[1]) = (full.Item1 * shrinkX, full.Item2 * shrinkY);
        (_scene[4], _scene[5], _scene[6], _scene[7]) = (_wallA.Width, _wallA.Height, 1f / _wallA.Width, 1f / _wallA.Height);
        Update(_bufferScene, _scene);
        Mix(IntPtr.Zero);
        Topology(4);
        Onto(_wallA);
        Clear(_wallA);
        Shaders("ps2-mur-vs", "ps2-mur");
        Read(_views[0]);
        Paint(29 * 16 * 6);
        Shaders("plein", "ps2-flou");
        Blur(_wallA, _wallB, 2.1f / _scene[0], 0);
        Blur(_wallB, _wallA, 0, 3.95f / _scene[1]);

        (_scene[0], _scene[1], _scene[4], _scene[5], _scene[6], _scene[7]) = (full.Item1, full.Item2, width, height, 1f / width, 1f / height);
        Update(_bufferScene, _scene);
        Onto(_image, _behind, _work);
        Shaders("plein", "ps2-pose");
        Read(_wallA.View);
        Paint(3);

        // Du fond vers l'avant : chaque prisme déforme ce qui est derrière lui.
        foreach (var (_, what) in _order)
        {
            if (what < Rods)
            {
                Mix(_over);
                Topology(4);
                var (first, back, front) = _faces[what];
                Onto(_work);
                Shaders("ps2-face-vs", "ps2-dos");
                Read(_behind.View, _views[1]);
                Start((uint)first);
                Paint(back * 12);
                Onto(_image, _behind);
                Shaders("ps2-face-vs", "ps2-face");
                Read(_work.View);
                Start((uint)(first + back));
                Paint(front * 12);
            }
            else
            {
                Mix(_add);
                Topology(5 /*TRIANGLESTRIP*/);
                Onto(_image, _behind);
                Start((uint)(what - Rods));
                Shaders("ps2-trait-vs", "ps2-trait");
                Paint(TrailPoints * 2);
                Shaders("ps2-halo-vs", "ps2-halo");
                Read(_views[4], _views[5]);
                Paint(4);
            }
        }

        Mix(_over);
        Topology(4);
        Onto(_shine);
        Clear(_shine);
        Shaders("ps2-face-vs", "ps2-reflet");
        Read(IntPtr.Zero, _views[1], _views[2], _views[3]);
        foreach (var (_, what) in _order)
        {
            if (what >= Rods) continue;
            Start((uint)(_faces[what].First + _faces[what].Back));
            Paint(_faces[what].Front * 12);
        }
        Mix(IntPtr.Zero);
        Topology(4);
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, 0, null, IntPtr.Zero);
        Read(_image.View, _shine.View);

        void Blur(Surface from, Surface to, float x, float y)
        {
            Onto(to);
            Read(from.View);
            Start(BitConverter.SingleToUInt32Bits(x), BitConverter.SingleToUInt32Bits(y));
            Paint(3);
        }
    }

    /// <summary>À appeler après l'affichage : les images redeviennent disponibles pour le dessin suivant.</summary>
    public void Done() => Read(IntPtr.Zero, IntPtr.Zero);

    /// <summary>Texture du résultat sans les reflets, pour les bancs de test.</summary>
    internal IntPtr Result => _image.Texture;

    private void Resize(int width, int height)
    {
        if (_image.Width == width && _image.Height == height) return;
        foreach (var s in Surfaces)
        {
            bool wall = s == _wallA || s == _wallB;
            Release(ref s.Target);
            Release(ref s.View);
            Release(ref s.Texture);
            (s.Width, s.Height) = wall ? (Math.Max(1, width / 2), Math.Max(1, height / 2)) : (width, height);
            var desc = new TextureDesc { Width = (uint)s.Width, Height = (uint)s.Height, Mips = 1, Array = 1, Format = wall ? 10 /*R16G16B16A16_FLOAT*/ : 24 /*R10G10B10A2*/, Samples = 1, Bind = 0x28 /*SHADER_RESOURCE | RENDER_TARGET*/ };
            IntPtr made;
            Check(((delegate* unmanaged<IntPtr, TextureDesc*, void*, IntPtr*, int>)Method(_device, 5))(_device, &desc, null, &made));
            s.Texture = made;
            Check(((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 7))(_device, s.Texture, null, &made));
            s.View = made;
            Check(((delegate* unmanaged<IntPtr, IntPtr, void*, IntPtr*, int>)Method(_device, 9))(_device, s.Texture, null, &made));
            s.Target = made;
        }
    }

    private void Onto(params ReadOnlySpan<Surface> surfaces)
    {
        Read(IntPtr.Zero);   // une image ne peut pas être lue et dessinée à la fois
        IntPtr* targets = stackalloc IntPtr[3];
        for (int i = 0; i < surfaces.Length; i++) targets[i] = surfaces[i].Target;
        ((delegate* unmanaged<IntPtr, uint, IntPtr*, IntPtr, void>)Method(_context, 33))(_context, (uint)surfaces.Length, targets, IntPtr.Zero);
        float* viewport = stackalloc float[6] { 0, 0, surfaces[0].Width, surfaces[0].Height, 0, 1 };
        ((delegate* unmanaged<IntPtr, uint, float*, void>)Method(_context, 44))(_context, 1, viewport);
    }

    private void Clear(Surface s)
    {
        float* black = stackalloc float[4] { 0, 0, 0, 1 };
        ((delegate* unmanaged<IntPtr, IntPtr, float*, void>)Method(_context, 50))(_context, s.Target, black);
    }

    private void Read(params ReadOnlySpan<IntPtr> views)
    {
        fixed (IntPtr* p = views) ((delegate* unmanaged<IntPtr, uint, uint, IntPtr*, void>)Method(_context, 8))(_context, 0, (uint)views.Length, p);
    }

    private void Shaders(string vertex, string pixel)
    {
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Method(_context, 11))(_context, _vertexShader(vertex), null, 0);
        ((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, uint, void>)Method(_context, 9))(_context, _pixelShader(pixel), null, 0);
    }

    private void Mix(IntPtr blend) => ((delegate* unmanaged<IntPtr, IntPtr, float*, uint, void>)Method(_context, 35))(_context, blend, null, 0xFFFFFFFF);
    private void Topology(int kind) => ((delegate* unmanaged<IntPtr, int, void>)Method(_context, 24))(_context, kind);
    private void Paint(int vertices) { if (vertices > 0) ((delegate* unmanaged<IntPtr, uint, uint, void>)Method(_context, 13))(_context, (uint)vertices, 0); }

    private void Start(uint x, uint y = 0)
    {
        uint* values = stackalloc uint[4] { x, y, 0, 0 };
        ((delegate* unmanaged<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Method(_context, 48))(_context, _bufferStart, 0, null, values, 0, 0);
    }

    private void Update(IntPtr buffer, float[] values)
    {
        fixed (float* p = values) ((delegate* unmanaged<IntPtr, IntPtr, uint, void*, void*, uint, uint, void>)Method(_context, 48))(_context, buffer, 0, null, p, 0, 0);
    }

    private IntPtr Buffer(int floats)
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
    private IntPtr Picture(byte[] pixels)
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

    public void Dispose()
    {
        foreach (var s in Surfaces) { Release(ref s.Target); Release(ref s.View); Release(ref s.Texture); }
        foreach (var made in _made) { var p = made; Release(ref p); }
        _made.Clear();
        Release(ref _everySide);
    }

    [StructLayout(LayoutKind.Sequential)] private struct TextureDesc { public uint Width, Height, Mips, Array; public int Format; public uint Samples, Quality; public int Usage; public uint Bind, Access, Misc; }
    [StructLayout(LayoutKind.Sequential)] private struct SubresourceData { public IntPtr Data; public uint Pitch, SlicePitch; }
    [StructLayout(LayoutKind.Sequential)] private struct SamplerDesc { public int Filter, U, V, W; public float Bias; public uint Anisotropy; public int Compare; public float B0, B1, B2, B3, MinLod, MaxLod; }
}
