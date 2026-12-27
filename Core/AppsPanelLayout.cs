namespace WindowsDock.Core;

/// <summary>
/// 「应用」面板（对齐 macOS 26/27 里取代启动台的 Spotlight Apps 视图）的全部尺寸。
///
/// **响应式，不写死**（用户 2026-12-27 给的两张表；2026-12-28 用户要求横向微调：图标各档再小 4 DIU、两侧留白加大一点，
/// 面板尺寸不动）：窗口宽、图标、列数都按**屏幕逻辑宽度**线性插值 ——
/// <code>
///   屏幕宽   窗口宽   图标   列数
///   1366     900      44     5
///   1920     1000     52     6
///   2560     1100     56     7
///   3840     1300     60     8
/// </code>
/// 窗口高 = 宽 × <see cref="Aspect"/>（1050 × 800 → 0.76）。两端之外按端点值；工作区放不下时整体等比缩小。
///
/// 面板内部的所有量以图标边长 I 为基准，比例取自用户给的参考截图（图标 ≈52 px、列距 90 px、
/// 段高 122 px、分类标题 13 px、名称 14 px）。结构：顶栏搜索框 → 分隔线 → 按分类分段，每段 =
/// 一行小标题（分类名 + 右侧"显示全部"）+ 一行 <see cref="Columns"/> 个图标 + 分隔线，连续滚动。
/// 首段「建议」= 最常用的几个。
///
/// 纯计算、不碰 WPF，由 <c>AppsPanelLayoutTests</c> 钉死；要调观感只改这里的常数。
/// 注意：文字字号是按"字身"量的，不是大写高度 —— 按大写高度量会小一半。
/// </summary>
internal readonly record struct AppsPanelLayout(double IconSize, int Columns, double Width)
{
    // ── 响应式档位（屏幕逻辑宽度 → 窗口宽 / 图标 / 列数）────────────────
    static readonly (double Screen, double Width, double Icon, int Columns)[] Tiers =
    [
        (1366, 900, 44, 5),
        (1920, 1000, 52, 6),
        (2560, 1100, 56, 7),
        (3840, 1300, 60, 8),
    ];

    /// <summary>窗口高 / 窗口宽：用户表里 1050 × 800。</summary>
    public const double Aspect = 800.0 / 1050.0;

    // ── 面板内部比例（× I）──────────────────────────────────────────────
    /// <summary>
    /// 列距不按图标比例定，而是**撑满窗口宽**（用户 2026-12-27："图标分散一点点""居中"）：
    /// 列距 = (窗口宽 − 2 × 网格留白) ÷ 列数，网格居中、两边留白对称。
    /// 下限 <see cref="MinColumnRatio"/> × I 保证图标不会被挤到一起。
    /// </summary>
    public const double MinColumnRatio = 1.9;
    /// <summary>
    /// 网格两侧留白（× I）：参考图 42 px 那个缩进，左右对称。
    /// 用户 2026-12-28 要"图标在面板两侧适当留白、稍微聚集一点点"（不要一次拉太狠）：0.80 → 1.25 → 1.60（"偏散，再紧凑一点"）。
    /// </summary>
    public const double GridPadRatio = 1.60;
    /// <summary>
    /// 「建议」段做轻（只缩图标/行高/字号，**列数和列位与分类段完全一致**，评审：「两套图标列位置错开，网格感崩了」）：
    /// 用户 2026-12-28 拍板「把建议改回 6 个」，撤销「多加一个 + 独立紧列距」的做法。
    /// </summary>
    public const double SuggestionIconRatio = 0.82;
    public const double SuggestionRowRatio = 0.88;
    public const double SuggestionTextRatio = 0.92;
    /// <summary>列表底部渐隐高度（× I）：提示下面还有内容可以继续滚（评审第 7 条；用户 2026-12-28："可以加大一点程度"）。</summary>
    public const double ListFadeRatio = 1.15;
    /// <summary>标题 / 搜索框 / "显示全部"的左右内边距（参考图 42 px）。</summary>
    public const double SideRatio = 0.80;
    public const double RadiusRatio = 0.46;      // 圆角 24 px

    // 顶栏：一个真正的搜索框（圆角底 + 描边），不是一条线
    public const double HeaderPadRatio = 0.30;   // 搜索框上下的留白
    /// <summary>搜索框高：用户要"窄一点"（2026-12-27），1.25I → 1.0I，再收窄到 0.84I（2026-12-28："再小一点"）。</summary>
    public const double SearchHeightRatio = 0.84;
    public const double MinSearchHeight = 34;
    public const double SearchTextRatio = 0.30;
    public const double SearchIconRatio = 0.56;

    // 分段
    /// <summary>每段的高度：标题行 + 图标 + 名称 + 分隔线（参考图 122 px）。</summary>
    public const double SectionRatio = 2.3462;
    /// <summary>标题行高（段顶到图标顶）。</summary>
    public const double SectionHeaderRatio = 0.58;
    /// <summary>展开的段里，行与行之间的额外间距。</summary>
    public const double RowGapRatio = 0.28;
    /// <summary>图标底到名称顶。</summary>
    public const double LabelGapRatio = 0.10;
    /// <summary>顶栏分隔线到第一段标题。</summary>
    public const double ListTopPadRatio = 0.22;

    // 文字（× I；参考图：分类标题 13 px、名称 14 px）
    public const double SectionTextRatio = 0.25;
    public const double TextRatio = 0.2692;
    /// <summary>文字最小字号（DIU）：面板缩到很小时字也不该缩到看不清。</summary>
    public const double MinText = 10.5;

    /// <summary>
    /// 投影窗口四周的边（DIU）。必须大于 <see cref="ShadowExtent"/> + <see cref="ShadowDrop"/>，
    /// 否则投影会被分层窗口的矩形裁成直角暗边。
    /// </summary>
    public const double ShadowMargin = 26;
    public const double ShadowExtent = 16;
    public const double ShadowDrop = 5;

    /// <summary>面板最多占工作区的比例：四周要留得出"点外面关闭"的地方。</summary>
    const double MaxWorkShare = 0.92;

    public double Icon => IconSize;

    public double Height => Width * Aspect;
    /// <summary>列距 = (窗口宽 − 两侧留白) ÷ 列数，但不小于 <see cref="MinColumnRatio"/> × I（图标不会被挤到一起）。</summary>
    public double ColumnPitch => Math.Max(MinColumnRatio * IconSize, (Width - GridPad * 2) / Columns);
    /// <summary>网格左缩进 = (窗口宽 − 列距 × 列数) ÷ 2：网格居中，两边留白对称。</summary>
    public double GridInset => (Width - ColumnPitch * Columns) / 2;
    /// <summary>
    /// 内容（搜索框 / 顶栏分隔线 / 分类标题 /「显示全部」）用的左右缩进：贴齐首、末图标的**外沿**
    /// （首图标左沿 = GridInset + (列距 − 图标)/2）。列框里图标居中，标题若跟着 GridInset 会缩进半个列距，
    /// 评审第 3 条："左侧标题第一个字和第一个图标左边缘对齐，右侧显示全部和最后一个图标右边缘对齐，并且和搜索框两端也对齐"。
    /// </summary>
    public double ContentInset => GridInset + (ColumnPitch - IconSize) / 2;
    /// <summary>「建议」段一行的图标数：与分类段同列数，列中心严格对齐。</summary>
    public int SuggestionColumns => Columns;
    /// <summary>「建议」段图标边长（只占列格子中间一块，列中心仍是 ColumnPitch 的整数倍位置）。</summary>
    public double SuggestionIcon => IconSize * SuggestionIconRatio;
    public double GridPad => GridPadRatio * IconSize;
    public double SidePadding => SideRatio * IconSize;
    public double Radius => RadiusRatio * IconSize;

    public double HeaderPad => HeaderPadRatio * IconSize;
    public double SearchHeight => Math.Max(MinSearchHeight, SearchHeightRatio * IconSize);
    public double SearchTextSize => Math.Max(MinText, SearchTextRatio * IconSize);
    public double SearchIconSize => SearchIconRatio * IconSize;
    public double HeaderHeight => HeaderPad + SearchHeight + HeaderPad;

    public double ListTopPad => ListTopPadRatio * IconSize;
    public double SectionHeight => SectionRatio * IconSize;
    public double SectionHeader => SectionHeaderRatio * IconSize;
    public double RowGap => RowGapRatio * IconSize;
    public double LabelGap => LabelGapRatio * IconSize;
    public double SectionTextSize => Math.Max(MinText, SectionTextRatio * IconSize);
    public double TextSize => Math.Max(MinText, TextRatio * IconSize);

    /// <summary>列表区（顶栏下到面板底）的顶边与高度。</summary>
    public double ListTop => HeaderHeight;
    public double ListHeight => Height - ListTop;

    /// <summary>列表里一屏放得下几段。</summary>
    public int SectionsVisible() =>
        Math.Max(1, (int)Math.Floor((ListHeight - ListTopPad) / SectionHeight + 1e-3));

    /// <summary>按屏幕逻辑宽度在档位之间线性插值（两端之外取端点）。</summary>
    static (double Width, double Icon, int Columns) Interpolate(double screenWidth)
    {
        if (screenWidth <= Tiers[0].Screen) return (Tiers[0].Width, Tiers[0].Icon, Tiers[0].Columns);
        for (int i = 1; i < Tiers.Length; i++)
        {
            if (screenWidth > Tiers[i].Screen) continue;
            var (s0, w0, i0, c0) = Tiers[i - 1];
            var (s1, w1, i1, c1) = Tiers[i];
            double t = (screenWidth - s0) / (s1 - s0);
            // 列数取整：档位之间的中间值靠到较近的一档（不出现 5.5 列）
            return (w0 + (w1 - w0) * t, i0 + (i1 - i0) * t, (int)Math.Round(c0 + (c1 - c0) * t));
        }
        var last = Tiers[^1];
        return (last.Width, last.Icon, last.Columns);
    }

    /// <summary>
    /// 这块工作区对应的布局：先按屏幕宽度插值出窗口宽 / 图标 / 列数，放不下（宽或高超过工作区的
    /// <see cref="MaxWorkShare"/>）就把图标和窗口一起等比缩小 —— 列数不变。
    /// </summary>
    public static AppsPanelLayout ForWorkArea(double workWidth, double workHeight, double? screenWidth = null)
    {
        var (width, icon, columns) = Interpolate(screenWidth ?? workWidth);
        double scale = 1;
        double maxWidth = workWidth * MaxWorkShare, maxHeight = workHeight * MaxWorkShare;
        if (width > maxWidth) scale = Math.Min(scale, maxWidth / width);
        if (width * Aspect > maxHeight) scale = Math.Min(scale, maxHeight / (width * Aspect));
        return new AppsPanelLayout(icon * scale, columns, width * scale);
    }

    /// <summary>面板左上角（DIU，工作区坐标）：水平、垂直都居中。</summary>
    public (double X, double Y) Place(double workX, double workY, double workWidth, double workHeight) =>
        (workX + (workWidth - Width) / 2, workY + (workHeight - Height) / 2);

    /// <summary>
    /// 列表重建后要让锚点标题回到原屏幕位置所需的滚动偏移。标题的屏幕位置 = 内容坐标 − 滚动偏移：
    /// 重建后标题在视口里位于 <paramref name="currentTitleY"/>（当前偏移 <paramref name="currentOffset"/>），
    /// 要把它挪回 <paramref name="wantedTitleY"/>，滚动偏移就得加 (现位置 − 原位置)。
    /// </summary>
    public static double RestoreScrollOffset(double currentOffset, double currentTitleY, double wantedTitleY) =>
        currentOffset + (currentTitleY - wantedTitleY);

    /// <summary>第 <paramref name="section"/> 段的顶边在列表里的偏移。</summary>
    public double SectionTop(int section) => ListTopPad + section * SectionHeight;

    /// <summary>
    /// 把第 <paramref name="section"/> 段滚进视野后应处的滚动偏移：整段已经在视野里就不动；
    /// 在上面就让它贴到列表顶边，在下面就让它贴到列表底边。
    /// </summary>
    public double ScrollOffsetForSection(int section, double current, double viewport, double scrollable)
    {
        double top = SectionTop(section), bottom = top + SectionHeight;
        double target = current;
        if (top < current) target = top;
        else if (bottom > current + viewport) target = bottom - viewport;
        return Math.Clamp(target, 0, Math.Max(0, scrollable));
    }
}
