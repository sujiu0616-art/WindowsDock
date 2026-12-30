using WindowsDock.Core;

namespace WindowsDock.Tests;

public class DockWindowSelectionTests
{
    [Theory]
    [InlineData(0, false, "Launch", -1)]
    [InlineData(1, false, "Activate", 0)]
    [InlineData(1, true, "Minimize", 0)]
    [InlineData(3, false, "Activate", 0)]
    [InlineData(3, true, "Activate", 2)]
    public void Chooses_the_window_action(int count, bool foreground, string action, int index)
    {
        var selection = DockWindowSelection.Choose(count, foreground);
        Assert.Equal((action, index), (selection.Action.ToString(), selection.Index));
    }
}
