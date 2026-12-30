namespace WindowsDock.Core;

/// <summary>Dock 点击完成后决定是否执行操作。</summary>
internal static class DockClickPolicy
{
    public static bool ShouldInvoke(bool isStart, int clickCount, bool sameItem, bool dragging) =>
        !dragging && sameItem && (isStart ? clickCount == 1 : clickCount >= 2);
}
