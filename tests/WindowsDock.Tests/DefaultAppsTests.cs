using WindowsDock.Core;

namespace WindowsDock.Tests;

public class DefaultAppsTests
{
    [Fact]
    public void First_run_targets_have_the_requested_order()
    {
        Assert.Equal(
            new[]
            {
                ShellItems.AppsFolder + "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel",
                ShellItems.AppsFolder + "MSEdge",
                "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
                ShellItems.AppsFolder + "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"
            },
            DefaultApps.Targets);
    }

    [Fact]
    public void Discovery_keeps_the_launchpad_entry_and_requested_targets_in_order()
    {
        var items = DefaultApps.Discover();

        Assert.True(StartMenu.IsTarget(items[0].Target));
        Assert.Contains(items, item => item.Target == DefaultApps.ComputerTarget);
        Assert.Equal(
            DefaultApps.Targets.Where(target => items.Any(item => item.Target == target)),
            items.Skip(1).Select(item => item.Target));
        Assert.All(items.Skip(1), item => Assert.Equal("white", item.IconStyle));
    }
}
