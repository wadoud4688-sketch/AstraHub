using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Path = System.Windows.Shapes.Path;

namespace AstraHub.Views;

/// <summary>Une page d'une famille : identifiant, icône (glyphe, ou dessin du thème), nom, et comment la créer.</summary>
public sealed record HubTab(string Key, string Icon, string Text, Func<UserControl> Create, string? Geometry = null);

/// <summary>
/// Famille de pages sous une seule entrée du menu (Jeux, Performances, Image et son, Entretien) : un sélecteur en haut,
/// la page en dessous. Chaque page est créée à la première visite puis gardée ; la dernière vue de chaque famille est
/// retenue. Une nouvelle fonction s'ajoute comme une page de plus, sans allonger le menu.
/// </summary>
public sealed class HubView : UserControl
{
    private static readonly Dictionary<string, string> LastTab = new();
    private readonly string _hub;
    private readonly Dictionary<string, UserControl> _views = new();
    private readonly Dictionary<string, RadioButton> _tabs = new();
    private readonly List<HubTab> _defs;
    private readonly ContentControl _host = new() { Focusable = false };
    private readonly TranslateTransform _shift = new();
    private int _activeTab;

    public HubView(string hub, params HubTab[] tabs)
    {
        _hub = hub;
        _defs = tabs.ToList();
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var tab in tabs)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Glyph(tab));
            content.Children.Add(new TextBlock { Text = tab.Text, VerticalAlignment = VerticalAlignment.Center });
            var chip = new RadioButton { Style = (Style)FindResource("Chip"), GroupName = "Hub_" + hub, Content = content, Margin = new Thickness(_tabs.Count == 0 ? 0 : 3, 0, 0, 0), Padding = new Thickness(15, 7, 16, 7) };
            System.Windows.Automation.AutomationProperties.SetName(chip, tab.Text);
            System.Windows.Automation.AutomationProperties.SetAutomationId(chip, "Tab-" + tab.Key);
            chip.PreviewMouseLeftButtonDown += PageTransition.OnPress;
            chip.Checked += (_, _) => Show(tab.Key);
            _tabs[tab.Key] = chip;
            bar.Children.Add(chip);
        }
        var box = new Border { CornerRadius = new CornerRadius(13), Padding = new Thickness(4), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 18), Child = bar };
        box.SetResourceReference(Border.BackgroundProperty, "Raise0");
        box.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        _host.RenderTransform = _shift;
        var root = new DockPanel();
        DockPanel.SetDock(box, Dock.Top);
        root.Children.Add(box);
        root.Children.Add(_host);
        Content = root;
        Open(LastTab.GetValueOrDefault(hub, tabs[0].Key));
    }

    /// <summary>Icône du sélecteur : glyphe de la police d'icônes, ou dessin au trait (aspirateur de Dyson).</summary>
    private FrameworkElement Glyph(HubTab tab)
    {
        if (tab.Geometry == null) return new TextBlock { Text = tab.Icon, Style = (Style)FindResource("Icon"), FontSize = 12.5, Margin = new Thickness(0, 0, 8, 0) };
        var path = new Path { StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        path.SetResourceReference(Path.DataProperty, tab.Geometry);
        path.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
        return new Viewbox { Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }

    public bool Has(string key) => _tabs.ContainsKey(key);

    internal LibraryView? CachedLibrary => _views.GetValueOrDefault("bibliotheque") as LibraryView;
    internal bool CanParkLibrary => _host.Content is LibraryView library && library.GamePane.Content == null;

    /// <summary>Affiche une page de la famille et la rend (pour agir dessus, par exemple choisir un jeu dans Mods).</summary>
    public UserControl Open(string key)
    {
        if (!_tabs.ContainsKey(key)) key = _defs[0].Key;
        if (_tabs[key].IsChecked == true) return Show(key);
        _tabs[key].IsChecked = true;   // déclenche Show
        return _views[key];
    }

    private UserControl Show(string key)
    {
        LastTab[_hub] = key;
        if (!_views.TryGetValue(key, out var view)) _views[key] = view = _defs.First(d => d.Key == key).Create();
        if (_host.Content == view) return view;
        bool animate = _host.Content != null && IsVisible;
        int next = _defs.FindIndex(t => t.Key == key);
        int direction = next < _activeTab ? -1 : 1;
        _activeTab = next;
        _host.Content = view;
        // À l'ouverture de la famille, la fenêtre anime déjà tout le contenu.
        if (animate) PageTransition.Play(_host, _shift, direction);
        return view;
    }
}

internal static class PageTransition
{
    // Seul le réglage est partagé. Chaque élément possède sa propre surface pendant le mouvement.
    private static readonly BitmapCache TransitionCache = CreateCache();
    private static readonly CubicEase Ease = CreateEase();

    private static CubicEase CreateEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private static BitmapCache CreateCache()
    {
        // Le cache disparaît au repos. Pendant le mouvement, conserver les fractions de pixel.
        var cache = new BitmapCache { SnapsToDevicePixels = false };
        cache.Freeze();
        return cache;
    }

    private static int AnimationRate(Visual visual)
    {
        if (App.Settings.SoftwareRendering || RenderCapability.Tier < 0x20000 ||
            PresentationSource.FromVisual(visual) is not HwndSource source || source.Handle == IntPtr.Zero)
            return 0;
        var screen = System.Windows.Forms.Screen.FromHandle(source.Handle);
        return Math.Min(Core.Screens.CurrentHz(screen.DeviceName), 280);
    }

    // Réveiller le rendu dès l'appui, sans attendre ni intercepter le clic.
    internal static void OnPress(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is RadioButton button) Press(button);
    }

    internal static void Press(RadioButton button)
    {
        if (button.IsChecked == true || !button.IsEnabled || !SystemParameters.ClientAreaAnimation ||
            SystemParameters.HighContrast) return;
        int rate = AnimationRate(button);
        if (rate <= 60) return;
        var pulse = new DoubleAnimation(.76, 1, TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(pulse, rate);
        button.BeginAnimation(UIElement.OpacityProperty, pulse);
    }

    internal static void MoveMarker(FrameworkElement marker, TranslateTransform shift, double target, bool animate)
    {
        double from = shift.Y;
        shift.Y = target;
        if (!animate || from == target || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
        {
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            return;
        }
        var motion = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(210))
            { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };
        int rate = AnimationRate(marker);
        if (rate > 60) Timeline.SetDesiredFrameRate(motion, rate);
        shift.BeginAnimation(TranslateTransform.YProperty, motion);
    }

    /// <summary>
    /// Lentille de verre du dock (mode Liquid Glass) : elle glisse vers l'onglet choisi en s'étirant comme une goutte,
    /// puis se pose avec un léger rebond. Cible négative : lentille masquée. Une lentille qui apparaît est posée
    /// directement, sans trajet.
    /// </summary>
    internal static void MoveLens(FrameworkElement lens, TranslateTransform shift, ScaleTransform scale, double target, double pitch, bool animate)
    {
        double from = shift.Y;
        bool show = target >= 0, wasVisible = lens.Visibility == Visibility.Visible;
        lens.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        shift.Y = target;
        if (!animate || !wasVisible || from == target || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
        {
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            return;
        }
        double jump = Math.Min(4, Math.Abs(target - from) / pitch);
        var time = TimeSpan.FromMilliseconds(380 + 40 * jump);
        var move = new DoubleAnimation(from, target, time)
        {
            EasingFunction = new ElasticEase { Oscillations = 1, Springiness = 7, EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        // La goutte s'allonge dans le sens du trajet et s'affine, puis reprend sa forme.
        var settle = new ElasticEase { Oscillations = 1, Springiness = 6, EasingMode = EasingMode.EaseOut };
        var rise = new SineEase { EasingMode = EasingMode.EaseOut };
        var stretch = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop, Duration = time };
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1 + Math.Min(0.3, 0.12 * jump), KeyTime.FromPercent(0.22), rise));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1), settle));
        var thin = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop, Duration = time };
        thin.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(0)));
        thin.KeyFrames.Add(new EasingDoubleKeyFrame(1 - Math.Min(0.12, 0.04 * jump), KeyTime.FromPercent(0.22), rise));
        thin.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1), settle));
        int rate = AnimationRate(lens);
        if (rate > 60)
            foreach (var t in new Timeline[] { move, stretch, thin }) Timeline.SetDesiredFrameRate(t, rate);
        shift.BeginAnimation(TranslateTransform.YProperty, move);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, stretch);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, thin);
    }

    internal static void Play(ContentControl host, TranslateTransform shift, int tabDirection = 0)
        => Play(host, shift, tabDirection, 1);

    internal static void Play(ContentControl host, TranslateTransform shift, int tabDirection, int pageDirection, bool sound = true)
    {
        bool tab = tabDirection != 0;
        if (sound && App.Settings.NavigationSounds && host.IsVisible && Window.GetWindow(host)?.IsActive == true)
            Core.UiSounds.Navigate(tab);
        var axis = tab ? TranslateTransform.XProperty : TranslateTransform.YProperty;
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
        {
            host.BeginAnimation(UIElement.OpacityProperty, null);
            shift.BeginAnimation(axis, null);
            ReleaseCache(host);
            return;
        }
        // En navigation rapide, éviter de réassombrir la page et de relancer un grand déplacement.
        bool interrupted = (tab ? shift.X : shift.Y) != 0;
        var fade = new DoubleAnimation(interrupted ? Math.Max(.82, host.Opacity) : .78, 1, TimeSpan.FromMilliseconds(140))
            { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };
        double distance = tab ? 24 * tabDirection : 22 * pageDirection;
        var slide = new DoubleAnimation(interrupted ? distance * .25 : distance, 0,
            TimeSpan.FromMilliseconds(interrupted ? 140 : 190))
            { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };
        int rate = AnimationRate(host);
        if (rate > 60)
        {
            // Le fondu entretient le rendu lorsque le déplacement devient inférieur au pixel.
            fade.Duration = slide.Duration;
            Timeline.SetDesiredFrameRate(fade, rate);
            Timeline.SetDesiredFrameRate(slide, rate);
            if (host.CacheMode == null) host.CacheMode = TransitionCache;
        }
        // Une nouvelle navigation remplace l'horloge précédente, y compris si l'écran a changé.
        slide.Completed += (_, _) => ReleaseCache(host);
        host.BeginAnimation(UIElement.OpacityProperty, fade);
        shift.BeginAnimation(axis, slide);
    }

    private static void ReleaseCache(ContentControl host)
    {
        if (ReferenceEquals(host.CacheMode, TransitionCache)) host.ClearValue(UIElement.CacheModeProperty);
    }
}
