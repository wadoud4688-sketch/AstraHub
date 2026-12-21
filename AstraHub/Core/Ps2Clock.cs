using System.Numerics;

namespace AstraHub.Core;

/// <summary>
/// L'horloge qui tourne au fond du menu de la PlayStation 2, à l'heure du PC. Douze prismes forment un cadran : celui de l'heure
/// en cours est allumé et se vide au fil de l'heure ; le cadran fait un tour par minute autour de ce prisme. Sept sphères partent
/// ensemble de l'aiguille des heures à chaque minute, la première fait un tour par minute, la dernière sept : elles se regroupent
/// par deux à la 30e seconde, par trois à la 20e, par quatre à la 15e…
/// Calculée ici une fois par image ; la carte graphique (Assets/scenes/ps2.hlsl) ne fait que la dessiner.
/// </summary>
internal static unsafe class Ps2Clock
{
    public const int Rods = 12, Orbs = 7, TrailPoints = 8;
    /// <summary>Valeurs écrites : 2 x 4 par prisme (les deux bouts ; largeur, allumé, reste de l'heure, rang), 4 par point de traînée, 4 par sphère (cercle qui contient sa traînée).</summary>
    public const int Floats = (Rods * 2 + Orbs * TrailPoints + Orbs) * 4;
    private static readonly Vector2 Centre = new(1476, 417);   // milieu de la boîte 3D
    private const float Inner = 292, Outer = 446, HalfWidth = 21, Eye = 1500;

    /// <summary>Heure imposée par un banc de test.</summary>
    internal static DateTime? Override;

    /// <param name="arrival">Arrivée dans le menu, de 0 à 1 : tout converge vers sa place.</param>
    public static void Fill(float* to, double arrival)
    {
        var now = Override ?? DateTime.Now;
        double second = now.TimeOfDay.TotalSeconds % 60, hourPart = now.TimeOfDay.TotalSeconds % 3600 / 3600;
        float settled = 1 - MathF.Pow(1 - (float)arrival, 3);
        int hour = now.Hour % Rods;
        // L'aiguille des heures sert d'axe : le cadran est de face à 0 et 30 s, par la tranche à 15 et 45 s.
        Vector3 hand = Around(hour), side = new(-hand.Y, hand.X, 0);
        float turn = (float)(2 * Math.PI * second / 60) + (1 - settled) * 2.4f, away = 1500 * (1 - settled);
        var face = side * MathF.Cos(turn) + new Vector3(0, 0, 1) * MathF.Sin(turn);

        Span<(float Depth, int Rod)> order = stackalloc (float, int)[Rods];
        Span<Vector3> way = stackalloc Vector3[Rods];
        for (int i = 0; i < Rods; i++)
        {
            float angle = (i - hour) * MathF.PI / 6;
            way[i] = hand * MathF.Cos(angle) + face * MathF.Sin(angle);
            order[i] = (-way[i].Z, i);
        }
        order.Sort((a, b) => a.Depth.CompareTo(b.Depth));   // les plus loin d'abord
        foreach (var (_, rod) in order)
        {
            Vector3 a = Project(way[rod] * (Inner + away * 0.6f)), b = Project(way[rod] * (Outer + away));
            // Prisme pointé droit vers l'écran (15 et 45 s) : sans longueur, il n'aurait plus de direction et couvrirait tout.
            Vector2 start = new(a.X, a.Y), along = new Vector2(b.X, b.Y) - start;
            if (along.Length() < 2) along = new Vector2(hand.X, hand.Y) * 2;
            (to[0], to[1], to[2], to[3]) = (start.X, start.Y, start.X + along.X, start.Y + along.Y);
            (to[4], to[5], to[6], to[7]) = (HalfWidth * (a.Z + b.Z) / 2, rod == hour ? 1 : 0, (float)(1 - hourPart), rod);
            to += 8;
        }

        float* zones = to + Orbs * TrailPoints * 4;
        float radius = (float)(236 + 104 * hourPart) * (4 - 3 * settled);   // petite au début de l'heure, grande à la fin
        for (int j = 0; j < Orbs; j++)
        {
            float tilt = 0.50f + 0.05f * j, at = (float)((j + 1) * 2 * Math.PI * second / 60);
            var other = side * MathF.Cos(tilt) + new Vector3(0, 0, 1) * MathF.Sin(tilt);
            Vector2 low = new(float.MaxValue), high = new(float.MinValue);
            float near = 0;
            for (int k = 0; k < TrailPoints; k++)
            {
                float angle = at - k * 0.095f;
                var p = Project((hand * MathF.Cos(angle) + other * MathF.Sin(angle)) * radius);
                (to[0], to[1], to[2], to[3]) = (p.X, p.Y, p.Z, 0);
                to += 4;
                low = Vector2.Min(low, new(p.X, p.Y));
                high = Vector2.Max(high, new(p.X, p.Y));
                near = Math.Max(near, p.Z);
            }
            var middle = (low + high) / 2;
            (zones[0], zones[1], zones[2], zones[3]) = (middle.X, middle.Y, (high - low).Length() / 2 + 150 * near, 0);
            zones += 4;
        }
    }

    /// <summary>Direction d'une heure sur le cadran, vu de face (y vers le bas).</summary>
    private static Vector3 Around(int hour)
    {
        var (s, c) = MathF.SinCos(hour * MathF.PI / 6);
        return new(s, -c, 0);
    }

    private static Vector3 Project(Vector3 p)
    {
        float scale = Eye / Math.Max(200, Eye + p.Z);
        return new(Centre.X + p.X * scale, Centre.Y + p.Y * scale, scale);
    }
}
