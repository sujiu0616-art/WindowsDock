using System.Windows;
using WindowsDock.Interop;

namespace WindowsDock.Core;

/// <summary>
/// 无标题栏的可缩放窗口与 Windows 贴靠 / 最大化几何的对账（纯计算，可单测）。
///
/// 这类窗口没有标题栏却带着 WS_THICKFRAME，Windows 摆放它时仍按“带标准边框的窗口”算：最大化时矩形是整块显示器
/// 四边各多一截隐形边框（150% 下实测 (−10,−10)-(2570,1610)，连任务栏一起盖住；带标题栏的窗口最大化只占工作区），
/// 贴靠时矩形就是预览区那块（实测贴靠右半 = (1280,48)-(2560,1510)，老系统 / 有的配置下贴边一侧还会多伸一截）。
/// 可这个窗口的客户区等于整个矩形，卡片四周还留着 18 DIU 阴影边，于是贴靠 / 最大化之后看得见的卡片和
/// 贴靠预览对不上（用户：“预览的一半窗口要比实际窗口大一圈，窗口全屏预览 上下多出来一截 左右少一截”）。
///
/// 对账两处：最大化时 <see cref="FitToWorkArea"/> 把“整块显示器 + 一圈边框”的提议改成工作区；
/// 贴靠 / 最大化期间卡片画在“窗口矩形 ∩ 工作区”里（<see cref="FlatMargin"/>），正好是贴靠预览那一块。
/// </summary>
internal static class SnapFrame
{
    /// <summary>常态下卡片四周留给阴影的空白（DIU）。</summary>
    public const double CardMargin = 18;

    /// <summary>隐形边框的粗略上限（px）：7 DIU 的系统边框按 <paramref name="scale"/> 放大，再放宽 2px。</summary>
    public static int FrameTolerance(double scale) => (int)Math.Ceiling(8 * (scale > 0 ? scale : 1)) + 2;

    /// <summary>
    /// 矩形是不是“盖住整块显示器、四边只多出边框那一点”。手工拖不出这种位置（窗口得比显示器还大），
    /// 所以只有 Windows 给无标题栏窗口的最大化提议会命中。
    /// </summary>
    public static bool LooksLikeMonitorWide(in RECT proposal, in RECT monitor, int slack = 40) =>
        Within(proposal.Left, monitor.Left - slack, monitor.Left)
        && Within(proposal.Top, monitor.Top - slack, monitor.Top)
        && Within(proposal.Right, monitor.Right, monitor.Right + slack)
        && Within(proposal.Bottom, monitor.Bottom, monitor.Bottom + slack);

    /// <summary>最大化提议改成工作区；别的提议原样返回。</summary>
    public static RECT FitToWorkArea(in RECT proposal, in RECT monitor, in RECT work) =>
        LooksLikeMonitorWide(proposal, monitor) ? work : proposal;

    /// <summary>
    /// 窗口是不是被 Windows 按贴靠摆过：至少两条边贴着工作区，而且每边只伸出一点隐形边框。
    /// 伸出 <paramref name="frame"/> px 以上不算——那是用户把卡片拖到贴边，矩形伸出去的是阴影边。
    /// </summary>
    public static bool LooksSnapped(in RECT window, in RECT work, int frame)
    {
        int sides = 0;
        if (Flush(work.Left - window.Left, frame)) sides++;
        if (Flush(work.Top - window.Top, frame)) sides++;
        if (Flush(window.Right - work.Right, frame)) sides++;
        if (Flush(window.Bottom - work.Bottom, frame)) sides++;
        return sides >= 2;
    }

    /// <summary>卡片四周的留白（DIU）：矩形伸出工作区的那几条边收回到工作区沿，其余边不留白。</summary>
    public static Thickness FlatMargin(in RECT window, in RECT work, double scale)
    {
        if (scale <= 0) scale = 1;
        int w = Math.Max(0, window.Width), h = Math.Max(0, window.Height);
        int left = Math.Clamp(work.Left - window.Left, 0, w);
        int top = Math.Clamp(work.Top - window.Top, 0, h);
        int right = Math.Clamp(window.Right - work.Right, 0, w - left);
        int bottom = Math.Clamp(window.Bottom - work.Bottom, 0, h - top);
        return new Thickness(left / scale, top / scale, right / scale, bottom / scale);
    }

    static bool Within(int v, int min, int max) => min <= v && v <= max;

    /// <summary>这条边贴着工作区沿：不多不少（0）或者只伸出去 <paramref name="frame"/> px 以内。</summary>
    static bool Flush(int overhang, int frame) => overhang >= 0 && overhang <= frame;
}
