using WindowsDock.Core;

namespace WindowsDock.Tests;

public class HiddenMemoryPolicyTests
{
    [Fact]
    public void Cleanup_requires_a_completed_auto_hide() =>
        Assert.True(HiddenMemoryPolicy.Eligible(true, true, true, false, false, false, false));

    [Theory]
    [InlineData(false, true, true, false, false, false, false)]
    [InlineData(true, false, true, false, false, false, false)]
    [InlineData(true, true, false, false, false, false, false)]
    [InlineData(true, true, true, true, false, false, false)]
    [InlineData(true, true, true, false, true, false, false)]
    [InlineData(true, true, true, false, false, true, false)]
    [InlineData(true, true, true, false, false, false, true)]
    public void Cleanup_is_blocked_during_interaction(bool retract, bool hidden, bool settled,
        bool launchpad, bool menu, bool drag, bool paused) =>
        Assert.False(HiddenMemoryPolicy.Eligible(retract, hidden, settled, launchpad, menu, drag, paused));
}
