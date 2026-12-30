using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace WindowsDock.Core;

/// <summary>
/// 启动台图标磁盘缓存的增量预热，专门在独立子进程 <c>--prewarm-icons</c> 里跑。
///
/// 为什么不放主进程：扫 <c>shell:AppsFolder</c> 会触发 Windows MRT 解析 <c>.pri</c> 常驻约 90 MB 原生缓存，
/// 加上 6 线程解图与 Squircle 的像素缓冲，主进程私有字节会被永久抬高。放到短命子进程里，
/// 这些一次性开销随进程退出全部归还，只留下 <c>%APPDATA%\WindowsDock\icon-cache</c> 里的 PNG。
///
/// 增量：磁盘缓存命中就直接返回，只补缺的那几张；完成标记记下缓存版本、主题和条目数，
/// 下次启动或升级后条目数变了才再拉一次子进程。
/// </summary>
internal static class IconPrewarm
{
    /// <summary>完成标记放在 icon-cache 目录里，IconCache.Trim 只删 *.png，不会碰它。</summary>
    const string MarkerName = "prewarm.done";
    const int DelayAfterStartupSeconds = 5;
    const int DecodeParallelism = 6;

    static string MarkerPath => Path.Combine(AppPaths.Home, "icon-cache", MarkerName);

    /// <summary>标记是否仍对应当前缓存版本 / 主题 / 应用数量 / 图标解码像素尺寸（纯函数，便于单测）。</summary>
    internal static bool MarkerMatches(string? content, int version, bool dark, int entryCount, int iconPixels) =>
        string.Equals(content?.Trim(), $"v{version}|{(dark ? "d" : "l")}|{entryCount}|{iconPixels}", StringComparison.Ordinal);

    /// <summary>主进程启动后判断是否需要拉起预热子进程；失败只记日志，绝不影响 Dock。</summary>
    public static void LaunchIfNeeded()
    {
        try
        {
            LaunchpadModel.SetTargetDisplay();
            int count = LaunchpadModel.LoadCached()?.Count ?? 0;
            string? marker = File.Exists(MarkerPath) ? File.ReadAllText(MarkerPath) : null;
            if (MarkerMatches(marker, IconCache.Version, Theme.IsDark, count, LaunchpadModel.IconSize)) return;
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            var psi = new ProcessStartInfo(exe, "--prewarm-icons")
            {
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            Log.Info($"IconPrewarm: spawned child process (cached={count}, marker={marker?.Trim() ?? "none"})");
        }
        catch (Exception ex)
        {
            Log.Info($"IconPrewarm: could not start child process: {ex.Message}");
        }
    }

    /// <summary>Dock 启动完成后排一次空闲延迟，趁首帧已稳再触发预热。</summary>
    public static void ScheduleAfterStartup(System.Windows.Threading.Dispatcher dispatcher)
    {
        dispatcher.BeginInvoke(new Action(() =>
        {
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(DelayAfterStartupSeconds),
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                LaunchIfNeeded();
            };
            timer.Start();
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>子进程入口：扫一遍启动台条目，只补磁盘图标缓存里缺的那几张。</summary>
    public static int Run()
    {
        long started = Environment.TickCount64;
        try
        {
            Theme.Refresh();
            var config = DockConfig.LoadOrCreate();
            Theme.SetMode(config.Settings.Theme);
            LaunchpadModel.SetTargetDisplay();

            var entries = LaunchpadModel.Scan();
            // 分类放在子进程里算（要读 FileVersionInfo / 注册表，主进程算会拖慢首次打开）；
            // 结果随条目一起写进 launchpad-cache.json，主进程 LoadCached 直接恢复。
            LaunchpadModel.Classify(entries, config);
            // 顺手落一份应用列表缓存：首次按 F4 直接走 LoadCached 秒显，不必等后台 Scan。
            LaunchpadModel.SaveCache(entries);
            int cachedBefore = CountPngs();
            int ready = 0, failed = 0;
            var options = new ParallelOptions { MaxDegreeOfParallelism = DecodeParallelism };
            Parallel.ForEach(entries, options, entry =>
            {
                // 网站图标由 WebApps 自己管理，不占安装软件的图标缓存。
                if (entry.IsWebApp) return;
                try
                {
                    // AdjustIcon 走 Icons.For 三层缓存：磁盘命中直接返回，未命中解图后自动 IconCache.Save。
                    // 产出的 ImageSource 随子进程退出释放，主 Dock 内存零增加。
                    if (LaunchpadModel.AdjustIcon(entry, config) is null) Interlocked.Increment(ref failed);
                    else Interlocked.Increment(ref ready);
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref failed);
                    Log.Error(ex, $"Prewarming icon of {entry.Shortcut}");
                }
            });

            Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
            File.WriteAllText(MarkerPath, $"v{IconCache.Version}|{(Theme.IsDark ? "d" : "l")}|{entries.Count}|{LaunchpadModel.IconSize}");
            int added = Math.Max(0, CountPngs() - cachedBefore);
            Log.Info($"IconPrewarm: {entries.Count} entries, {ready} icon(s) ready ({added} new on disk, {failed} failed) in {Environment.TickCount64 - started}ms");
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Prewarming launchpad icons");
            return 1;
        }
    }

    static int CountPngs()
    {
        try { return Directory.GetFiles(Path.Combine(AppPaths.Home, "icon-cache"), "*.png").Length; }
        catch (Exception) { return 0; }
    }
}
