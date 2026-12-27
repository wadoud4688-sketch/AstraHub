using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

/// <summary>
/// Animations sans fin. Une animation retirée par BeginAnimation(…, null), ou remplacée par une autre, n'est pas arrêtée par
/// Windows : elle continue de tourner dans le vide, à chaque image, jusqu'au prochain ménage mémoire de .NET (mesuré : 17 ms
/// de travail par seconde sur l'accueil après une visite de Dyson). Ici, celle d'avant est vraiment arrêtée.
/// </summary>
internal static class Endless
{
    private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, AnimationClock>> Clocks = new();

    /// <summary>Lance l'animation à la place de celle qui tournait ; null l'arrête et rend sa valeur à la propriété.</summary>
    public static void Loop<T>(this T target, DependencyProperty property, AnimationTimeline? animation) where T : DependencyObject, IAnimatable
    {
        AnimationClock? before = null;
        if (Clocks.TryGetValue(target, out var own)) own.Remove(property, out before);
        if (animation == null) target.BeginAnimation(property, null);
        else
        {
            if (animation.RepeatBehavior == RepeatBehavior.Forever && !animation.IsFrozen && animation.ReadLocalValue(Timeline.DesiredFrameRateProperty) == DependencyProperty.UnsetValue)
                Timeline.SetDesiredFrameRate(animation, Motion.Calm);
            var clock = animation.CreateClock();
            if (animation.RepeatBehavior == RepeatBehavior.Forever) Clocks.GetOrCreateValue(target)[property] = clock;
            target.ApplyAnimationClock(property, clock);
        }
        before?.Controller?.Remove();
    }

    /// <summary>Animations sans fin en cours (contrôles).</summary>
    internal static int Count => Clocks.Sum(c => c.Value.Count);
}
