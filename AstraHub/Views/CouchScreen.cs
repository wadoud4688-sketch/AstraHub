using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using AstraHub.Core;

namespace AstraHub.Views;

/// <summary>
/// Mode canapé affiché sur tout l'écran par deux fenêtres jointives : la sienne en haut, le bandeau des jeux en bas.
/// Sur un écran à fréquence variable, une seule fenêtre WPF qui couvre plus de 85 à 90 % de l'écran reste calée sur la
/// cadence laissée par une partie ou une vidéo plein écran (mesuré sur 280 Hz : 63 images par seconde après une partie, sans
/// jamais remonter ; 280 dès 0,3 s avec deux fenêtres). Un menu ou une intro qui couvre tout l'écran est dessiné en haut et
/// reflété en bas, seulement le temps où il est là : un reflet permanent coûtait la moitié des images.
/// Une troisième fenêtre porte la rangée de jeux de l'affichage habituel, qui commence plus haut que la jointure : posée par-dessus
/// les deux autres, elle est masquée d'un coup dans le menu d'une console. Changer la hauteur des deux premières aurait recréé leurs
/// surfaces, deux fois moins fluides ensuite.
/// </summary>
internal sealed class CouchScreen
{
    /// <summary>Part de la hauteur couverte par la fenêtre principale : entre la boîte 3D et le bandeau des jaquettes.</summary>
    internal const double Cut = 0.65;

    /// <summary>Part de la hauteur au-dessus de la rangée de l'affichage habituel : sous le bouton, avant la lueur de la jaquette choisie.</summary>
    internal const double DeckCut = 0.525;

    /// <summary>Hauteur de la fenêtre principale sur cet écran, en pixels.</summary>
    internal static int CutOf(System.Drawing.Rectangle screen, double cut = Cut) => (int)Math.Round(screen.Height * cut);

    /// <summary>Fenêtre du bas : un calque du mode canapé, décalé de ce qui est au-dessus, et le reflet du calque de devant.</summary>
    private sealed record Pane(Window Window, FrameworkElement Content, double Cut, VisualBrush Mirror, System.Windows.Shapes.Rectangle Ahead)
    {
        public IntPtr Handle => new WindowInteropHelper(Window).Handle;
    }

    private readonly Window _owner;
    private readonly FrameworkElement _root;
    private readonly Pane _low, _deck;
    private List<UIElement> _under = new();
    private bool _covered, _deckOn = true;

    /// <param name="band">Calque du bas, retiré de <paramref name="root"/> et affiché dans la seconde fenêtre.</param>
    /// <param name="deck">Rangée de jeux de l'affichage habituel, retirée de même et posée par-dessus.</param>
    /// <param name="ahead">Calque de devant (menus, lancement, intro), reflété quand il couvre le bas.</param>
    public CouchScreen(Window owner, Panel root, FrameworkElement band, FrameworkElement deck, Visual ahead)
    {
        _owner = owner;
        _root = root;
        _low = Make(band, Cut, ahead);
        _deck = Make(deck, DeckCut, ahead);
        // Le fond derrière la rangée peut finir d'apparaître dans les deux autres fenêtres : la sienne reste transparente là où rien n'est dessiné.
        _deck.Window.SourceInitialized += (_, _) => SceneWindow.SeeThrough(_deck.Handle, true);
    }

    private Pane Make(FrameworkElement content, double cut, Visual ahead)
    {
        ((Panel)_root).Children.Remove(content);
        var mirror = new VisualBrush(ahead) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, TileMode = TileMode.None };
        var front = new System.Windows.Shapes.Rectangle { Fill = mirror, Visibility = Visibility.Collapsed };
        // Fenêtre rattachée au mode canapé : passe devant ou derrière avec lui, se ferme avec lui, jamais active.
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false, Title = _owner.Title,
            Background = _owner.Background, Foreground = _owner.Foreground, FontFamily = _owner.FontFamily, Owner = _owner, Width = 1, Height = 1, Left = -32000, Top = -32000,
            Resources = _owner.Resources,   // même dictionnaire : la couleur du jeu y change pour toutes
            Content = new Grid { ClipToBounds = true, Children = { new Canvas { Children = { content } }, front } },
        };
        window.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(window).Handle;
            SetWindowLongPtr(h, -20, GetWindowLongPtr(h, -20) | 0x08000000 | 0x00000080);   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            Clear(window);
        };
        window.MouseMove += (_, e) => { if (Covered) Hover(e); };
        window.MouseLeave += (_, _) => _under = new();
        window.PreviewMouseDown += (_, _) => { if (!_owner.IsActive) _owner.Activate(); };
        window.MouseDown += (_, e) => { if (Covered) Press(e); };
        return new Pane(window, content, cut, mirror, front);
    }

    /// <summary>
    /// Surface WPF avec transparence. À faire dès la création de la fenêtre, avant de l'agrandir : une surface recréée une fois
    /// la fenêtre en place défile deux fois moins vite, même redevenue opaque (mesuré : 150 images par seconde au lieu de 260).
    /// </summary>
    internal static void Clear(Window window)
    {
        if (PresentationSource.FromVisual(window) is HwndSource { CompositionTarget: { } target }) target.BackgroundColor = Colors.Transparent;
    }

    /// <summary>Fenêtres du bas, pour y écouter la souris comme sur la principale.</summary>
    public Window Low => _low.Window;
    public Window Deck => _deck.Window;

    /// <summary>Un calque couvre tout l'écran : il est reflété en bas, par-dessus les jeux, et y reçoit la souris.</summary>
    public bool Covered
    {
        get => _covered;
        set { if (value != _covered) { _covered = value; Reflect(); } }
    }

    /// <summary>Un seul reflet à la fois : celui de la fenêtre qu'on voit.</summary>
    private void Reflect()
    {
        _deck.Ahead.Visibility = _covered && _deckOn ? Visibility.Visible : Visibility.Collapsed;
        _low.Ahead.Visibility = _covered && !_deckOn ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Montre ou masque la rangée de l'affichage habituel. Masquée par le bureau (« cloak »), la fenêtre garde sa taille et ses
    /// surfaces, et ne reçoit plus la souris.
    /// </summary>
    public bool DeckOn
    {
        get => _deckOn;
        set
        {
            if (value == _deckOn) return;
            _deckOn = value;
            Reflect();
            Cloak();
        }
    }

    private void Cloak()
    {
        IntPtr h = _deck.Handle;
        if (h == IntPtr.Zero) return;
        int off = _deckOn ? 0 : 1;
        if (DwmSetWindowAttribute(h, 13 /*DWMWA_CLOAK*/, ref off, 4) < 0) Log.Info("Mode canapé : fenêtre des jeux non masquée par Windows.");
        if (_deckOn) Order();
    }

    /// <summary>La rangée reste devant l'autre fenêtre du bas.</summary>
    public void Order()
    {
        IntPtr low = _low.Handle, deck = _deck.Handle;
        if (low != IntPtr.Zero && deck != IntPtr.Zero) SetWindowPos(low, deck, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE
    }

    /// <summary>Place les fenêtres sur l'écran donné, en pixels réels, et prévient la barre des tâches qui reste cachée.</summary>
    public void Place(System.Drawing.Rectangle screen)
    {
        IntPtr main = new WindowInteropHelper(_owner).Handle;
        foreach (var pane in new[] { _low, _deck }) if (!pane.Window.IsVisible) pane.Window.Show();
        int cut = CutOf(screen);
        // Deux fois : la première peut changer d'écran, donc d'échelle.
        for (int i = 0; i < 2; i++)
        {
            SetWindowPos(main, IntPtr.Zero, screen.X, screen.Y, screen.Width, cut, 0x0004 | 0x0020);   // SWP_NOZORDER | SWP_FRAMECHANGED
            foreach (var pane in new[] { _low, _deck })
            {
                int from = CutOf(screen, pane.Cut);
                SetWindowPos(pane.Handle, IntPtr.Zero, screen.X, screen.Y + from, screen.Width, screen.Height - from, 0x0004 | 0x0010 | 0x0020);   // SWP_NOACTIVATE
            }
        }
        var dpi = VisualTreeHelper.GetDpi(_owner);
        _root.Width = screen.Width / dpi.DpiScaleX;
        _root.Height = screen.Height / dpi.DpiScaleY;
        foreach (var pane in new[] { _low, _deck })
        {
            int from = CutOf(screen, pane.Cut);
            (pane.Content.Width, pane.Content.Height) = (_root.Width, _root.Height);
            Canvas.SetTop(pane.Content, -from / dpi.DpiScaleY);
            pane.Mirror.Viewbox = new Rect(0, from / dpi.DpiScaleY, _root.Width, (screen.Height - from) / dpi.DpiScaleY);
        }
        Order();
        Cloak();
        try
        {
            var bar = (ITaskbarList2)new TaskbarList();
            bar.HrInit();
            bar.MarkFullscreenWindow(main, true);
        }
        catch (Exception ex) { Log.Error("Mode canapé : barre des tâches", ex); }
    }

    // ───────────── Souris sur un calque reflété ─────────────
    /// <summary>Éléments du mode canapé sous le pointeur, du plus précis au plus large.</summary>
    private List<UIElement> At(MouseEventArgs e)
    {
        var found = new List<UIElement>();
        for (var hit = _root.InputHitTest(e.GetPosition(_root)) as DependencyObject; hit != null && hit != _root; hit = VisualTreeHelper.GetParent(hit))
            if (hit is UIElement element) found.Add(element);
        return found;
    }

    private void Hover(MouseEventArgs e)
    {
        var now = At(e);
        foreach (var element in now.Where(x => !_under.Contains(x)))
            element.RaiseEvent(new MouseEventArgs(e.MouseDevice, e.Timestamp) { RoutedEvent = Mouse.MouseEnterEvent });
        _under = now;
    }

    private void Press(MouseButtonEventArgs e)
    {
        if (e.Handled || e.ChangedButton != MouseButton.Left) return;
        var under = At(e);
        if (under.OfType<ButtonBase>().FirstOrDefault(b => b.IsEnabled) is { } button)
        {
            (UIElementAutomationPeer.CreatePeerForElement(button)?.GetPattern(PatternInterface.Invoke) as IInvokeProvider)?.Invoke();
            return;
        }
        if (under.Count > 0) under[0].RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, e.ChangedButton) { RoutedEvent = Mouse.MouseDownEvent });
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);

    [ComImport, Guid("602D4995-B13A-429b-A66E-1935E44F4317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList2
    {
        void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h);
        void MarkFullscreenWindow(IntPtr h, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
    }
    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList { }
}
