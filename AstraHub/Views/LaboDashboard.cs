using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AstraHub.Services;

namespace AstraHub.Views;

public static partial class LaboPanel
{
    // Une seule instance des contrôles, même lorsque la fiche change de largeur.
    private static Grid Pair(FrameworkElement left, FrameworkElement right, double ratio)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(left);
        grid.Children.Add(right);
        void Layout(bool narrow)
        {
            Grid.SetColumnSpan(left, narrow ? 2 : 1);
            Grid.SetColumnSpan(right, narrow ? 2 : 1);
            Grid.SetColumn(right, narrow ? 0 : 1);
            Grid.SetRow(right, narrow ? 1 : 0);
            right.Margin = narrow ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
        }
        Layout(false);
        grid.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged && (e.NewSize.Width < 680) != (Grid.GetRow(right) == 1)) Layout(e.NewSize.Width < 680);
        };
        return grid;
    }

    private static FrameworkElement Dashboard(LaboData d, Action<PlaySession> choose)
    {
        var rows = d.Sessions.Where(x => x.Perf is { Fps: > 0, Minutes: >= 3 })
            .OrderBy(x => x.Start).TakeLast(12).ToArray();
        if (rows.Length == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(8, 10, 8, 12) };
            empty.Children.Add(Caps("Historique des performances", "Accent2"));
            empty.Children.Add(Text("Votre première courbe commence ici", 20, "Text", FontWeights.SemiBold).With(new Thickness(0,5,0,4)));
            empty.Children.Add(Text(App.Settings.Stats.Enabled
                ? "Jouez au moins 3 minutes pour afficher vos FPS et votre 1 % low. Choisissez un objectif adapté à votre écran."
                : "Activez les mesures de performances pour suivre vos prochaines parties.", 12, "TextDim"));
            return Box(empty, "Raise0", "Stroke");
        }

        int selected = rows.Length - 1;
        var panel = new StackPanel { Margin = new Thickness(5, 5, 6, 2) };
        var legend = new WrapPanel();
        legend.Children.Add(Caps(rows.Length == 1 ? "1 partie" : $"{rows.Length} parties").With(new Thickness(0,1,18,0)));
        void Legend(string key, string label)
        {
            legend.Children.Add(Dot(key, 7));
            legend.Children.Add(Text(label, 11.5).With(new Thickness(0,0,14,0)));
        }
        Legend("Accent2", "FPS moyens");
        Legend("Accent", "1 % low");
        if (d.State.Target > 0) Legend("Warn", $"Objectif {d.State.Target}");
        panel.Children.Add(legend);
        var graph = new Canvas { Height = 176, Background = Brushes.Transparent, Focusable = true,
            Cursor = Cursors.Hand, Margin = new Thickness(0, 10, 0, 0), ClipToBounds = true };
        panel.Children.Add(graph);
        panel.Children.Add(Text("Survolez pour explorer. Cliquez pour retrouver cette partie dans Conditions et Saccades.", 11, "TextDim"));
        var detail = new StackPanel { Margin = new Thickness(6, 4, 6, 4) };
        const double left = 36, top = 10, bottom = 134;
        double Span() => Math.Max(1, graph.ActualWidth - left - 18);
        double X(int i) => left + Span() * (rows.Length == 1 ? .5 : i / (rows.Length - 1d));
        double peak = Math.Max(d.State.Target, rows.Max(r => Math.Max(r.Perf!.Fps, r.Perf.Low1)));
        double ceiling = Math.Max(20, Math.Ceiling(peak / 20) * 20);
        double Y(double value) => bottom - value / ceiling * (bottom - top);
        var guide = new Line { Y1 = top, Y2 = bottom, Stroke = Res("TextDim"), StrokeDashArray = new DoubleCollection { 2, 3 } };
        var high = new Ellipse { Width = 12, Height = 12, Fill = Res("Accent2"), Stroke = Res("Text"), StrokeThickness = 2 };
        var low = new Ellipse { Width = 12, Height = 12, Fill = Res("Accent"), Stroke = Res("Text"), StrokeThickness = 2 };
        void Position()
        {
            var p = rows[selected].Perf!;
            guide.X1 = guide.X2 = X(selected);
            foreach (var (marker, val) in new[] { (high, p.Fps), (low, p.Low1) })
            {
                marker.Visibility = val > 0 ? Visibility.Visible : Visibility.Hidden;
                Canvas.SetLeft(marker, guide.X1 - 6);
                Canvas.SetTop(marker, Y(val) - 6);
            }
        }
        void Draw()
        {
            graph.Children.Clear();
            if (graph.ActualWidth < 80) return;
            void Put(UIElement el, double x, double y)
            {
                Canvas.SetLeft(el, x); Canvas.SetTop(el, y); graph.Children.Add(el);
            }
            for (int i = 0; i <= 4; i++)
            {
                double v = i * ceiling / 4;
                Put(Text($"{v:0}", 10, "TextDim"), 0, Y(v) - 7);
                graph.Children.Add(new Line { X1 = left, X2 = left + Span(), Y1 = Y(v), Y2 = Y(v), Stroke = Res("Raise3"), Opacity = .7 });
            }
            int step = Math.Max(1, (int)Math.Ceiling((rows.Length - 1) * 55 / Span()));
            for (int i = rows.Length - 1; i >= 0; i -= step)
            {
                var label = Text(rows[i].Start.ToString("dd/MM\nHH:mm", Fr), 10, "TextDim");
                Put(label, X(i) - 14, bottom + 7);
            }
            if (d.State.Target > 0)
                graph.Children.Add(new Line { X1 = left, X2 = left + Span(), Y1 = Y(d.State.Target), Y2 = Y(d.State.Target),
                    Stroke = Res("Warn"), StrokeDashArray = new DoubleCollection { 5,4 }, Opacity = .85 });
            void Series(Func<PerfReport, double> read, string key)
            {
                Polyline? line = null;
                var color = ((SolidColorBrush)Res(key)).Color;
                var shade = new LinearGradientBrush(color, Color.FromArgb(0,color.R,color.G,color.B), 90)
                {
                    MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(0,top),
                    EndPoint = new Point(0,bottom), Opacity = .25
                };
                for (int i = 0; i < rows.Length; i++)
                {
                    double v = read(rows[i].Perf!);
                    if (v <= 0) { line = null; continue; }
                    if (line == null)
                    {
                        line = new Polyline { Stroke = Res(key), StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round };
                        graph.Children.Add(line);
                    }
                    var point = new Point(X(i), Y(v));
                    if (line.Points.Count > 0)
                    {
                        Point prev = line.Points[^1];
                        graph.Children.Add(new Polygon { Points = new PointCollection { prev, point, new(point.X,bottom), new(prev.X,bottom) }, Fill = shade });
                    }
                    line.Points.Add(point);
                    Put(new Ellipse { Width = 7, Height = 7, Fill = Res(key), Stroke = Res("Raise0"), StrokeThickness = 1.5 }, point.X - 3.5, point.Y - 3.5);
                }
            }
            Series(p => p.Fps, "Accent2");
            Series(p => p.Low1, "Accent");
            graph.Children.Add(guide); graph.Children.Add(high); graph.Children.Add(low);
            Position();
        }

        void Select(int index)
        {
            selected = Math.Clamp(index, 0, rows.Length - 1);
            var row = rows[selected];
            var p = row.Perf!;
            detail.Children.Clear();
            detail.Children.Add(Caps($"{row.Start.ToString("d MMM · HH:mm", Fr)}   /   {p.Minutes:0.#} min", "Accent2"));
            var numbers = new WrapPanel { Margin = new Thickness(0,3,0,9) };
            void Number(double value, string name, string color)
            {
                var col = new StackPanel { Margin = new Thickness(0,0,19,0) };
                col.Children.Add(Text(value > 0 ? value.ToString("0.#", Fr) : "—", 25, color, FontWeights.Bold));
                col.Children.Add(Text(name, 11, "TextDim"));
                numbers.Children.Add(col);
            }
            Number(p.Fps, "FPS moyens", "Accent2");
            Number(p.Low1, "1 % low", "Text");
            Number(Math.Round(p.FullMs), "Latence (≈ ms)", "Text");
            detail.Children.Add(numbers);
            if (d.State.Target > 0)
            {
                bool met = Labo.Met(p, d.State.Target);
                detail.Children.Add(Progress(Math.Min(1, p.Fps / d.State.Target)));
                detail.Children.Add(Text($"{p.Fps / d.State.Target:P0} de la cible FPS  ·  " + (p.Low1 <= 0 ? "1 % low inconnu" :
                    met ? "Objectif atteint" : p.Fps >= d.State.Target * .97 ? "1 % low trop bas" : "Sous l’objectif"), 12,
                    met ? "Good" : "WarnText", FontWeights.SemiBold).With(new Thickness(0,6,0,4)));
            }
            else detail.Children.Add(Text("Choisissez une cible FPS ci-dessous.", 12, "Accent2"));
            detail.Children.Add(Text($"CPU {p.CpuAvg:0} %   ·   GPU {(p.GpuAvg is double gpu ? $"{gpu:0} %" : "—")}   ·   {p.Stutters} saccade{(p.Stutters > 1 ? "s" : "")}", 12, "Text").With(new Thickness(0,10,0,3)));
            detail.Children.Add(Text($"Génération d’images · {Labo.FrameGenShort(p.FrameGenOn)}", 11.5, "TextDim"));
            if (index > 0 && rows[index - 1].Perf is { } prev)
            {
                var differences = Labo.Differences(prev, p);
                bool same = prev.Settings != null && prev.Settings == p.Settings && !prev.SettingsChanged && !p.SettingsChanged &&
                    Labo.HasContext(prev) && Labo.HasContext(p) && differences.Count == 0;
                var info = Text(same ? $"Partie précédente · {Labo.Pct(p.Fps,prev.Fps):+0.#;−0.#;0} % de FPS" :
                    "Conditions différentes ou incomplètes", 11.5, same ? "TextDim" : "WarnText");
                info.ToolTip = same ? "Écart observé entre les deux parties, sans attribution à un réglage." :
                    differences.Count > 0 ? string.Join("\n", differences) : "Réglages différents ou conditions insuffisamment documentées.";
                detail.Children.Add(info.With(new Thickness(0,8,0,0)));
            }
            System.Windows.Automation.AutomationProperties.SetName(graph, $"Partie {selected+1} sur {rows.Length}, {row.Start:g}, {p.Fps:0.#} FPS. Flèches gauche et droite pour naviguer.");
            Position();
        }
        graph.SizeChanged += (_, _) => Draw();
        int Nearest(double x) => (int)Math.Round((x - left) / Span() * (rows.Length - 1));
        int pinned = selected;
        graph.MouseMove += (_, e) =>
        {
            int index = Math.Clamp(Nearest(e.GetPosition(graph).X), 0, rows.Length - 1);
            if (index != selected) Select(index);
        };
        graph.MouseLeave += (_, _) => { if (pinned != selected) Select(pinned); };
        graph.MouseLeftButtonDown += (_, e) =>
        {
            graph.Focus();
            Select(Nearest(e.GetPosition(graph).X));
            pinned = selected;
            choose(rows[pinned]);
        };
        graph.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
            Select(e.Key switch { Key.Home => 0, Key.End => rows.Length - 1, Key.Left => selected - 1, _ => selected + 1 });
            pinned = selected;
            choose(rows[pinned]);
            e.Handled = true;
        };
        Select(selected);
        choose(rows[pinned]);
        return Pair(Box(panel, "Raise0", "Stroke"), Box(detail, "CardAlt", "Stroke"), 1.72);
    }

    private static FrameworkElement Compare(double before, double after, double lowBefore, double lowAfter)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        double scale = Math.Max(Math.Max(before, after), Math.Max(lowBefore, lowAfter));
        void Metric(string title, double a, double b)
        {
            if (a <= 0 || b <= 0) return;
            stack.Children.Add(Text($"{title}     {a:0.#} → {b:0.#}    ({Labo.Pct(b,a):+0.#;−0.#;0} %)", 12, "Text", FontWeights.SemiBold)
                .With(new Thickness(0, 4, 0, 2)));
            foreach (var (value, brush, label) in new[] { (a, "TextDim", "Référence"), (b, "Accent2", "Essai") })
            {
                var line = new Grid { Height = 5, Background = Res("Raise2"), Margin = new Thickness(0,2,0,1), ToolTip = $"{label} · {value:0.#} FPS" };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(value, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(scale - value, GridUnitType.Star) });
                line.Children.Add(new Border { Background = Res(brush), CornerRadius = new CornerRadius(2) });
                stack.Children.Add(line);
            }
        }
        Metric("FPS moyens", before, after);
        Metric("1 % low", lowBefore, lowAfter);
        return stack;
    }
}
