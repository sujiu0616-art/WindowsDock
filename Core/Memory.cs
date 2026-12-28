using System.Runtime;
using System.Runtime.InteropServices;

namespace WindowsDock.Core;

/// <summary>
/// 内存收尾。区分两件事：
///   · EmptyWorkingSet 只把工作集里的页交出去，私有字节（Private Bytes）一点不减，下次用到还要 page-in 读回来；
///     长时间反复调只会让任务管理器的数字好看、让下一次交互容易卡，所以不再周期调用。
///   · 真正释放靠「先断开缓存引用 → 紧凑 GC 回收死对象 → HeapOptimizeResources 整理进程堆空闲页」。
///     HeapOptimizeResources 把原生堆已经空闲但还占着提交的页还给系统（不强制换出热代码页）。
/// </summary>
internal static class Memory
{
    const int HeapOptimizeResources = 3;

    [StructLayout(LayoutKind.Sequential)]
    struct HEAP_OPTIMIZE_RESOURCES_INFORMATION
    {
        public uint Version;
        public uint Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool HeapSetInformation(IntPtr heapHandle, int infoClass, ref HEAP_OPTIMIZE_RESOURCES_INFORMATION info, uint size);

    [DllImport("kernel32.dll")]
    static extern int GetProcessHeaps(int numHeaps, IntPtr[]? processesHeaps);

    /// <summary>整理所有进程原生堆，把已空闲的原生堆页交还系统（对应 Smooth 空闲时的 give_back）。</summary>
    public static void OptimizeHeap()
    {
        try
        {
            int count = GetProcessHeaps(0, null);
            IntPtr[] heaps = count > 0 ? new IntPtr[count] : [IntPtr.Zero];
            int got = GetProcessHeaps(heaps.Length, heaps);
            if (got <= 0 || got > heaps.Length) heaps = [IntPtr.Zero];

            var info = new HEAP_OPTIMIZE_RESOURCES_INFORMATION { Version = 1, Flags = 0 };
            uint size = (uint)Marshal.SizeOf<HEAP_OPTIMIZE_RESOURCES_INFORMATION>();
            foreach (IntPtr heap in heaps)
            {
                // HeapOptimizeResources 在 Vista+ 也接受普通堆句柄；个别堆不支持时忽略该次返回值。
                HeapSetInformation(heap, HeapOptimizeResources, ref info, size);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Optimizing the process heap");
        }
    }

    /// <summary>
    /// 一次紧凑 GC 再整理堆：只给"大批对象引用已经断开"的时刻用（如启动台关闭后的延迟清理），
    /// 不在每 20 秒的空闲轮询里空跑。调用方负责放到后台线程，避免阻塞 UI。
    /// 注意：compacting=true 只压小对象堆；像素 byte[] 常超过 85KB 落在大对象堆，必须显式 CompactOnce 才会压 LOH。
    /// </summary>
    public static void Compact()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Compacting the managed heap");
        }
        OptimizeHeap();
    }
}
