using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Core;
using AstraHub.Views;

/// <summary>Son et image de l'ouverture d'AstraHub, image du jeu derrière les pages. Aucun fichier de l'utilisateur n'est lu.</summary>
internal static class OpeningChecks
{
    private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    internal static void Verify()
    {
        // Son d'ouverture : huit secondes en stéréo, l'impact à 1,5 s, jamais saturé, et la fin s'éteint.
        var pcm = StartSound.Render();
        double Loud(double from, double to) => Math.Sqrt(pcm.Skip((int)(from * 88200)).Take((int)((to - from) * 88200)).Average(s => (double)s * s));
        Must(pcm.Length == 8 * 88200 && pcm.Max(s => Math.Abs((int)s)) is > 22000 and < 23500, "Son d'ouverture trop fort ou vide.");
        Must(Loud(1.5, 1.8) > 3 * Loud(.5, 1) && Loud(7.8, 8) < 30 && pcm.Take(20).All(s => Math.Abs((int)s) < 600), "Déroulé du son d'ouverture incorrect.");

        // Ouverture : chaque instant se dessine, à toutes les tailles, et chaque temps fort montre quelque chose.
        var picture = new BootScreen.Picture(Color.FromRgb(0x7C, 0x5C, 0xFF), Color.FromRgb(0x22, 0xD3, 0xEE));
        double Light(double t, int w, int h)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) picture.Draw(dc, t, new Size(w, h));
            var shot = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            shot.Render(visual);
            var px = new byte[w * h * 4];
            shot.CopyPixels(px, w * 4, 0);
            return px.Average(b => (double)b);
        }
        for (double t = 0; t < 4.4; t += .05)
            foreach (var size in new[] { new Size(0, 0), new Size(900, 560), new Size(3840, 1600) })
                using (var dc = new DrawingVisual().RenderOpen()) picture.Draw(dc, t, size);
        Must(Light(1.1, 480, 288) > .5 && Light(1.52, 480, 288) > 40 && Light(2.9, 480, 288) > 3 && Light(4.25, 480, 288) < .5, "Un temps fort de l'ouverture est vide.");
        VerifyBackdrop();
        Console.WriteLine("Ouverture d'AstraHub et image derrière les pages vérifiées");
    }

    /// <summary>L'image du jeu couvre toute la fenêtre, y compris quand le fond revient après avoir été caché.</summary>
    private static void VerifyBackdrop()
    {
        var pixels = new byte[192 * 108 * 4];
        Array.Fill(pixels, (byte)120);
        var image = BitmapSource.Create(192, 108, 96, 96, PixelFormats.Bgra32, null, pixels, 192 * 4);
        image.Freeze();
        var backdrop = new Backdrop();
        var window = new Window { Content = backdrop, Width = 1300, Height = 1000, Left = -5000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        void Wait(Func<bool> until)
        {
            for (int i = 0; i < 100 && !until(); i++)
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
            }
        }
        try
        {
            window.Show();
            foreach (var shade in new[] { BackdropShade.Home, BackdropShade.Game, BackdropShade.Recap, BackdropShade.Session, BackdropShade.Achievements })
            {
                backdrop.Show(window, new BackdropArt(image, null, Color.FromRgb(0x7C, 0x5C, 0xFF)), shade);
                window.UpdateLayout();
                double covered = ((FrameworkElement)backdrop.Children[1]).ActualHeight;
                Must(backdrop.ActualHeight > 700 && Math.Abs(covered - backdrop.ActualHeight) < 1, $"L'image du jeu s'arrête à {covered:0} sur {backdrop.ActualHeight:0}.");
                backdrop.Leave(window);
                Wait(() => !backdrop.IsOn);
                Must(!backdrop.IsOn, "Le fond ne se retire pas.");
            }
        }
        finally { window.Close(); }
    }
}
