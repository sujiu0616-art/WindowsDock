using System.Windows.Media;
using System.Windows.Media.Imaging;
using WindowsDock.Core;

namespace WindowsDock.Tests;

/// <summary>图标底板的颜色与材质：白底是 Apple 式纵向渐变、深底是系统深色渐变；外沿带与底板反差色的细描边（浅底深线 / 深底亮线）。</summary>
public class IconPlateTests
{
    const int Size = 128;

    /// <summary>全透明的 4×4 图标：画出来只剩底板，可以逐像素量材质。</summary>
    static BitmapSource Transparent()
    {
        var transparent = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Pbgra32, null, new byte[4 * 4 * 4], 4 * 4);
        transparent.Freeze();
        return transparent;
    }

    static (byte[] Pixels, int Stride) Render(string style, BitmapSource? icon = null, bool dark = false, int side = Size)
    {
        var plate = Assert.IsAssignableFrom<BitmapSource>(IconArt.Squircle(icon ?? Transparent(), side, "material-probe", style, dark));
        Assert.Equal(PixelFormats.Pbgra32, plate.Format);
        var stride = side * 4;
        var pixels = new byte[stride * side];
        plate.CopyPixels(pixels, stride, 0);
        return (pixels, stride);
    }

    /// <summary>取一个像素，返回非预乘的 RGBA。</summary>
    static (byte R, byte G, byte B, byte A) At(byte[] pixels, int stride, int x, int y)
    {
        int i = y * stride + x * 4;
        return (pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3]);
    }

    static double Luma((byte R, byte G, byte B, byte A) c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    [Fact]
    public void White_plate_follows_the_apple_vertical_gradient()
    {
        var (pixels, stride) = Render("white");
        var top = At(pixels, stride, Size / 2, 10);
        var bottom = At(pixels, stride, Size / 2, Size - 10);

        Assert.Equal(255, top.A);
        Assert.Equal(255, bottom.A);
        Assert.InRange(top.R, 240, 246);
        Assert.InRange(bottom.R, 223, 231);
        Assert.True(top.B > top.R && top.B >= top.G, "白板是浅冷灰（B 略高于 R），不再是纯白");
        Assert.True(bottom.B > bottom.R, "底部同样是浅冷灰");
        Assert.True(top.R > bottom.R + 12, "白板应当自上而下变柔和，而不是平涂");
    }

    [Fact]
    public void White_plate_has_a_dark_contrast_rim()
    {
        // 2026-12-30 用户："把图标的描边加回来，描边颜色是反差色，同时不违和"。
        // 浅底板外沿是深色反差发丝线（半透明，压得住但不生硬）。
        var (pixels, stride) = Render("white");
        const int mid = Size / 2;
        int top = At(pixels, stride, mid, 0).R, insideTop = At(pixels, stride, mid, 6).R;
        int bottom = At(pixels, stride, mid, Size - 1).R, insideBottom = At(pixels, stride, mid, Size - 7).R;
        Assert.Equal(255, At(pixels, stride, mid, 0).A);
        Assert.True(top < insideTop - 12, $"浅底板顶部要有深色反差描边：{top} vs {insideTop}");
        Assert.True(bottom < insideBottom - 12, $"浅底板底部要有深色反差描边：{bottom} vs {insideBottom}");
    }

    [Theory]
    [InlineData("white")]
    [InlineData("dark")]
    [InlineData("black")]
    [InlineData("#1A1A1D")]
    [InlineData("fill")]
    public void Icon_plates_no_longer_depend_on_the_theme(string style)
    {
        // 描边删除后，图标底板在深浅主题下渲染完全一致（主题相关高光已随描边一起移除）。
        var (light, lStride) = Render(style, dark: false);
        var (dark, dStride) = Render(style, dark: true);
        Assert.Equal(light.Length, dark.Length);
        for (int i = 0; i < light.Length; i++)
            Assert.Equal(light[i], dark[i]);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("black")]
    [InlineData("#1A1A1D")]
    public void Dark_plate_has_a_light_contrast_rim(string style)
    {
        // 深色/彩底外沿是偏冷亮色反差描边：比紧邻内部更亮，和底板拉出反差。
        var (pixels, stride) = Render(style, dark: true);
        const int mid = Size / 2;
        var top = At(pixels, stride, mid, 0);
        var inside = At(pixels, stride, mid, 6);
        Assert.Equal(255, top.A);
        Assert.True(Luma(top) > Luma(inside) + 10, $"深色板外沿要有亮色反差描边：{Luma(top):F1} vs {Luma(inside):F1}");
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("black")]
    public void Dark_plates_follow_a_system_dark_gradient(string style)
    {
        var (pixels, stride) = Render(style, dark: true);
        const int mid = Size / 2;
        var top = At(pixels, stride, mid, Size / 4);
        var bottom = At(pixels, stride, mid, Size * 3 / 4);

        // Apple System Dark 思路：深色底板不是一块平涂，顶部稍亮、底部稍暗，给白色图形垫底。
        Assert.Equal(255, top.A);
        Assert.Equal(255, bottom.A);
        Assert.True(Luma(top) > Luma(bottom) + 10, $"深色底板应当上亮下暗：{Luma(top):F1} → {Luma(bottom):F1}");
        Assert.True(top.R < 90 && bottom.R < 60, "深色底板仍是深色，不能亮成灰板");
        Assert.True(top.B > top.R && bottom.B > bottom.R, "深色底板是冷调近黑");
    }

    /// <summary>透明底、中间一块实心方形的单色 glyph（模拟 MSIX 的 contrast-white/black 图标）。</summary>
    static BitmapSource Glyph(byte r, byte g, byte b)
    {
        const int side = 32;
        var px = new byte[side * side * 4];
        for (int y = 8; y < 24; y++)
        for (int x = 8; x < 24; x++)
        {
            int i = (y * side + x) * 4;
            px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 0xFF;
        }
        var bmp = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, px, side * 4);
        bmp.Freeze();
        return bmp;
    }

    [Fact]
    public void Theme_white_glyphs_become_dark_on_the_white_plate_but_stay_white_on_dark_plates()
    {
        // 用户 2026-12-28：有的图标跟系统模式变色（深色白、浅色黑），统一都要白底 → 白底板上始终是深色图形。
        const int side = 256;
        var white = Glyph(0xFF, 0xFF, 0xFF);
        var (darkPixels, dStride) = Render("white", white, dark: true, side: side);
        var glyphOnWhite = At(darkPixels, dStride, side / 2, side / 2);
        Assert.Equal(255, glyphOnWhite.A);
        Assert.True(glyphOnWhite.R < 70, $"深色模式的白色 glyph 在白底板上应转成深色：{glyphOnWhite.R}");

        // 浅色模式本来就是深色 glyph：保持深色
        var black = Glyph(0x00, 0x00, 0x00);
        var (lightPixels, lStride) = Render("white", black, dark: false, side: side);
        Assert.True(At(lightPixels, lStride, side / 2, side / 2).R < 70);

        // 深色底板保留白色 glyph（深底白字本来是清楚的，不该反色）
        var (onDark, ddStride) = Render("dark", white, dark: true, side: side);
        Assert.True(At(onDark, ddStride, side / 2, side / 2).R > 170, "深色底板上的白色 glyph 不应被反色");

        // 彩色图标不能被误伤：中心仍是原来的颜色
        var color = Glyph(0xF0, 0x40, 0x20);
        var (cPixels, cStride) = Render("white", color, dark: true, side: side);
        var c = At(cPixels, cStride, side / 2, side / 2);
        Assert.True(c.R > 200 && c.B < 80, $"彩色图标不应被改色：{c.R},{c.G},{c.B}");
    }

    [Fact]
    public void Raw_icons_keep_their_transparent_background_without_a_rim()
    {
        var (pixels, stride) = Render("raw");
        const int mid = Size / 2;
        Assert.Equal(0, At(pixels, stride, mid, mid).A);
        Assert.Equal(0, At(pixels, stride, mid, 1).A);
    }

    [Fact]
    public void Small_icon_rim_stays_visible_around_the_corners()
    {
        // 用户截图：Dock 尺寸（解码 82px、显示 ~70px）下四角描边像没有，只剩横/竖直边。
        // 圆角弧是斜向的，细线会被抗锯齿洗淡；四角的最小亮度必须和直边接近，不能差一大截。
        const int side = 82;
        var (pixels, stride) = Render("white", null, dark: false, side: side);
        double OnWhite(int x, int y)
        {
            var c = At(pixels, stride, x, y);
            double a = c.A / 255.0;
            return c.R + 250 * (1 - a);   // Pbgra 预乘像素合成到白底
        }
        double straight = double.MaxValue, corner = double.MaxValue;
        for (int x = 30; x <= 52; x++)
            for (int y = 0; y <= 4; y++) straight = Math.Min(straight, OnWhite(x, y));
        for (int x = 2; x <= 14; x++)
            for (int y = 2; y <= 14; y++) corner = Math.Min(corner, OnWhite(x, y));
        Assert.True(straight < 238, $"直边描边应可见：{straight:F1}");
        Assert.True(corner < straight + 14, $"四角描边不能消失：corner {corner:F1} vs straight {straight:F1}");
    }
}
