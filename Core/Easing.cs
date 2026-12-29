namespace WindowsDock.Core;

/// <summary>
/// 颜色/不透明度等"自适应"变化用的缓动曲线。线性过渡在两端有速度突变，看起来像突然开关；
/// 提供两类常用数学曲线：
/// <list type="bullet">
/// <item>smootherstep（Ken Perlin 五次改进 smoothstep，6t⁵−15t⁴+10t³）：两端一二阶导为 0，C2 连续；
///   但起步太慢，短过渡里前 1/6 几乎不动，容易看着像"卡了一下"。</item>
/// <item>临界阻尼弹簧阶跃响应（damping ratio = 1，Apple SwiftUI `.smooth` 的思路）：
///   1 − (1 + kt)e^(−kt) 归一化；起步立刻有柔和响应、没有回弹、收尾渐近贴稳，最像高级系统控件的过渡。</item>
/// </list>
/// </summary>
internal static class Easing
{
    /// <summary>
    /// 临界阻尼弹簧阶跃响应归一化到 t=1 时正好 1：1 − (1 + kt)e^(−kt)（damping ratio = 1，无过冲）。
    /// k=8 时 100ms 已走约 19%、225ms 过 60%、440ms 到 99%，起步不僵、中段不冲、尾巴柔和。
    /// </summary>
    public static double CriticallyDamped(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        const double k = 8;
        double end = 1 - (1 + k) * Math.Exp(-k);
        return (1 - (1 + k * t) * Math.Exp(-k * t)) / end;
    }

    /// <summary>五次 smootherstep：输入 0..1（越界夹紧），输出 0..1，单调递增、两端一二阶导为 0。</summary>
    public static double SmootherStep(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        return t * t * t * (t * (t * 6 - 15) + 10);
    }

    /// <summary>经典三次 smoothstep：3t²−2t³（两端一阶导为 0）。</summary>
    public static double SmoothStep(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        return t * t * (3 - 2 * t);
    }
}
