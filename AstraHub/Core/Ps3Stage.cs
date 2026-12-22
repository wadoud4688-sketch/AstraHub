using System.Numerics;
using static AstraHub.Core.Com;

namespace AstraHub.Core;

/// <summary>
/// Le fond du menu de la PlayStation 3 : la vague, calculée par la même formule que la console et avec ses réglages, ses poussières,
/// et la couleur du mois et de l'heure, lue en mémoire dans le firmware que l'utilisateur a installé dans RPCS3. Sans firmware, le fond est bleu.
/// </summary>
internal sealed class Ps3Stage : Stage
{
    /// <summary>Moment imposé par un banc de test.</summary>
    internal static DateTime? Override;
    private const int WaveVertices = 320 * 32 * 6, Dust = 2400, LightFormat = 26 /*R11G11B10_FLOAT*/;
    /// <summary>Vitesse de la houle (la console compte en images) et distance focale pour un champ de 71,8 degrés, en pixels de la scène.</summary>
    private const double Pace = .12;
    private static readonly float Focal = 540 / MathF.Tan(71.846f / 2 * MathF.PI / 180);
    private static readonly Vector3 Corner = new(-8.2f, -1.08844f, -6.40287f), Axis = Vector3.Normalize(new(-.994157f, .0867576f, .065364f));

    /// <summary>Réglages de la console pour un moment de la journée : inclinaison, hauteur et profondeur de la nappe, éclat, liseré.</summary>
    private readonly record struct Mood(float Angle, float Height, float Depth, float Glow, float Rim)
    {
        public static Mood Mix(Mood a, Mood b, float t) => new(a.Angle + (b.Angle - a.Angle) * t, a.Height + (b.Height - a.Height) * t, a.Depth + (b.Depth - a.Depth) * t, a.Glow + (b.Glow - a.Glow) * t, a.Rim + (b.Rim - a.Rim) * t);
    }
    private static readonly Mood Day = new(18.1208f, 1.2768f, 2.88782f, .701917f, .638971f), Dusk = new(18.1208f, 1.201f, 3, 1.06f, .501002f), Night = new(10, 1.201f, 3, .9f, .52f), Dawn = new(18.1208f, 1.2757f, 2.88939f, 1.12108f, .463044f);

    private readonly float[] _values = new float[24];
    private readonly IntPtr _constants;
    private readonly Surface _points = new(), _light = new();
    private readonly bool _smooth;
    private readonly byte[][]? _months;
    private IntPtr _colour;
    private int _painted = -1;

    public Ps3Stage(IntPtr device, IntPtr context, Func<string, IntPtr> vertexShader, Func<string, IntPtr> pixelShader) : base(device, context, vertexShader, pixelShader)
    {
        _constants = Buffer(_values.Length);
        _smooth = CanSmooth(LightFormat);
        _months = ConsoleFiles.Ps3() is { } folder ? Ps3Firmware.Colours(folder) : null;
    }

    /// <summary>Part de nuit (0 à 1), aux heures de la console, et réglages du moment.</summary>
    private static (float Night, Mood Mood) At(double hour)
    {
        if (hour < 5.16611) { float t = (float)(hour / 5.16611); return (1 - t, t < .5f ? Mood.Mix(Night, Dawn, t * 2) : Mood.Mix(Dawn, Day, t * 2 - 1)); }
        if (hour < 18.498) return (0, Day);
        if (hour < 20.3312) { float t = (float)((hour - 18.498) / (20.3312 - 18.498)); return (t, t < .5f ? Mood.Mix(Day, Dusk, t * 2) : Mood.Mix(Dusk, Night, t * 2 - 1)); }
        return (1, Night);
    }

    protected override void Resize()
    {
        Make(_light, Width, Height, LightFormat, mips: true);
        if (_smooth) Make(_points, Width, Height, LightFormat, samples: 4);
    }

    protected override unsafe void Paint(Vector4 toStage)
    {
        var now = Override ?? DateTime.Now;
        double seconds = now.TimeOfDay.TotalSeconds;
        var (night, mood) = At(now.TimeOfDay.TotalHours);
        // La couleur du fond change à la minute : elle est mélangée ici, une fois.
        int minute = (now.Month * 31 + now.Day) * 1440 + (int)(seconds / 60);
        if (minute != _painted)
        {
            Release(ref _colour);
            _colour = Picture(Colour(now, night), 64, 32);
            _painted = minute;
        }

        var turn = Matrix4x4.CreateFromAxisAngle(Axis, mood.Angle * MathF.PI / 180);
        fixed (float* v = _values)
        {
            var to = (Vector4*)v;
            to[0] = new((float)(seconds * Pace), mood.Height, mood.Depth, Math.Max(1, Width * toStage.X / 1920));
            to[1] = new(turn.M11, turn.M21, turn.M31, Corner.X);
            to[2] = new(turn.M12, turn.M22, turn.M32, Corner.Y);
            to[3] = new(turn.M13, turn.M23, turn.M33, Corner.Z);
            float x = 2 / (toStage.X * Width), y = 2 / (toStage.Y * Height);
            to[4] = new(Focal * x, Focal * y, (960 - toStage.Z) * x - 1, 1 - (540 - toStage.W) * y);
            to[5] = new(mood.Glow, mood.Rim, 1, (float)(seconds % 86400));
        }
        Update(_constants, _values);
        Constants(_constants);
        var target = _smooth ? _points : _light;
        Onto(target);
        Clear(target);
        Mix(AddBlend);
        Topology(4);
        Shaders("ps3-nappe-vs", "ps3-nappe");
        Paint(WaveVertices);
        Shaders("ps3-poussiere-vs", "ps3-poussiere");
        Paint(Dust * 6);
        if (_smooth) Resolve(_points, _light, LightFormat); else Reduce(_light);
    }

    protected override void Leave() => Read(_light.View, _colour);

    /// <summary>Couleur du mois à cette heure ; d'un mois à l'autre, elle glisse en 2,7 jours comme sur la console.</summary>
    private Half[] Colour(DateTime now, float night)
    {
        const double spread = 2.68038;
        int month = now.Month - 1, other = month;
        double day = now.Day - 1 + now.TimeOfDay.TotalDays, left = DateTime.DaysInMonth(now.Year, now.Month) - day, share = 0;
        if (day < spread / 2) (other, share) = ((month + 11) % 12, .5 - day / spread);
        else if (left < spread / 2) (other, share) = ((month + 1) % 12, .5 - left / spread);
        var to = new Half[64 * 32 * 4];
        for (int i = 0; i < 64 * 32; i++)
            for (int c = 0; c < 3; c++)
            {
                double v;
                if (_months == null) v = Blue(i % 64 / 63.0, i / 64 / 31.0, c);
                else
                {
                    double In(int m) => _months[m][i * 4 + 2 - c] * (1 - night) + _months[12 + m][i * 4 + 2 - c] * night;
                    v = (In(month) * (1 - share) + In(other) * share) / 255;
                }
                to[i * 4 + c] = (Half)v;
            }
        return to;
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
