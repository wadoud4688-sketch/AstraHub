using System.Diagnostics;
using System.Numerics;

namespace AstraHub.Core;

/// <summary>
/// Le démarrage de la PlayStation 2 : les tours des jeux déjà lancés, la brume bleue, les cinq dés de verre et les quatre lueurs,
/// puis la plongée. Mêmes lois, mêmes passes et même ordre que la console, relevés sur son programme et vérifiés sur ses propres
/// ordres de dessin. Elle calcule 50 images par seconde ; ici le même mouvement est calculé à la cadence de l'écran.
/// </summary>
internal sealed unsafe class Ps2BootStage : Stage
{
    /// <summary>Images de la console par seconde, et image où elle plonge (elle attend d'abord de savoir si un disque est là).</summary>
    private const int Rate = 50, Dive = 200;
    private const float Step = 60f / Rate, Rise = .526271f, Blend = 80 / 128f;

    /// <summary>Un jeu retenu par la console : nombre de lancements, tours gagnées (une par bit) et tour en cours.</summary>
    internal readonly record struct Played(int Launches, int Towers, int Current);
    /// <summary>Les jeux de l'utilisateur, au plus 21 (<see cref="Services.Ps2History"/>).</summary>
    internal static Played[] History = [];

    /// <summary>Instant (s) et dernier dessin imposés par un banc de test.</summary>
    internal static double? Override;

    // ───────────── Caméra ─────────────
    private static readonly (float Depth, float Roll)[] Path = MakePath();
    /// <summary>Durée du démarrage : la caméra a traversé les tours, l'écran est noir.</summary>
    internal static readonly double Seconds = (Path.Length - 1.0) / Rate;

    private static (float, float)[] MakePath()
    {
        var path = new List<(float, float)>();
        float z = 16, speed = .04f, push = 0, jerk = 4e-7f, roll = -.12f, spin = .001f, twist = 0;
        for (int image = 1; z <= 104; image++)
        {
            if (image == Dive) (push, jerk, twist) = (.0099f, 0, .000195f);
            path.Add((z, roll));
            z += (2 * speed + push) / 2 * Step;
            speed += push * Step;
            push += jerk * Step;
            roll += (2 * spin + twist) / 2 * Step;
            spin += twist * Step;
        }
        path.Add((z, roll));
        return path.ToArray();
    }

    private readonly record struct Camera(float Depth, float Sin, float Cos)
    {
        /// <param name="image">Image de la console, à partir de 1 ; une fraction est permise.</param>
        public static Camera At(double image)
        {
            double at = Math.Clamp(image - 1, 0, Path.Length - 1.001);
            var (a, b) = (Path[(int)at], Path[(int)at + 1]);
            float part = (float)(at - (int)at);
            var (s, c) = MathF.SinCos(a.Roll + (b.Roll - a.Roll) * part);
            return new(a.Depth + (b.Depth - a.Depth) * part, s, c);
        }
        public Vector3 See(Vector3 p) => new(Cos * p.X - Sin * p.Y, Sin * p.X + Cos * p.Y, p.Z - Depth);
        /// <summary>Point de l'image de la console (640 x 256), et sa profondeur.</summary>
        public Vector3 Screen(Vector3 p) { var v = See(p); return new(320 + 1024 * v.X / v.Z, 128 + 1024 * Rise * v.Y / v.Z, v.Z); }
    }

    // ───────────── Tours ─────────────
    private const int MostTowers = Ps2Opening.Slots * Ps2Opening.Towers;
    private readonly float[] _towers = new float[MostTowers * 8];
    private int _towerCount;

    private void PlaceTowers(Ps2Opening bios)
    {
        var placed = new List<(float Away, Vector3 At, float Length, float Quarter, float Sway, float Light, float Pattern)>();
        for (int game = 0; game < Math.Min(History.Length, Ps2Opening.Slots); game++)
            for (int t = 0; t < Ps2Opening.Towers; t++)
            {
                var (launches, towers, current) = History[game];
                if (launches <= 0 || (towers >> t & 1) == 0) continue;
                // La tour en cours monte pendant 4 lancements, puis s'allonge jusqu'au 13e ; les suivantes s'allongent en dix lancements.
                float height = 1, length = 1;
                if (t == current)
                {
                    int age = launches < 14 ? launches : (launches - 14) % 10 + 4;
                    (height, length) = (Math.Min(1, .2f * (age + 1)), Math.Max(.1f, .1f * (age - 3)));
                }
                var (row, column) = bios.Cells[game * Ps2Opening.Towers + t];
                var cell = bios.Grid[row * Ps2Opening.Columns + column];
                float half = Math.Max(3, 30 * length);
                var at = new Vector3((cell.X + 4.8f) * 4, (cell.Y - 6.5f) * 4, (cell.Z + 4) * 12 + 150 + 30 * height - half);
                int r = row + 3, c = column + 6, quarter = (r + c) * r / (7 + column) % 4;
                float light = Brightness(r, c) * (height < 1 ? (int)((1 - height) * 128) / 128f : half / 30);
                int pattern = (r + c) * (r + 5) / (c + 1) + (r + c) * (r + 4) / (c + 3);
                // Le calcul d'angle de la console ne va que jusqu'à 180° : au-delà, elle tourne dans l'autre sens.
                placed.Add((new Vector2(at.X, at.Y).Length(), at, half, quarter == 3 ? 1 : quarter, height < 1 ? quarter == 3 ? -1 : 1 : 0, light, pattern / 256f));
            }
        // Vues de l'axe où avance la caméra, les tours proches de cet axe cachent les autres.
        placed.Sort((a, b) => b.Away.CompareTo(a.Away));
        _towerCount = placed.Count;
        for (int i = 0; i < placed.Count; i++)
        {
            var (_, at, half, quarter, sway, light, pattern) = placed[i];
            (_towers[i * 8], _towers[i * 8 + 1], _towers[i * 8 + 2], _towers[i * 8 + 3]) = (at.X, at.Y, at.Z, half);
            (_towers[i * 8 + 4], _towers[i * 8 + 5], _towers[i * 8 + 6], _towers[i * 8 + 7]) = (quarter, sway, light, pattern);
        }
    }

    /// <summary>Éclairage d'une case : deux halos, moins un damier irrégulier.</summary>
    private static float Brightness(int row, int column)
    {
        float reach = MathF.Sqrt(5202), y = (2 * column - 20) * 5.1f / 2 + 2.55f, x = (2 * row - 20) * 5.1f / 2 + 2.55f;
        float wide = Math.Clamp((reach - 2 * new Vector2(-5.1f - x, y).Length()) * 255 / reach, 32, 255);
        float tight = Math.Clamp((reach - 4 * new Vector2(10.2f - x, 5.1f - y).Length()) * 255 / reach / 2, 32, 255);
        return Math.Clamp((wide + tight) * .85f - ((row + column) * row / (column + 1) % 11 - 5) * 10, 32, 220);
    }

    // ───────────── Dés de verre ─────────────
    private const int Cubes = 5, FaceFloats = 13 * 4;
    private const float Half = 1.8f;
    private static readonly Vector3[] Seats = [new(3.5679f, .5447f, 2.5932f), new(-.9042f, -1.1173f, 3.7952f), new(3.2639f, -2.6491f, 4.1075f), new(-3.7296f, -2.3677f, 4.3654f), new(-3.1017f, 2.2409f, 4.5429f)];
    /// <summary>Pour chaque face, ses quatre coins (un bit par axe : x, y, z positifs) dans l'ordre de la console, puis sa normale.</summary>
    private static readonly int[] Corners = [5, 4, 7, 6, 1, 5, 3, 7, 4, 5, 0, 1, 0, 1, 2, 3, 4, 0, 6, 2, 2, 3, 6, 7];
    private static readonly Vector3[] Normals = [Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY];
    private readonly float[] _faces = new float[Cubes * 6 * FaceFloats];
    private readonly int[] _backs = new int[Cubes];

    private void TurnCubes(double image, Camera camera)
    {
        Span<Vector2> pixels = stackalloc Vector2[4];
        for (int cube = 0; cube < Cubes; cube++)
        {
            float f = cube == 2 ? .9f : (cube - 2) * .8f, rest = f * (cube % 3) * 3.7f + .2855994f;
            var (sx, cx) = Math.SinCos(rest + image * (.0031 / f));
            var (sy, cy) = Math.SinCos(rest + image * (.0022 * f));
            var (sz, cz) = Math.SinCos(rest + image * (.001 * f + .0013));
            Vector3 Turn(Vector3 p)
            {
                double x = cz * p.X - sz * p.Y, y = sz * p.X + cz * p.Y, z = p.Z;
                (x, z) = (cy * x + sy * z, cy * z - sy * x);
                return new((float)x, (float)(cx * y - sx * z), (float)(sx * y + cx * z));
            }
            var seat = Seats[cube] * new Vector3(3.5f, 3.5f, -15) + new Vector3(0, 0, 150);
            var centre = camera.Screen(seat);
            int backs = 0, fronts = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int face = 0; face < 6; face++)
                {
                    var normal = Turn(Normals[face]);
                    var towards = seat + normal * Half - new Vector3(0, 0, camera.Depth);
                    bool front = Vector3.Dot(towards, normal) < 0;
                    if (front != (pass == 1)) continue;
                    int at = (cube * 6 + backs + fronts) * FaceFloats;
                    if (front) fronts++; else backs++;
                    var seen = camera.See(normal with { Z = normal.Z + camera.Depth });
                    float away = front ? -.084f : 0, bend = front ? -.5f : .25f;
                    for (int k = 0; k < 4; k++)
                    {
                        int bits = Corners[face * 4 + k];
                        var p = seat + Turn(new((bits & 1) != 0 ? Half : -Half, (bits & 2) != 0 ? Half : -Half, (bits & 4) != 0 ? Half : -Half));
                        var s = camera.Screen(p);
                        var ray = Vector3.Normalize(camera.See(p));
                        float edge = 1 - MathF.Abs(Vector3.Dot(ray, seen));
                        pixels[k] = new((s.X - _scene[2]) / _scene[0], (s.Y - _scene[3]) / _scene[1]);
                        (_faces[at + k * 4], _faces[at + k * 4 + 1], _faces[at + k * 4 + 2], _faces[at + k * 4 + 3]) = (pixels[k].X, pixels[k].Y, 1 / s.Z, .5f * edge * edge);
                        (_faces[at + 16 + k * 4], _faces[at + 17 + k * 4]) = (s.X - seen.X * 1280 / s.Z + (s.X - centre.X) * away, s.Y - seen.Y * 448 / s.Z + (s.Y - centre.Y) * away);
                        (_faces[at + 18 + k * 4], _faces[at + 19 + k * 4]) = (ray.Y - seen.Y * bend + .5f, ray.X - seen.X * bend + .5f);
                    }
                    // Bords dans l'ordre du tour : 0, 1, 3, 2. Positif à l'intérieur, en pixels.
                    ReadOnlySpan<int> around = [0, 1, 3, 2];
                    var middle = (pixels[0] + pixels[1] + pixels[2] + pixels[3]) / 4;
                    for (int k = 0; k < 4; k++)
                    {
                        Vector2 a = pixels[around[k]], along = pixels[around[(k + 1) % 4]] - a, inward = new(-along.Y, along.X);
                        inward /= MathF.Max(1e-4f, inward.Length());
                        if (Vector2.Dot(middle - a, inward) < 0) inward = -inward;
                        (_faces[at + 32 + k * 4], _faces[at + 33 + k * 4], _faces[at + 34 + k * 4]) = (inward.X, inward.Y, -Vector2.Dot(a, inward));
                    }
                    var low = Vector2.Min(Vector2.Min(pixels[0], pixels[1]), Vector2.Min(pixels[2], pixels[3])) - Vector2.One;
                    var high = Vector2.Max(Vector2.Max(pixels[0], pixels[1]), Vector2.Max(pixels[2], pixels[3])) + Vector2.One;
                    (_faces[at + 48], _faces[at + 49], _faces[at + 50], _faces[at + 51]) = (low.X, low.Y, high.X, high.Y);
                }
            _backs[cube] = backs;
        }
    }

    // ───────────── Lueurs ─────────────
    private const int Lights = 4, Ages = 4, Quads = Lights * Ages * 2, TrailPoints = 64, TrailLength = 120;
    private static readonly Vector3[] LightColors = [new(32, 128, 0), new(128, 32, 64), new(128, 0, 0), new(64, 32, 128)];
    private readonly float[] _lights = new float[Quads * 8 + Lights * (TrailPoints + 1) * 4];
    private readonly int _seed = 3456 + Random.Shared.Next(2345);   // la console tire les trajets au sort à chaque allumage
    internal static int? SeedOverride;
    private int _quads;

    private Vector3 Light(int which, double image)
    {
        int seed = SeedOverride ?? _seed;
        double c = Math.Cos((image + 17 * which + seed) * .001 * (which + 10)), s = Math.Sin((image + 15 * which + seed) * .0005 * (which + 10));
        return new((float)((10 - which) * c), (float)((which + 3) * s), (float)(88 + 12 * c));
    }

    private void MoveLights(double image)
    {
        _quads = 0;
        Array.Clear(_lights);
        for (int age = Ages - 1; age >= 0; age--)   // l'éclat des trois images d'avant traîne un peu
        {
            if (image - age < 1) continue;
            var then = Camera.At(image - age);
            for (int i = 0; i < Lights; i++)
            {
                var p = then.Screen(Light(i, image - age));
                if (p.Z < .1f) continue;
                float strength = Ages - age;
                Quad(.8f, LightColors[i] / 2, MathF.Floor(24 * strength / 5));
                Quad(.25f, new(128), MathF.Floor(12 * strength / 5));
                void Quad(float half, Vector3 color, float alpha)
                {
                    var q = _lights.AsSpan(_quads++ * 8, 8);
                    float size = 1024 * half / p.Z;
                    (q[0], q[1], q[2], q[3]) = (p.X, p.Y, size * then.Cos, size * then.Sin);
                    (color * alpha / (128 * 128f)).CopyTo(q[4..]);
                }
            }
        }
        double length = Math.Min(TrailLength, image - 1);
        for (int i = 0; i < Lights; i++)
            for (int k = 0; k <= TrailPoints; k++)
            {
                double age = length * k / TrailPoints;
                var p = Camera.At(image - age).Screen(Light(i, image - age));
                var q = _lights.AsSpan(Quads * 8 + (i * (TrailPoints + 1) + k) * 4, 4);
                (q[0], q[1], q[2], q[3]) = (p.X, p.Y, p.Z < 10 || p.X is < 0 or > 640 || p.Y is < 26 or > 256 ? 0 : 1 - (float)age / 124, 0);
            }
    }

    // ───────────── Dessin ─────────────
    private const int Precise = 10 /*R16G16B16A16_FLOAT*/;
    private readonly Surface _smooth = new(), _tower = new(), _trace = new(), _nextTrace = new(), _image = new(), _work = new();
    private readonly bool _canSmooth;
    private readonly float[] _scene = new float[20];
    private readonly IntPtr _bufferScene, _bufferTowers, _bufferFaces, _bufferLights;
    private readonly IntPtr _wall, _fogA, _fogB, _fogC, _mirror, _glow, _relief, _text;
    private bool _swapped;
    private double _last = double.NaN;
    private readonly Stopwatch _clock = new();

    /// <summary>Le démarrage est fini : l'écran est noir, le menu peut arriver.</summary>
    public override bool Finished => (Override ?? _clock.Elapsed.TotalSeconds) >= Seconds;

    public Ps2BootStage(IntPtr device, IntPtr context, Func<string, IntPtr> vertexShader, Func<string, IntPtr> pixelShader, Ps2Opening bios) : base(device, context, vertexShader, pixelShader)
    {
        PlaceTowers(bios);
        _bufferScene = Buffer(_scene.Length);
        _bufferTowers = Buffer(_towers.Length);
        _bufferFaces = Buffer(_faces.Length);
        _bufferLights = Buffer(_lights.Length);
        (_wall, _fogA, _fogB, _fogC) = (Picture(bios.Wall), Picture(bios.FogA), Picture(bios.FogB), Picture(bios.FogC));
        (_mirror, _glow, _relief, _text) = (Picture(bios.Mirror), Picture(bios.Glow), Picture(bios.Relief), Picture(bios.Text));
        _canSmooth = CanSmooth(Precise);
    }

    protected override void Resize()
    {
        Make(_tower, Width, Height, Precise);
        if (_canSmooth) Make(_smooth, Width, Height, Precise, 4);
        foreach (var s in new[] { _trace, _nextTrace, _image, _work }) Make(s, Width, Height, Precise);
        Onto(_trace);
        Clear(_trace);
        Onto(_nextTrace);
        Clear(_nextTrace);
        _last = double.NaN;
    }

    protected override void Paint(Vector4 toStage)
    {
        if (!_clock.IsRunning) _clock.Start();
        double image = 1 + Math.Min(Override ?? _clock.Elapsed.TotalSeconds, Seconds) * Rate, since = double.IsNaN(_last) || image < _last ? 1 : image - _last;
        _last = image;
        var camera = Camera.At(image);

        // Image de la console en 16/9 : toute sa largeur, 189,5 de ses 256 lignes. Elle compte depuis le milieu de ses pixels.
        const float wide = 3, high = 5.7f;
        (_scene[0], _scene[1], _scene[2], _scene[3]) = (toStage.X / wide, toStage.Y / high, (toStage.Z - 960) / wide + 319.5f, (toStage.W - 540) / high + 127.75f);
        (_scene[4], _scene[5], _scene[6], _scene[7]) = (Width, Height, 1f / Width, 1f / Height);
        (_scene[8], _scene[9], _scene[10], _scene[11]) = (camera.Depth, camera.Sin, camera.Cos, 10 * MathF.PI / 180 * -MathF.Sin((float)(image % 360) * MathF.PI / 180));
        float words = 4 * (float)(image - 43);
        _scene[12] = Math.Clamp(words <= 240 ? words : 480 - words, 0, 112) / 128;                         // « Sony Computer Entertainment »
        _scene[13] = 1 - Math.Clamp((camera.Depth - 72) * 4 / 128, 0, 1);                                   // noir à la fin de la plongée
        _scene[14] = 20 / 128f;                                                                             // brume
        _scene[15] = (float)Math.Pow(Blend, since);                                                         // traînée laissée par les tours
        _scene[16] = (float)image;
        _scene[17] = (float)Math.Sqrt(since);
        Update(_bufferScene, _scene);
        Update(_bufferTowers, _towers);
        Constants(_bufferScene, _bufferTowers, _bufferFaces, _bufferLights);

        // Les tours, puis la traînée des images d'avant.
        var drawn = _canSmooth ? _smooth : _tower;
        Mix(IntPtr.Zero);
        Topology(4 /*TRIANGLELIST*/);
        Onto(drawn);
        Clear(drawn);
        Shaders("boot2-tour-vs", "boot2-tour");
        Read(_wall);
        Paint(_towerCount * 5 * 6);
        if (_canSmooth) Resolve(_smooth, _tower, Precise);
        var (before, after) = _swapped ? (_nextTrace, _trace) : (_trace, _nextTrace);
        _swapped = !_swapped;
        Onto(_image, after);
        Shaders("plein", "boot2-pose");
        Read(_tower.View, before.View);
        Paint(3);

        Mix(AddBlend);
        Onto(_image);
        Shaders("boot2-brume-vs", "boot2-brume");
        Read(_fogA, _fogB, _fogC, _tower.View);
        Paint(16 * 16 * 6, 6);

        if (camera.Depth < 73)
        {
            MoveLights(image);
            Update(_bufferLights, _lights);
            Shaders("boot2-lueur-vs", "boot2-lueur");
            Read(_glow);
            Paint(_quads * 6);
            Topology(5 /*TRIANGLESTRIP*/);
            Shaders("boot2-trait-vs", "boot2-trait");
            for (uint i = 0; i < Lights; i++) { Start(i); Paint((TrailPoints + 1) * 2); }

            // Du fond vers l'avant : chaque dé déforme ce qui est derrière lui, d'abord par ses faces arrière.
            TurnCubes(image, camera);
            Update(_bufferFaces, _faces);
            Mix(OverBlend);
            Topology(4);
            Shaders("boot2-verre-vs", "boot2-verre");
            for (int i = 0; i < Cubes; i++)
            {
                Copy(_image, _work);
                Onto(_work);
                Read(_image.View, _mirror, _relief);
                Start((uint)(i * 6), 0);
                Paint(_backs[i] * 6);
                Onto(_image);
                Read(_work.View, _mirror, _relief);
                Start((uint)(i * 6 + _backs[i]), 1);
                Paint((6 - _backs[i]) * 6);
            }
        }

        // La plongée devient floue : la console réduit son image aux 7/8 et l'agrandit, une à trois fois.
        int blurs = Math.Clamp((int)((camera.Depth - 56) / 12), 0, 3);
        if (blurs > 0)
        {
            float spread = MathF.Sqrt(blurs * .35f);
            Mix(IntPtr.Zero);
            Topology(4);
            Shaders("plein", "boot2-flou");
            Blur(_image, _work, spread / _scene[0], 0);
            Blur(_work, _image, 0, spread / _scene[1]);
        }
        if (_scene[12] > 0)
        {
            Mix(OverBlend);
            Topology(4);
            Onto(_image);
            Shaders("boot2-texte-vs", "boot2-texte");
            Read(_text);
            Paint(12);
        }

        void Blur(Surface from, Surface to, float x, float y)
        {
            Onto(to);
            Read(from.View);
            Start(BitConverter.SingleToUInt32Bits(x), BitConverter.SingleToUInt32Bits(y));
            Paint(3);
        }
    }

    protected override void Leave() => Read(_image.View);
    /// <summary>Clarté finale, pour la passe qui affiche.</summary>
    public override float Fade => _scene[13];
}
