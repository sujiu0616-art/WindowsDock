namespace WindowsDock.Core;

/// <summary>
/// 有总量上限的字节缓冲池，给玻璃截屏/探测这类几百 KB 到数 MB 的大缓冲用。
///
/// 不能用 <see cref="ArrayPool{T}.Shared"/>：它按桶永久保留，音乐岛约 800 KB × 4 张、
/// 展开后约 2 MB × 4 张，实测主进程里被它钉住 25 张 1 MB 数组（约 25 MB 常驻）。
/// 这里按 64 KB 取整分桶、每桶最多留 4 张、全进程总计最多留 4 MB，超出的交还 GC。
/// </summary>
internal static class BufferCache
{
    const int BucketStep = 64 * 1024;
    const int MaxPooledBytes = 4 * 1024 * 1024;
    const int MaxPerBucket = 4;

    static readonly object Gate = new();
    static readonly Dictionary<int, Stack<byte[]>> Pool = new();
    static int _pooledBytes;

    public static byte[] Rent(int bytes)
    {
        if (bytes <= 0) return [];
        int size = BucketSize(bytes);
        lock (Gate)
        {
            if (Pool.TryGetValue(size, out var stack) && stack.Count > 0)
            {
                _pooledBytes -= size;
                return stack.Pop();
            }
        }
        return new byte[size];
    }

    public static void Return(byte[]? buffer)
    {
        if (buffer is null || buffer.Length == 0) return;
        int size = buffer.Length;
        lock (Gate)
        {
            if (_pooledBytes + size > MaxPooledBytes) return;
            if (!Pool.TryGetValue(size, out var stack))
                Pool[size] = stack = new Stack<byte[]>();
            if (stack.Count >= MaxPerBucket) return;
            stack.Push(buffer);
            _pooledBytes += size;
        }
    }

    /// <summary>闲置清理时把池里留着的数组全部放掉（下次用再现分配），让紧凑 GC 能一起归还。</summary>
    public static int Trim()
    {
        lock (Gate)
        {
            int released = _pooledBytes;
            Pool.Clear();
            _pooledBytes = 0;
            return released;
        }
    }

    static int BucketSize(int bytes) => ((bytes + BucketStep - 1) / BucketStep) * BucketStep;
}
