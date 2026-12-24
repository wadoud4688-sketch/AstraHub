using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Une partie en pleine page, sur l'image du jeu : durée, quatre mesures comparées à la partie d'avant, et les images par
/// seconde du début à la fin sur toute la largeur de la fenêtre. S'ouvre à la fin d'une partie et depuis le Journal. Tout
/// vient des mesures prises pendant la partie.
/// </summary>
internal sealed class SessionPage : UserControl
{
    private readonly PlaySession _session;
    private readonly PerfReport _perf;
    private readonly Action? _close;
    private readonly bool _still;
    private readonly Grid _root = new();
    private readonly RowDefinition _curveRow = new() { Height = new GridLength(354) };
    private readonly TextBlock _kicker = new() { FontSize = 12, FontWeight = FontWeights.Bold };
    private readonly ContentControl _title = new() { Focusable = false, Margin = new Thickness(0, 18, 0, 14) };
    private readonly TextBlock _when = new() { FontSize = 15, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly ContentControl _crash = new() { Focusable = false, Width = 420, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Grid _figures = new();
    private readonly SessionCurve _curve;
    private readonly Border _sheet = new() { Visibility = Visibility.Collapsed };
    private BackdropArt? _art;
    private HubView? _hub;

    public PlaySession Session => _session;

    /// <param name="art">Image déjà chargée, pour une image à enregistrer ; sinon chargée hors du fil d'interface.</param>
    public SessionPage(PlaySession session, IReadOnlyList<PlaySession> sessions, Action? close, BackdropArt? art = null)
    {
        _session = session;
        _perf = session.Perf ?? new PerfReport();
        _close = close;
        _still = art != null;
        _art = art;
        _curve = new SessionCurve(_perf.FtAvg);
        Focusable = !_still;
        FocusVisualStyle = null;
        Resources.MergedDictionaries.Add(ThemeService.Night());
        SetResourceReference(ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(this, "Partie de " + session.Name);

        // ── Jeu, durée et date ──
        var ended = session.Start.AddMinutes(session.Minutes);
        string day = session.Start.ToString(session.Start.Year == DateTime.Today.Year ? "dddd d MMMM" : "dddd d MMMM yyyy");
        _when.Text = $"{char.ToUpper(day[0])}{day[1..]}, de {Hour(session.Start)} à {Hour(ended)}";
        var left = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0),
            Children = { _kicker, _title, Big(GameView.Duration(session.Minutes), 60, FontWeights.ExtraBold), _when } };
        Backdrop.Still(left);
        Backdrop.Still(_curve);
        var top = new Grid { Children = { left } };

        if (!_still)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            actions.Children.Add(GameView.GlassAction("\uE72D", "Enregistrer l'image", "Enregistre cette partie en PNG, à partager ou à garder", SaveImage));
            if (JournalView.GameOf(session.Key) is { } game)
            {
                var again = new Button { Style = Res<Style>("PrimaryButton"), Padding = new Thickness(26, 0, 26, 0), Height = 46, Margin = new Thickness(10, 0, 0, 0), Tag = 13,
                    Content = Row(Glyph("\uE768", 15), new TextBlock { Text = "Rejouer", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }) };
                System.Windows.Automation.AutomationProperties.SetName(again, "Rejouer");
                again.Click += async (_, _) => await App.Launcher.LaunchAsync(game);
                actions.Children.Add(again);
            }
            actions.Children.Add(GameView.GlassButton("\uE711", "Fermer (Échap)", Leave));
            top.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 0, 0), Children = { actions, _crash } });
        }

        // ── Quatre mesures ──
        Figures(sessions);

        // ── Sous la courbe ──
        double slice = _perf.FtAvg is { Length: > 1 } ft ? _perf.Minutes * 60 / ft.Length : 0;
        var bottom = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, LastChildFill = false };
        if (_curve.HasData) bottom.Children.Add(Dim(slice is >= 40 and <= 95 ? "Images par seconde, minute par minute" : "Images par seconde, du début à la fin", 12.5));
        var stutters = new TextBlock { FontSize = 12.5, Text = Stutters(_perf) };
        DockPanel.SetDock(stutters, Dock.Right);
        bottom.Children.Add(stutters);
        if (!_still)
        {
            stutters.Inlines.Add(new Run("   \uE76C") { FontFamily = Res<FontFamily>("IconFont"), FontSize = 11 });
            stutters.Cursor = Cursors.Hand;
            stutters.Background = Brushes.Transparent;
            stutters.Padding = new Thickness(12, 6, 0, 6);
            stutters.Margin = new Thickness(0, -6, 0, -6);
            stutters.ToolTip = "Voir le détail de la partie";
            stutters.MouseLeftButtonUp += (_, e) => { e.Handled = true; ToggleSheet(); };
        }

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(_curveRow);
        Grid.SetRow(_figures, 2);
        Grid.SetRow(bottom, 3);
        Grid.SetRowSpan(_sheet, 4);
        _root.Children.Add(top);
        _root.Children.Add(_figures);
        _root.Children.Add(bottom);
        _root.Children.Add(_sheet);
        Content = _root;
        ShowEnd();
        ShowArt();
        if (_still) return;

        Loaded += (_, _) => { Show(); Focus(); };
        IsVisibleChanged += (_, _) => Show();
        Unloaded += (_, _) => { _hub?.Uncover(this); App.Shell?.Backdrop.Leave(this); };
        SizeChanged += (_, _) => Fit(App.Shell?.Backdrop.ActualHeight ?? ActualHeight + 90);
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (_sheet.Visibility == Visibility.Visible) ToggleSheet(); else Leave();
        };
        // Le diagnostic d'un plantage arrive quelques secondes après la fin de la partie.
        this.Bind<Action>(h => App.Play.Changed += h, h => App.Play.Changed -= h, () => Dispatcher.BeginInvoke(ShowEnd));
        LoadAsync();
    }

    private static string Hour(DateTime t) => $"{t.Hour} h {t.Minute:00}";
    private static TextBlock Big(string text, double size, FontWeight weight) => new() { Text = text, FontSize = size, FontWeight = weight, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), LineHeight = size * 1.06, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    private void Leave() => _close?.Invoke();

    /// <summary>Fin normale, ou plantage avec sa cause probable.</summary>
    private void ShowEnd()
    {
        bool crashed = _session.Crash != null;
        _kicker.Text = crashed ? "PARTIE INTERROMPUE PAR UN PLANTAGE" : "PARTIE TERMINÉE";
        if (crashed) _kicker.SetResourceReference(TextBlock.ForegroundProperty, "Bad");
        _crash.Content ??= crashed ? PerfReportCard.CrashBox(_session.Crash!) : null;
        _crash.Visibility = crashed ? Visibility.Visible : Visibility.Collapsed;
    }

    // ───────────── Mesures ─────────────
    private void Figures(IReadOnlyList<PlaySession> sessions)
    {
        var p = _perf;
        var measured = sessions.Where(x => x.Key == _session.Key && !ReferenceEquals(x, _session) && x.Start < _session.Start && x.Perf is { Minutes: >= 2, Fps: > 0 }).OrderBy(x => x.Start).Select(x => x.Perf!).ToList();
        var b = measured.LastOrDefault();
        // Un écart vient d'abord des réglages graphiques quand ils ne sont pas les mêmes : le dire.
        bool other = b != null && (p.SettingsChanged || (p.Settings != null && b.Settings != null && p.Settings != b.Settings) || (p.FrameGenOn != null && b.FrameGenOn != null && p.FrameGenOn != b.FrameGenOn));
        bool Record(Func<PerfReport, double> f, bool lower = false)
        {
            var known = measured.Select(f).Where(v => v > 0).ToList();
            return known.Count >= 2 && f(p) > 0 && (lower ? f(p) < known.Min() * .995 : f(p) > known.Max() * 1.005);
        }
        static string Sign(double v, string format = "0") => (v > 0 ? "+" : "−") + Math.Abs(v).ToString(format);

        double fps = Math.Round(p.Fps) - Math.Round(b?.Fps ?? 0), low = Math.Round(p.Low1) - Math.Round(b?.Low1 ?? 0);
        string fpsNote = b == null ? "première partie mesurée" : Record(x => x.Fps) ? $"votre record sur ce jeu ({Sign(fps)})"
            : (fps == 0 ? "comme la partie d'avant" : Sign(fps) + " par rapport à la partie d'avant") + (other ? ", jouée avec d'autres réglages" : "");
        double steady = b is { Fps: > 0 } && p.Fps > 0 ? p.Low1 / p.Fps - b.Low1 / b.Fps : 0;
        string lowNote = b == null ? $"{(p.Fps > 0 ? p.Low1 / p.Fps * 100 : 0):0} % de la moyenne" : (low == 0 ? "comme la partie d'avant" : Sign(low)) + (steady >= .08 ? " : bien plus régulier" : steady <= -.08 ? " : moins régulier" : "");
        double full = p.FullMs, ms = Math.Round(full) - Math.Round(b?.FullMs ?? 0);
        string msNote = full <= 0 ? "impossible à estimer pour cette partie" : Record(x => x.FullMs, true) ? "votre record sur ce jeu" : b is not { FullMs: > 0 } ? "du clic à l'écran" : ms == 0 ? "comme la partie d'avant" : Sign(ms) + " ms";

        for (int i = 0; i < 4; i++) _figures.ColumnDefinitions.Add(new ColumnDefinition());
        Figure(0, $"{p.Fps:0}", "FPS", p.FrameGenOn is { Length: > 0 } ? "moyenne avec images générées" : "en moyenne", fpsNote, PerfGrade.Key(PerfGrade.Fps(p.Fps).Item1), PerfGrade.FpsHelp);
        Figure(1, $"{p.Low1:0}", "", "1 % low", lowNote, PerfGrade.Key(PerfGrade.Low(p.Low1, p.Fps).Item1), PerfGrade.LowHelp);
        Figure(2, full > 0 ? $"≈ {full:0}" : "—", full > 0 ? "ms" : "", "de latence", msNote, full > 0 ? PerfGrade.Key(PerfGrade.Latency(full).Item1) : "Text", PerfGrade.LatencyHelp);
        if (p.GpuTempMax is double gpu) Figure(3, $"{gpu:0}", "°C", "carte graphique au plus chaud", string.Join(" · ", new[] { p.Signals.PeakHotspot is double hot ? $"hotspot {hot:0} °C" : "", p.GpuAvg is double load ? $"occupée à {load:0} %" : "" }.Where(t => t.Length > 0)), "Text", null);
        else if (p.CpuTempMax is double cpu) Figure(3, $"{cpu:0}", "°C", "processeur au plus chaud", $"occupé à {p.CpuAvg:0} %", "Text", null);
        else Figure(3, $"{p.CpuAvg:0}", "%", "du processeur", "températures non lues", "Text", null);
    }

    private void Figure(int column, string value, string unit, string label, string note, string color, string? help)
    {
        var number = Big("", 52, FontWeights.Bold);
        number.Inlines.Add(value);
        if (unit.Length > 0) number.Inlines.Add(new Run(" " + unit) { FontSize = 20, FontWeight = FontWeights.SemiBold });
        number.SetResourceReference(TextBlock.ForegroundProperty, color);
        TextBlock Line(TextBlock t) { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; return t; }
        var cell = new StackPanel { Margin = new Thickness(0, 0, 18, 0), ToolTip = help, Children = { number,
            Line(new TextBlock { Text = label, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) }),
            Line(Dim(note, 12.5)).Tweak(t => { t.Margin = new Thickness(0, 2, 0, 0); if (note.Length > 0) t.ToolTip = note; }) } };
        Grid.SetColumn(cell, column);
        _figures.Children.Add(cell);
    }

    /// <summary>« 279 saccades, la plupart quand la carte graphique était à fond » : ce qui se passait au même moment.</summary>
    internal static string Stutters(PerfReport p)
    {
        if (p.Stutters <= 0) return "Aucune saccade";
        string count = p.Stutters == 1 ? "1 saccade" : $"{p.Stutters} saccades";
        var signals = new Dictionary<string, int>();
        foreach (var (cause, n) in p.StutterCauses ?? new())
            foreach (string part in cause.Split('|').Select(c => c.Split(':')[0] is "cpu" && c.Contains(':') ? "autre" : c.Split(':')[0]).Distinct())
                signals[part] = signals.GetValueOrDefault(part) + n;
        var top = signals.Where(s => s.Key != "unknown").OrderByDescending(s => s.Value).FirstOrDefault();
        string? when = top.Key switch
        {
            "gpu" => "quand la carte graphique était à fond", "vram" => "quand la mémoire vidéo était presque pleine", "cpu" => "quand le processeur était à fond",
            "ram" => "quand la mémoire manquait", "slowdisk" => "quand le disque était lent", "disk" => "quand un autre programme utilisait le disque",
            "autre" => "quand un autre programme occupait le processeur", "driver" => "pendant des pics du pilote", "temperature" or "heat" => "quand le PC était très chaud",
            _ => null,
        };
        if (when != null && p.Stutters > 1 && top.Value * 2 > p.Stutters) return $"{count}, la plupart {when}";
        double rate = p.Minutes > 0 ? p.Stutters / p.Minutes : 0;
        return rate >= .1 && p.Stutters > 1 ? $"{count}, soit {rate:0.#} par minute" : count;
    }

    // ───────────── Détail ─────────────
    private void ToggleSheet()
    {
        if (_sheet.Visibility == Visibility.Visible) { _sheet.Visibility = Visibility.Collapsed; return; }
        if (_sheet.Child == null)
        {
            // Mêmes éléments que le rapport et le Labo, aux couleurs du thème choisi.
            Brush App_(string key) => (Brush)Application.Current.FindResource(key);
            var body = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            body.Children.Add(new TextBlock { Text = "Détail de la partie", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12) });
            var facts = new List<string>();
            if (_perf.Boost) facts.Add("Super Boost actif");
            if (_perf.Latency) facts.Add("mode Latency actif");
            if (_perf.FrameGenOn is { Length: > 0 } generated) facts.Add("génération d'images " + generated);
            if (_perf.Display.Length > 0) facts.Add("affichage : " + _perf.Display.ToLowerInvariant());
            if (_perf.CpuTempMax is double cpu) facts.Add($"processeur à {cpu:0} °C au plus chaud");
            if (_session.Wh >= 1) facts.Add($"{_session.Wh:0} Wh consommés");
            if (_perf.AwayMinutes >= 1) facts.Add($"{_perf.AwayMinutes:0} min hors du jeu, non comptées dans les mesures");
            foreach (string fact in facts) body.Children.Add(new TextBlock { Text = char.ToUpper(fact[0]) + fact[1..], FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            if (PerfReportCard.StutterBox(_perf, 392) is { } box) { box.Margin = new Thickness(0, 12, 0, 0); body.Children.Add(box); }
            if (_perf.Load.Summary(_perf.Minutes) is { } load) body.Children.Add(new TextBlock { Text = load, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Foreground = App_("TextDim") });
            _sheet.Width = 452;
            _sheet.HorizontalAlignment = HorizontalAlignment.Right;
            _sheet.VerticalAlignment = VerticalAlignment.Bottom;
            _sheet.Margin = new Thickness(0, 78, 0, 40);
            _sheet.CornerRadius = new CornerRadius(18);
            _sheet.BorderThickness = new Thickness(1);
            _sheet.Padding = new Thickness(22, 18, 10, 18);
            _sheet.Background = App_("Card");
            _sheet.BorderBrush = App_("Stroke");
            TextElement.SetForeground(_sheet, App_("Text"));
            _sheet.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 6, Direction = 270, Opacity = .55 };
            _sheet.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = body };
            _root.MouseLeftButtonUp += (_, e) => { if (_sheet.Visibility == Visibility.Visible && !_sheet.IsMouseOver) ToggleSheet(); };
            _root.Background = Brushes.Transparent;
        }
        _sheet.Visibility = Visibility.Visible;
        PopupMotion.Enter(_sheet);
    }

    // ───────────── Image du jeu et courbe ─────────────
    private async void LoadAsync()
    {
        try
        {
            _art = await JournalView.ArtAsync(_session.Key);
            ShowArt();
            Show();
        }
        catch (Exception e) { Log.Error("Fin de partie", e); }
    }

    private void ShowArt()
    {
        if (_art is { } art)
        {
            _curve.Paint(art);
            if (_session.Crash == null) _kicker.Foreground = _curve.Tint;
        }
        FrameworkElement title = _art?.Logo is { } logo
            ? new Image { Source = logo, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 380, Effect = _art.LogoEffect() }
            : Big(_session.Name, 44, FontWeights.Bold).Tweak(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 760; });
        System.Windows.Automation.AutomationProperties.SetName(title, _session.Name);
        _title.Content = title;
        Fit(_still ? 960 : App.Shell?.Backdrop.ActualHeight ?? 960);
    }

    /// <summary>La courbe occupe le tiers bas de la fenêtre ; les mesures se posent juste au-dessus.</summary>
    private void Fit(double window)
    {
        if (window <= 0) return;
        _curve.Height = Math.Clamp(window * .327, 190, 460);
        bool small = window < 820;
        double curve = Math.Max(120, _curve.Height + (small ? 22 : 60) - 26);
        _curveRow.Height = new GridLength(curve);
        _title.Margin = new Thickness(0, small ? 10 : 18, 0, small ? 8 : 14);
        // Le logo prend ce qui reste au-dessus des mesures : durée, date et mesures font 285 points.
        double page = _still || ActualHeight <= 0 ? window - 90 : ActualHeight;
        if (_title.Content is Image logo) logo.MaxHeight = Math.Clamp(page - curve - 285, 56, 190);
    }

    private void Show()
    {
        if (!IsLoaded) return;
        if (IsVisible) { _hub = HubView.Of(this); _hub?.Cover(this); } else _hub?.Uncover(this);
        if (App.Shell?.Backdrop is not { } backdrop) return;
        if (!IsVisible) { backdrop.Leave(this); return; }
        backdrop.Show(this, _art ?? new BackdropArt(null, null, Color.FromRgb(0x7C, 0x5C, 0xFF)), BackdropShade.Session, decor: _curve);
    }

    // ───────────── Image à enregistrer ─────────────
    private void SaveImage()
    {
        var ask = new Microsoft.Win32.SaveFileDialog { Title = "Enregistrer la partie", Filter = "Image PNG|*.png", FileName = $"{FileName(_session.Name)} {_session.Start:yyyy-MM-dd}.png" };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            Save(_session, App.Play.Sessions, _art, ask.FileName);
            App.Toast("Image de la partie enregistrée.");
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Log.Error("Image de la partie", e);
            App.Toast("Impossible d'enregistrer l'image à cet endroit.", true);
        }
    }

    private static string FileName(string name) => string.Concat(name.Where(c => !System.IO.Path.GetInvalidFileNameChars().Contains(c))).Trim();

    internal static void Save(PlaySession session, IReadOnlyList<PlaySession> sessions, BackdropArt? art, string file)
    {
        var known = art ?? new BackdropArt(null, null, Color.FromRgb(0x7C, 0x5C, 0xFF));
        var page = new SessionPage(session, sessions, null, known) { Margin = new Thickness(80, 46, 80, 26) };
        MonthRecap.SaveSheet(page, known, BackdropShade.Session, page._curve, file);
    }
}

/// <summary>
/// Images par seconde d'une partie, dessinées sur toute la largeur de la fenêtre et jusqu'en bas. L'échelle part sous le
/// moment le plus lent, qui est marqué.
/// </summary>
internal sealed class SessionCurve : Grid
{
    private const double Foot = 64;   // la surface continue sous la courbe
    private readonly double[] _fps;
    private readonly Path _area = new() { IsHitTestVisible = false }, _line = new() { StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
    private readonly Ellipse _dot = new() { Width = 14, Height = 14, StrokeThickness = 2.5, Stroke = Brushes.White, Fill = new SolidColorBrush(Color.FromRgb(0x0A, 0x0C, 0x12)) };
    private readonly Border _tag;
    private readonly Canvas _marks = new();

    public bool HasData => _fps.Length >= 2;
    /// <summary>Teinte claire du jeu, celle de la courbe.</summary>
    public Brush Tint { get; private set; } = Brushes.White;

    public SessionCurve(float[]? frameTimes)
    {
        _fps = (frameTimes ?? []).Where(t => t > 0).Select(t => 1000.0 / t).ToArray();
        VerticalAlignment = VerticalAlignment.Bottom;
        IsHitTestVisible = false;
        double lowest = HasData ? _fps.Min() : 0;
        var text = new TextBlock { FontSize = 13, Foreground = Brushes.White };
        text.Inlines.Add(new Bold(new Run($"{lowest:0} FPS")));
        text.Inlines.Add(new Run(" au plus bas") { Foreground = new SolidColorBrush(Color.FromRgb(0xA3, 0xAB, 0xC2)) });
        _tag = new Border { Child = text, Padding = new Thickness(13, 7, 13, 8), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0xC4, 0x11, 0x14, 0x1F)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x17, 0xFF, 0xFF, 0xFF)) };
        _marks.Children.Add(_dot);
        _marks.Children.Add(_tag);
        Children.Add(_area);
        Children.Add(_line);
        Children.Add(_marks);
        if (!HasData) Visibility = Visibility.Collapsed;
        Paint(new BackdropArt(null, null, Color.FromRgb(0x7C, 0x5C, 0xFF)));
        SizeChanged += (_, _) => Draw();
    }

    /// <summary>Couleurs tirées de l'image du jeu.</summary>
    public void Paint(BackdropArt art)
    {
        Color tone = PerformanceCurve.Vivid(art.Tone);
        Color Toward(double t) => Color.FromRgb((byte)(255 + (tone.R - 255) * t), (byte)(255 + (tone.G - 255) * t), (byte)(255 + (tone.B - 255) * t));
        Color fill = Toward(.85);
        var surface = new LinearGradientBrush(Color.FromArgb(0x8C, fill.R, fill.G, fill.B), Color.FromArgb(0x10, fill.R, fill.G, fill.B), 90);
        surface.Freeze();
        _area.Fill = surface;
        Tint = new SolidColorBrush(Toward(.38));
        _line.Stroke = Tint;
        _line.Effect = new DropShadowEffect { Color = Toward(.9), ShadowDepth = 0, BlurRadius = 18, Opacity = .85 };
    }

    private void Draw()
    {
        double w = ActualWidth, h = ActualHeight - Foot;
        if (!HasData || w <= 0 || h <= 20) return;
        var sorted = _fps.Order().ToArray();
        double lowest = sorted[0], floor = lowest * .46;
        double top = Math.Max(sorted[(int)((sorted.Length - 1) * .985)] * 1.06, lowest * 1.2);   // un menu ou un chargement à 500 FPS n'écrase pas la partie
        Point At(int i) => new(i * w / (_fps.Length - 1), h - (Math.Clamp(_fps[i], floor, top) - floor) / (top - floor) * h);
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(At(0), false, false);
            for (int i = 1; i < _fps.Length; i++) g.LineTo(At(i), true, true);
        }
        line.Freeze();
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(0, h + Foot), true, true);
            for (int i = 0; i < _fps.Length; i++) g.LineTo(At(i), false, false);
            g.LineTo(new Point(w, h + Foot), false, false);
        }
        area.Freeze();
        _line.Data = line;
        _area.Data = area;
        int k = Array.IndexOf(_fps, lowest);
        var p = At(k);
        Canvas.SetLeft(_dot, p.X - 7);
        Canvas.SetTop(_dot, p.Y - 7);
        _tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_tag, Math.Clamp(p.X - _tag.DesiredSize.Width / 2, 125, Math.Max(125, w - _tag.DesiredSize.Width - 34)));
        Canvas.SetTop(_tag, Math.Min(p.Y + 16, h + Foot - 76));
    }
}
