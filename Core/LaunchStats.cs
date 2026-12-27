namespace WindowsDock.Core;

using WindowsDock.Interop;

internal sealed record LaunchStat(string Key, int Count, long LastUtcTicks);

/// <summary>
/// 本地启动计数：应用面板"建议"行（最近 / 常用）的唯一数据来源。
///
/// 只记"哪个应用、几次、最近一次什么时候"，存在 <c>launch-stats.json</c>（和 config.json 同目录，
/// 但单独一个文件 —— 启动是高频动作，不该每次都重写用户的主配置）。不上传、不联网。
/// 键用应用身份（exe 路径，其次是 AUMID），所以从 Dock 点和从启动台点算同一个应用。
/// </summary>
internal static class LaunchStats
{
    const int MaxEntries = 512;
    /// <summary>排序分的半衰期（天）：越久没用越靠后。</summary>
    const double HalfLifeDays = 14;

    static readonly object Gate = new();        // 守 _table / 版本号
    static readonly object WriteGate = new();   // 让两次写盘排队，别同时写同一个临时文件
    static Dictionary<string, LaunchStat>? _table;
    static bool _flushQueued;
    // 版本号：表每改一次 +1。写盘按版本排队：先序列化后落盘不是原子的，没有它的话上一轮排队的写盘
    // 可能带着旧快照晚于新一轮落盘，把文件覆盖回去（整套测试并跑时偶发复现）。
    static int _version, _writtenVersion;

    static string FilePath => Path.Combine(DockConfig.Folder, "launch-stats.json");

    sealed class FileShape
    {
        public int Version { get; set; } = 1;
        public List<LaunchStat> Items { get; set; } = [];
    }

    /// <summary>一条 Dock / 启动台目标对应的计数键（exe 路径 → AUMID → 原字符串；网页应用用小写网址）。</summary>
    public static string Key(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return "";
        string text = target.Trim();
        if (text.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return text.ToLowerInvariant();
        var identity = AppIdentity.FromTarget(text);
        return identity.ExePath ?? identity.Aumid ?? text;
    }

    /// <summary>启动成功后记一次。写盘放到线程池，调用方（UI 线程）不等。</summary>
    public static void Note(string? target)
    {
        string key = Key(target);
        if (key.Length == 0) return;
        lock (Gate)
        {
            var table = LoadLocked();
            table.TryGetValue(key, out var previous);
            table[key] = new LaunchStat(key, (previous?.Count ?? 0) + 1, DateTime.UtcNow.Ticks);
            if (table.Count > MaxEntries)
            {
                // 先淘汰没记过次数的，再按最久没用
                foreach (var gone in table.Values.OrderBy(s => s.Count).ThenBy(s => s.LastUtcTicks)
                             .Take(table.Count - MaxEntries).Select(s => s.Key).ToList())
                    table.Remove(gone);
            }
            _version++;
            if (_flushQueued) return;
            _flushQueued = true;
        }
        _ = Task.Run(Flush);
    }

    /// <summary>建议行的排序分：次数为主，越久没用越衰减（<see cref="HalfLifeDays"/> 天半衰）。</summary>
    public static double Score(int count, TimeSpan age) => count / (1 + age.TotalDays / HalfLifeDays);

    /// <summary>
    /// 最近 / 常用的前 <paramref name="count"/> 个（返回目标键，按分从高到低）。
    /// 正在运行的应用（<paramref name="running"/>，exe 路径或 AUMID）当作"最近在用"：
    /// 排序时按"启动过 <see cref="RunningBonus"/> 次、刚刚用过"计分 —— 这样第一次打开面板、
    /// 还没有任何启动记录时，建议行就是现在开着的这几个，而不是空的（用户 2026-12-27：
    /// "优先展示的 5 个一定是我最常用的 5 个"）。
    /// </summary>
    public const int RunningBonus = 3;
    public static List<string> Top(int count, IReadOnlyCollection<string>? running = null)
    {
        if (count <= 0) return [];
        var now = DateTime.UtcNow;
        var live = new HashSet<string>(running ?? [], StringComparer.OrdinalIgnoreCase);
        lock (Gate)
        {
            var table = LoadLocked();
            // 候选 = 有记录的 + 正在运行但还没记录的（后者只在这里参与排序，不写进表）
            var candidates = table.Values.Select(s => s.Key).Concat(live.Where(key => !table.ContainsKey(key)));
            return candidates
                .Select(key => table.TryGetValue(key, out var stat)
                    ? (Key: key, Score: ScoreFor(stat.Count, now - new DateTime(stat.LastUtcTicks, DateTimeKind.Utc), live.Contains(key)))
                    : (Key: key, Score: ScoreFor(0, TimeSpan.Zero, isRunning: true)))
                .Where(s => s.Score > 0)
                .OrderByDescending(s => s.Score).ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                .Take(count).Select(s => s.Key).ToList();
        }
    }

    /// <summary>排序分：次数为主、越久没用越衰减；正在运行的按"启动过 <see cref="RunningBonus"/> 次、刚刚用过"计。</summary>
    public static double ScoreFor(int count, TimeSpan age, bool isRunning) =>
        isRunning ? Score(count + RunningBonus, TimeSpan.Zero) : Score(count, age);

    /// <summary>当前有可见顶层窗口的应用（计数键：exe 路径，其次是 AUMID）。只读枚举，后台线程调用。</summary>
    public static List<string> RunningApps()
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT) != hwnd) return true;
                var identity = AppIdentity.FromWindow(hwnd, NativeMethods.GetClassName(hwnd));
                var key = identity.ExePath ?? identity.Aumid;
                if (!string.IsNullOrEmpty(key) && !IsShellHost(key)) keys.Add(key);
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Reading the running apps for suggestions");
        }
        return keys.ToList();
    }

    /// <summary>外壳 / 系统进程不算"用户正在用的应用"（资源管理器窗口、WindowsDock 自己、输入法宿主…）。</summary>
    static bool IsShellHost(string key) =>
        key.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\WindowsDock.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\TextInputHost.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\SearchHost.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\LockApp.exe", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith(@"\taskmgr.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>把这个键对应的计数清掉（测试 / 以后做"清除此记录"用）。</summary>
    public static void Forget(string key)
    {
        lock (Gate)
        {
            if (!LoadLocked().Remove(key)) return;
            _version++;
            _flushQueued = true;
        }
        _ = Task.Run(Flush);
    }

    /// <summary>把还没落盘的改动写盘（正常由 <see cref="Note"/> 自动触发）。</summary>
    public static void Flush()
    {
        string json, path;
        int version;
        lock (Gate)
        {
            _flushQueued = false;
            if (_writtenVersion >= _version) return;   // 没有新改动
            version = _version;
            path = FilePath;   // 写回序列化时的那个目录（测试会切目录；正式环境它从不变）
            try { json = System.Text.Json.JsonSerializer.Serialize(new FileShape { Items = LoadLocked().Values.ToList() }); }
            catch (Exception ex) { Log.Error(ex, "Serializing launch statistics"); return; }
        }
        lock (WriteGate)
        {
            lock (Gate)
            {
                // 排队期间已经有一版更新的写完了：这份是旧的，丢掉
                if (_writtenVersion >= version) return;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // 先写临时文件再替换：写一半断电也不会留下一份读不出来的计数
                File.WriteAllText(path + ".tmp", json);
                File.Move(path + ".tmp", path, overwrite: true);
                lock (Gate) { if (_writtenVersion < version) _writtenVersion = version; }
            }
            catch (Exception ex)
            {
                // 计数丢了只影响建议行，不影响启动；记一条就够
                Log.Error(ex, "Writing launch statistics");
            }
        }
    }

    static Dictionary<string, LaunchStat> LoadLocked()
    {
        if (_table is not null) return _table;
        var table = new Dictionary<string, LaunchStat>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(FilePath))
            {
                var shape = System.Text.Json.JsonSerializer.Deserialize<FileShape>(File.ReadAllText(FilePath));
                if (shape?.Items is { } items)
                    foreach (var stat in items)
                        if (!string.IsNullOrEmpty(stat.Key) && stat.Count > 0)
                            table[stat.Key] = stat;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Reading launch statistics");
        }
        _table = table;
        // 版本号只增不减（重新读盘也不归零，否则上一轮排队的旧写盘会带着"更大的版本号"晚到）；
        // 刚读进来的就是盘上的那一版，所以从"已写到当前版本"起步。
        _writtenVersion = _version;
        return table;
    }

    /// <summary>测试用：丢掉内存里的表，下一次重新读盘。</summary>
    internal static void ResetForTests()
    {
        lock (Gate) { _table = null; _flushQueued = false; }
    }
}
