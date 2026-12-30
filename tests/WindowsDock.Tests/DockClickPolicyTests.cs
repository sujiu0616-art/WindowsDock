using WindowsDock.Core;

namespace WindowsDock.Tests;

public class DockClickPolicyTests
{
    [Theory]
    [InlineData(true, 1, true, false, true)]
    [InlineData(true, 2, true, false, false)]
    [InlineData(false, 1, true, false, false)]
    [InlineData(false, 2, true, false, true)]
    [InlineData(true, 1, false, false, false)]
    [InlineData(true, 1, true, true, false)]
    public void Only_completed_clicks_invoke_the_item(bool start, int count, bool same, bool drag, bool expected) =>
        Assert.Equal(expected, DockClickPolicy.ShouldInvoke(start, count, same, drag));
}
