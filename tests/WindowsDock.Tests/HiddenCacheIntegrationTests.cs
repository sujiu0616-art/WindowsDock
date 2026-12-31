using System.Collections;
using System.Reflection;
using WindowsDock.UI;

namespace WindowsDock.Tests;

public class HiddenCacheIntegrationTests
{
    [Fact]
    public async Task Idle_cleanup_preserves_cache_when_cancelled_and_releases_it_when_idle()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var type = typeof(BackdropSample);
        var strips = (IList)type.GetField("DeskStrips", flags)!.GetValue(null)!;
        var stripType = type.GetNestedType("DeskStrip", BindingFlags.NonPublic)!;
        var strip = Activator.CreateInstance(stripType)!;
        stripType.GetField("Pixels")!.SetValue(strip, new byte[128 * 1024]);
        strips.Add(strip);
        try
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Equal(0, await BackdropSample.ReleaseIdleCachesAsync(cancelled.Token));
            Assert.True(strips.Contains(strip));
            Assert.True(await BackdropSample.ReleaseIdleCachesAsync(CancellationToken.None) >= 128 * 1024);
            Assert.False(strips.Contains(strip));
        }
        finally
        {
            if (strips.Contains(strip)) strips.Remove(strip);
        }
    }
}
