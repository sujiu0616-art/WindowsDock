using WindowsDock.Core;

namespace WindowsDock.Tests;

public class LruCacheTests
{
    [Fact]
    public void Over_capacity_evicts_least_recently_used_entry()
    {
        var cache = new LruCache<string, int>(3);
        cache.Set("a", 1);
        cache.Set("b", 2);
        cache.Set("c", 3);
        cache.Set("d", 4);

        Assert.Equal(3, cache.Count);
        Assert.False(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("b", out var b) && b == 2);
        Assert.True(cache.TryGet("c", out _) && cache.TryGet("d", out _));
    }

    [Fact]
    public void Reading_a_key_protects_it_from_eviction()
    {
        var cache = new LruCache<string, int>(3);
        cache.Set("a", 1);
        cache.Set("b", 2);
        cache.Set("c", 3);
        Assert.True(cache.TryGet("a", out _)); // a 变最新，b 最旧
        cache.Set("d", 4);

        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("a", out _));
        Assert.True(cache.TryGet("c", out _));
        Assert.True(cache.TryGet("d", out _));
    }

    [Fact]
    public void Updating_existing_key_replaces_value_and_refreshes_recency()
    {
        var cache = new LruCache<string, int>(2);
        cache.Set("a", 1);
        cache.Set("b", 2);
        cache.Set("a", 10);
        cache.Set("c", 3);

        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("a", out var a) && a == 10);
    }

    [Fact]
    public void TrimTo_keeps_most_recent_entries_and_reports_removed_count()
    {
        var cache = new LruCache<string, int>(10);
        for (int i = 0; i < 10; i++) cache.Set("k" + i, i);
        cache.TryGet("k0", out _); // k0 变成最新，k1 最旧

        int removed = cache.TrimTo(3);
        Assert.Equal(7, removed);
        Assert.Equal(3, cache.Count);
        Assert.False(cache.TryGet("k1", out _));
        Assert.True(cache.TryGet("k0", out _));
        Assert.True(cache.TryGet("k9", out _));
        Assert.Equal(0, cache.TrimTo(3));
    }

    [Fact]
    public void RemoveWhere_and_comparer_follow_case_rule()
    {
        var cache = new LruCache<string, string>(10, StringComparer.OrdinalIgnoreCase);
        cache.Set("C:\\App.exe", "one");
        cache.Set("C:\\App.exe", "updated");
        cache.Set("C:\\Other.exe", "other");

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("c:\\app.exe", out var v) && v == "updated");
        Assert.Equal(1, cache.RemoveWhere(k => k.EndsWith("app.exe", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(1, cache.Count);
        Assert.False(cache.TryGet("C:\\App.exe", out _));
    }

    [Fact]
    public void Concurrent_access_never_exceeds_capacity()
    {
        var cache = new LruCache<int, int>(32);
        Parallel.For(0, 2000, i =>
        {
            cache.Set(i % 100, i);
            cache.TryGet((i * 7) % 100, out _);
        });
        Assert.True(cache.Count <= 32);
    }
}
