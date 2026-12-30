namespace WindowsDock.Core;

/// <summary>滚动位置独立于控件布局的异步更新，连续输入只调整目标。</summary>
internal sealed class SmoothScrollMotion
{
    const double TimeConstant = 0.095;
    const double SettleDistance = 0.35;

    public double Position { get; private set; }
    public double Target { get; private set; }
    public bool Active { get; private set; }

    public void SetTarget(double current, double target, double maximum)
    {
        maximum = Math.Max(0, maximum);
        if (!Active) Position = Math.Clamp(current, 0, maximum);
        Target = Math.Clamp(target, 0, maximum);
        Position = Math.Clamp(Position, 0, maximum);
        Active = true;
    }

    public double Step(double seconds, double maximum)
    {
        if (!Active) return Position;
        maximum = Math.Max(0, maximum);
        Target = Math.Clamp(Target, 0, maximum);
        Position = Math.Clamp(Position, 0, maximum);
        double remaining = Target - Position;
        double fraction = 1 - Math.Exp(-Math.Clamp(seconds, 0, 0.05) / TimeConstant);
        Position += remaining * fraction;
        if (Math.Abs(Target - Position) < SettleDistance)
        {
            Position = Target;
            Active = false;
        }
        return Position;
    }

    public void Reset(double offset)
    {
        Position = Target = offset;
        Active = false;
    }
}
