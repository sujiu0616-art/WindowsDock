namespace WindowsDock.Core;

/// <summary>关闭启动台时按当前桌面状态恢复 Dock 的显隐请求。</summary>
internal static class LaunchpadCloseVisibility
{
    public static (bool Hide, bool LockOpen) Resolve(bool desktopNow, bool desktopBefore,
        bool previousHide, bool previousLock, bool autoHide, bool desktopOnly, bool maximized, bool hovered)
    {
        if (!desktopNow)
            return (autoHide || (desktopOnly && maximized) ? !hovered : false, false);
        if (desktopNow == desktopBefore) return (previousHide, previousLock);
        return (false, autoHide);
    }
}
