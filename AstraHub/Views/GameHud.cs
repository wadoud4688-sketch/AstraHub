using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using AstraHub.Services;
using Forms = System.Windows.Forms;

namespace AstraHub.Views;

// Fenêtre indépendante du rendu WPF. Aucun contexte Direct3D à démarrer pour le bandeau.
internal sealed class GameHud(Action<Exception> fallback) : Forms.NativeWindow, IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _disposed, _started;
    internal bool Visible { get; private set; }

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
        Visible = false;
        if (Handle != 0) DestroyHandle();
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
                if (Visible) ShowWindow(Handle, 0);
                Visible = false;
                return;
            }
            if (Handle == 0)
                CreateHandle(new Forms.CreateParams
                {
                    Caption = "AstraHub.Stats",
                    Style = unchecked((int)0x80000000), // WS_POPUP
                    // LAYERED, TRANSPARENT, NOACTIVATE, TOOLWINDOW, TOPMOST
                    ExStyle = 0x80000 | 0x20 | 0x08000000 | 0x80 | 0x8,
                });
            var screen = Forms.Screen.FromHandle(game).Bounds;
            float scale = Math.Clamp(GetDpiForWindow(game) / 96f, 1, 5);
            using var image = Draw(live, Math.Min(scale, (screen.Width - 32) / 640f));
            Present(image, Position(screen, image.Size, App.Settings.Stats.Corner));
        }
        catch (Exception ex) { fallback(ex); }
    }

    internal static Point Position(Rectangle screen, Size size, string corner) => new(
        corner.EndsWith("droite") ? screen.Right - size.Width - 16 : screen.Left + 16,
        corner.StartsWith("bas") ? screen.Bottom - size.Height - 16 : screen.Top + 16);

    internal static Bitmap Draw(GameStats.Live live, float scale)
    {
        var frames = live.Frames!;
        var theme = ThemeService.Get(App.Settings.Theme);
        string mode = App.Settings.ThemeMode;
        bool light = mode == "clair" || (mode == "auto" && ThemeService.WindowsIsLight());
        Color Hex(string hex) => ColorTranslator.FromHtml(hex);
        var accent = Hex(light ? theme.LightAccent : theme.Accent);
        var end = Hex(light ? theme.LightAccent2 : theme.Accent2);
        var card = light ? Color.White : Hex(mode == "oled" ? "#0B0B0E" : theme.Card);
        int width = live.Stutters >= 0 ? 588 : 504;
        var image = new Bitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(54 * scale), PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(image);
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
            Cell(183, "LATENCE", double.IsNaN(frames.LatencyMs) ? "—" : $"{frames.LatencyMs:0.0} ms", text);
            Cell(286, "CPU", $"{live.Cpu:0} %", text, live.CpuTemp, 85, 95);
            Cell(394, "GPU", live.Gpu is double gpu ? $"{gpu:0} %" : "—", text, live.GpuTemp);
            if (live.Stutters >= 0)
                Cell(502, "SACCADES", live.Stutters.ToString(), (DateTime.Now - live.StutterAt).TotalSeconds < 4 ? bad : text);
            return image;
        }
        catch { image.Dispose(); throw; }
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
            if (!UpdateLayeredWindow(Handle, 0, ref destination, ref size, dc, ref source, 0, ref blend, 2))
                throw new Win32Exception();
            if (!Visible) ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE
            Visible = true;
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            DeleteDC(dc);
            if (bitmap != 0) DeleteObject(bitmap);
        }
    }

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
