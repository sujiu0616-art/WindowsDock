using System.Windows;
using System.Windows.Media;
using WindowsDock.Core;

namespace WindowsDock.Tests;

/// <summary>
/// <c>Squircle.Create</c> 的四个角必须是同一个 Apple 连续圆角的镜像 / 旋转。右上角是"标准方向"
/// （顶边 → 右边，系数照 PaintCode 的写法），其余三角都由它对称得到。
/// 2026-12-27 的 bug：左上两段、左下一段的两个控制点写反了，控制多边形往回折，左边两个角出现
/// 肩部折痕（r=185 时偏 3.8px；UI 里半径小所以一直没人看出来，画应用图标 400% 放大才暴露）。
/// </summary>
public class SquircleTests
{
    /// <summary>把轮廓打成细折线（0.01px），只留四个角部的点；直边中段按每轴的过渡段长度丢掉。</summary>
    static Point[] Corners(Rect rect, double radius)
    {
        var pts = new List<Point>();
        foreach (var figure in Squircle.Create(rect, radius).GetFlattenedPathGeometry(0.01, ToleranceType.Absolute).Figures)
        {
            pts.Add(figure.StartPoint);
            foreach (PolyLineSegment segment in figure.Segments)
                pts.AddRange(segment.Points);
        }
        double r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2);
        double ex = Math.Min(rect.Width / 2 / r, Squircle.K) * r;   // 角部在横轴上占的长度（空间不够时压缩）
        double ey = Math.Min(rect.Height / 2 / r, Squircle.K) * r;
        double cx = rect.X + rect.Width / 2, cy = rect.Y + rect.Height / 2;
        return pts.Where(p => Math.Abs(p.X - cx) > rect.Width / 2 - ex - 0.5 || Math.Abs(p.Y - cy) > rect.Height / 2 - ey - 0.5).ToArray();
    }

    /// <summary>两条折线的 Hausdorff 距离：各顶点到对方线段的最短距离，取最大。打平精度 0.01px，所以这就是曲线偏差。</summary>
    static double MaxDeviation(Point[] a, Point[] reference, Func<Point, Point> map)
    {
        var b = reference.Select(map).ToArray();
        double d1 = a.Max(p => ToPolyline(p, b));
        double d2 = b.Max(p => ToPolyline(p, a));
        return Math.Max(d1, d2);
    }

    static double ToPolyline(Point p, Point[] poly)
    {
        double best = double.MaxValue;
        for (int i = 0; i < poly.Length; i++)
        {
            var a = poly[i];
            var b = poly[Math.Min(i + 1, poly.Length - 1)];
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            double t = l2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1) : 0;
            double ex = p.X - a.X - t * dx, ey = p.Y - a.Y - t * dy;
            best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey));
        }
        return best;
    }

    static double Mid(Rect r) => r.X + r.Width / 2;
    static double MidY(Rect r) => r.Y + r.Height / 2;

    [Theory]
    [InlineData(824, 824, 185.4)]   // 图标 tile：0.225
    [InlineData(824, 824, 412)]     // 胶囊上限：r = 短边一半，角部退化成正圆
    [InlineData(1300, 44, 19)]      // Dock 玻璃板：长条，只有短轴吃紧
    [InlineData(260, 64, 14)]       // 设置页卡片
    [InlineData(40, 40, 9)]         // 小图标格
    public void EveryCornerIsAMirrorOfTheTopRightOne(double w, double h, double r)
    {
        var rect = new Rect(100, 100, w, h);
        var all = Corners(rect, r);
        double cx = Mid(rect), cy = MidY(rect);

        Point[] Corner(Func<Point, bool> where) => all.Where(where).ToArray();
        var tr = Corner(p => p.X > cx && p.Y < cy);
        var tl = Corner(p => p.X < cx && p.Y < cy);
        var br = Corner(p => p.X > cx && p.Y > cy);
        var bl = Corner(p => p.X < cx && p.Y > cy);
        Assert.NotEmpty(tr);

        // 四条直边把四个角的点集分开；每角只和"贴着它的那两条边"上的端点集比较，所以也要对称。
        double dTl = MaxDeviation(tl, tr, q => new Point(2 * cx - q.X, q.Y));
        double dBr = MaxDeviation(br, tr, q => new Point(q.X, 2 * cy - q.Y));
        double dBl = MaxDeviation(bl, tr, q => new Point(2 * cx - q.X, 2 * cy - q.Y));
        Assert.Equal(0, dTl, 1);   // 修复前 2.2px（r=185）
        Assert.Equal(0, dBr, 1);
        Assert.Equal(0, dBl, 1);
    }

    [Fact]
    public void TopRightCornerFollowsTheAppleConstants()
    {
        const double r = 200;
        var rect = new Rect(50, 50, 600, 600);
        var geo = Squircle.Create(rect, r);
        Assert.Equal(rect.X, geo.Bounds.Left, 6);
        Assert.Equal(rect.Right, geo.Bounds.Right, 6);
        Assert.Equal(rect.Y, geo.Bounds.Top, 6);
        Assert.Equal(rect.Bottom, geo.Bounds.Bottom, 6);

        // 两个段间接点和两个直边端点必须精确落在 Apple 的常数上：(D, I)、(I, D)、(ex, 0)、(0, ey)。
        // 打平后的折线按自己的步长重采样，不一定正好经过锚点，所以量"常数点到折线的距离"。
        var pts = new List<Point>();
        foreach (var figure in geo.GetFlattenedPathGeometry(0.01, ToleranceType.Absolute).Figures)
        {
            pts.Add(figure.StartPoint);
            foreach (PolyLineSegment segment in figure.Segments)
                pts.AddRange(segment.Points);
        }
        var outline = pts.ToArray();
        void Near(double x, double y) => Assert.True(ToPolyline(new Point(x, y), outline) < 0.02, $"({x:0.###}, {y:0.###}) is not on the outline");
        double k = 1.52866483 * r;
        Near(rect.Right - 0.63149379 * r, rect.Y + 0.07491139 * r);
        Near(rect.Right - 0.07491139 * r, rect.Y + 0.63149379 * r);
        Near(rect.Right - k, rect.Y);
        Near(rect.Right, rect.Y + k);
    }
}
