using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;

namespace AstraHub.Views;

public partial class DashboardView : UserControl
{
    private readonly HomeTop _top = new();
    private readonly HomeBar _bar;

    /// <summary>Jeu affiché en grand : sa jaquette est mise en avant dans la rangée.</summary>
    internal static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(nameof(Selected), typeof(Game), typeof(DashboardView));
    public Game? Selected { get => (Game?)GetValue(SelectedProperty); private set => SetValue(SelectedProperty, value); }

    public DashboardView()
    {
        InitializeComponent();
        TopHost.Content = _top;
        UnfinishedHost.Content = new UnfinishedShelf();
        _bar = new HomeBar(section => App.Shell?.OpenMonitoring(section));
        BarHost.Content = _bar;
        _top.CurrentChanged += RefreshRecent;
        _hover.Tick += (_, _) => { _hover.Stop(); if (_hovered is { } g && IsVisible && Window.GetWindow(this) is { IsActive: true }) _top.Select(g); };
        _top.ArtChanged += Dress;
        Dress();
        // Le premier écran remplit la fenêtre ; les jeux à finir viennent dessous.
        Scroller.SizeChanged += (_, e) =>
        {
            if (!e.HeightChanged) return;
            FirstScreen.MinHeight = e.NewSize.Height;
            // Fenêtre basse (taille d'origine d'AstraHub) : marges resserrées, l'état du PC reste visible sans défiler.
            bool low = e.NewSize.Height < 800;
            TopHost.Margin = new Thickness(0, low ? 0 : 24, 0, 0);
            RecentHost.Margin = new Thickness(0, low ? 28 : 54, 0, 0);
            BarHost.Margin = new Thickness(0, low ? 20 : 38, 0, 0);
        };
        Scroller.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) App.Shell?.Backdrop.Scroll(_top, e.VerticalOffset); };
        RecentList.SizeChanged += (_, e) => { if (e.WidthChanged) FitRecent(); };
        string cpu = App.Sys.CpuName, gpu = App.Sys.GpuName;
        _cpuName = HomeBar.ShortName(cpu);
        _gpuName = HomeBar.ShortName(gpu);
        _bar.Cpu.Show(_cpuName);
        _bar.Gpu.Show(_gpuName.Length > 0 ? _gpuName : "—");
        _bar.Ram.Show("—");
        _bar.Power.Show("—");
        _bar.Disks.Show("—");

        this.BindVisible<Action<SystemMonitor.Snapshot>>(h => App.Sys.Updated += h, h => App.Sys.Updated -= h, s => Dispatcher.BeginInvoke(() => OnStats(s)));
        this.BindVisible<Action<DiskMonitor.Snapshot>>(h => App.Disk.Updated += h, h => App.Disk.Updated -= h, s => Dispatcher.BeginInvoke(() => OnDisks(s)));
        OnDisks(App.Disk.Last);
        this.BindVisible<Action<PowerMonitor.Snapshot>>(h => App.Power.Updated += h, h => App.Power.Updated -= h, s => Dispatcher.BeginInvoke(() => OnPower(s)));
        this.BindVisible<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(() => { RefreshRecent(); Services.StoryReader.Refresh(); }));
        this.BindVisible<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(Services.StoryReader.Refresh));
        IsVisibleChanged += (_, _) =>
        {
            App.DashboardVisible = IsVisible;
            App.UpdateMonitoring();   // disques et consommation mesurés seulement quand quelqu'un les voit
            if (IsVisible) { App.Shell?.Backdrop.Scroll(_top, Scroller.VerticalOffset); RefreshRecent(); Services.StoryReader.Refresh(); }
        };
    }

    private readonly string _cpuName, _gpuName;
    private bool _night;
    private SolidColorBrush? _glow;

    /// <summary>Palette de nuit quand l'image du jeu occupe le fond ; lueur de la jaquette choisie, à la couleur du jeu.</summary>
    private void Dress()
    {
        if (_top.HasBackdrop != _night)
        {
            _night = _top.HasBackdrop;
            foreach (var d in Resources.MergedDictionaries.Where(d => d.Contains("Card")).ToList()) Resources.MergedDictionaries.Remove(d);
            if (_night) Resources.MergedDictionaries.Add(ThemeService.Night());
            SetResourceReference(ForegroundProperty, "Text");
        }
        var old = _glow;
        _glow = new SolidColorBrush(_top.Tone);
        if (old != null && old.Color != _top.Tone && PopupMotion.Enabled && IsVisible) _glow.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(old.Color, _top.Tone, Growth.Duration));
        Resources["HeroGlow"] = _glow;
        Feature(_top.Current, old);
    }

    // ───────────── État du PC (barre du bas) ─────────────
    private void OnStats(SystemMonitor.Snapshot s)
    {
        if (!IsVisible) return;
        _bar.Cpu.Show(_cpuName, $"{s.Cpu:0} %");
        _bar.Ram.Show(Fmt.Bytes(s.RamUsed), $"sur {Fmt.Bytes(s.RamTotal)}");
        if (s.Gpu is double g) _bar.Gpu.Show(_gpuName, $"{g:0} %");
    }

    public void OnPower(PowerMonitor.Snapshot s)
    {
        if (!IsVisible || !s.Known) return;
        int psu = s.Battery == null ? App.Settings.Power.PsuWatts : 0;
        _bar.Power.Show(s.LoadText + " W", psu > 0 && s.Complete ? $"{100 * s.Load / psu:0} % de l'alim" : s.Battery != null ? "sur la batterie" : "", s.TooHigh(psu) ? "Bad" : null);
    }

    private void OnDisks(DiskMonitor.Snapshot s)
    {
        if (s.Disks.Count == 0) return;
        int health = s.Disks.Max(d => d.Health.Level is 1 or 2 ? d.Health.Level : 0);
        _bar.Disks.Show(Fmt.Bytes(s.Disks.Sum(d => d.Volumes.Sum(v => v.Free))), health == 2 ? "disque en danger" : health == 1 ? "disque à surveiller" : "libres", health == 2 ? "Bad" : health == 1 ? "Warn" : null);
    }

    private void OpenLibrary_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate("library");

    // ───────────── Jeux récents ─────────────
    // Les jeux restent modifiables quand la page est détachée. Comparer les clés du tri, le temps joué
    // et l'identité des objets avant de reconstruire la sélection des vingt premiers.
    private readonly record struct RecentInput(Game Game, DateTime Last, double Minutes, string Name, bool Hidden);
    private RecentInput[]? _recentInputs;

    private void RefreshRecent()
    {
        Feature(_top.Current, _glow);
        var games = App.Library.Games;
        bool changed = _recentInputs?.Length != games.Count;
        if (_recentInputs?.Length != games.Count) _recentInputs = new RecentInput[games.Count];
        for (int i = 0; i < games.Count; i++)
        {
            var g = games[i];
            var (last, minutes) = PlayedText.Stats(g);
            var input = new RecentInput(g, last, minutes, g.Name, g.Hidden);
            if (ReferenceEquals(g, _recentInputs[i].Game) && input == _recentInputs[i]) continue;
            _recentInputs[i] = input;
            changed = true;
        }
        if (changed) { _recentStale = true; }
        var shelf = _top.Shelf().Take(20).ToList();
        if (!shelf.SequenceEqual(_recent)) { _recent = shelf; _recentStale = true; }
        FitRecent();
    }

    private List<Game> _recent = new();
    private bool _recentStale;

    /// <summary>Une seule ligne : la jaquette choisie (150 px), puis autant d'autres (132 px, 20 px d'écart) que la largeur en permet.</summary>
    private void FitRecent()
    {
        double width = RecentList.ActualWidth - 20;
        int fit = width <= 0 ? 8 : 1 + Math.Max(0, (int)((width - 150) / 152));
        var shown = _recent.Take(fit).ToList();
        // Le jeu affiché en grand reste visible dans la rangée.
        if (Selected is { } s && !shown.Contains(s) && shown.Count > 0 && _recent.Contains(s)) shown[^1] = s;
        if (!_recentStale && RecentList.ItemsSource is List<Game> cur && cur.SequenceEqual(shown)) return;
        _recentStale = false;
        RecentList.ItemsSource = shown;
        RecentHead.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ───────────── Jaquette mise en avant ─────────────
    private static readonly IEasingFunction Gentle = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
    private static DoubleAnimation Growth => new() { Duration = TimeSpan.FromMilliseconds(320), EasingFunction = Gentle, FillBehavior = FillBehavior.Stop };

    private static void Glide(Animatable target, DependencyProperty property, double from, double to)
    {
        var motion = Growth;
        (motion.From, motion.To) = (from, to);
        target.BeginAnimation(property, Math.Abs(from - to) < .0005 ? null : motion);
    }

    /// <summary>Les parties d'une jaquette de la rangée qui bougent quand elle est mise en avant.</summary>
    private sealed record Cover(Border Halo, FrameworkElement Grow, TranslateTransform Place, ScaleTransform Size, ScaleTransform Bar, TranslateTransform Text);

    private List<(Game Game, Cover Cover)> Covers()
    {
        var found = new List<(Game, Cover)>();
        foreach (var item in RecentList.Items)
        {
            if (item is not Game game || RecentList.ItemContainerGenerator.ContainerFromItem(item) is not ContentPresenter host || VisualTreeHelper.GetChildrenCount(host) == 0 ||
                VisualTreeHelper.GetChild(host, 0) is not Button button || button.Template.FindName("Root", button) is not FrameworkElement root) continue;
            FrameworkElement Part(string name) => (FrameworkElement)button.Template.FindName(name, button);
            T Move<T>(FrameworkElement part) where T : Transform, new()
            {
                if (part.RenderTransform is T { IsFrozen: false } known) return known;
                var fresh = new T();
                part.RenderTransform = fresh;
                return fresh;
            }
            var grow = Part("Grow");
            found.Add((game, new((Border)Part("Halo"), grow, Move<TranslateTransform>(root), Move<ScaleTransform>(grow), Move<ScaleTransform>(Part("Progress")), Move<TranslateTransform>(Part("Percent")))));
        }
        return found;
    }

    /// <summary>
    /// Met en avant la jaquette du jeu affiché en grand. La rangée prend tout de suite sa place finale, puis chaque jaquette part
    /// de l'endroit et de la taille où l'on vient de la voir : l'une grandit pendant que l'autre rétrécit, les voisines glissent.
    /// Rien n'est remis en page à chaque image. Un nouveau choix en plein mouvement repart de là où en sont les jaquettes.
    /// </summary>
    private void Feature(Game? game, Brush? glow)
    {
        if (ReferenceEquals(Selected, game)) return;
        var last = Selected;
        var covers = PopupMotion.Enabled && RecentList.IsVisible ? Covers() : [];
        Rect Seen(Cover c) => c.Grow.TransformToAncestor(RecentList).TransformBounds(new Rect(c.Grow.RenderSize));
        var before = covers.Select(c => (Place: Seen(c.Cover), Light: c.Cover.Halo.IsVisible ? c.Cover.Halo.Opacity : 0)).ToList();
        Selected = game;
        if (covers.Count == 0) return;
        foreach (var (_, c) in covers)
        {
            c.Place.BeginAnimation(TranslateTransform.XProperty, null);
            c.Size.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            c.Size.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }
        RecentList.UpdateLayout();
        for (int i = 0; i < covers.Count; i++)
        {
            var (shown, c) = covers[i];
            var now = Seen(c);
            if (now.Width <= 0 || before[i].Place.Width <= 0) continue;
            double ratio = before[i].Place.Width / now.Width;
            Glide(c.Place, TranslateTransform.XProperty, before[i].Place.X - now.X, 0);
            Glide(c.Size, ScaleTransform.ScaleXProperty, ratio, 1);
            Glide(c.Size, ScaleTransform.ScaleYProperty, ratio, 1);
            Glide(c.Bar, ScaleTransform.ScaleXProperty, ratio, 1);
            Glide(c.Text, TranslateTransform.XProperty, before[i].Place.Width - now.Width, 0);
            bool on = ReferenceEquals(shown, game);
            if (on || ReferenceEquals(shown, last) || before[i].Light > 0) Light(c.Halo, before[i].Light, on, glow, () => ReferenceEquals(shown, Selected));
        }
    }

    /// <summary>La lueur s'allume derrière la jaquette choisie et s'éteint, avec sa propre couleur, derrière celle qu'on quitte.</summary>
    private static void Light(Border halo, double from, bool on, Brush? glow, Func<bool> back)
    {
        var fade = Growth;
        (fade.From, fade.To) = (from, on ? .7 : 0);
        if (on)
        {
            halo.ClearValue(VisibilityProperty);
            halo.ClearValue(Border.BackgroundProperty);
        }
        else
        {
            halo.Visibility = Visibility.Visible;
            if (glow != null && halo.ReadLocalValue(Border.BackgroundProperty) == DependencyProperty.UnsetValue) halo.Background = glow.CloneCurrentValue();
            fade.Completed += (_, _) =>
            {
                if (back()) return;   // remise en avant entre-temps
                halo.ClearValue(VisibilityProperty);
                halo.ClearValue(Border.BackgroundProperty);
            };
        }
        halo.BeginAnimation(OpacityProperty, fade);
    }

    // Au repos la face est plane. Conserver la scène 3D dès le premier survol pour animer aussi le retour.
    private void Recent_Enter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not Button button) return;
        // S'arrêter sur une jaquette suffit : le jeu passe en grand, avec son décor.
        _hovered = button.DataContext as Game;
        _hover.Stop();
        if (_hovered != null && !ReferenceEquals(_hovered, _top.Current)) _hover.Start();
        if (button.Template.FindName("CoverSlot", button) is not Border { IsVisible: true, Child: null } slot) return;
        var cover = new TiltCover { CornerRadius = 14, MaxAngle = 20, Relief = true, HoverTarget = button };
        cover.SetBinding(TiltCover.SourceProperty, new System.Windows.Data.Binding(nameof(Game.CoverPath))
        {
            Converter = (CoverConverter)FindResource("Cover"), ConverterParameter = "card"
        });
        slot.Background = null;
        slot.Child = cover;
    }

    private Game? _hovered;
    /// <summary>Court délai : traverser la rangée pour aller ailleurs ne change pas le jeu affiché.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(170) };

    private void Recent_Leave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _hover.Stop();
        _hovered = null;
    }

    /// <summary>Au clavier, le jeu qui reçoit le repère passe en grand lui aussi.</summary>
    private void Recent_Focus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (System.Windows.Input.InputManager.Current.MostRecentInputDevice is System.Windows.Input.KeyboardDevice && sender is FrameworkElement { DataContext: Game g }) _top.Select(g);
    }

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Game g }) return;
        _hover.Stop();
        App.Shell?.Navigate("library", g);
    }
}

/// <summary>Temps noté dans le journal pour un jeu (« 9 h 34 »), sous sa jaquette.</summary>
public sealed class HomePlayed : System.Windows.Data.IValueConverter
{
    public object Convert(object? value, Type t, object? p, System.Globalization.CultureInfo c) => value is Game g && PlayedText.Stats(g).Minutes is >= 1 and double m ? GameView.Duration(m) : " ";
    public object ConvertBack(object? value, Type t, object? p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Le jeu de la jaquette est celui affiché en grand.</summary>
public sealed class SameGame : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, Type t, object? p, System.Globalization.CultureInfo c) => values.Length == 2 && values[0] is Game a && ReferenceEquals(a, values[1]);
    public object[] ConvertBack(object value, Type[] t, object? p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}
