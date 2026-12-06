using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
    public static void OnReport(PlaySession s)
    {
        if (!App.Settings.Stats.Enabled || !App.Settings.Stats.Report || s.Perf == null) return;
        Application.Current?.Dispatcher.BeginInvoke(() => { try { Show(s); } catch (Exception e) { Core.Log.Error("Rapport de partie", e); } });
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    /// <summary>Partie précédente mesurée du même jeu (pour l'écart), ou null.</summary>
    public static PerfReport? Previous(PlaySession s) =>
        App.Play.Sessions.Where(x => x.Key == s.Key && !ReferenceEquals(x, s) && x.Start < s.Start && x.Perf is { Minutes: >= 2 }).LastOrDefault()?.Perf;

    /// <summary>Résumé d'une ligne : « 142 FPS · 1 % low 98 · 12,4 ms · CPU 71° · GPU 78° ».</summary>
    public static string Summary(PerfReport p)
    {
        var parts = new List<string> { $"{p.Fps:0} FPS", $"1 % low {p.Low1:0}" };
        if (p.LatencyMs > 0) parts.Add($"{p.LatencyMs:0.0} ms");
        if (p.CpuTempMax is double c) parts.Add($"CPU {c:0}°");
        if (p.GpuTempMax is double g) parts.Add($"GPU {g:0}°");
        return string.Join(" · ", parts);
    }

    private static void Show(PlaySession s)
    {
        var p = s.Perf!;
        var prev = Previous(s);
        var grid = new UniformGrid4();
        grid.Add("FPS moyens", $"{p.Fps:0}", prev == null ? null : Delta(p.Fps, prev.Fps, higherBetter: true));
        grid.Add("1 % low", $"{p.Low1:0}", prev == null ? null : Delta(p.Low1, prev.Low1, higherBetter: true));
        grid.Add("Latence", p.LatencyMs > 0 ? $"{p.LatencyMs:0.0} ms" : "—", prev == null || p.LatencyMs <= 0 || prev.LatencyMs <= 0 ? null : Delta(p.LatencyMs, prev.LatencyMs, higherBetter: false));
        grid.Add("Températures max", $"{(p.CpuTempMax is double c ? $"{c:0}°" : "—")} / {(p.GpuTempMax is double g ? $"{g:0}°" : "—")}", null, "CPU / GPU");

        var tags = new List<string>();
        if (p.Boost) tags.Add("Super Boost");
        if (p.Latency) tags.Add("mode Latency");
        string sub = $"{s.Minutes:0} min de jeu" + (tags.Count > 0 ? " · " + string.Join(" + ", tags) : "") + (p.Display.Length > 0 ? " · " + p.Display.ToLowerInvariant() : "");

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "RAPPORT DE PARTIE", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Res("Accent2") });
        stack.Children.Add(new TextBlock { Text = s.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Res("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        stack.Children.Add(new TextBlock { Text = sub, FontSize = 11.5, Foreground = Res("TextDim"), Margin = new Thickness(0, 1, 0, 12) });
        stack.Children.Add(grid.Panel);

        var win = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), UseLayoutRounding = true, Opacity = 0, Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Cliquer pour ouvrir le Journal",
            Content = new Border
            {
                Width = 380, Margin = new Thickness(20), Padding = new Thickness(20, 16, 20, 18), CornerRadius = new CornerRadius(16),
                Background = Res("Card"), BorderBrush = Res("Stroke"), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 5, Opacity = 0.5, Color = Colors.Black },
                Child = stack,
            },
        };
        win.Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            win.Left = area.Right - win.ActualWidth;
            win.Top = area.Bottom - win.ActualHeight;
            win.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        };
        void Close() => win.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop }.Also(a => a.Completed += (_, _) => win.Close()));
        win.MouseLeftButtonUp += (_, _) => { Close(); App.ShowMain(); (Application.Current.MainWindow as MainWindow)?.Navigate("journal"); };
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(16) };
        timer.Tick += (_, _) => { timer.Stop(); if (!win.IsMouseOver) Close(); else timer.Start(); };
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

        public void Add(string label, string value, (string Text, bool Good)? delta, string? hint = null)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            cell.Children.Add(new TextBlock { Text = value, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Res("AccentGradient") });
            cell.Children.Add(new TextBlock { Text = hint ?? label, FontSize = 10.5, Foreground = Res("TextDim"), TextWrapping = TextWrapping.Wrap });
            if (delta is { } d)
                cell.Children.Add(new TextBlock { Text = d.Text + " vs dernière", FontSize = 10, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = Res(d.Text == "=" ? "TextDim" : d.Good ? "Good" : "Bad"), Margin = new Thickness(0, 2, 0, 0) });
            Panel.Children.Add(cell);
        }
    }
}
