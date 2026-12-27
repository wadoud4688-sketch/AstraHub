using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AstraHub.Controls;
using AstraHub.Models;
using AstraHub.Views;

internal static class GraphicsChecks
{
    internal static void Verify()
    {
        var temp = Directory.CreateTempSubdirectory("astra-images-");
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(360, 540, 96, 96,
                PixelFormats.Bgra32, null, new byte[360 * 540 * 4], 360 * 4)));
            var file = Path.Combine(temp.FullName, "cover.png");
            using (var stream = File.Create(file)) encoder.Save(stream);
            CheckLocalCoverScan(temp.FullName, file);
            var converter = new CoverConverter();
            BitmapSource Read(string path, string size) =>
                converter.Convert(path, typeof(ImageSource), size, CultureInfo.InvariantCulture) as BitmapSource
                ?? throw new InvalidDataException("Jaquette non décodée");
            var small = Read(file, "small");
            var large = Read(file, "");
            if (Environment.GetEnvironmentVariable("ASTRA_BENCH_COVERS") == "1")
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 10000; i++)
                        if (!ReferenceEquals(large, CoverArt.Thumbnail(file, 360))) throw new InvalidOperationException();
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                    Console.WriteLine($"Cache 10000 lectures : {bytes} octets, {watch.Elapsed.TotalMilliseconds:F2} ms");
                }
            }
            if (CoverConverter.CardWidth(1) != 240 || CoverConverter.CardWidth(1.5) != 240 ||
                CoverConverter.CardWidth(2) != 300 || CoverConverter.CardWidth(2.5) != 360)
                throw new InvalidOperationException("Taille de carte incorrecte selon la densité");
            var host = new Window { ShowActivated = false, ShowInTaskbar = false, Width = 180, Height = 270 };
            var app = Application.Current;
            var previous = app.MainWindow;
            try
            {
                app.MainWindow = host;
                host.Show();
                var card = Read(file, "card");
                if (card.PixelWidth != CoverConverter.CardWidth(VisualTreeHelper.GetDpi(host).DpiScaleX) ||
                    !ReferenceEquals(card, Read(file, "card")))
                    throw new InvalidOperationException("Décodage ou partage des cartes incorrect");
                CheckRecentCover(host, file, card);
            }
            finally
            {
                app.MainWindow = previous;
                host.Close();
            }
            if (small.PixelWidth != 96 || large.PixelWidth != 360 || !small.IsFrozen ||
                !ReferenceEquals(small, Read(file, "small")) || !ReferenceEquals(large, Read(file, "")))
                throw new InvalidOperationException("Dimensions ou cache incorrects");
            if (CoverArt.Load(file, 360)?.PixelHeight != 360)
                throw new InvalidOperationException("Confusion entre hauteur et largeur");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-1));
            if (ReferenceEquals(small, Read(file, "small"))) throw new InvalidOperationException("Image périmée");
            string removed = Path.Combine(temp.FullName, "removed.png");
            File.Copy(file, removed);
            Read(removed, "small");
            File.Delete(removed);
            if (CoverArt.Thumbnail(removed, 96) != null) throw new InvalidOperationException("Image supprimée encore servie");
            for (int i = 0; i < 80; i++)
            {
                string copy = Path.Combine(temp.FullName, i + ".png");
                File.Copy(file, copy);
                Read(copy, "");
                if (CoverArt.CacheBytes > CoverArt.LoadedBudget) throw new InvalidOperationException("Cache hors budget");
            }
            Console.WriteLine($"Jaquettes testées : {small.PixelWidth}×{small.PixelHeight}, {large.PixelWidth}×{large.PixelHeight}. Cache estimé après 80 copies : {CoverArt.CacheBytes / 1048576d:F1} Mio");
            BitmapSource CopyAt(int index) => Read(Path.Combine(temp.FullName, index + ".png"), "");
            var last = CopyAt(79);
            if (CoverArt.CacheBytes <= CoverArt.BackgroundBudget) throw new InvalidOperationException("Cache insuffisamment rempli");
            CoverArt.SetBackground(true);
            try
            {
                if (CoverArt.CacheBytes > CoverArt.BackgroundBudget || !ReferenceEquals(last, CopyAt(79)))
                    throw new InvalidOperationException("Réduction du cache incorrecte");
                for (int i = 0; i < 30; i++) CopyAt(i);
                if (CoverArt.CacheBytes > CoverArt.BackgroundBudget) throw new InvalidOperationException("Dépassement en arrière-plan");
                Console.WriteLine($"Cache en arrière-plan : {CoverArt.CacheBytes / 1048576d:F1} Mio");
                CoverArt.ReleaseBackgroundCache();
                if (CoverArt.CacheBytes != 0) throw new InvalidOperationException("Cache de veille encore occupé");
            }
            finally { CoverArt.SetBackground(false); }
            for (int i = 30; i < 60; i++) CopyAt(i);
            CoverArt.ReleaseBackgroundCache();
            if (CoverArt.CacheBytes <= CoverArt.BackgroundBudget) throw new InvalidOperationException("Budget non rétabli");
        }
        finally { temp.Delete(true); }

        if (!TiltCover.FrameDue(.0034, 280) || TiltCover.FrameDue(.0005, 280) ||
            TiltCover.FrameDue(.004, 60) || !TiltCover.FrameDue(1d / 60, 60))
            throw new InvalidOperationException("Cadence des jaquettes incorrecte");
        var cover = new TiltCover { Idle = true };
        var window = new Window { Content = cover, Width = 180, Height = 270, ShowActivated = false };
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (!cover.IsAnimating) throw new InvalidOperationException("Animation absente");
            if (Environment.GetEnvironmentVariable("ASTRA_BENCH_COVERS") == "1")
            {
                window.Topmost = true;
                try
                {
                    var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);
                    cover.MaxRate = CouchWindow.Rate(AstraHub.Core.Screens.CurrentHz(screen.DeviceName));
                    Console.WriteLine($"Cadence de la vitrine : {cover.MaxRate} Hz");
                    SampleFrames(cover);
                    SampleFrames(cover);
                }
                finally { window.Topmost = false; }
            }
            cover.Shine(0.35);
            if (!cover.HasShineClock) throw new InvalidOperationException("Reflet absent");
            TiltCover.Paused = true;
            cover.Shine(0);
            if (cover.HasShineClock) throw new InvalidOperationException("Reflet pendant la pause");
            if (cover.IsAnimating) throw new InvalidOperationException("Animation pendant la pause");
            TiltCover.Paused = false;
            if (!cover.IsAnimating) throw new InvalidOperationException("Reprise impossible");
            cover.Shine(0);
            cover.Visibility = Visibility.Collapsed;
            cover.Shine(0);
            if (cover.HasShineClock) throw new InvalidOperationException("Reflet invisible");
            if (cover.IsAnimating) throw new InvalidOperationException("Animation invisible");
            if (Environment.GetEnvironmentVariable("ASTRA_BENCH_COVERS") == "1")
                SampleFrames(cover);
            CheckGamePage(window);
            CheckHoverAfterReload(window);
            CheckReleasedViews(window);
            CheckPageTransitions(window);
            Console.WriteLine("Animation 3D : démarrage, pause, reprise et masquage validés");
        }
        finally { window.Close(); TiltCover.Paused = false; }
    }

    private static void SampleFrames(TiltCover cover)
    {
        var gaps = new System.Collections.Generic.List<double>();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => frame.Continue = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double last = 0;
        void Record(object? sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalMilliseconds;
            if (last > 0) gaps.Add(now - last);
            last = now;
        }
        cover.Shine(0);
        CompositionTarget.Rendering += Record;
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); CompositionTarget.Rendering -= Record; }
        gaps.Sort();
        if (gaps.Count > 0)
            Console.WriteLine($"WPF vitrine {cover.Visibility} : {gaps.Count} intervalles, médiane {gaps[gaps.Count / 2]:F2} ms, p95 {gaps[(int)(gaps.Count * .95)]:F2} ms");
    }

    private static void CheckLocalCoverScan(string folder, string file)
    {
        var cache = Directory.CreateDirectory(Path.Combine(folder, "appcache", "librarycache", "42"));
        string path = Path.Combine(cache.FullName, "library_600x900.png");
        File.Copy(file, path);
        var game = new Game { Id = "steam_42", SteamAppId = "42", Source = GameSource.Steam };
        var library = new AstraHub.Services.LibraryService();
        library.LoadGames([game]);
        bool Scan() => library.ResolveCoversAsync(folder, false).GetAwaiter().GetResult();
        if (!Scan() || game.CoverPath != path || Scan())
            throw new InvalidOperationException("Jaquette locale oubliée ou seconde écriture inutile");
    }

    private static void CheckRecentCover(Window window, string file, BitmapSource card)
    {
        var template = new DashboardView().RecentList.ItemTemplate;
        var button = (Button)template.LoadContent();
        button.IsHitTestVisible = false; // Seuls les survols simulés doivent déclencher la création.
        var game = new Game { Id = "recent", Name = "Test", CoverPath = file };
        button.DataContext = game;
        window.Content = button;
        void Flush() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Flush();
        var slot = (Border)button.Template.FindName("CoverSlot", button);
        if (slot.Child != null || slot.Background is not ImageBrush image || image.ImageSource != card)
            throw new InvalidOperationException("Jaquette initiale absente ou scène 3D prématurée");
        void Hover() => button.RaiseEvent(new System.Windows.Input.MouseEventArgs(
            System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
        // La mise en avant (DashboardView.Feature) retrouve ces éléments par leur nom : un oubli ne se verrait qu'en survolant.
        if (new[] { "Root", "Grow", "Halo", "Progress", "Percent" }.Any(n => button.Template.FindName(n, button) is not FrameworkElement))
            throw new InvalidOperationException("Jaquette de l'accueil : un élément animé a disparu du modèle");
        game.CoverIsIcon = true;
        Flush();
        Hover();
        if (slot.Child != null) throw new InvalidOperationException("Scène 3D pour une icône");
        game.CoverIsIcon = false;
        Flush();
        Hover();
        Flush();
        if (slot.Child is not TiltCover { Relief: true } cover || cover.Source != card || cover.HoverTarget != button || button.ToolTip != null)
            throw new InvalidOperationException("Premier survol sans jaquette 3D");
        Hover();
        game.CoverPath = "";
        Flush();
        if (slot.Child != cover || cover.Source != null) throw new InvalidOperationException("Jaquette périmée ou recréée");
        game.CoverPath = file;
        Flush();
        if (cover.Source != card) throw new InvalidOperationException("Jaquette non actualisée");
        window.Content = null;
        Flush();
        Console.WriteLine("Jeux récents, image initiale, icône, premier survol et remplacement vérifiés");
    }

    private static void CheckPageTransitions(Window window)
    {
        int subscriptions = 0;
        var retained = new Border();
        retained.BindVisible<Action>(_ => subscriptions++, _ => subscriptions--, () => { });
        window.Content = retained;
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        for (int i = 0; i < 5; i++)
        {
            if (subscriptions != 1) throw new InvalidOperationException("Abonnement actif en double ou absent");
            retained.Visibility = Visibility.Collapsed;
            if (subscriptions != 0) throw new InvalidOperationException("Abonnement sur une page masquée");
            retained.Visibility = Visibility.Visible;
        }
        window.Content = null;
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        if (subscriptions != 0) throw new InvalidOperationException("Abonnement après retrait");
        var shift = new TranslateTransform();
        var host = new System.Windows.Controls.ContentControl { RenderTransform = shift };
        var tab = new RadioButton { IsChecked = true, Content = "Jeux", Style = (Style)window.FindResource("Chip") };
        var button = new Button { Content = "Jouer", Style = (Style)window.FindResource("PrimaryButton") };
        var offset = new TranslateTransform();
        var tabs = new System.Windows.Controls.ContentControl { RenderTransform = offset };
        window.Content = new StackPanel { Children = { tab, button, host, tabs } };
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        foreach (Control control in new Control[] { tab, button })
        {
            if (control.Template.FindName("Feedback", control) != null ||
                control.Template.FindName("Depth", control) is not GlassDepth { IsHitTestVisible: false } ||
                control.FocusVisualStyle != window.FindResource("GlassKeyboardFocus"))
                throw new InvalidOperationException("Ancien trait, relief bloquant ou focus clavier absent");
        }
        PageTransition.Press(tab);
        if (tab.HasAnimatedProperties) throw new InvalidOperationException("Animation sur la page active");
        tab.IsChecked = false;
        PageTransition.Press(tab);
        PageTransition.Press(tab);
        bool pressed = tab.HasAnimatedProperties;
        var marker = new TranslateTransform();
        PageTransition.MoveMarker(tab, marker, 108, false);
        if (marker.Y != 108) throw new InvalidOperationException("Repère initial");
        PageTransition.MoveMarker(tab, marker, 216, true);
        PageTransition.MoveMarker(tab, marker, 54, true);
        for (int i = 0; i < 5; i++)
        {
            host.Content = $"Page {i}";
            PageTransition.Play(host, shift);
            tabs.Content = $"Onglet {i}";
            PageTransition.Play(tabs, offset, i % 2 == 0 ? 1 : -1);
        }
        bool cached = host.CacheMode != null;
        bool interrupted = false;
        var frame = new DispatcherFrame();
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        poll.Tick += (_, _) =>
        {
            if (!interrupted && offset.X > 0 && timeout.ElapsedMilliseconds < 140)
            {
                interrupted = true;
                double before = offset.X, opacity = tabs.Opacity;
                PageTransition.Play(tabs, offset, -1);
                if (Math.Abs(offset.X - before) > .01 || Math.Abs(tabs.Opacity - opacity) > .01)
                    throw new InvalidOperationException("Saut lors de l’inversion");
            }
            if (interrupted && offset.X < -.01)
                throw new InvalidOperationException("Dépassement du point de repos");
            if (timeout.ElapsedMilliseconds > 3000 ||
                (host.CacheMode == null && host.Opacity == 1 && shift.Y == 0 && tab.Opacity == 1 &&
                 tabs.CacheMode == null && tabs.Opacity == 1 && offset.X == 0 && marker.Y == 54)) frame.Continue = false;
        };
        poll.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { poll.Stop(); }
        if (tabs.CacheMode != null || tabs.Opacity != 1 || offset.X != 0 || !Equals(tabs.Content, "Onglet 4"))
            throw new InvalidOperationException("Transition horizontale interrompue ou cache conservé");
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        if (marker.Y != 54) throw new InvalidOperationException("Repère du menu mal aligné");
        if (host.CacheMode != null || host.Opacity != 1 || shift.Y != 0 || !Equals(host.Content, "Page 4"))
            throw new InvalidOperationException("Transition interrompue ou cache conservé");
        if (tab.Opacity != 1 || tab.IsChecked != false || (cached && !SystemParameters.HighContrast && !pressed))
            throw new InvalidOperationException("Retour visuel de navigation incorrect");
        Console.WriteLine($"Navigation rapide vérifiée, cache temporaire utilisé = {cached}, appui animé = {pressed}, inversion = {interrupted}");
    }

    private static void CheckHoverAfterReload(Window window)
    {
        var first = new System.Windows.Controls.Border();
        var second = new System.Windows.Controls.Border();
        var cover = new TiltCover { HoverTarget = first };
        void Move(UIElement target) => target.RaiseEvent(new System.Windows.Input.MouseEventArgs(
            System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseMoveEvent });
        void Show()
        {
            window.Content = cover;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        Show();
        cover.HoverTarget = second;
        Move(first);
        if (cover.IsAnimating) throw new InvalidOperationException("Ancienne cible encore active");
        Move(second);
        if (cover.IsAnimating != PopupMotion.Enabled) throw new InvalidOperationException("Nouvelle cible ou mode statique incorrect");
        window.Content = null;
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        if (cover.IsAnimating) throw new InvalidOperationException("Animation après retrait");
        Show();
        Move(second);
        if (cover.IsAnimating != PopupMotion.Enabled) throw new InvalidOperationException("Survol perdu au rechargement");
        window.Content = null;
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndClose(Window window, Game? game)
    {
        FrameworkElement view = game != null
            ? new GameView(game, () => { })
            : new TiltCover { Idle = true, HoverTarget = window };
        window.Content = view;
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        if (!view.IsLoaded) throw new InvalidOperationException("Vue non chargée");
        window.Content = null;
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        if (view.IsLoaded) throw new InvalidOperationException("Vue encore chargée");
        return new WeakReference(view);
    }

    private static void CheckReleasedViews(Window window)
    {
        // Le jeu et la cible du survol restent en vie pendant le remplacement des vues.
        var game = new Game { Id = "emu_memory", Name = "Test", Source = GameSource.Manuel };
        var pages = new WeakReference[20];
        var covers = new WeakReference[20];
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i] = OpenAndClose(window, game);
            covers[i] = OpenAndClose(window, null);
        }
        for (int pass = 0; pass < 3; pass++)
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        int retainedPages = Array.FindAll(pages, p => p.IsAlive).Length;
        int retainedCovers = Array.FindAll(covers, p => p.IsAlive).Length;
        GC.KeepAlive(game);
        GC.KeepAlive(window);
        Console.WriteLine($"Après 20 cycles, fiches retenues : {retainedPages}, jaquettes retenues : {retainedCovers}");
        if (retainedPages != 0 || retainedCovers != 0)
            throw new InvalidOperationException("Des vues fermées restent accessibles");
    }

    private static void CheckGamePage(Window window)
    {
        void Flush() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var game = new Game { Id = "emu_check", Name = "Test", Source = GameSource.Manuel };
        var view = new GameView(game, () => { });
        for (int i = 0; i < 5; i++)
        {
            window.Content = view;
            Flush();
            if (view.ShowsRunning) throw new InvalidOperationException("État périmé après réouverture");
            game.IsRunning = true;
            Flush();
            if (!view.ShowsRunning) throw new InvalidOperationException("Fiche ouverte non actualisée");
            window.Content = null;
            Flush();
            game.IsRunning = false;
            Flush();
            if (!view.ShowsRunning) throw new InvalidOperationException("Fiche fermée encore abonnée");
        }
        Console.WriteLine("Fiche de jeu : cinq cycles d’abonnement et de retrait vérifiés");
    }
}
