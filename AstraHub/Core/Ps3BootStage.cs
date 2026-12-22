using System.Diagnostics;
using System.Numerics;

namespace AstraHub.Core;

/// <summary>
/// L'allumage de la PlayStation 3 : la vague sort du noir, une lampe passe devant le nom de la console, puis la couleur du mois monte et le nom s'efface.
/// Les images viennent du firmware de l'utilisateur (<see cref="Ps3Opening"/>) ; les instants et l'éclairage sont ceux de son script d'allumage.
/// La vague et le fond sont ceux du menu, qui les continue.
/// </summary>
internal sealed class Ps3BootStage : Ps3Stage
{
    /// <summary>Moment imposé par un banc de test, en secondes depuis le début.</summary>
    internal new static double? Override;
    /// <summary>Durée du script. Le son part au même instant que lui, et continue ensuite dans le menu.</summary>
    internal const double Seconds = 5.5;
    /// <summary>Instant de la vague au début de l'allumage : elle a alors la même forme que sur la console.</summary>
    internal static double Phase = 17151.75;
    private readonly Stopwatch _clock = new();
    private readonly IntPtr _names;
    private double _time;

    public Ps3BootStage(IntPtr device, IntPtr context, Func<string, IntPtr> vertexShader, Func<string, IntPtr> pixelShader, Ps3Opening opening) : base(device, context, vertexShader, pixelShader)
    {
        const int size = Ps3Opening.Width * Ps3Opening.Height;
        var all = new Half[size * 4];
        for (int i = 0; i < size; i++) (all[i * 4], all[i * 4 + 1], all[i * 4 + 2]) = ((Half)(opening.Logo[i] / 255f), (Half)(opening.Footer[i] / 255f), (Half)(opening.Halo[i] / 255f));
        _names = Picture(all, Ps3Opening.Width, Ps3Opening.Height);
    }

    public override bool Finished => (Override ?? _clock.Elapsed.TotalSeconds) >= Seconds;

    /// <summary>Les poussières arrivent avec le menu.</summary>
    protected override float DustLevel => Menu;
    private float Menu => (float)Ease(Part(4.3, 1.2));

    protected override void Paint(Vector4 toStage)
    {
        var now = Ps3Stage.Override ?? DateTime.Now;
        if (!_clock.IsRunning)
        {
            _clock.Start();
            Origin = now.AddSeconds(-Phase);
        }
        if (Override is { } forced) Origin = now.AddSeconds(-Phase - forced);
        _time = Math.Min(Override ?? _clock.Elapsed.TotalSeconds, Seconds);

        // La lampe vient de la gauche, s'allume devant le nom, puis repart vers le haut à droite.
        float comes = Part(1.5, 1.3), leaves = Curve(Part(4.3, 1.2), .8f), light = comes * (1 - leaves), halo = Curve(Part(2.55, .5), .1f) - Curve(Part(3.3, .5), .1f);
        var to = Values.AsSpan(Values.Length - 12);
        (to[0], to[1], to[2], to[3]) = (1.85f - 3 + 3 * comes + 2.25f * leaves, .5f + 1.5f * leaves, light, halo);
        (to[4], to[5], to[6], to[7]) = (.1f * light, 1 - .9f * light, 4 - 3.9f * light, Part(3.3, .5) * (1 - leaves));
        (to[8], to[9], to[10], to[11]) = (Part(1.95, 5), Part(.2, 3.3), Menu, Part(0, 1.5) * (1 - leaves));
        base.Paint(toStage);
    }

    /// <summary>Avancement d'un mouvement qui commence à cet instant et dure ce temps, de 0 à 1.</summary>
    private float Part(double from, double lasting) => (float)Math.Clamp((_time - from) / lasting, 0, 1);

    /// <summary>Courbe de Bézier du script : lente au départ, puis à l'arrivée (points de contrôle : x et 0, x et 1).</summary>
    private static float Curve(float t, float x)
    {
        float low = 0, high = 1;
        for (int i = 0; i < 20; i++)
        {
            float s = (low + high) / 2;
            if (3 * (1 - s) * s * x + s * s * s < t) low = s; else high = s;
        }
        return low * low * (3 - 2 * low);
    }

    protected override void Leave() => Read(Light, Colours, _names);

    public override void Dispose()
    {
        var names = _names;
        Com.Release(ref names);
        base.Dispose();
    }
}
