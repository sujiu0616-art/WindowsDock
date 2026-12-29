using System.Runtime.InteropServices;
using System.Text;
using WindowsDock.Interop;

namespace WindowsDock.Core;

/// <summary>
/// 诊断命令 <c>--probe-capture</c>：验证本机 <c>PrintWindow(PW_RENDERFULLCONTENT)</c> 能否拿到真实画面，
/// 作为 WDA 排他截屏（本机抓黑）的替代候选。结果写到 <c>%TEMP%\wd-capture-probe.txt</c>。
/// </summary>
internal static class CaptureProbe
{
    const uint PW_RENDERFULLCONTENT = 2;
    const uint SRCCOPY = 0x00CC0020;
    const int Sample = 3;

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr hdc, int x, int y);

    public static int Run()
    {
        var lines = new List<string>();
        try
        {
            var desktop = GetDesktopWindow();
            Probe(lines, "Desktop", desktop);
            Probe(lines, "Progman", FindWindow("Progman", null));
            Probe(lines, "WorkerW", FindWindow("WorkerW", null));
            var hits = 0;
            EnumWindows((h, _) =>
            {
                if (hits >= 12 || !IsWindowVisible(h)) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == (uint)Environment.ProcessId) return true;
                GetWindowRect(h, out var r);
                if (r.Width < 200 || r.Height < 150) return true;
                var sb = new StringBuilder(160);
                GetWindowText(h, sb, 160);
                string title = sb.ToString().Trim();
                if (title.Length == 0) return true;
                Probe(lines, $"win {title}", h);
                hits++;
                return true;
            }, IntPtr.Zero);
            lines.Add($"isSupported GraphicsCapture: {(OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) ? "maybe" : "no")}");
        }
        catch (Exception ex)
        {
            lines.Add("probe failed: " + ex);
        }
        string path = Path.Combine(Path.GetTempPath(), "wd-capture-probe.txt");
        File.WriteAllLines(path, lines);
        return 0;
    }

    static void Probe(List<string> lines, string label, IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) { lines.Add($"{label}: <null>"); return; }
        if (!GetWindowRect(hwnd, out var r) || r.Width <= 0 || r.Height <= 0) { lines.Add($"{label}: no rect"); return; }
        int w = r.Width, h = r.Height;
        IntPtr screen = GetDC(IntPtr.Zero);
        IntPtr mem = CreateCompatibleDC(screen);
        IntPtr bmp = CreateCompatibleBitmap(screen, w, h);
        IntPtr old = SelectObject(mem, bmp);
        bool ok = PrintWindow(hwnd, mem, PW_RENDERFULLCONTENT);
        if (!ok) ok = PrintWindow(hwnd, mem, 0);
        long sr = 0, sg = 0, sb = 0;
        int n = 0;
        for (int iy = 0; iy < Sample; iy++)
        for (int ix = 0; ix < Sample; ix++)
        {
            int x = (int)((ix + 0.5) * w / Sample), y = (int)((iy + 0.5) * h / Sample);
            uint c = GetPixel(mem, x, y);
            if (c == 0xFFFFFFFF) continue;   // CLR_INVALID
            sb += c & 0xFF; sg += (c >> 8) & 0xFF; sr += (c >> 16) & 0xFF; n++;
        }
        SelectObject(mem, old);
        DeleteObject(bmp);
        DeleteDC(mem);
        ReleaseDC(IntPtr.Zero, screen);
        string mean = n == 0 ? "n/a" : $"({sr / n},{sg / n},{sb / n})";
        lines.Add($"{label}: {w}x{h} printOk={ok} mean={mean} n={n}");
    }
}
