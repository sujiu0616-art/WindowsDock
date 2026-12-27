using System.Runtime.InteropServices;

namespace WindowsDock.UI;

/// <summary>
/// 全局鼠标钩子：启动台开着时，面板矩形外任何位置按下左/右/中键都回调一次。
/// 只靠窗口失焦（<see cref="System.Windows.Window.Deactivated"/>）关不掉点在**不抢焦点**窗口上的点击
/// （Dock 是 WS_EX_NOACTIVATE、投影层是透明的、桌面挂件同理），用户 2026-12-28：「点击启动台外的区域也能关闭启动台」。
/// 只观察不拦截（<see cref="CallNextHookEx"/> 照常往下传），回调必须快；钩子只在启动台打开期间存在。
/// </summary>
internal sealed class OutsideClickWatcher : IDisposable
{
    const int WH_MOUSE_LL = 14;
    const int WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207, WM_XBUTTONDOWN = 0x020B;

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    readonly IntPtr _hwnd;
    readonly Action _onOutsideDown;
    readonly HookProc _proc;   // 保持引用：委托被 GC 后原生回调会野指针
    IntPtr _hook;

    public OutsideClickWatcher(IntPtr hwnd, Action onOutsideDown)
    {
        _hwnd = hwnd;
        _onOutsideDown = onOutsideDown;
        _proc = Callback;
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
    }

    IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && IsButtonDown(wParam) && _hwnd != IntPtr.Zero)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if (GetWindowRect(_hwnd, out RECT rect)
                && (info.pt.X < rect.Left || info.pt.X >= rect.Right || info.pt.Y < rect.Top || info.pt.Y >= rect.Bottom))
                _onOutsideDown();
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    static bool IsButtonDown(IntPtr wParam)
    {
        int message = wParam.ToInt32();
        return message == WM_LBUTTONDOWN || message == WM_RBUTTONDOWN
            || message == WM_MBUTTONDOWN || message == WM_XBUTTONDOWN;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
