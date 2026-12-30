using System.IO;
using System.Windows;
using WindowsDock.Core;

namespace WindowsDock.Tests;

public class DesktopFileDragTests
{
    [Theory]
    [InlineData(2, 2, false)]
    [InlineData(4, 0, true)]
    [InlineData(0, -4, true)]
    public void Drag_starts_only_after_the_threshold(double x, double y, bool expected) =>
        Assert.Equal(expected, DesktopFileDrag.ExceedsThreshold(new Point(0, 0), new Point(x, y), 4, 4));

    [Fact]
    public void File_payload_contains_the_original_path_and_ignores_app_entries()
    {
        string path = Path.Combine(Path.GetTempPath(), $"windowsdock-drag-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, "test");
            var file = new LaunchpadEntry("File", path, path) { FileKind = DesktopFileKind.Documents };
            var data = DesktopFileDrag.CreateData(file);
            Assert.NotNull(data);
            Assert.Equal(new[] { path }, Assert.IsType<string[]>(data!.GetData(DataFormats.FileDrop)));
            Assert.Null(DesktopFileDrag.CreateData(new LaunchpadEntry("App", path)));
            File.Delete(path);
            Assert.Null(DesktopFileDrag.CreateData(file));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
