using System.Runtime.InteropServices;

namespace WindowsDock.Core;

/// <summary>The Recycle Bin: whether it holds anything, emptying it, and sending files to it.</summary>
internal static class RecycleBin
{
    public const string ShellPath = "shell:RecycleBinFolder";

    // Like SHFILEOPSTRUCT: packed to one byte only in 32-bit builds (with Pack = 1 the call fails with E_INVALIDARG
    // on x64, the bin looked empty and "Empty Recycle Bin" stayed disabled).
    [StructLayout(LayoutKind.Sequential)]
    struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size, i64NumItems;
    }

    // Packed to one byte only in 32-bit builds; this app is 64-bit.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHQueryRecycleBin(string? rootPath, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    /// <summary>
    /// Calls <paramref name="changed"/> (on a worker thread) whenever something is deleted to, restored from or
    /// emptied out of this user's bin on a fixed drive: the file system reports changes of the
    /// <c>$Recycle.Bin\&lt;SID&gt;</c> folders by itself, nothing is polled and sleeping disks stay asleep.
    /// </summary>
    public static Watch WatchChanges(Action changed)
    {
        var watchers = new List<FileSystemWatcher>();
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        if (sid is null) return new Watch(watchers);
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var folder = Path.Combine(drive.RootDirectory.FullName, "$Recycle.Bin", sid);
                if (!Directory.Exists(folder)) continue;
                var watcher = new FileSystemWatcher(folder)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    InternalBufferSize = 4096,
                };
                watcher.Created += (_, _) => changed();
                watcher.Deleted += (_, _) => changed();
                watcher.Renamed += (_, _) => changed();
                watcher.Error += (_, _) => changed(); // buffer overflow: just look again
                watcher.EnableRaisingEvents = true;
                watchers.Add(watcher);
            }
            catch (Exception ex)
            {
                Log.Error(ex, $"Watching the Recycle Bin on {drive.Name}");
            }
        }
        return new Watch(watchers);
    }

    public sealed class Watch(List<FileSystemWatcher> watchers) : IDisposable
    {
        public int Drives => watchers.Count;

        public void Dispose()
        {
            foreach (var w in watchers) w.Dispose();
            watchers.Clear();
        }
    }

    /// <summary>Whether the bin holds nothing. It looks at every drive (several milliseconds): call it off the UI thread.</summary>
    public static bool IsEmpty
    {
        get
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref info) != 0 || info.i64NumItems == 0;
        }
    }

    /// <summary>Empties the bin. Windows asks for confirmation first.</summary>
    public static void Empty(IntPtr owner) => SHEmptyRecycleBin(owner, null, 0);

    /// <summary>Moves files and folders to the Recycle Bin (they can be restored from there).</summary>
    public static void Recycle(IEnumerable<string> paths, IntPtr owner)
    {
        // FOF_ALLOWUNDO sends to the bin; Windows' own progress and error dialogs stay, the files are real.
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = 3, // FO_DELETE
            pFrom = string.Join('\0', paths) + "\0\0",
            fFlags = 0x0040,
        };
        int result = SHFileOperation(ref op);
        Log.Info($"Recycle Bin: {paths.Count()} items, SHFileOperation returned {result}{(op.fAnyOperationsAborted != 0 ? " (aborted)" : "")}");
    }
}
