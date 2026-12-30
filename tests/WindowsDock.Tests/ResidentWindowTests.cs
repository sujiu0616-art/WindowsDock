using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using WindowsDock.Core;
using WindowsDock.UI;

namespace WindowsDock.Tests;

/// <summary>
/// 常驻窗口（玻璃背板、灵动岛）不接受外部关闭：Alt+F4、taskkill 最后都会变成 <c>Window.Close()</c>。
/// 2026-12-26 的坑：Dock 主窗口被 Alt+F4 关掉后图标没了、背板还在、进程不退，屏幕上剩一条空玻璃板。
/// 窗口都不 Show，就不会在桌面上冒出任何东西；关闭被拒时 WPF 也不会建窗口句柄。
/// </summary>
public class ResidentWindowTests
{
    [Fact]
    public void Backdrop_refuses_close() => OnSta(() =>
    {
        var window = new BackdropWindow();
        bool closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();

        Assert.False(closed);
    });

    [Fact]
    public void Island_refuses_close_unless_the_dock_retracts_it() => OnSta(() =>
    {
        using var media = new SmtcMediaService(Dispatcher.CurrentDispatcher);
        var window = new MusicIslandWindow(media);
        bool closed = false;
        window.Closed += (_, _) => closed = true;

        window.Close();          // 外部关闭（Alt+F4 / WM_CLOSE）：Dock 还握着它的引用，必须关不掉
        Assert.False(closed);

        window.CloseForGood();   // Dock 自己收掉它（设置里关掉灵动岛 / 退出）
        Assert.True(closed);
    });

    /// <summary>WPF 对象只在自己那条线程上用；开一条 STA 线程跑完再回去断言。</summary>
    static void OnSta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "STA window test timed out");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
