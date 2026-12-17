using System;
using System.Collections.ObjectModel;
using System.Linq;
using AstraHub.Models;
using AstraHub.Services;

internal static class LibraryChecks
{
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
