using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using AstraHub;
using AstraHub.Core;
using AstraHub.Services;
using AstraHub.Views;

internal static class HudChecks
{
    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int flags);

    internal static void Verify()
    {
        var screen = new Rectangle(-2560, -180, 2560, 1440);
        foreach (var corner in new[] { "haut-gauche", "haut-droite", "bas-gauche", "bas-droite" })
        {
            var size = new Size(882, 81);
            var p = GameHud.Position(screen, size, corner);
            if (p.X != (corner.EndsWith("droite") ? -898 : -2544) ||
                p.Y != (corner.StartsWith("bas") ? 1163 : -164))
                throw new InvalidOperationException("Placement du bandeau hors écran.");
        }

        var live = new GameStats.Live(42, new FrameTrace.Stats(100, 100, 10, 87, 12.3, 100, ""),
            100, 95, 100, 85, 23, StutterAt: DateTime.Now, GpuHotspot: 106, FullMs: 51.7);
        string mode = App.Settings.ThemeMode;
        using var process = Process.GetCurrentProcess();
        try
        {
            using var hud = new GameHud(error => throw error);
            var surface = hud.Draw(live, 1);
            surface.SetPixel(0, 0, Color.White);
            if (!ReferenceEquals(surface, hud.Draw(live, 1)) || surface.GetPixel(0, 0).A != 0)
                throw new InvalidOperationException("Surface non réutilisée ou mal effacée.");
            int before = GetGuiResources(process.Handle, 0);
            for (int i = 0; i < 120; i++)
            {
                App.Settings.ThemeMode = (i % 3) switch { 0 => "sombre", 1 => "clair", _ => "oled" };
                bool full = i % 2 == 0;
                float scale = i % 4 == 0 ? 1.5f : 1;
                var sample = full ? live : live with { Gpu = null, GpuTemp = null, CpuTemp = null,
                    Stutters = -1, GpuHotspot = null, FullMs = 0, Frames = live.Frames! with { LatencyMs = double.NaN } };
                var image = hud.Draw(sample, scale);
                if (image.Width != (full ? 666 : 504) * scale || image.GetPixel(0, 0).A != 0 ||
                    image.GetPixel(image.Width / 2, image.Height / 2).A < 200)
                    throw new InvalidOperationException("Rendu du bandeau incorrect.");
            }
            var offscreen = new Rectangle(-30000, -30000, 2560, 1440);
            int windows = GetGuiResources(process.Handle, 1);
            for (int i = 0; i < 12; i++)
            {
                using var native = new GameHud(error => throw error);
                native.DrawOnScreen(live, offscreen, 1);
                if (!native.Visible || native.IsForeground)
                    throw new InvalidOperationException("Bandeau natif inaccessible.");
                native.Dispose();
                if (native.Visible) throw new InvalidOperationException("Bandeau encore visible après fermeture.");
            }
            if (GetGuiResources(process.Handle, 1) - windows > 2)
                throw new InvalidOperationException("Fenêtres natives retenues après fermeture.");
            int delta = GetGuiResources(process.Handle, 0) - before;
            if (delta > 8) throw new InvalidOperationException($"Objets GDI conservés : {delta}");
            Console.WriteLine($"Bandeau vérifié sur 120 rendus, variation GDI {delta}.");
        }
        finally { App.Settings.ThemeMode = mode; }
    }
}
