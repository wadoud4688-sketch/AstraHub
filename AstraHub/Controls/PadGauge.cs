using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using AstraHub.Core;

namespace AstraHub.Controls;

/// <summary>
/// Manette-jauge du mode canapé : un liquide remplit la manette selon la batterie, avec des vagues. Vert, rouge sous 15 %.
/// En charge : un petit éclair, le liquide bout (bulles) et monte au fil de la charge. Batterie inconnue : contour seul.
/// L'animation n'avance qu'avec <see cref="Tick"/>, appelé à chaque image tant que le mode canapé est devant : derrière
/// un jeu, rien ne bouge et rien n'est redessiné.
/// </summary>
public sealed class PadGauge : Canvas
{
    // Dessin d'origine (unités 100) : la même manette que l'icône du mode canapé en haut d'AstraHub.
    private const string BodyData = "M31,30 H69 C82,30 87,52 87,64 C87,76 76,76 71,67 L66,60 H34 L29,67 C24,76 13,76 13,64 C13,52 18,30 31,30 Z";
    private const string KeysData = "M31.5,38 H36.5 V42.5 H41 V47.5 H36.5 V52 H31.5 V47.5 H27 V42.5 H31.5 Z M65.4,45 A3.4,3.4 0 1 0 58.6,45 A3.4,3.4 0 1 0 65.4,45 Z M73.4,50 A3.4,3.4 0 1 0 66.6,50 A3.4,3.4 0 1 0 73.4,50 Z";
    private const double X0 = 13, Y0 = 30, UnitW = 74, UnitH = 45;   // cadre du dessin
    private const double Wave = 17;   // longueur d'onde des vagues (px)

    private readonly double _s, _w, _h;
    private readonly Canvas _tank = new();
    private readonly Path _back = new(), _front = new(), _bolt = new();
    private readonly TranslateTransform _backMove = new(), _frontMove = new();
    private readonly (Ellipse Dot, double X, double Speed)[] _bubbles = new (Ellipse, double, double)[7];
    private readonly double[] _bubbleY = new double[7];
    private readonly Random _rnd = new();
    private double _level, _target, _phase, _boltGlow;
    private bool _known, _charging, _low;

    public PadGauge() : this(54) { }

    public PadGauge(double width)
    {
        _s = width / UnitW;
        _w = width;
        _h = UnitH * _s;
        Width = _w;
        Height = _h;
        ClipToBounds = false;
        SnapsToDevicePixels = false;

        // Réservoir découpé à la forme de la manette.
        _tank.Width = _w;
        _tank.Height = _h;
        _tank.Clip = Shape(BodyData);
        _back.Data = WaveGeometry(1.0);
        _back.RenderTransform = _backMove;
        _back.Opacity = 0.45;
        _front.Data = WaveGeometry(1.4);
        _front.RenderTransform = _frontMove;
        _tank.Children.Add(_back);
        _tank.Children.Add(_front);
        for (int i = 0; i < _bubbles.Length; i++)
        {
            // Bulle : cœur clair et bord vert sombre, lisible sur le liquide clair.
            var dot = new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(0xE0, 0xF4, 0xFF, 0xF7)), Stroke = new SolidColorBrush(Color.FromRgb(0x0B, 0x7A, 0x3C)), StrokeThickness = 0.7, Visibility = Visibility.Collapsed };
            _tank.Children.Add(dot);
            _bubbles[i] = (dot, 0, 0);
        }
        Children.Add(_tank);

        // Contour, croix et boutons par-dessus le liquide.
        Children.Add(new Path { Data = Shape(BodyData), Stroke = Brushes.White, StrokeThickness = 2.3, StrokeLineJoin = PenLineJoin.Round });
        Children.Add(new Path
        {
            Data = Shape(KeysData), Fill = Brushes.White,
            Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
        });

        // Éclair de charge, en haut à droite.
        _bolt.Data = Geometry.Parse("M7,0 L0,10 L5,10 L3,17 L11,6 L6,6 Z");
        _bolt.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xD8, 0x3D));
        _bolt.Stroke = new SolidColorBrush(Color.FromRgb(0x06, 0x08, 0x0D));
        _bolt.StrokeThickness = 1.2;
        _bolt.StrokeLineJoin = PenLineJoin.Round;
        _bolt.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.9, Color = Color.FromRgb(0xFF, 0xD8, 0x3D) };
        _bolt.Visibility = Visibility.Collapsed;
        SetLeft(_bolt, _w - 7);
        SetTop(_bolt, -9);
        Children.Add(_bolt);
        Paint();
        Place();
    }

    /// <summary>Nouvel état de la batterie (null : inconnue, contour seul).</summary>
    public void Show(PadPower? pad)
    {
        bool wasKnown = _known;
        _known = pad != null;
        _charging = pad is { Charging: true };
        _low = pad is { Low: true };
        _target = pad?.Fill ?? 0;
        if (!wasKnown) _level = 0;   // première lecture : le liquide monte jusqu'au niveau
        _back.Visibility = _front.Visibility = _known ? Visibility.Visible : Visibility.Collapsed;
        _bolt.Visibility = _charging ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in _bubbles) b.Dot.Visibility = Visibility.Collapsed;
        if (_charging) for (int i = 0; i < _bubbles.Length; i++) Spawn(i, true);
        Paint();
        Place();
    }

    /// <summary>Avance l'animation de <paramref name="dt"/> secondes.</summary>
    public void Tick(double dt)
    {
        if (!_known || dt <= 0) return;
        dt = Math.Min(dt, 0.1);
        // Niveau : rejoint la charge en douceur (en charge, il monte au fil des relevés).
        _level += (_target - _level) * Math.Min(1, dt * (_charging ? 1.2 : 2.5));
        // Vagues : plus agitées quand ça bout.
        _phase += dt * (_charging ? 30 : 14);
        if (_phase > Wave * 1000) _phase -= Wave * 1000;
        if (_charging)
        {
            double surface = Surface();
            for (int i = 0; i < _bubbles.Length; i++)
            {
                var (dot, x, speed) = _bubbles[i];
                if (dot.Visibility != Visibility.Visible) { Spawn(i, false); continue; }
                _bubbleY[i] -= speed * dt;
                if (_bubbleY[i] < surface + 1) { Spawn(i, false); continue; }
                SetLeft(dot, x + Math.Sin(_phase * 0.25 + i) * 0.8);
                SetTop(dot, _bubbleY[i]);
            }
            _boltGlow += dt;
            _bolt.Opacity = 0.75 + 0.25 * Math.Sin(_boltGlow * 5);
        }
        Place();
    }

    /// <summary>Hauteur de la surface. Le fond des poignées est rempli d'office : une batterie faible reste visible.</summary>
    private double Surface() => _h * (1 - (_level <= 0.005 ? 0 : 0.16 + 0.84 * Math.Clamp(_level, 0, 1))) - 1;

    private void Place()
    {
        double top = Surface();
        _frontMove.X = -(_phase % Wave);
        _frontMove.Y = top;
        _backMove.X = -Wave + (_phase * 0.7 % Wave);
        _backMove.Y = top - 1.2;
    }

    private void Spawn(int i, bool anywhere)
    {
        double surface = Surface();
        if (_h - surface < 4) { _bubbles[i].Dot.Visibility = Visibility.Collapsed; _bubbleY[i] = _h; return; }
        double size = 2.2 + _rnd.NextDouble() * 2.4;
        var dot = _bubbles[i].Dot;
        dot.Width = dot.Height = size;
        dot.Visibility = Visibility.Visible;
        double x = _w * (0.18 + _rnd.NextDouble() * 0.64);
        _bubbleY[i] = anywhere ? surface + _rnd.NextDouble() * (_h - surface) : _h - 2 - _rnd.NextDouble() * 4;
        _bubbles[i] = (dot, x, 7 + _rnd.NextDouble() * 12);
        SetLeft(dot, x);
        SetTop(dot, _bubbleY[i]);
    }

    private void Paint()
    {
        Color top = _low ? Color.FromRgb(0xFF, 0x6B, 0x6B) : Color.FromRgb(0x6B, 0xFF, 0x9A);
        Color bottom = _low ? Color.FromRgb(0xC8, 0x24, 0x2C) : Color.FromRgb(0x12, 0xB8, 0x5A);
        var fill = new LinearGradientBrush(top, bottom, 90) { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0, 0), EndPoint = new Point(0, _h) };
        fill.Freeze();
        _front.Fill = fill;
        _back.Fill = new SolidColorBrush(top);
    }

    /// <summary>Dessin d'origine ramené à la taille de la jauge.</summary>
    private Geometry Shape(string data)
    {
        var g = Geometry.Parse(data).Clone();
        var t = new TransformGroup();
        t.Children.Add(new TranslateTransform(-X0, -Y0));
        t.Children.Add(new ScaleTransform(_s, _s));
        g.Transform = t;
        g.Freeze();
        return g;
    }

    /// <summary>Surface ondulée (périodique : un décalage d'une longueur d'onde ne se voit pas), remplie vers le bas.</summary>
    private Geometry WaveGeometry(double amplitude)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double left = -Wave, right = _w + Wave * 2;
            c.BeginFigure(new Point(left, _h + 4), true, true);
            for (double x = left; x <= right; x += 1)
                c.LineTo(new Point(x, amplitude * Math.Sin(x / Wave * 2 * Math.PI)), true, true);
            c.LineTo(new Point(right, _h + 4), true, true);
        }
        g.Freeze();
        return g;
    }
}
