using System;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Models;
using AstraHub.Views;
using System.Windows;
using System.Linq;

internal static class PanoramaChecks
{
    internal static void Verify()
    {
        var temp = Directory.CreateTempSubdirectory("astra-art-");
        try
        {
            var pixels = new byte[40*40*4];
            BitmapSource Sample() => BitmapSource.Create(40,40,96,96,PixelFormats.Bgra32,null,pixels,160);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = pixels[i+1] = pixels[i+2] = 100;
                pixels[i+3] = 255;
            }
            if (AstraHub.Controls.CoverArt.TintOf(Sample(),true) != null) throw new Exception("Teinte inventée sur gris");
            for (int i = 2; i < pixels.Length; i += 4) pixels[i] = 130;
            if (AstraHub.Controls.CoverArt.TintOf(Sample()) != null ||
                AstraHub.Controls.CoverArt.TintOf(Sample(),true) is not { } muted || muted.Main.R <= muted.Main.B)
                throw new Exception("Décor désaturé incorrect");
            VerifyEdges();
            string file = Path.Combine(temp.FullName, "panorama.png");
            void Save(int w, int h)
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,new byte[w*h*4],w*4)));
                using var output = File.Create(file);
                png.Save(output);
            }
            Save(2100,700);
            var game = JsonSerializer.Deserialize<Game>(JsonSerializer.Serialize(new Game { Panorama = file }))!;
            var art = GameView.LoadArt(false, "", "", "", game.Panorama);
            if (art.Hero is not { IsFrozen:true, PixelWidth:1600 } || art.Blurred) throw new Exception("Panorama personnalisé incorrect");
            Save(200,300);
            if (GameView.PanoramaImage(file) != null) throw new Exception("Image verticale acceptée");
            File.WriteAllText(file, "image illisible");
            if (GameView.PanoramaImage(file) != null) throw new Exception("Image corrompue acceptée");
            File.Delete(file);
            if (GameView.LoadArt(false, "", "", "", file).Hero != null) throw new Exception("Image absente");
            Console.WriteLine("Décor : persistance, limite de taille, fichier libéré, portrait et image corrompue vérifiés.");
        }
        finally { temp.Delete(true); }
    }

    /// <summary>Bande unie le long d'un bord : retirée si elle est nette, jamais prise sur une image qui s'assombrit ou un fond uni.</summary>
    private static void VerifyEdges()
    {
        const int w = 1920, h = 620;
        BitmapSource Draw(Func<int, int, byte> light)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    byte v = light(x, y);
                    int i = (y * w + x) * 4;
                    px[i] = px[i + 1] = px[i + 2] = v;
                    px[i + 3] = 255;
                }
            var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            image.Freeze();
            return image;
        }
        byte Scene(int x, int y) => (byte)(90 + (x * 7 + y * 13) % 120);
        void Kept(string what, Func<int, int, byte> light) { var image = Draw(light); if (!ReferenceEquals(Backdrop.Unframe(image), image)) throw new Exception("Image coupée à tort : " + what); }

        // Bas noir de 24 lignes, au bord découpé sur 8 lignes, comme l'image de Cyberpunk 2077.
        var cut = Backdrop.Unframe(Draw((x, y) => y >= h - 24 - x / 40 % 9 ? (byte)4 : Scene(x, y)))!;
        if (cut.PixelWidth != w || cut.PixelHeight is < h - 24 - 24 or > h - 24 - 8 || !cut.IsFrozen) throw new Exception($"Bande du bas mal retirée : {cut.PixelWidth} × {cut.PixelHeight}");
        // Bord droit hérissé de quelques pointes fines : aucune ne doit rester sur la dernière ligne.
        cut = Backdrop.Unframe(Draw((x, y) => y >= h - 24 - (x % 480 < 24 ? 12 - Math.Abs(x % 480 - 12) : 0) ? (byte)4 : Scene(x, y)))!;
        var last = new byte[w * 4];
        if (cut.PixelHeight < h) cut.CopyPixels(new Int32Rect(0, cut.PixelHeight - 1, w, 1), last, w * 4, 0);
        if (cut.PixelHeight < h - 24 - 24 || Enumerable.Range(0, w).Count(x => last[x * 4] < 40) > w / 100) throw new Exception($"Pointes laissées en bas de l'image : hauteur {cut.PixelHeight}");
        cut = Backdrop.Unframe(Draw((x, y) => x < 16 || x >= w - 13 ? (byte)0 : Scene(x, y)))!;
        if (cut.PixelWidth != w - 29 || cut.PixelHeight != h) throw new Exception($"Barres des côtés mal retirées : {cut.PixelWidth} × {cut.PixelHeight}");
        Kept("sans bande", Scene);
        Kept("unie", (_, _) => 12);
        Kept("fondu vers le noir", (x, y) => (byte)(Scene(x, y) * Math.Clamp((h - 30 - y) / 300.0, 0, 1)));
        Kept("fond uni autour du sujet", (x, y) => x is > 700 and < 1200 && y < h - 40 ? Scene(x, y) : (byte)200);
    }
}
