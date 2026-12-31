using System.Runtime.CompilerServices;
using System.Windows;
using WindowsDock.Core;
using WindowsDock.UI;

namespace WindowsDock;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // 环境里的 ELECTRON_RUN_AS_NODE 会让 Electron 应用以纯 Node 模式跑：不建窗口、立刻退出 0。
        // 外壳若是从 Node 工具链的终端里拉起来的，这条变量会一直跟着它，再传给每一个子进程 ——
        // 表现就是"从 Dock 点 ZCode / 智谱清言没反应"（2026-11-22 实测：带它启动 exit 0，去掉就正常）。
        // 这里先记录再清掉，免得外壳把会话环境原样转交给应用。
        string? electronNode = Environment.GetEnvironmentVariable("ELECTRON_RUN_AS_NODE");
        if (!string.IsNullOrEmpty(electronNode))
        {
            Environment.SetEnvironmentVariable("ELECTRON_RUN_AS_NODE", null);
            Log.Info($"Environment: ELECTRON_RUN_AS_NODE={electronNode} inherited - cleared for child processes");
        }

        // 自测与验收入口：只开启动台，不建 Dock。
        if (args.FirstOrDefault() == "--launchpad") return LaunchpadWindow.RunStandalone();
        if (CommandLine.Run(args) is int code) return code;
        return RunDock();
    }

    /// <summary>
    /// 关掉 WPF 的 D3D9 硬件渲染，改走软件光栅。
    /// 实测硬件渲染会为分层窗口/位图挂上大量 WRITECOMBINE 原生表面（主进程约 94 MB，独立启动台约 78 MB），
    /// 关掉后私有内存立降 50–90 MB，界面绘制结果不变。必须在任何窗口/视觉对象创建之前调用。
    /// </summary>
    internal static void UseSoftwareRendering() =>
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

    // Kept out of Main so command-line paths never load WPF.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunDock()
    {
        using var mutex = new Mutex(true, @"Local\WindowsDock.SingleInstance", out bool first);
        if (!first) return 0;
        UseSoftwareRendering();
        return new App().Run();
    }
}

internal sealed class App : Application
{
    DockWindow? _dock;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Unhandled exception");
            args.Handled = true;
        };
        // Keep a record of fatal crashes that bypass the dispatcher handler.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) Log.Error(ex, "Fatal error");
        };

        // Started at sign-in, possibly before Explorer has its taskbar: the notification icon and the Dock's app bar need it.
        if (AutoStart.IsAutoStartLaunch) WaitForExplorer();

        Theme.Refresh();
        var config = DockConfig.LoadOrCreate();
        Theme.SetMode(config.Settings.Theme);
        Loc.Init(config.Settings.Language);
        UI.GlassStyle.Configure(config.Settings.DockGlassTransparency, config.Settings.DockRimStrength, config.Settings.DockRimGradient, config.Settings.DockEndThicknessFade, config.Settings.DockEndThicknessGradient);
        UI.TintFader.PeriodMs = config.Settings.GlassTransitionMs;
        if (GlassMonitor.Enabled)
            GlassMonitor.Note($"config theme={config.Settings.Theme} systemDark={Theme.IsDark} transparency={config.Settings.DockGlassTransparency} rim={config.Settings.DockRimStrength} rimGradient={config.Settings.DockRimGradient} thicknessFade={config.Settings.DockEndThicknessFade} thicknessGradient={config.Settings.DockEndThicknessGradient} transitionMs={config.Settings.GlassTransitionMs}");
        // 自启的真相在设置里：开着就补 Run 键/登录任务，关着就把残留清掉。后台对账，不阻塞首帧窗口。
        AutoStart.ReconcileAsync(config.Settings.StartWithWindows);

        // 玻璃是压在图标下面的一扇分层窗口（液态副本 + 墨水层）：先显示背板，主窗口拿它当 owner 压在它上面。
        var backdrop = new BackdropWindow();
        backdrop.Show();
        _dock = new DockWindow(config, backdrop);
        _dock.Show();
        if (config.WelcomeTourPending && !AutoStart.IsAutoStartLaunch && !config.IsDegradedUnsaved)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                new Action(_dock.ShowWelcomeTourIfPending));
    }

    static void WaitForExplorer()
    {
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (TaskbarState.FindExplorerTray() == IntPtr.Zero && DateTime.UtcNow < deadline) Thread.Sleep(200);
        Thread.Sleep(500); // let it finish drawing its taskbar
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Always release the Dock's app-bar reservation, timers and hooks.
        _dock?.ReleaseShell();
        base.OnExit(e);
    }
}
