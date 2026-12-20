using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AstraHub.Controls;

/// <summary>Ancien trait, conservé exclusivement pour la référence du banc de survol.</summary>
public sealed class InteractionLine : Border
{
    public static readonly DependencyProperty ActiveProperty = DependencyProperty.Register(
        nameof(Active), typeof(bool), typeof(InteractionLine),
        new PropertyMetadata(false, (d, e) => ((InteractionLine)d).Reveal((bool)e.NewValue)));
    public bool Active { get => (bool)GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }

    public InteractionLine()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Bottom;
        Height = 2;
        Margin = new Thickness(7, 0, 7, 2);
        CornerRadius = new CornerRadius(1);
        RenderTransformOrigin = new Point(.5, .5);
        RenderTransform = new ScaleTransform(0, 1);
    }

    private void Reveal(bool active)
    {
        var scale = (ScaleTransform)RenderTransform;
        double from = scale.ScaleX;
        scale.ScaleX = active ? 1 : 0;
        DoubleAnimation? motion = null;
        if (IsVisible && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
            motion = new DoubleAnimation(from, scale.ScaleX, TimeSpan.FromMilliseconds(active ? 150 : 100))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
    }
}
