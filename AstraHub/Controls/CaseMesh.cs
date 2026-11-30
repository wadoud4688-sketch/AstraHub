using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace AstraHub.Controls;

/// <summary>
/// Forme d'un boîtier réel, en fraction de sa largeur : proportions, épaisseur, rayon des coins, arrondi des arêtes,
/// liserés de plastique autour de la jaquette (côté ouverture, haut et bas), encoche pour le pouce (longueur, profondeur).
/// </summary>
public record CaseShape(double Aspect, double Depth, double Corner, double Bevel, double RimOpen, double RimVertical, double NotchLength, double NotchDepth);

/// <summary>
/// Maillage 3D d'un boîtier : le contour (coins arrondis, encoche sur la coque avant) est balayé le long d'un profil aux
/// arêtes arrondies, de la face (z = 0) au dos (z = −épaisseur). La tranche (côté gauche, hauteur de la jaquette) est un
/// maillage à part, pour recevoir l'image officielle ; le reste est le plastique du boîtier.
/// </summary>
public static class CaseMesh
{
    private record struct OutlinePoint(Point P, Vector N, bool Spine, double V);

    /// <summary>Contour du boîtier, sens trigonométrique vu de face, avec la normale extérieure de chaque point.</summary>
    private static List<OutlinePoint> Outline(CaseShape s, double h, bool notch)
    {
        double R = Math.Min(s.Corner, Math.Min(0.25, h / 4)), x0 = -0.5, x1 = 0.5, y0 = -h / 2, y1 = h / 2;
        double insertTop = y1 - s.RimVertical, insertBottom = y0 + s.RimVertical;
        var pts = new List<OutlinePoint>();
        void Arc(double cx, double cy, double from, double to)
        {
            const int steps = 6;
            for (int i = 0; i <= steps; i++)
            {
                double a = (from + (to - from) * i / steps) * Math.PI / 180;
                var n = new Vector(Math.Cos(a), Math.Sin(a));
                pts.Add(new(new Point(cx + R * n.X, cy + R * n.Y), n, false, 0));
            }
        }
        // Coin haut-gauche, puis tranche (côté gauche) : plastique au-dessus et au-dessous de la jaquette.
        Arc(x0 + R, y1 - R, 90, 180);
        var left = new Vector(-1, 0);
        pts.Add(new(new Point(x0, Math.Max(insertTop, y0 + R)), left, false, 0));
        pts.Add(new(new Point(x0, insertTop), left, true, 0));
        pts.Add(new(new Point(x0, insertBottom), left, true, 1));
        pts.Add(new(new Point(x0, Math.Min(insertBottom, y1 - R)), left, false, 1));
        Arc(x0 + R, y0 + R, 180, 270);
        Arc(x1 - R, y0 + R, 270, 360);
        // Côté d'ouverture, de bas en haut : encoche pour le pouce au milieu (coque avant seulement).
        const int notchSteps = 12;
        double nl = Math.Min(s.NotchLength, h - 4 * R) / 2;
        var right = new Vector(1, 0);
        // Fente pour le pouce : rectangulaire (profondeur constante), aux angles juste adoucis. Boîtier sans fente : côté droit.
        if (nl > 0.001 && s.NotchDepth > 0)
        {
            double edge = Math.Min(nl * 0.16, s.NotchDepth * 1.5);         // largeur de l'adoucissement à chaque bout
            var slot = new List<Point>();
            for (int i = 0; i <= notchSteps; i++)
            {
                double y = -nl + 2 * nl * i / notchSteps;
                double fromEnd = nl - Math.Abs(y);                         // distance au bout de la fente
                double depth = fromEnd >= edge ? 1 : 0.5 - 0.5 * Math.Cos(Math.PI * fromEnd / edge);
                slot.Add(new Point(x1 - (notch ? s.NotchDepth * depth : 0), y));
            }
            for (int i = 0; i < slot.Count; i++)
            {
                // Normale extérieure : perpendiculaire à la courbe (voisins), vers la droite.
                var d = slot[Math.Min(i + 1, slot.Count - 1)] - slot[Math.Max(i - 1, 0)];
                var n = notch ? new Vector(d.Y, -d.X) : right;
                if (n.Length < 1e-9) n = right; else n.Normalize();
                if (n.X < 0) n = -n;
                pts.Add(new(slot[i], n, false, 0));
            }
        }
        Arc(x1 - R, y1 - R, 0, 90);
        return pts;
    }

    /// <summary>Bandes par arrondi d'arête (quart de cercle) : 4 bandes de 22,5°, la moitié (45°) marque le pli de la jaquette.</summary>
    private const int BevelSteps = 4;

    /// <summary>Profil des arêtes : (retrait vers l'intérieur, z) de la face au dos, arrondi aux deux bords.</summary>
    private static List<(double Inset, double Z, bool Front)> Profile(CaseShape s)
    {
        double b = Math.Min(s.Bevel, s.Depth / 3), d = s.Depth;
        var rows = new List<(double, double, bool)>();
        // L'arrondi avant reste entier : la fente est creusée dans la bordure d'ouverture, sous l'arrondi, sans toucher la face.
        for (int i = 0; i <= BevelSteps; i++) { double a = i * 90.0 / BevelSteps * Math.PI / 180; rows.Add((b * (1 - Math.Sin(a)), -b * (1 - Math.Cos(a)), false)); }
        rows.Add((0, -b - s.NotchDepth * 0.5, true));       // bord avant de la fente : léger chanfrein de moulage
        rows.Add((0, -d / 2 + 0.0015, true));                // jointure des deux coques : la fente continue des deux côtés
        rows.Add((0, -d / 2 - 0.0015, true));
        rows.Add((0, -d + b + s.NotchDepth * 0.5, true));   // bord arrière de la fente
        for (int i = BevelSteps; i >= 0; i--) { double a = i * 90.0 / BevelSteps * Math.PI / 180; rows.Add((b * (1 - Math.Sin(a)), -d + b * (1 - Math.Cos(a)), false)); }
        return rows;
    }

    /// <summary>
    /// Maillages des côtés : tranche (image officielle), plastique (dessus, dessous, côté d'ouverture, liserés), et les deux
    /// arrondis côté tranche : la jaquette y passe d'un seul tenant, comme le papier plié sous le plastique. L'arrondi avant
    /// reçoit donc la suite de la face (coordonnées de texture de la face), l'arrondi arrière la suite du dos, et l'image de
    /// la tranche couvre la partie droite entre les deux.
    /// </summary>
    public static (MeshGeometry3D Spine, MeshGeometry3D Plastic, MeshGeometry3D FrontWrap, MeshGeometry3D BackWrap) Walls(CaseShape s, double h)
    {
        var withNotch = Outline(s, h, true);
        var plain = Outline(s, h, false);
        var profile = Profile(s);
        // Paramètre u le long du profil (0 = face, 1 = dos), proportionnel à la longueur.
        var lengths = new double[profile.Count];
        for (int j = 1; j < profile.Count; j++)
            lengths[j] = lengths[j - 1] + Math.Sqrt(Math.Pow(profile[j].Inset - profile[j - 1].Inset, 2) + Math.Pow(profile[j].Z - profile[j - 1].Z, 2));
        double total = lengths[^1];
        // Vue à travers le plastique clair de l'arrondi : la face jusqu'au pli de la jaquette (mi-arrondi, 45°), puis la
        // tranche jusqu'au pli arrière, puis le dos. Une moitié d'arrondi : BevelSteps / 2 bandes.
        int half = BevelSteps / 2, frontBevelEnd = half, backBevelStart = profile.Count - 1 - half;
        double spineStart = lengths[frontBevelEnd], spineEnd = lengths[backBevelStart];

        var spine = new MeshGeometry3D { Positions = new(), TextureCoordinates = new(), TriangleIndices = new() };
        var plastic = new MeshGeometry3D { Positions = new(), TextureCoordinates = new(), TriangleIndices = new() };
        var frontWrap = new MeshGeometry3D { Positions = new(), TextureCoordinates = new(), TriangleIndices = new() };
        var backWrap = new MeshGeometry3D { Positions = new(), TextureCoordinates = new(), TriangleIndices = new() };
        Point FaceUv(Point3D p) => new(p.X + 0.5, (h / 2 - p.Y) / h);
        Point BackUv(Point3D p) => new(0.5 - p.X, (h / 2 - p.Y) / h);
        Point3D Pos(int i, int j)
        {
            var o = profile[j].Front ? withNotch[i] : plain[i];
            var p = o.P - o.N * profile[j].Inset;
            return new Point3D(p.X, p.Y, profile[j].Z);
        }
        int n = withNotch.Count;
        // Rangée par rangée (face → dos) : le plastique est semi-transparent, un ordre de dessin constant évite les
        // facettes qui se masquent un segment sur deux (tirets dans la fente).
        for (int j = 0; j < profile.Count - 1; j++)
        for (int i = 0; i < n; i++)
        {
            int k = (i + 1) % n;
            bool isSpine = withNotch[i].Spine && withNotch[k].Spine;
            bool wrapFront = isSpine && j < frontBevelEnd, wrapBack = isSpine && j >= backBevelStart;
            var mesh = wrapFront ? frontWrap : wrapBack ? backWrap : isSpine ? spine : plastic;
            {
                int start = mesh.Positions.Count;
                var quad = new[] { Pos(i, j), Pos(k, j), Pos(k, j + 1), Pos(i, j + 1) };
                foreach (var p in quad) mesh.Positions.Add(p);
                double u0 = lengths[j] / total, u1 = lengths[j + 1] / total;
                if (wrapFront || wrapBack)
                {
                    // Suite de la face (ou du dos) sur l'arrondi : mêmes coordonnées que la surface plane, sans couture.
                    foreach (var p in quad) mesh.TextureCoordinates.Add(wrapFront ? FaceUv(p) : BackUv(p));
                }
                else if (isSpine)
                {
                    // Image de la tranche sur la partie droite, entre les deux arrondis.
                    u0 = (lengths[j] - spineStart) / (spineEnd - spineStart);
                    u1 = (lengths[j + 1] - spineStart) / (spineEnd - spineStart);
                    // La tranche touche la face par son bord droit (comme dans le scan complet) : u image = 1 côté face.
                    mesh.TextureCoordinates.Add(new Point(1 - u0, withNotch[i].V)); mesh.TextureCoordinates.Add(new Point(1 - u0, withNotch[k].V));
                    mesh.TextureCoordinates.Add(new Point(1 - u1, withNotch[k].V)); mesh.TextureCoordinates.Add(new Point(1 - u1, withNotch[i].V));
                }
                else
                {
                    mesh.TextureCoordinates.Add(new Point(u0, 0)); mesh.TextureCoordinates.Add(new Point(u0, 1));
                    mesh.TextureCoordinates.Add(new Point(u1, 1)); mesh.TextureCoordinates.Add(new Point(u1, 0));
                }
                // Contour en sens trigonométrique : (i, k, k+1) tourne vers l'extérieur.
                foreach (int t in new[] { 0, 2, 1, 0, 3, 2 }) mesh.TriangleIndices.Add(start + t);
            }
        }
        return (spine, plastic, frontWrap, backWrap);
    }

    /// <summary>
    /// Face (z = 0) ou dos (z = −épaisseur) à la forme exacte de la partie plane du boîtier (coins arrondis, fente) : un
    /// éventail de triangles depuis le centre, sans pixels transparents qui masqueraient le plastique derrière.
    /// </summary>
    public static MeshGeometry3D FacePolygon(CaseShape s, double h, bool back)
    {
        double b = Math.Min(s.Bevel, s.Depth / 3), z = back ? -s.Depth : 0;
        var pts = Outline(s, h, notch: false).Select(o => o.P - o.N * b).ToList();   // la fente ne touche ni la face ni le dos
        var mesh = new MeshGeometry3D { Positions = new(), TextureCoordinates = new(), TriangleIndices = new() };
        // Coordonnées de texture : la surface dessinée couvre le boîtier entier ; le dos est vu de derrière (image retournée).
        Point Uv(Point p) => new(back ? 0.5 - p.X : p.X + 0.5, (h / 2 - p.Y) / h);
        mesh.Positions.Add(new Point3D(0, 0, z));
        mesh.TextureCoordinates.Add(Uv(new Point(0, 0)));
        foreach (var p in pts)
        {
            mesh.Positions.Add(new Point3D(p.X, p.Y, z));
            mesh.TextureCoordinates.Add(Uv(p));
        }
        for (int i = 1; i <= pts.Count; i++)
        {
            int j = i % pts.Count + 1;
            // Contour en sens trigonométrique vu de face : (centre, i, j) regarde vers l'avant ; inversé pour le dos.
            if (back) { mesh.TriangleIndices.Add(0); mesh.TriangleIndices.Add(j); mesh.TriangleIndices.Add(i); }
            else { mesh.TriangleIndices.Add(0); mesh.TriangleIndices.Add(i); mesh.TriangleIndices.Add(j); }
        }
        return mesh;
    }

    /// <summary>Plan de la face (z = 0) ou du dos (z = −épaisseur) ; le dos est vu de derrière (image retournée).</summary>
    public static MeshGeometry3D Plane(double h, double z, bool back)
    {
        return new MeshGeometry3D
        {
            Positions = new Point3DCollection { new(-0.5, h / 2, z), new(0.5, h / 2, z), new(0.5, -h / 2, z), new(-0.5, -h / 2, z) },
            TextureCoordinates = back
                ? new PointCollection { new(1, 0), new(0, 0), new(0, 1), new(1, 1) }
                : new PointCollection { new(0, 0), new(1, 0), new(1, 1), new(0, 1) },
            TriangleIndices = back ? new Int32Collection { 0, 1, 2, 0, 2, 3 } : new Int32Collection { 0, 3, 2, 0, 2, 1 },
        };
    }

    /// <summary>
    /// Contour plat de la face (en pixels de la surface dessinée) : la partie plane, en retrait de l'arrondi des arêtes.
    /// <paramref name="mirror"/> : pour le dos, vu de derrière.
    /// </summary>
    public static Geometry FaceClip(CaseShape s, double widthPx, double heightPx, bool notch, bool mirror, bool inset = true)
    {
        double h = heightPx / widthPx, b = inset ? Math.Min(s.Bevel, s.Depth / 3) : 0;
        var pts = Outline(s, h, notch).Select(o => o.P - o.N * b).ToList();
        var figure = new PathFigure { IsClosed = true, IsFilled = true };
        Point Px(Point p) => new((mirror ? 0.5 - p.X : p.X + 0.5) * widthPx, (h / 2 - p.Y) * widthPx);
        figure.StartPoint = Px(pts[0]);
        foreach (var p in pts.Skip(1)) figure.Segments.Add(new LineSegment(Px(p), true));
        var geometry = new PathGeometry(new[] { figure });
        geometry.Freeze();
        return geometry;
    }
}
