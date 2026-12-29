using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WindowsDock.Interop;
using WinRT;
using static WindowsDock.Interop.NativeMethods;

namespace WindowsDock.Core;

/// <summary>
/// Windows.Graphics.Capture 抓显示器（DWM 合成后的真实画面，排除本进程窗口后就是玻璃背后的内容）。
/// 替代 WDA_EXCLUDEFROMCAPTURE + GDI BitBlt（本机读成纯黑）与 PrintWindow 合成（丢遮挡/透明）。
/// </summary>
internal sealed class GraphicsCaptureSource : IDisposable
{
    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint featureLevelCount, uint sdkVersion,
        out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("d3d11.dll")]
    static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll")]
    static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    static extern int RoGetActivationFactory(IntPtr classId, in Guid iid, out IntPtr factory);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(IntPtr window, in Guid iid, out IntPtr result);
        [PreserveSig] int CreateForMonitor(IntPtr monitor, in Guid iid, out IntPtr result);
    }

    const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;

    Direct3D11CaptureFramePool? _pool;
    GraphicsCaptureSession? _session;
    GraphicsCaptureItem? _item;
    IDirect3DDevice? _device;
    int _started;
    readonly List<IntPtr> _excluded = new();

    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool IsRunning => _started != 0;

    /// <summary>新的一帧（BGRA，自上而下，宽*高*4 字节）。在捕获线程回调。</summary>
    public event Action<byte[], int, int>? FrameReady;

    public static bool IsSupported
    {
        get
        {
            try { return GraphicsCaptureSession.IsSupported(); }
            catch (Exception) { return false; }
        }
    }

    public bool Start(IntPtr hmonitor)
    {
        if (_started != 0 || hmonitor == IntPtr.Zero) return false;
        if (!IsSupported) { Log.Info("GraphicsCapture: not supported on this system"); return false; }
        try
        {
            _item = CreateItem(hmonitor);
            var size = _item.Size;
            Width = size.Width;
            Height = size.Height;
            _device = CreateDevice();
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2,
                new SizeInt32 { Width = Width, Height = Height });
            _pool.FrameArrived += OnFrame;
            _session = _pool.CreateCaptureSession(_item);
            try { _session.IsCursorCaptureEnabled = false; } catch (Exception) { /* 旧版本可能没有 */ }
            ExcludeOwnWindows();
            _session.StartCapture();
            _started = 1;
            Log.Info($"GraphicsCapture: started {Width}x{Height}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "GraphicsCapture start");
            Dispose();
            return false;
        }
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref _started, 0) == 0) return;
        RestoreOwnWindows();
        try { _session?.Dispose(); } catch (Exception) { }
        try { _pool?.Dispose(); } catch (Exception) { }
        try { _item = null; _device = null; } catch (Exception) { }
        _session = null;
        _pool = null;
    }

    /// <summary>把本进程的顶层窗口从捕获里排除（GraphicsCapture 会真正移除窗口、露出背后内容）。</summary>
    void ExcludeOwnWindows()
    {
        uint pid = (uint)Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            if (GetWindowThreadProcessId(h, out uint p) == 0 || p != pid) return true;
            if (SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE)) _excluded.Add(h);
            return true;
        }, IntPtr.Zero);
    }

    void RestoreOwnWindows()
    {
        foreach (IntPtr h in _excluded) SetWindowDisplayAffinity(h, WDA_NONE);
        _excluded.Clear();
    }

    public void Dispose() => Stop();

    void OnFrame(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            using var frame = sender.TryGetNextFrame();
            using var surface = frame.Surface;
            var bitmap = SoftwareBitmap.CreateCopyFromSurfaceAsync(surface).AsTask().GetAwaiter().GetResult();
            using (bitmap)
            {
                int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
                int bytes = w * h * 4;
                var buffer = new Windows.Storage.Streams.Buffer((uint)bytes);
                bitmap.CopyToBuffer(buffer);
                var pixels = new byte[bytes];
                using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(pixels);
                FrameReady?.Invoke(pixels, w, h);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "GraphicsCapture frame");
        }
    }

    static GraphicsCaptureItem CreateItem(IntPtr hmonitor) => CreateItemCore(hmonitor, monitor: true);

    /// <summary>按窗口 HWND 建捕获项（逐窗口 WGC，见 Core/WindowCapture.cs）。</summary>
    internal static GraphicsCaptureItem CreateWindowItem(IntPtr hwnd) => CreateItemCore(hwnd, monitor: false);

    static GraphicsCaptureItem CreateItemCore(IntPtr handle, bool monitor)
    {
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        int hr = WindowsCreateString(className, className.Length, out IntPtr hstring);
        if (hr != 0) throw new COMException($"WindowsCreateString failed 0x{hr:X8}", hr);
        try
        {
            var interopIid = typeof(IGraphicsCaptureItemInterop).GUID;
            hr = RoGetActivationFactory(hstring, in interopIid, out IntPtr factory);
            if (hr != 0) throw new COMException($"RoGetActivationFactory failed 0x{hr:X8}", hr);
            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factory);
                // IGraphicsCaptureItem 的 IID（WinRT 接口；CsWinRT 的 GuidGenerator 对运行时类返回的 IID 不可靠）
                var itemIid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
                IntPtr itemPtr;
                hr = monitor
                    ? interop.CreateForMonitor(handle, in itemIid, out itemPtr)
                    : interop.CreateForWindow(handle, in itemIid, out itemPtr);
                if (hr != 0) throw new COMException($"{(monitor ? "CreateForMonitor" : "CreateForWindow")} failed 0x{hr:X8}", hr);
                try { return MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPtr); }
                finally { Marshal.Release(itemPtr); }
            }
            finally { Marshal.Release(factory); }
        }
        finally { WindowsDeleteString(hstring); }
    }

    static IDirect3DDevice CreateDevice()
    {
        // D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20；D3D_DRIVER_TYPE_HARDWARE = 1；D3D11_SDK_VERSION = 7
        int hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7,
            out IntPtr device, out _, out IntPtr context);
        if (hr != 0) throw new COMException($"D3D11CreateDevice failed 0x{hr:X8}", hr);
        try
        {
            var dxgiIid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");   // IDXGIDevice
            hr = Marshal.QueryInterface(device, in dxgiIid, out IntPtr dxgi);
            if (hr != 0) throw new COMException($"QueryInterface IDXGIDevice failed 0x{hr:X8}", hr);
            try
            {
                hr = CreateDirect3D11DeviceFromDXGIDevice(dxgi, out IntPtr inspectable);
                if (hr != 0) throw new COMException($"CreateDirect3D11DeviceFromDXGIDevice failed 0x{hr:X8}", hr);
                try { return MarshalInspectable<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally
        {
            if (context != IntPtr.Zero) Marshal.Release(context);
            Marshal.Release(device);
        }
    }
}
