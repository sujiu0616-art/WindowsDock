using WindowsDock.Core;

namespace WindowsDock.Tests;

public class HotkeyPressStateTests
{
    [Fact]
    public void Repeats_are_ignored_until_the_key_is_released()
    {
        var state = new HotkeyPressState();
        Assert.True(state.Press(115));
        Assert.False(state.Press(115));
        Assert.False(state.Press(115));
        state.Release(115);
        Assert.True(state.Press(115));
    }

    [Fact]
    public void Alternating_keys_are_independent_even_without_a_delay()
    {
        var state = new HotkeyPressState();
        Assert.True(state.Press(115));
        Assert.True(state.Press(114));
        state.Release(115);
        Assert.False(state.Press(114));
        Assert.True(state.Press(115));
        state.Release(114);
        Assert.True(state.Press(114));
    }

    [Fact]
    public void Releasing_an_unpressed_key_does_not_change_other_keys()
    {
        var state = new HotkeyPressState();
        Assert.True(state.Press(115));
        state.Release(114);
        Assert.False(state.Press(115));
    }
}
