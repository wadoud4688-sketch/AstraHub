using System.Windows;
using System.Windows.Media;

namespace AstraHub.Controls;

/// <summary>
/// Relief « verre liquide » des boutons, en mode Liquid Glass : ombre portée douce sous le bouton (couche Under), puis
/// par-dessus (couche Over) un ombrage bas qui bombe la surface, un reflet net en haut comme une lèvre de verre, et un
/// liseré lumineux qui accroche la lumière en haut à gauche et la renvoie en bas à droite.
/// Les pinceaux viennent du thème (LiquidSheen, LiquidShade, LiquidRim, LiquidDrop) : transparents dans les autres
/// modes, où l'élément ne dessine rien. Tout est dessiné dans OnRender, sans effet bitmap : aucun coût au défilement.
/// </summary>
public sealed class LiquidRelief : FrameworkElement
{
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(LiquidRelief),
        new FrameworkPropertyMetadata(new CornerRadius(10), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnderProperty = DependencyProperty.Register(
        nameof(Under), typeof(bool), typeof(LiquidRelief),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty SheenProperty = Brush("Sheen");
    private static readonly DependencyProperty ShadeProperty = Brush("Shade");
    private static readonly DependencyProperty RimProperty = Brush("Rim");
    private static readonly DependencyProperty DropProperty = Brush("Drop");

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(LiquidRelief), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public LiquidRelief()
    {
        IsHitTestVisible = false;
        Focusable = false;
        SetResourceReference(SheenProperty, "LiquidSheen");
        SetResourceReference(ShadeProperty, "LiquidShade");
        SetResourceReference(RimProperty, "LiquidRim");
        SetResourceReference(DropProperty, "LiquidDrop");
    }

    /// <summary>Arrondi du bouton (le plus grand des quatre coins est utilisé).</summary>
    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    /// <summary>Vrai : couche posée sous le bouton (ombre portée). Faux : couche posée sur le fond du bouton.</summary>
    public bool Under
    {
        get => (bool)GetValue(UnderProperty);
        set => SetValue(UnderProperty, value);
    }

    private static bool Visible(Brush? b) => b != null && !(b is SolidColorBrush s && s.Color.A == 0);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4) return;
        var c = CornerRadius;
        double r = Math.Min(Math.Max(Math.Max(c.TopLeft, c.TopRight), Math.Max(c.BottomLeft, c.BottomRight)), Math.Min(w, h) / 2);
        if (Under)
        {
            // Ombre portée : deux voiles décalés vers le bas, plus doux qu'un simple trait et sans effet bitmap.
            var drop = (Brush)GetValue(DropProperty);
            if (!Visible(drop)) return;
            dc.PushOpacity(0.55);
            dc.DrawRoundedRectangle(drop, null, new Rect(0.5, 2.5, w - 1, h - 0.5), r, r);
            dc.Pop();
            dc.DrawRoundedRectangle(drop, null, new Rect(1, 1.2, w - 2, h - 0.2), r, r);
            return;
        }
        var rim = (Brush)GetValue(RimProperty);
        if (!Visible(rim)) return;
        var shade = (Brush)GetValue(ShadeProperty);
        if (Visible(shade)) dc.DrawRoundedRectangle(shade, null, new Rect(0, 0, w, h), r, r);
        // Reflet : lèvre claire sur la moitié haute, arrondie comme la surface du verre.
        var sheen = (Brush)GetValue(SheenProperty);
        if (Visible(sheen) && h > 8)
        {
            double inset = Math.Min(2, h / 10), top = Math.Max(1, h * 0.52);
            double sr = Math.Max(0, r - inset);
            dc.DrawRoundedRectangle(sheen, null, new Rect(inset, inset * 0.6, w - 2 * inset, top), sr, sr);
        }
        var pen = new Pen(rim, 1);
        dc.DrawRoundedRectangle(null, pen, new Rect(0.5, 0.5, w - 1, h - 1), Math.Max(0, r - 0.5), Math.Max(0, r - 0.5));
    }
}
