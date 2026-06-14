using SixLabors.ImageSharp.PixelFormats;

namespace Photobooth.Web.Features.Backgrounds;

/// <summary>Pure sRGB &lt;-&gt; CIELAB (D65) conversion for color transfer.</summary>
internal static class LabColor
{
    // D65 reference white.
    private const double Xn = 95.047, Yn = 100.0, Zn = 108.883;

    public static (double L, double A, double B) RgbToLab(Rgb24 c)
    {
        double r = ToLinear(c.R / 255.0), g = ToLinear(c.G / 255.0), b = ToLinear(c.B / 255.0);
        double x = (r * 0.4124 + g * 0.3576 + b * 0.1805) * 100.0;
        double y = (r * 0.2126 + g * 0.7152 + b * 0.0722) * 100.0;
        double z = (r * 0.0193 + g * 0.1192 + b * 0.9505) * 100.0;
        double fx = F(x / Xn), fy = F(y / Yn), fz = F(z / Zn);
        return (116.0 * fy - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    public static Rgb24 LabToRgb(double L, double A, double B)
    {
        double fy = (L + 16.0) / 116.0;
        double fx = fy + A / 500.0;
        double fz = fy - B / 200.0;
        double x = Xn * FInv(fx), y = Yn * FInv(fy), z = Zn * FInv(fz);
        x /= 100.0; y /= 100.0; z /= 100.0;
        double r = x * 3.2406 + y * -1.5372 + z * -0.4986;
        double g = x * -0.9689 + y * 1.8758 + z * 0.0415;
        double b = x * 0.0557 + y * -0.2040 + z * 1.0570;
        return new Rgb24(ToByte(FromLinear(r)), ToByte(FromLinear(g)), ToByte(FromLinear(b)));
    }

    private static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    private static double FromLinear(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055;
    private static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : (7.787 * t + 16.0 / 116.0);
    private static double FInv(double t)
    {
        double t3 = t * t * t;
        return t3 > 0.008856 ? t3 : (t - 16.0 / 116.0) / 7.787;
    }
    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255.0), 0, 255);
}
