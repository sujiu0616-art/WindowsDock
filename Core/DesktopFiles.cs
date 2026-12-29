using System.IO;
using System.Windows.Media;

namespace WindowsDock.Core;

/// <summary>桌面文件的类型分组顺序（文件夹 → 压缩包 → 视频 → 图片 → 音频 → 文档 → 代码 → 安装包 → 其他）。</summary>
internal enum DesktopFileKind
{
    Folders,
    Archives,
    Video,
    Images,
    Audio,
    Documents,
    Code,
    Installers,
    Other,
}

/// <summary>
/// 启动台「文件」页的数据源：只读扫描用户桌面上的普通文件与文件夹（不移动、不重命名、不删除任何用户文件），
/// 排除快捷方式等桌面图标与系统/临时文件，按文件类型分组、组内按名称排序。
/// </summary>
internal static class DesktopFiles
{
    public static readonly DesktopFileKind[] KindOrder =
    [
        DesktopFileKind.Folders,
        DesktopFileKind.Archives,
        DesktopFileKind.Video,
        DesktopFileKind.Images,
        DesktopFileKind.Audio,
        DesktopFileKind.Documents,
        DesktopFileKind.Code,
        DesktopFileKind.Installers,
        DesktopFileKind.Other,
    ];

    public static string DisplayName(DesktopFileKind kind) => Loc.T(kind switch
    {
        DesktopFileKind.Folders => "Folders",
        DesktopFileKind.Archives => "Archives",
        DesktopFileKind.Video => "Video",
        DesktopFileKind.Images => "Images",
        DesktopFileKind.Audio => "Audio",
        DesktopFileKind.Documents => "Documents",
        DesktopFileKind.Code => "Code",
        DesktopFileKind.Installers => "Installers",
        _ => "Other Files",
    });

    /// <summary>桌面"图标"：应用快捷方式与网页快捷方式不收进文件页（它们已经在应用页里）。</summary>
    static readonly HashSet<string> IconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".appref-ms", ".website",
    };

    /// <summary>系统/临时文件噪音，不进文件页。</summary>
    static readonly HashSet<string> NoiseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini", "thumbs.db", ".ds_store", "iconcache.db",
    };

    static readonly HashSet<string> ArchiveExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso", ".cab", ".zst", ".lz4",
    };
    static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".ts", ".mpg", ".mpeg", ".3gp",
    };
    static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg", ".tif", ".tiff", ".heic", ".psd", ".ico",
    };
    static readonly HashSet<string> AudioExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".wma", ".opus", ".aiff", ".mid", ".midi",
    };
    static readonly HashSet<string> DocumentExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".txt", ".md", ".rtf", ".odt", ".epub", ".xps",
        ".xls", ".xlsx", ".csv", ".ods", ".ppt", ".pptx", ".odp", ".vcf", ".eml",
    };
    static readonly HashSet<string> CodeExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".py", ".js", ".ts", ".jsx", ".tsx", ".json", ".xml", ".yaml", ".yml", ".toml", ".ini",
        ".html", ".htm", ".css", ".scss", ".sql", ".sh", ".ps1", ".bat", ".cmd", ".cpp", ".h", ".hpp",
        ".c", ".java", ".go", ".rs", ".rb", ".php", ".kt", ".swift", ".ipynb", ".log", ".sln", ".csproj",
    };
    static readonly HashSet<string> InstallerExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".appx", ".apk", ".dmg", ".pkg", ".deb", ".rpm",
    };

    public static DesktopFileKind KindOf(string name, bool isFolder)
    {
        if (isFolder) return DesktopFileKind.Folders;
        string ext = Path.GetExtension(name);
        if (ArchiveExt.Contains(ext)) return DesktopFileKind.Archives;
        if (VideoExt.Contains(ext)) return DesktopFileKind.Video;
        if (ImageExt.Contains(ext)) return DesktopFileKind.Images;
        if (AudioExt.Contains(ext)) return DesktopFileKind.Audio;
        if (DocumentExt.Contains(ext)) return DesktopFileKind.Documents;
        if (CodeExt.Contains(ext)) return DesktopFileKind.Code;
        if (InstallerExt.Contains(ext)) return DesktopFileKind.Installers;
        return DesktopFileKind.Other;
    }

    static bool IsSkipped(string name, FileAttributes attrs)
    {
        if (NoiseNames.Contains(name) || name.StartsWith('~') || name.StartsWith('.')) return true;
        if ((attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0) return true;
        if (IconExtensions.Contains(Path.GetExtension(name))) return true;
        return false;
    }

    /// <summary>只读扫描桌面；图标按 shell 原貌裁成 squircle，按类型与名称排好序。</summary>
    public static List<LaunchpadEntry> Scan(int iconSize, CancellationToken token = default)
    {
        var result = new List<LaunchpadEntry>();
        string desktop;
        try { desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); }
        catch (Exception ex) { Log.Error(ex, "Locating the Desktop folder"); return result; }
        if (string.IsNullOrWhiteSpace(desktop) || !Directory.Exists(desktop)) return result;

        FileSystemInfo[] items;
        try
        {
            items = new DirectoryInfo(desktop).GetFileSystemInfos();
        }
        catch (Exception ex)
        {
            Log.Error(ex, $"Reading Desktop files from {desktop}");
            return result;
        }

        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            bool isFolder = item is DirectoryInfo;
            if (IsSkipped(item.Name, item.Attributes)) continue;
            string display = isFolder ? item.Name : Path.GetFileNameWithoutExtension(item.Name);
            if (string.IsNullOrWhiteSpace(display)) display = item.Name;

            var entry = new LaunchpadEntry(display, item.FullName, item.FullName)
            {
                FileKind = KindOf(item.Name, isFolder),
            };
            try
            {
                var raw = ShellItems.Icon(item.FullName, iconSize);
                if (raw is not null) entry.Icon = IconArt.Squircle(raw, iconSize, item.FullName, "raw");
            }
            catch (Exception ex) { Log.Error(ex, $"Reading Desktop icon for {item.FullName}"); }
            result.Add(entry);
        }

        result.Sort((a, b) =>
        {
            int byKind = ((int)(a.FileKind ?? DesktopFileKind.Other)).CompareTo((int)(b.FileKind ?? DesktopFileKind.Other));
            return byKind != 0 ? byKind : StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
        });
        return result;
    }

    /// <summary>
    /// 把桌面文件/文件夹移到回收站（和系统右键删除一致，可恢复；不永久删除）。失败返回 false 并记日志。
    /// </summary>
    public static bool Delete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else if (File.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else return false;
            Log.Info($"Launchpad: moved Desktop item to Recycle Bin: {path}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, $"Deleting Desktop item {path}");
            return false;
        }
    }

    /// <summary>用系统默认程序打开桌面文件，或在资源管理器中打开文件夹（只读启动，不改文件本身）。</summary>
    public static void Open(LaunchpadEntry entry)
    {
        string path = entry.Shortcut;
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path) ?? "",
            })?.Dispose();
        }
        catch (Exception ex) { Log.Error(ex, $"Opening Desktop file {path}"); }
    }
}
