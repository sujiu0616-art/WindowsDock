using System.Runtime.InteropServices;
using System.Windows.Threading;
using WindowsDock.Core;
using WindowsDock.Interop;
using static WindowsDock.Interop.NativeMethods;

namespace WindowsDock.UI;

/// <summary>
/// 读"玻璃底下那块屏幕"的像素，交给 <see cref="GlassMaterial"/>（液态玻璃副本的原始画面，也是背后动没动的探测）。
///
/// 主路径（2026-12-30 起）：逐窗口 <c>Windows.Graphics.Capture</c>（<see cref="WindowCapturePool"/>）实时抓背后
/// 每个应用窗口，桌面壁纸用 <c>PrintWindow(Progman/WorkerW)</c> 缓存，合成时从底到顶叠起来；不整屏截屏、
/// 不挂 <c>WDA_EXCLUDEFROMCAPTURE</c>，所以没有自拍循环、录屏/截图里玻璃中的窗口不会缺块（对照 GodrezJr2/MacDock）。
/// WGC 不可用（Win10 不支持无边框捕获）或桌面拿不到时才退回旧的 PrintWindow 逐窗口合成（仍保底，
/// 之前 WDA+BitBlt 在本机读成纯黑的坑见 <c>--probe-capture</c>）。
/// **探测**背后动没动仍用不排他的普通 BitBlt（含自家窗口，只比板外一圈），只在要换副本/背后在动的时候才走上面的抓取。
/// </summary>
internal static class BackdropSample
{
    const uint WDA_NONE = 0x0, WDA_EXCLUDEFROMCAPTURE = 0x11;

    /// <summary>剔窗口 → 等一帧 → 读 → 摘掉，必须整段独占：两枪交错的话，前一枪的"摘掉"会把后一枪的窗口放回截屏里。</summary>
    static readonly object GrabLock = new();

    /// <summary>
    /// 按尺寸缓存的兼容 DC + DIB：背后有动画时每 16ms 截一次，每次新建/销毁一张数 MB 的 DIB 会让原生堆反复分配。
    /// 缓存一直在 GrabLock 内访问；DIB 选中后不再选出，BitBlt 直接画进它。
    /// </summary>
    static IntPtr _cacheMemory, _cacheBitmap, _cacheBits;
    static int _cacheW, _cacheH;

    static bool EnsureSurface(IntPtr screen, int w, int hgt)
    {
        if (_cacheMemory != IntPtr.Zero && _cacheW == w && _cacheH == hgt) return true;
        IntPtr memory = CreateCompatibleDC(screen);
        IntPtr bitmap = IntPtr.Zero, bits = IntPtr.Zero;
        if (memory != IntPtr.Zero)
        {
            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = w;
            bmi.bmiHeader.biHeight = -hgt;   // 自上而下
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bitmap = CreateDIBSection(memory, ref bmi, 0, out bits, IntPtr.Zero, 0);
        }
        if (memory == IntPtr.Zero || bitmap == IntPtr.Zero || bits == IntPtr.Zero)
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            return false;
        }
        ReleaseSurface();
        _cacheMemory = memory;
        _cacheBitmap = bitmap;
        _cacheBits = bits;
        _cacheW = w;
        _cacheH = hgt;
        return true;
    }

    static void ReleaseSurface()
    {
        if (_cacheBitmap != IntPtr.Zero) DeleteObject(_cacheBitmap);
        if (_cacheMemory != IntPtr.Zero) DeleteDC(_cacheMemory);
        _cacheMemory = _cacheBitmap = _cacheBits = IntPtr.Zero;
        _cacheW = _cacheH = 0;
    }

    /// <summary>
    /// 把一块屏幕截进 <paramref name="buffer"/>（BGRA，自上而下，要装得下 w*h*4 字节）。
    /// <paramref name="excludeOwn"/> 为 true：这一帧把本进程的窗口从截屏里剔掉，读到玻璃底下的原始内容；
    /// false：普通截屏，什么都不碰，随时可以在后台线程上做。
    /// </summary>
    public static bool CapturePixels(RECT r, bool excludeOwn, byte[] buffer)
    {
        lock (GrabLock) return Grab(r, excludeOwn, buffer);
    }

    static bool Grab(RECT r, bool excludeOwn, byte[] pixels)
    {
        // 2026-12-30：逐窗口 Windows.Graphics.Capture（见 Core/WindowCapture.cs）+ 缓存的桌面壁纸合成；
        // 不再整屏截屏 / 不挂 WDA，录屏里玻璃不缺块，背后窗口内容实时跟手。WGC 不可用或桌面拿不到时退回
        // PrintWindow 逐窗口合成（旧方案，仍保底）。
        if (excludeOwn) return GrabWgc(r, pixels) || GrabComposite(r, pixels);
        // 探测：普通截屏（含自家窗口，只用于比较背后动没动）
        IntPtr screen = IntPtr.Zero;
        try
        {
            int w = r.Width, hgt = r.Height;
            if (w < 1 || hgt < 1) return false;
            if (pixels.Length < (long)w * hgt * 4) return false;
            screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return false;
            if (!EnsureSurface(screen, w, hgt)) return false;
            if (!BitBlt(_cacheMemory, 0, 0, w, hgt, screen, r.Left, r.Top, SRCCOPY)) return false;
            GdiFlush();
            Marshal.Copy(_cacheBits, pixels, 0, w * hgt * 4);
            return true;
        }
        finally
        {
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
        }
    }

    // ── 逐窗口 Windows.Graphics.Capture 合成（2026-12-30，主路径）──
    //
    // 和 GodrezJr2/MacDock 同一套路：玻璃底下的应用窗口各起一路 WGC（Core/WindowCapture.cs）实时抓，
    // 桌面壁纸用 PrintWindow(Progman/WorkerW) 拿一次缓存起来；合成时从底到顶把窗口画面叠到壁纸上。
    // 还没有帧（刚起会话/启动失败）的窗口这一帧先退回 PrintWindow 补上，不让玻璃闪空。
    // 不再挂 WDA_EXCLUDEFROMCAPTURE，所以截图/录屏里玻璃里的窗口不会缺块。

    static readonly WindowCapturePool LivePool = new();

    sealed class DeskStrip
    {
        public IntPtr Host;
        public RECT Rect;
        public byte[] Pixels = [];
        public long Stamp;
        public string Sig = "";
    }

    const int DeskStripPad = 32;
    const int MaxDeskStrips = 2;
    static readonly List<DeskStrip> DeskStrips = new(MaxDeskStrips);

    /// <summary>Dock 与岛都藏了：停止 WGC，并在抓取锁内异步释放回退位图。</summary>
    public static void ReleaseLiveCaptures()
    {
        LivePool.ReleaseAll();
        // PrintWindow can take time. Never wait for GrabLock on the UI thread.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (GrabLock)
                foreach (var entry in WinSurfaces.ToArray()) DisposeSurface(entry.Key, entry.Value);
        });
    }

    /// <summary>Drop idle desktop copies without waiting for a capture on the UI thread.</summary>
    internal static Task<long> ReleaseIdleCachesAsync(CancellationToken cancellation)
    {
        return Task.Run(() =>
        {
            lock (GrabLock)
            {
                if (cancellation.IsCancellationRequested || GlassMaterial.HasActiveMaterials) return 0L;
                long bytes = DeskStrips.Sum(s => (long)s.Pixels.Length) + (long)_cacheW * _cacheH * 4;
                DeskStrips.Clear();
                ReleaseSurface();
                if (bytes > 0) Log.Info($"Memory: hidden cleanup released {bytes} desktop cache bytes");
                return bytes;
            }
        });
    }

    static bool GrabWgc(RECT r, byte[] pixels)
    {
        int w = r.Width, hgt = r.Height;
        if (w < 1 || hgt < 1 || pixels.Length < (long)w * hgt * 4) return false;
        if (!WindowCapturePool.IsSupported) return false;
        pixels.AsSpan(0, w * hgt * 4).Clear();
        bool desktopReady;
        using (PerfTrace.Measure("glass.desktop")) desktopReady = FillDesktop(r, pixels);
        if (!desktopReady) return false;
        List<WindowSpot> spots;
        using (PerfTrace.Measure("glass.window-list")) spots = WindowList.Under(r);
        using (PerfTrace.Measure("glass.session-update")) LivePool.Update(spots, r);
        if (spots.Count > 0)
            using (PerfTrace.Measure("glass.first-frame-wait")) LivePool.WaitFirstFrames(spots, 45);
        for (int i = 0; i < spots.Count; i++)
        {
            var s = spots[i];
            var need = new RECT(Math.Max(s.Rect.Left, r.Left), Math.Max(s.Rect.Top, r.Top),
                Math.Min(s.Rect.Right, r.Right), Math.Min(s.Rect.Bottom, r.Bottom));
            // 只信任完整覆盖「窗口 ∩ 截取区」的裁片：WGC 会话的裁剪区在玻璃滑动/换区域后可能还没收到新帧，
            // 旧裁片只盖住一部分，剩下的会保留 FillDesktop 的桌面壁纸（2026-12-30 顶部透出黑壁纸就是它）。
            RECT cropRect;
            byte[] crop;
            bool hasAlpha, read;
            using (PerfTrace.Measure("glass.crop-read"))
                read = LivePool.TryReadCrop(s.Hwnd, s.Rect, r, out cropRect, out crop, out hasAlpha);
            if (read
                && cropRect.Left <= need.Left && cropRect.Top <= need.Top
                && cropRect.Right >= need.Right && cropRect.Bottom >= need.Bottom)
            {
                BlitCrop(pixels, w, hgt, r, cropRect, crop, hasAlpha);
                // WGC 已经有帧：首帧兜底留下的整窗 PrintWindow DIB 可以立刻放掉
                if (WinSurfaces.TryGetValue(s.Hwnd, out var ws)) DisposeSurface(s.Hwnd, ws);
            }
            else
            {
                GlassMonitor.Note($"WGC crop incomplete 0x{s.Hwnd:X} {s.Rect.Width}x{s.Rect.Height} need={need.Left},{need.Top},{need.Width}x{need.Height}, PrintWindow fallback");
                using (PerfTrace.Measure("glass.print-window")) PrintWindowPixels(s.Hwnd, s.Rect, r, pixels);
            }
        }
        TrimWinSurfaces();
        return true;
    }

    static bool FillDesktop(RECT r, byte[] pixels)
    {
        IntPtr host = FindDesktopHost();
        if (host == IntPtr.Zero) return false;
        if (!GetWindowRect(host, out var wr) || wr.Width < 1 || wr.Height < 1) return false;
        string sig = DesktopSignature(host, wr);
        long now = Environment.TickCount64;

        // 找覆盖 (r ∩ wr) 的新鲜条带缓存，命中则零 GDI 调用直接拷贝
        int needL = Math.Max(r.Left, wr.Left), needT = Math.Max(r.Top, wr.Top);
        int needR = Math.Min(r.Right, wr.Right), needB = Math.Min(r.Bottom, wr.Bottom);
        if (needR <= needL || needB <= needT) return false;

        DeskStrip? hit = null;
        DeskStrip? fallback = null;
        foreach (var s in DeskStrips)
        {
            if (s.Host == host && needL >= s.Rect.Left && needT >= s.Rect.Top && needR <= s.Rect.Right && needB <= s.Rect.Bottom)
            {
                fallback ??= s;
                if (s.Sig == sig && now - s.Stamp < 5000) { hit = s; break; }
            }
        }

        if (hit is null)
        {
            var sr = new RECT(
                Math.Max(wr.Left, needL - DeskStripPad),
                Math.Max(wr.Top, needT - DeskStripPad),
                Math.Min(wr.Right, needR + DeskStripPad),
                Math.Min(wr.Bottom, needB + DeskStripPad));
            byte[]? captured = CaptureDesktopStrip(host, wr, sr);
            if (captured is not null)
            {
                // 替换同区域的旧条带，或按最老淘汰，最多保留 Dock + 灵动岛两条
                DeskStrip? reuse = null;
                foreach (var s in DeskStrips)
                {
                    if (s.Rect.Left < sr.Right && s.Rect.Right > sr.Left && s.Rect.Top < sr.Bottom && s.Rect.Bottom > sr.Top)
                    {
                        reuse = s;
                        break;
                    }
                }
                if (reuse is null)
                {
                    if (DeskStrips.Count >= MaxDeskStrips)
                    {
                        int oldest = 0;
                        for (int i = 1; i < DeskStrips.Count; i++)
                            if (DeskStrips[i].Stamp < DeskStrips[oldest].Stamp) oldest = i;
                        DeskStrips.RemoveAt(oldest);
                    }
                    reuse = new DeskStrip();
                    DeskStrips.Add(reuse);
                }
                reuse.Host = host;
                reuse.Rect = sr;
                reuse.Pixels = captured;
                reuse.Stamp = now;
                reuse.Sig = sig;
                hit = reuse;
            }
            else
            {
                hit = fallback;
            }
        }

        if (hit is null) return false;
        int w = needR - needL, h = needB - needT;
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(hit.Pixels, ((needT - hit.Rect.Top + y) * hit.Rect.Width + (needL - hit.Rect.Left)) * 4,
                pixels, ((needT - r.Top + y) * r.Width + (needL - r.Left)) * 4, w * 4);
        return true;
    }

    static byte[]? CaptureDesktopStrip(IntPtr host, RECT wr, RECT sr)
    {
        int sw = sr.Width, sh = sr.Height;
        if (sw < 1 || sh < 1) return null;
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        IntPtr dc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            dc = CreateCompatibleDC(screen);
            if (dc == IntPtr.Zero) return null;
            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = wr.Width;
            bmi.bmiHeader.biHeight = -wr.Height;   // 自上而下
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmp = CreateDIBSection(dc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (bmp == IntPtr.Zero || bits == IntPtr.Zero) return null;
            old = SelectObject(dc, bmp);
            if (!PrintWindow(host, dc, PW_RENDERFULLCONTENT)) return null;
            GdiFlush();
            byte[] buf = new byte[sw * sh * 4];
            for (int y = 0; y < sh; y++)
                Marshal.Copy(IntPtr.Add(bits, ((sr.Top - wr.Top + y) * wr.Width + (sr.Left - wr.Left)) * 4),
                    buf, y * sw * 4, sw * 4);
            return buf;
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(dc, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    static IntPtr FindDesktopHost()
    {
        var prog = FindWindow("Progman", null);
        if (prog != IntPtr.Zero && IsWindowVisible(prog)) return prog;
        IntPtr bottom = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && NativeMethods.GetClassName(h) == "WorkerW") bottom = h;
            return true;
        }, IntPtr.Zero);
        return bottom != IntPtr.Zero ? bottom : prog;
    }

    static string DesktopSignature(IntPtr host, RECT wr)
    {
        var sb = new System.Text.StringBuilder(520);
        SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0);
        return $"{host.ToInt64()}|{wr.Width}x{wr.Height}|{GetSysColor(1)}|{sb}";
    }

    static void BlitCrop(byte[] dst, int dstW, int dstH, RECT region, RECT cropRect, byte[] crop, bool hasAlpha)
    {
        int cw = cropRect.Width, ch = cropRect.Height;
        if (cw <= 0 || ch <= 0) return;
        int dx = cropRect.Left - region.Left, dy = cropRect.Top - region.Top;
        if (dx < 0 || dy < 0 || dx + cw > dstW || dy + ch > dstH) return;
        if (!hasAlpha)
        {
            for (int y = 0; y < ch; y++)
                Buffer.BlockCopy(crop, y * cw * 4, dst, ((dy + y) * dstW + dx) * 4, cw * 4);
            return;
        }
        // WGC 带 alpha 的窗口（圆角窗口、透明浮层）：按预乘 alpha 的标准 source-over 叠到壁纸上
        for (int y = 0; y < ch; y++)
        {
            int srow = y * cw * 4, drow = ((dy + y) * dstW + dx) * 4;
            for (int x = 0; x < cw; x++)
            {
                int si = srow + x * 4, di = drow + x * 4, a = crop[si + 3];
                if (a == 0) continue;
                if (a == 255)
                {
                    dst[di] = crop[si]; dst[di + 1] = crop[si + 1]; dst[di + 2] = crop[si + 2];
                }
                else
                {
                    int inv = 255 - a;
                    dst[di] = (byte)Math.Min(255, crop[si] + (dst[di] * inv + 127) / 255);
                    dst[di + 1] = (byte)Math.Min(255, crop[si + 1] + (dst[di + 1] * inv + 127) / 255);
                    dst[di + 2] = (byte)Math.Min(255, crop[si + 2] + (dst[di + 2] * inv + 127) / 255);
                }
                dst[di + 3] = 255;
            }
        }
    }

    static void PrintWindowPixels(IntPtr hwnd, RECT frameRect, RECT r, byte[] pixels)
    {
        if (!GetWindowRect(hwnd, out var wr)) return;
        var s = EnsureWinSurface(hwnd, wr.Width, wr.Height);
        if (s is null) return;
        try
        {
            if (!PrintWindow(hwnd, s.Dc, PW_RENDERFULLCONTENT)) return;
            GdiFlush();
            CopySurfaceCrop(s, wr, r, pixels);
        }
        finally { ReleaseTransientSurface(hwnd, s); }
    }

    static void CopySurfaceCrop(WinSurface s, RECT wr, RECT r, byte[] pixels)
    {
        int left = Math.Max(wr.Left, r.Left), top = Math.Max(wr.Top, r.Top);
        int right = Math.Min(wr.Right, r.Right), bottom = Math.Min(wr.Bottom, r.Bottom);
        if (right <= left || bottom <= top) return;
        int w = right - left, h = bottom - top;
        for (int y = 0; y < h; y++)
            Marshal.Copy(IntPtr.Add(s.Bits, ((top - wr.Top + y) * s.W + (left - wr.Left)) * 4),
                pixels, ((top - r.Top + y) * r.Width + (left - r.Left)) * 4, w * 4);
    }

    // ── 排他截屏兜底：PrintWindow 逐窗口合成（WGC 不可用时）──
    //
    // 本机 WDA 排他截屏经 GDI BitBlt 读成纯黑（capture mean=(0,0,0)），液态副本一直是黑板；
    // 实测 PrintWindow(PW_RENDERFULLCONTENT) 对 Chromium/Electron 窗口与 Progman 桌面都能拿到真实画面
    // （WorkBuddy AI mean=(247,247,247)、Progman mean=(31,26,24)），所以改为按 Z 序从底到顶逐窗口合成。

    const uint PW_RENDERFULLCONTENT = 2;
    const uint SPI_GETDESKWALLPAPER = 0x0073;

    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc cb, IntPtr l);

    delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action, uint param, System.Text.StringBuilder? data, uint winIni);

    [DllImport("user32.dll")]
    static extern int GetSysColor(int index);

    sealed class WinSurface
    {
        public IntPtr Dc, Bmp, Bits, Old;
        public int W, H;
        public long Bytes, LastUse;
    }

    // Access is serialized by GrabLock. Oversized surfaces are never retained.
    static readonly Dictionary<IntPtr, WinSurface> WinSurfaces = new();
    static long _surfaceBytes, _surfaceUse;

    static WinSurface? EnsureWinSurface(IntPtr hwnd, int ww, int wh)
    {
        long bytes = BitmapCacheBudget.BytesFor(ww, wh);
        if (bytes == 0) return null;
        if (WinSurfaces.TryGetValue(hwnd, out var s) && s.W == ww && s.H == wh)
        {
            s.LastUse = ++_surfaceUse;
            return s;
        }
        if (s is not null) DisposeSurface(hwnd, s);
        while (BitmapCacheBudget.NeedsEviction(_surfaceBytes, bytes) && WinSurfaces.Count > 0)
        {
            var oldest = WinSurfaces.MinBy(entry => entry.Value.LastUse);
            DisposeSurface(oldest.Key, oldest.Value);
        }
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return null;
        try
        {
            IntPtr dc = CreateCompatibleDC(screen);
            if (dc == IntPtr.Zero) return null;
            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = ww;
            bmi.bmiHeader.biHeight = -wh;   // 自上而下
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            IntPtr bmp = CreateDIBSection(dc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (bmp == IntPtr.Zero || bits == IntPtr.Zero)
            {
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                DeleteDC(dc);
                return null;
            }
            IntPtr old = SelectObject(dc, bmp);
            s = new WinSurface { Dc = dc, Bmp = bmp, Bits = bits, Old = old, W = ww, H = wh,
                Bytes = bytes, LastUse = ++_surfaceUse };
            if (BitmapCacheBudget.CanRetain(bytes))
            {
                WinSurfaces[hwnd] = s;
                _surfaceBytes += bytes;
            }
            if (GlassMonitor.Enabled) GlassMonitor.Note($"fallback DIB allocated {bytes} bytes retained={BitmapCacheBudget.CanRetain(bytes)} cacheCount={WinSurfaces.Count} cacheBytes={_surfaceBytes}");
            return s;
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    static void DisposeSurface(IntPtr hwnd, WinSurface s)
    {
        WinSurfaces.Remove(hwnd);
        _surfaceBytes -= s.Bytes;
        FreeWinSurface(s);
        if (GlassMonitor.Enabled) GlassMonitor.Note($"fallback DIB released {s.Bytes} bytes cacheCount={WinSurfaces.Count} cacheBytes={_surfaceBytes}");
    }

    static void ReleaseTransientSurface(IntPtr hwnd, WinSurface s)
    {
        if (!WinSurfaces.TryGetValue(hwnd, out var cached) || !ReferenceEquals(cached, s)) FreeWinSurface(s);
    }

    static void FreeWinSurface(WinSurface s)
    {
        SelectObject(s.Dc, s.Old);
        DeleteObject(s.Bmp);
        DeleteDC(s.Dc);
    }

    static bool GrabComposite(RECT r, byte[] pixels)
    {
        int w = r.Width, hgt = r.Height;
        if (w < 1 || hgt < 1 || pixels.Length < (long)w * hgt * 4) return false;
        IntPtr screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return false;
        try
        {
            if (!EnsureSurface(screen, w, hgt)) return false;
            IntPtr desktop = FindDesktopHost();
            BlitWindow(desktop, screen, r);
            var windows = new List<IntPtr>();
            EnumWindows((h, _) =>
            {
                if (h == desktop || !IsWindowVisible(h)) return true;
                if (GetWindowThreadProcessId(h, out uint pid) == 0 || pid == (uint)Environment.ProcessId) return true;
                if (!Intersects(h, r) || IsSkipWindow(h)) return true;
                windows.Add(h);
                return true;
            }, IntPtr.Zero);
            // EnumWindows 返回顶 → 底，反向从底到顶叠
            for (int i = windows.Count - 1; i >= 0; i--) BlitWindow(windows[i], screen, r);
            GdiFlush();
            Marshal.Copy(_cacheBits, pixels, 0, w * hgt * 4);
            TrimWinSurfaces();
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    static void BlitWindow(IntPtr hwnd, IntPtr screen, RECT r)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var wr)) return;
        int left = Math.Max(wr.Left, r.Left), top = Math.Max(wr.Top, r.Top);
        int right = Math.Min(wr.Right, r.Right), bottom = Math.Min(wr.Bottom, r.Bottom);
        if (right <= left || bottom <= top) return;
        var s = EnsureWinSurface(hwnd, wr.Width, wr.Height);
        if (s is null) return;
        try
        {
            if (PrintWindow(hwnd, s.Dc, PW_RENDERFULLCONTENT))
                BitBlt(_cacheMemory, left - r.Left, top - r.Top, right - left, bottom - top,
                    s.Dc, left - wr.Left, top - wr.Top, SRCCOPY);
        }
        finally { ReleaseTransientSurface(hwnd, s); }
    }

    static bool IsSkipWindow(IntPtr h)
    {
        const long WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20;
        long ex = (long)GetWindowLongPtr(h, -20);
        // 点击穿透的透明浮层（Nahimic 等）PrintWindow 是黑的，叠上去会遮住真实内容
        if ((ex & WS_EX_LAYERED) != 0 && (ex & WS_EX_TRANSPARENT) != 0) return true;
        string cls = GetClassName(h);
        return cls is "Windows.UI.Core.CoreWindow" or "Shell_TrayWnd" or "WorkerW" or "Progman";
    }

    static void TrimWinSurfaces()
    {
        if (WinSurfaces.Count == 0) return;
        var dead = new List<IntPtr>();
        foreach (var kv in WinSurfaces) if (!IsWindow(kv.Key)) dead.Add(kv.Key);
        foreach (var h in dead) DisposeSurface(h, WinSurfaces[h]);
    }

    static bool Intersects(IntPtr h, RECT r) =>
        GetWindowRect(h, out var wr) && wr.Left < r.Right && wr.Right > r.Left && wr.Top < r.Bottom && wr.Bottom > r.Top;

    const uint SRCCOPY = 0x00CC0020;
}

/// <summary>
/// "玻璃背后的东西可能变了"的通知：前台切换、窗口开/关/移动/缩放/ cloak、最小化还原。
/// 钩子里只做合并（LOCATIONCHANGE 每秒上千条），260ms 内最多触发一次 <see cref="Changed"/>。
/// 订阅方拿它把 <see cref="GlassMaterial"/>的探测提前到马上做一次（静止时探测是低频的，全靠这个叫醒）。
/// </summary>
internal static class BackdropWatch
{
    static WinEventProc? _proc;                 // 托管委托要活着：原生代码回调它
    static DispatcherTimer? _coalesce;

    /// <summary>背后可能换了一帧（切前台、窗口开关、最小化还原、被遮挡/露出）：已在 260ms 内合并。必须在 UI 线程上订阅。</summary>
    public static event Action? Changed;

    /// <summary>有顶层窗口被移动或缩放（可能正从玻璃背后经过）：同样合并。必须在 UI 线程上订阅。</summary>
    public static event Action? Moved;

    static bool _moved, _discrete;

    public static void Start()
    {
        if (_proc is not null) return;
        _proc = OnEvent;
        foreach (var (min, max) in new[]
                 {
                     (EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND),
                     (EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND),
                     (EVENT_OBJECT_SHOW, EVENT_OBJECT_HIDE),
                     (EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE),
                     (EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED),
                 })
            SetWinEventHook(min, max, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _coalesce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(260) };
        _coalesce.Tick += (_, _) =>
        {
            _coalesce.Stop();
            bool discrete = _discrete, moved = _moved;
            _discrete = _moved = false;
            if (discrete) Changed?.Invoke();
            if (moved) Moved?.Invoke();
        };
    }

    static void OnEvent(IntPtr hook, uint eventId, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            // 尺寸变化事件连控件的子对象也会发，只认顶层窗口自己。
            if (eventId == EVENT_OBJECT_LOCATIONCHANGE)
            {
                if (idObject != OBJID_WINDOW || idChild != 0) return;
                _moved = true;
            }
            else _discrete = true;
            if (_coalesce is { IsEnabled: false }) _coalesce.Start();
        }
        catch (Exception) { /* 钩子里不许抛 */ }
    }
}

/// <summary>
/// 自适应档位的过渡：第一个读数直接落位（玻璃刚出现时不该看见它从默认档漂过去），之后的变化用
/// 临界阻尼弹簧阶跃响应（<see cref="Core.Easing.CriticallyDamped"/>，无回弹）在 ~1.4s 内连续走完，
/// 而不是一格一格线性跳或 smootherstep 那种先僵住再猛走 —— 起步就有柔和响应，极性过 0 时自然隐没再显现，
/// 不会有"卡一下"的停顿感。中途目标再变就从当前值重新起一段同样的曲线；每帧按真实流逝时间求值。
/// （2026-12-30 用户批注"再慢一点"→"再慢"→参考 iPhone 动态锁屏壁纸算法后定 1.4s：0.46 → 0.72 → 1.0 → 1.4s。）
/// </summary>
internal sealed class TintFader
{
    const int FrameMs = 15;
    public const double DefaultPeriodMs = 1400;
    /// <summary>过渡时长（毫秒），设置页可调；下次 Tick 起生效。</summary>
    public static double PeriodMs { get; set; } = DefaultPeriodMs;

    readonly Action<double> _apply;
    readonly DispatcherTimer _timer;
    readonly string _tag;
    double _level;
    double _from;
    double _target = -1;
    long _startMs;
    long _lastLogMs;

    public TintFader(Action<double> apply, string tag = "glass")
    {
        _apply = apply;
        _tag = tag;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(FrameMs) };
        _timer.Tick += (_, _) => Step();
    }

    public double Level => _level;

    public void MoveTo(double level)
    {
        level = Math.Clamp(level, 0, GlassStyle.TintSteps);
        if (_target < 0)
        {
            _from = _target = _level = level;
            _apply(level);
            if (GlassMonitor.Enabled) GlassMonitor.Note($"{_tag} fader snap level={level:F2}");
            return;
        }
        if (Math.Abs(level - _target) < 0.01) return;
        if (GlassMonitor.Enabled) GlassMonitor.Note($"{_tag} fader move from={_level:F2} -> target={level:F2} period={PeriodMs:F0}ms");
        _from = _level;
        _target = level;
        _startMs = Environment.TickCount64;
        _lastLogMs = 0;
        if (!_timer.IsEnabled) _timer.Start();
    }

    void Step()
    {
        long now = Environment.TickCount64;
        double t = Math.Clamp((now - _startMs) / Math.Max(1, PeriodMs), 0, 1);
        double e = Core.Easing.CriticallyDamped(t);
        double next = t >= 1 ? _target : _from + (_target - _from) * e;
        if (Math.Abs(next - _level) > 1e-4)
        {
            _level = next;
            _apply(next);
        }
        if (GlassMonitor.Enabled && (now - _lastLogMs >= 100 || t >= 1))
        {
            _lastLogMs = now;
            GlassMonitor.Note($"{_tag} fader t={t:F2} e={e:F3} level={_level:F2} target={_target:F2}");
        }
        if (t >= 1) { _level = _target; _timer.Stop(); }
    }
}
