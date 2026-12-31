using System.Collections;
using System.Reflection;
using WindowsDock.UI;

namespace WindowsDock.Tests;

public class BitmapSurfaceIntegrationTests
{
    [Fact]
    public void Native_surfaces_evict_the_least_recently_used_and_do_not_retain_oversized_dibs()
    {
        // Synthetic keys only. No source windows are captured or modified.
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var type = typeof(BackdropSample);
        var ensure = type.GetMethod("EnsureWinSurface", flags)!;
        var dispose = type.GetMethod("DisposeSurface", flags)!;
        var releaseTransient = type.GetMethod("ReleaseTransientSurface", flags)!;
        var surfaces = (IDictionary)type.GetField("WinSurfaces", flags)!.GetValue(null)!;
        var first = new IntPtr(-101);
        var second = new IntPtr(-102);
        var third = new IntPtr(-103);
        var oversized = new IntPtr(-104);
        try
        {
            var a = ensure.Invoke(null, [first, 2048, 2048]);
            var b = ensure.Invoke(null, [second, 2048, 2048]);
            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.Same(a, ensure.Invoke(null, [first, 2048, 2048]));
            Assert.NotNull(ensure.Invoke(null, [third, 2048, 2048]));
            Assert.True(surfaces.Contains(first));
            Assert.False(surfaces.Contains(second));
            Assert.True(surfaces.Contains(third));

            var large = ensure.Invoke(null, [oversized, 4096, 2160]);
            Assert.NotNull(large);
            try { Assert.False(surfaces.Contains(oversized)); }
            finally { releaseTransient.Invoke(null, [oversized, large]); }
        }
        finally
        {
            foreach (var key in new[] { first, second, third })
                if (surfaces.Contains(key)) dispose.Invoke(null, [key, surfaces[key]]);
        }
    }
}
