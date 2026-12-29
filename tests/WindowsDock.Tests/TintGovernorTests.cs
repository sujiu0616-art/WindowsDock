using WindowsDock.UI;

namespace WindowsDock.Tests;

/// <summary>玻璃墨水档位映射：直接跟亮度目标（不做静默/冷却/锁存），只保留 2 档死区。</summary>
public class TintGovernorTests
{
    [Fact]
    public void Target_follows_the_backdrop_immediately_without_locking()
    {
        var governor = new TintGovernor();
        governor.Reset(0);
        Assert.Equal(12, governor.Step(1.0, 0));
        Assert.Equal(0, governor.Step(0.0, 16));
        Assert.Equal(12, governor.Step(1.0, 32));
    }

    [Fact]
    public void Small_level_changes_are_ignored()
    {
        var governor = new TintGovernor();
        governor.Reset(6);
        Assert.Equal(6, governor.Step(0.56, 0));
        Assert.Equal(6, governor.Step(0.56, 100));
    }
}
