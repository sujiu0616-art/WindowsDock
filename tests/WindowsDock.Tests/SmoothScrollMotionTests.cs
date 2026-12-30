using WindowsDock.Core;

namespace WindowsDock.Tests;

public class SmoothScrollMotionTests
{
    [Fact]
    public void Equal_elapsed_time_gives_equal_position_at_different_frame_rates()
    {
        static double Run(int frames)
        {
            var motion = new SmoothScrollMotion();
            motion.SetTarget(0, 120, 1000);
            for (int i = 0; i < frames; i++) motion.Step(0.2 / frames, 1000);
            return motion.Position;
        }
        Assert.Equal(Run(12), Run(24), 8);
    }

    [Fact]
    public void Retargeting_preserves_position_and_can_reverse_direction()
    {
        var motion = new SmoothScrollMotion();
        motion.SetTarget(0, 120, 1000);
        double position = motion.Step(0.02, 1000);
        motion.SetTarget(0, 0, 1000); // 控件报告旧位置时也保留动画位置
        Assert.Equal(position, motion.Position);
        Assert.InRange(motion.Step(0.02, 1000), 0, position - 0.001);
    }

    [Fact]
    public void Target_and_position_follow_the_available_scroll_range()
    {
        var motion = new SmoothScrollMotion();
        motion.SetTarget(80, 500, 100);
        Assert.Equal(100, motion.Target);
        Assert.InRange(motion.Step(0.02, 50), 0, 50);
        Assert.Equal(50, motion.Target);
    }

    [Fact]
    public void Motion_settles_at_the_exact_target_and_can_be_reset()
    {
        var motion = new SmoothScrollMotion();
        motion.SetTarget(0, 60, 1000);
        for (int i = 0; i < 200 && motion.Active; i++) motion.Step(1.0 / 60, 1000);
        Assert.False(motion.Active);
        Assert.Equal(60, motion.Position);
        motion.Reset(15);
        Assert.Equal(15, motion.Target);
        Assert.False(motion.Active);
    }
}
