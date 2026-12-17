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
            Console.WriteLine("Bibliothèque après veille : recherche, défilement, fiche et actualisation vérifiés");
        }
        finally
        {
            window.Close();
            App.Library.LoadGames([]);
        }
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
