using System.Windows.Media;

namespace WindowsDock.Core;

/// <summary>
/// OKLab 感知均匀色彩空间里的混色（Björn Ottosson 2020）：玻璃极性在暗底浅冷墨/亮底深冷墨之间过渡时，
/// 直接在 OKLab 里线性插值再转回 sRGB —— 两套墨色亮度差很大，避免 sRGB 直接插值在中间段发灰发闷，
/// 也让过零的中性色沿感知亮度均匀变化。全部纯数学，可单测。
/// </summary>
internal static class PerceptualColor
{
    /// <summary>在 OKLab 中把 <paramref name="from"/> 与 <paramref name="to"/> 按 t（0..1）混合，返回 sRGB 颜色（alpha=255）。</summary>
    public static Color Mix(Color from, Color to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (t <= 0) return Color.FromRgb(from.R, from.G, from.B);
        if (t >= 1) return Color.FromRgb(to.R, to.G, to.B);
        var (l1, a1, b1) = ToOklab(from);
        var (l2, a2, b2) = ToOklab(to);
        return FromOklab(l1 + (l2 - l1) * t, a1 + (a2 - a1) * t, b1 + (b2 - b1) * t);
    }

    public static (double L, double A, double B) ToOklab(Color c)
    {
        double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
        double l = 0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b;
        double m = 0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b;
        double s = 0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b;
        double l_ = Math.Cbrt(l), m_ = Math.Cbrt(m), s_ = Math.Cbrt(s);
        return (
            0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_,
            1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_,
            0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_);
    }

    public static Color FromOklab(double L, double A, double B)
    {
        double l_ = L + 0.3963377774 * A + 0.2158037573 * B;
        double m_ = L - 0.1055613458 * A - 0.0638541728 * B;
        double s_ = L - 0.0894841775 * A - 1.2914855480 * B;
        double l = l_ * l_ * l_, m = m_ * m_ * m_, s = s_ * s_ * s_;
        double r = +4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
        double g = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
        double b = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
        return Color.FromRgb(Encode(r), Encode(g), Encode(b));
    }

    static double Linear(byte v)
    {
        double s = v / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    static byte Encode(double linear)
    {
        double s = linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(Math.Max(0, linear), 1 / 2.4) - 0.055;
        return (byte)Math.Round(Math.Clamp(s, 0, 1) * 255);
    }
}
