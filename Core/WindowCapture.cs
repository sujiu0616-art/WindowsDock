using System.Runtime.InteropServices;
using System.Text;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WindowsDock.Interop;
using WinRT;

namespace WindowsDock.Core;

/// <summary>一个落在截取区域里的顶层窗口（屏幕物理像素的可见外框）。</summary>
internal readonly record struct WindowSpot(IntPtr Hwnd, RECT Rect);

/// <summary>
/// 玻璃底下那堆窗口怎么列出来：按 Z 序（从底到顶）给出与 <c>region</c> 相交的可见应用窗口。
/// 跳过本进程、点击穿透/全透明浮层、cloaked、shell 宿主类；碰到一个不透明且盖满整个区域的窗口就停，
/// 它下面的窗口根本看不见，不用抓（参考 GodrezJr2/MacDock 的 windows_under）。
/// </summary>
internal static class WindowList
{
    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    const int DWMWA_CLOAKED = 14;
    const int GWL_EXSTYLE = -20;
    const long WS_EX_TRANSPARENT = 0x20;
    const long WS_EX_LAYERED = 0x80000;
    const int LWA_ALPHA = 0x2;
    const int MaxWindows = 8;

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc cb, IntPtr l);
    delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    [DllImport("user32.dll")]
    static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint key, out byte alpha, out uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int maxCount);

    /// <summary>窗口在屏幕上的可见外框：优先 DWM 的扩展边框（不含 Win10/11 的隐形缩放边），拿不到退回 GetWindowRect。</summary>
    public static bool TryFrameRect(IntPtr hwnd, out RECT rect)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) == 0
            && rect.Width > 0 && rect.Height > 0) return true;
        return GetWindowRect(hwnd, out rect) && rect.Width > 0 && rect.Height > 0;
    }

    /// <summary>region 里能看见的应用窗口，从底到顶排列，最多 8 个。</summary>
    public static List<WindowSpot> Under(RECT region)
    {
        uint me = (uint)Environment.ProcessId;
        var topDown = new List<WindowSpot>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            if (GetWindowThreadProcessId(h, out uint pid) == 0 || pid == me) return true;
            long ex = (long)NativeMethods.GetWindowLongPtr(h, GWL_EXSTYLE);
            if ((ex & WS_EX_TRANSPARENT) != 0) return true;   // 点击穿透的浮层（Nahimic 等）看不见内容
            if ((ex & WS_EX_LAYERED) != 0)
            {
                // 淡到全透明的 layered 窗口（隐藏的 tooltip/通知等）什么也不显示
                if (GetLayeredWindowAttributes(h, out uint key, out byte alpha, out uint flags)
                    && (flags & LWA_ALPHA) != 0 && alpha == 0) return true;
            }
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true;
            string cls = NativeMethods.GetClassName(h);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow") return true;
            if (!TryFrameRect(h, out RECT r)) return true;
            if (!Intersects(r, region)) return true;
            bool covers = r.Left <= region.Left && r.Top <= region.Top && r.Right >= region.Right && r.Bottom >= region.Bottom;
            // 规则同 Godrez：不透明窗口盖满区域就到此为止（它下面的都看不见），但还是把它自己抓进来
            topDown.Add(new WindowSpot(h, r));
            return !(covers && (ex & WS_EX_LAYERED) == 0 && topDown.Count >= MaxWindows);
        }, IntPtr.Zero);

        // EnumWindows 从顶到底；合成要按底到顶叠
        topDown.Reverse();
        return topDown;
    }

    /// <summary>诊断用：挑一扇普通可见应用窗口（不带标题/太小的跳过），供 <c>--probe-wgc</c> 验证逐窗口捕获。</summary>
    public static IntPtr PickWindow(out string title)
    {
        uint me = (uint)Environment.ProcessId;
        IntPtr best = IntPtr.Zero;
        string bestTitle = "";
        EnumWindows((h, _) =>
        {
            if (best != IntPtr.Zero) return false;
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            if (GetWindowThreadProcessId(h, out uint pid) == 0 || pid == me) return true;
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true;
            string cls = NativeMethods.GetClassName(h);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow") return true;
            if (!TryFrameRect(h, out RECT r) || r.Width < 300 || r.Height < 200) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            string t = sb.ToString().Trim();
            if (t.Length == 0) return true;
            best = h;
            bestTitle = t;
            return true;
        }, IntPtr.Zero);
        title = bestTitle;
        return best;
    }

    static bool Intersects(RECT a, RECT b) =>
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;
}

/// <summary>
/// 逐窗口的 Windows.Graphics.Capture 会话池（2026-12-30）：不再整屏截屏、不挂 WDA_EXCLUDEFROMCAPTURE，
/// 每个窗口各一路 WGC，帧回调把画面拷进本池自己的 D3D11 纹理，读的时候只 staging 读回"窗口 ∩ 玻璃区域"那一小块。
/// 所以玻璃里能实时看到背后窗口（视频/滚动/拖动都跟手），也没有自拍循环、截图/录屏里玻璃不会缺一块。
///
/// 结构对照 GodrezJr2/MacDock 的 backdrop.rs：
/// - 自己的 D3D11 设备（不碰 WPF / UI 线程），帧回调是 free-threaded，所有 D3D 调用都在 <see cref="_d3dLock"/> 下串行；
/// - 会话按 HWND 缓存，一两秒没被任何玻璃区域需要才停；关闭放到后台线程，WGC 的 Close 卡死不会拖住 Dock；
/// - Windows 10 不支持无边框捕获（SetIsBorderRequired 会失败），这时整条路放弃，交给 PrintWindow 兜底。
/// </summary>
internal sealed class WindowCapturePool
{
    const int D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    const int D3D11_SDK_VERSION = 7;
    const int DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    const int D3D11_USAGE_DEFAULT = 0;
    const int D3D11_USAGE_STAGING = 3;
    const int D3D11_CPU_ACCESS_READ = 0x20000;
    const int D3D11_MAP_READ = 1;
    const long StaleMs = 1200;   // Dock 玻璃与灵动岛玻璃先后调用，窗口短暂没被某一方需要不能马上停掉

    static readonly Guid IidSession3 = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
    static readonly Guid IidDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    static readonly Guid IidDxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");

    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint featureLevelCount, uint sdkVersion,
        out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("d3d11.dll")]
    static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [StructLayout(LayoutKind.Sequential)]
    struct SampleDesc { public uint Count, Quality; }

    [StructLayout(LayoutKind.Sequential)]
    struct Texture2DDesc
    {
        public uint Width, Height, MipLevels, ArraySize;
        public int Format;
        public SampleDesc SampleDesc;
        public int Usage;
        public uint BindFlags, CPUAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

    [StructLayout(LayoutKind.Sequential)]
    struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void GetDescFn(IntPtr texture, out Texture2DDesc desc);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int GetInterfaceFn(IntPtr access, in Guid iid, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int CreateTexture2DFn(IntPtr device, ref Texture2DDesc desc, IntPtr initial, out IntPtr texture);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void CopySubresourceRegionFn(IntPtr context, IntPtr dst, uint dstSubresource, uint dstX, uint dstY, uint dstZ,
        IntPtr src, uint srcSubresource, ref Box srcBox);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int MapFn(IntPtr context, IntPtr resource, uint subresource, int mapType, uint mapFlags, out Mapped mapped);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate void UnmapFn(IntPtr context, IntPtr resource, uint subresource);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int PutBoolFn(IntPtr self, int value);

    static T Fn<T>(IntPtr com, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * IntPtr.Size));

    sealed class Entry
    {
        public IntPtr Hwnd;
        public GraphicsCaptureItem? Item;
        public Direct3D11CaptureFramePool? Pool;
        public GraphicsCaptureSession? Session;
        public TypedEventHandler<Direct3D11CaptureFramePool, object>? Handler;
        public long LastWanted;
        public long StartedAt;
        public bool Dead;

        // 帧回调拷出来的整窗纹理（窗口内容尺寸），以及"有新帧"标记
        public IntPtr Tex;
        public int TexW, TexH;
        public long FrameSeq;
        public bool Fresh;

        // staging 读回纹理与最近一次的裁片缓存
        public IntPtr Staging;
        public int StagingW, StagingH;
        public byte[]? Crop;
        public RECT CropRect;
        public Box CropBox;
        public int CropTexW, CropTexH;
        public bool CropHasAlpha;
        public bool CropValid;
    }

    readonly object _gate = new();
    readonly object _d3dLock = new();
    readonly Dictionary<IntPtr, Entry> _entries = new();
    readonly Dictionary<IntPtr, long> _failedUntil = new();
    IntPtr _device, _context;
    IDirect3DDevice? _winrtDevice;
    bool _unsupported;
    long _lastStartFailLog;

    public static bool IsSupported
    {
        get
        {
            try { return GraphicsCaptureSession.IsSupported(); }
            catch (Exception) { return false; }
        }
    }

    /// <summary>把当前区域需要的窗口告诉池子：该起的 WGC 会话起起来，长期没被需要或已销毁的停掉。</summary>
    public void Update(IReadOnlyList<WindowSpot> wanted)
    {
        if (_unsupported || !IsSupported) return;
        if (!EnsureDevice()) return;
        long now = Environment.TickCount64;
        var wantedSet = new HashSet<IntPtr>(wanted.Count);
        var missing = new List<IntPtr>();
        lock (_gate)
        {
            foreach (var w in wanted)
            {
                wantedSet.Add(w.Hwnd);
                if (_entries.TryGetValue(w.Hwnd, out var e)) e.LastWanted = now;
                else missing.Add(w.Hwnd);
            }
            // 已销毁的窗口、或者好久没被任何一块玻璃需要的会话：停掉
            var close = new List<Entry>();
            foreach (var kv in _entries)
            {
                var e = kv.Value;
                if (!IsWindow(kv.Key) || (!wantedSet.Contains(kv.Key) && now - e.LastWanted > StaleMs)) close.Add(e);
            }
            foreach (var e in close) _entries.Remove(e.Hwnd);
            foreach (var e in close) QueueClose(e);

            if (_failedUntil.Count > 0)
            {
                var gone = new List<IntPtr>();
                foreach (var kv in _failedUntil) if (now >= kv.Value) gone.Add(kv.Key);
                foreach (var h in gone) _failedUntil.Remove(h);
            }
        }
        foreach (var hwnd in missing)
        {
            lock (_gate) if (_failedUntil.ContainsKey(hwnd)) continue;
            if (!IsWindow(hwnd)) continue;
            try
            {
                if (Start(hwnd)) continue;
            }
            catch (Exception ex)
            {
                if (now - _lastStartFailLog > 5000)
                {
                    _lastStartFailLog = now;
                    Log.Error(ex, "WindowCapture: WGC window start");
                }
            }
            lock (_gate) _failedUntil[hwnd] = now + 1500;
        }
    }

    /// <summary>窗口全没了（Dock/岛都藏了）：把所有 WGC 会话停掉，别让视频窗口继续往我们这儿送帧。</summary>
    public void ReleaseAll()
    {
        List<Entry> close;
        lock (_gate)
        {
            close = [.. _entries.Values];
            _entries.Clear();
            _failedUntil.Clear();
        }
        foreach (var e in close) QueueClose(e);
    }

    bool EnsureDevice()
    {
        if (_device != IntPtr.Zero && _winrtDevice is not null) return true;
        lock (_d3dLock)
        {
            if (_device != IntPtr.Zero && _winrtDevice is not null) return true;
            int hr = D3D11CreateDevice(IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                IntPtr.Zero, 0, D3D11_SDK_VERSION, out IntPtr dev, out _, out IntPtr ctx);
            if (hr != 0 || dev == IntPtr.Zero || ctx == IntPtr.Zero)
            {
                Log.Info($"WindowCapture: D3D11CreateDevice failed 0x{hr:X8}");
                if (dev != IntPtr.Zero) Marshal.Release(dev);
                if (ctx != IntPtr.Zero) Marshal.Release(ctx);
                return false;
            }
            var iidDxgiDevice = IidDxgiDevice;
            hr = Marshal.QueryInterface(dev, in iidDxgiDevice, out IntPtr dxgi);
            if (hr != 0)
            {
                Log.Info($"WindowCapture: QueryInterface IDXGIDevice failed 0x{hr:X8}");
                Marshal.Release(dev); Marshal.Release(ctx);
                return false;
            }
            hr = CreateDirect3D11DeviceFromDXGIDevice(dxgi, out IntPtr inspectable);
            Marshal.Release(dxgi);
            if (hr != 0)
            {
                Log.Info($"WindowCapture: CreateDirect3D11DeviceFromDXGIDevice failed 0x{hr:X8}");
                Marshal.Release(dev); Marshal.Release(ctx);
                return false;
            }
            _winrtDevice = MarshalInspectable<IDirect3DDevice>.FromAbi(inspectable);
            Marshal.Release(inspectable);
            _device = dev;
            _context = ctx;
            return true;
        }
    }

    bool Start(IntPtr hwnd)
    {
        var device = _winrtDevice;
        if (device is null) return false;
        GraphicsCaptureItem item;
        try { item = GraphicsCaptureSource.CreateWindowItem(hwnd); }
        catch (Exception) { return false; }
        var size = item.Size;
        if (size.Width <= 0 || size.Height <= 0) return false;
        var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
        var session = pool.CreateCaptureSession(item);
        try { session.IsCursorCaptureEnabled = false; } catch (Exception) { /* 旧系统没有 */ }
        if (!DisableBorder(session))
        {
            // Windows 10 没有无边框捕获：每扇被捕获的窗口都会套黄框，干脆不用 live 捕获（Godrez 同样处理）
            _unsupported = true;
            try { pool.Dispose(); } catch (Exception) { }
            Log.Info("WindowCapture: borderless capture unavailable, falling back to PrintWindow");
            return false;
        }
        var e = new Entry { Hwnd = hwnd, Item = item, Pool = pool, Session = session, StartedAt = Environment.TickCount64 };
        TypedEventHandler<Direct3D11CaptureFramePool, object> handler = (s, _) => OnFrame(e, s);
        e.Handler = handler;
        pool.FrameArrived += handler;
        lock (_gate) _entries[hwnd] = e;
        try { session.StartCapture(); }
        catch (Exception)
        {
            lock (_gate) if (_entries.TryGetValue(hwnd, out var cur) && cur == e) _entries.Remove(hwnd);
            QueueClose(e);
            return false;
        }
        Log.Info($"WindowCapture: started WGC 0x{hwnd:X} {size.Width}x{size.Height}");
        return true;
    }

    void OnFrame(Entry e, Direct3D11CaptureFramePool sender)
    {
        try
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null) return;
            using var surface = frame.Surface;
            IntPtr srcTex = SurfaceTexture(surface);
            try
            {
                var cs = frame.ContentSize;
                bool recreate = false;
                lock (_d3dLock)
                {
                    if (e.Dead) return;
                    var getDesc = Fn<GetDescFn>(srcTex, 10);
                    getDesc(srcTex, out var desc);
                    int w = Math.Clamp((int)cs.Width, 1, (int)Math.Max(1u, desc.Width));
                    int h = Math.Clamp((int)cs.Height, 1, (int)Math.Max(1u, desc.Height));
                    if (e.Tex == IntPtr.Zero || e.TexW != w || e.TexH != h) CreateOwnTexture(e, w, h);
                    if (e.Tex == IntPtr.Zero) return;
                    var box = new Box { Left = 0, Top = 0, Front = 0, Right = (uint)w, Bottom = (uint)h, Back = 1 };
                    var copy = Fn<CopySubresourceRegionFn>(_context, 46);
                    copy(_context, e.Tex, 0, 0, 0, 0, srcTex, 0, ref box);
                    e.Fresh = true;
                    if (e.FrameSeq == 0) Log.Info($"WindowCapture: first frame 0x{e.Hwnd:X} {w}x{h}");
                    e.FrameSeq++;
                    recreate = (uint)w != desc.Width || (uint)h != desc.Height;
                }
                if (recreate && cs.Width > 0 && cs.Height > 0)
                {
                    try { sender.Recreate(_winrtDevice!, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, cs); }
                    catch (Exception) { }
                }
            }
            finally { Marshal.Release(srcTex); }
        }
        catch (Exception)
        {
            // 窗口关了/会话正在关闭：交给 Update 清理
        }
    }

    /// <summary>
    /// IGraphicsCaptureSession3::put_IsBorderRequired(false)（UniversalApiContract 12，Win11 20348+）。
    /// 本项目 TFM 是 19041，投影里没有这个属性，直接用 COM 调第 7 个槽位。
    /// </summary>
    static bool DisableBorder(GraphicsCaptureSession session)
    {
        var iid3 = IidSession3;
        IntPtr native = ((IWinRTObject)session).NativeObject.ThisPtr;
        int hr = Marshal.QueryInterface(native, in iid3, out IntPtr s3);
        if (hr != 0) return false;
        try
        {
            var put = Fn<PutBoolFn>(s3, 7);
            return put(s3, 0) == 0;
        }
        finally { Marshal.Release(s3); }
    }

    static IntPtr SurfaceTexture(IDirect3DSurface surface)
    {
        IntPtr native = ((IWinRTObject)surface).NativeObject.ThisPtr;
        var iidAccess = IidDxgiInterfaceAccess;
        int hr = Marshal.QueryInterface(native, in iidAccess, out IntPtr access);
        if (hr != 0) throw new COMException($"QueryInterface IDirect3DDxgiInterfaceAccess failed 0x{hr:X8}", hr);
        try
        {
            var get = Fn<GetInterfaceFn>(access, 3);
            var iidTexture = IidTexture2D;
            hr = get(access, in iidTexture, out IntPtr tex);
            if (hr != 0) throw new COMException($"GetInterface ID3D11Texture2D failed 0x{hr:X8}", hr);
            return tex;
        }
        finally { Marshal.Release(access); }
    }

    void CreateOwnTexture(Entry e, int w, int h)
    {
        if (e.Tex != IntPtr.Zero) { Marshal.Release(e.Tex); e.Tex = IntPtr.Zero; }
        var desc = new Texture2DDesc
        {
            Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1,
            Format = DXGI_FORMAT_B8G8R8A8_UNORM, Usage = D3D11_USAGE_DEFAULT,
        };
        desc.SampleDesc = new SampleDesc { Count = 1, Quality = 0 };
        var create = Fn<CreateTexture2DFn>(_device, 5);
        if (create(_device, ref desc, IntPtr.Zero, out IntPtr tex) == 0 && tex != IntPtr.Zero)
        {
            e.Tex = tex;
            e.TexW = w;
            e.TexH = h;
            e.CropValid = false;
        }
    }

    bool EnsureStaging(Entry e, int w, int h)
    {
        if (e.Staging != IntPtr.Zero && e.StagingW == w && e.StagingH == h) return true;
        if (e.Staging != IntPtr.Zero) { Marshal.Release(e.Staging); e.Staging = IntPtr.Zero; }
        var desc = new Texture2DDesc
        {
            Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1,
            Format = DXGI_FORMAT_B8G8R8A8_UNORM, Usage = D3D11_USAGE_STAGING, CPUAccessFlags = D3D11_CPU_ACCESS_READ,
        };
        desc.SampleDesc = new SampleDesc { Count = 1, Quality = 0 };
        var create = Fn<CreateTexture2DFn>(_device, 5);
        if (create(_device, ref desc, IntPtr.Zero, out IntPtr tex) != 0 || tex == IntPtr.Zero) return false;
        e.Staging = tex;
        e.StagingW = w;
        e.StagingH = h;
        return true;
    }

    /// <summary>
    /// 刚起的 WGC 会话第一帧要一两帧（16–50ms）才到：抓取线程在这里最多等 <paramref name="maxMs"/>，
    /// 免得首帧玻璃先闪一下 PrintWindow 快照。只等刚启动（&lt;500ms）且还没有帧的会话，启动失败的窗口不拖时间。
    /// </summary>
    public void WaitFirstFrames(IReadOnlyList<WindowSpot> windows, int maxMs)
    {
        long until = Environment.TickCount64 + maxMs;
        while (true)
        {
            bool pending = false;
            long now = Environment.TickCount64;
            lock (_gate)
            {
                foreach (var w in windows)
                {
                    if (_entries.TryGetValue(w.Hwnd, out var e) && !e.Dead && e.Tex == IntPtr.Zero && now - e.StartedAt < 500)
                    {
                        pending = true;
                        break;
                    }
                }
            }
            if (!pending || now >= until) return;
            Thread.Sleep(4);
        }
    }

    /// <summary>
    /// 取窗口在 <paramref name="winRect"/> 与 <paramref name="region"/> 交集里的最新画面。
    /// 返回 false 表示这个窗口还没有可用帧（刚起会话或启动失败），调用方应退回 PrintWindow 画它。
    /// </summary>
    public bool TryReadCrop(IntPtr hwnd, RECT winRect, RECT region, out RECT cropRect, out byte[] pixels, out bool hasAlpha)
    {
        cropRect = default; pixels = []; hasAlpha = false;
        Entry? e;
        lock (_gate)
        {
            if (!_entries.TryGetValue(hwnd, out e) || e.Dead) return false;
            e.LastWanted = Environment.TickCount64;
        }
        var inter = Intersect(winRect, region);
        if (inter.Width <= 0 || inter.Height <= 0) return false;

        lock (_d3dLock)
        {
            if (e.Tex == IntPtr.Zero) return false;
            int sx = inter.Left - winRect.Left, sy = inter.Top - winRect.Top;
            int w = Math.Min(inter.Width, e.TexW - sx);
            int h = Math.Min(inter.Height, e.TexH - sy);
            if (w <= 0 || h <= 0) return false;
            var box = new Box
            {
                Left = (uint)sx, Top = (uint)sy, Front = 0,
                Right = (uint)(sx + w), Bottom = (uint)(sy + h), Back = 1,
            };
            var actual = new RECT(inter.Left, inter.Top, inter.Left + w, inter.Top + h);
            if (!e.Fresh && e.CropValid && e.Crop is not null && e.Crop.Length == w * h * 4
                && e.CropRect.Equals(actual) && e.CropBox.Left == box.Left && e.CropBox.Top == box.Top
                && e.CropBox.Right == box.Right && e.CropBox.Bottom == box.Bottom
                && e.CropTexW == e.TexW && e.CropTexH == e.TexH)
            {
                cropRect = e.CropRect; pixels = e.Crop; hasAlpha = e.CropHasAlpha;
                return true;
            }
            if (!EnsureStaging(e, w, h)) return false;
            var copy = Fn<CopySubresourceRegionFn>(_context, 46);
            copy(_context, e.Staging, 0, 0, 0, 0, e.Tex, 0, ref box);
            var map = Fn<MapFn>(_context, 14);
            if (map(_context, e.Staging, 0, D3D11_MAP_READ, 0, out var mapped) != 0 || mapped.Data == IntPtr.Zero) return false;
            int bytes = w * h * 4;
            if (e.Crop is null || e.Crop.Length != bytes) e.Crop = new byte[bytes];
            try
            {
                for (int y = 0; y < h; y++)
                    Marshal.Copy(IntPtr.Add(mapped.Data, (int)(y * mapped.RowPitch)), e.Crop, y * w * 4, w * 4);
            }
            finally
            {
                var unmap = Fn<UnmapFn>(_context, 15);
                unmap(_context, e.Staging, 0);
            }
            // WGC 给普通窗口的 alpha 常常全是 0：那是有内容的窗口，按不透明处理；
            // alpha 全 0 且颜色也全 0 才是真透明的浮层，保留 alpha=0（混合时不画任何东西）。
            bool anyAlpha = false, anyColour = false;
            for (int i = 0; i + 3 < bytes; i += 4)
            {
                if (e.Crop[i + 3] != 0) anyAlpha = true;
                if ((e.Crop[i] | e.Crop[i + 1] | e.Crop[i + 2]) != 0) anyColour = true;
                if (anyAlpha && anyColour) break;
            }
            if (!anyAlpha && anyColour)
            {
                for (int i = 3; i < bytes; i += 4) e.Crop[i] = 255;
                e.CropHasAlpha = false;
            }
            else e.CropHasAlpha = anyAlpha;

            e.CropValid = true;
            e.CropRect = actual;
            e.CropBox = box;
            e.CropTexW = e.TexW;
            e.CropTexH = e.TexH;
            e.Fresh = false;

            cropRect = actual;
            pixels = e.Crop;
            hasAlpha = e.CropHasAlpha;
            return true;
        }
    }

    void QueueClose(Entry e)
    {
        lock (_gate) e.Dead = true;
        var handler = e.Handler;
        var pool = e.Pool;
        var session = e.Session;
        var hwnd = e.Hwnd;
        e.Handler = null;
        // WGC 的 Close/Dispose 在 GraphicsCapture.dll 里可能卡住（Godrez 实测过锁死）；放到后台线程，
        // 卡住也不拖住 Dock 的捕获线程。
        Task.Run(() =>
        {
            try { if (handler is not null && pool is not null) pool.FrameArrived -= handler; } catch (Exception) { }
            try { session?.Dispose(); } catch (Exception) { }
            try { pool?.Dispose(); } catch (Exception) { }
            lock (_d3dLock)
            {
                if (e.Tex != IntPtr.Zero) { Marshal.Release(e.Tex); e.Tex = IntPtr.Zero; }
                if (e.Staging != IntPtr.Zero) { Marshal.Release(e.Staging); e.Staging = IntPtr.Zero; }
            }
            Log.Info($"WindowCapture: stopped WGC 0x{hwnd:X}");
        });
    }

    static RECT Intersect(RECT a, RECT b) =>
        new(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom));

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr hWnd);
}
