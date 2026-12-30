using WindowsDock.Core;

namespace WindowsDock.Tests;

public class IconPrewarmTests
{
    [Fact]
    public void Marker_matches_only_the_same_version_theme_app_count_and_icon_size()
    {
        Assert.True(IconPrewarm.MarkerMatches("v17|d|93|74", 17, true, 93, 74));
        Assert.True(IconPrewarm.MarkerMatches("  v17|l|93|74\r\n", 17, false, 93, 74));

        Assert.False(IconPrewarm.MarkerMatches(null, 17, true, 93, 74));
        Assert.False(IconPrewarm.MarkerMatches("", 17, true, 93, 74));
        Assert.False(IconPrewarm.MarkerMatches("v16|d|93|74", 17, true, 93, 74));
        Assert.False(IconPrewarm.MarkerMatches("v17|l|93|74", 17, true, 93, 74));
        Assert.False(IconPrewarm.MarkerMatches("v17|d|94|74", 17, true, 93, 74));
        Assert.False(IconPrewarm.MarkerMatches("v17|d|93|128", 17, true, 93, 74));
    }
}
