using System.Numerics;

namespace AstraHub.Core;

/// <summary>
/// L'horloge du menu de la PlayStation 2, à l'heure du PC : mêmes formes, mêmes mouvements et mêmes passes de dessin que la console,
/// relevés sur ses propres ordres de dessin. Les textures sont lues en mémoire dans le BIOS que l'utilisateur a mis à PCSX2 ;
/// sans BIOS, AstraHub dessine les siennes.
/// Douze prismes de verre forment un cadran qui fait un tour par minute autour de celui de l'heure, lequel se vide au fil de l'heure.
/// Sept orbes tournent autour de l'aiguille des heures, la première à 21 tours par minute, la dernière à 27 : elles se rejoignent
/// toutes au début de chaque minute.
/// </summary>
internal sealed unsafe class Ps2Stage : Stage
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
    private readonly IntPtr[] _views = new IntPtr[6];   // textures : mur, relief, creux, reflet, lueur, cœur
    private readonly IntPtr _bufferScene, _bufferRods, _bufferOrbs;
    private readonly Surface _image = new(), _behind = new(), _work = new(), _shine = new(), _wallA = new(), _wallB = new();

    public Ps2Stage(IntPtr device, IntPtr context, Func<string, IntPtr> vertexShader, Func<string, IntPtr> pixelShader) : base(device, context, vertexShader, pixelShader)
    {
        _bufferScene = Buffer(_scene.Length);
        _bufferRods = Buffer(_rods.Length);
        _bufferOrbs = Buffer(_orbs.Length);
        var pictures = Ps2Textures.Load();
        for (int i = 0; i < pictures.Length; i++) _views[i] = Picture(pictures[i]);
    }

    protected override void Resize()
    {
        foreach (var s in new[] { _image, _behind, _work, _shine }) Make(s, Width, Height, 24 /*R10G10B10A2*/);
        foreach (var s in new[] { _wallA, _wallB }) Make(s, Width / 2, Height / 2, 10 /*R16G16B16A16_FLOAT*/);
    }

    protected override void Paint(Vector4 toStage)
    {
        int width = Width, height = Height;
        Compute(width, height, toStage);
        Update(_bufferRods, _rods);
        Update(_bufferOrbs, _orbs);
        Constants(_bufferScene, _bufferRods, _bufferOrbs);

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
                Mix(OverBlend);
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
                Mix(AddBlend);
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

        Mix(OverBlend);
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

        void Blur(Surface from, Surface to, float x, float y)
        {
            Onto(to);
            Read(from.View);
            Start(BitConverter.SingleToUInt32Bits(x), BitConverter.SingleToUInt32Bits(y));
            Paint(3);
        }
    }

    protected override void Leave() => Read(_image.View, _shine.View);
}
