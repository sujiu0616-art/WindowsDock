using WindowsDock.Core;

namespace WindowsDock.Tests;

/// <summary>启动台「文件」页：按文件类型分组、组内按名称排序；只读扫描，不改动桌面文件。</summary>
public class DesktopFilesTests
{
    [Theory]
    [InlineData("report.zip", false, "Archives")]
    [InlineData("clip.mp4", false, "Video")]
    [InlineData("photo.png", false, "Images")]
    [InlineData("song.mp3", false, "Audio")]
    [InlineData("notes.docx", false, "Documents")]
    [InlineData("main.cs", false, "Code")]
    [InlineData("setup.msi", false, "Installers")]
    [InlineData("mystery.xyz", false, "Other")]
    [InlineData("README", false, "Other")]
    [InlineData("My Folder", true, "Folders")]
    public void Files_are_grouped_by_extension(string name, bool isFolder, string expected) =>
        Assert.Equal(expected, DesktopFiles.KindOf(name, isFolder).ToString());

    [Fact]
    public void Folders_come_first_and_each_kind_has_a_display_name()
    {
        Assert.Equal(DesktopFileKind.Folders, DesktopFiles.KindOrder[0]);
        Assert.Equal(DesktopFiles.KindOrder.Length, Enum.GetValues<DesktopFileKind>().Length);
        foreach (var kind in DesktopFiles.KindOrder)
            Assert.False(string.IsNullOrWhiteSpace(DesktopFiles.DisplayName(kind)));
    }
}
