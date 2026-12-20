using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Services;
using AstraHub.Core;

internal static class GlassChecks
{
    private sealed class TestButton : Button
    {
        internal void Press(bool pressed) => IsPressed = pressed;
    }

    private sealed class TestTab : RadioButton
    {
        internal void Press(bool pressed) => IsPressed = pressed;
    }
    static Style Style(string key) => (Style)Application.Current.FindResource(key);
    static Brush Ink(string key) => (Brush)Application.Current.FindResource(key);
    static GlassSurface Glass(Control c) => (GlassSurface)c.Template.FindName("Glass", c);
    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    static Border Gallery(out Control[] items, Action<string>? changeMode = null)
    {
        TextBlock Text(string text, int size, string key = "Text") => new()
        {
            Text = text, FontSize = size, Foreground = Ink(key), VerticalAlignment = VerticalAlignment.Center,
            FontWeight = size >= 17 ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap
        };
        var body = new StackPanel();
        var header = new DockPanel();
        var prism = LabIcon.Create(42);
        prism.Margin = new Thickness(0,0,14,0);
        header.Children.Add(prism);
        header.Children.Add(new StackPanel { Children = { Text("AstraHub   /   2.29", 22), Text("Aperçu des interactions", 13, "TextDim") } });
        body.Children.Add(header);
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,22,0,18) };
        var controls = new List<Control>();
        foreach (var (id,label) in new[] { ("sombre","Sombre"), ("clair","Clair"), ("oled","Noir OLED") })
        {
            var chip = new TestTab { Style = Style("Chip"), Content = label, GroupName = "Appearance",
                IsChecked = ThemeService.Shown == id, Padding = new Thickness(22,9,22,9) };
            chip.Click += (_, _) => changeMode?.Invoke(id);
            modes.Children.Add(chip);
            controls.Add(chip);
        }
        body.Children.Add(modes);
        var card = new StackPanel();
        var toggle = new ToggleButton { Style = Style("Switch"), VerticalAlignment = VerticalAlignment.Center };
        var big = new ToggleButton { Style = Style("BigSwitch"), VerticalAlignment = VerticalAlignment.Center, IsChecked = true };
        var title = new DockPanel();
        DockPanel.SetDock(big, Dock.Right);
        title.Children.Add(big);
        title.Children.Add(new StackPanel { Children = { Text("Super Boost", 19), Text("Simulation locale • Aucun réglage appliqué", 12, "TextDim") } });
        card.Children.Add(title);
        card.Children.Add(new Border { Background = Ink("Stroke"), Height = 1, Margin = new Thickness(0,19,0,19) });
        var secondary = new DockPanel();
        DockPanel.SetDock(toggle, Dock.Right);
        secondary.Children.Add(toggle);
        secondary.Children.Add(Text("Notifications en jeu", 14));
        card.Children.Add(secondary);
        var row = new UniformGrid { Rows = 1, Margin = new Thickness(0,24,0,0) };
        var primary = new TestButton { Style = Style("PrimaryButton"), Content = "Simuler un essai", Height = 46, Margin = new Thickness(0,0,6,0) };
        var ghost = new Button { Style = Style("GhostButton"), Content = "Réinitialiser", Height = 46, Margin = new Thickness(6,0,0,0) };
        primary.Click += (_, _) => { big.IsChecked = true; toggle.IsChecked = true; };
        ghost.Click += (_, _) => { big.IsChecked = false; toggle.IsChecked = false; };
        row.Children.Add(primary); row.Children.Add(ghost);
        card.Children.Add(row);
        controls.AddRange(new Control[] { big, toggle, primary, ghost });
        body.Children.Add(new Border { Style = Style("CardBorder"), Child = card });
        body.Children.Add(Text("Survolez les boutons et les onglets, ou utilisez la touche Tab.", 12, "TextDim"));
        ((TextBlock)body.Children[^1]).Margin = new Thickness(0,16,0,0);
        items = controls.ToArray();
        return new Border { Background = Ink("Bg0"), Padding = new Thickness(28), Child = body, UseLayoutRounding = true };
    }

    // Palette limitée à l’aperçu pour distinguer les reflets des couleurs du thème.
    static void NeutralPreview(Border view)
    {
        bool light = ThemeService.Shown == "clair";
        SolidColorBrush Gray(byte alpha, byte value) => new(Color.FromArgb(alpha,value,value,value));
        view.Background = Gray(255, light ? (byte)242 : ThemeService.Shown == "oled" ? (byte)0 : (byte)13);
        var resources = view.Resources;
        var card = new LinearGradientBrush { StartPoint = new Point(0,.35), EndPoint = new Point(1,.75) };
        foreach (var (position, shade) in new[] { (0d,24), (.34,33), (.58,58), (.82,30), (1d,21) })
        {
            byte level = (byte)(light ? 264 - shade : shade);
            card.GradientStops.Add(new GradientStop(Color.FromRgb(level,level,level), position));
        }
        resources["Card"] = card;
        resources["TextDim"] = Gray(255, light ? (byte)72 : (byte)185);
        resources["Raise3"] = Gray(35, light ? (byte)0 : (byte)255);
        resources["AccentGradient"] = light ? Gray(170, 8) : Gray(42, 255);
        resources["AccentGlow"] = new System.Windows.Media.Effects.DropShadowEffect
            { Color = Colors.Black, Opacity = .16, BlurRadius = 12, ShadowDepth = 2, Direction = 270 };
        resources["Raise2"] = Gray(28, light ? (byte)0 : (byte)255);
        resources["Raise4"] = Gray(12, 128);
        resources["Stroke"] = Gray(32, 128);
    }

    static RenderTargetBitmap Render(Border view)
    {
        view.Measure(new Size(580,double.PositiveInfinity));
        view.Arrange(new Rect(0,0,580,view.DesiredSize.Height));
        view.UpdateLayout();
        var bitmap = new RenderTargetBitmap(580,(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
        bitmap.Render(view);
        return bitmap;
    }

    internal static void Verify(string? folder = null)
    {
        int count = 0;
        var old = (ThemeService.Mode, ThemeService.Current);
        try
        {
            foreach (var theme in ThemeService.Themes)
            foreach (var mode in new[] { "sombre", "clair", "oled" })
            {
                ThemeService.Apply(mode, theme.Id);
                var view = Gallery(out var items);
                var before = Render(view);
                foreach (var toggle in new[] { (ToggleButton)items[3], (ToggleButton)items[4] })
                {
                    bool initial = toggle.IsChecked == true;
                    toggle.IsChecked = true;
                    var thumb = (FrameworkElement)toggle.Template.FindName("Thumb",toggle);
                    Check(thumb.RenderTransform is TranslateTransform shift && shift.X == (toggle == items[3] ? 44 : 20), "Interrupteur bloqué à gauche");
                    toggle.IsChecked = false;
                    Check(((TranslateTransform)thumb.RenderTransform).X == 0, "Interrupteur bloqué à droite");
                    toggle.IsChecked = initial;
                }
                foreach (var control in new[] { items[1], items[5] })
                {
                    var root = (Grid)control.Template.FindName("Root",control);
                    var depth = (GlassDepth)control.Template.FindName("Depth",control);
                    foreach (bool down in new[] { true, false })
                    {
                        if (control is TestTab tab) tab.Press(down);
                        else ((TestButton)control).Press(down);
                        Check(depth.Down == down && GlassSurface.GetPressed(root) == down && control.Template.FindName("Feedback",control) == null, "Relief incorrect à l’appui");
                    }
                    Check(((ScaleTransform)root.RenderTransform).ScaleX == 1, "Bouton resté enfoncé");
                }
                foreach (var c in items)
                {
                    var g = Glass(c);
                    Check(g != null && !g.IsHitTestVisible && g.ActualWidth > 0 && g.Opacity == 0, "Surface incorrecte");
                    g!.Show(new Point(5,5), false);
                    Check(!g.Tracking && !g.HasAnimatedProperties && g.Opacity == 1, "Mouvement réduit ignoré");
                }
                var after = Render(view);
                int[] a = new int[before.PixelWidth*before.PixelHeight], b = new int[a.Length];
                before.CopyPixels(a,before.PixelWidth*4,0);
                after.CopyPixels(b,before.PixelWidth*4,0);
                Check(!a.SequenceEqual(b), "Reflet absent " + mode);
                foreach (var c in items)
                {
                    Glass(c).Hide();
                    Check(Glass(c).Opacity == 0 && !Glass(c).Tracking, "Reflet actif au repos");
                }
                if (folder != null && theme.Id == ThemeService.DefaultId)
                {
                    NeutralPreview(view);
                    Render(view);
                    foreach (int i in new[] { 1,3,6 })
                    {
                        var g = Glass(items[i]);
                        g.Show(new Point(g.ActualWidth * .32, 6), true);
                    }
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(Render(view)));
                    using var file = System.IO.File.Create(System.IO.Path.Combine(folder, "Glass-" + mode + ".png"));
                    png.Save(file);
                }
                count++;
            }
        }
        finally { ThemeService.Apply(old.Mode, old.Current); }
        Console.WriteLine($"Glass : {count} palettes, rendu statique et retrait validés.");
    }

    internal static void Preview()
    {
        var win = new Window { Title = "AstraHub 2.29 · Liquid Glass · Verre neutre", Width = 600, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.CanMinimize, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        void Mode(string id)
        {
            ThemeService.Apply(id, ThemeService.DefaultId);
            var view = Gallery(out _, Mode);
            NeutralPreview(view);
            win.Content = view;
        }
        Mode("sombre");
        Application.Current.ShutdownMode = ShutdownMode.OnLastWindowClose;
        Application.Current.Run(win);
    }
    // Même bouton WPF, même balayage. Reproduction des deux transitions de l’ancien modèle.
    internal static void Bench()
    {
        var win = new Window { Width = 480, Height = 190, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowActivated = false, ShowInTaskbar = false, Background = Ink("Bg0"), Title = "AstraHub • Test de survol" };
        var button = new Button { Style = Style("GhostButton"), Content = "AstraHub    /    Survol", Width = 250, Height = 54, IsHitTestVisible = false };
        win.Content = button;
        using var trace = new FrameTrace(isolated:true);
        if (!trace.Start()) throw new InvalidOperationException(trace.Error);
        win.Show(); win.UpdateLayout();
        var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(win).Handle);
        Console.WriteLine($"Écran {Screens.CurrentHz(screen.DeviceName)} Hz · niveau WPF {RenderCapability.Tier >> 16}");
        var g = Glass(button);
        var parent = (Grid)VisualTreeHelper.GetParent(g);
        var wash = new Border { Background = Ink("HoverWash"), Opacity = 0, CornerRadius = new CornerRadius(10), IsHitTestVisible = false };
        parent.Children.Insert(1,wash);
        var line = new InteractionLine { Background = button.Foreground };
        parent.Children.Add(line);
        var depth = (GlassDepth)button.Template.FindName("Depth",button);
        var counter = new PerformanceCounterCategory("GPU Engine");
        Dictionary<string,CounterSample> Snapshot()
        {
            var samples = new Dictionary<string,CounterSample>();
            try
            {
                foreach (InstanceData instance in counter.ReadCategory()["Utilization Percentage"]!.Values)
                    if (instance.InstanceName.StartsWith($"pid_{Environment.ProcessId}_") && instance.InstanceName.Contains("engtype_3D"))
                        samples[instance.InstanceName] = instance.Sample;
            }
            catch (Exception ex) { Console.WriteLine(ex.Message); }
            return samples;
        }
        void Pump(int ms)
        {
            var loop = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_,_) => { timer.Stop(); loop.Continue = false; };
            timer.Start(); Dispatcher.PushFrame(loop);
        }
        var runs = new List<(string name,long start,long stop,double? gpu)>();
        bool active = false, glass = false;
        long start = 0;
        void Simulate(object? sender, EventArgs args)
        {
            double phase = Stopwatch.GetElapsedTime(start).TotalMilliseconds % 400;
            bool next = phase < 225;
            var point = new Point(phase, 22 + Math.Sin(phase*.03)*15);
            if (next != active)
            {
                active = next;
                if (glass) { if (next) g.Show(point,true); else g.Hide(); }
                else
                {
                    line.Active = next;
                    wash.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(next ? .12 : 0,TimeSpan.FromMilliseconds(next ? 120 : 200)));
                }
            }
            if (glass && next) g.Follow(point);
        }
        try
        {
            Pump(500);
            foreach (int i in new[] { -1,0,1,2,3 })
            {
                glass = i is -1 or 1 or 2;
                depth.Visibility = glass ? Visibility.Visible : Visibility.Hidden;
                var before = Snapshot();
                start = Stopwatch.GetTimestamp();
                CompositionTarget.Rendering += Simulate;
                Pump(i == -1 ? 800 : 3200);
                CompositionTarget.Rendering -= Simulate;
                long end = Stopwatch.GetTimestamp();
                var after = Snapshot();
                double? gpu = after.Where(s => before.ContainsKey(s.Key))
                    .Select(s =>
                    {
                        var prev = before[s.Key];
                        long elapsed = s.Value.TimeStamp100nSec - prev.TimeStamp100nSec;
                        long busy = s.Value.RawValue - prev.RawValue;
                        Console.WriteLine($"GPU 3D {s.Value.CounterType} · brut {busy} / {elapsed}");
                        return s.Value.CounterType == PerformanceCounterType.Timer100Ns && elapsed > 0 && busy >= 0
                            ? (double?)(100.0 * busy / elapsed) : CounterSample.Calculate(prev,s.Value);
                    }).Max();
                if (i >= 0) runs.Add((glass ? "Glass" : "Ancien",start,end,gpu));
                active = false;
                line.Active = false;
                wash.BeginAnimation(UIElement.OpacityProperty,null);
                g.Hide();
                Pump(350);
                Check(!g.Tracking && !g.HasAnimatedProperties && g.Opacity == 0, "Survol non libéré");
            }
            long idle = Stopwatch.GetTimestamp();
            Pump(1200);
            long stop = Stopwatch.GetTimestamp();
            System.Threading.Thread.Sleep(1400);
            foreach (var run in runs)
            {
                var events = trace.Starts(Environment.ProcessId,run.start,run.stop);
                var gaps = events.Zip(events.Skip(1),(a,b)=>Stopwatch.GetElapsedTime(a,b).TotalMilliseconds).Order().ToArray();
                string gpu = run.gpu is double value ? $"{value:F4} %" : "indisponible";
                Console.WriteLine($"{run.name} · {events.Length} présentations · >16 ms {gaps.Count(t=>t>16)} · p95 {gaps.ElementAtOrDefault((int)(gaps.Length*.95)):F2} ms · GPU 3D {gpu}");
            }
            Console.WriteLine($"Repos 1,2 s · {trace.Starts(Environment.ProcessId,idle,stop).Length} présentations");
        }
        finally { CompositionTarget.Rendering -= Simulate; win.Close(); }
    }
}
