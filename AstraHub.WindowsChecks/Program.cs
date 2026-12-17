using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub;
using AstraHub.Views;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        // Charger les ressources sans lancer OnStartup, les réglages ni les services.
        Application.ResourceAssembly = typeof(App).Assembly;
        var app = new App();
        app.InitializeComponent();
        var view = new BoostView();
        foreach (var size in new[] { new Size(1080, 720), new Size(1440, 900) })
        {
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            var frame = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
            frame.Render(view);
            var pixels = new int[frame.PixelWidth * frame.PixelHeight];
            frame.CopyPixels(pixels, frame.PixelWidth * 4, 0);
            if (Array.TrueForAll(pixels, p => p == pixels[0])) throw new InvalidOperationException("Rendu vide");
            Console.WriteLine($"Super Boost rendu en {size.Width} × {size.Height}");
        }
    }
}
