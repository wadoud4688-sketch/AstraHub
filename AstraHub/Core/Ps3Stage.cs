using System.Numerics;
using static AstraHub.Core.Com;

namespace AstraHub.Core;

/// <summary>
/// Le fond du menu de la PlayStation 3 : la vague est un ruban lissé entre 19 fils de 19 points, déformés par la même houle et éclairés par la même
/// formule que la console, avec ses réglages. S'y ajoutent ses poussières et la couleur du mois et de l'heure, lue en mémoire dans le firmware que
/// l'utilisateur a installé dans RPCS3. Sans firmware, le fond est bleu.
/// </summary>
internal class Ps3Stage : Stage
{
    /// <summary>Moment imposé par un banc de test.</summary>
    internal static DateTime? Override;
    /// <summary>Instant zéro de la vague. L'allumage le règle pour qu'elle parte comme sur la console ; le menu la continue sans coupure.</summary>
    protected static DateTime? Origin;
    private const int Size = 19 /*fils, et points par fil*/, Steps = 128, Dust = 2400, LightFormat = 26 /*R11G11B10_FLOAT*/;
    /// <summary>Vitesse de la houle (la console compte en images) et distance focale pour un champ de 71,8 degrés, en pixels de la scène.</summary>
    private const double Pace = .12, Turn = 1024 /*secondes : le temps donné à la carte graphique reste petit, donc précis*/;
    private static readonly float Focal = 540 / MathF.Tan(71.846f / 2 * MathF.PI / 180);
    private static readonly Vector3 Corner = new(-8.2f, -1.08844f, -6.40287f), Axis = Vector3.Normalize(new(-.994157f, .0867576f, .065364f));

    /// <summary>Réglages de la console pour un moment de la journée : inclinaison, hauteur et profondeur du ruban, éclat, liseré, force d'ensemble, puis exposition et blanc de l'image.</summary>
    private readonly record struct Mood(float Angle, float Height, float Depth, float Glow, float Rim, float Force, float Exposure, float White)
    {
        public static Mood Mix(Mood a, Mood b, float t) => new(a.Angle + (b.Angle - a.Angle) * t, a.Height + (b.Height - a.Height) * t, a.Depth + (b.Depth - a.Depth) * t,
            a.Glow + (b.Glow - a.Glow) * t, a.Rim + (b.Rim - a.Rim) * t, a.Force + (b.Force - a.Force) * t, a.Exposure + (b.Exposure - a.Exposure) * t, a.White + (b.White - a.White) * t);
    }
    private static readonly Mood Day = new(18.1208f, 1.2768f, 2.88782f, .701917f, .638971f, 1.86707f, 1.05f, .899181f), Dusk = new(18.1208f, 1.201f, 3, 1.06f, .501002f, 1.75802f, 1.2f, 1),
        Night = new(10, 1.201f, 3, .9f, .52f, 1.75802f, 1.41f, 1), Dawn = new(18.1208f, 1.2757f, 2.88939f, 1.12108f, .463044f, 1.86511f, 1.1f, 1);

    /// <summary>
    /// Forme des fils, mesurée sur la console : sur une courbe moyenne, ils suivent l'anneau où ils sont attachés, qui dessine deux ondes de 11 et 15 tours,
    /// et chacun tremble à sa façon. Valeurs aux points <see cref="Knots"/> ; entre eux, en ligne droite.
    /// </summary>
    private static readonly float[] Shape =
    [
        -.26f, -.14f, -.04f, .27f, .69f, 1.45f, 2.30f, 3.22f, 4.02f,   // x : place
        .00f, -.10f, -.09f, -.11f, -.15f, -.18f, -.22f, -.24f, -.17f,   // x : onde de 11 tours, cosinus
        -.00f, -.02f, -.02f, .01f, .01f, .01f, .01f, .01f, .01f,   // x : sinus
        .00f, .03f, .06f, .07f, .07f, .08f, .09f, .09f, .06f,   // x : onde de 15 tours, cosinus
        .00f, -.05f, -.06f, -.12f, -.17f, -.22f, -.25f, -.26f, -.19f,   // x : sinus
        .00f, .08f, .10f, .13f, .16f, .20f, .23f, .25f, .21f,   // x : tremblement
        .81f, 1.10f, 1.12f, 1.07f, .94f, .65f, .73f, .72f, .64f,   // y : place
        -.01f, -.35f, -.32f, -.41f, -.34f, -.28f, -.45f, -.31f, -.23f,   // y : onde de 11 tours, cosinus
        .51f, .52f, .35f, -.03f, .02f, .04f, .01f, -.05f, .06f,   // y : sinus
        -.02f, -.09f, -.14f, -.48f, -.42f, -.22f, -.13f, -.11f, -.18f,   // y : onde de 15 tours, cosinus
        .00f, .30f, .36f, .18f, .22f, .22f, .23f, .14f, .06f,   // y : sinus
        .05f, .56f, .56f, .64f, .52f, .33f, .29f, .34f, .37f,   // y : tremblement
        -.52f, -.24f, -.13f, -.19f, -.34f, -.49f, -.59f, -.64f, -.56f,   // z : place
        -.00f, -.01f, .12f, .12f, .01f, .03f, .04f, .03f, .04f,   // z : onde de 11 tours, cosinus
        .02f, .25f, .18f, .13f, .14f, .17f, .18f, .20f, .15f,   // z : sinus
        .18f, -.17f, -.19f, -.41f, -.41f, -.32f, -.31f, -.25f, -.23f,   // z : onde de 15 tours, cosinus
        .01f, .22f, .20f, .12f, .10f, .03f, -.01f, -.05f, -.12f,   // z : sinus
        .00f, .34f, .37f, .35f, .31f, .23f, .21f, .22f, .21f,   // z : tremblement
    ];
    private static readonly int[] Knots = [0, 1, 2, 4, 6, 9, 12, 15, 18];
    private readonly float[] _shape = new float[18 * Size];
    /// <summary>Allure et départ de chaque tremblement : deux qui portent tout le fil, deux qui courent le long, un propre à chaque point.</summary>
    private readonly float[] _pace = new float[3 * (Size + 2) * 4], _slope = new float[3 * (Size + 2) * 4], _phase = new float[3 * (Size + 2) * 4], _own = new float[3 * Size * Size * 2];
    private readonly Vector3[] _strands = new Vector3[Size * Size];

    /// <summary>Valeurs données aux dessins ; les douze dernières sont pour l'allumage (<see cref="Ps3BootStage"/>).</summary>
    protected readonly float[] Values = new float[12 + Size * Size * 4 + 12];
    /// <summary>Présence des poussières, de 0 à 1.</summary>
    protected virtual float DustLevel => 1;
    /// <summary>Poussières : lieu et heure de naissance (x, y, z, secondes), et numéro de la vie en cours.</summary>
    private readonly float[] _grains = new float[Dust * 4];
    private readonly long[] _lives = new long[Dust];
    private readonly List<(double Born, int Grain, long Life)> _due = new();
    private readonly IntPtr _constants, _dust;
    private readonly Surface _points = new(), _light = new();
    private readonly bool _smooth;
    private readonly byte[][]? _months;
    private IntPtr _colour;
    private int _painted = -1;

    public Ps3Stage(IntPtr device, IntPtr context, Func<string, IntPtr> vertexShader, Func<string, IntPtr> pixelShader) : base(device, context, vertexShader, pixelShader)
    {
        _constants = Buffer(Values.Length);
        _dust = Buffer(_grains.Length);
        Array.Fill(_lives, long.MinValue);
        _smooth = CanSmooth(LightFormat);
        for (int row = 0; row < 18; row++)
            for (int n = 0, k = 0; n < Size; n++)
            {
                while (n > Knots[k + 1]) k++;
                float t = (n - Knots[k]) / (float)(Knots[k + 1] - Knots[k]);
                _shape[row * Size + n] = Shape[row * 9 + k] * (1 - t) + Shape[row * 9 + k + 1] * t;
            }
        var chance = new Random(1106);   // toujours la même vague : les deux fenêtres du fond doivent se raccorder
        for (int i = 0; i < _pace.Length; i++) (_pace[i], _slope[i], _phase[i]) = (.18f + .4f * chance.NextSingle(), i % 4 < 2 ? 0 : 1.2f * (chance.NextSingle() - .5f), MathF.Tau * chance.NextSingle());
        for (int i = 0; i < _own.Length; i += 2) (_own[i], _own[i + 1]) = (.2f + .5f * chance.NextSingle(), MathF.Tau * chance.NextSingle());
        _months = ConsoleFiles.Ps3() is { } folder ? Ps3Firmware.Colours(folder) : null;
    }

    /// <summary>Réglages du moment : la console en a quatre, tenus deux heures, et passe de l'un à l'autre en quatre heures.</summary>
    private static Mood At(double hour)
    {
        double from = (hour + 5) % 24;   // 0 : fin de la nuit profonde à 19 h, puis 4 h de glissement et 2 h de palier
        int step = (int)(from / 6);
        float t = (float)Ease(Math.Min(1, (from - step * 6) / 4));
        return step switch { 0 => Mood.Mix(Dusk, Night, t), 1 => Mood.Mix(Night, Dawn, t), 2 => Mood.Mix(Dawn, Day, t), _ => Mood.Mix(Day, Dusk, t) };
    }

    protected static double Ease(double t) => t * t * (3 - 2 * t);

    protected override void Resize()
    {
        Make(_light, Width, Height, LightFormat, mips: true);
        if (_smooth) Make(_points, Width, Height, LightFormat, samples: 4);
    }

    protected override unsafe void Paint(Vector4 toStage)
    {
        var now = Override ?? DateTime.Now;
        double seconds = (now - (Origin ??= now.Date)).TotalSeconds;
        var mood = At(now.TimeOfDay.TotalHours);
        // La couleur du fond change à la minute : elle est mélangée ici, une fois.
        int minute = (now.Month * 31 + now.Day) * 1440 + (int)now.TimeOfDay.TotalMinutes;
        if (minute != _painted)
        {
            Release(ref _colour);
            _colour = Picture(Colour(now), 64, 32);
            _painted = minute;
        }

        if (DustLevel > 0) Settle(seconds, mood);
        Weave(seconds, mood);
        fixed (float* v = Values)
        {
            var to = (Vector4*)v;
            float x = 2 / (toStage.X * Width), y = 2 / (toStage.Y * Height);
            to[0] = new(Focal * x * Math.Max(1, Width * toStage.X / 1920) /*élargie sur les écrans très larges*/, Focal * y, (960 - toStage.Z) * x - 1, 1 - (540 - toStage.W) * y);
            to[1] = new(mood.Glow, mood.Rim, mood.Force, (float)(seconds % Turn));
            to[2] = new(mood.Exposure, 1 / (mood.White * mood.White), DustLevel, 0);
            for (int i = 0; i < _strands.Length; i++) to[3 + i] = new(_strands[i], 0);
        }
        Update(_constants, Values);
        Constants(_constants, _dust);
        var target = _smooth ? _points : _light;
        Onto(target);
        Clear(target);
        Mix(AddBlend);
        Topology(5);
        Shaders("ps3-nappe-vs", "ps3-nappe");
        Paint(Steps * 2, Steps - 1);
        Topology(4);
        Shaders("ps3-poussiere-vs", "ps3-poussiere");
        if (DustLevel > 0) Paint(Dust * 6);
        if (_smooth) Resolve(_points, _light, LightFormat); else Reduce(_light);
    }

    /// <summary>Place les fils pour cet instant, vus de l'œil.</summary>
    private void Weave(double seconds, Mood mood)
    {
        double time = seconds * Pace;
        // Un tremblement par fil, mêlé à ceux des deux fils voisins.
        Span<float> alone = stackalloc float[3 * (Size + 2) * Size];
        for (int axis = 0; axis < 3; axis++)
            for (int r = 0; r < Size + 2; r++)
            {
                int k = (axis * (Size + 2) + r) * 4;
                double whole = .26 * (Math.Sin(_pace[k] * seconds + _phase[k]) + Math.Sin(_pace[k + 1] * seconds + _phase[k + 1]));
                for (int n = 0; n < Size; n++)
                    alone[(axis * (Size + 2) + r) * Size + n] = (float)(whole + .867 * (Math.Sin(_pace[k + 2] * seconds + _slope[k + 2] * n + _phase[k + 2]) + Math.Sin(_pace[k + 3] * seconds + _slope[k + 3] * n + _phase[k + 3])));
            }
        // Grille de 8 x 4 points soulevée par la houle : grandissante vers la droite, avec une bosse qui voyage et une torsion d'un bord à l'autre.
        Span<float> swell = stackalloc float[8 * 4];
        for (int i = 0; i < 8; i++)
        {
            double u = i / 8.0, bump = u - .8333 * (Math.Sin(.1 * time) + .2);
            double lift = .24 * (1 + Math.Tanh(u - .5)) * (Math.Sin(2 * time) + 3) * Math.Sin(7.85 * u - 2.5 * time - 1.25) + .5 * Math.Sin(.25 * time) + Math.Exp(-50 * bump * bump);
            for (int j = 0; j < 4; j++) swell[i * 4 + j] = (float)(lift + .125 * Math.Sin(time - 6.28 * j / 4));
        }
        var turn = Matrix4x4.CreateFromAxisAngle(Axis, mood.Angle * MathF.PI / 180);
        Span<float> at = stackalloc float[3], across = stackalloc float[4], deep = stackalloc float[4];
        for (int r = 0; r < Size; r++)
        {
            double u = r / 19.0 + time / 10;
            float c11 = (float)Math.Cos(11 * u), s11 = (float)Math.Sin(11 * u), c15 = (float)Math.Cos(15 * u), s15 = (float)Math.Sin(15 * u);
            for (int n = 0; n < Size; n++)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    int row = axis * 6 * Size + n, own = ((axis * Size + r) * Size + n) * 2, wire = (axis * (Size + 2) + r) * Size + n;
                    at[axis] = _shape[row] + _shape[row + Size] * c11 + _shape[row + 2 * Size] * s11 + _shape[row + 3 * Size] * c15 + _shape[row + 4 * Size] * s15
                        + _shape[row + 5 * Size] * (.424f * (alone[wire] + alone[wire + 2 * Size]) + .53f * alone[wire + Size] + .48f * (float)Math.Sin(_own[own] * seconds + _own[own + 1]));
                }
                // Déformation lissée par les seize points voisins de la grille.
                float x = Math.Clamp(at[0] / 5.67726f, 0, .999f) * 8, z = Math.Clamp(at[2], 0, .999f) * 4, push = 0, lifted = 0;
                int i = (int)x, j = (int)z;
                Weights(x - i, across);
                Weights(z - j, deep);
                for (int a = 0; a < 4; a++)
                {
                    int column = Math.Min(i + a, 7);
                    push += across[a] * ((1.3f * column / 8 + .2f) * column / 8 - .15f);
                    for (int b = 0; b < 4; b++) lifted += across[a] * deep[b] * swell[column * 4 + Math.Min(j + b, 3)];
                }
                _strands[r * Size + n] = Vector3.Transform(new Vector3(3.2f * at[0] + 18.1672f * (push - .2643f), mood.Height * (at[1] + lifted), mood.Depth * at[2]), turn) + Corner;
            }
        }
    }

    /// <summary>
    /// Fait naître les poussières dont l'heure est venue : sur le ruban tel qu'il était à cet instant. Elles y restent pendant qu'il s'éloigne.
    /// Tout découle de l'heure : les deux fenêtres du fond montrent les mêmes.
    /// </summary>
    private void Settle(double seconds, Mood mood)
    {
        _due.Clear();
        for (int i = 0; i < Dust; i++)
        {
            double lasting = 5.85 * (1 + .49 * (2 * Chance(i, 5.3f) - 1)), start = Chance(i, 1.7f) * 7, turn = seconds / lasting + start;
            long life = (long)Math.Floor(turn);
            if (life != _lives[i]) _due.Add(((life - start) * lasting, i, life));
        }
        if (_due.Count == 0) return;
        _due.Sort();
        Span<float> across = stackalloc float[4], along = stackalloc float[4];
        long woven = long.MinValue;
        foreach (var (born, grain, life) in _due)
        {
            long moment = (long)Math.Floor(born * 15);   // un ruban par quinzième de seconde suffit
            if (moment != woven) { Weave(moment / 15.0, mood); woven = moment; }
            float a = Chance(grain, life % 997) * 15.99f, b = Chance(life % 997, grain + .5f) * 15.99f;
            Weights(a - (int)a, across);
            Weights(b - (int)b, along);
            var p = Vector3.Zero;
            for (int r = 0; r < 4; r++)
                for (int n = 0; n < 4; n++) p += across[r] * along[n] * _strands[((int)a + r) * Size + (int)b + n];
            (_grains[grain * 4], _grains[grain * 4 + 1], _grains[grain * 4 + 2], _grains[grain * 4 + 3]) = (p.X, p.Y, p.Z, (float)((born % Turn + Turn) % Turn));
            _lives[grain] = life;
        }
        Update(_dust, _grains);
    }

    /// <summary>Même tirage que « Hasard » dans les dessins de la vague.</summary>
    private static float Chance(float x, float y)
    {
        x *= .1031f;
        y *= .1030f;
        x -= MathF.Floor(x);
        y -= MathF.Floor(y);
        float more = x * (y + 33.33f) + y * (x + 33.33f);
        x += more;
        y += more;
        float all = (x + y) * x;
        return all - MathF.Floor(all);
    }

    private static void Weights(float t, Span<float> to)
    {
        float g = 1 - t;
        (to[0], to[1], to[2], to[3]) = (g * g * g / 6, ((3 * t - 6) * t * t + 4) / 6, (((3 - 3 * t) * t + 3) * t + 1) / 6, t * t * t / 6);
    }

    protected IntPtr Light => _light.View;
    protected IntPtr Colours => _colour;
    protected override void Leave() => Read(_light.View, _colour);

    /// <summary>
    /// Fond à cette heure, comme la console le compose : les images du mois et du mois suivant (qui arrive peu à peu, par le haut), éclairées par un soleil
    /// qui traverse l'écran, assombries vers le haut, et mêlées à moitié aux images de nuit.
    /// </summary>
    private Half[] Colour(DateTime now)
    {
        var to = new Half[64 * 32 * 4];
        if (_months == null)
        {
            for (int i = 0; i < 64 * 32; i++)
                for (int c = 0; c < 3; c++) to[i * 4 + c] = (Half)(.0625 + 1.12 * Blue(i % 64 / 63.0, i / 64 / 31.0, c));
            return to;
        }
        int month = now.Month - 1, next = (month + 1) % 12;
        double hour = now.TimeOfDay.TotalHours, x = (hour - 12) / 12, day = 1200 * (1 + .15982 * x + .84018 * x * x * x), night = (hour + 12) % 24 * 100;
        double date = (now.Day - 1) * 30.0 / DateTime.DaysInMonth(now.Year, now.Month), far = (date - 15) * (date - 15), slope = .1 + far / 22.5;
        double share = hour < 5.16611 ? .5 + .5 * Ease(hour / 5.16611) : hour < 18.498 ? 1 : hour < 20.3312 ? 1 - .5 * Ease((hour - 18.498) / (20.3312 - 18.498)) : .5;
        double rich = .25 * (1 + Math.Tanh(.01 * (1800 - day))) * (1 + Math.Tanh(.01 * (day - 600)));
        for (int row = 0; row < 32; row++)
        {
            double v = 1 - (row + .5) / 32, coming = .5 - .5 * Math.Tanh(slope * (1 + v - .1 * date)), tint = 2 - Math.Exp(-6.4 * v * (1 - rich)) - .25 * Math.Exp(-.01 * far);
            for (int column = 0; column < 64; column++)
            {
                double u = (column + .5) / 64;
                var (halo, light) = Sky(day, u, v);
                var (moon, dim) = Sky(night, u, v);
                double sun = halo * light, dark = Math.Max(moon * dim, .486059), keep = (1.5 - halo) * tint;
                int from = ((31 - row) * 64 + column) * 4, at = (row * 64 + column) * 4;
                double Lit(byte[] picture, int c)
                {
                    double most = Math.Max(picture[from], Math.Max(picture[from + 1], picture[from + 2]));
                    return sun * (most - keep * (most - picture[from + c]));
                }
                for (int c = 0; c < 3; c++)
                {
                    double sunny = Lit(_months[month], 2 - c) * (1 - coming) + Lit(_months[next], 2 - c) * coming;
                    double starry = dark * (_months[12 + month][from + 2 - c] * (1 - coming) + _months[12 + next][from + 2 - c] * coming);
                    to[at + c] = (Half)((starry + (sunny - starry) * share) / 255);
                }
            }
        }
        return to;
    }

    /// <summary>Halo du soleil (ou de la lune) et lumière en un point, pour une heure comptée de 0 à 2400 ; il se lève à 600 et se couche à 1800.</summary>
    private static (double Halo, double Light) Sky(double time, double u, double v)
    {
        double angle = (time - 600) * Math.PI / 1200, cos = Math.Cos(angle), up = 1 + Math.Tanh(.005 * (time - 600));
        double x = u - .5 - .4 * cos, y = v - .05, far = u - .5 + .8 * cos, high = v - .99 * Math.Sin(angle);
        double halo = .6 + .2 * Math.Exp(-16 * y * y - 4 * x * x / (1 + Math.Exp(-.008 * (time - 1200) * (time - 1200)))) + .19 * Math.Exp(-10 * high * high - 8 * far * far);
        return (halo, .25 * up * (1 + Math.Tanh(.01 * (1800 - time))) * Math.Exp(-6.4 * v * (1 - .25 * up * (1 + Math.Tanh(.005 * (1800 - time))))));
    }

    /// <summary>Fond d'AstraHub quand l'utilisateur n'a pas de firmware.</summary>
    private static double Blue(double x, double y, int c)
    {
        double t = Math.Clamp((y * .8 + x * .25) / 1.05, 0, 1), dx = (x - .62) * 1.2, dy = (y - .62) * 2, glow = .55 * Math.Exp(-2.6 * Math.Sqrt(dx * dx + dy * dy));
        t = t * t * (3 - 2 * t);
        return c switch { 0 => .010 + .045 * t + .10 * glow, 1 => .045 + .195 * t + .30 * glow, _ => .15 + .37 * t + .52 * glow };
    }

    public override void Dispose()
    {
        Release(ref _colour);
        base.Dispose();
    }
}
