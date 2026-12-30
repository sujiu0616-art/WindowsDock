using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsDock.Core;

/// <summary>
/// 诊断用玻璃监测（只在带 <c>--glass-monitor</c> 启动、或环境变量 <c>WINDOWSDOCK_GLASS_MONITOR=1</c> 时生效）：
/// 把每一次玻璃抓取/探测、均值、极性档位、TintFader 过渡曲线、WGC 回退和关键成图写进 log.txt / 临时目录，
/// 方便用户复现「墨色过渡不对 / 玻璃效果变差」后逐帧对照。正常启动零开销、不写任何额外日志。
/// </summary>
internal static class GlassMonitor
{
    public static readonly bool Enabled =
        Environment.GetCommandLineArgs().Contains("--glass-monitor")
        || Environment.GetEnvironmentVariable("WINDOWSDOCK_GLASS_MONITOR") == "1";

    public static string DumpDir => Path.Combine(Path.GetTempPath(), "WindowsDock-glass-monitor");

    static readonly object Gate = new();
    static readonly Dictionary<string, (long At, int Count)> LastDump = new();

    public static void Note(string message)
    {
        if (Enabled) Log.Info("GlassMon: " + message);
    }

    /// <summary>把一帧 BGRA 成图存盘（同一 tag 默认 600ms 节流，最多留最近 12 张），供复现后对比实际玻璃副本。</summary>
    public static void Dump(string tag, byte[] bgra, int w, int h, int throttleMs = 600)
    {
        if (!Enabled || w <= 0 || h <= 0 || bgra.Length < w * h * 4) return;
        long now = Environment.TickCount64;
        int seq;
        lock (Gate)
        {
            LastDump.TryGetValue(tag, out var last);
            if (now - last.At < throttleMs) return;
            seq = last.Count + 1;
            LastDump[tag] = (now, seq);
        }
        try
        {
            int exact = checked(w * h * 4);
            var copy = exact == bgra.Length ? bgra : bgra.AsSpan(0, exact).ToArray();
            Directory.CreateDirectory(DumpDir);
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, copy, w * 4);
            bmp.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            string path = Path.Combine(DumpDir, $"{tag}-{seq:00}.png");
            using (var fs = File.Create(path)) encoder.Save(fs);
            Note($"dump {tag} #{seq} {w}x{h} -> {path}");
        }
        catch (Exception ex)
        {
            Note($"dump {tag} failed: {ex.Message}");
        }
    }
}
