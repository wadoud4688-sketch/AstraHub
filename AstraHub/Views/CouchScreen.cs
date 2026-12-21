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
/// </summary>
internal sealed class CouchScreen
{
    /// <summary>Part de la hauteur couverte par la fenêtre principale : entre la boîte 3D et le bandeau des jaquettes.</summary>
    internal const double Cut = 0.65;

    /// <summary>Hauteur de la fenêtre principale sur cet écran, en pixels.</summary>
    internal static int CutOf(System.Drawing.Rectangle screen) => (int)Math.Round(screen.Height * Cut);

    private readonly Window _owner, _low;
    private readonly FrameworkElement _root, _band;
    private readonly VisualBrush _mirror;
    private readonly System.Windows.Shapes.Rectangle _ahead;
    private List<UIElement> _under = new();

    /// <param name="band">Calque du bas, retiré de <paramref name="root"/> et affiché dans la seconde fenêtre.</param>
    /// <param name="ahead">Calque de devant (menus, lancement, intro), reflété quand il couvre le bas.</param>
    public CouchScreen(Window owner, Panel root, FrameworkElement band, Visual ahead)
    {
        _owner = owner;
        _root = root;
        _band = band;
        _mirror = new VisualBrush(ahead) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, TileMode = TileMode.None };
        _ahead = new System.Windows.Shapes.Rectangle { Fill = _mirror, Visibility = Visibility.Collapsed };
        root.Children.Remove(band);
        // Fenêtre rattachée au mode canapé : passe devant ou derrière avec lui, se ferme avec lui, jamais active.
        _low = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Focusable = false, Title = owner.Title,
            Background = owner.Background, Foreground = owner.Foreground, FontFamily = owner.FontFamily, Owner = owner, Width = 1, Height = 1, Left = -32000, Top = -32000,
            Resources = owner.Resources,   // même dictionnaire : la couleur du jeu y change pour les deux
            Content = new Grid { ClipToBounds = true, Children = { new Canvas { Children = { band } }, _ahead } },
        };
        _low.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(_low).Handle;
            SetWindowLongPtr(h, -20, GetWindowLongPtr(h, -20) | 0x08000000 | 0x00000080);   // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            Clear(_low);
        };
        _low.MouseMove += (_, e) => { if (Covered) Hover(e); };
        _low.MouseLeave += (_, _) => _under = new();
        _low.PreviewMouseDown += (_, _) => { if (!_owner.IsActive) _owner.Activate(); };
        _low.MouseDown += (_, e) => { if (Covered) Press(e); };
    }

    /// <summary>
    /// Surface WPF avec transparence. À faire dès la création de la fenêtre, avant de l'agrandir : une surface recréée une fois
    /// la fenêtre en place défile deux fois moins vite, même redevenue opaque (mesuré : 150 images par seconde au lieu de 260).
    /// </summary>
    internal static void Clear(Window window)
    {
        if (PresentationSource.FromVisual(window) is HwndSource { CompositionTarget: { } target }) target.BackgroundColor = Colors.Transparent;
    }

    /// <summary>Fenêtre du bas, pour y écouter la souris comme sur la principale.</summary>
    public Window Low => _low;

    /// <summary>Un calque couvre tout l'écran : il est reflété en bas, par-dessus le bandeau, et y reçoit la souris.</summary>
    public bool Covered
    {
        get => _ahead.Visibility == Visibility.Visible;
        set => _ahead.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Place les deux fenêtres sur l'écran donné, en pixels réels, et prévient la barre des tâches qui reste cachée.</summary>
    public void Place(System.Drawing.Rectangle screen)
    {
        IntPtr main = new WindowInteropHelper(_owner).Handle;
        if (!_low.IsVisible) _low.Show();
        IntPtr low = new WindowInteropHelper(_low).Handle;
        int cut = CutOf(screen);
        // Deux fois : la première peut changer d'écran, donc d'échelle.
        for (int i = 0; i < 2; i++)
        {
            SetWindowPos(main, IntPtr.Zero, screen.X, screen.Y, screen.Width, cut, 0x0004 | 0x0020);   // SWP_NOZORDER | SWP_FRAMECHANGED
            SetWindowPos(low, IntPtr.Zero, screen.X, screen.Y + cut, screen.Width, screen.Height - cut, 0x0004 | 0x0010 | 0x0020);   // SWP_NOACTIVATE
        }
        var dpi = VisualTreeHelper.GetDpi(_owner);
        _root.Width = _band.Width = screen.Width / dpi.DpiScaleX;
        _root.Height = _band.Height = screen.Height / dpi.DpiScaleY;
        Canvas.SetTop(_band, -cut / dpi.DpiScaleY);
        _mirror.Viewbox = new Rect(0, cut / dpi.DpiScaleY, _root.Width, (screen.Height - cut) / dpi.DpiScaleY);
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
