using WindowsDock.Core;

namespace WindowsDock.Tests;

public class LaunchpadCloseVisibilityTests
{
    [Theory]
    [InlineData(false, false, false, true, true, false, false, false, true, false)]
    [InlineData(false, true, false, true, true, false, false, false, true, false)]
    [InlineData(false, false, false, false, true, false, false, true, false, false)]
    [InlineData(true, true, true, false, true, false, false, false, true, false)]
    [InlineData(true, false, true, false, true, false, false, false, false, true)]
    [InlineData(false, false, false, false, false, true, true, false, true, false)]
    [InlineData(false, false, false, false, false, false, false, false, false, false)]
    public void Closing_uses_current_window_state(bool desktopNow, bool desktopBefore, bool previousHide,
        bool previousLock, bool autoHide, bool desktopOnly, bool maximized, bool hovered, bool hide, bool locked)
    {
        Assert.Equal((hide, locked), LaunchpadCloseVisibility.Resolve(desktopNow, desktopBefore,
            previousHide, previousLock, autoHide, desktopOnly, maximized, hovered));
    }
}
