using System.Windows;
using System.Windows.Media;
using AstraHub.Core;

namespace AstraHub.Controls;

/// <summary>Batterie de la manette dans l'en-tête du mode canapé : quatre barres, rouge quand elle est faible, un éclair en charge.</summary>
public sealed class PadCharge : FrameworkElement
{
    private static readonly Pen Line = Frozen(new Pen(Brushes.White, 2));
    private static readonly Brush Low = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5A)));
    private static readonly Pen LowLine = Frozen(new Pen(Low, 2));
    private static readonly Geometry Bolt = Frozen(Geometry.Parse("M 23,2 L 14,13 L 20,13 L 17,22 L 27,10 L 21,10 Z"));
    private static readonly Pen Gap = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x0A, 0x0B, 0x0D)), 3) { LineJoin = PenLineJoin.Round });
    private PadPower? _pad;

    public PadCharge() { Width = 46; Height = 24; }

    /// <summary>État de la batterie. Inconnue, ou manette branchée par câble : rien.</summary>
    public void Show(PadPower? pad)
    {
        _pad = pad;
        Visibility = pad == null || pad.Wired ? Visibility.Collapsed : Visibility.Visible;
        InvalidateVisual();
    }

    /// <summary>Barres allumées, de 0 à 4 : une batterie presque vide en garde une.</summary>
    internal static int Bars(PadPower pad) => Math.Clamp((int)Math.Ceiling(pad.Fill * 4 - .05), 1, 4);

    protected override void OnRender(DrawingContext dc)
    {
        if (_pad is not { } pad) return;
        dc.DrawRoundedRectangle(null, pad.Low ? LowLine : Line, new Rect(1, 1, 39, 22), 5, 5);
        dc.DrawRoundedRectangle(pad.Low ? Low : Brushes.White, null, new Rect(42.5, 8, 3, 8), 1.4, 1.4);
        int bars = Bars(pad);
        for (int i = 0; i < bars; i++) dc.DrawRoundedRectangle(pad.Low ? Low : Brushes.White, null, new Rect(5 + i * 8, 5, 6.4, 14), 1.4, 1.4);
        if (!pad.Charging) return;
        dc.DrawGeometry(null, Gap, Bolt);   // l'éclair se détache des barres
        dc.DrawGeometry(Brushes.White, null, Bolt);
    }

    private static T Frozen<T>(T thing) where T : Freezable { thing.Freeze(); return thing; }
}
