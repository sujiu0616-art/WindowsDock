using System.Runtime.Intrinsics.X86;
using WindowsDock.Core;

namespace WindowsDock.Tests;

public class RimBlurTests
{
    [Fact]
    public void Radius_one_matches_generic_blur_for_random_pixels_and_edges()
    {
        var random = new Random(7321);
        for (int width = 1; width <= 33; width++)
        {
            foreach (int height in new[] { 1, 2, 3, 17, 63 })
            {
                var src = new byte[width * height * 4];
                random.NextBytes(src);
                var expected = new byte[src.Length];
                var actual = new byte[src.Length];
                var scratch = new byte[src.Length];
                LiquidGlass.Blur(src, expected, scratch, width, height, 1);
                bool used = RimBlur.TryBlur(src, actual, scratch, width, height, 1);
                Assert.Equal(Sse2.IsSupported, used);
                if (used) Assert.Equal(expected, actual);
            }
        }
    }

    [Fact]
    public void Unsupported_radius_or_dimensions_leave_fallback_to_caller()
    {
        var buffer = new byte[16];
        Assert.False(RimBlur.TryBlur(buffer, new byte[16], new byte[16], 2, 2, 2));
        Assert.False(RimBlur.TryBlur(buffer, new byte[16], new byte[16], 0, 2, 1));
        Assert.False(RimBlur.TryBlur(buffer, new byte[16], new byte[16], 3, 2, 1));
    }
}
