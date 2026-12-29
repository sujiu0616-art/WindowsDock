using WindowsDock.Core;

namespace WindowsDock.Tests;

public class IconPrewarmTests
{
    [Fact]
    public void Marker_matches_only_the_same_version_theme_and_app_count()
    {
        Assert.True(IconPrewarm.MarkerMatches("v17|d|93", 17, true, 93));
        Assert.True(IconPrewarm.MarkerMatches("  v17|l|93\r\n", 17, false, 93));

        Assert.False(IconPrewarm.MarkerMatches(null, 17, true, 93));
        Assert.False(IconPrewarm.MarkerMatches("", 17, true, 93));
        Assert.False(IconPrewarm.MarkerMatches("v16|d|93", 17, true, 93));
        Assert.False(IconPrewarm.MarkerMatches("v17|l|93", 17, true, 93));
        Assert.False(IconPrewarm.MarkerMatches("v17|d|94", 17, true, 93));
    }
}
