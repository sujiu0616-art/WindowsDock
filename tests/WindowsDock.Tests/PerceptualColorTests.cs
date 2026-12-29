using System.Windows.Media;
using WindowsDock.Core;

namespace WindowsDock.Tests;

/// <summary>OKLab 感知混色：往返转换误差在 1 级以内，两端精确，中间亮度单调。</summary>
public class PerceptualColorTests
{
    [Fact]
    public void Oklab_roundtrip_keeps_colors_within_one_step()
    {
        Color[] samples =
        [
            Colors.Black, Colors.White, Color.FromRgb(0xFF, 0, 0), Color.FromRgb(0, 0xFF, 0),
            Color.FromRgb(0, 0, 0xFF), Color.FromRgb(0xE2, 0xE7, 0xEF), Color.FromRgb(0x12, 0x13, 0x1A),
        ];
        foreach (var c in samples)
        {
            var (l, a, b) = PerceptualColor.ToOklab(c);
            var back = PerceptualColor.FromOklab(l, a, b);
            Assert.InRange(Math.Abs(back.R - c.R), 0, 1);
            Assert.InRange(Math.Abs(back.G - c.G), 0, 1);
            Assert.InRange(Math.Abs(back.B - c.B), 0, 1);
        }
    }

    [Fact]
    public void Mix_hits_endpoints_and_lightness_is_monotonic()
    {
        var light = Color.FromRgb(0xE2, 0xE7, 0xEF);
        var dark = Color.FromRgb(0x12, 0x13, 0x1A);
        Assert.Equal(light, PerceptualColor.Mix(light, dark, 0));
        Assert.Equal(dark, PerceptualColor.Mix(light, dark, 1));
        double last = double.MaxValue;
        for (int i = 0; i <= 20; i++)
        {
            var c = PerceptualColor.Mix(light, dark, i / 20.0);
            double l = PerceptualColor.ToOklab(c).L;
            Assert.True(l <= last + 1e-9, $"浅墨→深墨的 OKLab 亮度应单调下降：{l} > {last}");
            last = l;
        }
        var mid = PerceptualColor.Mix(light, dark, 0.5);
        Assert.True(mid.R > dark.R && mid.R < light.R && mid.B > dark.B && mid.B < light.B);
    }
}
