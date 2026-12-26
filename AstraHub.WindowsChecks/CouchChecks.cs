using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Core;
using AstraHub.Services;
using AstraHub.Views;
using static AstraHub.Core.Com;

/// <summary>Mode canapé, hors écran, sans jeu réel et sans son : jaquettes cliquables, horloge de la PS2, sons des consoles.</summary>
internal static class CouchChecks
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    public static void Verify()
    {
        VerifyCovers();
        VerifyWide();
        VerifySharpArt();
        VerifyExits();
        VerifyScenes();
        VerifySounds();
        VerifyOpenings();
        VerifyTrophies();
        VerifyPadButton();
        VerifyPs2Resume();
    }

    /// <summary>Allumage de la PS2 et de la PS3 : rien sans les fichiers de l'utilisateur, et les tours de la PS2 suivent les règles de la console.</summary>
    private static void VerifyOpenings()
    {
        ConsoleFiles.BiosOverride = ConsoleFiles.FirmwareOverride = "";
        try
        {
            Ps2Opening.Forget();
            Ps3Opening.Forget();
            if (Ps2Opening.Load() != null || Ps3Opening.Load() != null) throw new InvalidOperationException("Allumage sans BIOS ni firmware");
        }
        finally { ConsoleFiles.BiosOverride = ConsoleFiles.FirmwareOverride = null; }

        var day = new DateTime(2026, 1, 1);
        if (Ps2History.Slots([]).Any(s => s.Launches > 0)) throw new InvalidOperationException("Tour sans partie");
        foreach (var (launches, towers) in new[] { (1, 1), (13, 1), (14, 2), (24, 3), (64, 6), (500, 6) })
        {
            var slot = Ps2History.Slots([("ps2:A", launches, day)]).Single(s => s.Launches > 0);
            if (int.PopCount(slot.Towers) != towers || slot.Launches != Math.Min(launches, 127)) throw new InvalidOperationException($"{launches} parties : {int.PopCount(slot.Towers)} tours au lieu de {towers}");
        }
        var many = Enumerable.Range(0, 30).Select(i => ($"ps2:{i}", 1, day.AddDays(i))).ToList();
        if (Ps2History.Slots(many).Count(s => s.Launches > 0) != 21 || !Ps2History.Slots(many).SequenceEqual(Ps2History.Slots(many))) throw new InvalidOperationException("Emplacements des tours");
        Console.WriteLine("Allumage PS2 et PS3 : rien sans leurs fichiers, tours conformes aux règles de la console.");
    }

    /// <summary>Reprise PS2 : la dernière partie entière de ce jeu, dans le dossier réglé dans PCSX2, passée avant « -- ».</summary>
    private static void VerifyPs2Resume()
    {
        string root = Path.Combine(Path.GetTempPath(), "astrahub-reprise-" + Environment.ProcessId), states = Path.Combine(root, "etats");
        void State(string name, int minutes, bool whole = true)
        {
            string file = Path.Combine(states, name);
            if (!whole) File.WriteAllText(file, "PK");
            else using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create))
                foreach (string entry in new[] { "PCSX2 Savestate Version.id", "PCSX2 Internal Structures.dat" }) zip.CreateEntry(entry);
            File.SetLastWriteTime(file, new DateTime(2026, 1, 1).AddMinutes(minutes));
        }
        try
        {
            Directory.CreateDirectory(states);
            Directory.CreateDirectory(Path.Combine(root, "inis"));
            string exe = Path.Combine(root, "pcsx2-qt.exe");
            File.WriteAllText(Path.Combine(root, "portable.ini"), "");
            File.WriteAllText(Path.Combine(root, "inis", "PCSX2.ini"), "[UI]\nSavestates = ailleurs\n[Folders]\nSavestates = etats\n");
            var emulator = new AstraHub.Models.Emulator { Family = "pcsx2", ExePath = exe, Args = EmulatorService.Pcsx2Args };
            if (Ps2Resume.Find(emulator, "ps2:SLES-00001") != null) throw new InvalidOperationException("Reprise sans partie enregistrée");
            State("SLES-00001 (0123ABCD).resume.p2s", 10);
            State("SLES-00001 (0123ABCD).01.p2s", 20);
            State("SLES-00001 (0123ABCD).02.p2s", 30, whole: false);
            State("SLES-00001 (0123ABCD).01.p2s.backup", 40);
            State("SLES-00002 (0123ABCD).resume.p2s", 50);
            var found = Ps2Resume.Find(emulator, "ps2:SLES-00001");
            if (Path.GetFileName(found?.Path) != "SLES-00001 (0123ABCD).01.p2s") throw new InvalidOperationException("Mauvaise partie à reprendre : " + found?.Path);
            if (Ps2Resume.Find(emulator, "ps2:un jeu sans numéro") != null) throw new InvalidOperationException("Reprise d'un jeu inconnu");
            string args = Ps2Resume.Args(EmulatorService.BuildArgs(emulator, @"D:\Jeux\Un jeu.iso"), found!.Path);
            if (args != $"-statefile \"{found.Path}\" -batch -fullscreen -- \"D:\\Jeux\\Un jeu.iso\"") throw new InvalidOperationException("Arguments de reprise : " + args);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        Console.WriteLine("Reprise PS2 : dernière partie entière du bon jeu, donnée à PCSX2.");
    }

    /// <summary>Bouton PS / Xbox : seul un appui court ouvre le mode canapé, et la manette n'est pas lue pendant une partie.</summary>
    private static void VerifyPadButton()
    {
        long since = -2;
        bool Step(bool down, long now) => PadHome.Short(ref since, down, now);
        // Manette allumée par ce bouton : ce premier appui est ignoré. Puis un appui court, et un appui long.
        if (Step(true, 0) || Step(false, 200) || Step(true, 1000) || !Step(false, 1150) || Step(false, 1200) || Step(true, 2000) || Step(true, 2800) || Step(false, 2000 + PadHome.HoldMs))
            throw new InvalidOperationException("Appuis du bouton de la manette");

        int presses = 0, reads = 0;
        bool? down = false;
        bool playing = false;
        using var pad = new PadHome(() => Interlocked.Increment(ref presses), () => playing) { Fake = () => { Interlocked.Increment(ref reads); return down; } };
        void Press(int expected, string what)
        {
            down = true;
            Thread.Sleep(200);
            down = false;
            Thread.Sleep(200);
            if (presses != expected) throw new InvalidOperationException($"{what} : {presses} ouverture(s) au lieu de {expected}");
        }
        pad.Set(true);
        Thread.Sleep(600);
        Press(1, "Appui court");
        playing = true;
        Thread.Sleep(200);
        int before = reads;
        Press(1, "Appui pendant une partie");
        if (reads != before) throw new InvalidOperationException("Manette lue pendant une partie");
        playing = false;
        Thread.Sleep(PadHome.PauseMs + 300);
        Press(2, "Appui après la partie");
        pad.Set(false);
        Thread.Sleep(100);
        before = reads;
        Press(2, "Réglage coupé");
        if (reads != before) throw new InvalidOperationException("Manette lue, réglage coupé");
        Console.WriteLine("Bouton PS / Xbox : appui court seulement, manette laissée au jeu pendant une partie.");
    }

    /// <summary>Trophées : lecture d'une liste inventée, puis son au déblocage quand le fichier est remplacé comme le fait RPCS3.</summary>
    private static void VerifyTrophies()
    {
        string root = Path.Combine(Path.GetTempPath(), "astrahub-trophees-" + Environment.ProcessId), home = Path.Combine(root, "dev_hdd0", "home"), set = Path.Combine(home, "00000001", "trophy", "NPWR00000_00"), state = Path.Combine(set, Ps3Trophies.StateFile);
        var when = new DateTime(2026, 6, 14, 22, 55, 7, DateTimeKind.Utc);
        byte[] State(params int[] earned)
        {
            var file = new byte[80 + 4 * 112];
            void Big(int at, long value, int size) { for (int i = 0; i < size; i++) file[at + i] = (byte)(value >> 8 * (size - 1 - i)); }
            Big(0, 0x818F54AD, 4); Big(8, 1, 4); Big(48, 6, 4); Big(52, 96, 4); Big(60, 4, 4); Big(64, 80, 8);
            for (int id = 0; id < 4; id++)
            {
                Big(80 + id * 112 + 16, id, 4);
                if (earned.Contains(id)) { Big(80 + id * 112 + 20, 1, 4); Big(80 + id * 112 + 32, when.Ticks / 10, 8); }
            }
            return file;
        }
        void Save(params int[] earned) { File.WriteAllBytes(state + ".tmp", State(earned)); File.Move(state + ".tmp", state, true); }
        try
        {
            Directory.CreateDirectory(set);
            File.WriteAllText(Path.Combine(set, "TROPCONF.SFM"), "signature<trophyconf><title-name>Jeu\n d'essai</title-name>" + string.Concat("PGSB".Select((g, i) => $"<trophy id=\"{i:000}\" hidden=\"{(i == 2 ? "yes" : "no")}\" ttype=\"{g}\"><name>Trophée {i}</name><detail>Détail</detail></trophy>")) + "</trophyconf>\0\0");
            Save(3);
            Ps3Trophies.HomesOverride = [home];
            var read = Ps3Trophies.All([]).Single();
            if (read is not { Title: "Jeu d'essai", Earned: 1 } || read.Last.ToUniversalTime() != when || !read.Trophies[2].Hidden || read.Trophies[0].Grade != 'P') throw new InvalidOperationException("Trophées mal lus");

            int rings = 0;
            void Expect(int count, string what)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < (Volatile.Read(ref rings) < count ? 5000 : 250)) Thread.Sleep(10);
                if (rings != count) throw new InvalidOperationException($"{what} : {rings} son(s) au lieu de {count}");
            }
            using var watcher = new TrophyWatcher { Ring = () => Interlocked.Increment(ref rings) };
            watcher.Start();
            Expect(0, "Trophées déjà obtenus");
            Save(3, 1);
            Expect(1, "Trophée débloqué");
            Save(3, 1);
            Expect(1, "Fichier réécrit sans changement");
            string own = Path.Combine(root, "sounds", "snd_trophy.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(own)!);
            File.WriteAllText(own, "");
            Save(3, 1, 2);
            Expect(1, "Son déjà joué par RPCS3");

            // Disque en miniature : descripteur au secteur 16, puis trois dossiers l'un dans l'autre.
            var iso = new byte[21 * 2048];
            iso[16 * 2048] = 1;
            "CD001"u8.CopyTo(iso.AsSpan(16 * 2048 + 1));
            void Entry(int at, int sector, string name)
            {
                iso[at] = (byte)(33 + name.Length + (name.Length % 2 == 0 ? 1 : 0));
                BitConverter.GetBytes(sector).CopyTo(iso, at + 2);
                BitConverter.GetBytes(2048).CopyTo(iso, at + 10);
                iso[at + 25] = 2;
                iso[at + 32] = (byte)name.Length;
                System.Text.Encoding.ASCII.GetBytes(name).CopyTo(iso, at + 33);
            }
            Entry(16 * 2048 + 156, 17, "\0");
            foreach (var (sector, name) in new[] { (17, "PS3_GAME"), (18, "TROPDIR"), (19, "NPWR00000_00") }) { Entry(sector * 2048, sector, "\0"); Entry(sector * 2048 + iso[sector * 2048], sector + 1, name); }
            string disc = Path.Combine(root, "jeu.iso");
            File.WriteAllBytes(disc, iso);
            if (!Ps3Trophies.IdsOf(disc).SequenceEqual(["NPWR00000_00"]) || Ps3Trophies.IdsOf(Path.Combine(root, "absent.iso")).Count != 0) throw new InvalidOperationException("Liste de trophées du disque introuvable");
        }
        finally { Ps3Trophies.HomesOverride = null; if (Directory.Exists(root)) Directory.Delete(root, true); }
        Console.WriteLine("Trophées PS3 : liste et dates lues, un son par déblocage, silence sinon.");
    }

    private static void VerifyCovers()
    {
        var type = typeof(CouchWindow);
        var cover = BitmapSource.Create(4, 6, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)255, 96).ToArray(), 16);
        cover.Freeze();
        string[] consoles = ["ps2", "ps3", "switch", "vita", "gc"];
        var games = new List<EmuGame>();
        foreach (string id in consoles)
            foreach (string name in new[] { "A", "B" })
            {
                var console = ConsoleCatalog.All.First(c => c.Id == id);
                var game = new EmuGame { Key = $"{id}:{name}", Console = console, Title = name, Query = new CoverQuery(console, name, null, "", $"{id}:{name}") };
                typeof(EmuGame).GetProperty("Cover")!.SetValue(game, cover);
                games.Add(game);
            }
        var couch = new CouchWindow();
        object? Call(string method, params object?[] args) => type.GetMethod(method, Any)!.Invoke(couch, args);
        type.GetField("_emu", Any)!.SetValue(couch, games);
        Call("BuildShelves");
        var shelves = (IList)type.GetField("_shelves", Any)!.GetValue(couch)!;
        // Rangées des menus de console, de la Switch, et de l'affichage habituel (console sans menu à elle).
        Canvas usual = (Canvas)couch.FindName("Strip"), home = (Canvas)couch.FindName("HomeStrip"), wide = (Canvas)couch.FindName("Reel");
        foreach (var row in new[] { usual, home, wide }) ((Panel)VisualTreeHelper.GetParent(row)).Children.Remove(row);
        // Hors d'une fenêtre, WPF tient tout pour invisible et aucun clic n'est recherché.
        var host = new Window { ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -30000, Top = -30000, Width = 1900, Height = 720, Content = new Grid { Children = { usual, home, wide } } };
        host.Show();
        int seen = 0;
        for (int shelf = 0; shelf < shelves.Count; shelf++)
        {
            if (shelves[shelf]!.GetType().GetProperty("Console")!.GetValue(shelves[shelf]) is not ConsoleDef console) continue;
            Call("GoTo", shelf, 0, true);
            Pump(console.Id == "gc" ? 700 : 350);   // le verre de l'affichage habituel s'allume en 0,35 s
            host.UpdateLayout();
            var strip = console.Id switch { "switch" => home, "gc" => wide, _ => usual };
            var covers = strip.Children.OfType<Grid>().Where(g => g.Tag != null).ToList();
            if (covers.Count != 2) throw new InvalidOperationException($"{console.Id} : {covers.Count} jaquettes au lieu de 2");
            foreach (var item in covers)
            {
                var hit = item.InputHitTest(new Point(item.Width / 2, item.Height / 2)) as DependencyObject;
                if (hit == null) throw new InvalidOperationException($"{console.Id} : la jaquette laisse passer les clics de souris");
            }
            if (strip == wide)
            {
                // Survol : le verre s'allume et la lumière suit la souris ; il s'éteint quand elle s'en va. La jaquette choisie reste allumée.
                double Lit(Grid of, string part) => (of.GetType().GetField(part, Any)!.GetValue(of) as UIElement)?.Opacity ?? 0;
                if (Lit(covers[0], "Glass") < .99) throw new InvalidOperationException("Jaquette choisie : son verre n'est pas allumé");
                foreach (var item in covers)
                {
                    Call("HoverAt", item, new Point(6, 6));
                    if (!Until(() => Lit(item, "Edge") >= .99 && Lit(item, "Glass") >= .54)) throw new InvalidOperationException("Jaquette survolée : sa lumière ne s'allume pas");
                    Call("LeaveCover");
                    if (!Until(() => Lit(item, "Edge") <= .01 && Lit(item, "Glass") is <= .01 or >= .99)) throw new InvalidOperationException("Jaquette quittée : sa lumière reste");
                }
            }
            seen++;
        }
        if (seen != consoles.Length) throw new InvalidOperationException($"{seen} rayons de consoles vérifiés au lieu de {consoles.Length}");
        host.Close();
        (type.GetField("_scene", Any)!.GetValue(couch) as IDisposable)?.Dispose();
        Console.WriteLine($"Mode canapé : jaquettes cliquables dans {seen} menus de console.");
    }

    /// <summary>Affichage habituel du mode canapé : durées, batterie de la manette, logos sombres éclaircis, place des images.</summary>
    private static void VerifyWide()
    {
        void Same<T>(string what, T got, T wanted) { if (!EqualityComparer<T>.Default.Equals(got, wanted)) throw new InvalidOperationException($"{what} : {got} au lieu de {wanted}"); }
        // Boîtes de toutes les largeurs : le même écart partout.
        var widths = new[] { .667, .607, .708, 1, .5, 0, .607 }.Select(a => CouchWindow.ReelBox(a).Width).ToArray();
        var places = CouchWindow.ReelPlaces(widths);
        for (int i = 1; i < places.Length; i++) Same($"Écart après la jaquette {i}", Math.Round(places[i] - places[i - 1] - widths[i - 1], 3), 16.4);
        Same("Boîte de Switch plus étroite", widths[1] is > 200 and < 210, true);
        Same("Jaquettes PC et PS2 de même largeur", widths[0] == widths[2], true);
        foreach (var (minutes, text) in new[] { (42.0, "42 min"), (59.6, "1 h"), (120, "2 h"), (1722, "28 h 42 min"), (605, "10 h 05 min") })
            Same("Durée", CouchWindow.LongTime(minutes).Replace('\u00A0', ' '), text);
        foreach (var (percent, bars) in new[] { (0, 1), (5, 1), (25, 1), (30, 2), (50, 2), (76, 3), (80, 4), (100, 4) })
            Same($"Barres à {percent} %", AstraHub.Controls.PadCharge.Bars(new PadPower("Manette", percent, 0, false, false)), bars);

        // Trois lettres de 40 points : noires seules, blanches cernées de noir, orange.
        const int w = 200, h = 60;
        byte[] Letters(byte[] fill, bool outlined)
        {
            var px = new byte[w * h * 4];
            for (int letter = 0; letter < 3; letter++)
                for (int y = 0; y < 52; y++)
                    for (int x = 0; x < 52; x++)
                    {
                        bool edge = x < 6 || y < 6 || x >= 46 || y >= 46;
                        if (edge && !outlined) continue;
                        (edge ? [10, 10, 10, 255] : fill).CopyTo(px, ((y + 4) * w + letter * 64 + x + 4) * 4);
                    }
            return px;
        }
        Same("Lettres noires éclaircies", LogoInk.Ink(Letters([8, 8, 8, 255], false), w, h) != null, true);
        Same("Lettres blanches cernées de noir laissées", LogoInk.Ink(Letters([250, 250, 250, 255], true), w, h) == null, true);
        Same("Lettres orange laissées", LogoInk.Ink(Letters([20, 120, 240, 255], false), w, h) == null, true);

        foreach (var (across, down) in new[] { (1920, 620), (600, 900), (3840, 1240) })
        {
            var image = BitmapSource.Create(across / 20, down / 20, 96, 96, PixelFormats.Gray8, null, new byte[across / 20 * (down / 20)], across / 20);
            foreach (var (sw, sh) in new[] { (2560.0, 1440.0), (3440, 1440), (1280, 800) })
                foreach (double focus in new[] { 0, .5, 1 })
                    foreach (bool sharp in new[] { true, false })
                    {
                        var at = CouchBackdrop.Place(new CouchArt(image, focus, sharp), sw, sh);
                        bool filled = at.X <= .01 && at.Right >= sw - .01 && at.Y <= .01 && at.Bottom >= (sharp ? sh * .69 : sh) - .01;
                        if (!filled) throw new InvalidOperationException($"Image de fond {across}×{down} sur {sw}×{sh} : un bord reste vide ({at})");
                    }
        }
        Console.WriteLine("Mode canapé : affichage habituel vérifié.");
    }

    /// <summary>Images fines de Steam : bonne adresse, une seule demande, l'image d'origine gardée quand Steam n'a pas mieux.</summary>
    private static void VerifySharpArt()
    {
        void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException("Images fines : " + what); }
        const string cache = @"C:\Steam\appcache\librarycache\", hash = "6399de67cce3cecadce7900e03f6e09ff910a235";
        Must(SharpArt.UrlOf(cache + @"1091500\" + hash + @"\library_capsule.jpg") == $"https://shared.steamstatic.com/store_item_assets/steam/apps/1091500/{hash}/library_capsule_2x.jpg", "adresse d'une jaquette récente");
        Must(SharpArt.UrlOf(cache + @"730\library_600x900.jpg") == "https://cdn.cloudflare.steamstatic.com/steam/apps/730/library_600x900_2x.jpg", "adresse d'une jaquette ancienne");
        Must(SharpArt.UrlOf(cache + @"730_library_hero.jpg") == "https://cdn.cloudflare.steamstatic.com/steam/apps/730/library_hero_2x.jpg", "adresse de l'ancien rangement");
        Must(SharpArt.UrlOf(cache + @"730\library_hero_blur.jpg") == null && SharpArt.UrlOf(@"C:\Images\logo.png") == null, "image étrangère à Steam");

        string root = Directory.CreateTempSubdirectory("astrahub-fines-").FullName;
        byte[] Png(int w, int h)
        {
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, new byte[w * h * 4], w * 4)) } };
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        string Local(string app)
        {
            string file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "librarycache", app)).FullName, "logo.png");
            File.WriteAllBytes(file, Png(30, 20));
            return file;
        }
        int asked = 0;
        (SharpArt.FolderOverride, SharpArt.FetchOverride) = (Path.Combine(root, "hd"), url => { asked++; return System.Threading.Tasks.Task.FromResult(url.Contains("/42/") ? Png(60, 40) : url.Contains("/43/") ? null : Png(30, 20)); });
        try
        {
            string good = Local("42"), missing = Local("43"), same = Local("44");
            Must(SharpArt.Best(good) == good, "image d'origine d'abord");
            Must(SharpArt.FetchAsync(good).Result && SharpArt.Best(good) != good && File.Exists(SharpArt.Best(good)), "image fine non gardée");
            Must(!SharpArt.FetchAsync(good).Result && asked == 1, "image demandée deux fois");
            Must(!SharpArt.FetchAsync(missing).Result && !SharpArt.FetchAsync(missing).Result && SharpArt.Best(missing) == missing && asked == 2, "image absente mal gérée");
            Must(!SharpArt.FetchAsync(same).Result && SharpArt.Best(same) == same, "image pas plus fine acceptée");
            Must(!SharpArt.FetchAsync(Path.Combine(root, "autre.png")).Result && asked == 3, "image inconnue demandée");
        }
        finally { (SharpArt.FolderOverride, SharpArt.FetchOverride) = (null, null); Directory.Delete(root, true); }
        Console.WriteLine("Mode canapé : images fines de Steam vérifiées.");
    }

    /// <summary>Menu du mode canapé : fermé, il rend aussitôt les boutons, s'estompe puis s'en va ; rouvert pendant ce temps, il reste.</summary>
    private static void VerifyExits()
    {
        var type = typeof(CouchWindow);
        var couch = new CouchWindow();
        object? Call(string method, params object?[] args) => type.GetMethod(method, Any)!.Invoke(couch, args);
        bool Listening() => (bool)type.GetProperty("MenuOpen", Any)!.GetValue(couch)!;
        void Open() => Call("OpenMenu", "Essai", "", null, new (string, string, Action)[] { ("", "Un choix", () => { }) });
        var menu = (Grid)couch.FindName("MenuLayer");
        ((Panel)VisualTreeHelper.GetParent(menu)).Children.Remove(menu);
        var host = new Window { ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -30000, Top = -30000, Width = 1200, Height = 675, Content = menu };
        host.Show();
        void Until(Func<bool> done, string failure)
        {
            for (int i = 0; i < 60 && !done(); i++) Pump(50);
            if (!done()) throw new InvalidOperationException("Menu du mode canapé : " + failure);
        }
        try
        {
            Open();
            Until(() => Listening() && menu.Opacity > 0.99, "il n'apparaît pas");
            Call("CloseMenu");
            if (Listening()) throw new InvalidOperationException("Menu du mode canapé : fermé, il retient encore les boutons");
            if (menu.Visibility != Visibility.Visible) throw new InvalidOperationException("Menu du mode canapé : il disparaît d'un coup");
            Until(() => menu.Visibility == Visibility.Collapsed, "il ne s'en va pas");
            Open();
            Until(() => menu.Opacity > 0.99, "il ne revient pas");
            Call("CloseMenu");
            Open();
            Pump(600);
            if (!Listening() || menu.Opacity < 0.99) throw new InvalidOperationException("Menu du mode canapé : rouvert pendant qu'il s'en allait, il est perdu");
            Call("Spare");
        }
        finally { host.Close(); (type.GetField("_scene", Any)!.GetValue(couch) as IDisposable)?.Dispose(); }
        Console.WriteLine("Mode canapé : le menu s'en va en douceur et rend aussitôt les boutons.");
    }

    /// <summary>Scènes de la PS2 et de la PS3, dessinées hors écran par le processeur graphique logiciel de Windows : une image lisible et vivante, sans BIOS ni firmware.</summary>
    private static unsafe void VerifyScenes()
    {
        ConsoleFiles.BiosOverride = ConsoleFiles.FirmwareOverride = "";
        int* levels = stackalloc int[] { 0xb000, 0xa100, 0xa000 };
        if (D3D11CreateDevice(IntPtr.Zero, 5 /*WARP*/, IntPtr.Zero, 0, levels, 3, 7, out var device, out _, out var context) < 0) { Console.WriteLine("Scènes des consoles non vérifiées : Direct3D absent."); return; }
        try
        {
            var known = new Dictionary<(int, string), IntPtr>();
            var asset = typeof(SceneWindow).GetMethod("Asset", BindingFlags.Static | BindingFlags.NonPublic)!;
            IntPtr Shader(int method, string name)
            {
                if (known.TryGetValue((method, name), out var shader)) return shader;
                var code = (byte[])asset.Invoke(null, [name])!;
                IntPtr made;
                fixed (byte* p = code) Check(((delegate* unmanaged<IntPtr, void*, nint, IntPtr, IntPtr*, int>)Method(device, method))(device, p, code.Length, IntPtr.Zero, &made));
                return known[(method, name)] = made;
            }
            // Heures où l'horloge change de forme : heure pleine, midi, minuit, fin d'heure ; mois et moments de la vague.
            DateTime[] moments = [new(2026, 1, 1, 0, 0, 0), new(2026, 8, 10, 15, 20, 30), new(2026, 12, 31, 23, 45, 20), new(2027, 2, 28, 12, 30, 15), new(2026, 6, 15, 19, 10, 10)];
            foreach (string scene in new[] { "ps2", "ps3" })
            {
                using Stage stage = scene == "ps2" ? new Ps2Stage(device, context, n => Shader(12, n), n => Shader(15, n)) : new Ps3Stage(device, context, n => Shader(12, n), n => Shader(15, n));
                foreach (var moment in moments)
                {
                    Ps2Stage.Override = Ps3Stage.Override = moment;
                    stage.Draw(320, 180, new(6, 6, 0, 0));
                    stage.Done();
                }
                stage.Draw(200, 200, new(9.6f, 9.6f, 0, -420));   // changement d'écran
                stage.Done();
            }
            int lost = ((delegate* unmanaged<IntPtr, int>)Method(device, 39))(device);   // GetDeviceRemovedReason
            if (lost < 0) throw new InvalidOperationException($"Scènes des consoles : la carte graphique a abandonné ({lost:x8})");
            foreach (var shader in known.Values) { var p = shader; Release(ref p); }
            Console.WriteLine($"Scènes PS2 et PS3 dessinées à {moments.Length} moments.");
        }
        finally
        {
            Ps2Stage.Override = Ps3Stage.Override = null;
            ConsoleFiles.BiosOverride = ConsoleFiles.FirmwareOverride = null;
            Release(ref context);
            Release(ref device);
        }
    }

    [System.Runtime.InteropServices.DllImport("d3d11.dll")] private static extern unsafe int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, int* levels, uint count, uint sdk, out IntPtr device, out int level, out IntPtr context);

    /// <summary>Sons de chaque console, puis ceux que l'utilisateur met à la place (fichiers de test, dans un dossier temporaire).</summary>
    private static unsafe void VerifySounds()
    {
        foreach (string console in new[] { "ps2", "ps3", "switch", "vita" })
            foreach (var kind in new[] { UiSounds.Kind.Move, UiSounds.Kind.Shelf, UiSounds.Kind.Select, UiSounds.Kind.Back, UiSounds.Kind.Launch })
            {
                var sound = ConsoleVoices.Make(console, kind) ?? throw new InvalidOperationException($"{console} : pas de son {kind}");
                int peak = sound.Max(v => Math.Abs((int)v));
                if (peak is < 2000 or > 16000 || Math.Abs((int)sound[^1]) > 60) throw new InvalidOperationException($"{console} {kind} : niveau {peak}, fin {sound[^1]}");
            }
        // Le déplacement s'entend à chaque jeu : il s'éteint net, sans écho.
        foreach (var kind in new[] { UiSounds.Kind.Move, UiSounds.Kind.Left })
        {
            var sound = CouchVoices.Render(kind);
            double Level(int from, int to) => Math.Sqrt(sound.Skip(from * 882 / 10).Take((to - from) * 882 / 10).Average(v => (double)v * v));
            if (sound.Length > CouchVoices.Rate * 2 * .25 || Level(150, 180) > Level(0, 40) / 12) throw new InvalidOperationException($"Mode canapé {kind} : le son traîne");
        }
        foreach (var kind in CouchVoices.Kinds)
        {
            var sound = CouchVoices.Render(kind);
            int peak = sound.Max(v => Math.Abs((int)v));
            if (peak is < 2000 or > 24000 || Math.Abs((int)sound[^1]) > 60 || Math.Abs((int)sound[0]) > 60) throw new InvalidOperationException($"Mode canapé {kind} : niveau {peak}, début {sound[0]}, fin {sound[^1]}");
        }
        if (!System.Runtime.InteropServices.NativeLibrary.TryLoad("mfreadwrite.dll", out _)) { Console.WriteLine("Sons des consoles vérifiés ; Media Foundation absent, fichiers personnels non vérifiés."); return; }
        string folder = Directory.CreateTempSubdirectory("astrahub-sons-").FullName;
        OwnSounds.FolderOverride = folder;
        try
        {
            OwnSounds.Prepare();
            if (!File.Exists(Path.Combine(folder, "LISEZ-MOI.txt")) || !Directory.Exists(Path.Combine(folder, "PS Vita"))) throw new InvalidOperationException("Dossier des sons incomplet");
            string before = OwnSounds.Stamp("switch");
            if (OwnSounds.Load("switch", UiSounds.Kind.Move) != null || OwnSounds.LoadMusic("switch") != null) throw new InvalidOperationException("Son personnel inventé");
            Wav(Path.Combine(folder, "Switch", "deplacement.wav"), 48000, 0.25, 1000);
            Wav(Path.Combine(folder, "Switch", "musique.wav"), 22050, 2, 440);
            File.WriteAllText(Path.Combine(folder, "Switch", "retour.mp3"), "pas un son");
            if (OwnSounds.Stamp("switch") == before) throw new InvalidOperationException("Nouveau son non remarqué");
            using var clip = OwnSounds.Load("switch", UiSounds.Kind.Move)!;
            var own = new short[clip.Frames];
            for (int i = 0; i < own.Length; i++) own[i] = clip.Samples[2 * i];   // canal gauche
            int turns = 0;
            for (int i = 1; i < own.Length; i++) if (own[i - 1] < 0 && own[i] >= 0) turns++;
            if (Math.Abs(own.Length - OwnSounds.Rate / 4) > 60 || Math.Abs(turns - 250) > 3) throw new InvalidOperationException($"Son personnel déformé : {own.Length} échantillons, {turns} périodes");
            if (OwnSounds.Load("switch", UiSounds.Kind.Back) != null) throw new InvalidOperationException("Fichier illisible accepté");
            using var music = OwnSounds.LoadMusic("switch")!;
            int loud = 0;
            for (int i = 0; i < music.Frames * 2; i++) loud = Math.Max(loud, Math.Abs((int)music.Data[i]));
            if (Math.Abs(music.Frames - OwnSounds.Rate * 2) > 60 || loud > 10000) throw new InvalidOperationException($"Musique personnelle : {music.Frames} échantillons, niveau {loud}");
        }
        finally
        {
            OwnSounds.FolderOverride = null;
            Directory.Delete(folder, true);
        }
        Console.WriteLine("Sons des consoles : 20 sons et fichiers personnels vérifiés.");

        static void Wav(string file, int rate, double seconds, double hz)
        {
            int frames = (int)(rate * seconds);
            using var w = new BinaryWriter(File.Create(file));
            w.Write("RIFF"u8); w.Write(36 + frames * 4); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
            w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(frames * 4);
            for (int i = 0; i < frames; i++) { short v = (short)(28000 * Math.Sin(2 * Math.PI * hz * i / rate)); w.Write(v); w.Write(v); }
        }
    }

    /// <summary>Laisse finir une animation : 2,5 s au plus, car un PC occupé peut en retarder la dernière image.</summary>
    private static bool Until(Func<bool> done)
    {
        for (int i = 0; i < 50; i++) { Pump(50); if (done()) return true; }
        return false;
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
