using System.IO;
using System.Text.Json;
using WindowsDock.Core;

namespace WindowsDock.Tests;

// 走 HomeOverrideForTests 改全局数据目录，必须和其它改它的测试放在同一个不并行集合里。
[Collection("ConfigIo")]
public class LaunchStatsTests : IDisposable
{
    readonly string _dir;
    readonly string? _previousOverride;

    public LaunchStatsTests()
    {
        _previousOverride = DockConfig.HomeOverrideForTests;
        _dir = Path.Combine(Path.GetTempPath(), "windowsdock-stats-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        DockConfig.HomeOverrideForTests = _dir;
        LaunchStats.ResetForTests();
    }

    public void Dispose()
    {
        LaunchStats.ResetForTests();
        DockConfig.HomeOverrideForTests = _previousOverride;
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    static string File_ => Path.Combine(DockConfig.Folder, "launch-stats.json");

    [Fact]
    public void Each_launch_is_counted_and_survives_a_restart()
    {
        LaunchStats.Note(@"C:\apps\a.exe");
        LaunchStats.Note(@"C:\apps\A.EXE");     // 同一个程序：计数键不分大小写
        LaunchStats.Flush();

        LaunchStats.ResetForTests();            // 下次启动：从盘上重新读
        Assert.Equal(new[] { @"C:\apps\a.exe" }, LaunchStats.Top(5));

        LaunchStats.Note(@"C:\apps\a.exe");
        LaunchStats.Flush();
        Assert.Contains("\"Count\":3", File.ReadAllText(File_));
    }

    [Fact]
    public void Top_orders_by_count_with_recent_use_outranking_old_use()
    {
        var now = DateTime.UtcNow;
        File.WriteAllText(File_, JsonSerializer.Serialize(new
        {
            Version = 1,
            Items = new[]
            {
                new LaunchStat("old", 5, now.AddDays(-120).Ticks),
                new LaunchStat("new", 2, now.Ticks),
                new LaunchStat("mid", 3, now.AddDays(-3).Ticks),
            },
        }));
        LaunchStats.ResetForTests();

        // 分 = 次数 / (1 + 天数/14)：mid 2.47、new 2.0、old 0.53
        Assert.Equal(new[] { "mid", "new" }, LaunchStats.Top(2));
        Assert.Equal(new[] { "mid", "new", "old" }, LaunchStats.Top(10));
        Assert.Empty(LaunchStats.Top(0));
    }

    [Fact]
    public void Running_apps_fill_the_suggestions_before_any_launch_was_counted()
    {
        // 第一次打开面板：没有任何启动记录，建议段也不能是空的（用户："优先展示的 5 个一定是我最常用的 5 个"）
        Assert.Empty(LaunchStats.Top(5));
        var live = LaunchStats.Top(5, new[] { @"C:\apps\a.exe", @"C:\apps\b.exe" });
        Assert.Equal(2, live.Count);
        Assert.Contains(@"C:\apps\a.exe", live);
        Assert.Contains(@"C:\apps\b.exe", live);

        // 运行中的加 3 次的份：有记录但不重要的（2 次）排在后面
        File.WriteAllText(File_, JsonSerializer.Serialize(new
        {
            Version = 1,
            Items = new[] { new LaunchStat(@"C:\apps\old.exe", 2, DateTime.UtcNow.Ticks) },
        }));
        LaunchStats.ResetForTests();
        var mixed = LaunchStats.Top(3, new[] { @"C:\apps\a.exe" });
        Assert.Equal(new[] { @"C:\apps\a.exe", @"C:\apps\old.exe" }, mixed);   // 3 > 2

        // 用得多的（10 次）还是排在只"开着"的前面
        File.WriteAllText(File_, JsonSerializer.Serialize(new
        {
            Version = 1,
            Items = new[] { new LaunchStat(@"C:\apps\old.exe", 10, DateTime.UtcNow.Ticks) },
        }));
        LaunchStats.ResetForTests();
        Assert.Equal(new[] { @"C:\apps\old.exe", @"C:\apps\a.exe" }, LaunchStats.Top(3, new[] { @"C:\apps\a.exe" }));
    }

    [Fact]
    public void Score_halves_every_fourteen_days()
    {
        Assert.Equal(10, LaunchStats.Score(10, TimeSpan.Zero));
        Assert.Equal(5, LaunchStats.Score(10, TimeSpan.FromDays(14)));
        Assert.Equal(2.5, LaunchStats.Score(10, TimeSpan.FromDays(42)));
    }

    [Fact]
    public void Keys_follow_the_app_identity()
    {
        Assert.Equal(@"C:\apps\a.exe", LaunchStats.Key(@"C:\apps\a.exe"));
        Assert.Equal("https://example.com/app", LaunchStats.Key("HTTPS://Example.com/App"));   // 网页应用：小写网址
        Assert.Equal("", LaunchStats.Key("   "));
    }

    [Fact]
    public void Empty_targets_are_ignored_and_forget_removes_an_entry()
    {
        LaunchStats.Note(null);
        LaunchStats.Note("");
        Assert.Empty(LaunchStats.Top(5));

        LaunchStats.Note(@"C:\apps\a.exe");
        LaunchStats.Note(@"C:\apps\b.exe");
        Assert.Equal(2, LaunchStats.Top(5).Count);

        LaunchStats.Forget(@"C:\apps\A.exe");
        LaunchStats.Flush();
        Assert.Equal(new[] { @"C:\apps\b.exe" }, LaunchStats.Top(5));
        LaunchStats.ResetForTests();
        Assert.Equal(new[] { @"C:\apps\b.exe" }, LaunchStats.Top(5));
    }
}
