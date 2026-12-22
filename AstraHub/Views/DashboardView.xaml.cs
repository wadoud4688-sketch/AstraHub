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
        _bar = new HomeBar(() => ScrollMotion.To(Scroller, PcTitle), () => ScrollMotion.To(Scroller, PowerCard), () => ScrollMotion.To(Scroller, DisksPanel));
        BarHost.Content = _bar;
        _top.CurrentChanged += RefreshRecent;
        _hover.Tick += (_, _) => { _hover.Stop(); if (_hovered is { } g && IsVisible && Window.GetWindow(this) is { } w && MoodLayer.Front(w)) _top.Select(g); };
        _top.ArtChanged += Dress;
        Dress();
        // Le premier écran remplit la fenêtre ; le détail du PC vient dessous.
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
        HardwareText.Text = string.Join("  ·  ", new[] { Environment.MachineName, cpu, gpu }.Where(s => s.Length > 0));
        CpuSub.Text = $"{Environment.ProcessorCount} cœurs logiques";
        CpuSub.ToolTip = cpu;
        GpuSub.Text = gpu.Length > 0 ? gpu : "Carte graphique";
        GpuSub.ToolTip = gpu;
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
        this.BindVisible<Action>(h => App.Library.Changed += h, h => App.Library.Changed -= h, () => Dispatcher.BeginInvoke(RefreshRecent));
        IsVisibleChanged += (_, _) =>
        {
            App.DashboardVisible = IsVisible;
            App.UpdateMonitoring();   // disques mesurés seulement quand le Tableau de bord est affiché
            if (IsVisible) { App.Shell?.Backdrop.Scroll(_top, Scroller.VerticalOffset); RefreshRecent(); DeepToggle.IsChecked = App.Settings.DeepClean; }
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
        var glow = new System.Windows.Media.Effects.DropShadowEffect { Color = _top.Tone, BlurRadius = 34, ShadowDepth = 0, Opacity = .7 };
        glow.Freeze();
        Resources["HeroGlow"] = glow;
        Selected = _top.Current;
    }

    private void OnStats(SystemMonitor.Snapshot s)
    {
        CpuSpark.Push(s.Cpu);
        RamSpark.Push(s.RamPercent);
        GpuSpark.Push(s.Gpu ?? 0);
        if (!IsVisible) return;
        CpuGauge.AnimateTo(s.Cpu);
        CpuValue.Text = $"{s.Cpu:0}";
        _bar.Cpu.Show(_cpuName, $"{s.Cpu:0} %");
        _bar.Ram.Show(Fmt.Bytes(s.RamUsed), $"sur {Fmt.Bytes(s.RamTotal)}");
        RamGauge.AnimateTo(s.RamPercent);
        RamValue.Text = $"{s.RamPercent:0}";
        RamSub.Text = $"{Fmt.Bytes(s.RamUsed)} utilisés sur {Fmt.Bytes(s.RamTotal)}";
        if (s.Gpu is double g)
        {
            GpuGauge.AnimateTo(g);
            GpuValue.Text = $"{g:0}";
            _bar.Gpu.Show(_gpuName, $"{g:0} %");
        }
        else
        {
            GpuValue.Text = "N/D";
            GpuSub.Text = "Compteurs GPU indisponibles (pilote WDDM 2.0+ requis)";
        }
    }

    // ───────────── Consommation électrique ─────────────
    private static PowerOptions PowerOpt => App.Settings.Power;
    private bool _powerLoading;

    private void BuildPowerSettings()
    {
        _powerLoading = true;
        foreach (int w in new[] { 0, 400, 450, 500, 550, 600, 650, 700, 750, 800, 850, 1000, 1200, 1300, 1500, 1600 })
            PsuCombo.Items.Add(new ComboBoxItem { Content = w == 0 ? "Non renseignée" : w + " W", Tag = w });
        foreach (var (id, name) in new[] { ("standard", "80+ / inconnue"), ("bronze", "80+ Bronze"), ("silver", "80+ Silver"), ("gold", "80+ Gold"), ("platinum", "80+ Platinum"), ("titanium", "80+ Titanium") })
            RatingCombo.Items.Add(new ComboBoxItem { Content = name, Tag = id });
        PsuCombo.SelectedItem = PsuCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == PowerOpt.PsuWatts) ?? PsuCombo.Items[0];
        RatingCombo.SelectedItem = RatingCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == PowerOpt.Rating) ?? RatingCombo.Items[0];
        PriceBox.Text = PowerOpt.PricePerKwh.ToString("0.00##", System.Globalization.CultureInfo.CurrentCulture);
        _powerLoading = false;
    }

    private void PowerSettings_Click(object sender, RoutedEventArgs e)
    {
        if (PsuCombo.Items.Count == 0) BuildPowerSettings();
        PowerSettings.Visibility = PowerSettings.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Psu_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_powerLoading || PsuCombo.SelectedItem is not ComboBoxItem psu || RatingCombo.SelectedItem is not ComboBoxItem rating) return;
        PowerOpt.PsuWatts = (int)psu.Tag;
        PowerOpt.Rating = (string)rating.Tag;
        App.SaveSettings();
        OnPower(App.Power.Last);
    }

    private void Price_LostFocus(object sender, RoutedEventArgs e)
    {
        if (double.TryParse(PriceBox.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double price) && price is >= 0 and < 5)
        {
            PowerOpt.PricePerKwh = price;
            App.SaveSettings();
        }
        else App.Toast("Prix du kWh illisible (exemple : 0,20).", true);
        OnPower(App.Power.Last);
    }

    public void OnPower(PowerMonitor.Snapshot s)
    {
        bool known = s.Battery != null || s.Cpu != null || s.Gpu != null;
        int psu = s.Battery == null ? PowerOpt.PsuWatts : 0;
        double scale = psu > 0 ? psu : s.Battery != null ? 120 : 600;   // sans puissance connue : échelle fixe de la jauge
        if (known) PowerSpark.Push(100 * s.Load / scale);
        if (!IsVisible) return;
        PowerCpu.Text = s.Cpu is double c ? $"{c:0} W" : "N/D";
        PowerCpuSub.Text = s.Cpu != null ? "mesuré" : known ? "pas de compteur" : "lecture…";
        PowerGpu.Text = s.Gpu is double g ? $"{g:0} W" : s.HasGpu ? "N/D" : "—";
        PowerGpuSub.Text = s.Gpu != null ? s.GpuBoard ? "mesuré" : "mesuré (puce seule)" : s.HasGpu ? "non mesurable ici" : known ? "pas de carte dédiée" : "";
        PowerRest.Text = s.Battery == null ? $"≈ {s.Rest:0} W" : "compris";
        if (!known) { PowerValue.Text = "—"; return; }
        PowerGauge.AnimateTo(100 * s.Load / scale);
        PowerValue.Text = (s.Battery == null && !s.Complete ? "≥ " : "") + $"{s.Load:0}";
        string peak = App.Power.Peak > 0 ? $" · pic vu {App.Power.Peak:0} W" : "";
        PowerSub.Text = s.Battery != null ? "total mesuré sur la batterie"
            : !s.Complete ? "mesure partielle : " + (s.Cpu == null ? "processeur" : "carte graphique") + " sans capteur lisible"
            : psu > 0 ? $"{100 * s.Load / psu:0} % de {psu} W{peak}" : "indiquez la puissance de l'alim (⚙)" + peak;
        if (s.Battery != null || !s.Complete) { PowerWall.Text = "—"; PowerCost.Text = ""; }
        else
        {
            double wall = PowerMonitor.Wall(s.Load, PowerOpt);
            PowerWall.Text = $"≈ {wall:0} W";
            PowerCost.Text = $"≈ {wall / 1000 * PowerOpt.PricePerKwh:0.000} €/h";
        }
        bool high = psu > 0 && s.Load > psu * 0.9;
        _bar.Power.Show(PowerValue.Text + " W", psu > 0 && s.Complete ? $"{100 * s.Load / psu:0} % de l'alim" : s.Battery != null ? "sur la batterie" : "", high ? "Bad" : null);
        PowerWarning.Visibility = high ? Visibility.Visible : Visibility.Collapsed;
        if (high) PowerWarningText.Text = $"⚠ Charge élevée : environ {s.Load:0} W pour une alimentation de {psu} W. Les pics très courts de la carte graphique peuvent dépasser cette moyenne et faire redémarrer le PC.";
    }

    // ───────────── Stockage ─────────────
    private readonly Dictionary<int, DiskCard> _diskCards = new();

    private void OnDisks(DiskMonitor.Snapshot s)
    {
        // Disque ajouté ou retiré : on reconstruit la liste des cartes.
        if (!_diskCards.Keys.OrderBy(k => k).SequenceEqual(s.Disks.Select(d => d.Index).OrderBy(k => k)))
        {
            DisksPanel.Children.Clear();
            _diskCards.Clear();
            foreach (var disk in s.Disks)
            {
                var card = new DiskCard(this);
                _diskCards[disk.Index] = card;
                DisksPanel.Children.Add(card.Root);
            }
        }
        if (!IsVisible && _diskCards.Values.All(c => c.Filled)) return;
        foreach (var disk in s.Disks)
            _diskCards[disk.Index].Update(disk, s.Activity.GetValueOrDefault(disk.Index));
        if (s.Disks.Count == 0) return;
        int health = s.Disks.Max(d => d.Health.Level is 1 or 2 ? d.Health.Level : 0);
        _bar.Disks.Show(Fmt.Bytes(s.Disks.Sum(d => d.Volumes.Sum(v => v.Free))), health == 2 ? "disque en danger" : health == 1 ? "disque à surveiller" : "libres", health == 2 ? "Bad" : health == 1 ? "Warn" : null);
    }

    /// <summary>Carte d'un disque : état, température, espace, activité.</summary>
    private sealed class DiskCard
    {
        public Border Root { get; }
        public bool Filled { get; private set; }
        private readonly FrameworkElement _owner;
        private readonly TextBlock _name = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _sub, _badgeText = new() { FontSize = 12, FontWeight = FontWeights.SemiBold }, _footer;
        private readonly Border _badge = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(11, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
        private readonly System.Windows.Shapes.Ellipse _badgeDot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _health, _healthSub, _temp, _tempSub, _space, _spaceSub, _activity, _activitySub;
        private readonly ProgressBar _spaceBar, _activityBar;

        private Style Res(string key) => (Style)_owner.FindResource(key);
        private Brush Color(string key) => (Brush)_owner.FindResource(key);
        private TextBlock Big() => new() { FontSize = 24, FontWeight = FontWeights.SemiBold };
        private TextBlock Small() => new() { Style = Res("Dim"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap };

        public DiskCard(FrameworkElement owner)
        {
            _owner = owner;
            _sub = Small(); _footer = Small();
            _health = Big(); _healthSub = Small(); _temp = Big(); _tempSub = Small();
            _space = Big(); _spaceSub = Small(); _activity = Big(); _activitySub = Small();
            _spaceBar = new ProgressBar { Style = Res("MiniBar"), Margin = new Thickness(0, 6, 0, 6) };
            _activityBar = new ProgressBar { Style = Res("MiniBar"), Margin = new Thickness(0, 6, 0, 6), Foreground = Color("GreenGradient") };

            var icon = new Border
            {
                Width = 46, Height = 46, CornerRadius = new CornerRadius(13), Background = Color("AccentWash"), Margin = new Thickness(0, 0, 14, 0),
                Child = new TextBlock { Text = "", Style = Res("Icon"), FontSize = 20, Foreground = Color("Accent"), HorizontalAlignment = HorizontalAlignment.Center }
            };
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
            badgeRow.Children.Add(_badgeDot);
            badgeRow.Children.Add(_badgeText);
            _badge.Child = badgeRow;
            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(_name);
            title.Children.Add(_sub);
            var header = new DockPanel();
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(_badge, Dock.Right);
            header.Children.Add(icon);
            header.Children.Add(_badge);
            header.Children.Add(title);

            var tiles = new UniformGrid { Columns = 4, Margin = new Thickness(-10, 16, -10, 0) };
            tiles.Children.Add(Tile("DURÉE DE VIE", _health, null, _healthSub));
            tiles.Children.Add(Tile("TEMPÉRATURE", _temp, null, _tempSub));
            tiles.Children.Add(Tile("ESPACE UTILISÉ", _space, _spaceBar, _spaceSub));
            tiles.Children.Add(Tile("ACTIVITÉ", _activity, _activityBar, _activitySub));

            var content = new StackPanel();
            content.Children.Add(header);
            content.Children.Add(tiles);
            _footer.Margin = new Thickness(0, 12, 0, 0);
            content.Children.Add(_footer);
            Root = new Border { Style = Res("CardBorder"), Margin = new Thickness(0, 16, 0, 0), Child = content };
        }

        private StackPanel Tile(string label, TextBlock value, ProgressBar? bar, TextBlock sub)
        {
            var p = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
            p.Children.Add(new TextBlock { Text = label, Style = Res("Label") });
            p.Children.Add(value);
            if (bar != null) p.Children.Add(bar);
            p.Children.Add(sub);
            return p;
        }

        private static string Rate(double bytesPerSecond) => bytesPerSecond < 1024 ? "0 Ko/s" : Fmt.Bytes(bytesPerSecond) + "/s";

        public void Update(DiskInfo disk, DiskMonitor.Activity? activity)
        {
            Filled = true;
            var h = disk.Health;
            _name.Text = disk.Model;
            _sub.Text = $"{(disk.IsSsd ? "SSD" : "Disque dur")} {disk.Bus}  ·  {Fmt.Bytes(disk.Size)}" + (disk.Volumes.Count > 0 ? "  ·  " + string.Join(" ", disk.Volumes.Select(v => v.Letter)) : "");

            // État
            string key = h.Level switch { 0 => "Good", 1 => "Warn", 2 => "Bad", _ => "TextDim" };
            var tone = Color(key);
            _badgeText.Text = "État : " + h.Status;
            _badgeText.Foreground = tone;
            _badgeDot.Fill = tone;
            _badge.Background = new SolidColorBrush(((SolidColorBrush)tone).Color) { Opacity = 0.13 };
            _badge.ToolTip = h.Detail;

            _health.Text = h.LifePercent is int life ? life + " %" : "—";
            _health.Foreground = h.LifePercent is int l2 ? Color(l2 <= 10 ? "Bad" : l2 <= 20 ? "Warn" : "Text") : Color("TextDim");
            _healthSub.Text = h.LifePercent != null ? "restante, d'après l'usure mesurée par le disque" : h.Detail;

            _temp.Text = h.TemperatureC is int t ? t + " °C" : "—";
            _temp.Foreground = h.TemperatureC is int t2 ? Color(t2 >= 80 ? "Bad" : t2 >= 70 ? "Warn" : "Text") : Color("TextDim");
            _tempSub.Text = h.TemperatureC is int t3 ? (t3 >= 80 ? "trop chaud : le disque va ralentir" : t3 >= 70 ? "chaud" : "normale") : "non fournie par ce disque";

            // Espace : le volume le plus rempli donne le chiffre, le détail liste tous les volumes.
            if (disk.Volumes.Count == 0)
            {
                _space.Text = "—"; _spaceBar.Value = 0; _spaceSub.Text = "aucun volume avec lettre de lecteur";
            }
            else
            {
                var fullest = disk.Volumes.OrderByDescending(v => v.UsedPercent).First();
                _space.Text = $"{fullest.UsedPercent:0} %";
                _space.Foreground = Color(fullest.UsedPercent >= 95 ? "Bad" : fullest.UsedPercent >= 90 ? "Warn" : "Text");
                _spaceBar.Value = fullest.UsedPercent;
                _spaceBar.Foreground = Color(fullest.UsedPercent >= 95 ? "Bad" : fullest.UsedPercent >= 90 ? "Warn" : "AccentGradient");
                _spaceSub.Text = string.Join("\n", disk.Volumes.Select(v => $"{v.Letter}  {Fmt.Bytes(v.Used)} sur {Fmt.Bytes(v.Total)} · {Fmt.Bytes(v.Free)} libres"));
            }

            // Activité
            if (activity == null)
            {
                _activity.Text = "—"; _activityBar.Value = 0; _activitySub.Text = "mesure en cours…";
            }
            else
            {
                _activity.Text = $"{activity.ActivePercent:0} %";
                _activityBar.Value = activity.ActivePercent;
                _activitySub.Text = $"lecture {Rate(activity.ReadPerSec)}\nécriture {Rate(activity.WritePerSec)}";
            }

            var facts = new List<string>();
            if (h.PowerOnHours is long hours) facts.Add($"allumé {hours:N0} h");
            if (h.WrittenTB is double tb) facts.Add(tb >= 1 ? $"{tb:0.0} To écrits" : $"{tb * 1000:0} Go écrits");
            if (h.MediaErrors is long errors) facts.Add(errors == 0 ? "aucune erreur de données" : $"{errors} erreur(s) de données");
            if (h.SparePercent is int spare) facts.Add($"réserve de blocs {spare} %");
            if (h.Level > 0) facts.Insert(0, h.Detail);
            _footer.Text = facts.Count == 0 ? h.Detail : char.ToUpper(facts[0][0]) + string.Join("  ·  ", facts)[1..] + (h.Source.Length > 0 ? $"  —  {h.Source}" : "");
        }
    }

    // ───────────── RAM ─────────────
    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        CleanButton.IsEnabled = false;
        CleanButtonText.Text = "Libération en cours…";
        try
        {
            var r = await Task.Run(App.CleanRam);
            BeforeText.Text = Fmt.Bytes(r.UsedBefore);
            AfterText.Text = Fmt.Bytes(r.UsedAfter);
            FreedText.Text = Fmt.Bytes(Math.Max(0, r.Freed));
            RamDetail.Text = $"{r.Trimmed} processus réduits, {r.Skipped} protégés ou inaccessibles"
                + (r.StandbyPurged ? ", liste de veille purgée." : App.Settings.DeepClean && !Admin.IsElevated ? " — nettoyage profond ignoré (administrateur requis)." : ".");
            App.Toast(r.Freed > 0 ? $"{Fmt.Bytes(r.Freed)} de RAM libérés." : "La mémoire était déjà optimisée.");
        }
        catch (Exception ex)
        {
            Log.Error("Nettoyage RAM", ex);
            App.Toast("Échec du nettoyage : " + ex.Message, true);
        }
        finally
        {
            CleanButton.IsEnabled = true;
            CleanButtonText.Text = "Libérer la RAM maintenant";
        }
    }

    private void DeepToggle_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.DeepClean = DeepToggle.IsChecked == true;
        App.SaveSettings();
        if (App.Settings.DeepClean && !Admin.IsElevated)
            App.Toast("Le nettoyage profond nécessite les droits administrateur.", true);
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
        // S'arrêter sur une jaquette suffit : le jeu passe en grand, avec son décor et son ambiance.
        _hovered = button.DataContext as Game;
        _hover.Stop();
        if (_hovered != null && !ReferenceEquals(_hovered, _top.Current)) _hover.Start();
        if (button.Template.FindName("CoverSlot", button) is not Border { IsVisible: true, Child: null } slot) return;
        var cover = new TiltCover { CornerRadius = 14, MaxAngle = 12, HoverTarget = button };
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
