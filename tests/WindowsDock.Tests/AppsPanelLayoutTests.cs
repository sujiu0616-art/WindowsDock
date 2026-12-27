using WindowsDock.Core;

namespace WindowsDock.Tests;

/// <summary>
/// 应用面板的尺寸模型。**响应式**（用户 2026-12-27 给的两张表：窗口宽 / 图标 / 列数按屏幕逻辑宽度分档），
/// 面板内部以图标边长 I 为基准。改常数前先看 <see cref="AppsPanelLayout"/> 顶上的注释。
/// </summary>
public class AppsPanelLayoutTests
{
    [Theory]
    [InlineData(1366, 900, 44, 5)]
    [InlineData(1920, 1000, 52, 6)]
    [InlineData(2560, 1100, 56, 7)]
    [InlineData(3840, 1300, 60, 8)]
    public void The_four_tiers_match_the_users_table(double screen, double width, double icon, int columns)
    {
        // 工作区给得足够大，排除"放不下要缩"的干扰
        var layout = AppsPanelLayout.ForWorkArea(screen, screen, screen);
        Assert.Equal(width, layout.Width, 1);
        Assert.Equal(icon, layout.Icon, 1);
        Assert.Equal(columns, layout.Columns);
        Assert.Equal(width * AppsPanelLayout.Aspect, layout.Height, 1);   // 1050 × 800 → 高 = 宽 × 0.76
    }

    [Theory]
    [InlineData(1100, 900, 44, 5)]      // 比最小档还窄：取端点
    [InlineData(5120, 1300, 60, 8)]     // 比最大档还宽：取端点
    public void Beyond_the_tiers_the_end_values_hold(double screen, double width, double icon, int columns)
    {
        var layout = AppsPanelLayout.ForWorkArea(screen, screen, screen);
        Assert.Equal(width, layout.Width, 1);
        Assert.Equal(icon, layout.Icon, 1);
        Assert.Equal(columns, layout.Columns);
    }

    [Fact]
    public void Between_tiers_width_and_icon_interpolate_and_columns_round_to_the_nearest_tier()
    {
        // 1643 正好在 1366 和 1920 的中点：宽 950、图标 48（44 与 52 的中值）
        var mid = AppsPanelLayout.ForWorkArea(1643, 1643, 1643);
        Assert.Equal(950, mid.Width, 2);
        Assert.Equal(48, mid.Icon, 2);
        Assert.InRange(mid.Columns, 5, 6);

        var low = AppsPanelLayout.ForWorkArea(1500, 1500, 1500);
        Assert.Equal(5, low.Columns);
        Assert.True(low.Width > 900 && low.Width < 1000, $"宽 {low.Width}");

        var high = AppsPanelLayout.ForWorkArea(2200, 2200, 2200);
        Assert.True(high.Columns is 6 or 7);
    }

    [Fact]
    public void Small_work_areas_shrink_everything_but_keep_the_column_count()
    {
        // 900×380 的工作区（92% = 350 高）放不下默认面板：图标和窗口一起缩，列数不变
        var small = AppsPanelLayout.ForWorkArea(900, 380, 1366);
        Assert.True(small.Icon < 44, $"I = {small.Icon}");
        Assert.Equal(5, small.Columns);
        Assert.True(small.Height <= 380 * 0.92 + 0.01, $"高 {small.Height}");
        Assert.True(small.Width <= 900 * 0.92 + 0.01, $"宽 {small.Width}");
        Assert.Equal(44.0 / 900, small.Icon / small.Width, 4);
    }

    [Fact]
    public void The_search_box_is_a_lower_box_not_a_line()
    {
        // 用户："搜索框不能缺 而不是一条线" + "搜索框高度窄一点"：高 = 图标边长 × 0.84（下限 34），顶栏 = 上下留白 + 框
        var layout = AppsPanelLayout.ForWorkArea(1366, 1366, 1366);
        Assert.Equal(44 * AppsPanelLayout.SearchHeightRatio, layout.SearchHeight, 1);
        Assert.True(layout.SearchHeight < 44, $"搜索框应更窄，实际 {layout.SearchHeight}");
        Assert.Equal(layout.HeaderPad + layout.SearchHeight + layout.HeaderPad, layout.HeaderHeight, 6);
        Assert.True(layout.SearchHeight >= 34, $"搜索框高 {layout.SearchHeight}");
        Assert.Equal(44 * 0.56, layout.SearchIconSize, 1);   // 放大镜比文字大一圈
    }

    [Fact]
    public void The_grid_is_centred_and_icons_are_spread_across_the_full_width()
    {
        // 用户："图标分散一点点" "居中" "图标居中 别靠左"
        foreach (double screen in new[] { 1366.0, 1920.0, 2560.0, 3840.0 })
        {
            var layout = AppsPanelLayout.ForWorkArea(screen, screen, screen);
            double grid = layout.ColumnPitch * layout.Columns;
            Assert.Equal((layout.Width - grid) / 2, layout.GridInset, 6);                 // 两边留白对称：网格居中
            Assert.True(grid + layout.GridPad * 2 <= layout.Width + 0.01, "网格超出留白");  // 列距撑满留白之外
            Assert.True(layout.ColumnPitch >= AppsPanelLayout.MinColumnRatio * layout.Icon - 1e-6, $"列距 {layout.ColumnPitch}");
            // 第 1 列图标中心到左边的距离 == 最后 1 列中心到右边的距离
            Assert.Equal(layout.GridInset + layout.ColumnPitch / 2,
                layout.Width - (layout.GridInset + layout.ColumnPitch * (layout.Columns - 0.5)), 6);
        }
    }

    [Fact]
    public void Text_and_search_box_align_with_the_outer_edges_of_the_first_and_last_icons()
    {
        // 评审 2026-12-28 第 3 条：左侧分类标题第一个字贴第一个图标左沿，右侧「显示全部」贴最后一个图标右沿，
        // 搜索框两端与它们对齐。列框里图标居中，所以内容缩进要用 ContentInset（= GridInset + 半个空档），不是 GridInset。
        foreach (double screen in new[] { 1366.0, 1707.0, 1920.0, 2560.0, 3840.0 })
        {
            var layout = AppsPanelLayout.ForWorkArea(screen, screen, screen);
            double firstIconLeft = layout.GridInset + (layout.ColumnPitch - layout.Icon) / 2;
            double lastIconRight = layout.GridInset + layout.Columns * layout.ColumnPitch - (layout.ColumnPitch - layout.Icon) / 2;
            Assert.Equal(layout.ContentInset, firstIconLeft, 6);
            Assert.Equal(layout.Width - layout.ContentInset, lastIconRight, 6);   // 左右对称
            // 内容区宽度正好覆盖首末图标外沿之间的宽度，两端才不会错位（标题贴首图标左沿、显示全部贴末图标右沿）
            Assert.Equal(layout.Width - 2 * layout.ContentInset, lastIconRight - firstIconLeft, 6);
        }
    }

    [Fact]
    public void Text_sizes_follow_the_reference_proportions()
    {
        // 参考图：分类标题 13 px、名称 14 px（图标 52），按字身量
        var layout = new AppsPanelLayout(52, 5, 485);
        Assert.Equal(13.0, layout.SectionTextSize, 0.5);
        Assert.Equal(14.0, layout.TextSize, 0.5);
        Assert.Equal(24.0, layout.Radius, 0.5);                   // 圆角 ≈ 24
    }

    [Fact]
    public void Panel_is_centred_in_the_work_area()
    {
        var layout = AppsPanelLayout.ForWorkArea(1707, 1462, 2560);
        var (x, y) = layout.Place(0, 90, 1707, 1462);
        Assert.Equal((1707 - layout.Width) / 2, x, 6);
        Assert.Equal(90 + (1462 - layout.Height) / 2, y, 6);
    }

    [Fact]
    public void Scroll_offset_for_a_section_only_moves_when_it_is_out_of_view()
    {
        var layout = new AppsPanelLayout(52, 5, 485);
        const double viewport = 300, scrollable = 1200;
        Assert.Equal(0, layout.ScrollOffsetForSection(0, 0, viewport, scrollable));                   // 第一段本来就在顶上
        double section3 = layout.SectionTop(3);
        Assert.Equal(section3 + layout.SectionHeight - viewport, layout.ScrollOffsetForSection(3, 0, viewport, scrollable), 6); // 在下面：底边贴到视野底
        Assert.Equal(section3, layout.ScrollOffsetForSection(3, 600, viewport, scrollable), 6);         // 在上面：顶边贴到视野顶
        Assert.Equal(scrollable, layout.ScrollOffsetForSection(40, 100, viewport, scrollable));        // 夹在可滚范围内
    }

    [Fact]
    public void Rebuilding_keeps_the_anchor_section_at_the_same_screen_position()
    {
        // 点「显示全部」后列表重建：标题的内容坐标没变、屏幕上却因旧偏移被丢成 0 → 回顶（用户报的 bug）。
        // 现在按 "当前偏移 + (现在屏幕位置 − 原来屏幕位置)" 恢复滚动偏移。
        Assert.Equal(300, AppsPanelLayout.RestoreScrollOffset(300, 40, 40));      // 没动位置：偏移不变，不回顶
        Assert.Equal(340, AppsPanelLayout.RestoreScrollOffset(300, 80, 40));      // 标题往下挪了 40 → 多滚 40
        Assert.Equal(260, AppsPanelLayout.RestoreScrollOffset(300, 0, 40));       // 标题往上挪了 40 → 少滚 40
        // 展开的是更靠下的段（旧偏移 600、标题屏幕 y=200）：重建后如果滚动被系统清成 0、标题落在内容坐标 800，
        // 要滚回 600 才能让它重新出现在屏幕 y=200 处
        Assert.Equal(600, AppsPanelLayout.RestoreScrollOffset(0, 800, 200));
    }

    [Fact]
    public void Suggestion_row_shares_the_category_column_grid()
    {
        // 评审第 1 条「两套图标列位置错开，网格感崩了」+ 用户「把建议改回 6 个吧」：
        // 建议段列数 = 分类段列数，列中心按同一 ColumnPitch 对齐；只把图标/行高/字号略缩小做轻。
        foreach (double screen in new[] { 1366, 1707, 1920, 2560, 3840 })
        {
            var layout = AppsPanelLayout.ForWorkArea(screen, screen, screen);
            Assert.Equal(layout.Columns, layout.SuggestionColumns);
            Assert.Equal(layout.Icon * AppsPanelLayout.SuggestionIconRatio, layout.SuggestionIcon, 6);
            Assert.True(layout.SuggestionIcon < layout.Icon, $"建议图标应略小于分类图标：{layout.SuggestionIcon} vs {layout.Icon}");
            Assert.True(layout.SuggestionIcon >= layout.Icon * 0.75, $"建议图标不应缩得太小：{layout.SuggestionIcon} vs {layout.Icon}");
        }
        // 本机 1707 逻辑宽：分类 6 列，建议也是 6 个
        Assert.Equal(6, AppsPanelLayout.ForWorkArea(1707, 1707, 1707).SuggestionColumns);
    }

    [Fact]
    public void Shadow_margin_covers_the_whole_shadow()
    {
        // 投影被分层窗口的矩形裁到就是一圈直角暗边
        Assert.True(AppsPanelLayout.ShadowMargin > AppsPanelLayout.ShadowExtent + AppsPanelLayout.ShadowDrop);
    }
}
