namespace AstraHub.Core;

public enum Pad { Up, Down, Left, Right, A, B, X, Y, LB, RB, Start, Back, LT, RT }

/// <summary>
/// De l'état brut d'une manette aux appuis : un appui par bouton pressé, directions tenues répétées à cadence régulière.
/// Le joystick et les gâchettes ont une marge entre l'appui et le relâchement : un doigt qui tremble sur la limite ne compte qu'une fois.
/// </summary>
internal sealed class PadInput
{
    /// <summary>Attente avant la première répétition d'une direction tenue, puis entre deux répétitions (ms).</summary>
    internal const double First = 380, Every = 110;
    private const double StickOn = 0.55, StickOff = 0.40;
    private const int TriggerOn = 120, TriggerOff = 80;

    private uint _held;
    private readonly double[] _next = new double[4];
    private Pad? _stick;
    private bool _lt, _rt;

    internal static uint Bit(Pad p) => 1u << (int)p;

    /// <summary>Direction du joystick gauche (haut et droite positifs), en bits de boutons.</summary>
    internal uint Stick(double x, double y)
    {
        double ax = Math.Abs(x), ay = Math.Abs(y);
        if (_stick is { } held)
        {
            // La direction choisie tient tant que le joystick n'est pas revenu vers le centre ou nettement parti sur l'autre axe.
            double along = held switch { Pad.Right => x, Pad.Left => -x, Pad.Up => y, _ => -y };
            double across = held is Pad.Left or Pad.Right ? ay : ax;
            if (along > StickOff && across < along * 1.35) return Bit(held);
        }
        _stick = Math.Max(ax, ay) <= StickOn ? null : ax > ay ? (x > 0 ? Pad.Right : Pad.Left) : (y > 0 ? Pad.Up : Pad.Down);
        return _stick is { } now ? Bit(now) : 0;
    }

    /// <summary>Gâchettes analogiques (0 à 255), en bits de boutons.</summary>
    internal uint Triggers(int left, int right)
    {
        _lt = left > (_lt ? TriggerOff : TriggerOn);
        _rt = right > (_rt ? TriggerOff : TriggerOn);
        return (_lt ? Bit(Pad.LT) : 0) | (_rt ? Bit(Pad.RT) : 0);
    }

    /// <summary>Boutons tenus à cet instant (<paramref name="now"/> en ms). Chaque appui ou répétition est transmis.</summary>
    internal void Step(uint down, double now, Action<Pad>? pressed)
    {
        uint before = _held;
        _held = down;
        for (var p = Pad.Up; p <= Pad.RT; p++)
        {
            if ((down & Bit(p)) == 0) continue;
            bool direction = p <= Pad.Right;
            if ((before & Bit(p)) == 0) { if (direction) _next[(int)p] = now + First; }
            else if (direction && now >= _next[(int)p])
            {
                // Calée sur l'échéance et non sur l'image en cours : la cadence ne dérive pas. Après un long arrêt, pas de rafale.
                double due = _next[(int)p] + Every;
                _next[(int)p] = due > now ? due : now + Every;
            }
            else continue;
            pressed?.Invoke(p);
        }
    }

    internal void Clear() { _held = 0; _stick = null; _lt = _rt = false; }
}
