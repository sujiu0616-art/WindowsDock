using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;

namespace WindowsDock.Core;

/// <summary>
/// 玻璃板、音乐灵动岛与图标共用的描边算法：沿 squircle 周长按实测曲线取色，
/// 左上最亮、左下最暗（屏幕角度 0° = 右、90° = 下，顺时针）。WPF 没有 conic-gradient 画刷，
/// 所以把轮廓压平后按角度逐段描：玻璃长条合并同色小段（平头端帽，避免半透明端帽重叠出亮斑），
/// 图标用逐段圆头线。图标描边走 <see cref="ContrastInk"/>，取与底板反差的方向（浅底深线、深底亮线）。
/// </summary>
internal static class RimStroke
{
    // 图标描边线宽相对边长的比例。2026-12-30：原来 0.008 在 Dock 82px 解码、70px 显示下只有 0.7px 物理像素，
    // 圆角斜向抗锯齿把它洗掉、只剩水平/垂直直边看得见（用户截图："四个角像没有，突然来了一横或一竖"）；
    // 提到 0.018（82px 画布≈1.5px、显示≈1.3px）四角才连成一条完整的线。倒角同步略加宽。
    public const double RimRatio = 0.018, BevelRatio = 0.012;
    /// <summary>浅底图标外描边里侧那圈半透明白倒角（比旧的 0x80 收一点，和深色反差线并存不抢戏）。</summary>
    public const byte LightPlateBevelAlpha = 0x55;

    /// <summary>实测玻璃高光标尺：屏幕角度 → 灰度（0–255）。</summary>
    static readonly (double Angle, double Shade)[] WhiteRimInk =
    {
        (0, 222.3), (10, 222.8), (17.4, 223), (28, 224), (40, 223.6), (52, 223), (62, 222.3),
        (72.6, 220.2), (82.8, 217.3), (90, 216), (98.8, 213.2), (107.3, 211),
        (116, 208), (122, 207.6), (130, 208), (140, 209.2), (152, 212.5), (156, 215.5), (160, 219.2),
        (162.6, 221), (170, 223.5), (178, 226), (186, 228.3), (197.3, 231),
        (205, 234), (212, 235.8), (220, 236.4), (225, 236.7), (232, 236.2), (242, 235.4), (252.7, 235),
        (256, 233.7), (262, 232.7), (270, 232.2), (275, 230.3), (287.4, 228),
        (295, 226.3), (305, 224.8), (315, 224.3), (325, 223.8), (332, 222.2), (342.7, 221), (350, 221.5),
        (360, 222.3),
    };
    static readonly double WhiteRimLo = WhiteRimInk.Min(s => s.Shade);
    static readonly double WhiteRimHi = WhiteRimInk.Max(s => s.Shade);

    static readonly ConcurrentDictionary<long, Pen> RoundPens = new();
    static readonly ConcurrentDictionary<long, Pen> FlatPens = new();

    /// <summary>外沿主描边线宽（DIU）：图标按边长比例，玻璃板按短边；最小 0.85 DIU 发丝线。</summary>
    public static double RimWidth(double side) => Math.Max(1.0, side * RimRatio);

    /// <summary>内沿倒角带宽度（DIU，仅浅色图标底板有）。</summary>
    public static double BevelWidth(double side) => Math.Max(0.8, side * BevelRatio);

    /// <summary>sRGB 相对亮度（WCAG）：先线性化再按 0.2126/0.7152/0.0722 加权。</summary>
    static double RelativeLuminance(Color c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>
    /// 这块图标底色上，深墨线还是近白线反差更大（2026-12-30 用户："描边反差色是相对图标来说的"）。
    /// 用 WCAG 相对亮度找深墨（#101218，L≈0.006）与近白（#F6F8FC，L≈0.945）的对比度交叉点：
    /// (L+0.05)/0.056 = 1.0/(L+0.05) → L≈0.186。高于它深线更醒目，低于它白线更醒目；
    /// 不能只看 gamma 编码的平均亮度（0.58 会把微信绿这类中等饱和色误判成要用白线）。
    /// </summary>
    public static bool LightPlate(Color plate) => RelativeLuminance(plate) >= 0.186;

    /// <summary>
    /// 图标描边的反差色（相对图标自己的底色/填充色）：相对亮度高的底色用偏冷深墨线，低的用偏冷近白线；
    /// 透明度沿实测标尺在 25%–60% 之间起伏（左上受光处浅一点、左下更沉），发丝线细而不脏，
    /// 保证和图标有明确反差又不至于变成一圈生硬的贴纸黑边/白边。
    /// </summary>
    public static Color ContrastInk(double angle, Color plate)
    {
        double t = RimNorm(angle);
        // 2026-12-30 用户："图标描边也渐变得缓一点"：峰值到谷值的透明度差收窄到约 11%（原 24%），
        // 平均值保持和之前接近，轮廓依然清楚但绕一圈的明暗变化更轻、更像同一条发丝线。
        if (LightPlate(plate))
        {
            byte a = (byte)Math.Round(0x42 + (0x5A - 0x42) * (1 - t));
            return Color.FromArgb(a, 0x10, 0x12, 0x18);
        }
        byte b = (byte)Math.Round(0x4E + (0x66 - 0x4E) * t);
        return Color.FromArgb(b, 0xF6, 0xF8, 0xFC);
    }

    /// <summary>实测标尺归一化：0 = 左下最暗、1 = 左上最亮，环形单调。</summary>
    public static double RimNorm(double angle) =>
        Math.Clamp((RimShade(angle) - WhiteRimLo) / (WhiteRimHi - WhiteRimLo), 0, 1);

    /// <summary>沿周长角度在实测标尺上线性插值；0° 与 360° 同色，首尾相接。</summary>
    public static double RimShade(double angle)
    {
        if (angle <= WhiteRimInk[0].Angle) return WhiteRimInk[0].Shade;
        for (int i = 1; i < WhiteRimInk.Length; i++)
        {
            var (a1, s1) = WhiteRimInk[i];
            if (angle > a1) continue;
            var (a0, s0) = WhiteRimInk[i - 1];
            return s0 + (s1 - s0) * (angle - a0) / (a1 - a0);
        }
        return WhiteRimInk[^1].Shade;
    }

    /// <summary>
    /// 轮廓周长角度：先把坐标归一化到外接框半轴，再求角度，于是长条玻璃板的四个角仍落在
    /// TL 225° / TR 315° / BL 135° / BR 45°，渐变沿长边铺开，不会挤在标尺的一小段里读成纯色。
    /// </summary>
    public static double PerimeterAngle(double x, double y, double cx, double cy, double halfW, double halfH)
    {
        double angle = Math.Atan2((y - cy) / Math.Max(halfH, 1e-6), (x - cx) / Math.Max(halfW, 1e-6)) * 180 / Math.PI;
        return angle < 0 ? angle + 360 : angle;
    }

    /// <summary>
    /// 图标描边：squircle 轮廓逐小段画圆头线，每段取中点角度的反差色（图标小，逐段开销可忽略）。
    /// </summary>
    public static void StrokeGradientRim(DrawingContext dc, Geometry shape, Rect bounds, double thickness, Func<double, Color> ink)
    {
        var path = shape.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute);
        double cx = bounds.X + bounds.Width / 2, cy = bounds.Y + bounds.Height / 2;
        double hw = Math.Max(bounds.Width / 2, 1e-6), hh = Math.Max(bounds.Height / 2, 1e-6);
        foreach (var figure in path.Figures)
        {
            var points = new List<Point> { figure.StartPoint };
            foreach (var segment in figure.Segments)
            {
                if (segment is PolyLineSegment poly) points.AddRange(poly.Points);
                else if (segment is LineSegment line) points.Add(line.Point);
            }
            if (figure.IsClosed) points.Add(figure.StartPoint);

            double maxStep = Math.Max(0.75, thickness / 2);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                Point a = points[i], b = points[i + 1];
                if (a == b) continue;
                int steps = Math.Max(1, (int)Math.Ceiling((b - a).Length / maxStep));
                for (int k = 0; k < steps; k++)
                {
                    Point p = a + (b - a) * ((double)k / steps);
                    Point q = a + (b - a) * ((double)(k + 1) / steps);
                    double angle = PerimeterAngle((p.X + q.X) / 2, (p.Y + q.Y) / 2, cx, cy, hw, hh);
                    dc.DrawLine(Pen(RoundPens, ink(angle), thickness, round: true), p, q);
                }
            }
        }
    }

    /// <summary>
    /// 长轮廓渐变描边：相邻同色小段合并成一条折线（平头端帽 + 圆角连接），避免半透明端帽重叠叠出亮珠。
    /// </summary>
    public static void StrokeGradientRing(DrawingContext dc, Geometry shape, Rect bounds, double thickness, Func<double, Color> ink,
        double tolerance, double maxStep)
    {
        var path = shape.GetFlattenedPathGeometry(tolerance, ToleranceType.Absolute);
        double cx = bounds.X + bounds.Width / 2, cy = bounds.Y + bounds.Height / 2;
        double hw = Math.Max(bounds.Width / 2, 1e-6), hh = Math.Max(bounds.Height / 2, 1e-6);
        double step = Math.Max(0.75, maxStep);
        var run = new List<Point>();
        Color runInk = default;
        bool hasRun = false;

        void Flush()
        {
            if (hasRun && run.Count >= 2)
            {
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    ctx.BeginFigure(run[0], false, false);
                    ctx.PolyLineTo(run.GetRange(1, run.Count - 1), true, true);
                }
                geometry.Freeze();
                dc.DrawGeometry(null, Pen(FlatPens, runInk, thickness, round: false), geometry);
            }
            run.Clear();
            hasRun = false;
        }

        foreach (var figure in path.Figures)
        {
            var points = new List<Point> { figure.StartPoint };
            foreach (var segment in figure.Segments)
            {
                if (segment is PolyLineSegment poly) points.AddRange(poly.Points);
                else if (segment is LineSegment line) points.Add(line.Point);
            }
            if (figure.IsClosed) points.Add(figure.StartPoint);

            for (int i = 0; i + 1 < points.Count; i++)
            {
                Point a = points[i], b = points[i + 1];
                if (a == b) continue;
                int steps = Math.Max(1, (int)Math.Ceiling((b - a).Length / step));
                for (int k = 0; k < steps; k++)
                {
                    Point p = a + (b - a) * ((double)k / steps);
                    Point q = a + (b - a) * ((double)(k + 1) / steps);
                    Color color = ink(PerimeterAngle((p.X + q.X) / 2, (p.Y + q.Y) / 2, cx, cy, hw, hh));
                    if (!hasRun || color != runInk)
                    {
                        Flush();
                        runInk = color;
                        hasRun = true;
                        run.Add(p);
                    }
                    run.Add(q);
                }
            }
            Flush();
        }
    }

    static Pen Pen(ConcurrentDictionary<long, Pen> cache, Color color, double thickness, bool round)
    {
        long argb = ((long)color.A << 24) | ((long)color.R << 16) | ((long)color.G << 8) | color.B;
        long key = ((long)Math.Round(thickness * 100) << 32) | argb;
        return cache.GetOrAdd(key, _ =>
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var pen = new Pen(brush, thickness)
            {
                StartLineCap = round ? PenLineCap.Round : PenLineCap.Flat,
                EndLineCap = round ? PenLineCap.Round : PenLineCap.Flat,
                LineJoin = PenLineJoin.Round,
            };
            pen.Freeze();
            return pen;
        });
    }
}
