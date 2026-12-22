using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Core;
using AstraHub.Services;
using AstraHub.Views;

/// <summary>Ambiance choisie pour chaque jeu, son dessin, et l'ouverture d'AstraHub. Aucun fichier de l'utilisateur n'est lu.</summary>
internal static class MoodChecks
{
    private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

    private static BitmapSource Plain(params Color[] bands)
    {
        const int w = 128, h = 64;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = bands[y * bands.Length / h];
                int i = (y * w + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = (c.B, c.G, c.R, 255);
            }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        image.Freeze();
        return image;
    }

    internal static void Verify()
    {
        Color red = Color.FromRgb(150, 24, 16), ice = Color.FromRgb(150, 190, 225), snow = Color.FromRgb(236, 240, 246), dark = Color.FromRgb(18, 18, 20);
        var fire = GameMood.Look(Plain(red, dark));
        var frost = GameMood.Look(Plain(ice, snow));
        Must(fire is { Warm: > .4, Cold: 0, Dark: > .4, Chill: > -1.01 and < -.5 } && frost is { Warm: 0, White: > .4, Chill: > 0 }, $"Couleurs mal lues : {fire} {frost}");

        // Étiquettes de Steam, dans l'ordre des votes ; aucune liste de jeux.
        Mood Of(Palette? p, params int[] tags) => GameMood.Choose(tags, p);
        Must(Of(null, 1667, 3978) == Mood.Fog, "Un jeu d'horreur attend de la brume.");
        Must(Of(null, 4115, 1695) == Mood.Rain, "Un jeu cyberpunk attend de la pluie.");
        Must(Of(null, 1755, 3942) == Mood.Stars && Of(null, 699, 1644) == Mood.Speed && Of(null, 9157) == Mood.Bubbles, "Espace, course ou fonds marins mal reconnus.");
        Must(Of(fire, 4604, 1684, 4172) == Mood.Embers && Of(frost, 4604, 1684, 4172) == Mood.Snow, "L'image doit départager deux jeux aux mêmes étiquettes.");
        Must(Of(null, 1667, 699) == Mood.Speed || Of(null, 1667, 699) == Mood.Fog, "Le choix doit rester parmi les étiquettes.");
        // Sans fiche Steam : l'image seule, et toujours une ambiance.
        Must(Of(fire) == Mood.Embers && Of(frost) == Mood.Snow && Of(GameMood.Look(Plain(Color.FromRgb(120, 120, 120)))) == Mood.Dust && Of(null) == Mood.Dust && Of(null, 999999) == Mood.Dust, "Un jeu sans étiquettes reste sans ambiance.");

        foreach (var mood in Enum.GetValues<Mood>())
        {
            var looks = MoodLayer.Looks(mood, red);
            Must(mood == Mood.None ? looks.Length == 0 : looks.Length > 0 && looks.All(l => l.Length == 10 && l.All(i => i.IsFrozen)), "Dessin absent : " + mood);
        }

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
        Console.WriteLine("Ambiances des jeux et ouverture d'AstraHub vérifiées");
    }
}
