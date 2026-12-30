namespace WindowsDock.Core;

internal enum DockWindowAction { Launch, Activate, Minimize }

/// <summary>窗口按最近使用顺序排列，点击正在前台的应用时选择最小化或切换。</summary>
internal static class DockWindowSelection
{
    public static (DockWindowAction Action, int Index) Choose(int count, bool foregroundAmongWindows) =>
        count <= 0 ? (DockWindowAction.Launch, -1) :
        !foregroundAmongWindows ? (DockWindowAction.Activate, 0) :
        count == 1 ? (DockWindowAction.Minimize, 0) : (DockWindowAction.Activate, count - 1);
}
