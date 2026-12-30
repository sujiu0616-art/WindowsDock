using WindowsDock.Core;

namespace WindowsDock.Tests;

[Collection("BufferPool")]
public class BufferCacheTests
{
    [Fact]
    public void Rent_returns_a_buffer_big_enough_and_reuses_returned_one()
    {
        var first = BufferCache.Rent(180_000);
        try
        {
            Assert.True(first.Length >= 180_000);
            BufferCache.Return(first);
            var second = BufferCache.Rent(170_000);
            Assert.Same(first, second);
            BufferCache.Return(second);
        }
        finally { BufferCache.Trim(); }
    }

    [Fact]
    public void Pool_keeps_at_most_four_buffers_per_bucket()
    {
        var buffers = new List<byte[]>();
        for (int i = 0; i < 6; i++) buffers.Add(BufferCache.Rent(100_000));
        foreach (var buffer in buffers) BufferCache.Return(buffer);

        var reused = new HashSet<byte[]>();
        var rented = new List<byte[]>();
        for (int i = 0; i < 5; i++)
        {
            var buffer = BufferCache.Rent(100_000);
            rented.Add(buffer);
            if (buffers.Any(b => ReferenceEquals(b, buffer))) reused.Add(buffer);
        }
        foreach (var buffer in rented) BufferCache.Return(buffer);

        Assert.Equal(4, reused.Count);
        BufferCache.Trim();
    }

    [Fact]
    public void Trim_drops_pooled_buffers()
    {
        var first = BufferCache.Rent(65_000);
        BufferCache.Return(first);
        BufferCache.Trim();
        var second = BufferCache.Rent(65_000);
        try { Assert.NotSame(first, second); }
        finally { BufferCache.Return(second); BufferCache.Trim(); }
    }

    [Fact]
    public void Pool_respects_the_total_budget_across_buckets()
    {
        BufferCache.Trim();
        try
        {
            var buffers = Enumerable.Range(0, 11)
                .Select(i => BufferCache.Rent(1024 * 1024 + i * 64 * 1024)).ToArray();
            foreach (var buffer in buffers) BufferCache.Return(buffer);
            int retainedBytes = 0;
            foreach (var buffer in buffers)
            {
                var rented = BufferCache.Rent(buffer.Length);
                if (ReferenceEquals(buffer, rented)) retainedBytes += buffer.Length;
            }
            Assert.InRange(retainedBytes, 1, 10 * 1024 * 1024);
            Assert.True(retainedBytes < buffers.Sum(b => b.Length));
        }
        finally { BufferCache.Trim(); }
    }
}

[CollectionDefinition("BufferPool", DisableParallelization = true)]
public class BufferPoolCollection { }
