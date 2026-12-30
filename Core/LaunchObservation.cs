namespace WindowsDock.Core;

internal enum LaunchObservation { Pending, WindowAppeared, ForegroundChanged, ProcessExited }

/// <summary>启动反馈区分窗口出现、前台交接与进程退出；未知进程状态继续等待。</summary>
internal static class LaunchObservationPolicy
{
    public static LaunchObservation Decide(bool windowAppeared, bool foregroundChanged, bool? processAlive) =>
        windowAppeared ? LaunchObservation.WindowAppeared :
        foregroundChanged ? LaunchObservation.ForegroundChanged :
        processAlive == false ? LaunchObservation.ProcessExited : LaunchObservation.Pending;
}
