using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace AstraHub.Controls;

/// <summary>
/// Pochette en 3D : l'image est posée sur un plan vu en perspective, qui s'incline vers la souris quand on survole
/// la carte, se rapproche légèrement et porte un reflet de lumière qui suit le pointeur. Au repos, le plan est
/// exactement de face : la pochette s'affiche pixel pour pixel comme une image ordinaire.
/// <para>Avec <see cref="Depth"/> et <see cref="EdgeBrush"/>, la pochette devient un boîtier : ses tranches (couleur
/// de la console) apparaissent quand il s'incline. <see cref="Idle"/> le fait flotter doucement même sans souris.</para>
/// </summary>
public class TiltCover : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageSource), typeof(TiltCover),
        new PropertyMetadata(null, (d, e) => ((TiltCover)d).OnSourceChanged(e.OldValue != null && e.NewValue != null)));
    public static readonly DependencyProperty HoverTargetProperty = DependencyProperty.Register(nameof(HoverTarget), typeof(UIElement), typeof(TiltCover),
        new PropertyMetadata(null, (d, e) =>
        {
            var cover = (TiltCover)d;
            if (cover.IsLoaded) cover.Track((UIElement?)e.NewValue);
        }));
    public static readonly DependencyProperty EdgeBrushProperty = DependencyProperty.Register(nameof(EdgeBrush), typeof(Brush), typeof(TiltCover),
        new PropertyMetadata(null, (d, _) => ((TiltCover)d).UpdateEdges()));
    public static readonly DependencyProperty IdleProperty = DependencyProperty.Register(nameof(Idle), typeof(bool), typeof(TiltCover),
        new PropertyMetadata(false, (d, _) => ((TiltCover)d).UpdateIdle()));
    public static readonly DependencyProperty SpineSourceProperty = DependencyProperty.Register(nameof(SpineSource), typeof(ImageSource), typeof(TiltCover),
        new PropertyMetadata(null, (d, _) => ((TiltCover)d).UpdateEdges()));
    public static readonly DependencyProperty BackSourceProperty = DependencyProperty.Register(nameof(BackSource), typeof(ImageSource), typeof(TiltCover),
        new PropertyMetadata(null, (d, _) => ((TiltCover)d).UpdateEdges()));
    public static readonly DependencyProperty PlasticBrushProperty = DependencyProperty.Register(nameof(PlasticBrush), typeof(Brush), typeof(TiltCover),
        new PropertyMetadata(null, (d, _) => ((TiltCover)d).UpdateEdges()));
    public static readonly DependencyProperty DepthProperty = DependencyProperty.Register(nameof(Depth), typeof(double), typeof(TiltCover),
        new PropertyMetadata(0.0, (d, _) => ((TiltCover)d).InvalidateArrange()));

    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    /// <summary>Élément dont le survol pilote l'inclinaison (toute la carte, boutons compris).</summary>
    public UIElement? HoverTarget { get => (UIElement?)GetValue(HoverTargetProperty); set => SetValue(HoverTargetProperty, value); }
    /// <summary>Couleur des tranches du boîtier (null : simple pochette, sans épaisseur).</summary>
    public Brush? EdgeBrush { get => (Brush?)GetValue(EdgeBrushProperty); set => SetValue(EdgeBrushProperty, value); }
    /// <summary>Le boîtier se balance lentement tout seul (mise en avant).</summary>
    public bool Idle { get => (bool)GetValue(IdleProperty); set => SetValue(IdleProperty, value); }
    public double CornerRadius { get; set; } = 14;
    public double MaxAngle { get; set; } = 11;
    /// <summary>Épaisseur du boîtier, en fraction de sa largeur (0 : pochette plate).</summary>
    public double Depth { get => (double)GetValue(DepthProperty); set => SetValue(DepthProperty, value); }
    /// <summary>Tranche officielle (découpée dans le scan complet de la jaquette), sur le côté gauche du boîtier.</summary>
    public ImageSource? SpineSource { get => (ImageSource?)GetValue(SpineSourceProperty); set => SetValue(SpineSourceProperty, value); }
    /// <summary>Dos officiel de la jaquette, à l'arrière du boîtier.</summary>
    public ImageSource? BackSource { get => (ImageSource?)GetValue(BackSourceProperty); set => SetValue(BackSourceProperty, value); }
    /// <summary>Plastique du boîtier réel (dessus, dessous, côté d'ouverture) ; null : couleur des tranches.</summary>
    public Brush? PlasticBrush { get => (Brush?)GetValue(PlasticBrushProperty); set => SetValue(PlasticBrushProperty, value); }
    /// <summary>Un reflet balaie la jaquette quand elle est remplacée (la vraie jaquette arrive après la provisoire).</summary>
    public bool ShineOnChange { get; set; }
    /// <summary>
    /// Dégradé sombre en bas de la jaquette au survol (pour les boutons posés dessus). Il fait partie de la face 3D :
    /// il s'incline avec elle et ne déborde jamais du boîtier, contrairement à un calque plat posé par-dessus.
    /// </summary>
    public bool ShadeOnHover { get; set; }
    /// <summary>
    /// Relief marqué au survol : perspective plus forte, reflet et ombre qui suivent l'inclinaison. Au repos, rien ne distingue la
    /// pochette d'une image.
    /// </summary>
    public bool Relief { get; set; }
    private double Far => Relief ? 2.0 : Distance;      // caméra plus proche : la perspective se voit davantage
    private double Nod => Relief ? MaxAngle * 0.6 : MaxAngle;   // bascule plus petite : la carte est haute, son bas couvrirait le titre

    private const double Overhang = 28;      // marge de rendu autour de la carte, pour les bords inclinés (boîtiers épais compris)
    private const double Distance = 2.2;     // distance caméra-plan (unités du monde : largeur du plan = 1)

    private readonly Viewport3D _viewport = new() { IsHitTestVisible = false };
    private readonly PerspectiveCamera _camera = new(new Point3D(0, 0, Distance), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 30);
    private readonly MeshGeometry3D _mesh = new(), _leftMesh = new(), _rightMesh = new(), _capMesh = new(), _backMesh = new(), _backWrapMesh = new();
    // _caps : dessus et dessous (boîte simple) ou arrondi avant côté tranche (boîtier réel) ; _backWrap : arrondi arrière.
    private readonly GeometryModel3D _left = new(), _right = new(), _caps = new(), _back = new(), _backWrap = new();
    private readonly AxisAngleRotation3D _rotY = new(new Vector3D(0, 1, 0), 0), _rotX = new(new Vector3D(1, 0, 0), 0);
    private readonly TranslateTransform3D _lift = new();
    // Fond transparent : sans lui, la texture serait recadrée au contenu et la bordure de lissage disparaîtrait.
    private readonly Grid _face = new() { Background = Brushes.Transparent }, _backFace = new() { Background = Brushes.Transparent };
    private readonly Border _image = new(), _glare = new() { Opacity = 0 }, _sweep = new() { Opacity = 0 }, _shade = new() { Opacity = 0 };
    private readonly Border _sheen = new() { Opacity = 0, Visibility = Visibility.Collapsed };   // reflet en bande (Relief)
    private readonly TranslateTransform _sheenMove = new();
    // Boîtier réel : plastique clair autour de la jaquette, reflet du plastique ; au dos, la jaquette arrière.
    private readonly Border _plate = new() { Visibility = Visibility.Collapsed }, _gloss = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly Border _backPlate = new(), _backImage = new(), _backGloss = new();
    private GeometryModel3D? _front;
    private DiffuseMaterial? _frontMaterial;
    private double _spin, _spinTarget;   // rotation complète autour de l'axe vertical (retourner la boîte)
    private double _pitch, _pitchTarget; // bascule avant / arrière (vue détaillée)

    /// <summary>Douceur du suivi (part du chemin parcourue à chaque image) : plus petit = plus lent et plus doux.</summary>
    public double Smoothing { get; set; } = 0.18;
    /// <summary>Avancée de la carte vers l'écran au survol (en largeur de carte).</summary>
    public double Lift { get; set; } = 0.05;
    private readonly RadialGradientBrush _glareBrush = new() { RadiusX = 0.9, RadiusY = 0.7 };
    private readonly TranslateTransform _sweepMove = new(-1, 0);
    private readonly DropShadowEffect _shadow = new() { BlurRadius = 22, ShadowDepth = 6, Direction = 270, Opacity = 0, Color = Colors.Black };

    private double _tx, _ty, _cx, _cy, _hoverTarget, _hover;   // cibles et valeurs courantes (inclinaison, survol)
    private bool _animating, _hovered;
    private long _lastFrame;
    /// <summary>Ombre portée de la boîte au survol (à couper sur une très grande boîte qui a sa propre ombre).</summary>
    public bool CastShadow { get; set; } = true;

    /// <summary>L'effet n'est posé que lorsqu'il se voit : même transparent, il est recalculé à chaque image d'un défilement.</summary>
    private void Cast(double hover)
    {
        _shadow.Opacity = 0.5 * hover;
        if (Relief)
        {
            // La lumière suit la souris : le reflet glisse avec l'inclinaison, l'ombre part du côté opposé.
            double u = _cy / MaxAngle, v = _cx / Nod, dx = -9 * u, dy = 8 - 6 * v;
            _sheen.Opacity = hover;
            _sheenMove.X = 0.6 * u;
            _shadow.Direction = Math.Atan2(-dy, dx) * 180 / Math.PI;
            _shadow.ShadowDepth = Math.Sqrt(dx * dx + dy * dy);
            _lift.OffsetY = 0.035 * hover;
        }
        var effect = CastShadow && hover > .001 ? _shadow : null;
        if (!ReferenceEquals(_viewport.Effect, effect)) _viewport.Effect = effect;
    }
    private readonly DateTime _born = DateTime.Now;

    public TiltCover()
    {
        _glareBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), 0));
        _glareBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1));
        _glare.Background = _glareBrush;
        var sweepBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1), RelativeTransform = _sweepMove };
        sweepBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.35));
        sweepBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 255, 255, 255), 0.5));
        sweepBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.65));
        _sweep.Background = sweepBrush;
        var shadeBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        // Seulement sous le texte et le bouton du bas : plus haut, il assombrissait toute l'image.
        shadeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x08, 0x0A, 0x10), 0.62));
        shadeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xB4, 0x08, 0x0A, 0x10), 0.86));
        shadeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xC8, 0x08, 0x0A, 0x10), 1));
        _shade.Background = shadeBrush;
        // Plastique clair (liserés autour de la jaquette) et reflet : légèrement dépoli, plus clair vers le haut.
        var plateBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.3, 1) };
        plateBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xD8, 0xB4, 0xBC, 0xC8), 0));
        plateBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xC8, 0x7E, 0x87, 0x95), 0.55));
        plateBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xD0, 0xA2, 0xAB, 0xB8), 1));
        _plate.Background = plateBrush;
        var gloss = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        gloss.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, 255, 255, 255), 0));
        gloss.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 0.28));
        gloss.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 0.52));
        gloss.GradientStops.Add(new GradientStop(Color.FromArgb(0x1C, 255, 255, 255), 0.6));
        gloss.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 0.72));
        _gloss.Background = gloss;
        _gloss.BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255));   // arête du plastique, qui accroche la lumière
        _face.Children.Add(_plate);
        _face.Children.Add(_image);
        _face.Children.Add(_shade);
        _face.Children.Add(_gloss);
        var sheen = new LinearGradientBrush { StartPoint = new Point(0, 0.1), EndPoint = new Point(1, 0.75), RelativeTransform = _sheenMove };
        foreach (var (alpha, at) in new[] { (0x00, 0.28), (0x1C, 0.43), (0x0A, 0.5), (0x24, 0.53), (0x00, 0.68) })
            sheen.GradientStops.Add(new GradientStop(Color.FromArgb((byte)alpha, 255, 255, 255), at));
        _sheen.Background = sheen;
        _face.Children.Add(_sheen);
        _face.Children.Add(_glare);
        _face.Children.Add(_sweep);
        _backPlate.Background = plateBrush;
        _backGloss.Background = gloss;
        _backGloss.BorderBrush = _gloss.BorderBrush;
        _backFace.Children.Add(_backPlate);
        _backFace.Children.Add(_backImage);
        _backFace.Children.Add(_backGloss);

        _mesh.Positions = new Point3DCollection { new(-0.5, 0.5, 0), new(0.5, 0.5, 0), new(0.5, -0.5, 0), new(-0.5, -0.5, 0) };
        _mesh.TextureCoordinates = new PointCollection { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        _mesh.TriangleIndices = new Int32Collection { 0, 3, 2, 0, 2, 1 };
        // Coordonnées de texture absolues (0–1 = toute la surface dessinée) : sinon WPF étire l'image sur la plage de
        // coordonnées de chaque maillage, et l'arrondi côté tranche recevrait toute la face écrasée.
        var material = new DiffuseMaterial(SurfaceBrush(_face));
        var model = new GeometryModel3D(_mesh, material) { BackMaterial = material };
        _front = model;
        _frontMaterial = material;
        _left.Geometry = _leftMesh;
        _right.Geometry = _rightMesh;
        _caps.Geometry = _capMesh;
        _backWrap.Geometry = _backWrapMesh;
        _back.Geometry = _backMesh;
        var transform = new Transform3DGroup();
        transform.Children.Add(new RotateTransform3D(_rotY));
        transform.Children.Add(new RotateTransform3D(_rotX));
        transform.Children.Add(_lift);
        var box = new Model3DGroup { Transform = transform };
        // Ordre de dessin : dos, plastique translucide, tranche, puis face (la transparence se mélange à ce qui est déjà dessiné).
        box.Children.Add(_back);
        box.Children.Add(_backWrap);
        box.Children.Add(_right);
        box.Children.Add(_caps);
        box.Children.Add(_left);
        box.Children.Add(model);
        var group = new Model3DGroup();
        // Lumière ambiante + lumière de face : la face reçoit exactement 100 % (identique à l'image au repos), les
        // tranches et le dessus, de biais, un peu moins — comme un vrai boîtier éclairé de face.
        group.Children.Add(new AmbientLight(Color.FromRgb(188, 188, 188)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(67, 67, 67), new Vector3D(0, 0, -1)));
        group.Children.Add(box);
        _viewport.Camera = _camera;
        _viewport.Children.Add(new ModelVisual3D { Content = group });
        AddVisualChild(_viewport);
        Action onPause = UpdateIdle, onSettled = AfterScroll;
        Unloaded += (_, _) => { Track(null); StopAnimation(); StopShine(); PausedChanged -= onPause; ScrollMotion.Settled -= onSettled; };
        Loaded += (_, _) =>
        {
            Track(HoverTarget);
            PausedChanged -= onPause; PausedChanged += onPause;
            ScrollMotion.Settled -= onSettled; ScrollMotion.Settled += onSettled;
            Settle();
            UpdateIdle();
        };
        IsVisibleChanged += (_, _) => UpdateIdle();
    }

    /// <summary>
    /// La jaquette se dessine dans une petite texture à sa taille. Posée directement dans la fenêtre, une seule scène 3D
    /// obligeait WPF à garder une surface de lissage aussi grande qu'elle (mesuré : 62 Mo de carte graphique pour une jaquette
    /// survolée, 4 avec la texture ; image identique au repos). Le mode canapé, dont la boîte bouge sans arrêt, n'y touche pas.
    /// </summary>
    private void Settle()
    {
        if (Window.GetWindow(this) is not MainWindow window || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        double scale = target.TransformToDevice.M11;
        if (TransformToAncestor(window) is Transform { Value: var place }) scale *= Math.Sqrt(Math.Abs(place.Determinant));
        scale = Math.Clamp(Math.Round(scale, 2), 1, 3);
        if (_viewport.CacheMode is not BitmapCache cache || cache.RenderAtScale != scale) _viewport.CacheMode = new BitmapCache(scale);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _viewport;

    protected override Size MeasureOverride(Size available)
    {
        _viewport.Measure(new Size(double.IsInfinity(available.Width) ? 0 : available.Width + 2 * Overhang, double.IsInfinity(available.Height) ? 0 : available.Height + 2 * Overhang));
        return new Size(0, 0);   // occupe la place que lui donne la carte
    }

    protected override Size ArrangeOverride(Size size)
    {
        _viewport.Arrange(new Rect(-Overhang, -Overhang, size.Width + 2 * Overhang, size.Height + 2 * Overhang));
        if (size.Width > 0 && size.Height > 0)
        {
            double h = size.Height / size.Width;   // largeur du plan = 1
            // En relief, la bordure transparente déborde de la place donnée au lieu d'être prise sur l'image : au premier survol, la
            // jaquette qui passe de l'image ordinaire à la 3D garde exactement sa taille (elle perdait 1,5 px de chaque côté).
            double feather = Relief && Shape == null && Depth <= 0 ? EdgeFeather : 0, x = 0.5 + feather / size.Width, y = h / 2 + feather / size.Width;
            _mesh.Positions = new Point3DCollection { new(-x, y, 0), new(x, y, 0), new(x, -y, 0), new(-x, -y, 0) };
            if (Shape is CaseShape shape) BuildCase(shape, h, size); else BuildBox(h);
            // Champ de vision horizontal tel que la carte, au repos, occupe exactement sa place à l'écran.
            double worldWidth = (size.Width + 2 * Overhang) / size.Width;
            _camera.Position = new Point3D(0, 0, Far);
            _camera.FieldOfView = 2 * Math.Atan(worldWidth / 2 / Far) * 180 / Math.PI;
            foreach (var surface in new[] { _face, _backFace })
            {
                surface.Width = size.Width + 2 * feather;
                surface.Height = size.Height + 2 * feather;
                surface.Measure(new Size(surface.Width, surface.Height));
                surface.Arrange(new Rect(0, 0, surface.Width, surface.Height));
            }
            FrameSurfaces();
            UpdateFace();
        }
        return size;
    }

    /// <summary>
    /// Boîtier réel : contour aux coins arrondis, arêtes adoucies, encoche pour le pouce sur la coque avant, jointure des deux
    /// coques ; jaquette sous le plastique clair (liserés autour), tranche et dos officiels.
    /// </summary>
    private void BuildCase(CaseShape s, double h, Size size)
    {
        var (spine, plastic, frontWrap, backWrap) = CaseMesh.Walls(s, h);
        _leftMesh.Positions = spine.Positions; _leftMesh.TextureCoordinates = spine.TextureCoordinates; _leftMesh.TriangleIndices = spine.TriangleIndices;
        _rightMesh.Positions = plastic.Positions; _rightMesh.TextureCoordinates = plastic.TextureCoordinates; _rightMesh.TriangleIndices = plastic.TriangleIndices;
        // Arrondis côté tranche : la face (et le dos) continuent dessus, jusqu'à la tranche, sans couture.
        _capMesh.Positions = frontWrap.Positions; _capMesh.TextureCoordinates = frontWrap.TextureCoordinates; _capMesh.TriangleIndices = frontWrap.TriangleIndices;
        _backWrapMesh.Positions = backWrap.Positions; _backWrapMesh.TextureCoordinates = backWrap.TextureCoordinates; _backWrapMesh.TriangleIndices = backWrap.TriangleIndices;
        // Face et dos à la forme exacte (coins arrondis, fente) : aucun pixel transparent ne masque le plastique derrière.
        var front = CaseMesh.FacePolygon(s, h, back: false);
        _mesh.Positions = front.Positions; _mesh.TextureCoordinates = front.TextureCoordinates; _mesh.TriangleIndices = front.TriangleIndices;
        var back = CaseMesh.FacePolygon(s, h, back: true);
        _backMesh.Positions = back.Positions; _backMesh.TextureCoordinates = back.TextureCoordinates; _backMesh.TriangleIndices = back.TriangleIndices;
        // Face : la partie plane du plastique (en retrait des arêtes arrondies), la jaquette dessous, liserés clairs autour.
        double w = size.Width, rimOpen = s.RimOpen * w, rimV = s.RimVertical * w, corner = Math.Max(1, s.Corner * w * 0.5);
        // Découpe au contour extérieur : la bande cachée sous l'arrondi (côté tranche) reste peinte pour l'arrondi.
        _face.Clip = CaseMesh.FaceClip(s, w, size.Height, notch: false, mirror: false, inset: false);
        _plate.Visibility = Visibility.Visible;
        _gloss.Visibility = Visibility.Visible;
        _gloss.BorderThickness = new Thickness(Math.Max(1, w * 0.006));
        _image.Margin = new Thickness(0, rimV, rimOpen, rimV);
        _image.CornerRadius = new CornerRadius(1);
        // Dos : vu de derrière, la tranche est à droite ; la jaquette arrière laisse le liseré côté ouverture à gauche.
        _backFace.Clip = CaseMesh.FaceClip(s, w, size.Height, notch: false, mirror: true, inset: false);
        _backImage.Margin = new Thickness(rimOpen, rimV, 0, rimV);
        _backGloss.BorderThickness = _gloss.BorderThickness;
        _glare.CornerRadius = _sweep.CornerRadius = _shade.CornerRadius = new CornerRadius(corner);
        _shade.Margin = _image.Margin;
        _glare.Margin = _sweep.Margin = new Thickness(0);
        UpdateEdges();
    }

    /// <summary>Tranches du boîtier, derrière la face : invisibles de face, elles apparaissent quand il s'incline.</summary>
    private void BuildBox(double h)
    {
        _face.Clip = null;
        _mesh.TextureCoordinates = new PointCollection { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        _mesh.TriangleIndices = new Int32Collection { 0, 3, 2, 0, 2, 1 };
        _plate.Visibility = _gloss.Visibility = Visibility.Collapsed;
        // Bordure transparente de 1,5 px : le contour visible de la pochette est lissé comme une image (filtrage de la
        // texture) au lieu d'être le bord crénelé de l'objet 3D, très visible sur une pochette claire ou colorée.
        _image.Margin = _shade.Margin = _glare.Margin = _sweep.Margin = _sheen.Margin = new Thickness(Depth > 0 ? 0 : EdgeFeather);
        _sheen.Visibility = Relief ? Visibility.Visible : Visibility.Collapsed;
        // Lumière plus resserrée : un point brillant sous la souris, sans voile gris sur les jaquettes sombres.
        (_glareBrush.RadiusX, _glareBrush.RadiusY) = Relief ? (0.62, 0.45) : (0.9, 0.7);
        _backWrapMesh.Positions = null;
        if (Depth <= 0) { _leftMesh.Positions = _rightMesh.Positions = _capMesh.Positions = _backMesh.Positions = null; return; }
        double d = Depth, x = 0.5 - 0.004, y = h / 2 - 0.004, z0 = -0.002, z1 = -d;   // légèrement en retrait des bords arrondis
        // Tranche gauche : vue de la gauche, la face avant est à droite → bord droit de l'image de la tranche côté face
        // (dans le scan complet, la tranche touche la face par son bord droit).
        _leftMesh.Positions = new Point3DCollection { new(-x, y, z0), new(-x, y, z1), new(-x, -y, z1), new(-x, -y, z0) };
        _leftMesh.TextureCoordinates = new PointCollection { new(1, 0), new(0, 0), new(0, 1), new(1, 1) };
        _leftMesh.TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 };
        // Côté d'ouverture (droite).
        _rightMesh.Positions = new Point3DCollection { new(x, y, z0), new(x, y, z1), new(x, -y, z1), new(x, -y, z0) };
        _rightMesh.TextureCoordinates = new PointCollection { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        _rightMesh.TriangleIndices = new Int32Collection { 0, 2, 1, 0, 3, 2 };
        // Dessus et dessous : le dégradé du plastique suit l'épaisseur (u : de la face vers l'arrière).
        _capMesh.Positions = new Point3DCollection
        {
            new(-x, y, z0), new(x, y, z0), new(x, y, z1), new(-x, y, z1),       // dessus
            new(-x, -y, z0), new(x, -y, z0), new(x, -y, z1), new(-x, -y, z1),   // dessous
        };
        _capMesh.TextureCoordinates = new PointCollection { new(0, 0), new(0, 1), new(1, 1), new(1, 0), new(0, 0), new(0, 1), new(1, 1), new(1, 0) };
        _capMesh.TriangleIndices = new Int32Collection { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7 };
        // Arrière : vu de derrière, la tranche (x négatif) est à droite → bord droit du dos côté tranche, comme dans le scan.
        _backMesh.Positions = new Point3DCollection { new(-x, y, z1), new(x, y, z1), new(x, -y, z1), new(-x, -y, z1) };
        _backMesh.TextureCoordinates = new PointCollection { new(1, 0), new(0, 0), new(0, 1), new(1, 1) };
        _backMesh.TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 };
        UpdateEdges();
    }

    private Material? _backFull, _backWrapFull, _backPlain;

    /// <summary>
    /// Boîtier réel : le dos n'est dessiné en entier que s'il est tourné vers nous. De face il ne fait que transparaître dans les
    /// liserés : la teinte du plastique suffit, alors que sa surface découpée était refaite à chaque image, pour rien
    /// (mesuré en mode canapé sur 280 Hz : 146 images par seconde avec, 229 sans).
    /// </summary>
    private void ShowBack()
    {
        if (_backFull == null) return;
        bool seen = Math.Cos(_rotY.Angle * Math.PI / 180) * Math.Cos(_rotX.Angle * Math.PI / 180) < 0.8;
        var back = seen ? _backFull : _backPlain;
        if (ReferenceEquals(_back.Material, back)) return;
        _back.Material = back;
        _backWrap.Material = seen ? _backWrapFull : _backPlain;
    }

    private void UpdateEdges()
    {
        var brush = EdgeBrush ?? Brushes.Black;
        // Dessus et dessous un peu plus sombres : le relief se lit mieux.
        Brush dark = brush is SolidColorBrush s
            ? new SolidColorBrush(Color.FromRgb((byte)(s.Color.R * 0.72), (byte)(s.Color.G * 0.72), (byte)(s.Color.B * 0.72)))
            : brush;
        static void Paint(GeometryModel3D model, Brush b, bool twoSided = true) { var m = new DiffuseMaterial(b); model.Material = m; model.BackMaterial = twoSided ? m : null; }
        if (Shape != null)
        {
            // Boîtier réel : tranche officielle, plastique translucide (arêtes claires, jointure sombre entre les deux
            // coques), dos dessiné sous son plastique ; la face ne se voit pas par derrière.
            // Sans tranche officielle (pas de scan complet public, PS4 / PSP) : le plastique du boîtier, rien d'inventé.
            var walls = PlasticBrush ?? PlasticEdges;
            Paint(_left, SpineSource != null ? new ImageBrush(SpineSource) { Stretch = Stretch.Fill } : walls, false);
            Paint(_right, walls, false);
            // Liserés de la face et du dos : plastique transparent propre (Switch), sinon teinte du plastique du boîtier.
            if (RimColor is Color rim)
            {
                var tint = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.3, 1) };
                tint.GradientStops.Add(new GradientStop(Color.FromArgb(0xD8, (byte)Math.Min(255, rim.R * 0.82), (byte)Math.Min(255, rim.G * 0.84), (byte)Math.Min(255, rim.B * 0.86)), 0));
                tint.GradientStops.Add(new GradientStop(Color.FromArgb(0xC8, (byte)(rim.R * 0.56), (byte)(rim.G * 0.6), (byte)(rim.B * 0.64)), 0.55));
                tint.GradientStops.Add(new GradientStop(Color.FromArgb(0xD0, (byte)(rim.R * 0.72), (byte)(rim.G * 0.75), (byte)(rim.B * 0.8)), 1));
                _plate.Background = _backPlate.Background = tint;
            }
            else if (walls is LinearGradientBrush g && g.GradientStops.Count > 2)
            {
                var c = g.GradientStops[2].Color;
                var tint = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.3, 1) };
                tint.GradientStops.Add(new GradientStop(Color.FromArgb(0xD8, (byte)Math.Min(255, c.R + 40), (byte)Math.Min(255, c.G + 40), (byte)Math.Min(255, c.B + 40)), 0));
                tint.GradientStops.Add(new GradientStop(Color.FromArgb(0xC8, (byte)(c.R * 0.75), (byte)(c.G * 0.75), (byte)(c.B * 0.75)), 0.55));
                tint.GradientStops.Add(new GradientStop(Color.FromArgb(0xD0, c.R, c.G, c.B), 1));
                _plate.Background = _backPlate.Background = tint;
            }
            _backImage.Background = BackSource != null ? new ImageBrush(BackSource) { Stretch = Stretch.UniformToFill } : PlasticBrush ?? dark;
            var backBrush = SurfaceBrush(_backFace);
            Paint(_back, backBrush, false);
            // Arrondis côté tranche : sans tranche officielle, du plastique ; sinon la suite de la face et du dos.
            if (SpineSource != null && _frontMaterial != null) { _caps.Material = _frontMaterial; _caps.BackMaterial = null; Paint(_backWrap, backBrush, false); }
            else { Paint(_caps, walls, false); Paint(_backWrap, walls, false); }
            if (_front != null) _front.BackMaterial = null;
            (_backFull, _backWrapFull) = (_back.Material, _backWrap.Material);
            _backPlain = new DiffuseMaterial(_backPlate.Background);
            ShowBack();
            return;
        }
        _backFull = null;
        if (_front != null) _front.BackMaterial = _frontMaterial;
        // Boîtier modélisé : tranche et dos officiels, plastique réel ; sinon tranches de la couleur de la console.
        Paint(_left, SpineSource != null ? new ImageBrush(SpineSource) { Stretch = Stretch.Fill } : brush);
        Paint(_right, PlasticBrush ?? brush);
        Paint(_caps, PlasticBrush ?? dark);
        Paint(_back, BackSource != null ? new ImageBrush(BackSource) { Stretch = Stretch.Fill } : PlasticBrush ?? dark);
    }

    /// <summary>
    /// Plastique vu par la tranche (u : de la face vers le dos) : arêtes claires qui accrochent la lumière, corps translucide,
    /// jointure sombre au milieu, là où les deux coques se rejoignent.
    /// </summary>
    /// <summary>Surface dessinée (face ou dos) en texture, coordonnées 0–1 absolues pour tous les maillages qui la portent.</summary>
    /// <remarks>Cadrage fixe sur la surface elle-même (et non sur ce qu'elle contient) : une couche masquée garde l'étendue de
    /// son dernier affichage, et un boîtier plus large vu juste avant tassait la jaquette suivante sur la gauche.</remarks>
    private static VisualBrush SurfaceBrush(FrameworkElement surface)
    {
        var brush = new VisualBrush(surface) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
        Frame(brush);
        return brush;
    }

    private static void Frame(VisualBrush brush)
    {
        if (brush.Visual is FrameworkElement { Width: > 0 and var w, Height: > 0 and var h })
        {
            brush.ViewboxUnits = BrushMappingMode.Absolute;
            brush.Viewbox = new Rect(0, 0, w, h);
        }
    }

    /// <summary>Recadre les textures de la face et du dos sur la taille de la carte.</summary>
    private void FrameSurfaces()
    {
        foreach (var material in new[] { _front?.Material, _back.Material, _caps.Material, _backWrap.Material, _backFull, _backWrapFull })
            if (material is DiffuseMaterial { Brush: VisualBrush brush }) Frame(brush);
    }

    private const double EdgeFeather = 1.5;

    private static readonly Brush PlasticEdges = CreatePlasticEdges();

    private static Brush CreatePlasticEdges()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0xF0, 0xF6, 0xF8, 0xFB), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0xB8, 0xD5, 0xDB, 0xE4), 0.16));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0x9C, 0xB9, 0xC1, 0xCC), 0.44));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0xF0, 0x2C, 0x31, 0x3A), 0.49));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0xF0, 0x2C, 0x31, 0x3A), 0.51));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0x9C, 0xB9, 0xC1, 0xCC), 0.56));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0xB8, 0xD5, 0xDB, 0xE4), 0.84));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0xF0, 0xF6, 0xF8, 0xFB), 1));
        b.Freeze();
        return b;
    }

    private void UpdateFace()
    {
        if (Shape == null)
        {
            var radius = new CornerRadius(CornerRadius);
            _image.CornerRadius = radius;
            _glare.CornerRadius = radius;
            _sweep.CornerRadius = radius;
            _shade.CornerRadius = radius;
            _sheen.CornerRadius = radius;
        }
        _image.Background = Source == null ? null : new ImageBrush(Source) { Stretch = Stretch.UniformToFill };
    }

    // ───────────── Retourner la boîte ─────────────
    /// <summary>Rotation complète autour de l'axe vertical (degrés) : 0 = face, 180 = dos.</summary>
    public double Spin => _spinTarget;

    /// <summary>Cadence de la scène hors survol interactif des cartes.</summary>
    public double MaxRate { get; set; } = 60;

    /// <summary>Tourne la boîte jusqu'à l'angle demandé, en douceur (le chemin le plus court).</summary>
    public void SpinTo(double degrees)
    {
        double delta = ((degrees - _spinTarget) % 360 + 540) % 360 - 180;
        _spinTarget += delta;
        StartAnimation();
    }

    /// <summary>Rotation directe (glisser à la souris).</summary>
    public void SpinBy(double delta)
    {
        _spinTarget += delta;
        _spin += delta;
        StartAnimation();
    }

    /// <summary>Bascule directe vers l'avant ou l'arrière (glisser vertical), limitée à ±90° : on voit le dessus ou le dessous.</summary>
    public void PitchBy(double delta)
    {
        double target = Math.Clamp(_pitchTarget + delta, -90, 90);
        _pitch += target - _pitchTarget;
        _pitchTarget = target;
        StartAnimation();
    }

    /// <summary>Retour à la vue de face, en douceur.</summary>
    public void ResetView()
    {
        _spinTarget = Math.Round(_spinTarget / 360) * 360;
        _pitchTarget = 0;
        StartAnimation();
    }

    /// <summary>Plastique transparent autour de la jaquette, quand il diffère des côtés du boîtier (Switch : côtés rouges).</summary>
    public Color? RimColor { get => (Color?)GetValue(RimColorProperty); set => SetValue(RimColorProperty, value); }
    public static readonly DependencyProperty RimColorProperty = DependencyProperty.Register(nameof(RimColor), typeof(Color?), typeof(TiltCover),
        new PropertyMetadata(null, (d, _) => ((TiltCover)d).UpdateEdges()));

    /// <summary>Boîtier réel (dimensions, coins, encoche) ; null : pochette ou boîtier simple.</summary>
    public CaseShape? Shape { get => (CaseShape?)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(nameof(Shape), typeof(CaseShape), typeof(TiltCover),
        new PropertyMetadata(null, (d, _) => { var t = (TiltCover)d; t.InvalidateArrange(); t.UpdateEdges(); }));

    private void OnSourceChanged(bool replaced)
    {
        UpdateFace();
        if (replaced && ShineOnChange && Source != null && IsLoaded) Shine(0);
    }

    /// <summary>Reflet de lumière qui traverse la jaquette en diagonale, une fois.</summary>
    public void Shine(double delay)
    {
        if (Suspended || !IsLoaded || !IsVisible) return;
        var opacity = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(delay), FillBehavior = FillBehavior.Stop };
        opacity.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        opacity.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.85))));
        opacity.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.9))));
        _sweep.BeginAnimation(OpacityProperty, opacity);
        _sweepMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1, TimeSpan.FromSeconds(0.9))
        {
            BeginTime = TimeSpan.FromSeconds(delay),
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    internal bool HasShineClock => _sweep.HasAnimatedProperties || _sweepMove.HasAnimatedProperties;

    private void StopShine()
    {
        if (!HasShineClock) return;
        _sweep.BeginAnimation(OpacityProperty, null);
        _sweepMove.BeginAnimation(TranslateTransform.XProperty, null);
    }

    // ───────────── Survol ─────────────
    // Une cible de survol peut survivre à la carte qui l'utilise.
    private UIElement? _tracked;
    private void Track(UIElement? target)
    {
        var old = _tracked;
        if (ReferenceEquals(old, target)) return;
        if (old != null) { old.MouseMove -= OnMove; old.MouseLeave -= OnLeave; old.MouseEnter -= OnMove; }
        _tracked = target;
        if (target != null)
        {
            target.MouseMove += OnMove;
            target.MouseLeave += OnLeave;
            target.MouseEnter += OnMove;
            if (target.IsMouseOver) UpdateHover(Mouse.GetPosition(this));
        }
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        // Page qui glisse : une jaquette qui passe sous la souris ne s'incline pas, seulement celle où elle s'arrête.
        if (ScrollMotion.Rolling && !_hovered) return;
        UpdateHover(e.GetPosition(this));
    }

    private void AfterScroll()
    {
        if (_tracked is { IsMouseOver: true }) UpdateHover(Mouse.GetPosition(this));
    }

    private int _hoverHz;
    private long _returnStart;
    internal void UpdateHover(Point p)
    {
        if (!IsVisible || Suspended || ActualWidth <= 0 || ActualHeight <= 0) return;
        _returnStart = 0;
        if (!PopupMotion.Enabled && !Idle)
        {
            StopAnimation();
            SetTilt(0, 0, 1);
            _hovered = true;
            return;
        }
        if ((!_hovered || !_animating) && !Idle && HoverTarget != null)
            _hoverHz = Views.PageTransition.AnimationRate(this);
        double nx = Math.Clamp(p.X / ActualWidth - 0.5, -0.5, 0.5), ny = Math.Clamp(p.Y / ActualHeight - 0.5, -0.5, 0.5);
        // Le côté survolé s'enfonce légèrement, l'opposé se soulève : la carte « regarde » le pointeur.
        (_tx, _ty) = Aim(nx, ny);
        _hoverTarget = 1;
        _hovered = true;
        _glareBrush.Center = _glareBrush.GradientOrigin = new Point(nx + 0.5, ny + 0.5);
        StartAnimation();
    }

    /// <summary>Inclinaison pour une souris en (nx, ny), de −0,5 à 0,5. En relief, les deux axes ne s'ajoutent pas dans un coin.</summary>
    private (double X, double Y) Aim(double nx, double ny)
    {
        double u = nx * 2, v = ny * 2, reach = Relief ? Math.Max(1, Math.Sqrt(u * u + v * v)) : 1;
        return (v / reach * Nod, u / reach * MaxAngle);
    }

    private void OnLeave(object sender, MouseEventArgs e) => EndHover();

    internal void EndHover()
    {
        _tx = _ty = 0;
        _hoverTarget = 0;
        _hovered = false;
        if (!Idle && !PopupMotion.Enabled) { StopAnimation(); SetTilt(0, 0, 0); return; }
        if (!Idle && HoverTarget != null) _returnStart = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!_animating && !Idle && HoverTarget != null) _hoverHz = Views.PageTransition.AnimationRate(this);
        StartAnimation();
    }

    private void UpdateIdle()
    {
        if (Suspended || !IsVisible || !IsLoaded)
        {
            StopAnimation();
            StopShine();
            _hovered = false;
            if (_cx != 0 || _cy != 0 || _hover != 0 || _hoverTarget != 0) SetTilt(0, 0, 0);
            return;
        }
        if (Idle || _spin != _spinTarget || _pitch != _pitchTarget || _rotY.Angle != _spin || _rotX.Angle != _pitch) StartAnimation();
    }

    private static bool _paused;
    private static event Action? PausedChanged;

    /// <summary>
    /// Balancement de la vitrine suspendu quand AstraHub n'est pas au premier plan (jeu devant, fenêtre réduite) : une
    /// fenêtre cachée reste « visible » pour WPF, et l'animation tournerait à chaque image de l'écran pendant les parties.
    /// </summary>
    public static bool Paused
    {
        get => _paused;
        set { if (_paused == value) return; _paused = value; PausedChanged?.Invoke(); }
    }

    private static bool _couchOnly;

    /// <summary>
    /// Mode canapé devant : seules ses boîtes bougent. La vitrine de la fenêtre principale, cachée derrière, continuait de
    /// tourner sur son fond flouté (mesuré : 224 images par seconde au lieu de 280 dans le mode canapé).
    /// </summary>
    public static bool CouchOnly
    {
        get => _couchOnly;
        set { if (_couchOnly == value) return; _couchOnly = value; PausedChanged?.Invoke(); }
    }

    private bool Suspended => Paused || CouchOnly && Window.GetWindow(this) is MainWindow;

    internal bool IsAnimating => _animating;

    private void StartAnimation()
    {
        if (_animating || Suspended || !IsVisible || !IsLoaded) return;
        _animating = true;
        _lastFrame = 0;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopAnimation()
    {
        _hoverHz = 0;
        _returnStart = 0;
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    /// <summary>Chaque image : on se rapproche des cibles en douceur (suivi amorti, sans à-coups).</summary>
    private void OnFrame(object? sender, EventArgs e)
    {
        // Le survol et le retour des cartes suivent le moniteur. La vitrine conserve sa cadence propre.
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double rate = _hoverHz > 60 && !Idle ? _hoverHz : MaxRate;
        double dt = _lastFrame == 0 ? 1 / Math.Max(60, rate) : (now - _lastFrame) / (double)System.Diagnostics.Stopwatch.Frequency;
        double returning = _returnStart == 0 ? 0 : System.Diagnostics.Stopwatch.GetElapsedTime(_returnStart, now).TotalMilliseconds;
        if (_lastFrame != 0 && returning < 260 && !FrameDue(dt, rate)) return;
        _lastFrame = now;
        double frames = Math.Min(dt * 60, 6);
        bool idle = Idle && IsVisible && !_hovered && !Paused;
        if (idle)
        {
            // Balancement lent, sur deux axes à des rythmes différents : jamais tout à fait le même mouvement.
            double t = (DateTime.Now - _born).TotalSeconds;
            _tx = Math.Sin(t * 0.55) * MaxAngle * 0.35;
            _ty = Math.Sin(t * 0.37 + 1.1) * MaxAngle * 0.7;
            _hoverTarget = 0.35;
            _glareBrush.Center = _glareBrush.GradientOrigin = new Point(0.5 + _ty / (2 * MaxAngle), 0.5 + _tx / (2 * MaxAngle));
        }
        double k = 1 - Math.Pow(1 - Smoothing, frames);
        // Retour borné à 260 ms même si WPF saute des rappels. Repartir de l’angle courant.
        if (_returnStart != 0)
        {
            double left = Math.Max(0, 260 - returning);
            double previous = Math.Min(260, left + dt * 1000);
            k = left == 0 ? 1 : 1 - Math.Pow(left / previous, 3);
            if (left == 0) _returnStart = 0;
        }
        double turn = 1 - Math.Pow(0.88, frames);
        _cx += (_tx - _cx) * k;
        _cy += (_ty - _cy) * k;
        _hover += (_hoverTarget - _hover) * k;
        _spin += (_spinTarget - _spin) * turn;
        _pitch += (_pitchTarget - _pitch) * turn;
        _rotX.Angle = _cx + _pitch;
        _rotY.Angle = _cy + _spin;
        ShowBack();
        _lift.OffsetZ = Lift * _hover;
        _glare.Opacity = _hover;
        _shade.Opacity = ShadeOnHover ? _hover : 0;
        Cast(_hover);
        if (!idle && Math.Abs(_tx - _cx) < 0.02 && Math.Abs(_ty - _cy) < 0.02 && Math.Abs(_hoverTarget - _hover) < 0.005
            && Math.Abs(_spinTarget - _spin) < 0.05 && Math.Abs(_pitchTarget - _pitch) < 0.05)
        {
            _spin = _spinTarget;
            _pitch = _pitchTarget;
            _rotX.Angle = (_cx = _tx) + _pitch;
            _rotY.Angle = (_cy = _ty) + _spin;
            _hover = _hoverTarget;
            _lift.OffsetZ = Lift * _hover;
            _glare.Opacity = _hover;
            _shade.Opacity = ShadeOnHover ? _hover : 0;
            Cast(_hover);
            StopAnimation(); // un nouveau mouvement ou MouseLeave relance le rendu
        }
    }

    // En mode canapé, MaxRate suit déjà le moniteur. Rejeter une trame légèrement
    // en avance peut laisser WPF sans modification à présenter pendant ~16 ms.
    // Comme CouchWindow, filtrer seulement les rappels très rapprochés à haute fréquence.
    internal static bool FrameDue(double seconds, double rate) =>
        seconds >= (rate > 60 ? 0.5 / rate : 1 / (rate + 2.0));

    /// <summary>Inclinaison actuelle (degrés autour de X et de Y) et survol (0 à 1), pour les tests.</summary>
    public (double X, double Y, double Hover) Current => (_cx, _cy, _hover);

    /// <summary>Pour les tests : place la carte comme si la souris était en (nx, ny), de −0,5 à 0,5.</summary>
    public void SetTilt(double nx, double ny, double hover)
    {
        (_cx, _cy) = (_tx, _ty) = Aim(nx, ny);
        _hover = _hoverTarget = hover;
        _rotX.Angle = _cx + _pitch;
        _rotY.Angle = _cy + _spin;
        ShowBack();
        _lift.OffsetZ = Lift * hover;
        _glare.Opacity = hover;
        _shade.Opacity = ShadeOnHover ? hover : 0;
        Cast(hover);
        _glareBrush.Center = _glareBrush.GradientOrigin = new Point(nx + 0.5, ny + 0.5);
    }
}
