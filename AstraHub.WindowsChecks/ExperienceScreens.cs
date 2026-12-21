using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub.Views;

internal static class ExperienceScreens
{
    internal static void Verify(string output)
    {
        Directory.CreateDirectory(output);
        var game = new Game { Id = Guid.NewGuid().ToString("N"), Name = "Jeu de démonstration", Source = GameSource.Manuel };
        App.Library.LoadGames([game]);
        ThemeService.Apply("sombre", ThemeService.DefaultId);
        var screens = new (string Name, FrameworkElement Page)[] {
            ("immersion", new GameView(game, () => { })), ("reseau", new NetworkView()), ("mods", new ModsView()) };
        var loop = new DispatcherFrame();
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        wait.Tick += (_, _) => { wait.Stop(); loop.Continue = false; };
        wait.Start();
        Dispatcher.PushFrame(loop);
        foreach (var (name, page) in screens)
        foreach (var width in new[] { 820, 1140 })
        {
            var host = new Border { Background = (Brush)Application.Current.FindResource("Bg0"),
                Padding = new Thickness(12), Child = page };
            host.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            host.Measure(new Size(width, 740));
            host.Arrange(new Rect(0,0,width,740));
            host.UpdateLayout();
            var bmp = new RenderTargetBitmap(width,740,96,96,PixelFormats.Pbgra32);
            bmp.Render(host);
            var pixels = new int[width*740];
            bmp.CopyPixels(pixels,width*4,0);
            if (Array.TrueForAll(pixels, p => p == pixels[0])) throw new Exception("Écran vide " + name);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(Path.Combine(output,$"{name}-{width}.png"));
            png.Save(file);
            host.Child = null;
        }
        Console.WriteLine("2.30 : trois écrans rendus à 820 et 1140 pixels.");
    }
}
