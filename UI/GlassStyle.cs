using System.Windows;
using System.Windows.Media;
using WindowsDock.Core;

namespace WindowsDock.UI;

/// <summary>
/// Single source of truth for the Dock plate, the music island and the Launchpad veil: one glass family,
/// tuned against real macOS Tahoe ("Liquid Glass") screenshots and the user's own rounds of feedback.
///
/// 玻璃只有一层（2026-12-19 用户定案："只保留这一层，动态的也换成这个"）：<see cref="GlassMaterial"/> 按帧交出一张
/// "玻璃底下那一块"的液态玻璃副本（<see cref="LiquidGlass"/>：很轻的模糊 + 边缘折射；背后在动时跟着重截），
/// 墨水层（五层玻璃画在一个分层窗口里）叠在副本上面。这一层只管"多厚"：
/// 墨水层的不透明度直接按"背后有多亮"自适应（<see cref="TintLevel"/>）——
/// Apple Liquid Glass 的 Regular 变体就是这样：模糊、亮度、tint 量随背后内容连续调整，色相不翻转。
///  - Dock（无文字面，2026-12-30 用户定案）：**墨水极性按背后亮度自适应，与系统主题解耦**。
///    暗底用浅冷墨提亮（+42 级）、亮底按 Apple Clear 规则加 35% 暗层压暗，
///    白板图标在任何背景色下都立得住；中间亮度通过极性平滑过 0（墨水近乎透明，图标与背景本身已有反差）。
///  - 灵动岛（文字面）：仍按系统主题走，深色近黑保住白字对比、浅色近白保住深字对比；
///    同样只画半透明墨水 + 描边 + 阴影，不再叠不透明截屏副本。
///
/// 平涂没有玻璃质感（用户 2026-12-18："这还有玻璃的质感吗"），所以墨水层叠层：纵向体渐变（上亮下暗）、
/// 顶部淡出的白色高光、底部内阴影。
///  - Dock 板描边（2026-12-29 用户："只要上下描边，左右不要，并且上下描边左右渐变（两端淡出、中间亮）"）：
///    只画上下两条水平发丝线，收在圆角直边内、左右与圆角都不描；每条沿板宽按中心对称包络渐变，两端淡出到 0。
///  - 音乐岛仍用 <see cref="Core.RimStroke"/> 的实测环形标尺与画法（图标描边已移除，玻璃留用）：
///    沿 squircle 周长连续渐变（左上最亮、左下最暗），玻璃用半透明白 key line（深色 7%–44%、浅色 0%–40%）。
/// 所有 brush/pen 按主题 × 自适应档位冻结缓存，每档只建一次。
/// </summary>
internal static class GlassStyle
{
    /// <summary>柔和投影的到达距离（DIU）：板沿向外渐隐到 0；窗口四边按 ShadowExtent + ShadowDrop 留边。</summary>
    public const double ShadowExtent = 10;
    /// <summary>投影向下偏移（DIU，光从上方来）——和 macOS 一样主要压在板下方，两侧很淡。</summary>
    public const double ShadowDrop = 1.4;
    /// <summary>渐变步数：每步一条同心 squircle 细描边（宽 ShadowExtent/ShadowSteps），相邻 alpha 只差几级，看不出台阶。</summary>
    public const int ShadowSteps = 16;
    const double ShadowPeakDark = 0.36, ShadowPeakLight = 0.055;
    static readonly Pen[]?[] ShadowSets = new Pen[]?[2];
    static readonly Brush?[] ShadowFills = new Brush?[2];

    /// <summary>自适应档位数：0 = 背后很暗（近黑壁纸），<see cref="TintSteps"/> = 背后是纯白。</summary>
    public const int TintSteps = 12;

    // 灵动岛（文字面）的墨水随背后亮度加厚；Dock 不走这两组，按背后亮度自适应极性（见下）。
    const double IslandDarkAlpha = 0.36, IslandDarkMaxAlpha = 0.78;
    const double IslandLightAlpha = 0.50, IslandLightMaxAlpha = 0.52;

    // Dock 自适应极性：暗底提亮最多 +42 级，亮底用 35% 暗层（ClearDarkVeil），极性在 luma 128±21 内平滑过 0。
    const double AdaptiveDarkLift = 42, AdaptiveTransition = 42;

    /// <summary>
    /// 背后的亮度（0–1，见 <see cref="BackdropLuma"/>）→ 自适应档位。档位 0 对应背后 ≤ 36（近黑壁纸），
    /// 满档对应背后 ≥ 219（白窗口）。
    /// </summary>
    public static int TintLevel(double backdropLuma) =>
        (int)Math.Round(Math.Clamp((backdropLuma - 0.14) / (0.86 - 0.14), 0, 1) * TintSteps);

    /// <summary>截屏采到的背后平均色（0–255）的加权亮度（0–1）。模糊底座不改平均亮度，这就是墨水底下的亮度。</summary>
    public static double BackdropLuma(double r, double g, double b) => (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;

    /// <summary>从 tint 档反推背后亮度（<see cref="TintLevel"/> 的逆，0–255）；tint 可以是小数（缓动过渡）。</summary>
    static double BackdropFromTint(double tint) =>
        (0.14 + Math.Clamp(tint, 0, TintSteps) / TintSteps * 0.72) * 255.0;

    /// <summary>Dock 极性：+1 = 背后亮用深墨压暗，−1 = 背后暗用浅墨提亮，中间亮度连续过 0。</summary>
    static double DockPolarity(double tint) =>
        Math.Clamp((BackdropFromTint(tint) - 128.0) / AdaptiveTransition, -1, 1);

    static readonly Color DockLightInk = Rgb(0xE2, 0xE7, 0xEF);
    static readonly Color DockDarkInk = Rgb(0x12, 0x13, 0x1A);

    /// <summary>Dock 墨色：在 OKLab 里从暗底浅冷墨平滑混到亮底深冷墨（0=浅墨，1=深墨）。</summary>
    static Color AdaptiveDockInk(double blend) =>
        blend <= 0 ? DockLightInk : blend >= 1 ? DockDarkInk : PerceptualColor.Mix(DockLightInk, DockDarkInk, blend);

    // 设置页可调（2026-12-30 用户："干脆直接把这个写进设置 用户能自己调节 / 同样可调节的影响观感的设置"）：
    // 中段透明度与 Dock 上下描边亮度；改动后清掉冻结画刷缓存，下一次绘制用新值。
    static double _dockMidAlphaFactor = 0.50;
    static double _dockRimScale = 1.0;
    static double _dockRimGradient = 1.0;
    static double _dockEndThicknessFade = 1.0;
    static double _dockEndThicknessGradient = 1.0;

    /// <summary>
    /// 应用中段透明度（0–100，越大越透）、Dock 上下描边强度（0–200%）、渐变程度（0–100）、
    /// 玻璃厚度渐隐范围（0–200%）与厚度渐变程度（0–200）。
    /// </summary>
    public static void Configure(double midTransparencyPercent, double rimStrengthPercent, double rimGradientPercent = 100,
        double endThicknessFadePercent = 100, double endThicknessGradientPercent = 100)
    {
        double mf = 1.0 - Math.Clamp(midTransparencyPercent, 0, 100) / 100.0;
        double rs = Math.Clamp(rimStrengthPercent, 0, 200) / 100.0;
        double rg = Math.Clamp(rimGradientPercent, 0, 100) / 100.0;
        double ef = Math.Clamp(endThicknessFadePercent, 0, 200) / 100.0;
        double eg = Math.Clamp(endThicknessGradientPercent, 0, 200) / 100.0;
        if (Math.Abs(mf - _dockMidAlphaFactor) < 1e-6 && Math.Abs(rs - _dockRimScale) < 1e-6
            && Math.Abs(rg - _dockRimGradient) < 1e-6 && Math.Abs(ef - _dockEndThicknessFade) < 1e-6
            && Math.Abs(eg - _dockEndThicknessGradient) < 1e-6) return;
        _dockMidAlphaFactor = mf;
        _dockRimScale = rs;
        _dockRimGradient = rg;
        _dockEndThicknessFade = ef;
        _dockEndThicknessGradient = eg;
        Array.Clear(DockDarkSets, 0, DockDarkSets.Length);
        Array.Clear(DockLightSets, 0, DockLightSets.Length);
        Array.Clear(DockEdgeRims, 0, DockEdgeRims.Length);
    }

    /// <summary>亮底暗层峰值：按 Apple Liquid Glass Clear 变体官方规则（底层明亮时组件下方加 35% 不透明度的暗层）。</summary>
    const double ClearDarkVeil = 0.35;
    /// <summary>
    /// 极性过零时的中性 veil 下限（6% 冷灰）：旧版 alpha 到中间亮度会归零，玻璃在过渡中点瞬间"消失"再出现，
    /// 看起来像闪断；保留一层很薄的冷灰让板始终存在，颜色在 OKLab 里从浅墨连续混到深墨（2026-12-30）。
    /// </summary>
    const double NeutralVeil = 0.06;

    /// <summary>
    /// Dock 墨水 alpha：亮底按官方 Clear 规则加 35% 暗层（随极性渐入）；暗底用浅墨把板提亮到背后 +42 级。
    /// 过零保留 <see cref="NeutralVeil"/> 下限，两侧在 0 处连续。
    /// </summary>
    static byte AdaptiveDockAlpha(double tint)
    {
        double backdrop = BackdropFromTint(tint);
        double polarity = DockPolarity(tint);
        if (polarity >= 0)
            return (byte)Math.Round(255 * (NeutralVeil + (ClearDarkVeil - NeutralVeil) * polarity));
        double inkLuma = BackdropLuma(0xE2, 0xE7, 0xEF) * 255.0;   // BackdropLuma 是 0–1，这里要 0–255
        double denom = Math.Max(1.0, Math.Abs(inkLuma - backdrop));
        double endpoint = Math.Clamp(AdaptiveDarkLift / denom, 0, 0.72);
        return (byte)Math.Round(255 * (NeutralVeil + (endpoint - NeutralVeil) * -polarity));
    }

    /// <summary>某块玻璃在某个自适应档位下的体渐变不透明度（tint 可为小数，配合缓动曲线）。</summary>
    public static byte BodyAlpha(bool dark, bool island, double tint = 0)
    {
        if (!island) return AdaptiveDockAlpha(tint);   // Dock 与系统主题解耦，只看背后亮度
        double t = Math.Clamp(tint, 0, TintSteps) / TintSteps;
        var (from, to) = dark ? (IslandDarkAlpha, IslandDarkMaxAlpha) : (IslandLightAlpha, IslandLightMaxAlpha);
        return (byte)Math.Round((from + (to - from) * t) * 255);
    }

    /// <summary>Dock 的中间色调：与系统主题无关，暗底浅冷墨、亮底深冷墨；过零在 OKLab 里连续混色。</summary>
    public static Color DockSurface(bool dark, double tint = 0) =>
        WithAlpha(AdaptiveDockInk((DockPolarity(tint) + 1) / 2), AdaptiveDockAlpha(tint));

    // The island carries text, so in the dark it keeps the near-black ink of Apple's Dynamic Island and
    // in the light a cool grey capsule that keeps dark text legible.
    // Worst-case primary-text contrast over any flat backdrop: light: ink (#101114) on 50% #F5F7FA over black ≈
    // 4.55:1; dark: white on 94% ink over white ≈ 17:1.
    public static Color IslandSurface(bool dark, double tint = 0) =>
        WithAlpha(IslandMid(dark), BodyAlpha(dark, island: true, tint));

    // 应用面板（对齐 macOS Spotlight 的 Apps 视图）是一块悬浮的圆角玻璃：底下是打开前抓的那一块屏幕的
    // 模糊副本（ScreenFrost），上面盖这层着色。不再是全屏面纱，所以着色是一张"纸"而不是调光器：
    // 深色是冷调炭灰 #26272C @ 84%（再厚就成了一块黑板，看不出是玻璃；白字压在模糊后的白窗口上仍 ≈ 10:1），
    // 浅色是冷白 #F3F4F6 @ 80%（深字压在纯黑上 ≈ 9:1）。GlassStyleTests 钉死这两组对比度。
    // 2026-12-28 评审第 4 条"后面窗口文字隐约可见"：各加一档；同日用户反馈"太透了 / 还是有点透"一度加到 0xF5 / 0xF2，
    // 结果 95–96% 的实色把模糊图盖没了（用户："加一点模糊啊"）。现降到单测下限附近的 0xCC（80%）/ 0xD6（84%），
    // 配合 r=18 的 1/6 大核模糊（折合原屏 sigma≈110px），透出柔和的环境色温与明暗氛围，而看不出窗口文字或轮廓。
    public static Color AppsPanelTint(bool dark) => dark
        ? Color.FromArgb(0xCC, 0x26, 0x27, 0x2C)
        : Color.FromArgb(0xD6, 0xF3, 0xF4, 0xF6);

    // 玻璃描边沿用 Core/RimStroke 的实测环形标尺与画法（图标描边已移除），Dock 与灵动岛、深浅两套都只按主题取色。
    // 玻璃是半透明/深色底，统一用**更强对比的半透明白 key line**：左上最亮 → 左下几乎隐没（用户 2026-12-19 看了
    // 截图："观感是实线没任何渐变的感觉"）。RimInk 按周长角度取色（0°=右，90°=下，180°=左，270°=上）；
    // DockRim / IslandRim 取最亮处（左上）。
    public const byte GlassKeyDarkLo = 0x12, GlassKeyDarkHi = 0x70;   // 7% → 44% 白（深色玻璃）
    public const byte GlassKeyLightLo = 0x00, GlassKeyLightHi = 0x66; // 0% → 40% 白（浅色玻璃）

    public static Color RimInk(bool dark, double angle)
    {
        double t = RimStroke.RimNorm(angle);
        byte alpha = dark
            ? (byte)Math.Round(GlassKeyDarkLo + (GlassKeyDarkHi - GlassKeyDarkLo) * t)
            : (byte)Math.Round(GlassKeyLightLo + (GlassKeyLightHi - GlassKeyLightLo) * t);
        return Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF);
    }

    // 玻璃的描边比图标细一档（用户“太粗了”→“那个描边线 粗一丢丢”）：线宽按短边 max(0.70, 0.006×短边) DIU
    // （Dock 板厚 49 DIU → 0.70 DIU ≈ 1px @150%）；只有这一圈，不再叠加内沿白倒角带（那是一条均匀亮带，会把渐变吃掉）。
    const double GlassRimRatio = 0.006, GlassRimMin = 0.70;

    /// <summary>Dock 上下描边的峰值亮度：比环形 key line 更浅一档（用户 2026-12-30："把玻璃板上下描边的渐变浅一点"）。</summary>
    internal const byte DockEdgePeakDark = 0x48, DockEdgePeakLight = 0x40;

    // 2026-12-30 用户："左右端也需要厚度"（明确不是描边线，而是玻璃侧壁/倒角厚度），随后批注
    // "上下左右协同呀应该"：厚度层改为沿 Dock 整圈 squircle 内侧向板心渐隐的柔和侧壁（同色：亮底深冷墨、
    // 暗底浅白），上下左右一致；不改变上下两条描边、也不画任何轮廓线。
    internal const byte DockEndThicknessDark = 0x46, DockEndThicknessLight = 0x3E;
    internal const double DockEndThicknessWidthRatio = 0.78;

    /// <summary>
    /// 玻璃厚度由外沿向板心衰减的曲线（t=0 最外、1 已融进板心）。gradient 以 100% = 指数 1.7（默认完全渐隐）为基准：
    /// 0 = 整圈等厚（指数 0），100 = 默认，200 = 指数 3.4（更集中在边缘、更快淡到 0）。
    /// </summary>
    internal static double DockEndThicknessCurve(double t, double gradient = 1.0)
    {
        double u = Math.Clamp(t, 0, 1);
        double g = Math.Clamp(gradient, 0, 2);
        if (g <= 1e-6) return 1.0;
        return Math.Pow(1 - u, 1.7 * g);
    }

    /// <summary>端头侧壁厚度的渐隐带宽（DIU）：基础带宽 × 用户调节系数（0 = 不画，200% = 最宽）。</summary>
    internal static double DockEndThicknessBand(double radius, double fade) =>
        Math.Clamp(radius * DockEndThicknessWidthRatio, 8, 16) * Math.Clamp(fade, 0, 2);

    /// <summary>
    /// Dock 上下描边的水平渐变 alpha（t=0 最左、0.5 中间、1 最右）：两端淡出到 0、中间最亮。
    /// 对称包络 sin(πt)^1.35 收得比线性更柔，峰值单独压浅，不影响音乐岛的环形描边。
    /// </summary>
    internal static byte DockEdgeAlpha(bool dark, double t)
    {
        double x = Math.Clamp(t, 0, 1);
        double envelope = Math.Pow(Math.Sin(Math.PI * x), 1.35);
        // 渐变程度：0 = 通长等亮（两端保持峰值），1 = 两端完全淡出、中间最亮（默认）。
        double shaped = 1.0 - _dockRimGradient + _dockRimGradient * envelope;
        double peak = (dark ? DockEdgePeakDark : DockEdgePeakLight) * _dockRimScale;
        return (byte)Math.Round(Math.Clamp(peak * shaped, 0, 255));
    }

    static readonly Brush?[] DockEdgeRims = new Brush?[TintBuckets];

    /// <summary>
    /// Dock 上下渐变描边的墨色：跟 Dock 墨水的自适应极性走（不是系统主题！）—— 背后暗时 Dock 板被浅墨压成
    /// 偏暗玻璃，用白线反差；背后亮时板被 35% 暗层压成偏亮玻璃，用深冷墨线反差。
    /// 2026-12-30 用户："拓展坞上下边的渐变描边呢？"——12-30 墨水改成按背后亮度自适应后，描边仍按主题取白线，
    /// 在浅色主题 + 暗背景（或深色主题 + 亮背景）下正好融进板里看不见。
    /// </summary>
    static readonly Color DockEdgeLightInk = Rgb(0xFF, 0xFF, 0xFF);
    static readonly Color DockEdgeDarkInk = Rgb(0x10, 0x12, 0x18);

    internal static Color DockEdgeInk(double tint)
    {
        double blend = (DockPolarity(tint) + 1) / 2;
        return blend <= 0 ? DockEdgeLightInk : blend >= 1 ? DockEdgeDarkInk
            : PerceptualColor.Mix(DockEdgeLightInk, DockEdgeDarkInk, blend);
    }

    static Brush DockEdgeBrush(double tint)
    {
        int bucket = TintBucket(tint);
        if (DockEdgeRims[bucket] is { } cached) return cached;
        double level = BucketTint(bucket);
        double polarity = DockPolarity(level);
        bool dark = polarity < 0;
        // 描边颜色在 OKLab 里从白连续混到深墨，同时按 |polarity| 淡出收窄；过零不会突然换色或留下硬边。
        double fade = Math.Abs(polarity);
        var ink = DockEdgeInk(level);
        var stops = new GradientStopCollection();
        for (int i = 0; i <= 16; i++)
        {
            double t = i / 16.0;
            byte a = (byte)Math.Round(DockEdgeAlpha(dark, t) * fade);
            stops.Add(new GradientStop(Color.FromArgb(a, ink.R, ink.G, ink.B), t));
        }
        // 相对笔刷坐标（0..1），随板宽自动铺满，不用每帧按板宽重建。
        return DockEdgeRims[bucket] = Frozen(new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 0)));
    }

    /// <summary>诊断用：给定自适应档位，报告极性、墨色 alpha 与中段画刷系数（仅 --glass-monitor 使用）。</summary>
    internal static string Diagnostic(double tint)
    {
        double polarity = DockPolarity(tint);
        byte inkAlpha = AdaptiveDockAlpha(tint);
        var surf = DockSurface(false, tint);
        return $"polarity={polarity:F2} dockInkA={inkAlpha} surface=#{surf.R:X2}{surf.G:X2}{surf.B:X2}@{surf.A} midFactor={_dockMidAlphaFactor:F2}";
    }

    public static Color DockRim(bool dark) => RimInk(dark, 225);

    public static Color IslandRim(bool dark) => RimInk(dark, 225);

    /// <summary>
    /// One glass face: <see cref="Top"/>/<see cref="Bottom"/> are the vertical body gradient;
    /// <see cref="Sheen"/> (white, top) and <see cref="Shade"/> (black, bottom) are overlays that fall off toward
    /// the middle; the rim comes from <see cref="RimInk"/>.
    /// </summary>
    internal readonly record struct GlassFace(
        Color Top, Color Bottom, Color Sheen, Color Shade);

    static Color Rgb(int r, int g, int b) => Color.FromRgb((byte)r, (byte)g, (byte)b);

    static Color Offset(Color c, int dr, int dg, int db) => Rgb(c.R + dr, c.G + dg, c.B + db);

    static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    // Body colours (opaque; the alpha comes from BodyAlpha per tint level).
    static Color IslandMid(bool dark) => dark ? Rgb(0x0D, 0x0E, 0x12) : Rgb(0xF5, 0xF7, 0xFA);

    /// <summary>Dock plate layers at tint level 0.</summary>
    internal static GlassFace DockFace(bool dark) => Face(dark, island: false, tint: 0);

    /// <summary>Music island layers at tint level 0.</summary>
    internal static GlassFace IslandFace(bool dark) => Face(dark, island: true, tint: 0);

    /// <summary>
    /// One glass face at an adaptive tint level: the body gradient takes the level's alpha, the sheen and
    /// shade are fixed per theme.
    /// </summary>
    internal static GlassFace Face(bool dark, bool island, double tint)
    {
        byte alpha = BodyAlpha(dark, island, tint);
        if (island)
        {
            // Dark: Dynamic Island black, top catching a little light (#17181E), bottom sunk (#07080B).
            // Light: near-white capsule, brighter top (#FAFBFD) falling to (#E7EAF0).
            return dark
                ? new(
                    Top: Color.FromArgb(alpha, 0x17, 0x18, 0x1E),
                    Bottom: Color.FromArgb(alpha, 0x07, 0x08, 0x0B),
                    Sheen: Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF),
                    Shade: Color.FromArgb(0x30, 0x00, 0x00, 0x00))
                : new(
                    Top: Color.FromArgb(alpha, 0xFA, 0xFB, 0xFD),
                    Bottom: Color.FromArgb(alpha, 0xE7, 0xEA, 0xF0),
                    Sheen: Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF),
                    Shade: Color.FromArgb(0x18, 0x00, 0x00, 0x00));
        }
        // Dock：按背后亮度自适应极性，与系统主题无关；墨色/明暗偏移/光泽全部按 blend (0→1) 连续插值，
        // 过零不再切换分支（旧版在这里硬切 deep/light，配 alpha 归零造成闪断感）。
        double blend = (DockPolarity(tint) + 1) / 2;
        var mid = AdaptiveDockInk(blend);
        int topR = (int)Math.Round(8 + (6 - 8) * blend), topG = (int)Math.Round(8 + (7 - 8) * blend), topB = (int)Math.Round(8 + (7 - 8) * blend);
        int botR = (int)Math.Round(-10 + (-7 + 10) * blend), botG = (int)Math.Round(-10 + (-8 + 10) * blend), botB = (int)Math.Round(-10 + (-8 + 10) * blend);
        byte sheenA = (byte)Math.Round(0x18 + (0x14 - 0x18) * blend);
        byte shadeA = (byte)Math.Round(0x0E + (0x18 - 0x0E) * blend);
        return new(
            Top: WithAlpha(Offset(mid, topR, topG, topB), alpha),
            Bottom: WithAlpha(Offset(mid, botR, botG, botB), alpha),
            Sheen: Color.FromArgb(sheenA, 0xFF, 0xFF, 0xFF),
            Shade: Color.FromArgb(shadeA, 0x00, 0x00, 0x00));
    }

    /// <summary>
    /// 柔和投影：像 macOS 那样是整块板的模糊投影，略向下偏、向四周渐隐，没有硬边。
    /// 2026-12-19 之前用的是三条等 alpha 的粗描边（7 / 4.34 / 2.1 DIU）硬叠出来的，深色壁纸上看不见；
    /// 浅色玻璃变透、壁纸又亮之后，用户截图里露出三层同心弧线。现在改成 16 条同心细描边，alpha 按
    /// (1 − 距离/到达距离)² 从板沿向外单调降到 0，深色 36% 深、浅色 12% 淡。
    /// </summary>
    public static void PaintShadows(DrawingContext dc, Rect plate, double radius, bool dark)
    {
        var pens = ShadowSet(dark);
        var c = new Rect(plate.X, plate.Y + ShadowDrop, plate.Width, plate.Height);
        // 先铺满下沉后的影子底板：只画外圈描边时，下移 ShadowDrop 会让影子从板底边往下空出一条没影子的亮带
        // （白背景 + 深色板时就是一条刺眼的"亮下巴"，两个下圆角处露得最多）；填实后影子从板底沿连续渐隐。
        // 底板落在板内的部分被不透明的液态副本盖住，不会把半透明的墨水层额外压暗。
        dc.DrawGeometry(ShadowFill(dark), null, Squircle.Create(c, radius));
        double step = ShadowExtent / ShadowSteps;
        for (int k = 0; k < ShadowSteps; k++)
        {
            if (ShadowAlpha(dark, k) == 0) continue;
            double d = (k + 0.5) * step;
            var layer = new Rect(c.X - d, c.Y - d, c.Width + d * 2, c.Height + d * 2);
            dc.DrawGeometry(null, pens[k], Squircle.Create(layer, Math.Max(0, radius + d)));
        }
    }

    /// <summary>第 <paramref name="step"/> 条投影描边的 alpha（0 = 最靠板沿，向外递减）。</summary>
    internal static byte ShadowAlpha(bool dark, int step)
    {
        double t = (step + 0.5) / ShadowSteps;
        double peak = dark ? ShadowPeakDark : ShadowPeakLight;
        return (byte)Math.Round(255 * peak * (1 - t) * (1 - t));
    }

    /// <summary>影子底板的 alpha（= 峰值，略高于最内侧描边，和 <see cref="UI.SquircleShadow"/> 同一口径）。</summary>
    internal static byte ShadowFillAlpha(bool dark) =>
        (byte)Math.Round(255 * (dark ? ShadowPeakDark : ShadowPeakLight));

    static Brush ShadowFill(bool dark)
    {
        int idx = dark ? 1 : 0;
        if (ShadowFills[idx] is { } cached) return cached;
        var brush = new SolidColorBrush(Color.FromArgb(ShadowFillAlpha(dark), 0, 0, 0));
        brush.Freeze();
        return ShadowFills[idx] = brush;
    }

    static Pen[] ShadowSet(bool dark)
    {
        int idx = dark ? 1 : 0;
        var set = ShadowSets[idx];
        if (set is not null) return set;
        double step = ShadowExtent / ShadowSteps;
        set = new Pen[ShadowSteps];
        for (int k = 0; k < ShadowSteps; k++)
        {
            var brush = new SolidColorBrush(Color.FromArgb(ShadowAlpha(dark, k), 0, 0, 0));
            brush.Freeze();
            var pen = new Pen(brush, step) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            set[k] = pen;
        }
        ShadowSets[idx] = set;
        return set;
    }

    // 0..TintSteps 每档再分 8 小格（共 97 桶）：缓动过场是连续值，按小格缓存冻结画刷，
    // 既够顺（60fps 过场每帧约 0.4 档）又不会每帧新建画刷。
    const int SubSteps = 8;
    const int TintBuckets = TintSteps * SubSteps + 1;
    static readonly GlassBrushSet?[] DockDarkSets = new GlassBrushSet?[TintBuckets];
    static readonly GlassBrushSet?[] DockLightSets = new GlassBrushSet?[TintBuckets];
    static readonly GlassBrushSet?[] IslandDarkSets = new GlassBrushSet?[TintBuckets];
    static readonly GlassBrushSet?[] IslandLightSets = new GlassBrushSet?[TintBuckets];

    static int TintBucket(double tint) => (int)Math.Round(Math.Clamp(tint, 0, TintSteps) * SubSteps);
    static double BucketTint(int bucket) => bucket / (double)SubSteps;

    static GlassBrushSet Set(bool dark, bool island, double tint)
    {
        var sets = island ? (dark ? IslandDarkSets : IslandLightSets) : (dark ? DockDarkSets : DockLightSets);
        int bucket = TintBucket(tint);
        if (sets[bucket] is { } cached) return cached;
        double level = BucketTint(bucket);
        return sets[bucket] = new GlassBrushSet(Face(dark, island, level),
            island ? IslandSurface(dark, level) : DockSurface(dark, level), dark, island, level);
    }

    /// <summary>
    /// Draw one glass surface (body gradient, sheen, bottom shade, inner bevel, outer rim) in the given
    /// plate rectangle; <paramref name="tint"/> is the adaptive level (see <see cref="TintLevel"/>), fractional during ease.
    /// </summary>
    public static void PaintGlass(DrawingContext dc, Rect plate, double radius, bool dark, bool island, bool rim = true, double tint = 0) =>
        Set(dark, island, tint).Paint(dc, plate, radius, rim);

    static Brush Frozen(Brush brush) { brush.Freeze(); return brush; }

    static Brush Vertical(Color top, double topOffset, Color bottom, double bottomOffset)
    {
        var stops = new GradientStopCollection { new(top, topOffset), new(bottom, bottomOffset) };
        return Frozen(new LinearGradientBrush(stops, new Point(0, 0), new Point(0, 1)));
    }

    static Brush FadeOut(Color color, double endOffset) =>
        Vertical(color, 0, Color.FromArgb(0, color.R, color.G, color.B), endOffset);

    static Brush FadeIn(Color color, double startOffset) =>
        Vertical(Color.FromArgb(0, color.R, color.G, color.B), startOffset, color, 1);

    sealed class GlassBrushSet
    {
        readonly Brush _body, _sheen, _shade;
        readonly bool _dark, _island;
        readonly double _tint;
        readonly Color _thickInk;
        readonly byte _thickPeak;
        Pen[]? _thickPens;
        long _thickPenKey = -1;

        public GlassBrushSet(GlassFace face, Color baseMid, bool dark, bool island, double tint)
        {
            _dark = dark;
            _island = island;
            _tint = tint;
            var stops = new GradientStopCollection();
            if (island)
            {
                stops.Add(new GradientStop(face.Top, 0));
                stops.Add(new GradientStop(baseMid, 0.5));
                stops.Add(new GradientStop(face.Bottom, 1));
                _sheen = FadeOut(face.Sheen, 0.46);
                _shade = FadeIn(face.Shade, 0.52);
            }
            else
            {
                // 上下厚实、中间透（渐变 + 宽透带）：上下各 20% 从满档渐收到 52%，中间 60% 保持 52% 低 alpha；
                // 颜色仍沿 Top → mid → Bottom 连续渐变。顶部高光收在 0.30 内、底部内阴影从 0.70 起，
                // 中间一大段清透（2026-12-30 用户："把 dock 中间透明的比例调大" → 透带 48%→60%，中段 78%→52%）。
                byte midAlpha = (byte)Math.Round(baseMid.A * _dockMidAlphaFactor);
                stops.Add(new GradientStop(face.Top, 0));
                stops.Add(new GradientStop(Color.FromArgb(midAlpha, face.Top.R, face.Top.G, face.Top.B), 0.20));
                stops.Add(new GradientStop(Color.FromArgb(midAlpha, baseMid.R, baseMid.G, baseMid.B), 0.5));
                stops.Add(new GradientStop(Color.FromArgb(midAlpha, face.Bottom.R, face.Bottom.G, face.Bottom.B), 0.80));
                stops.Add(new GradientStop(face.Bottom, 1));
                _sheen = FadeOut(face.Sheen, 0.30);
                _shade = FadeIn(face.Shade, 0.70);

                // 四周玻璃侧壁厚度：宽软渐变（外沿最浓 → 板心透明），颜色跟自适应反差墨走，
                // 极性过零按 |polarity| 淡出，和描边一样不会在明暗切换中途闪出脏边。
                _thickInk = DockEdgeInk(tint);
                double fade = Math.Abs(DockPolarity(tint));
                _thickPeak = (byte)Math.Round((dark ? DockEndThicknessDark : DockEndThicknessLight) * fade);
            }
            _body = Frozen(new LinearGradientBrush(stops, new Point(0, 0), new Point(0, 1)));
        }

        public void Paint(DrawingContext dc, Rect plate, double radius, bool rim)
        {
            var body = Squircle.Create(plate, radius);
            dc.DrawGeometry(_body, null, body);
            dc.DrawGeometry(_sheen, null, body);
            dc.DrawGeometry(_shade, null, body);
            if (!_island && _thickPeak > 0) PaintThickness(dc, plate, radius);
            if (!rim) return;

            double side = Math.Min(plate.Width, plate.Height);
            double rimWidth = Math.Max(GlassRimMin, side * GlassRimRatio);
            double half = rimWidth / 2;

            if (!_island)
            {
                // Dock：只保留上下两条水平描边，左右两侧与圆角都不画；每条沿板宽两端淡出、中间最亮。
                // 收进圆角直边内，线宽和原环形描边一致，避免两端超出 squircle 轮廓。
                double inset = Math.Clamp(radius, 0, plate.Width * 0.45);
                double x0 = plate.X + inset, x1 = plate.Right - inset;
                if (x1 <= x0) return;
                var brush = DockEdgeBrush(_tint);
                dc.DrawRectangle(brush, null, new Rect(x0, plate.Y, x1 - x0, rimWidth));
                dc.DrawRectangle(brush, null, new Rect(x0, plate.Bottom - rimWidth, x1 - x0, rimWidth));
                return;
            }

            // 音乐岛保留原环形渐变描边（Core/RimStroke 实测标尺，半透明白 key line）。
            var rimRect = new Rect(plate.X + half, plate.Y + half,
                Math.Max(0, plate.Width - rimWidth), Math.Max(0, plate.Height - rimWidth));
            RimStroke.StrokeGradientRing(dc, Squircle.Create(rimRect, Math.Max(0, radius - half)), rimRect, rimWidth,
                angle => RimInk(_dark, angle), tolerance: 0.15, maxStep: 3.0);
        }

        /// <summary>
        /// 沿 Dock 整圈 squircle 内侧画厚度渐隐层：用 16 条同心 squircle 细描边叠出连续内收的软侧壁，
        /// 和柔和投影同一套做法（无台阶、无硬轮廓线）；上下左右同一带宽/衰减，角部自然连起来。
        /// </summary>
        void PaintThickness(DrawingContext dc, Rect plate, double radius)
        {
            const int steps = 16;
            double band = Math.Min(Math.Min(plate.Width, plate.Height) * 0.5, DockEndThicknessBand(radius, _dockEndThicknessFade));
            if (band <= 0.01) return;
            double step = band / steps;
            long key = (long)Math.Round(step * 100);
            if (_thickPens is null || _thickPenKey != key)
            {
                var pens = new Pen[steps];
                for (int i = 0; i < steps; i++)
                {
                    double t = (i + 0.5) / steps;
                    byte a = (byte)Math.Round(_thickPeak * DockEndThicknessCurve(t, _dockEndThicknessGradient));
                    var brush = new SolidColorBrush(Color.FromArgb(a, _thickInk.R, _thickInk.G, _thickInk.B));
                    brush.Freeze();
                    var pen = new Pen(brush, step * 1.05) { LineJoin = PenLineJoin.Round };
                    pen.Freeze();
                    pens[i] = pen;
                }
                _thickPens = pens;
                _thickPenKey = key;
            }
            dc.PushClip(Squircle.Create(plate, radius));
            for (int i = 0; i < steps; i++)
            {
                double d = (i + 0.5) * step;
                var r = new Rect(plate.X + d, plate.Y + d,
                    Math.Max(0, plate.Width - 2 * d), Math.Max(0, plate.Height - 2 * d));
                if (r.Width <= 0.01 || r.Height <= 0.01) break;
                dc.DrawGeometry(null, _thickPens[i], Squircle.Create(r, Math.Max(0, radius - d)));
            }
            dc.Pop();
        }
    }
}
