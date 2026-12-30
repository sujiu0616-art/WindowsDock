using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WindowsDock.Core;
using WindowsDock.Interop;
using static WindowsDock.Interop.NativeMethods;

namespace WindowsDock.UI;

/// <summary>
/// 屏幕磨砂：在启动台**打开之前**把屏幕抓一张、缩小、模糊一次，当成它的背景。
///
/// 为什么这么做：macOS 的启动台是"全屏 + 强模糊"的 vibrancy，背后是桌面/窗口的真实内容。
/// Windows 给不了我们这个（DWM 的系统模糊在这台 Win11 上渲染成不透明深色，accent 模糊同样不行），
/// 而启动台一旦打开就铺满整屏、背后的东西不再变化 —— 所以抓一次屏、模糊一次就够了：
/// 真透明、零持续开销，也不会像"裁壁纸"那样在窗口跑到后面时露馅。
///
/// 2026-12-28 性能修正：原实现先用 <c>RenderTargetBitmap.Render</c> + <c>BlurEffect(Gaussian)</c> 软件渲染模糊，
/// 在 1/3 小图上每次仍要 ~33ms（日志 backdrop 33–43ms 几乎全是这一步，直缩 StretchBlt 省的不是大头）。
/// 现改为拉伸缩略后用纯 C# 在池化字节缓冲上做 3 趟盒式模糊（中心极限定理逼近高斯，滑窗累加 O(N) 与半径无关，
/// 边缘 clamp 外推不变暗），直接写回 <see cref="WriteableBitmap"/> 并 Freeze，耗时约 2–3ms。
/// </summary>
internal static class ScreenFrost
{
    const uint SRCCOPY = 0x00CC0020;
    const int STRETCH_DELETESCANS = 3;

    /// <summary>
    /// 抓 <paramref name="bounds"/>（物理像素）这块屏幕，直接以 1/<paramref name="divisor"/> 的尺寸取回，
    /// 用 <paramref name="blurRadius"/>（等效视觉半径）模糊一次，返回可直接拉伸铺满的冻结位图。
    /// 失败返回 null（调用方退回半透明 tint）。
    /// </summary>
    public static BitmapSource? Capture(RECT bounds, int divisor = 4)
    {
        using var timing = PerfTrace.Measure("launchpad.capture");
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;
        int w = Math.Max(1, bounds.Width / divisor), h = Math.Max(1, bounds.Height / divisor);
        IntPtr screen = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        BitmapSource? raw = null;
        var grabWatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return null;
            memory = CreateCompatibleDC(screen);
            bitmap = CreateCompatibleBitmap(screen, w, h);
            if (memory == IntPtr.Zero || bitmap == IntPtr.Zero) return null;
            old = SelectObject(memory, bitmap);
            // 直接 StretchBlt 缩到 1/divisor 的内存位图：不分配全尺寸临时位图（面板尺寸下能省 ~15MB 像素内存）。
            // 用 STRETCH_DELETESCANS 而非 HALFTONE：HALFTONE 在屏幕 DC 上做均值采样实测要 12–15ms，
            // 快速抽样只要几毫秒，抽样误差随后被 3 趟大核盒式模糊完全抹平。
            SetStretchBltMode(memory, STRETCH_DELETESCANS);
            SetBrushOrgEx(memory, 0, 0, IntPtr.Zero);
            if (!StretchBlt(memory, 0, 0, w, h, screen, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SRCCOPY))
                return null;

            raw = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            raw.Freeze();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Capturing the screen for the launchpad");
            return null;
        }
        finally
        {
            if (old != IntPtr.Zero && memory != IntPtr.Zero) SelectObject(memory, old);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
        }

        Log.Info($"ScreenFrost: {w}x{h} grab {grabWatch.ElapsedMilliseconds}ms");
        return raw;
    }

    /// <summary>冻结的截屏可在后台模糊，结果冻结后交回 UI。</summary>
    public static BitmapSource Blur(BitmapSource raw, double blurRadius = 18)
    {
        using var timing = PerfTrace.Measure("launchpad.blur");
        int w = raw.PixelWidth, h = raw.PixelHeight;
        var blurWatch = System.Diagnostics.Stopwatch.StartNew();
        byte[]? bufA = null, bufB = null;
        try
        {
            BitmapSource src = raw.Format == PixelFormats.Bgra32
                ? raw
                : new FormatConvertedBitmap(raw, PixelFormats.Bgra32, null, 0);
            int stride = w * 4;
            int length = stride * h;
            bufA = BufferCache.Rent(length);
            bufB = BufferCache.Rent(length);
            src.CopyPixels(bufA, stride, 0);

            int r = Math.Clamp((int)Math.Round(blurRadius / 2.6), 2, 32);
            for (int pass = 0; pass < 3; pass++)
            {
                HorizontalBoxPass(bufA, bufB, w, h, stride, r);
                VerticalBoxPass(bufB, bufA, w, h, stride, r);
            }

            var result = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
            result.WritePixels(new Int32Rect(0, 0, w, h), bufA, stride, 0);
            result.Freeze();
            Log.Info($"ScreenFrost: {w}x{h} blur+write {blurWatch.ElapsedMilliseconds}ms");
            return result;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Blurring the screen capture");
            return raw;
        }
        finally
        {
            BufferCache.Return(bufA);
            BufferCache.Return(bufB);
        }
    }

    /// <summary>单行滑窗盒式模糊（BGRA 四通道一起累加，边缘像素 clamp 复制，保持边缘不外透明）。</summary>
    static void HorizontalBoxPass(byte[] src, byte[] dst, int w, int h, int stride, int r)
    {
        int win = 2 * r + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            int sB = 0, sG = 0, sR = 0, sA = 0;
            for (int k = -r; k <= r; k++)
            {
                int x = k < 0 ? 0 : (k >= w ? w - 1 : k);
                int p = row + x * 4;
                sB += src[p]; sG += src[p + 1]; sR += src[p + 2]; sA += src[p + 3];
            }
            for (int x = 0; x < w; x++)
            {
                int o = row + x * 4;
                dst[o] = (byte)(sB / win);
                dst[o + 1] = (byte)(sG / win);
                dst[o + 2] = (byte)(sR / win);
                dst[o + 3] = (byte)(sA / win);

                int outX = x - r < 0 ? 0 : x - r;
                int inX = x + r + 1 >= w ? w - 1 : x + r + 1;
                int op = row + outX * 4, ip = row + inX * 4;
                sB += src[ip] - src[op];
                sG += src[ip + 1] - src[op + 1];
                sR += src[ip + 2] - src[op + 2];
                sA += src[ip + 3] - src[op + 3];
            }
        }
    }

    /// <summary>单列滑窗盒式模糊（BGRA 四通道一起累加，上下边缘 clamp）。</summary>
    static void VerticalBoxPass(byte[] src, byte[] dst, int w, int h, int stride, int r)
    {
        int win = 2 * r + 1;
        for (int x = 0; x < w; x++)
        {
            int col = x * 4;
            int sB = 0, sG = 0, sR = 0, sA = 0;
            for (int k = -r; k <= r; k++)
            {
                int y = k < 0 ? 0 : (k >= h ? h - 1 : k);
                int p = y * stride + col;
                sB += src[p]; sG += src[p + 1]; sR += src[p + 2]; sA += src[p + 3];
            }
            for (int y = 0; y < h; y++)
            {
                int o = y * stride + col;
                dst[o] = (byte)(sB / win);
                dst[o + 1] = (byte)(sG / win);
                dst[o + 2] = (byte)(sR / win);
                dst[o + 3] = (byte)(sA / win);

                int outY = y - r < 0 ? 0 : y - r;
                int inY = y + r + 1 >= h ? h - 1 : y + r + 1;
                int op = outY * stride + col, ip = inY * stride + col;
                sB += src[ip] - src[op];
                sG += src[ip + 1] - src[op + 1];
                sR += src[ip + 2] - src[op + 2];
                sA += src[ip + 3] - src[op + 3];
            }
        }
    }
}
