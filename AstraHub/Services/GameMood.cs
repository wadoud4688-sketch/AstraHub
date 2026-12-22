using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraHub.Core;

namespace AstraHub.Services;

/// <summary>Ambiance animée derrière la page d'un jeu.</summary>
public enum Mood { None, Embers, Ash, Snow, Rain, Fog, Stars, Fireflies, Bubbles, Speed, Confetti, Pixels, Dust }

/// <summary>Part de l'image occupée par chaque famille de couleurs, de 0 à 1. <see cref="Chill"/> : de -1 (image chaude) à 1 (glacée), même quand elle est presque grise.</summary>
internal readonly record struct Palette(double Warm, double Green, double Cold, double White, double Dark, double Light, double Chill = 0);

/// <summary>
/// Choisit seul l'ambiance d'un jeu, sans liste de jeux et sans internet. Deux sources : ses étiquettes Steam (« Horreur »,
/// « Espace »…), que Steam garde sur le PC dans l'ordre des votes des joueurs, et les couleurs de son image. Un jeu sans
/// étiquettes (autre boutique, émulateur) est jugé sur son image seule.
/// </summary>
internal static class GameMood
{
    /// <summary>Numéro d'étiquette Steam : ambiances qu'elle évoque, et avec quelle force.</summary>
    private static readonly Dictionary<int, (Mood Mood, float Weight)[]> Tags = new()
    {
        [7743] = [(Mood.Pixels, 2f)],   // 1980s
        [4840] = [(Mood.Confetti, 2f)],   // 4 Player Local
        [1670] = [(Mood.Stars, 1f)],   // 4X
        [22602] = [(Mood.Fireflies, 3f)],   // Agriculture
        [1673] = [(Mood.Stars, 3.4f)],   // Aliens
        [9626] = [(Mood.Fireflies, 2.6f)],   // Animals
        [1773] = [(Mood.Pixels, 2f)],   // Arcade
        [13382] = [(Mood.Fireflies, 2f)],   // Archery
        [7926] = [(Mood.Stars, 1f)],   // Artificial Intelligence
        [97070] = [(Mood.Rain, 2f), (Mood.Dust, 1.5f)],   // Assassins
        [255534] = [(Mood.Pixels, 1.5f)],   // Automation
        [1100687] = [(Mood.Speed, 5f)],   // Automobile Sim
        [5727] = [(Mood.Confetti, 7f)],   // Baseball
        [1746] = [(Mood.Confetti, 7f)],   // Basketball
        [176981] = [(Mood.Embers, 1.5f)],   // Battle Royale
        [4158] = [(Mood.Embers, 1.5f)],   // Beat 'em up
        [252854] = [(Mood.Speed, 6f)],   // BMX
        [1770] = [(Mood.Confetti, 3f)],   // Board Game
        [1023537] = [(Mood.Embers, 3f)],   // Boomer Shooter
        [12190] = [(Mood.Confetti, 5f)],   // Boxing
        [4885] = [(Mood.Pixels, 2f)],   // Bullet Hell
        [1666] = [(Mood.Confetti, 3f)],   // Card Game
        [4562] = [(Mood.Confetti, 1.6f)],   // Cartoon
        [4195] = [(Mood.Confetti, 1.6f)],   // Cartoony
        [597] = [(Mood.Confetti, 1.2f)],   // Casual
        [4328] = [(Mood.Dust, 2f)],   // City Builder
        [5179] = [(Mood.Dust, 2f)],   // Cold War
        [220585] = [(Mood.Fireflies, 1.4f)],   // Colony Sim
        [4305] = [(Mood.Confetti, 1.8f)],   // Colorful
        [3993] = [(Mood.Embers, 0.6f)],   // Combat
        [4102] = [(Mood.Speed, 5f)],   // Combat Racing
        [1719] = [(Mood.Confetti, 1.4f)],   // Comedy
        [5372] = [(Mood.Rain, 2f)],   // Conspiracy
        [97376] = [(Mood.Fireflies, 3.2f)],   // Cozy
        [6378] = [(Mood.Rain, 2.6f)],   // Crime
        [4726] = [(Mood.Confetti, 1.6f)],   // Cute
        [4115] = [(Mood.Rain, 7f)],   // Cyberpunk
        [19568] = [(Mood.Speed, 5f)],   // Cycling
        [4342] = [(Mood.Fog, 1.2f)],   // Dark
        [4604] = [(Mood.Embers, 4f), (Mood.Snow, 3.4f)],   // Dark Fantasy
        [9541] = [(Mood.Embers, 6f), (Mood.Snow, 3.6f)],   // Demons
        [5363] = [(Mood.Embers, 2f)],   // Destruction
        [5613] = [(Mood.Rain, 3.4f)],   // Detective
        [5160] = [(Mood.Fireflies, 4f)],   // Dinosaurs
        [1637] = [(Mood.Fireflies, 2f)],   // Dogs
        [4046] = [(Mood.Embers, 4f), (Mood.Snow, 3.4f)],   // Dragons
        [1644] = [(Mood.Speed, 3.6f)],   // Driving
        [5030] = [(Mood.Ash, 1.6f), (Mood.Rain, 2.2f)],   // Dystopian
        [769306] = [(Mood.Fog, 2.4f)],   // Escape Room
        [5055] = [(Mood.Dust, 1.4f)],   // eSports
        [3834] = [(Mood.Fireflies, 0.6f)],   // Exploration
        [1199779] = [(Mood.Ash, 2.5f)],   // Extraction Shooter
        [37376] = [(Mood.Pixels, 4f)],   // Falling Blocks
        [5350] = [(Mood.Confetti, 1.8f)],   // Family Friendly
        [1684] = [(Mood.Fireflies, 2.4f), (Mood.Snow, 1.6f)],   // Fantasy
        [4520] = [(Mood.Fireflies, 5f)],   // Farming
        [87918] = [(Mood.Fireflies, 5f)],   // Farming Sim
        [1743] = [(Mood.Embers, 2f)],   // Fighting
        [15564] = [(Mood.Bubbles, 7f)],   // Fishing
        [15045] = [(Mood.Speed, 4f)],   // Flight
        [1254552] = [(Mood.Confetti, 8f)],   // Football (American)
        [1254546] = [(Mood.Confetti, 8f)],   // Football (Soccer)
        [1663] = [(Mood.Dust, 1f)],   // FPS
        [4136] = [(Mood.Confetti, 1.4f)],   // Funny
        [4295] = [(Mood.Stars, 2f)],   // Futuristic
        [16250] = [(Mood.Confetti, 3f)],   // Gambling
        [7038] = [(Mood.Confetti, 5f)],   // Golf
        [3952] = [(Mood.Fog, 2.6f)],   // Gothic
        [4364] = [(Mood.Dust, 2f)],   // Grand Strategy
        [5765] = [(Mood.Dust, 2f)],   // Gun Customization
        [1646] = [(Mood.Embers, 1.6f), (Mood.Snow, 1.2f)],   // Hack and Slash
        [5502] = [(Mood.Rain, 2.2f)],   // Hacking
        [1680] = [(Mood.Rain, 3f), (Mood.Dust, 1f)],   // Heist
        [620519] = [(Mood.Dust, 1f)],   // Hero Shooter
        [3987] = [(Mood.Dust, 3f)],   // Historical
        [324176] = [(Mood.Snow, 8f)],   // Hockey
        [1667] = [(Mood.Fog, 3.4f)],   // Horror
        [6041] = [(Mood.Fireflies, 2f)],   // Horses
        [9564] = [(Mood.Fireflies, 4f)],   // Hunting
        [8369] = [(Mood.Rain, 2.6f)],   // Investigation
        [35079] = [(Mood.Dust, 2f)],   // Job Simulator
        [4434] = [(Mood.Fireflies, 1.6f)],   // JRPG
        [10235] = [(Mood.Fireflies, 1.4f)],   // Life Sim
        [7432] = [(Mood.Fog, 4f)],   // Lovecraftian
        [4057] = [(Mood.Fireflies, 2.6f), (Mood.Snow, 1.2f)],   // Magic
        [12472] = [(Mood.Dust, 1f)],   // Management
        [6702] = [(Mood.Stars, 6f)],   // Mars
        [4821] = [(Mood.Stars, 3f)],   // Mechs
        [4172] = [(Mood.Embers, 2f), (Mood.Snow, 2f)],   // Medieval
        [10397] = [(Mood.Confetti, 1.2f)],   // Memes
        [1628] = [(Mood.Pixels, 1f)],   // Metroidvania
        [4168] = [(Mood.Dust, 3.2f)],   // Military
        [1754] = [(Mood.Fireflies, 1.2f)],   // MMORPG
        [1718] = [(Mood.Embers, 1.5f)],   // MOBA
        [15868] = [(Mood.Speed, 7f)],   // Motocross
        [198913] = [(Mood.Speed, 6f)],   // Motorbike
        [1621] = [(Mood.Confetti, 3f)],   // Music
        [5716] = [(Mood.Rain, 2f), (Mood.Fog, 1f)],   // Mystery
        [16094] = [(Mood.Fireflies, 2.4f)],   // Mythology
        [30358] = [(Mood.Fireflies, 3.4f)],   // Nature
        [6910] = [(Mood.Bubbles, 4f)],   // Naval
        [4994] = [(Mood.Bubbles, 4f)],   // Naval Combat
        [6052] = [(Mood.Rain, 6f)],   // Noir
        [7622] = [(Mood.Speed, 4f)],   // Offroad
        [3916] = [(Mood.Pixels, 1.4f)],   // Old School
        [1100689] = [(Mood.Fireflies, 1.6f)],   // Open World Survival Craft
        [1100686] = [(Mood.Ash, 2.5f)],   // Outbreak Sim
        [4036] = [(Mood.Dust, 1.5f)],   // Parkour
        [7108] = [(Mood.Confetti, 4f)],   // Party
        [7178] = [(Mood.Confetti, 4f)],   // Party Game
        [1681] = [(Mood.Bubbles, 4f)],   // Pirates
        [3964] = [(Mood.Pixels, 5f)],   // Pixel Graphics
        [3835] = [(Mood.Ash, 4.2f)],   // Post-apocalyptic
        [5432] = [(Mood.Pixels, 3f)],   // Programming
        [1721] = [(Mood.Fog, 3.6f)],   // Psychological Horror
        [699] = [(Mood.Speed, 7f)],   // Racing
        [3813] = [(Mood.Dust, 1.5f)],   // Real Time Tactics
        [4175] = [(Mood.Dust, 1.2f)],   // Realistic
        [1654] = [(Mood.Fireflies, 2f)],   // Relaxing
        [4004] = [(Mood.Pixels, 2f)],   // Retro
        [1752] = [(Mood.Confetti, 4f)],   // Rhythm
        [5752] = [(Mood.Stars, 1.6f)],   // Robots
        [6948] = [(Mood.Embers, 2f)],   // Rome
        [1676] = [(Mood.Dust, 1.2f)],   // RTS
        [8666] = [(Mood.Speed, 3f)],   // Runner
        [13577] = [(Mood.Bubbles, 4f)],   // Sailing
        [3942] = [(Mood.Stars, 2.8f)],   // Sci-fi
        [4255] = [(Mood.Pixels, 1.6f)],   // Shoot 'Em Up
        [599] = [(Mood.Dust, 0.8f)],   // Simulation
        [1753] = [(Mood.Confetti, 5f)],   // Skateboarding
        [7309] = [(Mood.Snow, 9f)],   // Skiing
        [7423] = [(Mood.Dust, 2.6f)],   // Sniper
        [9803] = [(Mood.Snow, 9f)],   // Snow
        [28444] = [(Mood.Snow, 9f)],   // Snowboarding
        [745697] = [(Mood.Rain, 1.5f)],   // Social Deduction
        [29482] = [(Mood.Embers, 3f), (Mood.Snow, 2.4f)],   // Souls-like
        [1755] = [(Mood.Stars, 6f)],   // Space
        [16598] = [(Mood.Stars, 7f)],   // Space Sim
        [701] = [(Mood.Confetti, 5f)],   // Sports
        [1687] = [(Mood.Rain, 1.6f)],   // Stealth
        [1777] = [(Mood.Embers, 3f)],   // Steampunk
        [19780] = [(Mood.Bubbles, 9f)],   // Submarine
        [1671] = [(Mood.Rain, 1.5f)],   // Superhero
        [10808] = [(Mood.Fog, 2.6f)],   // Supernatural
        [1662] = [(Mood.Ash, 1f)],   // Survival
        [3978] = [(Mood.Ash, 1f), (Mood.Fog, 3f)],   // Survival Horror
        [4608] = [(Mood.Embers, 1.8f), (Mood.Snow, 1.4f)],   // Swordplay
        [1708] = [(Mood.Dust, 1.8f)],   // Tactical
        [13276] = [(Mood.Embers, 2f), (Mood.Dust, 3.4f)],   // Tanks
        [5711] = [(Mood.Dust, 0.8f)],   // Team-Based
        [5914] = [(Mood.Confetti, 7f)],   // Tennis
        [4064] = [(Mood.Rain, 2f), (Mood.Fog, 1f)],   // Thriller
        [10679] = [(Mood.Stars, 2f)],   // Time Travel
        [1616] = [(Mood.Speed, 3f)],   // Trains
        [10437] = [(Mood.Confetti, 4f)],   // Trivia
        [9157] = [(Mood.Bubbles, 9f)],   // Underwater
        [12686] = [(Mood.Fog, 3.4f)],   // Vampires
        [11104] = [(Mood.Embers, 4f)],   // Vehicular Combat
        [11634] = [(Mood.Embers, 3f), (Mood.Snow, 2f)],   // Vikings
        [1732] = [(Mood.Pixels, 4.5f)],   // Voxel
        [5900] = [(Mood.Fog, 1f)],   // Walking Simulator
        [1678] = [(Mood.Embers, 2f), (Mood.Ash, 1.6f)],   // War
        [1647] = [(Mood.Dust, 8f)],   // Western
        [552282] = [(Mood.Fireflies, 2f)],   // Wholesome
        [20486] = [(Mood.Snow, 2f)],   // Wolves
        [5382] = [(Mood.Embers, 2.5f), (Mood.Ash, 2.5f)],   // World War I
        [4150] = [(Mood.Embers, 2.5f), (Mood.Ash, 2f)],   // World War II
        [47827] = [(Mood.Confetti, 6f)],   // Wrestling
        [1659] = [(Mood.Ash, 3.4f)],   // Zombies
    };

    /// <summary>Ambiance du jeu. À appeler hors du fil d'interface : lit les fiches de Steam la première fois.</summary>
    public static Mood Of(string steamAppId, BitmapSource image)
    {
        try { return Choose(TagsOf(steamAppId), Look(image)); }
        catch (Exception e) { Log.Error("Ambiance du jeu", e); return Mood.None; }
    }

    /// <summary>Étiquettes du jeu, de la plus votée à la moins votée.</summary>
    internal static IReadOnlyList<int> TagsOf(string steamAppId)
    {
        if (!uint.TryParse(steamAppId, out uint id) || id == 0) return [];
        string steam = SteamScanner.FindSteamPath(App.Settings.SteamPath) ?? "";
        return steam.Length > 0 && SteamAppInfo.Read(steam).TryGetValue(id, out var sheet) ? sheet.Tags : [];
    }

    internal static Mood Choose(IReadOnlyList<int> tags, Palette? colors) =>
        Score(tags, colors).OrderByDescending(x => x.Value).ThenBy(x => x.Key).Select(x => x.Value > 0 ? x.Key : Mood.None).FirstOrDefault();

    internal static Dictionary<Mood, double> Score(IReadOnlyList<int> tags, Palette? colors)
    {
        var score = Enum.GetValues<Mood>().Where(m => m != Mood.None).ToDictionary(m => m, _ => 0.0);
        for (int i = 0; i < tags.Count; i++)
            if (Tags.TryGetValue(tags[i], out var list))
                foreach (var (mood, weight) in list) score[mood] += weight / (1 + i * .12);   // les premières étiquettes décrivent le mieux le jeu
        if (colors is { } c)
        {
            // L'image départage : un même « Médiéval » donne des braises sur une image rouge, de la neige sur une image glacée.
            score[Mood.Embers] *= Math.Clamp(1 + .9 * (c.Warm - c.Cold) - .5 * Math.Max(0, c.Chill), .45, 1.5);
            score[Mood.Snow] *= Math.Clamp(.75 + 1.1 * (c.Cold + c.White - c.Warm) + .5 * c.Chill, .2, 1.7);
            score[Mood.Embers] += 3.4 * c.Warm + 1.2 * c.Warm * c.Dark;
            score[Mood.Fireflies] += 4 * c.Green;
            score[Mood.Snow] += 2.6 * c.Cold * c.Light + 2.4 * c.White * (1 - c.Warm);
            score[Mood.Rain] += 1.4 * c.Cold * c.Dark;
            score[Mood.Stars] += 1.8 * c.Cold * c.Dark;
            score[Mood.Fog] += .8 * c.Dark * (1 - c.Warm);
        }
        score[Mood.Dust] += 1;   // rien de marquant : de simples poussières dans la lumière
        return score;
    }

    /// <summary>Couleurs de l'image, relevées sur une copie de 64 points de large.</summary>
    internal static Palette Look(BitmapSource image)
    {
        double scale = 64.0 / image.PixelWidth;
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(scale, scale)), PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        if (w < 1 || h < 1) return default;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        double red = 0, blue = 0, warm = 0, green = 0, cold = 0, white = 0, dark = 0, light = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), span = max - min;
            red += r;
            blue += b;
            light += .299 * r + .587 * g + .114 * b;
            if (max < .22) { dark++; continue; }
            double saturation = span / max;
            if (saturation < .18) { if (max > .7) white++; continue; }
            double hue = max == r ? 60 * (((g - b) / span + 6) % 6) : max == g ? 60 * ((b - r) / span + 2) : 60 * ((r - g) / span + 4);
            double strength = Math.Min(1, saturation * 1.4);
            if (hue is < 42 or > 335) warm += strength;
            else if (hue is > 72 and < 165) green += strength;
            else if (hue is >= 165 and < 265) cold += strength;
        }
        double all = w * h;
        return new(warm / all, green / all, cold / all, white / all, dark / all, light / all, light < .001 * all ? 0 : Math.Clamp((blue - red) / light * 2, -1, 1));
    }
}
