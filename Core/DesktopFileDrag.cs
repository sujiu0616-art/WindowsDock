using System.Windows;

namespace WindowsDock.Core;

internal static class DesktopFileDrag
{
    public static bool ExceedsThreshold(Point start, Point current, double horizontal, double vertical) =>
        Math.Abs(current.X - start.X) >= horizontal || Math.Abs(current.Y - start.Y) >= vertical;

    /// <summary>标准文件拖放包含磁盘路径，目标程序可自行决定是否接受。</summary>
    public static DataObject? CreateData(LaunchpadEntry entry)
    {
        if (!entry.IsDesktopFile || !(File.Exists(entry.Shortcut) || Directory.Exists(entry.Shortcut))) return null;
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, new[] { entry.Shortcut });
        return data;
    }
}
