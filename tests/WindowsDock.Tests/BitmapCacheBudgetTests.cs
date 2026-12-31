using WindowsDock.Core;

namespace WindowsDock.Tests;

public class BitmapCacheBudgetTests
{
    [Theory]
    [InlineData(2560, 1461, 14960640L)]
    [InlineData(0, 100, 0L)]
    [InlineData(-1, 100, 0L)]
    [InlineData(int.MaxValue, int.MaxValue, 0L)]
    public void Size_is_checked_before_allocating(int width, int height, long expected) =>
        Assert.Equal(expected, BitmapCacheBudget.BytesFor(width, height));

    [Fact]
    public void Oversized_surfaces_are_not_retained()
    {
        Assert.True(BitmapCacheBudget.CanRetain(BitmapCacheBudget.LimitBytes));
        Assert.False(BitmapCacheBudget.CanRetain(BitmapCacheBudget.LimitBytes + 1));
        Assert.False(BitmapCacheBudget.CanRetain(0));
        Assert.False(BitmapCacheBudget.NeedsEviction(BitmapCacheBudget.LimitBytes, BitmapCacheBudget.LimitBytes + 1));
    }

    [Fact]
    public void Eviction_starts_only_when_the_budget_would_be_exceeded()
    {
        Assert.False(BitmapCacheBudget.NeedsEviction(10, BitmapCacheBudget.LimitBytes - 10));
        Assert.True(BitmapCacheBudget.NeedsEviction(10, BitmapCacheBudget.LimitBytes - 9));
    }
}
