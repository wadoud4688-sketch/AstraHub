using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using AstraHub.Services;

namespace AstraHub.Views;

// Fenêtre indépendante du rendu WPF. Aucun contexte Direct3D à démarrer pour le bandeau.
internal sealed class GameHud(Action<Exception> fallback) : IDisposable
{
    private nint _handle;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private Bitmap? _surface;
    private bool _disposed, _started;
    /// <summary>Point le plus chaud de la puce : AMD le laisse monter à 110 °C, l'alerte vient avant.</summary>
    internal const int HotspotWarm = 100, HotspotHot = 105;
    internal bool Visible { get; private set; }
    internal bool IsForeground => _handle != 0 && GetForegroundWindow() == _handle;

    internal void Start()
    {
        if (_disposed || _started) return;
        _started = true;
        App.Perf.Updated += OnLive;
        App.Perf.Want();
        if (App.Perf.Last is { } live) Render(live);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_started)
        {
            App.Perf.Updated -= OnLive;
            App.Perf.Release();
        }
        ReleaseSurface();
    }

    private void ReleaseSurface()
    {
        Visible = false;
        _surface?.Dispose();
        _surface = null;
        if (_handle != 0)
        {
            DestroyWindow(_handle);
            _handle = 0;
        }
    }

    private void OnLive(GameStats.Live live) =>
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () => Render(live));

    private void Render(GameStats.Live live)
    {
        if (_disposed || App.Quitting) return;
        try
        {
            var game = GetForegroundWindow();
            GetWindowThreadProcessId(game, out uint pid);
            if (live.Pid <= 0 || live.Frames == null || pid != live.Pid)
            {
                ReleaseSurface();
                return;
            }
            var screen = StatsOverlay.ScreenBounds(game);
            if (screen.IsEmpty) { ReleaseSurface(); return; }
            float scale = Math.Clamp(GetDpiForWindow(game) / 96f, 1, 5);
            DrawOnScreen(live, screen, scale);
        }
        catch (Exception ex) { fallback(ex); }
    }

    internal void DrawOnScreen(GameStats.Live live, Rectangle screen, float scale)
    {
        if (_disposed) return;
        if (_handle == 0)
        {
            // Classe système sans gestionnaire managé. Le dispatcher propriétaire
            // détruit la fenêtre et sa surface de composition dès le masquage.
            const uint layered = 0x80000, transparent = 0x20, noActivate = 0x08000000,
                toolWindow = 0x80, topmost = 0x8, popup = 0x80000000;
            _handle = CreateWindowExW(layered | transparent | noActivate | toolWindow | topmost,
                "STATIC", "AstraHub.Stats", popup, 0, 0, 0, 0, 0, 0, 0, 0);
            if (_handle == 0) throw new Win32Exception();
        }
        scale = Math.Min(scale, (screen.Width - 32) / 720f);
        var image = Draw(live, scale);
        Present(image, Position(screen, image.Size, App.Settings.Stats.Corner));
    }

    // La surface appartient au bandeau, jusqu'au masquage ou au changement de dimensions.
    internal Bitmap Draw(GameStats.Live live, float scale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var size = SurfaceSize(live, scale);
        if (_surface?.Size != size)
        {
            _surface?.Dispose();
            _surface = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        }
        Paint(_surface, live, scale);
        return _surface;
    }

    internal static Point Position(Rectangle screen, Size size, string corner) => new(
        corner.EndsWith("droite") ? screen.Right - size.Width - 16 : screen.Left + 16,
        corner.StartsWith("bas") ? screen.Bottom - size.Height - 16 : screen.Top + 16);

    private const int Base = 504, HotspotWidth = 78, StutterWidth = 84;
    internal static int WidthOf(GameStats.Live live) => Base + (live.GpuHotspot != null ? HotspotWidth : 0) + (live.Stutters >= 0 ? StutterWidth : 0);

    private static Size SurfaceSize(GameStats.Live live, float scale) =>
        new((int)Math.Ceiling(WidthOf(live) * scale), (int)Math.Ceiling(54 * scale));

    private static void Paint(Bitmap image, GameStats.Live live, float scale)
    {
        var frames = live.Frames!;
        var theme = ThemeService.Get(App.Settings.Theme);
        string mode = App.Settings.ThemeMode;
        bool light = mode == "clair" || (mode == "auto" && ThemeService.WindowsIsLight());
        static Color Hex(string hex) => Color.FromArgb(unchecked((int)0xff000000) |
            int.Parse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
        var accent = Hex(light ? theme.LightAccent : theme.Accent);
        var end = Hex(light ? theme.LightAccent2 : theme.Accent2);
        var card = light ? Color.White : Hex(mode == "oled" ? "#0B0B0E" : theme.Card);
        int width = WidthOf(live);
        using var g = Graphics.FromImage(image);
        g.Clear(Color.Transparent);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var path = new GraphicsPath();
        path.AddArc(1, 1, 22, 22, 180, 90);
        path.AddArc(width - 23, 1, 22, 22, 270, 90);
        path.AddArc(width - 23, 31, 22, 22, 0, 90);
        path.AddArc(1, 31, 22, 22, 90, 90);
        path.CloseFigure();
        using var background = new SolidBrush(Color.FromArgb(224, card));
        using var text = new SolidBrush(light ? Hex("#141722") : Hex("#F3F3F6"));
        using var dim = new SolidBrush(light ? Hex("#505569") : Hex("#BCC2D5"));
        using var bad = new SolidBrush(light ? Hex("#B91C1C") : Hex("#FF737D"));
        using var warn = new SolidBrush(light ? Hex("#92400E") : Hex("#FFCA69"));
        using var line = new Pen(Color.FromArgb(50, text.Color));
        using var gradient = new LinearGradientBrush(new Rectangle(0, 0, 96, 54), accent, end, 15f);
        using var big = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var label = new Font("Segoe UI", 10, FontStyle.Bold, GraphicsUnit.Pixel);
        using var value = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
        g.FillPath(background, path);
        g.DrawPath(line, path);
        g.FillRectangle(gradient, 7, 12, 3, 30);
        g.DrawString($"{frames.Fps:0}", big, gradient, 13, 11);
        g.DrawString("FPS", label, dim, 74, 22);
        void Cell(int x, string title, string number, Brush brush, double? temp = null, int warm = 83, int hot = 90)
        {
            g.DrawLine(line, x, 10, x, 44);
            g.DrawString(title, label, dim, x + 8, 9);
            g.DrawString(number, value, brush, x + 8, 23);
            if (temp is double t)
                g.DrawString($"{t:0}°", value, t >= hot ? bad : t >= warm ? warn : dim, x + 57, 23);
        }
        Cell(104, "1 % LOW", $"{frames.Low1Fps:0}", text);
        Cell(183, "LATENCE", FullLatency.Text(live.FullMs), text);
        Cell(286, "CPU", $"{live.Cpu:0} %", text, live.CpuTemp, 85, 95);
        Cell(394, "GPU", live.Gpu is double gpu ? $"{gpu:0} %" : "—", text, live.GpuTemp);
        if (live.GpuHotspot is double hotspot)
            Cell(Base - 2, "HOTSPOT", $"{hotspot:0}°", hotspot >= HotspotHot ? bad : hotspot >= HotspotWarm ? warn : text);
        if (live.Stutters >= 0)
            Cell(width - StutterWidth - 2, "SACCADES", live.Stutters.ToString(), (DateTime.Now - live.StutterAt).TotalSeconds < 4 ? bad : text);
    }

    private void Present(Bitmap image, Point destination)
    {
        var dc = CreateCompatibleDC(0);
        if (dc == 0) throw new Win32Exception();
        nint bitmap = 0, old = 0;
        try
        {
            bitmap = image.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(dc, bitmap);
            if (old == 0) throw new Win32Exception();
            Point source = default;
            Size size = image.Size;
            // BLENDFUNCTION : AC_SRC_OVER, opacité 255, AC_SRC_ALPHA.
            uint blend = 0x01FF0000;
            if (!UpdateLayeredWindow(_handle, 0, ref destination, ref size, dc, ref source, 0, ref blend, 2))
                throw new Win32Exception();
            if (!Visible) ShowWindow(_handle, 4); // SW_SHOWNOACTIVATE
            Visible = true;
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            DeleteDC(dc);
            if (bitmap != 0) DeleteObject(bitmap);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint target, ref Point destination,
        ref Size size, nint dc, ref Point origin, uint key, ref uint blend, uint flags);
}
