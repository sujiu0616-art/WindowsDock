using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WindowsDock.Core;
using WindowsDock.Interop;
using static WindowsDock.Interop.NativeMethods;

namespace WindowsDock.UI;

/// <summary>
/// 玻璃的"液态"副本（2026-12-19 用户定案：只保留这一层，动态也用它）。没有系统模糊垫底了：Dock 板和灵动岛的整块
/// 玻璃就是这里按帧交出来的一张"玻璃底下那一块"的像素（<see cref="LiquidGlass"/>：很轻的模糊 + 边缘折射），
/// 由墨水层画出来，着色、描边、阴影仍归 <see cref="GlassStyle"/>，叠在这张副本上面。
///
/// 怎么跟上背后：
/// <list type="bullet">
/// <item><b>静止时</b>不做排他截屏：每 200ms 用**普通截屏**（不排他、什么都不碰）探一次板外那一圈
///   （<see cref="LiquidGlass.ChangeScore"/>：按 16px 块取最动静的一块，细动条也不会被平均掉）；
///   <see cref="BackdropWatch"/> 的窗口事件（切前台/开关/最小化/拖动）来了就立刻开始动。</item>
/// <item><b>背后在动</b>：连着用排他截屏（<see cref="BackdropSample"/>：那一两帧里本进程窗口从录屏/截屏里消失）
///   一帧一帧地截，逐帧比较前后两张（都剔了自家窗口，整块区域都能比），有新画面就重画副本推上去；
///   连续两次一样才算静止、回到低频探测。每次截的是板 + <see cref="DefaultMarginPx"/> 的一圈，
///   两张之间只要有变化就一直截，所以没有"从磨砂切回清晰"的淡入淡出，只有副本在跟着变。</item>
/// <item>本进程自己的像素变了（Dock 放大/滑动/标签、灵动岛移动或换内容）：调用方每帧调 <see cref="NoteOwnChange"/>，
///   之后的探测只用来对基线、不参与"背后动了"的判断；另一块玻璃面（让位到 Dock 下面的灵动岛）从比较里挖掉。</item>
/// </list>
/// 板来回滑动/形变不重截：副本的截取区域是围着板留了一圈余量的（板动时只从同一份原始像素里按新位置重画轮廓），
/// 真跑出区域才换区域重截。首次出现淡入 120ms；之后换副本直接替换（背后在动时每一帧都是新画面）。
///
/// 状态全在 UI 线程上；后台线程只做截屏和模糊，结果带代号回来，期间板藏了/换了代就丢掉。
/// </summary>
internal sealed class GlassMaterial
{
    /// <summary>截取区域比板每边多留的宽度（物理像素）：模糊取样、折射带，以及板滑动/呼吸/展开时的余量。</summary>
    public const int DefaultMarginPx = 24;
    const int IdleProbeMs = 200;
    const int MotionIntervalMs = 16;
    /// <summary>连续两次排他截屏一模一样才算静止。</summary>
    const int CalmFrames = 2;
    const int FadeStepMs = 24, FadeInMs = 120;

    static readonly List<GlassMaterial> All = new();
    static int _ownVersion;

    /// <summary>本进程有窗口刚重画过、可能压在玻璃附近：所有玻璃的下一次探测只对基线，不参与"背后动了"的判定。</summary>
    public static void NoteOwnChange() => Interlocked.Increment(ref _ownVersion);

    /// <summary>窗口事件（切前台 / 开关 / 最小化 / 被拖动）说玻璃背后可能有东西在变：所有在用的玻璃马上开始截。</summary>
    public static void RefreshAll()
    {
        foreach (var material in All) material.Nudge();
    }

    readonly string _name;
    readonly int _margin;
    readonly Action<double, double, double> _onMean;
    readonly Action _changed;
    readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer _timer, _fadeTimer;
    ProbeState _probe = new();
    bool _probing;

    volatile bool _active;

    internal static bool HasActiveMaterials
    {
        get { lock (All) return All.Any(m => m._active); }
    }
    int _generation;
    bool _busy, _moving, _needCapture, _firstCopy;
    int _calm, _ownSeen, _failures;
    long _fadeAt = -1;
    long _captureStartedAt;

    /// <summary>板此刻在屏幕上的矩形（物理像素；收起时可能是负坐标，不裁 —— 位图尺寸保持不变）与圆角半径。</summary>
    RECT _plate;
    int _radius;
    /// <summary>当前副本的截取区域（已裁到显示器内）。</summary>
    RECT _region;
    int _bytes;

    // 当前副本：轻模糊、边缘用的更清晰的一份、以及 1/4 大小缩略图基线（用于判断背后是否还在动）。
    // 原始 raw 与渲染临时画布用完即还 BufferCache，不再常驻。
    byte[]? _soft, _rim, _thumb;
    int _thumbBytes;

    // 位图复用：板的尺寸没变就接着写同一张 WriteableBitmap（滑动/退场时板只挪位置），尺寸变了才重建。
    // 不能用 CroppedBitmap 去"裁"一张 WriteableBitmap 来省重建：派生视图会直接读它的后备缓冲，
    // 绕过 WPF 的双缓冲握手，跟下一帧的写入撞锁（0x88982F0D，2026-12-26 实测）。
    WriteableBitmap? _bitmap;
    /// <summary>WIC 位图上已有别人持有的读/写锁（<see cref="WriteableBitmap.WritePixels"/> 撞上渲染线程）。</summary>
    const uint WicBitmapLocked = 0x88982F0D;

    /// <summary>画在墨水层最底下的那一层：盖住 <see cref="BitmapRect"/>（屏幕像素），按 <see cref="Opacity"/> 混合。</summary>
    public BitmapSource? Bitmap { get; private set; }
    public RECT BitmapRect { get; private set; }
    public double Opacity { get; private set; }

    public GlassMaterial(string name, Action<double, double, double> onMean, Action changed, int marginPx = DefaultMarginPx)
    {
        _name = name;
        _margin = marginPx;
        _onMean = onMean;
        _changed = changed;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(IdleProbeMs) };
        _timer.Tick += (_, _) => Pump();
        _fadeTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(FadeStepMs) };
        _fadeTimer.Tick += (_, _) => Step();
        lock (All) All.Add(this);
    }

    /// <summary>板出来了：开始跟。重复调用没事。</summary>
    public void Activate()
    {
        if (_active) return;
        lock (All) if (!All.Contains(this)) All.Add(this);
        _active = true;
        _moving = false;
        _needCapture = true;
        _calm = _failures = 0;
        _firstCopy = true;
        _probe.Reset();
        Opacity = 0;
        _fadeTimer.Stop();
        Schedule();
        Pump();
    }

    public void Deactivate()
    {
        if (!_active) return;
        _active = false;
        _generation++;
        _timer.Stop();
        _fadeTimer.Stop();
        _moving = _needCapture = _firstCopy = false;
        _calm = _failures = 0;
        Opacity = 0;
        DropCopy();
        // 在途探测仍持有旧实例，完成回调负责释放，避免缓冲被提前归还。
        if (!_probing) _probe.Dispose();
        _probe = new ProbeState();
        // 停用后从静态表摘除：否则音乐岛重建等情况下旧实例连同计时器、回调、探测缓冲被永久钉住。
        lock (All) All.Remove(this);
        bool anyActive;
        lock (All) anyActive = All.Any(m => m._active);
        // 所有玻璃都藏了：停掉逐窗口 WGC 会话，别让背后的视频窗口一直往我们这儿送帧。
        if (!anyActive) BackdropSample.ReleaseLiveCaptures();
        _changed();
    }

    /// <summary>板此刻在屏幕上的矩形（物理像素，可以是滑动/形变中的位置）：拿现有副本按新位置重画；盖不住才换区域重截。</summary>
    public void SetShape(RECT platePx, int radiusPx)
    {
        if (platePx.Equals(_plate) && radiusPx == _radius) return;
        _plate = platePx;
        _radius = radiusPx;
        if (!_active || platePx.Width <= 0 || platePx.Height <= 0) return;
        if (Render()) return;
        _moving = true;
        _calm = 0;
        _needCapture = true;
        if (!_busy) Pump();
    }

    void Nudge()
    {
        if (!_active) return;
        _moving = true;
        _calm = 0;
        _needCapture = true;
        if (!_busy) Pump();
    }

    void Schedule()
    {
        if (!_active) return;
        int ms = _failures > 0
            ? Math.Min(60 * (1 << Math.Min(_failures, 5)), 2000)
            : _moving || _needCapture ? MotionIntervalMs : IdleProbeMs;
        _timer.Interval = TimeSpan.FromMilliseconds(ms);
        if (!_timer.IsEnabled) _timer.Start();
    }

    /// <summary>定时器每拍一次（以及被事件叫醒时）：该截就截，该探就探。上一枪还没回来就等下一拍。</summary>
    void Pump()
    {
        if (!_active || _busy) return;
        if (_plate.Width <= 0 || _plate.Height <= 0) { Schedule(); return; }
        int own = Volatile.Read(ref _ownVersion);
        bool resync = own != _ownSeen;
        _ownSeen = own;
        if (_moving || _needCapture)
        {
            _needCapture = false;
            StartCapture();
        }
        else StartProbe(resync);
    }

    void StartCapture()
    {
        if (!ActiveRegion(out var region)) { Schedule(); return; }
        int w = region.Width, h = region.Height;
        int bytes = checked(w * h * 4);
        int thumbBytes = LiquidGlass.ThumbBytes(w, h);
        _busy = true;
        int gen = _generation;
        _captureStartedAt = Environment.TickCount64;
        if (GlassMonitor.Enabled)
            GlassMonitor.Note($"{_name} capture-start region={region.Left},{region.Top},{w}x{h} plate={_plate.Left},{_plate.Top},{_plate.Width}x{_plate.Height} radius={_radius} gen={gen}");
        Task.Run(() =>
        {
            using var timing = PerfTrace.Measure("glass.capture");
            byte[]? raw = null, soft = null, rim = null, scratch = null, thumb = null;
            bool ok = false;
            (double R, double G, double B) mean = default, topMean = default;
            RECT plateSnapshot = _plate;
            try
            {
                int tw = LiquidGlass.ThumbWidth(w), th = LiquidGlass.ThumbHeight(h);
                raw = BufferCache.Rent(bytes);
                soft = BufferCache.Rent(thumbBytes);
                rim = BufferCache.Rent(bytes);
                scratch = BufferCache.Rent(bytes);
                thumb = BufferCache.Rent(thumbBytes);
                bool captured;
                using (PerfTrace.Measure("glass.acquire")) captured = BackdropSample.CapturePixels(region, true, raw);
                if (captured)
                {
                    var source = raw.AsSpan(0, bytes);
                    using (PerfTrace.Measure("glass.blur"))
                    {
                        using (PerfTrace.Measure("glass.downsample"))
                            LiquidGlass.Downsample2x(source, w, h, thumb.AsSpan(0, thumbBytes));
                        // 模糊层在 1/4 缩略图上计算，边缘层保留全分辨率。
                        using (PerfTrace.Measure("glass.blur-soft"))
                            LiquidGlass.Blur(thumb.AsSpan(0, thumbBytes), soft.AsSpan(0, thumbBytes), scratch.AsSpan(0, thumbBytes), tw, th, Math.Max(1, LiquidGlass.BlurRadiusPx / 2));
                        using (PerfTrace.Measure("glass.blur-rim"))
                            if (!RimBlur.TryBlur(source, rim.AsSpan(0, bytes), scratch.AsSpan(0, bytes), w, h, LiquidGlass.RimBlurRadiusPx))
                                LiquidGlass.Blur(source, rim.AsSpan(0, bytes), scratch.AsSpan(0, bytes), w, h, LiquidGlass.RimBlurRadiusPx);
                    }
                    var localPlate = new RECT(plateSnapshot.Left - region.Left, plateSnapshot.Top - region.Top,
                        plateSnapshot.Right - region.Left, plateSnapshot.Bottom - region.Top);
                    mean = LiquidGlass.PlateMean(source, w, h, localPlate);
                    int band = Math.Min(15, Math.Max(1, localPlate.Height / 4));
                    var topRect = new RECT(localPlate.Left, localPlate.Top, localPlate.Right, localPlate.Top + band);
                    topMean = LiquidGlass.Mean(source, w, h, topRect);
                    if (GlassMonitor.Enabled)
                        GlassMonitor.Dump(_name == "Dock glass" ? "dock-raw" : "island-raw", raw, w, h);
                    ok = true;
                }
            }
            catch (Exception ex) { Log.Error(ex, $"{_name}: capturing the backdrop"); }
            finally
            {
                // raw 与 scratch 用完即还，不再常驻
                Return(raw);
                if (scratch is not null) BufferCache.Return(scratch);
                if (!ok) { Return(soft); Return(rim); Return(thumb); soft = rim = thumb = null; }
                _dispatcher.BeginInvoke(DispatcherPriority.Render, () => Captured(gen, ok, region, w, h, soft, rim, thumb, thumbBytes, mean, topMean));
            }
        });
    }

    void Captured(int gen, bool ok, RECT region, int w, int h, byte[]? soft, byte[]? rim, byte[]? thumb, int thumbBytes, (double R, double G, double B) mean, (double R, double G, double B) topMean)
    {
        _busy = false;
        if (gen != _generation || !_active)
        {
            Return(soft); Return(rim); Return(thumb);
            Schedule();
            return;
        }
        if (!ok)
        {
            _failures++;
            if (GlassMonitor.Enabled) GlassMonitor.Note($"{_name} captured FAILED region={region.Left},{region.Top},{w}x{h} failures={_failures}");
            _needCapture = true;
            Schedule();
            return;
        }
        _failures = 0;
        int bytes = w * h * 4;
        double score = double.NaN;
        if (_thumb is not null && thumb is not null && _bytes == bytes && _thumbBytes == thumbBytes && _region.Equals(region))
            score = LiquidGlass.ChangeScoreHalf(_thumb.AsSpan(0, thumbBytes), thumb.AsSpan(0, thumbBytes), w, h, default, ReadOnlySpan<RECT>.Empty);
        if (GlassMonitor.Enabled)
            GlassMonitor.Note($"{_name} captured ok={ok} region={region.Left},{region.Top},{w}x{h} mean=({mean.R:F1},{mean.G:F1},{mean.B:F1}) topMean=({topMean.R:F1},{topMean.G:F1},{topMean.B:F1}) score={score:F2} moving={_moving} calm={_calm} opacity={Opacity:F2} elapsed={Environment.TickCount64 - _captureStartedAt}ms");
        if (mean.R + mean.G + mean.B > 0) _onMean(mean.R, mean.G, mean.B);
        Return(_soft); Return(_rim); Return(_thumb);
        _soft = soft; _rim = rim; _thumb = thumb; _thumbBytes = thumbBytes;
        _region = region; _bytes = bytes;
        if (_firstCopy)
        {
            _firstCopy = false;
            Opacity = 0;
            _fadeAt = -1;
            if (!_fadeTimer.IsEnabled) _fadeTimer.Start();
        }
        if (!Render()) { _needCapture = true; _moving = true; }
        if (!double.IsNaN(score) && !LiquidGlass.IsMoving(score))
        {
            if (++_calm >= CalmFrames && _moving)
            {
                _moving = false;
                _calm = 0;
                _probe.Reset();   // 探测的基线是动之前的，回去之后第一枪只重新对基线
            }
        }
        else _calm = 0;
        Schedule();
    }

    void StartProbe(bool resync)
    {
        if (!ActiveRegion(out var region)) { Schedule(); return; }
        RECT plate = _plate;
        RECT[] masks = OtherPlates(region);
        _busy = true;
        _probing = true;
        var probe = _probe;
        int gen = _generation;
        Task.Run(() =>
        {
            using var timing = PerfTrace.Measure("glass.probe");
            double score = 0;
            bool ok = false;
            try { (score, ok) = probe.Compare(region, plate, masks, resync); }
            catch (Exception ex) { Log.Error(ex, $"{_name}: probing the backdrop"); }
            _dispatcher.BeginInvoke(DispatcherPriority.Background, () => Probed(probe, gen, score, ok));
        });
    }

    void Probed(ProbeState probe, int gen, double score, bool ok)
    {
        _probing = false;
        if (!ReferenceEquals(probe, _probe)) probe.Dispose();
        _busy = false;
        if (gen != _generation || !_active) { Schedule(); return; }
        // 亮度读数已改从 Captured 的 raw 直接取（见上），探测只负责判断背后动没动。
        if (GlassMonitor.Enabled) GlassMonitor.Note($"{_name} probe ok={ok} score={score:F2} moving={LiquidGlass.IsMoving(score)}");
        if (ok && LiquidGlass.IsMoving(score))
        {
            _moving = true;
            _calm = 0;
            _needCapture = true;
            Pump();
            return;
        }
        Schedule();
    }

    /// <summary>截取/探测用的区域：现有副本的原始像素盖得住板就用现有的（区域稳定、不重复分配），否则围着板的可见部分重新划。</summary>
    bool ActiveRegion(out RECT region)
    {
        var monitor = MonitorOf(_plate);
        var vis = Intersect(_plate, monitor);
        if (vis.Width <= 0 || vis.Height <= 0) { region = default; return false; }
        if (_soft is not null && _region.Width > 0 && Covered(_plate, _region, monitor)) { region = _region; return true; }
        region = Intersect(new RECT(vis.Left - _margin, vis.Top - _margin, vis.Right + _margin, vis.Bottom + _margin), monitor);
        return region.Width > 0 && region.Height > 0;
    }

    /// <summary>用现有原始像素按板此刻的矩形重画。没有副本、或板露出的部分盖不住时返回 false。</summary>
    bool Render()
    {
        using var timing = PerfTrace.Measure("glass.render");
        if (_soft is null || _rim is null || _plate.Width <= 0 || _plate.Height <= 0) return false;
        var monitor = MonitorOf(_plate);
        var vis = Intersect(_plate, monitor);
        if (vis.Width <= 0 || vis.Height <= 0) return true;   // 整块在屏幕外：没有要画的东西
        if (_region.Width <= 0 || !Covered(_plate, _region, monitor)) return false;
        int pw = _plate.Width, ph = _plate.Height;
        int bytes = checked(pw * ph * 4);
        byte[]? pixels = BufferCache.Rent(bytes);
        try
        {
            LiquidGlass.RenderHalfSoft(_soft.AsSpan(0, _thumbBytes), _rim.AsSpan(0, _bytes), _region.Width, _region.Height,
                _plate.Left - _region.Left, _plate.Top - _region.Top, pw, ph, _radius, pixels.AsSpan(0, bytes));
            if (_bitmap is null || _bitmap.PixelWidth != pw || _bitmap.PixelHeight != ph)
                _bitmap = new WriteableBitmap(pw, ph, 96, 96, PixelFormats.Bgra32, null);
            // 渲染线程还在读上一帧时写入会被拒：等 1ms 再试几次，别让异常把调用方的整个渲染帧打断。
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    _bitmap.WritePixels(new Int32Rect(0, 0, pw, ph), pixels, pw * 4, 0);
                    break;
                }
                catch (COMException ex) when (unchecked((uint)ex.HResult) == WicBitmapLocked && attempt < 4)
                {
                    Thread.Sleep(1);
                }
            }
        }
        finally
        {
            BufferCache.Return(pixels);
        }
        if (GlassMonitor.Enabled)
        {
            GlassMonitor.Note($"{_name} render plate={_plate.Left},{_plate.Top},{pw}x{ph} radius={_radius} region={_region.Left},{_region.Top},{_region.Width}x{_region.Height}");
            GlassMonitor.Dump(_name == "Dock glass" ? "dock-material" : "island-material", pixels, pw, ph);
        }
        Bitmap = _bitmap;
        BitmapRect = _plate;
        _changed();
        return true;
    }

    /// <summary>首次出现时快速淡入（120ms），之后换副本都是直接替换。</summary>
    void Step()
    {
        long now = Environment.TickCount64;
        double dt = _fadeAt < 0 ? FadeStepMs : Math.Min(now - _fadeAt, 100);
        _fadeAt = now;
        double next = Math.Min(1, Opacity + dt / FadeInMs);
        if (next != Opacity) { Opacity = next; _changed(); }
        if (next >= 1) { _fadeTimer.Stop(); _fadeAt = -1; }
    }

    void DropCopy()
    {
        Return(_soft); Return(_rim); Return(_thumb);
        _soft = _rim = _thumb = null;
        _region = default;
        _bytes = _thumbBytes = 0;
        Bitmap = null;
        _bitmap = null;
        BitmapRect = default;
    }

    static void Return(byte[]? array) => BufferCache.Return(array);

    static RECT Intersect(RECT a, RECT b) =>
        new(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom));

    /// <summary>板露在显示器里的那一块是不是整个落在 <paramref name="region"/> 里（板在屏幕外的部分不用管）。</summary>
    static bool Covered(RECT plate, RECT region, RECT monitor)
    {
        var vis = Intersect(plate, monitor);
        if (vis.Width <= 0 || vis.Height <= 0) return true;
        return region.Width > 0 && region.Height > 0
            && vis.Left >= region.Left && vis.Top >= region.Top && vis.Right <= region.Right && vis.Bottom <= region.Bottom;
    }

    /// <summary>板所在的显示器（整块，含任务栏）：屏幕坐标一律按它裁。</summary>
    static RECT MonitorOf(RECT r)
    {
        var centre = new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(MonitorFromPoint(centre, 2 /* MONITOR_DEFAULTTONEAREST */), ref info) ? info.rcMonitor : r;
    }

    /// <summary>别的玻璃面此刻在屏幕上的矩形（相对本块的截取区域，外扩一圈把贴身阴影和间隙也挖掉）。</summary>
    RECT[] OtherPlates(RECT region)
    {
        List<RECT>? masks = null;
        foreach (var other in All)
        {
            if (other == this || !other._active || other._plate.Width <= 0 || other._plate.Height <= 0) continue;
            var m = new RECT(other._plate.Left - 12, other._plate.Top - 12, other._plate.Right + 12, other._plate.Bottom + 12);
            (masks ??= new()).Add(new RECT(m.Left - region.Left, m.Top - region.Top, m.Right - region.Left, m.Bottom - region.Top));
        }
        return masks is null ? [] : [.. masks];
    }

    /// <summary>1/4 大小缩略图当探测基线，抓屏用的全尺寸缓冲只借一瞬间即归还 BufferCache；停用后由 <see cref="Dispose"/> 立刻放掉。</summary>
    sealed class ProbeState
    {
        byte[]? _lastThumb;
        RECT _region;

        public void Reset() { BufferCache.Return(_lastThumb); _lastThumb = null; _region = default; }
        public void Dispose() => Reset();

        /// <summary>截一张和上一张比；区域变化或 resync 时只记基线。</summary>
        public (double Score, bool Ok) Compare(RECT region, RECT plate, RECT[] masks, bool resync)
        {
            int w = region.Width, h = region.Height;
            int bytes = w * h * 4;
            int thumbBytes = LiquidGlass.ThumbBytes(w, h);
            if (bytes <= 0 || thumbBytes <= 0) { Reset(); return (0, false); }
            bool fresh = resync || _lastThumb is null || !_region.Equals(region) || _lastThumb.Length < thumbBytes;
            _region = region;
            if (_lastThumb is null || _lastThumb.Length < thumbBytes)
            {
                BufferCache.Return(_lastThumb);
                _lastThumb = BufferCache.Rent(thumbBytes);
                fresh = true;
            }
            byte[]? now = BufferCache.Rent(bytes);
            byte[]? nowThumb = BufferCache.Rent(thumbBytes);
            try
            {
                if (!BackdropSample.CapturePixels(region, false, now)) return (0, false);
                var local = new RECT(plate.Left - region.Left, plate.Top - region.Top, plate.Right - region.Left, plate.Bottom - region.Top);
                LiquidGlass.Downsample2x(now.AsSpan(0, bytes), w, h, nowThumb.AsSpan(0, thumbBytes));
                double score = 0;
                if (!fresh)
                    score = LiquidGlass.ChangeScoreHalf(_lastThumb.AsSpan(0, thumbBytes), nowThumb.AsSpan(0, thumbBytes), w, h, local, masks);
                (_lastThumb, nowThumb) = (nowThumb, _lastThumb);
                return (score, true);
            }
            finally
            {
                BufferCache.Return(now);
                BufferCache.Return(nowThumb);
            }
        }
    }
}
