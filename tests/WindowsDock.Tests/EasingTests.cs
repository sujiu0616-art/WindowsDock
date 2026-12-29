using WindowsDock.Core;

namespace WindowsDock.Tests;

/// <summary>自适应过渡的缓动曲线：五次 smootherstep 两端一二阶导为 0，单调对称。</summary>
public class EasingTests
{
    [Fact]
    public void Smoother_step_is_monotone_and_symmetric()
    {
        Assert.Equal(0, Easing.SmootherStep(-1));
        Assert.Equal(0, Easing.SmootherStep(0));
        Assert.Equal(1, Easing.SmootherStep(1));
        Assert.Equal(1, Easing.SmootherStep(2));
        Assert.Equal(0.5, Easing.SmootherStep(0.5), 9);
        double last = -1;
        for (int i = 0; i <= 100; i++)
        {
            double t = i / 100.0;
            double v = Easing.SmootherStep(t);
            Assert.True(v >= last - 1e-12, $"smootherstep 应单调递增：t={t}");
            last = v;
            Assert.Equal(1 - Easing.SmootherStep(1 - t), v, 9);
        }
    }

    [Fact]
    public void Critically_damped_spring_starts_responsive_and_settles_softly()
    {
        Assert.Equal(0, Easing.CriticallyDamped(0));
        Assert.Equal(1, Easing.CriticallyDamped(1));
        Assert.Equal(0, Easing.CriticallyDamped(-1));
        Assert.Equal(1, Easing.CriticallyDamped(2));
        double last = -1;
        for (int i = 0; i <= 100; i++)
        {
            double v = Easing.CriticallyDamped(i / 100.0);
            Assert.True(v >= last - 1e-12, "临界阻尼曲线应单调递增且无过冲");
            Assert.InRange(v, 0, 1);
            last = v;
        }
        // 不像 smootherstep 前段几乎不动：100ms/460ms 已经明显起步，约 1/4 路程就过半，尾巴再慢慢贴稳
        Assert.InRange(Easing.CriticallyDamped(0.1), 0.14, 0.25);
        Assert.InRange(Easing.CriticallyDamped(0.25), 0.55, 0.65);
        Assert.InRange(Easing.CriticallyDamped(0.5), 0.85, 0.93);
        Assert.True(Easing.CriticallyDamped(0.8) > 0.98);
    }

    [Fact]
    public void Smoother_step_has_zero_slope_and_curvature_at_both_ends()
    {
        const double h = 1e-4;
        // 两端一阶导 ~ 0：起步/收尾没有速度突变
        double slopeStart = (Easing.SmootherStep(h) - Easing.SmootherStep(0)) / h;
        double slopeEnd = (Easing.SmootherStep(1) - Easing.SmootherStep(1 - h)) / h;
        Assert.True(slopeStart < 1e-5, $"起点斜率应接近 0：{slopeStart}");
        Assert.True(slopeEnd < 1e-5, $"终点斜率应接近 0：{slopeEnd}");
        // 两端二阶导 ~ 0（C2 连续，比三次 smoothstep 更柔；二阶差分误差 O(60h)≈0.006）
        double curveStart = (Easing.SmootherStep(2 * h) - 2 * Easing.SmootherStep(h) + Easing.SmootherStep(0)) / (h * h);
        double curveEnd = (Easing.SmootherStep(1) - 2 * Easing.SmootherStep(1 - h) + Easing.SmootherStep(1 - 2 * h)) / (h * h);
        Assert.True(Math.Abs(curveStart) < 0.02, $"起点曲率应接近 0：{curveStart}");
        Assert.True(Math.Abs(curveEnd) < 0.02, $"终点曲率应接近 0：{curveEnd}");
        // 中点斜率最大（f'(0.5) = 1.875），柔顺的 S 形
        double midSlope = (Easing.SmootherStep(0.5 + h) - Easing.SmootherStep(0.5 - h)) / (2 * h);
        Assert.InRange(midSlope, 1.85, 1.9);
    }
}
