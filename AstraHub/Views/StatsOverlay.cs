using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using AstraHub.Core;
using AstraHub.Controls;
using AstraHub.Services;

namespace AstraHub.Views;

/// <summary>
/// Affichage en jeu : une petite pastille aux couleurs du thème, dans un coin de l'écran du jeu. FPS, 1 % low,
/// latence estimée du clic à l'écran, processeur et carte graphique (charge, températures). Fenêtre transparente aux clics, jamais
/// active : elle ne vole ni le clavier ni la souris au jeu. Rien n'est injecté dans le jeu.
/// </summary>
public sealed class StatsOverlay : Window
{
    public static StatsOverlay? Instance { get; private set; }
    private static GameHud? _hud;
    internal static bool VisibleInGame => _hud?.Visible == true || Instance?._shown == true;

    private readonly TextBlock _fps = Big(), _low = Value(), _lat = Value(), _cpu = Value(), _gpu = Value();
    private readonly TextBlock _cpuT = Value(), _gpuT = Value(), _hot = Value(), _stut = Value();
    private readonly UIElement _hotCell, _stutCell;
    private IntPtr _hwnd;
    private bool _shown;

    /// <summary>Ouvre ou ferme l'affichage selon le réglage.</summary>
    public static void Apply()
    {
        if (App.Settings.Stats.Enabled && App.Settings.Stats.Overlay)
        {
            if (Instance != null || _hud != null) return;
            _hud = new GameHud(Fallback);
            _hud.Start();
        }
        else CloseOverlay();
    }

    internal static void CloseOverlay()
    {
        _hud?.Dispose();
        _hud = null;
        Instance?.Close();
        Instance = null;
    }

    private static void Fallback(Exception error)
    {
        Log.Error("Affichage en jeu, retour au rendu WPF", error);
        CloseOverlay();
        if (App.Quitting) return;
        App.EnsureVisualResources();
        Instance = new StatsOverlay();
        Instance.Show();
    }

    /// <summary>Raccourci Ctrl+Maj+F : affiche ou masque.</summary>
    public static void Toggle()
    {
        // Mesures éteintes : le raccourci les rallume avec l'affichage.
        if (!App.Settings.Stats.Enabled) { App.Settings.Stats.Enabled = true; App.Settings.Stats.Overlay = true; }
        else App.Settings.Stats.Overlay = !App.Settings.Stats.Overlay;
        App.SaveSettings();
        Apply();
        Changed?.Invoke();
    }

    public static event Action? Changed;

    private StatsOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = -10000; Top = -10000;
        Opacity = 0;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        UseLayoutRounding = true;

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var fpsBox = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        fpsBox.Children.Add(_fps);
        fpsBox.Children.Add(new TextBlock { Text = "FPS", FontSize = 10, FontWeight = FontWeights.Bold, Margin = new Thickness(4, 0, 0, 3), VerticalAlignment = VerticalAlignment.Bottom, Foreground = Res("TextDim") });
        row.Children.Add(fpsBox);
        row.Children.Add(Cell("1 % LOW", _low));
        row.Children.Add(Cell("LATENCE", _lat));
        row.Children.Add(Cell("CPU", _cpu, _cpuT));
        row.Children.Add(Cell("GPU", _gpu, _gpuT));
        row.Children.Add(_hotCell = Cell("HOTSPOT", _hot));
        row.Children.Add(_stutCell = Cell("SACCADES", _stut));

        Content = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 5, 6, 6),
            Background = Tint("Card", 0xD8),
            BorderBrush = Res("Stroke"),
            BorderThickness = new Thickness(1),
            Child = new DockPanel
            {
                Children =
                {
                    new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = Res("AccentGradient"), Margin = new Thickness(-6, 2, 9, 1) },
                    row,
                },
            },
        };
        App.Perf.Want();
        App.Perf.Updated += OnLive;
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static Brush Tint(string key, byte alpha)
    {
        if (Application.Current.FindResource(key) is SolidColorBrush b) { var c = b.Color; c.A = alpha; return new SolidColorBrush(c); }
        return new SolidColorBrush(Color.FromArgb(alpha, 0x10, 0x12, 0x1C));
    }

    private static TextBlock Big() => new() { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Res("AccentGradient"), Text = "—", MinWidth = 38, TextAlignment = TextAlignment.Right };
    private static TextBlock Value() => new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("Text"), Text = "—" };

    private static UIElement Cell(string label, TextBlock value, TextBlock? second = null)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(value);
        if (second != null) { second.Margin = new Thickness(6, 0, 0, 0); line.Children.Add(second); }
        var cell = new StackPanel { Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        cell.Children.Add(new TextBlock { Text = label, FontSize = 8.5, FontWeight = FontWeights.Bold, Foreground = Res("TextDim"), Margin = new Thickness(0, 0, 0, -1) });
        cell.Children.Add(line);
        return new Border { BorderBrush = Res("Stroke"), BorderThickness = new Thickness(1, 0, 0, 0), Child = cell, Margin = new Thickness(6, 2, 0, 2) };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // Transparente aux clics, jamais active, absente d'Alt+Tab.
        long ex = (long)GetWindowLongPtr(_hwnd, -20);
        SetWindowLongPtr(_hwnd, -20, (IntPtr)(ex | 0x20 | 0x80000 | 0x80 | 0x08000000));
    }

    protected override void OnClosed(EventArgs e)
    {
        App.Perf.Updated -= OnLive;
        App.Perf.Release();
        if (Instance == this) Instance = null;
        base.OnClosed(e);
    }

    private void OnLive(GameStats.Live live) => Dispatcher.BeginInvoke(() =>
    {
        IntPtr fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out uint fgPid);
        bool show = live.Pid > 0 && live.Frames != null && fgPid == live.Pid;
        if (!show) { if (_shown) { Opacity = 0; _shown = false; } return; }

        var f = live.Frames!;
        _fps.Text = $"{f.Fps:0}";
        _low.Text = $"{f.Low1Fps:0}";
        _lat.Text = FullLatency.Text(live.FullMs);
        _cpu.Text = $"{live.Cpu:0} %";
        _gpu.Text = live.Gpu is double g ? $"{g:0} %" : "—";
        Temp(_cpuT, live.CpuTemp, 85, 95);
        Temp(_gpuT, live.GpuTemp, 83, 90);
        _hotCell.Visibility = live.GpuHotspot != null ? Visibility.Visible : Visibility.Collapsed;
        Temp(_hot, live.GpuHotspot, GameHud.HotspotWarm, GameHud.HotspotHot, "Text");
        // Saccades de la partie : rouge pendant 4 s après la dernière.
        _stutCell.Visibility = live.Stutters >= 0 ? Visibility.Visible : Visibility.Collapsed;
        _stut.Text = live.Stutters.ToString();
        _stut.Foreground = Res(live.StutterAt != default && (DateTime.Now - live.StutterAt).TotalSeconds < 4 ? "Bad" : "Text");
        UpdateLayout();
        Place(fg);
        if (!_shown) { Opacity = 1; _shown = true; }
    });

    private static void Temp(TextBlock t, double? c, double warm, double hot, string calm = "TextDim")
    {
        t.Text = c is double v ? $"{v:0}°" : "";
        t.Foreground = Res(c >= hot ? "Bad" : c >= warm ? "Warn" : calm);
    }

    internal static System.Drawing.Rectangle ScreenBounds(nint game)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(MonitorFromWindow(game, 2), ref mi)) return System.Drawing.Rectangle.Empty;
        var r = mi.rcMonitor;
        return System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>Coin choisi de l'écran du jeu (pixels physiques : l'écran du jeu peut avoir une autre mise à l'échelle).</summary>
    private void Place(IntPtr game)
    {
        if (_hwnd == IntPtr.Zero) return;
        var r = ScreenBounds(game);
        if (r.IsEmpty) return;
        GetWindowRect(_hwnd, out var me);
        int w = me.Right - me.Left, h = me.Bottom - me.Top, m = 16;
        string corner = App.Settings.Stats.Corner;
        int x = corner.EndsWith("droite") ? r.Right - w - m : r.Left + m;
        int y = corner.StartsWith("bas") ? r.Bottom - h - m : r.Top + m;
        SetWindowPos(_hwnd, (IntPtr)(-1), x, y, 0, 0, 0x0001 | 0x0010 | 0x0040);   // NOSIZE | NOACTIVATE | SHOWWINDOW, au premier plan
    }

    // ───────────── Licence du module AMD ─────────────
    /// <summary>Affiche la licence AMD ; true si elle est acceptée.</summary>
    public static bool AskAmdLicense()
    {
        var text = CpuTemp.LicenseText();
        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = Res("TextDim"), LineHeight = 20, Margin = new Thickness(0, 0, 0, 12),
            Text = "La température du processeur est lue par le module de mesure officiel d'AMD (lecture seule, aucun réglage modifié). " +
                   "AMD autorise AstraHub à le fournir à condition que vous acceptiez sa licence ci-dessous (en anglais).",
        };
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 300, FontSize = 11.5,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Res("CardAlt"), Foreground = Res("Text"), BorderBrush = Res("Stroke"), Padding = new Thickness(8),
        };
        var stack = new StackPanel();
        stack.Children.Add(intro);
        stack.Children.Add(box);
        bool ok = false;
        var win = Dialogs.Shell("Licence du module de mesure AMD", stack, 560, out var buttons);
        buttons.Children.Add(Dialogs.MakeButton("Refuser", "GhostButton", win.Close));
        buttons.Children.Add(Dialogs.MakeButton("J'accepte", "PrimaryButton", () => { ok = true; win.Close(); }));
        win.ShowDialog();
        if (!ok) return false;
        App.Settings.Stats.AmdLicense = true;
        App.SaveSettings();
        Log.Info("Licence du module de mesure AMD acceptée.");
        CpuTemp.Retry();
        return true;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
}
