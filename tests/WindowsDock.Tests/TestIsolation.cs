using System.IO;
using System.Runtime.CompilerServices;

namespace WindowsDock.Tests;

/// <summary>
/// 没显式设置 WINDOWSDOCK_HOME 时把数据目录指到一次性临时目录：直接 `dotnet test` 不能往用户真实的
/// %APPDATA%\WindowsDock 里写图标缓存和日志（只靠文档约定太容易漏）。
/// </summary>
internal static class TestIsolation
{
    [ModuleInitializer]
    internal static void Init()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WINDOWSDOCK_HOME"))) return;
        string dir = Path.Combine(Path.GetTempPath(), $"windowsdock-tests-{Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("WINDOWSDOCK_HOME", dir);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(dir, recursive: true); } catch (Exception) { }
        };
    }
}
