using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using AstraHub.Controls;
using AstraHub.Models;

namespace AstraHub.Views;

/// <summary>
/// Briques communes aux pages Super Boost et Latency, dans le style de la bibliothèque et de la page de jeu :
/// bandeau d'état avec la grande tuile animée, réglages compacts sur deux colonnes, listes en étiquettes.
/// </summary>
internal static class PerfParts
{
    public static T Res<T>(string key) => (T)Application.Current.FindResource(key);

    public static TextBlock Glyph(string g, double size) => new() { Text = g, FontFamily = Res<FontFamily>("IconFont"), FontSize = size, VerticalAlignment = VerticalAlignment.Center };

    public static TextBlock Label(string text) => new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center }
        .Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"));

    public static TextBlock Dim(string text, double size = 11.5) => new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }
        .Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"));

    public static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>Bouton avec icône et texte (style du thème : PrimaryButton ou GhostButton).</summary>
    public static Button Button(string glyph, string text, string style, Action click, out TextBlock label)
    {
        label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        var b = new Button { Style = Res<Style>(style), Padding = new Thickness(16, 9, 18, 9), Margin = new Thickness(0, 0, 10, 0),
            Content = Row(Glyph(glyph, 14).Tweak(g => g.Margin = new Thickness(0, 0, 8, 0)), label) };
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Petite pastille de compte (« 11 / 12 »).</summary>
    public static Border Count(TextBlock text)
    {
        text.FontSize = 11; text.FontWeight = FontWeights.Bold;
        text.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        return new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3), Child = text, VerticalAlignment = VerticalAlignment.Center }
            .Tweak(b => b.SetResourceReference(Border.BackgroundProperty, "AccentWash"));
    }

    /// <summary>Carte avec un en-tête (étiquette, compte à droite) et un contenu.</summary>
    public static Border Card(UIElement header, UIElement body, Thickness margin)
    {
        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(body);
        return new Border { Style = Res<Style>("CardBorder"), Padding = new Thickness(16, 14, 16, 12), Margin = margin, Child = stack };
    }

    public static DockPanel Header(string title, TextBlock? count, params UIElement[] before)
    {
        var d = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
        if (count != null) { var c = Count(count); DockPanel.SetDock(c, Dock.Right); d.Children.Add(c); }
        foreach (var b in before) { DockPanel.SetDock(b, Dock.Left); if (b is FrameworkElement f) f.Margin = new Thickness(0, 0, 8, 0); d.Children.Add(b); }
        d.Children.Add(Label(title));
        return d;
    }

    /// <summary>Réglages sur deux colonnes (ou une), remplis ligne par ligne.</summary>
    public static Grid Options(IReadOnlyList<UIElement> rows, int columns)
    {
        var g = new Grid();
        for (int c = 0; c < columns; c++)
        {
            if (c > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        for (int r = 0; r < (rows.Count + columns - 1) / columns; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < rows.Count; i++)
        {
            Grid.SetRow(rows[i], i / columns);
            Grid.SetColumn(rows[i], i % columns * 2);
            g.Children.Add(rows[i]);
        }
        return g;
    }

    /// <summary>
    /// Une ligne de réglage : icône, nom, moment où il agit (« en jeu », « au départ »), interrupteur. L'explication
    /// complète est dans l'infobulle, avec la valeur actuelle quand on la connaît.
    /// </summary>
    public sealed class Option
    {
        public Border Root { get; }
        public TextBlock Current { get; } = new() { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        private readonly Border _icon;
        private readonly TextBlock _glyph;
        private readonly CheckBox _switch;
        public Func<bool> Get { get; }
        public event Action? Changed;

        public Option(string glyph, string title, string? when, string description, Func<bool> get, Action<bool> set, Func<bool>? confirmOn = null)
        {
            Get = get;
            _glyph = Glyph(glyph, 13.5).Tweak(t => t.HorizontalAlignment = HorizontalAlignment.Center);
            _icon = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Child = _glyph, Margin = new Thickness(0, 0, 10, 0) };
            _switch = new CheckBox { Style = Res<Style>("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Center, LayoutTransform = new ScaleTransform(0.85, 0.85), Margin = new Thickness(8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(_switch, title);
            _switch.Click += (_, _) =>
            {
                // Réglage à risque : il faut confirmer en connaissance de cause avant de l'activer.
                if (_switch.IsChecked == true && confirmOn != null && !confirmOn()) { _switch.IsChecked = false; return; }
                set(_switch.IsChecked == true);
                App.SaveSettings();
                Show();
                Changed?.Invoke();
            };
            var name = new TextBlock { Text = title, FontSize = 12.8, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");

            var dock = new DockPanel();
            DockPanel.SetDock(_icon, Dock.Left);
            DockPanel.SetDock(_switch, Dock.Right);
            dock.Children.Add(_icon);
            dock.Children.Add(_switch);
            if (when != null)
            {
                var tag = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
                    Child = new TextBlock { Text = when.ToUpperInvariant(), FontSize = 9.5, FontWeight = FontWeights.Bold }.Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim")) };
                tag.SetResourceReference(Border.BorderBrushProperty, "Stroke");
                DockPanel.SetDock(tag, Dock.Right);
                dock.Children.Add(tag);
            }
            dock.Children.Add(name);

            var tip = new StackPanel { MaxWidth = 360 };
            tip.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            tip.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), Opacity = 0.8 });
            Current.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
            tip.Children.Add(Current);

            Root = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), Child = dock, Background = Brushes.Transparent, ToolTip = tip };
            Root.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            ToolTipService.SetInitialShowDelay(Root, 350);
            ToolTipService.SetShowDuration(Root, 30000);
            Show();
        }

        public bool On => _switch.IsChecked == true;

        public void SetCurrent(string text) { Current.Text = "Actuellement : " + text; Current.Visibility = Visibility.Visible; }

        private void Show()
        {
            bool on = On;
            _icon.SetResourceReference(Border.BackgroundProperty, on ? "AccentWash" : "Raise2");
            _glyph.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "TextDim");
        }
    }

    /// <summary>Étiquette d'une liste (service, application) : un clic l'active ou la désactive, clic droit pour la retirer.</summary>
    public static Border Chip(NamedToggle item, Action changed, Action remove)
    {
        var check = Glyph("\uE73E", 10).Tweak(g => g.Margin = new Thickness(0, 0, 5, 0));
        var text = new TextBlock { Text = item.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var chip = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(10, 4, 11, 5), Margin = new Thickness(0, 0, 7, 7), Cursor = Cursors.Hand,
            Child = Row(check, text) };
        var tip = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 320 };
        tip.SetBinding(TextBlock.TextProperty, new Binding(nameof(NamedToggle.Info)) { Source = item, StringFormat = "{0}\nClic : activer ou désactiver · clic droit : retirer de la liste" });
        chip.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(chip, item.Name);
        void Show()
        {
            bool on = item.Enabled;
            check.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            chip.SetResourceReference(Border.BackgroundProperty, on ? "AccentWash" : "Raise1");
            chip.SetResourceReference(Border.BorderBrushProperty, on ? "Accent2Line" : "Stroke");
            check.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            text.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "TextDim");
            chip.Opacity = on ? 1 : 0.7;
        }
        chip.MouseLeftButtonUp += (_, _) => { item.Enabled = !item.Enabled; App.SaveSettings(); Show(); changed(); };
        var menu = new ContextMenu { Style = Res<Style>("DarkMenu") };
        var del = new MenuItem { Header = "Retirer de la liste", Style = Res<Style>("DarkMenuItem"), Tag = "\uE74D" };
        del.Click += (_, _) => remove();
        menu.Items.Add(del);
        chip.ContextMenu = menu;
        Show();
        return chip;
    }

    /// <summary>Étiquette « + Ajouter » en pointillés.</summary>
    public static FrameworkElement AddChip(string tip, Action click)
    {
        var dash = new Rectangle { RadiusX = 14, RadiusY = 14, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 2 } };
        dash.SetResourceReference(Shape.StrokeProperty, "Accent2Line");
        var text = Row(Glyph("\uE710", 10).Tweak(g => g.Margin = new Thickness(0, 0, 5, 0)), new TextBlock { Text = "Ajouter", FontSize = 12, FontWeight = FontWeights.SemiBold });
        TextElement.SetForeground(text, Res<Brush>("Accent"));
        text.SetResourceReference(TextElement.ForegroundProperty, "Accent");
        text.Margin = new Thickness(10, 4, 11, 5);
        var g = new Grid { Margin = new Thickness(0, 0, 7, 7), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = tip };
        g.Children.Add(dash);
        g.Children.Add(text);
        g.MouseLeftButtonUp += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(g, "Ajouter");
        return g;
    }

    /// <summary>Carte orange des options hardcore (contrepartie réelle, confirmation demandée).</summary>
    public static Border Hardcore(string glyph, string title, UIElement detail, UIElement action, string tip)
    {
        var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = Glyph(glyph, 15).Tweak(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.SetResourceReference(TextBlock.ForegroundProperty, "Warn"); }) };
        icon.SetResourceReference(Border.BackgroundProperty, "WarnWash");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(detail);
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(action, Dock.Right);
        if (action is FrameworkElement fa) { fa.VerticalAlignment = VerticalAlignment.Center; fa.Margin = new Thickness(12, 0, 0, 0); }
        dock.Children.Add(icon);
        dock.Children.Add(action);
        dock.Children.Add(text);
        var inner = new Border { Padding = new Thickness(14, 12, 14, 12), Child = dock, CornerRadius = new CornerRadius(15) };
        inner.SetResourceReference(Border.BackgroundProperty, "WarnWash");
        var card = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Child = inner, ToolTip = new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 } };
        card.SetResourceReference(Border.BackgroundProperty, "Card");
        card.SetResourceReference(Border.BorderBrushProperty, "WarnLine");
        ToolTipService.SetShowDuration(card, 30000);
        return card;
    }
}

/// <summary>
/// Bandeau d'état d'un mode : grande tuile animée (mêmes formes que les icônes de la barre du haut), titre, détails
/// et boutons. Lueur aux couleurs du thème quand le mode est actif.
/// </summary>
internal sealed class ModeHero : Grid
{
    public readonly TextBlock Kicker = new() { FontSize = 11, FontWeight = FontWeights.Bold };
    public readonly TextBlock Title = new() { FontSize = 28, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 3, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") };
    public readonly TextBlock Meta = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    public readonly TextBlock Status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    public readonly StackPanel Buttons = new() { Orientation = Orientation.Horizontal };
    private readonly Ellipse _dot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _glow;
    public ModeTile Tile { get; }

    public ModeHero(bool latency, string kicker)
    {
        Height = 184;
        Kicker.Text = kicker.ToUpperInvariant();
        Title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Meta.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        Status.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");

        var bg = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1) };
        bg.SetResourceReference(Border.BackgroundProperty, "Card");
        bg.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        Children.Add(bg);

        // Lueur : dégradé de la couleur du thème depuis la tuile vers la droite, plus un halo derrière la tuile.
        Color a = ((SolidColorBrush)PerfParts.Res<Brush>(latency ? "Accent2" : "Accent")).Color;
        var wash = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0.35) };
        wash.GradientStops.Add(new GradientStop(Color.FromArgb(0x30, a.R, a.G, a.B), 0));
        wash.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, a.R, a.G, a.B), 0.62));
        var halo = new RadialGradientBrush { Center = new Point(0.1, 0.5), GradientOrigin = new Point(0.1, 0.5), RadiusX = 0.22, RadiusY = 0.9 };
        halo.GradientStops.Add(new GradientStop(Color.FromArgb(0x48, a.R, a.G, a.B), 0));
        halo.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, a.R, a.G, a.B), 1));
        var glow = new Grid();
        glow.Children.Add(new Border { CornerRadius = new CornerRadius(18), Background = wash });
        glow.Children.Add(new Border { CornerRadius = new CornerRadius(18), Background = halo });
        _glow = new Border { Child = glow, Opacity = 0, IsHitTestVisible = false };
        Children.Add(_glow);

        Tile = new ModeTile(latency, 112) { Margin = new Thickness(0, 0, 30, 0), VerticalAlignment = VerticalAlignment.Center };
        var meta = PerfParts.Row(_dot, Meta).Tweak(r => r.Margin = new Thickness(0, 0, 0, 16));
        var actions = new DockPanel();
        DockPanel.SetDock(Buttons, Dock.Left);
        actions.Children.Add(Buttons);
        actions.Children.Add(Status);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Kicker);
        text.Children.Add(Title);
        text.Children.Add(meta);
        text.Children.Add(actions);
        var dock = new DockPanel { Margin = new Thickness(30, 22, 26, 22) };
        DockPanel.SetDock(Tile, Dock.Left);
        dock.Children.Add(Tile);
        dock.Children.Add(text);
        Children.Add(dock);
        Loaded += (_, _) => GameView.ClipRounded(this, 18);
        SizeChanged += (_, _) => GameView.ClipRounded(this, 18);
    }

    public void Show(bool on)
    {
        Tile.Show(on);
        _glow.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(350)));
        Kicker.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "TextDim");
        _dot.SetResourceReference(Shape.FillProperty, on ? "Good" : "TextDim");
        _dot.Effect = on ? new DropShadowEffect { Color = ((SolidColorBrush)PerfParts.Res<Brush>("Good")).Color, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.9 } : null;
    }

    /// <summary>Détails avec les chiffres en gras : « **12** réglages · … ».</summary>
    public void SetMeta(params (string Text, bool Bold)[] parts)
    {
        Meta.Inlines.Clear();
        foreach (var (t, bold) in parts)
        {
            var run = new Run(t);
            if (bold) { run.FontWeight = FontWeights.SemiBold; run.SetResourceReference(TextElement.ForegroundProperty, "Text"); }
            Meta.Inlines.Add(run);
        }
    }
}

/// <summary>
/// Grande tuile d'un mode, mêmes formes et animations que les icônes de la barre du haut : éclair où une charge de
/// lumière remonte (Super Boost), cible avec un radar qui tourne (Latency). Les animations s'arrêtent quand la page
/// n'est pas affichée ou qu'AstraHub n'est pas au premier plan.
/// </summary>
internal sealed class ModeTile : Grid
{
    private const string Square = "M30,0 H70 A30,30 0 0 1 100,30 V70 A30,30 0 0 1 70,100 H30 A30,30 0 0 1 0,70 V30 A30,30 0 0 1 30,0 Z ";
    private const string Bolt = "M58,14 L27,56 L47,56 L41,86 L73,43 L53,43 Z";
    private const string Target = "M50,20 A30,30 0 1 1 49.99,20 Z M50,29 A21,21 0 1 1 49.99,29 Z M50,43 A7,7 0 1 1 49.99,43 Z M47,8 H53 V20 H47 Z M47,80 H53 V92 H47 Z M8,47 H20 V53 H8 Z M80,47 H92 V53 H80 Z";

    private readonly bool _latency;
    private readonly Path _on;
    private readonly Border _outline;
    private readonly Path? _charge;
    private readonly TranslateTransform? _chargeMove;
    private readonly Canvas? _radar;
    private readonly RotateTransform? _turn;
    private readonly ScaleTransform _pop = new();
    private bool _active, _moving, _was;

    public ModeTile(bool latency, double size)
    {
        _latency = latency;
        Width = Height = size;
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _pop;
        var shape = Geometry.Parse("F0 " + Square + (latency ? Target : Bolt));
        var basePath = new Path { Data = shape, Stretch = Stretch.Uniform };
        basePath.SetResourceReference(Shape.FillProperty, "AccentGradient");
        Children.Add(basePath);
        _on = new Path { Data = shape, Stretch = Stretch.Uniform, Opacity = 0 };
        if (latency)
        {
            _on.Fill = new LinearGradientBrush(((SolidColorBrush)PerfParts.Res<Brush>("Accent2")).Color, ((SolidColorBrush)PerfParts.Res<Brush>("Good")).Color, 45);
            _on.Effect = new DropShadowEffect { Color = ((SolidColorBrush)PerfParts.Res<Brush>("Accent2")).Color, BlurRadius = size / 3, ShadowDepth = 0, Opacity = 0.55 };
        }
        else
        {
            _on.SetResourceReference(Shape.FillProperty, "AccentGradient");
            _on.Effect = new DropShadowEffect { Color = ((SolidColorBrush)PerfParts.Res<Brush>("Accent")).Color, BlurRadius = size / 3, ShadowDepth = 0, Opacity = 0.6 };
        }
        Children.Add(_on);
        if (!latency)
        {
            // La charge : une bande de lumière qui traverse l'éclair de bas en haut.
            _chargeMove = new TranslateTransform(0, 1);
            var fill = new LinearGradientBrush { StartPoint = new Point(0, 1), EndPoint = new Point(0, 0), RelativeTransform = _chargeMove };
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), 0));
            fill.GradientStops.Add(new GradientStop(Colors.White, 0.5));
            fill.GradientStops.Add(new GradientStop(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), 1));
            _charge = new Path { Data = Geometry.Parse("M0,0 M100,100 " + Bolt), Stretch = Stretch.Uniform, Opacity = 0, IsHitTestVisible = false, Fill = fill };
            Children.Add(_charge);
        }
        _outline = new Border { CornerRadius = new CornerRadius(size * 0.3), BorderThickness = new Thickness(Math.Max(1, size / 30)) };
        _outline.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        Children.Add(_outline);
        if (latency)
        {
            // Radar : deux arcs qui tournent autour de la tuile (coordonnées sur 100, mises à l'échelle).
            _turn = new RotateTransform(0, 50, 50);
            _radar = new Canvas { Width = 100, Height = 100, Opacity = 0, IsHitTestVisible = false };
            var group = new TransformGroup();
            group.Children.Add(_turn);
            group.Children.Add(new ScaleTransform(size / 100, size / 100));
            _radar.RenderTransform = group;
            var a1 = new Path { Data = Geometry.Parse("M50,-15 A65,65 0 0 1 115,50"), StrokeThickness = 6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var a2 = new Path { Data = Geometry.Parse("M50,115 A65,65 0 0 1 -15,50"), StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0.45 };
            a1.SetResourceReference(Shape.StrokeProperty, "Accent2");
            a2.SetResourceReference(Shape.StrokeProperty, "Accent2");
            _radar.Children.Add(a1);
            _radar.Children.Add(a2);
            Children.Add(new Canvas { Width = size, Height = size, IsHitTestVisible = false, Children = { _radar } });
        }
        IsVisibleChanged += (_, _) => Animate();
        // Fenêtre retenue à l'abonnement : le désabonnement vise la même, même si la fenêtre principale change entre-temps.
        Window? win = null;
        EventHandler moved = (_, _) => Animate();
        Loaded += (_, _) => { if (win == null && Application.Current?.MainWindow is Window w) { win = w; w.Activated += moved; w.Deactivated += moved; } };
        Unloaded += (_, _) => { if (win != null) { win.Activated -= moved; win.Deactivated -= moved; win = null; } };
    }

    public void Show(bool on)
    {
        _active = on;
        _on.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(350)));
        _outline.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0 : 1, TimeSpan.FromMilliseconds(350)));
        BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0.55, TimeSpan.FromMilliseconds(350)));
        if (on && !_was && IsLoaded)
        {
            var bounce = new DoubleAnimationUsingKeyFrames();
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(1.12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), new CubicEase { EasingMode = EasingMode.EaseOut }));
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560)), new ElasticEase { Oscillations = 1, Springiness = 4 }));
            _pop.BeginAnimation(ScaleTransform.ScaleXProperty, bounce);
            _pop.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
        }
        _was = on;
        Animate();
    }

    private void Animate()
    {
        var win = Application.Current?.MainWindow;
        bool move = _active && IsVisible && (win == null || win.IsActive);
        if (move != _moving)
        {
            _moving = move;
            if (_latency)
            {
                if (move) _turn!.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
                else _turn!.BeginAnimation(RotateTransform.AngleProperty, null);
            }
            else if (move)
            {
                var sweep = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
                sweep.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                sweep.KeyFrames.Add(new EasingDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.9)), new SineEase { EasingMode = EasingMode.EaseInOut }));
                sweep.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.6))));
                _chargeMove!.BeginAnimation(TranslateTransform.YProperty, sweep);
            }
            else _chargeMove!.BeginAnimation(TranslateTransform.YProperty, null);
        }
        if (_charge != null) _charge.BeginAnimation(OpacityProperty, new DoubleAnimation(!_active ? 0 : move ? 1 : 0.55, TimeSpan.FromMilliseconds(250)));
        _radar?.BeginAnimation(OpacityProperty, new DoubleAnimation(_active ? 1 : 0, TimeSpan.FromMilliseconds(300)));
    }
}
