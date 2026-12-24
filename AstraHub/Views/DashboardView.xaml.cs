using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
        var glow = new System.Windows.Media.SolidColorBrush(_top.Tone);
        glow.Freeze();
        Resources["HeroGlow"] = glow;
        Selected = _top.Current;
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
        Selected = _top.Current;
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
