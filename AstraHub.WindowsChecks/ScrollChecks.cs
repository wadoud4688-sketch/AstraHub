using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Services;
using AstraHub.Views;

/// <summary>Pages qui glissent, cadence des animations et bouton RAM de l'accueil. Nettoyage simulé : la vraie mémoire n'est jamais touchée.</summary>
internal static class ScrollChecks
{
    private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    private static void Pump(double seconds, Func<bool>? done = null)
    {
        var frame = new DispatcherFrame();
        var watch = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) => { if (watch.Elapsed.TotalSeconds >= seconds || done?.Invoke() == true) { timer.Stop(); frame.Continue = false; } };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    internal static void Verify()
    {
        VerifySpring();
        // Avec et sans les effets d'animation de Windows, quel que soit le réglage de ce PC.
        bool? forced = PopupMotion.Forced;
        try { foreach (bool motion in new[] { true, false }) { PopupMotion.Forced = motion; VerifyPage(); } }
        finally { PopupMotion.Forced = forced; }
        VerifyRates();
        VerifyRamButton();
        Console.WriteLine("Défilement : glissement, listes imbriquées, choix fermés, cadence et bouton RAM de l'accueil vérifiés");
    }

    /// <summary>Ni dépassement, ni recul, ni marche visible, et le même mouvement sur tous les écrans.</summary>
    private static void VerifySpring()
    {
        foreach (int hz in new[] { 60, 144, 280 })
        {
            double at = 0, speed = 0, most = 0;
            for (int i = 0; i < hz * .35; i++)
            {
                (double next, speed) = ScrollMotion.Step(at, speed, 96, 26, 1.0 / hz);
                Must(next >= at && next <= 96, $"Le défilement recule ou dépasse sa place à {hz} Hz.");
                most = Math.Max(most, next - at);
                at = next;
            }
            Must(at > 95.5 && most < 96 * .2, $"Défilement trop lent ou par à-coups à {hz} Hz ({at:0.0}, marche de {most:0.0}).");
        }
        (double At, double Speed) After(int hz) { (double At, double Speed) s = (0, 0); for (int i = 0; i < hz / 10; i++) s = ScrollMotion.Step(s.At, s.Speed, 96, 26, 1.0 / hz); return s; }
        Must(Math.Abs(After(60).At - After(280).At) < 1e-6 && Math.Abs(After(60).Speed - After(280).Speed) < 1e-6, "Le mouvement change avec la fréquence de l'écran.");
    }

    private static void Wheel(UIElement on, int delta) => on.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.MouseWheelEvent });

    private static void VerifyPage()
    {
        ScrollMotion.Attach();
        var choice = new ComboBox { ItemsSource = new[] { "un", "deux", "trois" }, SelectedIndex = 0, Height = 30 };
        var inner = new ScrollViewer { Height = 150, Content = new Border { Height = 260 }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var body = new StackPanel { Children = { choice, inner, new Border { Height = 3000 } } };
        var page = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var window = new Window { ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000, Width = 900, Height = 600, Content = page };
        window.Show();
        Pump(.2);
        void Settle() => Pump(6, () => !ScrollMotion.Rolling);
        int lines = SystemParameters.WheelScrollLines;
        double notch = lines < 0 ? page.ViewportHeight * .9 : Math.Min(96.0 * lines / 3, page.ViewportHeight * .8);
        try
        {
            Wheel(body, -120);
            if (PopupMotion.Enabled)
            {
                Must(page.VerticalOffset == 0 && ScrollMotion.Rolling, "La page saute au lieu de glisser.");
                Must(body.CacheMode is BitmapCache, "La page n'est pas gardée en image pendant le mouvement.");
            }
            Wheel(body, -120);
            Settle();
            Must(Math.Abs(page.VerticalOffset - 2 * notch) < 1, $"Deux crans mènent à {page.VerticalOffset:0} au lieu de {2 * notch:0}.");
            Must(!ScrollMotion.Rolling && body.CacheMode == null, "L'image de la page reste en mémoire après l'arrêt.");

            page.ScrollToVerticalOffset(0);
            Pump(.6);
            Wheel(choice, -120);
            Settle();
            Must(choice.SelectedIndex == 0 && page.VerticalOffset > 1, "La molette change un choix fermé, ou la page reste bloquée dessus.");

            page.ScrollToVerticalOffset(0);
            Pump(.6);
            Wheel(inner, -1200);
            Settle();
            Must(Math.Abs(inner.VerticalOffset - inner.ScrollableHeight) < 1 && page.VerticalOffset == 0, "La liste ne va pas au bout, ou entraîne la page avec elle.");
            Pump(.6);
            Wheel(inner, -120);
            Settle();
            Must(page.VerticalOffset > 1, "Au bout de la liste, la page ne prend pas le relais.");

            Wheel(body, -1200);
            page.ScrollToVerticalOffset(2000);
            Settle();
            Must(Math.Abs(page.VerticalOffset - 2000) < 1 && body.CacheMode == null, "La barre tirée à la souris est ramenée en arrière.");
        }
        finally { window.Close(); }
    }

    /// <summary>Une animation sans fin reste à 60 images par seconde, sauf cadence choisie.</summary>
    private static void VerifyRates()
    {
        var calm = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever };
        var slow = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(slow, 30);
        var turn = new RotateTransform();
        turn.Loop(RotateTransform.AngleProperty, calm);
        turn.Loop(RotateTransform.AngleProperty, slow);
        turn.Loop(RotateTransform.AngleProperty, null);
        Must(Timeline.GetDesiredFrameRate(calm) == Motion.Calm && Timeline.GetDesiredFrameRate(slow) == 30, "Une animation sans fin tourne à une autre cadence que prévu.");
        Must(((Freezable)Motion.Soft).IsFrozen && Motion.To(1, 200).EasingFunction == Motion.Soft, "La courbe commune manque.");
    }

    private static IEnumerable<DependencyObject> Under(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            yield return child;
            foreach (var x in Under(child)) yield return x;
        }
    }

    private static void VerifyRamButton()
    {
        string opened = "";
        bool? deep = null;
        var real = RamCleanup.Clean;
        RamCleanup.Clean = d => { deep = d; return new RamCleaner.Result(9, 4, 32, 1, 0, true); };
        var bar = new HomeBar(page => opened = page);
        var window = new Window { ShowInTaskbar = false, ShowActivated = false, Left = -30000, Top = -30000, Width = 1400, Height = 200, Content = bar };
        window.Show();
        try
        {
            foreach (double width in new[] { 1400.0, 1000, 800 })
            {
                window.Width = width;
                Pump(.1);
                var button = Under(bar.Ram.Root).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Libérer la RAM");
                var spot = button.TransformToAncestor(bar.Ram.Root).TransformBounds(new Rect(button.RenderSize));
                Must(button.IsVisible && new Rect(bar.Ram.Root.RenderSize).Contains(spot), $"Le bouton RAM sort de sa case en {width:0} de large.");
                deep = null;
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Must(!button.IsEnabled, "Le bouton RAM reste cliquable pendant le nettoyage.");
                Pump(4, () => button.IsEnabled);
                Must(deep == true, "Le bouton de l'accueil ne fait pas le nettoyage profond.");
                Must(opened == "", "Le bouton RAM ouvre aussi le Monitoring.");
                Must(button.IsEnabled && Endless.Count == 0, "Le bouton RAM ne revient pas au repos.");
            }
            bar.Ram.Root.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Must(opened == "ram", "La case Mémoire n'ouvre plus le Monitoring.");
        }
        finally { RamCleanup.Clean = real; window.Close(); }
    }
}
