using System.Windows;
using WindowsDock.Core;
using WindowsDock.Interop;

namespace WindowsDock.Tests;

/// <summary>设置窗口贴靠 / 最大化后，看得见的卡片要和 Windows 的贴靠预览重合。</summary>
public class SnapFrameTests
{
    // 本机：2560×1600、150% 缩放、任务栏在顶部 48px、底部 Dock 占到工作区下沿 1461。
    static readonly RECT Monitor = new(0, 0, 2560, 1600);
    static readonly RECT Work = new(0, 48, 2560, 1461);
    const double Scale = 1.5;

    [Fact]
    public void Maximize_proposal_is_fitted_to_the_work_area()
    {
        // 无标题栏窗口最大化时 Windows 给的是“整块显示器 + 一圈隐形边框”
        Assert.Equal(Work, SnapFrame.FitToWorkArea(new RECT(-10, -10, 2570, 1610), Monitor, Work));
    }

    [Fact]
    public void Ordinary_moves_are_left_alone()
    {
        Assert.Equal(new RECT(100, 100, 1240, 1357), SnapFrame.FitToWorkArea(new RECT(100, 100, 1240, 1357), Monitor, Work));
        // 贴靠一半：比显示器小得多
        Assert.Equal(new RECT(-10, 38, 1280, 1471), SnapFrame.FitToWorkArea(new RECT(-10, 38, 1280, 1471), Monitor, Work));
        // 比显示器大一圈还多：不是最大化的形状
        Assert.Equal(new RECT(-100, -100, 2660, 1700), SnapFrame.FitToWorkArea(new RECT(-100, -100, 2660, 1700), Monitor, Work));
        // 只盖住显示器的一部分
        Assert.Equal(new RECT(-10, -10, 2570, 800), SnapFrame.FitToWorkArea(new RECT(-10, -10, 2570, 800), Monitor, Work));
    }

    [Fact]
    public void Half_snapped_card_fills_the_preview_zone()
    {
        // 贴靠左半：Windows 把矩形按“带边框”摆在 (−10,38)-(1280,1471)，预览区是 (0,48)-(1280,1461)
        var window = new RECT(-10, 38, 1280, 1471);
        var margin = SnapFrame.FlatMargin(window, Work, Scale);
        AssertCard(margin, window, 0, 48, 1280, 1461);
    }

    [Fact]
    public void Maximized_card_lands_on_the_work_area_even_without_the_fit()
    {
        // 最大化提议没被改成工作区时（比如只改尺寸不改位置的调用），卡片照样落在工作区上
        var window = new RECT(-10, -10, 2570, 1610);
        var margin = SnapFrame.FlatMargin(window, Work, Scale);
        AssertCard(margin, window, 0, 48, 2560, 1461);
    }

    [Fact]
    public void Window_already_inside_the_work_area_gets_no_margin()
    {
        var window = new RECT(1280, 805, 2560, 1461);
        Assert.Equal(new Thickness(0), SnapFrame.FlatMargin(window, Work, Scale));
    }

    [Fact]
    public void Snapped_windows_are_recognized_by_their_rect()
    {
        int frame = SnapFrame.FrameTolerance(Scale);
        Assert.True(SnapFrame.LooksSnapped(new RECT(-10, 38, 1280, 1471), Work, frame));    // left half: three edges
        Assert.True(SnapFrame.LooksSnapped(new RECT(1280, 38, 2570, 754), Work, frame));    // top-right quarter: two edges
        Assert.True(SnapFrame.LooksSnapped(new RECT(0, 48, 2560, 1461), Work, frame));      // maximized: flush on all four

        // 用户把卡片拖到贴边：矩形伸出去的是 27px 阴影边，不算贴靠
        Assert.False(SnapFrame.LooksSnapped(new RECT(-27, 21, 1113, 1278), Work, frame));
        // 只有一条边贴着
        Assert.False(SnapFrame.LooksSnapped(new RECT(-10, 300, 1280, 1733), Work, frame));
        Assert.False(SnapFrame.LooksSnapped(new RECT(100, 100, 1240, 1357), Work, frame));
    }

    static void AssertCard(Thickness margin, RECT window, int left, int top, int right, int bottom)
    {
        // 卡片在屏幕上的矩形 = 窗口矩形按留白内缩（留白是 DIU，先换回像素）
        double l = window.Left + margin.Left * Scale, t = window.Top + margin.Top * Scale;
        double r = window.Right - margin.Right * Scale, b = window.Bottom - margin.Bottom * Scale;
        Assert.Equal(left, l, 6);
        Assert.Equal(top, t, 6);
        Assert.Equal(right, r, 6);
        Assert.Equal(bottom, b, 6);
    }
}
