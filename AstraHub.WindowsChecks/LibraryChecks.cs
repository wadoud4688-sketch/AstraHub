using System;
using System.Collections.ObjectModel;
using System.Linq;
using AstraHub.Models;
using AstraHub.Services;
using AstraHub;
using AstraHub.Views;
using System.Windows;
using System.Windows.Threading;

internal static class LibraryChecks
{
    internal static void VerifyStartup()
    {
        var power = new PcOverview();
        if (power.PsuCombo.Items.Count != 0) throw new InvalidOperationException("Alimentation chargée avant ouverture");
        for (int i = 0; i < 3; i++)
            power.PowerSettingsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (power.PsuCombo.Items.Count != 16 || power.RatingCombo.Items.Count != 6 ||
            power.PsuCombo.SelectedIndex < 0 || power.RatingCombo.SelectedIndex < 0 ||
            power.PowerSettings.Visibility != Visibility.Visible || power.PriceBox.Text.Length == 0)
            throw new InvalidOperationException("Réglages d’alimentation incomplets ou dupliqués");

        var date = new DateTime(2026, 1, 1);
        Unfinished Title(string key, int minutes, DateTime? last = null) =>
            new(key, key, "", false, minutes, last, "", "", "");
        var (pending, marked) = UnfinishedGames.Split(
            [Title("a", 1), Title("b", 9), Title("c", 2, date), Title("d", 3, date), Title("e", 4)],
            new UnfinishedData { Finished = ["b"], Hidden = ["b", "d"] });
        if (!pending.Select(g => g.Key).SequenceEqual(["c", "e", "a"]) ||
            !marked.Select(g => (g.Key, g.Mark)).SequenceEqual([("d", "retiré"), ("b", "fini")]))
            throw new InvalidOperationException("Tri ou marquage des jeux à finir incorrect");
        var local = new Game { Id = "a", LastPlayed = date };
        var renamed = new Game { Id = "old" };
        if (renamed.JournalKey != "pc:old") throw new InvalidOperationException("Clé PC initiale incorrecte");
        renamed.Id = "new";
        if (renamed.JournalKey != "pc:new" || !ReferenceEquals(renamed.JournalKey, renamed.JournalKey))
            throw new InvalidOperationException("Clé PC périmée ou recréée");
        _ = PlayedText.Stats(local);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) _ = PlayedText.Stats(local);
        if (GC.GetAllocatedBytesForCurrentThread() - start > 1024)
            throw new InvalidOperationException("Allocations répétées du tri de la bibliothèque");
        var steam = new Game { Id = "b", SteamAppId = "42" };
        var hidden = new Game { Id = "c", Hidden = true, LastPlayed = date.AddDays(9) };
        var games = new[] { local, steam, hidden };
        var log = new[] { new PlaySession { Key = "pc:a", Start = date.AddDays(2) } };
        if (TrayService.LastVisibleGame(games, log, _ => date.AddDays(1)) != local ||
            TrayService.LastVisibleGame(games, log, _ => date.AddDays(3)) != steam ||
            TrayService.LastVisibleGame(games, [], _ => date) != local ||
            TrayService.LastVisibleGame([hidden, steam], [], _ => null) != null)
            throw new InvalidOperationException("Jeu proposé par Reprendre incorrect");
        Console.WriteLine("Accueil et commande Reprendre vérifiés");
    }

    internal static void VerifyResume()
    {
        var window = new Window { Width = 1000, Height = 520, ShowActivated = false };
        void Flush() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var games = Enumerable.Range(1, 36).Select(i => new Game
        {
            Id = $"emu_{i}", Name = i == 36 ? "Autre" : $"Test {i:D2}", Source = GameSource.Manuel
        }).ToArray();
        try
        {
            App.Library.LoadGames(games);
            var library = new LibraryView();
            window.Content = library;
            window.Show();
            library.SearchBox.Text = "Test";
            Flush();
            var card = library.GameList.ItemContainerGenerator.ContainerFromIndex(0);
            window.Content = null;
            Flush();
            window.Content = library;
            Flush();
            if (card == null || !ReferenceEquals(card, library.GameList.ItemContainerGenerator.ContainerFromIndex(0)))
                throw new InvalidOperationException("Carte recréée sans modification");
            window.Content = null;
            Flush();
            window.Content = library;
            Flush();
            games[0].Hidden = true;
            library.SearchBox.Text = "Test ";
            Flush();
            if (library.GameList.Items.Count != 34) throw new InvalidOperationException("Masquage ignoré");
            window.Content = null;
            Flush();
            games[0].Hidden = false;
            window.Content = library;
            Flush();
            if (library.GameList.Items.Count != 35) throw new InvalidOperationException("Jeu toujours masqué après retour");
            library.SearchBox.Text = "Test";
            window.Content = null;
            Flush();
            games[2].LastPlayed = DateTime.Today;
            games[3].Hidden = true;
            window.Content = library;
            Flush();
            if (library.GameList.Items.Count != 34 || library.GameList.Items[0] != games[2])
                throw new InvalidOperationException("Tri ou filtre périmé après navigation");
            window.Content = null;
            Flush();
            games[3].Hidden = false;
            window.Content = library;
            Flush();
            library.Scroller.ScrollToVerticalOffset(240);
            Flush();
            double offset = library.Scroller.VerticalOffset;
            if (offset <= 0 || library.GameList.Items.Count != 35) throw new InvalidOperationException("Préparation bibliothèque");
            library.ReleaseCards();
            library.ReleaseCards();
            Flush();
            if (library.GameList.Items.Count != 0) throw new InvalidOperationException("Cartes conservées");
            library.RestoreCards();
            Flush();
            if (library.SearchBox.Text != "Test" || library.GameList.Items.Count != 35 ||
                Math.Abs(library.Scroller.VerticalOffset - offset) > 1)
                throw new InvalidOperationException($"Bibliothèque non restaurée : {library.GameList.Items.Count} jeux, position {library.Scroller.VerticalOffset} au lieu de {offset}");
            library.OpenGame(games[0]);
            var page = library.GamePane.Content;
            window.Content = null;
            Flush();
            library.ReleaseCards();
            App.Library.LoadGames(games.Skip(1));
            window.Content = library;
            Flush();
            if (page == null || !ReferenceEquals(page, library.GamePane.Content))
                throw new InvalidOperationException("Fiche ouverte perdue");
            library.CloseGame();
            Flush();
            if (library.GameList.Items.Count != 34) throw new InvalidOperationException("Bibliothèque périmée après veille");
            library.ImmerseMode.IsChecked = true;
            library.SearchBox.Text = "inexistant-12345";
            Flush();
            if (library.Spotlight.IsVisible) throw new Exception("Bandeau sans résultat");
            library.SearchBox.Text = "";
            Flush();
            if (!library.Spotlight.IsVisible || library.Spotlight.Selected != library.GameList.Items[0])
                throw new Exception("Bandeau absent après filtrage");
            library.Spotlight.Step!(-1);
            if (library.Spotlight.Selected != library.GameList.Items[library.GameList.Items.Count - 1])
                throw new Exception("Retour au dernier jeu incorrect");
            var last = library.Spotlight.Selected!;
            if (library.Spotlight.Position.Text != $"{library.GameList.Items.Count}  /  {library.GameList.Items.Count}")
                throw new Exception("Compteur de la sélection incorrect");
            last.IsRunning = true;
            Flush();
            if (library.Spotlight.Play.IsEnabled) throw new Exception("Double lancement possible");
            last.IsRunning = false;
            Flush();
            if (!library.Spotlight.Play.IsEnabled) throw new Exception("Bouton de lancement bloqué");
            void Pump(System.Threading.Tasks.Task task)
            {
                var frame = new DispatcherFrame();
                task.WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().OnCompleted(() => frame.Continue = false);
                Dispatcher.PushFrame(frame);
                if (!task.IsCompleted) throw new TimeoutException("Attente du bandeau");
                task.GetAwaiter().GetResult();
            }
            var skipped = library.Spotlight.HoverAsync(games[4]);
            library.Spotlight.CancelHover();
            Pump(skipped);
            if (library.Spotlight.Selected != last) throw new Exception("Survol abandonné encore actif");
            var firstHover = library.Spotlight.HoverAsync(games[4]);
            var finalHover = library.Spotlight.HoverAsync(games[5]);
            if (library.Spotlight.Selected != last) throw new Exception("Clignotement pendant le survol");
            Pump(System.Threading.Tasks.Task.WhenAll(firstHover, finalHover));
            if (library.Spotlight.Selected != games[5]) throw new Exception("Mauvaise carte au survol");
            // Le fondu dure 165 ms, mais les images peuvent tarder sur un PC occupé : attendu 2 s au plus, puis c'est une vraie retenue.
            bool Held() => library.Spotlight.Outgoing.IsVisible || library.Spotlight.Outgoing.Background != null ||
                library.Spotlight.LastScene.Source != null || library.Spotlight.PosterShift.X != 0;
            var fade = System.Diagnostics.Stopwatch.StartNew();
            while (Held() && fade.ElapsedMilliseconds < 2000) Pump(System.Threading.Tasks.Task.Delay(25));
            if (Held()) throw new Exception("Décor précédent retenu après transition");
            long faded = fade.ElapsedMilliseconds;
            library.OpenGame(games[2]);
            Flush();
            if (library.Spotlight.Selected != null) throw new Exception("Bandeau retenu derrière la fiche");
            library.CloseGame();
            Flush();
            if (!library.Spotlight.IsVisible) throw new Exception("Bandeau absent au retour");
            Console.WriteLine($"Immersion : filtre, déplacement, ouverture et retour vérifiés. Décor précédent rendu en {faded} ms.");
            CheckLargeLibrary(window, Flush);
            Console.WriteLine("Bibliothèque après veille : recherche, défilement, fiche et actualisation vérifiés");
        }
        finally
        {
            window.Close();
            App.Library.LoadGames([]);
        }
    }

    private static void CheckLargeLibrary(Window window, Action flush)
    {
        var saved = App.Settings.LibraryList;
        try
        {
            window.Content = null;
            App.Library.LoadGames(Enumerable.Range(0, 2000).Select(i => new Game
                { Id = $"emu_{i}", Name = $"Test {i:D4}", Source = GameSource.Manuel }).ToArray());
            foreach (bool rows in new[] { false, true })
            {
                App.Settings.LibraryList = rows;
                var view = new LibraryView();
                window.Content = view;
                flush();
                void Check(int index)
                {
                    if (view.GameList.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement item ||
                        item.DataContext != view.GameList.Items[index])
                        throw new InvalidOperationException($"Carte absente ou incorrecte à l’index {index}");
                    int realized = Enumerable.Range(0, view.GameList.Items.Count)
                        .Count(i => view.GameList.ItemContainerGenerator.ContainerFromIndex(i) != null);
                    if (realized > 80) throw new InvalidOperationException($"Trop de cartes créées : {realized}");
                }
                Check(0);
                if (!rows)
                {
                    var item = (System.Windows.Controls.ContentPresenter)view.GameList.ItemContainerGenerator.ContainerFromIndex(0);
                    var root = (System.Windows.Controls.StackPanel)view.GameList.ItemTemplate.FindName("CardRoot", item);
                    var slot = (System.Windows.Controls.Border)view.GameList.ItemTemplate.FindName("CoverSlot", item);
                    if (item.ActualHeight <= 230 || slot.Child != null)
                        throw new InvalidOperationException("Légendes tronquées ou scène 3D créée au repos");
                    root.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                        { RoutedEvent = UIElement.MouseEnterEvent });
                    flush();
                    if (slot.Child is not AstraHub.Controls.TiltCover cover || cover.HoverTarget != root || !cover.ShadeOnHover)
                        throw new InvalidOperationException("Survol 3D absent de la bibliothèque");
                }
                view.Scroller.ScrollToBottom();
                flush();
                Check(1999);
                var bottom = view.GameList.ItemContainerGenerator.ContainerFromIndex(1999);
                window.Content = null;
                flush();
                window.Content = view;
                flush();
                Check(1999);
                if (!ReferenceEquals(bottom, view.GameList.ItemContainerGenerator.ContainerFromIndex(1999)))
                    throw new InvalidOperationException("Dernière carte recréée au retour dans Jeux");
                var last = (Game)view.GameList.Items[1999];
                App.Library.Games.Remove(last);
                flush();
                Check(1998);
                App.Library.Games.Add(last);
                flush();
                view.Scroller.ScrollToBottom();
                flush();
                Check(1999);
                window.Width = 740;
                flush();
                view.Scroller.ScrollToBottom();
                flush();
                Check(1999);
                view.SearchBox.Text = "1999";
                flush();
                Check(0);
                view.SearchBox.Text = "inexistant";
                flush();
                view.SearchBox.Text = "";
                flush();
                Check(0);
                view.Scroller.ScrollToVerticalOffset(3400);
                flush();
                var offset = view.Scroller.VerticalOffset;
                view.ReleaseCards();
                flush();
                view.RestoreCards();
                flush();
                if (Math.Abs(view.Scroller.VerticalOffset - offset) > 1)
                    throw new InvalidOperationException("Position perdue dans la grande bibliothèque");
                window.Content = null;
                window.Width = 1000;
                flush();
            }
        }
        finally { App.Settings.LibraryList = saved; }
    }

    internal static void Verify()
    {
        var input = Enumerable.Range(1, 2000).Reverse()
            .Select(i => new Game { Id = i.ToString(), Name = $"Game {i:D4}", Source = GameSource.Manuel }).ToArray();
        // Reproduire le coût de l'ancien chargement avec les mêmes objets et le même tri.
        var old = new ObservableCollection<Game>();
        Game[] expected = [];
        old.CollectionChanged += (_, _) => expected = old.ToArray();
        var library = new LibraryService();
        library.LoadGames(input.Take(2));
        int events = 0;
        library.Games.CollectionChanged += (_, _) => events++;
        long start = GC.GetAllocatedBytesForCurrentThread();
        foreach (var game in input.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)) old.Add(game);
        long baseline = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        library.LoadGames(input);
        long current = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"Library load (2000 games), allocated bytes: {baseline} -> {current}, notifications: {events}");
        var snapshot = library.Snapshot();
        if (events != 1 || current > baseline / 4 || !snapshot.SequenceEqual(expected))
            throw new InvalidOperationException("Chargement groupé incorrect ou trop coûteux.");
        library.Games.RemoveAt(0);
        if (!library.Snapshot().SequenceEqual(expected.Skip(1)) || !snapshot.SequenceEqual(expected))
            throw new InvalidOperationException("Instantané modifié après retrait.");
        library.Games.Insert(0, expected[0]);
        library.LoadGames(library.Games.Where(g => g == expected[0]));
        if (library.Snapshot().Single() != expected[0]) throw new InvalidOperationException("Fusion incorrecte.");
        library.LoadGames([]);
        if (library.Snapshot().Length != 0) throw new InvalidOperationException("Bibliothèque non vidée.");
    }
}
