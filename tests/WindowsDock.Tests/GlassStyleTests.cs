using System.Windows.Media;
using WindowsDock.Core;
using WindowsDock.UI;

namespace WindowsDock.Tests;

/// <summary>
/// Dock 板与音乐岛的玻璃取色。2026-12-18 起每块玻璃都是"实时模糊底座 + 墨水层"两层：底座是系统合成器的
/// 纯模糊（不改一片区域的平均亮度），所以这里的"合成色"就是墨水压在纯色背景上的结果，用来和截图里量到的
/// 像素值对比。深色是灵动岛那一档近黑，浅色是冷灰烟色玻璃（用户定稿）；背后越亮墨水越厚（自适应档位）。
/// </summary>
public class GlassStyleTests
{
    /// <summary>把一层半透明墨水压在纯色背景上得到的合成色。</summary>
    static Color Composite(Color ink, byte backdrop) => Composite(ink, Color.FromRgb(backdrop, backdrop, backdrop));

    static Color Composite(Color ink, Color backdrop)
    {
        double a = ink.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(ink.R * a + backdrop.R * (1 - a)),
            (byte)Math.Round(ink.G * a + backdrop.G * (1 - a)),
            (byte)Math.Round(ink.B * a + backdrop.B * (1 - a)));
    }

    /// <summary>0–255 的加权亮度，用来和截图里量到的像素值对比。</summary>
    static double Luma(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    /// <summary>WCAG 相对亮度（线性化 sRGB），用来算文字对比度。</summary>
    static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>用户这台机器的壁纸在 Dock 那一条上的实测亮度（2026-12-18 截屏均值 luma 24.5）。</summary>
    const byte Wallpaper = 24;

    [Fact]
    public void Dock_and_island_are_one_cool_family_at_different_thickness()
    {
        // 深色：两边都是冷调墨水（B > G > R），Dock 底色比岛亮一档但 alpha 更低——岛是灵动岛的黑，Dock 是透光的烟熏玻璃。
        var dockDark = GlassStyle.DockSurface(true);
        var islandDark = GlassStyle.IslandSurface(true);
        Assert.True(dockDark.B > dockDark.G && dockDark.G > dockDark.R);
        Assert.True(islandDark.B > islandDark.G && islandDark.G > islandDark.R);
        Assert.True(Luma(dockDark) > Luma(islandDark));
        Assert.True(dockDark.A < islandDark.A, "Dock 玻璃应当比灵动岛更透，让模糊透出来");
        // 浅色：岛和板都是冷调近白玻璃（透明底靠描边/阴影立轮廓），不再是中灰板。
        var islandLight = GlassStyle.IslandSurface(false);
        Assert.True(islandLight.B > islandLight.G && islandLight.G > islandLight.R);
        Assert.True(Luma(islandLight) > 190 && Luma(islandLight) < 252, "浅色岛应当是冷灰白，不是纯白");
        var dockLight = GlassStyle.DockSurface(false);
        Assert.True(dockLight.B > dockLight.G && dockLight.G > dockLight.R);
        Assert.True(Luma(dockLight) > 205 && Luma(dockLight) < 235, "浅色 Dock 应当是清透的近白冷调玻璃，不要灰板");
        Assert.True(Luma(islandLight) > 200 && Luma(islandLight) < 252, "浅色岛保持冷灰白，但字要读得清");
        Assert.True(Luma(islandLight) > Luma(dockLight), "岛比板亮一档（文字面），但不能是两块纯白");
    }

    [Fact]
    public void Ink_over_the_blur_reproduces_the_approved_tones_on_a_near_black_wallpaper()
    {
        // 2026-12-30 起 Dock 墨水与主题解耦：暗底统一用浅冷墨提亮（在这张 luma 24 壁纸上约 69，比壁纸亮约 45 级）；
        // 灵动岛仍按主题走，保持原有亮度（深色约 18、浅色约 136）。
        Assert.InRange(Luma(Composite(GlassStyle.DockSurface(true), Wallpaper)), 64, 76);
        Assert.InRange(Luma(Composite(GlassStyle.IslandSurface(true), Wallpaper)), 13, 21);
        Assert.InRange(Luma(Composite(GlassStyle.DockSurface(false), Wallpaper)), 64, 76);
        Assert.InRange(Luma(Composite(GlassStyle.IslandSurface(false), Wallpaper)), 130, 140);
    }

    [Fact]
    public void Dock_ink_flips_polarity_with_backdrop_not_theme()
    {
        // 2026-12-30 用户："深色模式白底好、浅色模式深底好，很矛盾；窗口颜色也不一定" →
        // Dock 墨水与系统主题解耦：背后暗用浅冷墨提亮（+42 级），背后亮用深冷墨压暗（−52 级），
        // 白板图标在任何背景色下都立得住；两端 alpha 都很低，保持高透光。
        var darkTheme = GlassStyle.DockSurface(true, 0);
        var lightTheme = GlassStyle.DockSurface(false, 0);
        Assert.Equal((darkTheme.R, darkTheme.G, darkTheme.B, darkTheme.A),
            (lightTheme.R, lightTheme.G, lightTheme.B, lightTheme.A));
        var darkBright = GlassStyle.DockSurface(true, GlassStyle.TintSteps);
        var lightBright = GlassStyle.DockSurface(false, GlassStyle.TintSteps);
        Assert.Equal((darkBright.R, darkBright.G, darkBright.B, darkBright.A),
            (lightBright.R, lightBright.G, lightBright.B, lightBright.A));

        double overDark = Luma(Composite(GlassStyle.DockSurface(false, 0), 24));
        Assert.InRange(overDark, 64, 76);
        Assert.True(overDark >= 24 + 38, $"暗底上浅墨要提亮约 42 级：{overDark:F1}");
        double overWhite = Luma(Composite(GlassStyle.DockSurface(false, GlassStyle.TintSteps), 255));
        Assert.InRange(overWhite, 165, 180);
        Assert.True(overWhite <= 255 - 70, $"亮底 35% 暗层要把白底压暗约 82 级：{overWhite:F1}");
        Assert.True(GlassStyle.DockSurface(true, 0).A <= 0x50, "暗底浅墨 alpha 应 ≤ 80");
        Assert.True(GlassStyle.DockSurface(true, GlassStyle.TintSteps).A <= 0x60, "亮底 35% 暗层 alpha 应 ≤ 96");
        // 中间亮度（tint=6）保留一层很薄的中性 veil（旧版这里归零，过渡中点玻璃会闪断消失。
        Assert.InRange(GlassStyle.DockSurface(false, 6).A, 10, 24);
    }

    [Fact]
    public void Dock_crosses_polarity_through_a_soft_neutral_veil()
    {
        // 极性过零（tint≈6）两侧都连续：alpha 不归零、相邻步进不跳变，颜色经 OKLab 混合成中性灰而不是硬切。
        for (double tint = 4.5; tint <= 7.5; tint += 0.1)
            Assert.True(GlassStyle.DockSurface(false, tint).A >= 12, $"tint={tint:0.0} 过零不应消失");
        var below = GlassStyle.DockSurface(false, 5.8);
        var above = GlassStyle.DockSurface(false, 6.2);
        Assert.True(Math.Abs(below.A - above.A) <= 4, $"过零 alpha 应连续：{below.A} vs {above.A}");
        var mid = GlassStyle.DockSurface(false, 6);
        Assert.InRange(mid.R, 70, 180);
        var midEdge = GlassStyle.DockEdgeInk(6);
        Assert.InRange(midEdge.R, 70, 225);
    }

    [Fact]
    public void Dark_island_keeps_the_dynamic_island_black()
    {
        var ink = GlassStyle.IslandSurface(true);
        Assert.True(Luma(Composite(ink, 0)) < 20, "灵动岛应当保持 Apple 灵动岛的近黑，而不是跟着板子一起变灰");
        Assert.True(Luma(Composite(ink, 20)) < Luma(Composite(GlassStyle.DockSurface(true), 20)) + 1,
            "灵动岛仍然是最深的那一块，Dock 比它更透但仍在近黑一家");
    }

    [Fact]
    public void Dark_island_keeps_white_text_legible_over_a_white_backdrop()
    {
        // 白字最差情形：岛正好压在一块纯白上（墨水加厚到满档）。HIG Dark Mode 要求前景/背景对比不低于 4.5:1。
        double overWhite = RelativeLuminance(Composite(GlassStyle.IslandSurface(true, GlassStyle.TintSteps), 255));
        double contrast = 1.05 / (overWhite + 0.05);
        Assert.True(contrast >= 4.5, $"白字对比度只有 {contrast:F1}:1");
    }

    [Fact]
    public void Dark_rims_read_as_a_highlight_on_their_fill()
    {
        double dockRim = Luma(Composite(GlassStyle.DockRim(true), 0));
        double dockFill = Luma(Composite(GlassStyle.DockSurface(true), 0));
        double islandRim = Luma(Composite(GlassStyle.IslandRim(true), 0));
        double islandFill = Luma(Composite(GlassStyle.IslandSurface(true), 0));
        Assert.True(dockRim >= 1.5 * dockFill, "板子提亮后描边要跟着提，否则高光会被板子吃掉");
        Assert.True(islandRim >= 3 * islandFill);
    }

    [Fact]
    public void Light_dock_is_clear_glass_not_a_grey_plate()
    {
        // 2026-12-30 起 Dock 与主题解耦、按背后亮度自适应极性：
        // 起始档（暗底）浅冷墨 #E2E7EF@22%：纯黑上约 50、近黑壁纸约 69、纯白上约 250；
        // 亮底档按 Apple Clear 规则加 35% 暗层（#12131A）：白底上压到约 173，托住白板图标。
        var ink = GlassStyle.DockSurface(false);
        Assert.InRange(Luma(Composite(ink, 0)), 44, 58);
        Assert.InRange(Luma(Composite(ink, 255)), 244, 254);
        // 仍要透光：半透明墨水必须真的给背景留出可观比例（alpha ≤ 60%）。
        Assert.True(ink.A <= 0x9A, $"浅色板的透光率不够：alpha=0x{ink.A:X2}");
        double overWhite = Luma(Composite(GlassStyle.DockSurface(false, GlassStyle.TintSteps), 255));
        Assert.InRange(overWhite, 165, 180);
    }

    [Fact]
    public void Light_island_keeps_ink_text_legible_over_a_black_backdrop()
    {
        // 浅色岛仍是文字面：近白胶囊压在最黑的背景上，深色文字对比也要 ≥4.5:1。
        // 主文字色用 MusicIslandWindow.ApplyTheme 里的实际值 #101114（比这里原先用的 #1D1D1F 更深）。
        double overBlack = RelativeLuminance(Composite(GlassStyle.IslandSurface(false), 0));
        double ink = RelativeLuminance(Color.FromRgb(0x10, 0x11, 0x14));
        double contrast = (overBlack + 0.05) / (ink + 0.05);
        Assert.True(contrast >= 4.5, $"浅色岛深字对比度只有 {contrast:F1}:1");
    }

    [Fact]
    public void Glass_rims_follow_the_measured_curve_and_unify_dock_with_island()
    {
        // 玻璃沿用 Core/RimStroke 的实测环形标尺与画法（左上最亮、左下最暗，角度按外形宽高比归一化），
        // 取色是强对比半透明白 key line：深色 7%→44%、浅色 0%→40%（左上亮到左下几乎隐没），
        // 不叠加均匀的倒角亮带（那会把渐变吃掉）；Dock 与灵动岛完全同一套。
        foreach (bool dark in new[] { true, false })
        {
            string theme = dark ? "深色" : "浅色";
            // 两个面完全同一套（不再各配一组）。
            Assert.Equal(GlassStyle.IslandRim(dark), GlassStyle.DockRim(dark));
            var bright = GlassStyle.RimInk(dark, 225);
            var darkest = GlassStyle.RimInk(dark, 122);
            Assert.Equal((255, 255, 255), (bright.R, bright.G, bright.B));
            // 左上（225°）比左下（122°）亮，而且差得够多（不是“实线”）。
            Assert.True(bright.A >= darkest.A + 60, $"{theme} 描边左上到左下要有可见的渐变：{bright.A} vs {darkest.A}");
        }
        Assert.InRange(GlassStyle.RimInk(true, 225).A, 0x6E, 0x70);
        Assert.InRange(GlassStyle.RimInk(true, 122).A, 0x12, 0x13);
        Assert.InRange(GlassStyle.RimInk(false, 225).A, 0x64, 0x66);
        Assert.InRange(GlassStyle.RimInk(false, 122).A, 0x00, 0x02);
        // 浅色板上的最亮描边读起来是高光（比浅色板本身亮）。
        double plate = Luma(Composite(GlassStyle.DockSurface(false), 230));
        var rimOverPlate = Composite(GlassStyle.DockRim(false), (byte)Math.Round(plate));
        Assert.True(Luma(rimOverPlate) >= plate + 10, $"浅色板的描边要高光：{Luma(rimOverPlate):F1} vs {plate:F1}");
    }

    [Fact]
    public void Dock_edge_rim_fades_out_at_both_ends_and_peaks_in_the_middle()
    {
        // 2026-12-29 用户："玻璃框描边只要上下、左右不要，上下描边左右渐变（两端淡出、中间亮）"。
        // Dock 板上下两条水平发丝线用中心对称包络，两端严格透明、中间取更浅一档的峰值亮度。
        foreach (bool dark in new[] { true, false })
        {
            byte peak = dark ? GlassStyle.DockEdgePeakDark : GlassStyle.DockEdgePeakLight;
            Assert.True(peak < (dark ? GlassStyle.GlassKeyDarkHi : GlassStyle.GlassKeyLightHi), "上下描边应比环形描边浅");
            Assert.Equal(0, GlassStyle.DockEdgeAlpha(dark, 0));
            Assert.Equal(0, GlassStyle.DockEdgeAlpha(dark, 1));
            Assert.Equal(peak, GlassStyle.DockEdgeAlpha(dark, 0.5));
            Assert.Equal(GlassStyle.DockEdgeAlpha(dark, 0.25), GlassStyle.DockEdgeAlpha(dark, 0.75));
            Assert.True(GlassStyle.DockEdgeAlpha(dark, 0.1) < GlassStyle.DockEdgeAlpha(dark, 0.3));
            Assert.True(GlassStyle.DockEdgeAlpha(dark, 0.9) < GlassStyle.DockEdgeAlpha(dark, 0.7));
        }
        // 反差色跟自适应极性走：背后暗（tint 0）用白线，背后亮（tint 12）用深冷墨线
        var onDarkBackdrop = GlassStyle.DockEdgeInk(0);
        var onBrightBackdrop = GlassStyle.DockEdgeInk(GlassStyle.TintSteps);
        Assert.True(onDarkBackdrop.R > 200 && onDarkBackdrop.G > 200 && onDarkBackdrop.B > 200);
        Assert.True(onBrightBackdrop.R < 60 && onBrightBackdrop.G < 60 && onBrightBackdrop.B < 60);
    }

    [Fact]
    public void Dock_end_thickness_softly_fades_into_the_plate()
    {
        // 2026-12-30 用户："左右端也需要厚度"（玻璃侧壁/倒角，不是描边），随后要求"上下左右协同"：
        // 宽软厚度层沿整圈 squircle 从外沿向内单调衰减到 0。
        Assert.Equal(1.0, GlassStyle.DockEndThicknessCurve(0), 6);
        Assert.Equal(0.0, GlassStyle.DockEndThicknessCurve(1), 6);
        double prev = 1;
        for (int i = 1; i <= 16; i++)
        {
            double cur = GlassStyle.DockEndThicknessCurve(i / 16.0);
            Assert.True(cur < prev, $"侧壁厚度应向内连续衰减：{cur} vs {prev}");
            prev = cur;
        }
        Assert.True(GlassStyle.DockEndThicknessDark > 0x30 && GlassStyle.DockEndThicknessLight > 0x30);
        // 2026-12-30 用户："渐隐这个也要能调节"——0 = 不画，100% = 当前默认带宽，200% = 双倍宽。
        Assert.Equal(0, GlassStyle.DockEndThicknessBand(16, 0));
        double normal = GlassStyle.DockEndThicknessBand(16, 1.0);
        Assert.InRange(normal, 8, 16);
        Assert.Equal(normal * 2, GlassStyle.DockEndThicknessBand(16, 2.0), 6);
        // 2026-12-30 用户："渐变程度也需要能调整" / "上限应该是200%"：
        // 100% = 指数 1.7（默认），0 = 整圈等厚，200 = 指数 3.4（更迅速衰减）。
        Assert.Equal(1.0, GlassStyle.DockEndThicknessCurve(0.5, 0), 6);
        Assert.Equal(1.0, GlassStyle.DockEndThicknessCurve(1.0, 0), 6);
        Assert.Equal(Math.Pow(0.5, 1.7 * 0.5), GlassStyle.DockEndThicknessCurve(0.5, 0.5), 6);
        Assert.Equal(Math.Pow(0.5, 1.7 * 2), GlassStyle.DockEndThicknessCurve(0.5, 2), 6);
        Assert.True(GlassStyle.DockEndThicknessCurve(0.5, 2) < GlassStyle.DockEndThicknessCurve(0.5, 1));
        Assert.True(GlassStyle.DockEndThicknessCurve(0.7, 0.5) < GlassStyle.DockEndThicknessCurve(0.3, 0.5));
    }

    [Fact]
    public void Rim_stroke_follows_the_measured_curve()
    {
        // 实测标尺归一化：左上最亮、左下最暗；玻璃描边与图标反差描边共用同一套标尺。
        Assert.True(RimStroke.RimNorm(225) > 0.99, "左上应当是最亮点");
        Assert.True(RimStroke.RimNorm(122) < 0.05, "左下应当是最暗点");
    }

    [Fact]
    public void Icon_rim_ink_contrasts_with_its_plate()
    {
        double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        var whitePlate = Color.FromRgb(0xF2, 0xF3, 0xF6);
        var darkPlate = Color.FromRgb(0x2F, 0x30, 0x36);
        Assert.True(RimStroke.LightPlate(whitePlate));
        Assert.False(RimStroke.LightPlate(darkPlate));

        var onWhite = RimStroke.ContrastInk(225, whitePlate);
        var onDark = RimStroke.ContrastInk(225, darkPlate);
        Assert.True(Luma(onWhite) < 0.2, "浅底板上的描边要是深色反差线");
        Assert.True(Luma(onDark) > 0.8, "深色底板上的描边要是亮色反差线");
        // 半透明收敛，不硬成贴纸线；左上比左下更亮/更淡的实测曲线方向不丢
        Assert.InRange(onWhite.A, 0x40, 0x90);
        Assert.InRange(onDark.A, 0x40, 0xB0);
        Assert.True(RimStroke.ContrastInk(225, darkPlate).A > RimStroke.ContrastInk(122, darkPlate).A);
        Assert.True(RimStroke.ContrastInk(122, whitePlate).A > RimStroke.ContrastInk(225, whitePlate).A);

        // 相对图标底色选反差大的一侧（WCAG 相对亮度，不是 gamma 平均亮度）：
        // 微信绿这类中等饱和色要深线，深蓝/纯蓝要白线
        Assert.True(RimStroke.LightPlate(Color.FromRgb(0x07, 0xC1, 0x60)), "中等亮度饱和绿应选深色反差线");
        Assert.False(RimStroke.LightPlate(Color.FromRgb(0x00, 0x00, 0xFF)), "纯蓝应选亮色反差线");
    }

    [Fact]
    public void Rim_angle_is_normalised_to_the_outline_aspect()
    {
        // 正方形按屏幕角度就是标尺角度；长条玻璃板按宽高归一化后，四个角落在同样的
        // 225°/315°/135°/45°（左上最亮、左下最暗），渐变才能沿长边铺开 —— 否则长边只占标尺 ~40°，看着是纯色。
        Assert.Equal(225, RimStroke.PerimeterAngle(0, 0, 5, 5, 5, 5), 6);
        Assert.Equal(315, RimStroke.PerimeterAngle(10, 0, 5, 5, 5, 5), 6);
        Assert.Equal(135, RimStroke.PerimeterAngle(0, 10, 5, 5, 5, 5), 6);
        Assert.Equal(45, RimStroke.PerimeterAngle(10, 10, 5, 5, 5, 5), 6);
        Assert.Equal(225, RimStroke.PerimeterAngle(0, 500, 500, 520, 500, 20), 6);
        Assert.Equal(315, RimStroke.PerimeterAngle(1000, 500, 500, 520, 500, 20), 6);
        Assert.Equal(135, RimStroke.PerimeterAngle(0, 540, 500, 520, 500, 20), 6);
        Assert.Equal(45, RimStroke.PerimeterAngle(1000, 540, 500, 520, 500, 20), 6);
    }

    [Fact]
    public void Tint_level_follows_the_backdrop_luma_monotonically()
    {
        // 档位 0 = 近黑壁纸（背后 ≤ 36），满档 = 纯白窗口（背后 ≥ 219）；中间单调不回退。
        Assert.Equal(0, GlassStyle.TintLevel(GlassStyle.BackdropLuma(24, 24, 28)));
        Assert.Equal(0, GlassStyle.TintLevel(0.0));
        Assert.Equal(GlassStyle.TintSteps, GlassStyle.TintLevel(GlassStyle.BackdropLuma(255, 255, 255)));
        Assert.Equal(GlassStyle.TintSteps, GlassStyle.TintLevel(1.0));
        Assert.Equal(1.0, GlassStyle.BackdropLuma(255, 255, 255), 9);
        int last = -1;
        for (double luma = 0; luma <= 1.0; luma += 0.01)
        {
            int level = GlassStyle.TintLevel(luma);
            Assert.InRange(level, last, GlassStyle.TintSteps);
            last = level;
        }
    }

    [Fact]
    public void Bright_backdrop_thickens_both_inks_without_flipping_the_theme()
    {
        // Apple Liquid Glass（Regular）：色相不翻转，只调 tint 量。深色墨水越亮越厚保住近黑，
        // 浅色墨水越亮越厚是为了和白窗口拉得开。
        foreach (bool island in new[] { false, true })
        {
            Assert.True(GlassStyle.BodyAlpha(true, island, GlassStyle.TintSteps) > GlassStyle.BodyAlpha(true, island, 0));
            Assert.True(GlassStyle.BodyAlpha(false, island, GlassStyle.TintSteps) > GlassStyle.BodyAlpha(false, island, 0));
        }
        // 灵动岛墨水色相在所有档位不变（只有 alpha 变）；Dock 则随背后亮度在浅墨/深墨之间切换极性。
        var islandDark0 = GlassStyle.IslandSurface(true, 0);
        var islandDarkMax = GlassStyle.IslandSurface(true, GlassStyle.TintSteps);
        Assert.Equal((islandDark0.R, islandDark0.G, islandDark0.B), (islandDarkMax.R, islandDarkMax.G, islandDarkMax.B));
        var dockDark0 = GlassStyle.DockSurface(false, 0);
        var dockDarkMax = GlassStyle.DockSurface(false, GlassStyle.TintSteps);
        Assert.True(dockDark0.B > dockDark0.G && dockDark0.G > dockDark0.R, "暗底浅墨仍是冷调");
        Assert.True(dockDarkMax.B > dockDarkMax.G && dockDarkMax.G > dockDarkMax.R, "亮底深墨仍是冷调");
        Assert.True(dockDarkMax.R < dockDark0.R - 100, "亮底应切到深墨");
        // 浅色文字面压在白窗口上（满档）深字仍要读得清。
        double overWhite = RelativeLuminance(Composite(GlassStyle.IslandSurface(false, GlassStyle.TintSteps), 255));
        double ink = RelativeLuminance(Color.FromRgb(0x1D, 0x1D, 0x1F));
        Assert.True((overWhite + 0.05) / (ink + 0.05) >= 4.5);
    }

    [Fact]
    public void Dark_apps_panel_tint_is_a_thick_cool_dark_sheet()
    {
        var tint = GlassStyle.AppsPanelTint(true);
        // 应用面板（2026-12-27 取代全屏启动台）是一块悬浮玻璃：冷调（B > G > R）的近黑，
        // 着色要够厚 —— 底下是模糊后的真实屏幕，太薄会花。
        Assert.True(tint.B > tint.G && tint.G > tint.R);
        Assert.True(tint.A >= 200, $"深色面板着色只有 {tint.A}/255");
        // 压在纯白上仍是深底
        Assert.InRange(Luma(Composite(tint, 255)), 40, 110);
    }

    [Fact]
    public void Dark_apps_panel_keeps_white_labels_legible_over_a_white_backdrop()
    {
        // 图标名字是无阴影的纯文字，最差情形是面板背后一整块白窗口被糊在磨砂里。
        double overWhite = RelativeLuminance(Composite(GlassStyle.AppsPanelTint(true), 255));
        double contrast = 1.05 / (overWhite + 0.05);
        Assert.True(contrast >= 4.5, $"白字对比度只有 {contrast:F1}:1");
    }

    [Fact]
    public void Glass_drop_shadow_is_a_smooth_falloff_with_no_banding()
    {
        // 2026-12-19 用户：浅色玻璃 + 亮壁纸下，旧的三层硬边阴影带露成同心弧线。现在改成 16 步同心细描边，
        // alpha 从板沿向外单调递减到 0，相邻步只差几级（看不出台阶），深色比浅色重，整体偏向下。
        foreach (bool dark in new[] { true, false })
        {
            int prev = GlassStyle.ShadowAlpha(dark, 0);
            for (int k = 1; k < GlassStyle.ShadowSteps; k++)
            {
                int a = GlassStyle.ShadowAlpha(dark, k);
                Assert.True(a <= prev, "阴影 alpha 应当向外单调递减");
                Assert.True(prev - a <= (dark ? 12 : 4), $"{k}: 相邻步 alpha 跳变过大 {prev}->{a}");
                prev = a;
            }
            Assert.Equal(0, prev);
        }
        Assert.InRange(GlassStyle.ShadowAlpha(true, 0), 80, 95);
        Assert.InRange(GlassStyle.ShadowAlpha(false, 0), 10, 17);
        Assert.True(GlassStyle.ShadowExtent >= 8 && GlassStyle.ShadowDrop > 0);
    }

    [Fact]
    public void Shadow_fills_the_dropped_plate_so_no_bright_chin_shows_under_the_bottom_edge()
    {
        // 2026-12-30 用户：白背景 + 深色 Dock 时板底沿外露一条白亮带（两个下圆角最明显）——只画外圈描边时
        // 阴影整体下移 ShadowDrop 会在板底与第一圈描边之间空出一条没影子的背景。现在先铺满下沉后的影子底板，
        // 它的 alpha 必须和第一圈描边几乎持平（连续渐隐，不能出现台阶）。
        foreach (bool dark in new[] { true, false })
        {
            int fill = GlassStyle.ShadowFillAlpha(dark);
            int first = GlassStyle.ShadowAlpha(dark, 0);
            Assert.True(fill >= first, "影子底板不能比最内侧描边还淡，否则底沿仍会透出亮带");
            Assert.True(fill - first <= 8, $"{dark}: 底板与第一圈描边差 {fill - first} 级，会出现一条台阶");
        }
    }

    [Fact]
    public void Glass_faces_stack_depth_layers_in_both_themes()
    {
        foreach (bool dark in new[] { true, false })
        {
            var dock = GlassStyle.DockFace(dark);
            string theme = dark ? "深色" : "浅色";
            // 平涂没有玻璃质感：体渐变（上亮下暗）+ 顶部高光 + 底部内阴影；描边由 RimStroke 统一画（见上一条测试）。
            Assert.True(Luma(dock.Top) > Luma(dock.Bottom), $"{theme} Dock 玻璃体应当上亮下暗");
            Assert.True(dock.Sheen.A > 0x10, $"{theme} Dock 顶部要有高光");
            Assert.True(dock.Shade.A > 0, $"{theme} Dock 底部要有内阴影");
            Assert.True(dock.Sheen.A > dock.Shade.A, $"{theme} 顶部主光要强于底部内阴影");

            var island = GlassStyle.IslandFace(dark);
            Assert.True(Luma(island.Top) > Luma(island.Bottom), $"{theme} 灵动岛玻璃体应当上亮下暗");
            Assert.True(island.Sheen.A > 0 && island.Shade.A > 0, $"{theme} 灵动岛也要有高光和内阴影");
        }
    }

    [Fact]
    public void Light_apps_panel_tint_stays_light_and_keeps_ink_labels_legible_over_black()
    {
        var tint = GlassStyle.AppsPanelTint(false);
        Assert.True(Luma(tint) > 200, "浅色面板磨砂应当是一层冷白，不是灰板");
        Assert.True(tint.A >= 180, $"浅色面板着色只有 {tint.A}/255");
        // LaunchpadWindow.LightText (#1D1D1F)
        double ink = RelativeLuminance(Color.FromRgb(0x1D, 0x1D, 0x1F));
        double overBlack = RelativeLuminance(Composite(tint, 0));
        double contrast = (overBlack + 0.05) / (ink + 0.05);
        Assert.True(contrast >= 4.5, $"深字对比度只有 {contrast:F1}:1");
    }
}
