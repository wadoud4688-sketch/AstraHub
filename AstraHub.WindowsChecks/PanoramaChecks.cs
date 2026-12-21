using System;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Models;
using AstraHub.Views;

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
}
