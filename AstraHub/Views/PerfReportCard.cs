using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AstraHub.Controls;
using System.Windows.Media.Effects;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Rapport de fin de partie : une carte discrète en bas à droite de l'écran, après une partie d'au moins 5 minutes.
/// FPS moyens, 1 % low, latence, températures maximales, et l'écart avec la partie précédente du même jeu.
/// Disparaît seule ; l'historique reste dans le Journal.
/// </summary>
public static class PerfReportCard
{
    private static PlaySession? _paged;   // partie déjà montrée en pleine page

    /// <summary>Fin d'une partie mesurée : si AstraHub est à l'écran, elle s'ouvre en pleine page.</summary>
    internal static void OnFinished(PlaySession s)
    {
        if (!App.Settings.Stats.Enabled || !App.Settings.Stats.Report || s.Perf is not { Minutes: >= 5, Fps: > 0 }) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            try { if (App.Shell?.OfferSession(s) == true) _paged = s; }
            catch (Exception e) { Core.Log.Error("Fin de partie", e); }
        });
    }

    public static void OnReport(PlaySession s)
    {
        // Un plantage est toujours signalé ; le bilan de performances suit les réglages des mesures.
        bool perf = App.Settings.Stats.Enabled && App.Settings.Stats.Report && s.Perf != null;
        if (!perf && s.Crash == null) return;
        Application.Current?.Dispatcher.BeginInvoke(() => { try { if (ReferenceEquals(_paged, s) && App.Shell is { IsActive: true }) return; App.EnsureVisualResources(); Show(s); } catch (Exception e) { Core.Log.Error("Rapport de partie", e); } });
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    /// <summary>Partie précédente mesurée du même jeu (pour l'écart), ou null.</summary>
    public static PerfReport? Previous(PlaySession s) => Previous(s, App.Play.Sessions);

    private static PerfReport? Previous(PlaySession s, IReadOnlyList<PlaySession> sessions) =>
        sessions.Where(x => x.Key == s.Key && !ReferenceEquals(x, s) && x.Start < s.Start && x.Perf is { Minutes: >= 2 }).LastOrDefault()?.Perf;

    /// <summary>Résumé d'une ligne : « 142 FPS · 1 % low 98 · ≈ 32 ms · CPU 71° · GPU 78° ».</summary>
    public static string Summary(PerfReport p)
    {
        var parts = new List<string> { $"{p.Fps:0} FPS", $"1 % low {p.Low1:0}" };
        if (p.FullMs > 0) parts.Add(FullLatency.Text(p.FullMs));
        if (p.CpuTempMax is double c) parts.Add($"CPU {c:0}°");
        if (p.GpuTempMax is double g) parts.Add($"GPU {g:0}°");
        if (p.Stutters > 0) parts.Add(p.Stutters == 1 ? "1 saccade" : $"{p.Stutters} saccades");
        return string.Join(" · ", parts);
    }

    /// <summary>Temps passé : « 45 min », « 3 h », « 12 h 30 ».</summary>
    public static string Duration(double minutes)
    {
        int m = (int)Math.Round(minutes);
        if (m < 60) return $"{m} min";
        return m % 60 == 0 ? $"{m / 60} h" : $"{m / 60} h {m % 60:00}";
    }

    /// <summary>Contenu de la carte (séparé de la fenêtre pour pouvoir le vérifier hors écran).</summary>
    public static Border Build(PlaySession s, IReadOnlyList<PlaySession> sessions)
    {
        var stack = new StackPanel();
        var crash = s.Crash;
        var p = s.Perf;
        if (p == null || p.Fps <= 0)
        {
            // Plantage sans mesures (partie courte, mesures désactivées) : la carte ne montre que le diagnostic.
            stack.Children.Add(new TextBlock { Text = "PLANTAGE DÉTECTÉ", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Res("Bad") });
            stack.Children.Add(new TextBlock { Text = s.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Res("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
            stack.Children.Add(new TextBlock { Text = $"{Duration(Math.Max(1, s.Minutes))} de jeu · fermé à {(crash?.When ?? DateTime.Now):HH:mm}", FontSize = 11.5, Foreground = Res("TextDim"), Margin = new Thickness(0, 1, 0, 12) });
            if (crash != null) stack.Children.Add(CrashBox(crash));
            return Frame(stack);
        }
        var prev = Previous(s, sessions);
        // Records : seulement à partir de la 3e partie mesurée de ce jeu, sinon « record » ne voudrait rien dire.
        var history = sessions.Where(x => x.Key == s.Key && !ReferenceEquals(x, s) && x.Start < s.Start && x.Perf is { Minutes: >= 2 }).Select(x => x.Perf!).ToList();
        bool Record(Func<PerfReport, double> f) => history.Count >= 2 && f(p) > 0 && f(p) > history.Max(f) * 1.005;
        var grid = new UniformGrid4();
        grid.Add("FPS moyens", $"{p.Fps:0}", prev == null ? null : Delta(p.Fps, prev.Fps, higherBetter: true), record: Record(x => x.Fps));
        grid.Add("1 % low", $"{p.Low1:0}", prev == null ? null : Delta(p.Low1, prev.Low1, higherBetter: true), record: Record(x => x.Low1));
        grid.Add("Latence", FullLatency.Text(p.FullMs), prev == null || p.FullMs <= 0 || prev.FullMs <= 0 ? null : Delta(p.FullMs, prev.FullMs, higherBetter: false),
            record: p.FullMs > 0 && history.Count(h => h.FullMs > 0) >= 2 && p.FullMs < history.Where(h => h.FullMs > 0).Min(h => h.FullMs) * 0.995);
        grid.Add("Températures max", $"{(p.CpuTempMax is double c ? $"{c:0}°" : "—")} / {(p.GpuTempMax is double g ? $"{g:0}°" : "—")}", null, p.Signals.PeakHotspot is double hot ? $"CPU / GPU · hotspot {hot:0}°" : "CPU / GPU");

        var tags = new List<string>();
        if (p.Boost) tags.Add("Super Boost");
        if (p.Latency) tags.Add("mode Latency");
        if (p.SettingsChanged) tags.Add("réglages du jeu changés en cours de partie");
        // Temps total sur ce jeu (journal), partie comprise.
        double total = sessions.Where(x => x.Key == s.Key && !ReferenceEquals(x, s)).Sum(x => x.Minutes) + s.Minutes;
        string sub = $"{Duration(s.Minutes)} de jeu" + (total >= s.Minutes + 1 ? $" · {Duration(total)} au total" : "")
            + (tags.Count > 0 ? " · " + string.Join(" + ", tags) : "") + (p.Display.Length > 0 ? " · " + p.Display.ToLowerInvariant() : "");

        stack.Children.Add(new TextBlock { Text = crash != null ? "RAPPORT DE PARTIE · PLANTAGE" : "RAPPORT DE PARTIE", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Res(crash != null ? "Bad" : "Accent2") });
        stack.Children.Add(new TextBlock { Text = s.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Res("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        stack.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = Res("TextDim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 12) });
        if (crash != null) stack.Children.Add(CrashBox(crash).Also(b => b.Margin = new Thickness(0, 0, 0, 14)));
        stack.Children.Add(grid.Panel);
        if (p.Load.Summary(p.Minutes) is string load)
            stack.Children.Add(new TextBlock { Text = load, FontSize = 11.5, Foreground = Res("TextDim"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        if (StutterBox(p, 358) is { } st) { st.Margin = new Thickness(0, 14, 0, 0); stack.Children.Add(st); }
        return Frame(stack);
    }

    /// <summary>
    /// Saccades de la partie : nombre, courbe du temps d'image (moyenne et pire image, points rouges aux saccades)
    /// et ce que l'Enquêteur de saccades a trouvé. Null pour les parties mesurées avant la 2.11 (pas de courbe).
    /// </summary>
    public static FrameworkElement? StutterBox(PerfReport p, double width)
    {
        if (p.FtAvg is not { Length: >= 2 } avg || p.FtMax is not { Length: >= 2 } max) return null;
        var stack = new StackPanel();
        double perMin = p.Minutes > 0 ? p.Stutters / p.Minutes : 0;
        string level = p.Stutters == 0 ? "Good" : perMin >= 2 ? "Bad" : perMin >= 0.5 ? "Warn" : "Good";
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var count = new TextBlock
        {
            Text = p.Stutters == 0 ? "aucune" : p.Stutters + (perMin >= 0.1 ? $" · {perMin:0.#} par minute" : ""),
            FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Res(level),
        };
        if (p.Normal > 0)
            count.ToolTip = $"{p.Normal} saccade{(p.Normal > 1 ? "s" : "")} normale{(p.Normal > 1 ? "s" : "")} non comptée{(p.Normal > 1 ? "s" : "")} : compilation de shaders, chargements, sauvegardes, menus, carte, cinématiques.";
        DockPanel.SetDock(count, Dock.Right);
        head.Children.Add(count);
        head.Children.Add(new TextBlock { Text = "SACCADES", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Res("TextDim"), VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(head);
        stack.Children.Add(Curve(avg, max, p.Hitches, width, 52));
        var sorted = avg.OrderBy(x => x).ToArray();
        stack.Children.Add(new TextBlock
        {
            Text = $"Temps d'image : {sorted[sorted.Length / 2]:0.0} ms en général, pire image {max.Max():0} ms",
            FontSize = 10.5, Foreground = Res("TextDim"), Margin = new Thickness(0, 4, 0, 0),
        });
        // Enquêteur de saccades : épisodes et leur cause, saccades à intervalle fixe, événements de Windows.
        if (LaboPanel.Findings(p, 3, 2) is { } findings) { findings.Margin = new Thickness(0, 7, 0, 0); stack.Children.Add(findings); }
        return stack;
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Courbe du temps d'image : surface pâle = pire image de chaque tranche, ligne = moyenne, points rouges = saccades.</summary>
    private static FrameworkElement Curve(float[] avg, float[] max, int[]? hitches, double width, double height)
    {
        var canvas = new Canvas { Width = width, Height = height, ClipToBounds = true };
        var sorted = avg.OrderBy(x => x).ToArray();
        double med = Math.Max(0.5, sorted[sorted.Length / 2]);
        // Échelle : jusqu'à la pire image, sans écraser la courbe à cause d'une seule image énorme.
        double top = Math.Clamp(max.Max() * 1.08, med * 1.8, Math.Max(med * 5, med + 40));
        double X(int i) => i * width / (avg.Length - 1);
        double Y(double v) => height - 1 - Math.Min(v, top) / top * (height - 4);
        canvas.Children.Add(new Border { Width = width, Height = height, CornerRadius = new CornerRadius(8), Background = Res("AccentWash") });
        var accent = Res("Accent2") is SolidColorBrush b ? b.Color : Colors.DeepSkyBlue;
        var area = new System.Windows.Shapes.Polygon { Fill = new SolidColorBrush(Color.FromArgb(0x48, accent.R, accent.G, accent.B)) };
        area.Points.Add(new Point(0, height));
        for (int i = 0; i < max.Length && i < avg.Length; i++) area.Points.Add(new Point(X(i), Y(max[i])));
        area.Points.Add(new Point(width, height));
        canvas.Children.Add(area);
        var line = new System.Windows.Shapes.Polyline { Stroke = Res("Accent2"), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        for (int i = 0; i < avg.Length; i++) line.Points.Add(new Point(X(i), Y(avg[i])));
        canvas.Children.Add(line);
        if (hitches != null)
            for (int i = 0; i < hitches.Length && i < max.Length; i++)
            {
                if (hitches[i] <= 0) continue;
                double r = hitches[i] >= 5 ? 3.5 : 2.5;
                var dot = new System.Windows.Shapes.Ellipse { Width = r * 2, Height = r * 2, Fill = Res("Bad") };
                Canvas.SetLeft(dot, Math.Clamp(X(i) - r, 0, width - r * 2));
                Canvas.SetTop(dot, Math.Clamp(Y(max[i]) - r, 0, height - r * 2));
                canvas.Children.Add(dot);
            }
        var label = new TextBlock { Text = $"{top:0} ms", FontSize = 9, Foreground = Res("TextDim"), Margin = new Thickness(6, 2, 0, 0) };
        canvas.Children.Add(label);
        return canvas;
    }

    private static Border Frame(UIElement content) => new()
    {
        Width = 400, Margin = new Thickness(20), Padding = new Thickness(20, 16, 20, 18), CornerRadius = new CornerRadius(16),
        Background = Res("Card"), BorderBrush = Res("Stroke"), BorderThickness = new Thickness(1),
        Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 5, Opacity = 0.5, Color = Colors.Black },
        Child = content,
    };

    /// <summary>Encadré du plantage : cause probable, conseil, et ce qui a été lu dans les journaux de Windows.</summary>
    public static Border CrashBox(CrashReport c)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "CAUSE PROBABLE", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Res("Bad") });
        stack.Children.Add(new TextBlock { Text = c.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("Text"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 4) });
        stack.Children.Add(new TextBlock { Text = c.Detail, FontSize = 11.5, Foreground = Res("Text"), TextWrapping = TextWrapping.Wrap, LineHeight = 16 });
        if (c.Evidence.Length > 0)
            stack.Children.Add(new TextBlock { Text = "Lu dans Windows : " + c.Evidence + ".", FontSize = 10.5, Foreground = Res("TextDim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 11), BorderThickness = new Thickness(1), Background = Res("BadWash"), BorderBrush = Res("BadLine"), Child = stack };
    }

    private static void Show(PlaySession s)
    {
        var win = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), UseLayoutRounding = true, Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = s.Perf is { Fps: > 0 } ? "Cliquer pour voir la partie en grand" : "Cliquer pour ouvrir le Journal",
            Content = Build(s, App.Play.Sessions),
        };
        win.Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            win.Left = area.Right - win.ActualWidth;
            win.Top = area.Bottom - win.ActualHeight;
        };
        PopupMotion.Attach(win);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(s.Crash != null ? 40 : 16) };
        bool closing = false;
        void Close()
        {
            if (closing) return;
            closing = true;
            timer.Stop();
            PopupMotion.Exit((FrameworkElement)win.Content, () => { if (win.IsVisible) win.Close(); });
        }
        win.MouseLeftButtonUp += (_, _) => { Close(); App.ShowMain(false); if (s.Perf is { Fps: > 0 }) App.Shell?.ShowSession(s); else App.Shell?.Navigate("journal"); };
        win.Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) => { if (!win.IsMouseOver) Close(); };
        timer.Start();
        win.Show();
    }

    private static T Also<T>(this T t, Action<T> a) { a(t); return t; }

    /// <summary>Écart avec la partie précédente : « +8 % » en vert si c'est mieux, en rouge sinon (rien sous 2 %).</summary>
    private static (string, bool)? Delta(double now, double before, bool higherBetter)
    {
        if (before <= 0) return null;
        double d = (now - before) / before * 100;
        if (Math.Abs(d) < 2) return ("=", true);
        return ($"{(d > 0 ? "+" : "−")}{Math.Abs(d):0} %", d > 0 == higherBetter);
    }

    /// <summary>Quatre chiffres côte à côte.</summary>
    private sealed class UniformGrid4
    {
        public readonly System.Windows.Controls.Primitives.UniformGrid Panel = new() { Columns = 4 };

        public void Add(string label, string value, (string Text, bool Good)? delta, string? hint = null, bool record = false)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            cell.Children.Add(new TextBlock { Text = value, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Res("AccentGradient") });
            cell.Children.Add(new TextBlock { Text = hint ?? label, FontSize = 10.5, Foreground = Res("TextDim"), TextWrapping = TextWrapping.Wrap });
            if (delta is { } d)
                cell.Children.Add(new TextBlock { Text = d.Text + " vs dernière", FontSize = 10, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Res(d.Text == "=" ? "TextDim" : d.Good ? "Good" : "Bad"), Margin = new Thickness(0, 2, 0, 0) });
            if (record)
                cell.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                    Background = Res("AccentWash"), ToolTip = "Meilleur résultat de toutes vos parties mesurées sur ce jeu",
                    Child = new TextBlock { Text = "RECORD", FontSize = 9.5, FontWeight = FontWeights.Bold, Foreground = Res("Accent") },
                });
            Panel.Children.Add(cell);
        }
    }
}
