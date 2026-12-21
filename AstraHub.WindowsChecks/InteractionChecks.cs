using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Core;

internal static class InteractionChecks
{
    private sealed class TestButton : Button
    {
        public void Press(bool pressed) => IsPressed = pressed;
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_,_) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static void Run()
    {
        var app = Application.Current;
        var art = new DrawingImage(new GeometryDrawing(new LinearGradientBrush(Colors.DarkViolet,Colors.Coral,45),
            null,new RectangleGeometry(new Rect(0,0,140,210))));
        art.Freeze();
        var cover = new TiltCover { Width = 140, Height = 210, Source = art, MaxAngle = 12 };
        var label = new TextBlock { Text = "AstraHub • Test de mouvement", Foreground = Brushes.White,
            Margin = new Thickness(0,12,0,12), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0 };
        var button = new TestButton { Content = "Jouer", Width = 140, Style = (Style)app.FindResource("PrimaryButton") };
        var body = new StackPanel { Children = { cover, label, button }, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        var window = new Window { Width = 410, Height = 410, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = (Brush)app.FindResource("Bg0"),
            Content = body, Title = "AstraHub • Test des cartes" };
        using var trace = new FrameTrace(isolated:true);
        if (!trace.Start()) throw new InvalidOperationException(trace.Error);
        try
        {
            window.Show();
            window.UpdateLayout();
            var root = (Grid)button.Template.FindName("Root",button);
            var scale = (ScaleTransform)root.RenderTransform;
            double width = button.ActualWidth;
            InteractionMotion.SetOver(root,true);
            InteractionMotion.SetLift(label,-4);
            InteractionMotion.SetReveal(label,true);
            Pump(300);
            scale = (ScaleTransform)root.RenderTransform;
            if (label.Opacity != 1 || PopupMotion.Enabled && (scale.ScaleX <= 1 || ((TranslateTransform)label.RenderTransform).Y != -4))
                throw new Exception($"Survol incorrect, opacité {label.Opacity}, échelle {scale.ScaleX}, déplacement {label.RenderTransform.Value.OffsetY}, visible {root.IsVisible}");
            button.Press(true);
            Pump(130);
            if (PopupMotion.Enabled && scale.ScaleX >= 1) throw new Exception("Appui absent");
            button.Press(false);
            InteractionMotion.SetOver(root,false);
            InteractionMotion.SetLift(label,0);
            InteractionMotion.SetReveal(label,false);
            Pump(350);
            if (scale.ScaleX != 1 || scale.ScaleY != 1 || button.ActualWidth != width || label.Opacity != 0 ||
                ((TranslateTransform)label.RenderTransform).Y != 0) throw new Exception("Retour au repos incorrect");
            Console.WriteLine("Survol, appui, relâchement, légende et dimensions vérifiés.");
            if (!PopupMotion.Enabled) return;
            var runs = new List<(string Name,long Start,long End,int Changes)>();
            Console.WriteLine($"Écran {AstraHub.Views.PageTransition.AnimationRate(cover)} Hz · niveau WPF {RenderCapability.Tier >> 16}");
            foreach (int mode in new[] { 0,1,2,2,1,0 })
            {
                cover.HoverTarget = mode == 0 ? null : body;
                cover.CastShadow = mode != 2;
                long start = Stopwatch.GetTimestamp();
                int changes = 0;
                var previous = cover.Current;
                void Move(object? sender, EventArgs e)
                {
                    double t = Stopwatch.GetElapsedTime(start).TotalSeconds;
                    cover.UpdateHover(new Point(70+60*Math.Sin(t*6),105+95*Math.Cos(t*4)));
                    if (previous != cover.Current) changes++;
                    previous = cover.Current;
                }
                CompositionTarget.Rendering += Move;
                try { Pump(1800); }
                finally { CompositionTarget.Rendering -= Move; }
                runs.Add((mode switch { 0 => "60 Hz", 1 => "Écran", _ => "Sans ombre" }, start, Stopwatch.GetTimestamp(), changes));
                cover.EndHover();
                Pump(mode == 0 ? 1300 : 450);
                if (cover.IsAnimating || cover.Current != (0d,0d,0d))
                    throw new Exception($"Inclinaison au repos mode {mode} : {cover.Current}, actif {cover.IsAnimating}, changements {changes}");
            }
            long idle = Stopwatch.GetTimestamp();
            Pump(1200);
            long stop = Stopwatch.GetTimestamp();
            System.Threading.Thread.Sleep(1500);
            foreach (var run in runs)
            {
                var frames = trace.Starts(Environment.ProcessId,run.Start,run.End);
                var gaps = frames.Zip(frames.Skip(1),(a,b)=> Stopwatch.GetElapsedTime(a,b).TotalMilliseconds).Order().ToArray();
                if (gaps.Length == 0) throw new Exception("Présentations absentes");
                Console.WriteLine($"{run.Name} : {run.Changes} changements 3D, {frames.Length} présentations, p95 {gaps[(int)(gaps.Length*.95)]:F2} ms, {gaps.Count(t=>t>16)} > 16 ms.");
            }
            Console.WriteLine($"Repos 1,2 s : {trace.Starts(Environment.ProcessId,idle,stop).Length} présentations.");
        }
        finally { window.Close(); }
    }
}
