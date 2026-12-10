using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AstraHub.Controls;

/// <summary>
/// Icône du Labo : une fiole d'Erlenmeyer découpée dans la tuile arrondie des icônes du haut, avec son liquide (surface en
/// vague) et deux bulles. Mêmes couleurs que les autres icônes (dégradé d'accent), sans animation permanente.
/// </summary>
public static class LabIcon
{
    public const string Data =
        "F0 M30,0 H70 A30,30 0 0 1 100,30 V70 A30,30 0 0 1 70,100 H30 A30,30 0 0 1 0,70 V30 A30,30 0 0 1 30,0 Z "
        + "M37,14 H63 V21 H58 V40 L79,74 A8,8 0 0 1 72,86 H28 A8,8 0 0 1 21,74 L42,40 V21 H37 Z "
        + "M33,64 Q41.5,60 50,64 T67,64 L74.5,76 A4,4 0 0 1 71,82 H29 A4,4 0 0 1 25.5,76 Z "
        + "M43,53 A4,4 0 1 0 51,53 A4,4 0 1 0 43,53 Z "
        + "M52.4,44 A2.6,2.6 0 1 0 57.6,44 A2.6,2.6 0 1 0 52.4,44 Z";

    /// <summary>Icône carrée de la taille voulue (en pixels).</summary>
    public static FrameworkElement Create(double size)
    {
        var path = new System.Windows.Shapes.Path { Data = Geometry.Parse(Data), Stretch = Stretch.Uniform };
        path.SetResourceReference(Shape.FillProperty, "AccentGradient");
        var edge = new Border { CornerRadius = new CornerRadius(size * 0.3), BorderThickness = new Thickness(1) };
        edge.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        return new Grid { Width = size, Height = size, Children = { path, edge }, SnapsToDevicePixels = true };
    }
}
