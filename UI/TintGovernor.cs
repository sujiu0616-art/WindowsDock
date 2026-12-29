namespace WindowsDock.UI;

/// <summary>
/// 背后亮度 → 玻璃墨水档位。2026-12-30 用户明确「不需要锁存，不存在这个问题」：
/// 不再做静默窗口/冷却/目标锁存，亮度映射出的目标直接交出去，由 TintFader 的 1.4s 临界阻尼
/// 从当前值平滑续接过去；只留 2 档死区，避免测量噪声让目标在两档之间来回跳。
/// </summary>
internal sealed class TintGovernor
{
    const int DeadbandLevels = 2;

    int _level;

    public int Level => _level;

    public void Reset(int level) => _level = level;

    public int Step(double backdropLuma, long nowMs)
    {
        int raw = GlassStyle.TintLevel(backdropLuma);
        if (Math.Abs(raw - _level) >= DeadbandLevels) _level = raw;
        return _level;
    }
}
