using System;
using System.Linq;
using static AstraHub.Core.FrameTrace;

internal static class FrameChecks
{
    internal static void Verify()
    {
        using var trace = new AstraHub.Core.FrameTrace();
        var chains = new System.Collections.Generic.Dictionary<ulong, (long, long)>();
        for (int i = 0; i < 10000; i++) chains[(ulong)i] = (i - 1, i);
        PruneSwaps(chains, 9998);
        if (chains.Count != 2 || !chains.ContainsKey(9998) || !chains.ContainsKey(9999))
            throw new InvalidOperationException("Purge incorrecte des anciennes chaînes de rendu.");
        long cursor = 0;
        var batch = new System.Collections.Generic.List<(double Ft, double Lat)> { (12, 10) };
        if (!ReferenceEquals(batch, trace.Take(42, ref cursor, batch)) || batch.Count != 0)
            throw new InvalidOperationException("Anciennes trames conservées.");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) trace.Take(42, ref cursor, batch);
        long cost = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"Lecture de 10 000 lots vides : {cost} octets.");
        if (cost > 1024) throw new InvalidOperationException("Allocation répétée des lots.");
        var samples = new System.Collections.Generic.Queue<Sample>();
        var counts = new System.Collections.Generic.Dictionary<ulong, int>();
        foreach (var (time, swap) in new[] { (1, 5), (2, 0), (3, 5), (4, 0), (5, 5), (6, 9) })
            samples.Enqueue(new Sample { T = time, Swap = (ulong)swap });
        if (MainChain(samples, 2, 5, counts) != (0UL, 2, 5L) ||
            MainChain(samples, 1, 6, counts) != (5UL, 3, 6L) ||
            MainChain(samples, 7, 10, counts).Count != 0)
            throw new InvalidOperationException("Chaîne principale ou curseur de lecture incorrect.");
        long baseline = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) MainChain(samples, 1, 6, counts);
        if (GC.GetAllocatedBytesForCurrentThread() - baseline > 1024)
            throw new InvalidOperationException("Allocations répétées de la sélection de chaîne.");
        var schema = new Schema
        {
            Top = 3,
            Props = [new Prop { InType = 4 }, new Prop { InType = 8, Flags = 4, Count = 0 }, new Prop { InType = 16 }]
        };
        schema.Index.Add("sequence", 1);
        schema.Index.Add("pointer", 2);
        byte[] data = [2, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 4, 0, 0, 0];
        Span<FieldSlot> scratch = stackalloc FieldSlot[InlineFields];
        var fields = new Fields(schema, data, 8, scratch);
        var buffer = new System.Collections.Generic.List<ulong>();
        fields.ReadArray("sequence", buffer);
        if (fields.Get("pointer") != 0x400000003UL || !buffer.SequenceEqual(new ulong[] { 1, 2 }))
            throw new InvalidOperationException("Décodage des séquences ETW incorrect.");
        long beforeSequences = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) fields.ReadArray("sequence", buffer);
        if (buffer.Count != 2 || GC.GetAllocatedBytesForCurrentThread() - beforeSequences > 1024)
            throw new InvalidOperationException("Allocations répétées des séquences ETW.");

        var shortEvent = new Fields(schema, data.AsSpan(0, 6), 8, scratch);
        shortEvent.ReadArray("sequence", buffer);
        if (buffer.Count != 0) throw new InvalidOperationException("Séquence ETW résiduelle.");
        if (shortEvent.At(0) != 2 || shortEvent.At(1) != 0 || shortEvent.Get("pointer") != 0)
            throw new InvalidOperationException("Champ résiduel après événement tronqué.");
        var emptyArray = new Fields(schema, new byte[] { 0, 5, 0, 0, 0 }, 4, scratch);
        if (emptyArray.At(1) != 0 || emptyArray.At(2) != 5)
            throw new InvalidOperationException("Tableau vide ou pointeur 32 bits incorrect.");

        var large = new Schema { Top = InlineFields + 1, Props = new Prop[InlineFields + 1] };
        Array.Fill(large.Props, new Prop { InType = 4 });
        var bytes = new byte[large.Top];
        bytes[^1] = 42;
        if (new Fields(large, bytes, 8, scratch).At(large.Top - 1) != 42)
            throw new InvalidOperationException("Grand schéma ETW tronqué.");

        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++)
            if (new Fields(schema, data, 4, scratch).Get("pointer") != 3)
                throw new InvalidOperationException("Pointeur ETW incorrect.");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"Décodage de 10 000 événements ETW synthétiques : {allocated} octets alloués.");
        if (allocated > 1024) throw new InvalidOperationException("Allocations répétées du décodeur ETW.");
    }
}
