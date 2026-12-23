using AstraHub.Core;
using Xunit;

public class RecentCacheTests
{
    [Fact]
    public void OnlyTheOldestUnusedItemLeaves()
    {
        var cache = new RecentCache<int>(3);
        cache["a"] = 1;
        cache["b"] = 2;
        cache["c"] = 3;
        Assert.True(cache.TryGetValue("a", out int a) && a == 1);   // « a » vient de servir : « b » devient le plus ancien
        cache["d"] = 4;
        Assert.Equal(3, cache.Count);
        Assert.False(cache.TryGetValue("b", out _));
        Assert.True(cache.TryGetValue("a", out _) && cache.TryGetValue("c", out _) && cache.TryGetValue("d", out _));
    }

    [Fact]
    public void ReplacingAnItemKeepsTheOthers()
    {
        var cache = new RecentCache<string?>(2);
        cache["a"] = "1";
        cache["b"] = null;   // « pas d'image » se retient aussi
        cache["a"] = "2";
        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGetValue("a", out var a) && a == "2");
        Assert.True(cache.TryGetValue("b", out var b) && b == null);
        cache.Clear();
        Assert.True(cache.Count == 0 && !cache.TryGetValue("a", out _));
        cache["c"] = "3";
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void SeveralThreadsCanShareIt()
    {
        var cache = new RecentCache<int>(8);
        Parallel.For(0, 20_000, i => { if (i % 3 == 0) cache["k" + i % 20] = i; else cache.TryGetValue("k" + i % 20, out _); });
        Assert.InRange(cache.Count, 1, 8);
    }
}
