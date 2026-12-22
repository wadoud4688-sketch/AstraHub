using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;
using AstraHub.Models;
using AstraHub.Services;
using static AstraHub.Views.PerfParts;

namespace AstraHub.Views;

/// <summary>
/// Écran de lancement : l'image du jeu remplit la fenêtre d'AstraHub pendant qu'il s'ouvre, avec ce qui est réellement fait
/// (mode actif, priorité, profil, ouverture du jeu). Chaque coche attend l'étape correspondante du lanceur. Il disparaît
/// quand la fenêtre du jeu est là, sur Échap ou sur un clic, et n'est jamais au-dessus du jeu.
/// </summary>
internal sealed class LaunchScreen : Grid
{
    private enum Mark { Waiting, Busy, Done, Off, Bad }

    /// <summary>Une étape : pastille, titre et détail.</summary>
    private sealed class StepRow
    {
        private readonly Grid _badge = new() { Width = 34, Height = 34, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _title = Line(15, FontWeights.SemiBold, "Text"), _detail = Line(12.5, FontWeights.Normal, "TextDim");
        public readonly DockPanel Root = new() { Margin = new Thickness(0, 0, 18, 0) };
        public Mark State { get; private set; }
        public string Detail => _detail.Text;

        public StepRow(string title)
        {
            _title.Text = title;
            DockPanel.SetDock(_badge, Dock.Left);
            Root.Children.Add(_badge);
            Root.Children.Add(new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _detail } });
        }

        private static TextBlock Line(double size, FontWeight weight, string color) =>
            new TextBlock { FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis }.Tweak(t => t.SetResourceReference(TextBlock.ForegroundProperty, color));

        public void Set(Mark state, string detail, string? tip = null)
        {
            _detail.Text = detail;
            Root.ToolTip = tip;
            System.Windows.Automation.AutomationProperties.SetName(Root, _title.Text + " : " + detail);
            if (state == State && _badge.Children.Count > 0) return;
            State = state;
            _badge.Children.Clear();
            var ring = new Ellipse { StrokeThickness = 3, Stroke = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)) };
            if (state is Mark.Waiting or Mark.Busy) _badge.Children.Add(ring);
            if (state == Mark.Busy)
            {
                var arc = new Path { StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Data = Geometry.Parse("M17,1.5 A15.5,15.5 0 0 1 32.5,17"), RenderTransformOrigin = new Point(.5, .5), RenderTransform = new RotateTransform(), Width = 34, Height = 34 };
                arc.SetResourceReference(Shape.StrokeProperty, "Accent2");
                _badge.Children.Add(arc);
                Spinner = (RotateTransform)arc.RenderTransform;
            }
            else Spinner = null;
            if (state is Mark.Waiting or Mark.Busy) return;
            var disc = new Ellipse();
            disc.SetResourceReference(Shape.FillProperty, state switch { Mark.Done => "Good", Mark.Bad => "Bad", _ => "Raise4" });
            var sign = Glyph(state switch { Mark.Done => "\uE73E", Mark.Bad => "\uE711", _ => "\uE738" }, 15);
            sign.HorizontalAlignment = HorizontalAlignment.Center;
            sign.Foreground = state == Mark.Off ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x06, 0x28, 0x1B));
            _badge.Children.Add(disc);
            _badge.Children.Add(sign);
            PopupMotion.Enter(_badge);
        }

        public RotateTransform? Spinner { get; private set; }
    }

    private readonly Game _game;
    private readonly Image _image = new() { VerticalAlignment = VerticalAlignment.Top, Opacity = 0 };
    private readonly Image _logo = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _name = new() { FontSize = 64, FontWeight = FontWeights.ExtraBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), TextWrapping = TextWrapping.Wrap, MaxHeight = 180,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Hidden };
    private readonly TextBlock _headline = new() { Text = "C'est parti.", FontSize = 44, FontWeight = FontWeights.ExtraBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _hint = new() { Text = "Échap ou un clic pour revenir à AstraHub", FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 22), VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0 };
    private readonly MoodLayer _mood = new();
    private readonly Grid _content = new();
    private readonly StackPanel _last = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) };
    private readonly Border _runner = new() { Height = 5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, RenderTransform = new TranslateTransform() };
    private readonly StepRow _mode, _priority, _opening;
    private readonly StepRow? _profile;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly long _born = Environment.TickCount64;
    private BackdropArt? _art;
    private long _running;
    private bool _checking, _left, _closed;

    /// <summary>L'écran s'est refermé.</summary>
    public event Action? Closed;
    public Game Game => _game;
    internal bool IsClosed => _closed;
    internal string Summary => string.Join(" | ", new[] { _mode, _priority, _profile, _opening }.Where(s => s != null).Select(s => $"{s!.State} {s.Detail}"));

    public LaunchScreen(Game game, IReadOnlyList<PlaySession> sessions)
    {
        _game = game;
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        Resources.MergedDictionaries.Add(ThemeService.Night());
        SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
        var known = PlayTracker.SessionFor(game);   // titre et clé du journal, jeux d'émulateur compris
        System.Windows.Automation.AutomationProperties.SetName(this, "Lancement de " + known.Name);
        Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0C, 0x12));
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Children.Add(_image);
        Children.Add(new Border { Background = Shade() });
        Children.Add(_mood);

        // ── Logo du jeu, titre et dernière partie ──
        _name.Text = known.Name;
        _headline.Effect = new DropShadowEffect { ShadowDepth = 2, Direction = 270, BlurRadius = 20, Opacity = .5 };
        foreach (var h in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) _content.RowDefinitions.Add(new RowDefinition { Height = h });
        _content.Children.Add(_logo);
        _content.Children.Add(_name);
        var middle = new Grid { Margin = new Thickness(0, 0, 0, 78), Children = { _headline, _last } };
        SetRow(middle, 1);
        _content.Children.Add(middle);
        Last(sessions, known.Key);

        // ── Étapes ──
        var steps = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        _mode = Add(steps, "Modes de jeu");
        _priority = Add(steps, "Priorité du jeu");
        if (GameProfiles.Allowed(game)) _profile = Add(steps, game.Settings.Profile == LaunchProfile.None ? "Profil" : "Profil " + GameProfiles.Name(game.Settings.Profile));
        _opening = Add(steps, known.Name);
        SetRow(steps, 2);
        _content.Children.Add(steps);
        Children.Add(_content);

        ShowMode();
        if (game.Settings.Priority == GamePriority.Normal) _priority.Set(Mark.Done, "normale");
        else _priority.Set(Mark.Waiting, PriorityName + ", dès l'ouverture");
        if (game.Settings.Profile == LaunchProfile.None) _profile?.Set(Mark.Done, "mes réglages");
        else _profile?.Set(Mark.Busy, "réglages en cours");
        _opening.Set(Mark.Busy, "démarrage");

        // ── Barre du bas : le temps d'ouverture d'un jeu est inconnu, elle défile sans annoncer de pourcentage ──
        _runner.Background = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0x7C, 0x5C, 0xFF), 0), new(Color.FromRgb(0x7C, 0x5C, 0xFF), .5), new(Color.FromRgb(0x22, 0xD3, 0xEE), 1) }, 0);
        Children.Add(new Border { Height = 5, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)) });
        Children.Add(_runner);
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        Children.Add(_hint);

        SizeChanged += (_, _) => Arrange();
        MouseLeftButtonUp += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        _watch.Tick += (_, _) => Watch();
        Loaded += (_, _) => { Focus(); Animate(true); _watch.Start(); };
        Unloaded += (_, _) => { _watch.Stop(); Animate(false); };
        LoadAsync();
    }

    private static StepRow Add(Panel to, string title)
    {
        var step = new StepRow(title);
        to.Children.Add(step.Root);
        return step;
    }

    private static LinearGradientBrush Shade()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (a, at) in new[] { (0, .52), (0x8C, .72), (0xF5, 1.0) }) b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)a, 0x0A, 0x0C, 0x12), at));
        b.Freeze();
        return b;
    }

    private string PriorityName => _game.Settings.Priority == GamePriority.High ? "haute" : "au-dessus de la normale";

    /// <summary>Super Boost et Latency, tels qu'ils sont à cet instant.</summary>
    private void ShowMode()
    {
        bool boost = App.Boost.IsActive, latency = App.Latency.IsActive;
        if (_game.Settings.BoostOnLaunch && !boost && _running == 0) _mode.Set(Mark.Busy, "activation du Super Boost");
        else if (boost || latency) _mode.Set(Mark.Done, boost && latency ? "Super Boost et Latency activés" : boost ? "Super Boost activé" : "Latency activé");
        else _mode.Set(Mark.Off, "Super Boost et Latency coupés");
    }

    /// <summary>« Dernière partie » : durée et mesures notées dans le journal.</summary>
    private void Last(IReadOnlyList<PlaySession> sessions, string key)
    {
        if (sessions.LastOrDefault(s => s.Key == key) is not { } s) return;
        var parts = new List<string> { GameView.Duration(s.Minutes) };
        if (s.Perf is { Fps: > 0 } p)
        {
            parts.Add($"{p.Fps:0} FPS");
            if (p.LatencyMs > 0) parts.Add($"{p.LatencyMs:0.0} ms");
        }
        string day = s.Start.Date == DateTime.Today ? "aujourd'hui" : s.Start.Date == DateTime.Today.AddDays(-1) ? "hier" : s.Start.ToString(s.Start.Year == DateTime.Today.Year ? "dddd d MMMM" : "d MMMM yyyy");
        _last.Children.Add(new TextBlock { Text = "Dernière partie, " + day, FontSize = 13, TextAlignment = TextAlignment.Right });
        _last.Children.Add(new TextBlock { Text = string.Join("  ·  ", parts), FontSize = 17, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 3, 0, 0) });
    }

    private async void LoadAsync()
    {
        try
        {
            var art = await (_game.Id.StartsWith("emu_") ? JournalView.ArtAsync(PlayTracker.SessionFor(_game).Key) : Backdrop.LoadAsync(_game));
            if (_closed) return;
            _art = art;
            _image.Source = SystemParameters.HighContrast ? null : art.Image;
            if (art.Logo != null)
            {
                _logo.Source = art.Logo;
                // Logo sombre sur image claire : lisible tel quel. Sinon l'ombre ou le halo habituel.
                _logo.Effect = art.DarkLogo && art.BrightLeft ? null : art.LogoEffect();
                System.Windows.Automation.AutomationProperties.SetName(_logo, _name.Text);
            }
            else
            {
                _name.Visibility = Visibility.Visible;
                _name.Effect = new DropShadowEffect { ShadowDepth = 3, Direction = 270, BlurRadius = 24, Opacity = .7 };
            }
            Arrange();
            _image.Opacity = 1;
            if (PopupMotion.Enabled) _image.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { FillBehavior = FillBehavior.Stop });
            if (art.Image == null || !MoodLayer.Allowed) return;
            var mood = await Task.Run(() => GameMood.Of(_game.SteamAppId, art.Image));
            if (!_closed) _mood.Play(mood, art.Tone);
        }
        catch (Exception e) { Log.Error("Écran de lancement de " + _game.Name, e); }
    }

    private void Arrange()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double side = w < 1250 ? 56 : 100;
        _content.Margin = new Thickness(side, 0, side - 18, h < 800 ? 56 : 84);
        _last.Margin = new Thickness(0, 0, 18, 6);
        _logo.MaxWidth = Math.Min(760, w * .39);
        _logo.MaxHeight = h * .3;
        _name.MaxWidth = w * .5;
        _logo.Margin = _name.Margin = new Thickness(0, h * .27, 0, 0);
        _runner.Width = w * .3;
        Backdrop.Place(_image, _art, .67, new Size(w, h));
        if (_moving) Animate(true);
    }

    // ───────────── Mouvement : seulement quand AstraHub est devant ─────────────
    private bool _moving;

    /// <summary>Le jeu est devant, ou AstraHub y est revenu : rien ne bouge derrière un jeu.</summary>
    public void Front(bool active)
    {
        Animate(active);
        if (!active) { _left = true; return; }
        // Retour volontaire sur AstraHub alors que le jeu tourne déjà, ou que l'attente s'éternise.
        if (_left && (_running != 0 || Environment.TickCount64 - _born > 20000)) Close();
    }

    private void Animate(bool on)
    {
        _moving = on;
        var shift = (TranslateTransform)_runner.RenderTransform;
        if (!on || _closed || !PopupMotion.Enabled || ActualWidth <= 0)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = ActualWidth * .34;
            _opening.Spinner?.BeginAnimation(RotateTransform.AngleProperty, null);
            _mode.Spinner?.BeginAnimation(RotateTransform.AngleProperty, null);
            _profile?.Spinner?.BeginAnimation(RotateTransform.AngleProperty, null);
            return;
        }
        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-ActualWidth * .3, ActualWidth, TimeSpan.FromSeconds(2.2)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        foreach (var turn in new[] { _opening.Spinner, _mode.Spinner, _profile?.Spinner })
            turn?.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(.9)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    // ───────────── Étapes du lanceur ─────────────
    public void OnStep(LaunchStep step, string detail)
    {
        if (_closed) return;
        switch (step)
        {
            case LaunchStep.Boost: ShowMode(); break;
            case LaunchStep.Profile:
                // « Profil Performance : ombres, textures. » : le nom est déjà le titre de l'étape.
                int colon = detail.IndexOf(" : ", StringComparison.Ordinal);
                if (detail.Length > 0) _profile?.Set(Mark.Done, (colon > 0 ? detail[(colon + 3)..] : detail).TrimEnd('.'), detail);
                else _profile?.Set(Mark.Done, "mes réglages");
                break;
            case LaunchStep.Opening: ShowMode(); _opening.Set(Mark.Busy, "ouverture du jeu"); break;
            case LaunchStep.Running:
                _running = Environment.TickCount64;
                ShowMode();
                _opening.Set(Mark.Busy, "ouverture de sa fenêtre");
                break;
            case LaunchStep.Priority:
                if (_game.Settings.Priority != GamePriority.Normal) _priority.Set(detail.Length == 0 ? Mark.Done : Mark.Off, detail.Length == 0 ? PriorityName : detail);
                break;
            case LaunchStep.Failed:
                _headline.Text = "Le jeu ne s'est pas ouvert.";
                _opening.Set(Mark.Bad, detail);
                Animate(false);
                CloseSoon(4000);
                return;
            case LaunchStep.Ended: Close(); return;
        }
        if (_moving) Animate(true);
    }

    private void Watch()
    {
        long now = Environment.TickCount64;
        if (_hint.Opacity == 0 && now - _born > 6000)
        {
            _hint.Opacity = 1;
            if (PopupMotion.Enabled) _hint.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)) { FillBehavior = FillBehavior.Stop });
        }
        if (_running == 0 || _checking || _opening.State != Mark.Busy) return;
        if (now - _running > 60000) { Close(); return; }   // le jeu tourne sans fenêtre visible : inutile d'attendre plus
        _checking = true;
        var pids = App.Launcher.RunningPids.Where(kv => kv.Value == _game.Id).Select(kv => kv.Key).ToList();
        Task.Run(() => HasWindow(pids)).ContinueWith(t => Dispatcher.BeginInvoke(() =>
        {
            _checking = false;
            if (_closed || t.Status != TaskStatus.RanToCompletion || !t.Result) return;
            _opening.Set(Mark.Done, "ouvert");
            Animate(false);
            CloseSoon(900);
        }));
    }

    /// <summary>Un des programmes du jeu a une fenêtre affichée.</summary>
    private static bool HasWindow(List<int> pids)
    {
        foreach (int pid in pids)
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.MainWindowHandle != IntPtr.Zero) return true;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return false;
    }

    private async void CloseSoon(int delay)
    {
        await Task.Delay(delay);
        Close();
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _watch.Stop();
        Animate(false);
        IsHitTestVisible = false;
        PopupMotion.Exit(this, () =>
        {
            (Parent as Panel)?.Children.Remove(this);
            _image.Source = _logo.Source = null;
            _mood.Play(Mood.None, default);
            Closed?.Invoke();
        });
    }
}
