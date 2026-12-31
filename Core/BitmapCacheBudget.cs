namespace WindowsDock.Core;

/// <summary>Byte budget for retained PrintWindow DIBs. Larger DIBs are used once.</summary>
internal static class BitmapCacheBudget
{
    public const long LimitBytes = 32L * 1024 * 1024;

    public static long BytesFor(int width, int height)
    {
        if (width <= 0 || height <= 0) return 0;
        long pixels = (long)width * height;
        // The crop-copy path uses int byte offsets.
        return pixels > int.MaxValue / 4 ? 0 : pixels * 4;
    }

    public static bool CanRetain(long bytes) => bytes > 0 && bytes <= LimitBytes;

    public static bool NeedsEviction(long retained, long incoming) =>
        CanRetain(incoming) && retained > LimitBytes - incoming;
}
