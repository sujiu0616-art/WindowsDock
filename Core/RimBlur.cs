using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace WindowsDock.Core;

/// <summary>半径为 1 的边缘盒式模糊。不可用时由调用方使用通用模糊。</summary>
internal static class RimBlur
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<byte> Average(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c)
    {
        var zero = Vector128<byte>.Zero;
        // 对 0–765 的整数和，乘 21846 后取高 16 位与整除 3 相同。
        var mul = Vector128.Create((ushort)21846);
        var lo = Sse2.Add(Sse2.Add(Sse2.UnpackLow(a, zero).AsUInt16(), Sse2.UnpackLow(b, zero).AsUInt16()), Sse2.UnpackLow(c, zero).AsUInt16());
        var hi = Sse2.Add(Sse2.Add(Sse2.UnpackHigh(a, zero).AsUInt16(), Sse2.UnpackHigh(b, zero).AsUInt16()), Sse2.UnpackHigh(c, zero).AsUInt16());
        var result = Sse2.PackUnsignedSaturate(Sse2.MultiplyHigh(lo, mul).AsInt16(), Sse2.MultiplyHigh(hi, mul).AsInt16());
        return Sse2.Or(result, Vector128.Create(0xFF000000u).AsByte());
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static bool TryBlur(ReadOnlySpan<byte> src, Span<byte> dst, Span<byte> scratch, int w, int h, int radius)
    {
        if (!Sse2.IsSupported || radius != 1 || w <= 0 || h <= 0 || (long)w * h > int.MaxValue / 4) return false;
        int stride = w * 4, bytes = stride * h;
        if (src.Length < bytes || dst.Length < bytes || scratch.Length < bytes) return false;
        // 每遍先完成横向写入 scratch，再纵向写入 dst，边缘复制最近的像素。
        for (int pass = 0; pass < 3; pass++)
        {
            ReadOnlySpan<byte> input = pass == 0 ? src : dst;
            for (int y = 0; y < h; y++)
            {
                int row = y * stride, x = 0;
                for (; x < stride;)
                {
                    if (x >= 4 && x + 16 <= stride - 4)
                    {
                        var a = MemoryMarshal.Read<Vector128<byte>>(input.Slice(row + x - 4));
                        var b = MemoryMarshal.Read<Vector128<byte>>(input.Slice(row + x));
                        var c = MemoryMarshal.Read<Vector128<byte>>(input.Slice(row + x + 4));
                        var v = Average(a, b, c);
                        MemoryMarshal.Write(scratch.Slice(row + x), in v);
                        x += 16;
                    }
                    else
                    {
                        int p = row + x, l = x == 0 ? p : p - 4, r = x == stride - 4 ? p : p + 4;
                        for (int k = 0; k < 3; k++) scratch[p + k] = (byte)((input[l + k] + input[p + k] + input[r + k]) / 3);
                        scratch[p + 3] = 255;
                        x += 4;
                    }
                }
            }
            for (int y = 0; y < h; y++)
            {
                int row = y * stride, up = y == 0 ? row : row - stride, down = y == h - 1 ? row : row + stride;
                int x = 0;
                for (; x + 16 <= stride; x += 16)
                {
                    var a = MemoryMarshal.Read<Vector128<byte>>(scratch.Slice(up + x));
                    var b = MemoryMarshal.Read<Vector128<byte>>(scratch.Slice(row + x));
                    var c = MemoryMarshal.Read<Vector128<byte>>(scratch.Slice(down + x));
                    var v = Average(a, b, c);
                    MemoryMarshal.Write(dst.Slice(row + x), in v);
                }
                for (; x < stride; x += 4)
                {
                    for (int k = 0; k < 3; k++) dst[row + x + k] = (byte)((scratch[up + x + k] + scratch[row + x + k] + scratch[down + x + k]) / 3);
                    dst[row + x + 3] = 255;
                }
            }
        }
        return true;
    }
}
