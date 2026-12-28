using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AstraHub.Controls;

/// <summary>
/// Défilement de toutes les pages. WPF fait sauter le contenu de 48 points à chaque cran de molette ; ici la page glisse jusqu'à
/// sa nouvelle place, à la fréquence de l'écran. Un nouveau cran prolonge le mouvement sans le couper.
/// </summary>
internal static class ScrollMotion
{
    /// <summary>Distance d'un cran, pour les trois lignes par cran que Windows propose d'office.</summary>
    private const double Notch = 96;
    /// <summary>Raideur du ressort, sans rebond : 95 % du chemin en 0,18 s à la molette, plus vite sous les doigts d'un pavé tactile.</summary>
    private const double Wheel = 26, Touch = 50, Travel = 15;
    /// <summary>Un geste reste à la zone qui l'a commencé tant que la molette ne s'arrête pas aussi longtemps.</summary>
    private const int Gesture = 400;

    private sealed class Glide
    {
        public required ScrollViewer View;
        public double At, Speed, Target, Pull, Shown, Pixel;
        public UIElement? Held;
    }

    private static readonly List<Glide> Running = new();
    private static TimeSpan _last;
    private static (WeakReference<ScrollViewer> View, long At)? _gesture;

    /// <summary>Une page glisse : les jaquettes qui passent sous la souris attendent la fin pour s'incliner.</summary>
    internal static bool Rolling => Running.Count > 0;
    internal static event Action? Settled;

    /// <summary>Animations coupées dans Windows : place demandée que la page n'a pas encore prise. Un cran qui suit aussitôt part de là.</summary>
    private static (ScrollViewer View, double At)? _jump;

    /// <summary>Où la page va s'arrêter, sans nouveau cran.</summary>
    private static double Place(ScrollViewer view) => Running.Find(g => g.View == view)?.Target ?? (_jump is { } j && j.View == view ? j.At : view.VerticalOffset);

    private static bool _attached;

    /// <summary>Prend la molette et les touches de page de toutes les zones qui défilent. Une fois suffit.</summary>
    internal static void Attach()
    {
        if (_attached) return;
        _attached = true;
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new MouseWheelEventHandler(OnWheel));
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.KeyDownEvent, new KeyEventHandler(OnKey));
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.MouseWheelEvent, new MouseWheelEventHandler(OnChoice));
    }

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var view = (ScrollViewer)sender;
        if (e.Handled || e.Delta == 0 || !Ours(view)) return;
        e.Handled = true;
        long now = Environment.TickCount64;
        ScrollViewer? held = _gesture is { } g && now - g.At < Gesture && g.View.TryGetTarget(out var last) && last.IsVisible ? last : null;
        // Le geste a commencé sur la page : une liste qui passe sous la souris ne l'arrête pas.
        if (held != null && held != view && held.IsAncestorOf(view) && CanMove(held, e.Delta)) view = held;
        else if (!CanMove(view, e.Delta))
        {
            // Au bout de la liste : le geste s'y arrête, le suivant fait défiler la page.
            if (held == view) { _gesture = (new(view), now); return; }
            Pass(view, e);
            return;
        }
        _gesture = (new(view), now);
        int lines = SystemParameters.WheelScrollLines;
        double notch = lines < 0 ? view.ViewportHeight * .9 : Math.Min(Notch * lines / 3, view.ViewportHeight * .8);
        // Pavé tactile et molette fine : de petits pas nombreux, suivis de près.
        By(view, -e.Delta / 120.0 * notch, Math.Abs(e.Delta) % 120 == 0 ? Wheel : Touch);
    }

    /// <summary>Molette au-dessus d'une liste de choix fermée : la page défile, le réglage ne change plus par accident.</summary>
    private static void OnChoice(object sender, MouseWheelEventArgs e)
    {
        var box = (ComboBox)sender;
        if (e.Handled || box.IsDropDownOpen) return;
        e.Handled = true;
        Pass(box, e);
    }

    /// <summary>Donne la molette à la zone qui contient celle-ci.</summary>
    private static void Pass(UIElement from, MouseWheelEventArgs e)
    {
        DependencyObject? up = VisualTreeHelper.GetParent(from);
        while (up != null && up is not UIElement) up = VisualTreeHelper.GetParent(up);
        (up as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = from });
    }

    private static void OnKey(object sender, KeyEventArgs e)
    {
        var view = (ScrollViewer)sender;
        if (e.Handled || view.TemplatedParent != null || Keyboard.Modifiers != ModifierKeys.None || view.ScrollableHeight <= 0) return;
        double page = view.ViewportHeight * .9;
        switch (e.Key)
        {
            case Key.PageDown: By(view, page, Travel); break;
            case Key.PageUp: By(view, -page, Travel); break;
            case Key.Home: Go(view, 0, Travel); break;
            case Key.End: Go(view, view.ScrollableHeight, Travel); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Les champs de texte gardent leur propre défilement, comme les listes qui avancent élément par élément.</summary>
    private static bool Ours(ScrollViewer view) => view.TemplatedParent switch
    {
        TextBoxBase or PasswordBox => false,
        ItemsControl list and not ComboBox => !view.CanContentScroll || VirtualizingPanel.GetScrollUnit(list) == ScrollUnit.Pixel,
        _ => !view.CanContentScroll,
    };

    private static bool CanMove(ScrollViewer view, int delta)
    {
        double at = Place(view);
        return delta > 0 ? at > .5 : at < view.ScrollableHeight - .5;
    }

    /// <summary>Fait glisser la page juste assez pour montrer cette partie en entier, sans jamais cacher <paramref name="above"/>, qui la commande.</summary>
    internal static void Reveal(FrameworkElement part, FrameworkElement above)
    {
        DependencyObject? up = part;
        while (up is not (null or ScrollViewer)) up = VisualTreeHelper.GetParent(up);
        if (up is not ScrollViewer { ScrollableHeight: > 0 } view || !part.IsVisible) return;
        double at = view.VerticalOffset, top = at + above.TranslatePoint(new Point(), view).Y - 34, bottom = at + part.TranslatePoint(new Point(0, part.ActualHeight), view).Y + 14;
        double target = Math.Min(top, bottom - view.ViewportHeight);
        if (target > at + 1) Go(view, target, Travel);
    }

    private static void By(ScrollViewer view, double distance, double pull)
    {
        double from = Place(view);
        // Demi-tour : on repart d'où l'on est, sans finir le chemin d'avant.
        if (Running.Find(g => g.View == view) is { } now && (now.Target - now.At) * distance < 0) from = now.At;
        Go(view, from + distance, pull);
    }

    private static void Go(ScrollViewer view, double target, double pull)
    {
        target = Math.Clamp(target, 0, view.ScrollableHeight);
        var glide = Running.Find(g => g.View == view);
        if (!PopupMotion.Enabled || !view.IsVisible)
        {
            if (glide != null) Drop(glide);
            view.ScrollToVerticalOffset(target);
            // Oubliée une fois la page dessinée à sa place : « Loaded » passe juste après.
            if (_jump == null) view.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _jump = null; });
            _jump = (view, target);
            return;
        }
        if (glide == null)
        {
            if (Math.Abs(target - view.VerticalOffset) < .5) return;
            if (Running.Count == 0) { _last = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; }
            Running.Add(glide = new Glide { View = view, At = view.VerticalOffset, Shown = view.VerticalOffset, Pixel = PixelOf(view) });
            Hold(glide);
        }
        glide.Target = target;
        glide.Pull = pull;
    }

    /// <summary>
    /// Le temps du mouvement, la page est gardée en une seule image qu'il suffit de déplacer (mesuré : 0,8 ms de travail par image
    /// au lieu de 6,5 dans Sauvegardes, 0,9 au lieu de 3,5 dans Journal). Calée sur le pixel et avec le lissage de Windows, le
    /// texte reste le même. Rendue dès l'arrêt.
    /// </summary>
    private static void Hold(Glide glide)
    {
        if (glide.View is not { CanContentScroll: false, Content: FrameworkElement { CacheMode: null } page }) return;
        double scale = Math.Clamp(1 / glide.Pixel, 1, 3), high = page.ActualHeight * scale, wide = page.ActualWidth * scale;
        if (high > 8000 || high * wide > 16e6) return;   // au-delà de 64 Mo, l'image coûterait trop de mémoire à la carte graphique
        page.CacheMode = new BitmapCache(scale) { EnableClearType = true, SnapsToDevicePixels = true };
        glide.Held = page;
    }

    /// <summary>Hauteur d'un pixel de l'écran dans la page : le texte s'arrête toujours sur un pixel entier et reste net.</summary>
    private static double PixelOf(ScrollViewer view)
    {
        if (PresentationSource.FromVisual(view) is not { RootVisual: { } root, CompositionTarget: { } screen }) return 1;
        double scale = Math.Abs(screen.TransformToDevice.M22);
        if (view.TransformToAncestor(root) is Transform { Value: var place }) scale *= Math.Sqrt(Math.Abs(place.Determinant));
        return scale > .1 ? 1 / scale : 1;
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        // Une image en retard ralentit le mouvement au lieu de le faire sauter.
        double dt = _last == TimeSpan.Zero ? 1 / 240.0 : Math.Min((now - _last).TotalSeconds, .04);
        _last = now;
        for (int i = Running.Count - 1; i >= 0; i--)
        {
            var g = Running[i];
            // Barre tirée à la souris, page quittée ou replacée : le mouvement en cours n'a plus lieu d'être.
            if (!g.View.IsVisible || Math.Abs(g.View.VerticalOffset - g.Shown) > 2 * g.Pixel + 1) { Drop(g); continue; }
            double end = g.View.ScrollableHeight, target = Math.Clamp(g.Target, 0, end);
            (g.At, g.Speed) = Step(g.At, g.Speed, target, g.Pull, dt);
            if (g.At < 0 || g.At > end) (g.At, g.Speed) = (Math.Clamp(g.At, 0, end), 0);
            bool done = Math.Abs(target - g.At) < .5 * g.Pixel && Math.Abs(g.Speed) < 30;
            double shown = done ? target : Math.Round(g.At / g.Pixel) * g.Pixel;
            if (shown != g.Shown) g.View.ScrollToVerticalOffset(g.Shown = shown);
            if (done) Drop(g);
        }
    }

    /// <summary>Ressort amorti juste ce qu'il faut : la vitesse ne casse jamais et la page ne dépasse pas sa place. Exact pour tout écart de temps.</summary>
    internal static (double At, double Speed) Step(double at, double speed, double target, double pull, double dt)
    {
        double away = at - target, push = (speed + pull * away) * dt, fade = Math.Exp(-pull * dt);
        return (target + (away + push) * fade, (speed - pull * push) * fade);
    }

    private static void Drop(Glide glide)
    {
        Running.Remove(glide);
        glide.Held?.ClearValue(UIElement.CacheModeProperty);
        if (Running.Count > 0) return;
        CompositionTarget.Rendering -= OnFrame;
        Settled?.Invoke();
    }
}
