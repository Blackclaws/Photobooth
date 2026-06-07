namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>
/// He et al. guided filter for single-channel guide + single-channel input.
/// Used to recover hair/edge detail in an upscaled alpha matte using the
/// full-resolution luminance as guide. All arrays are row-major, length w*h.
/// </summary>
public static class GuidedFilter
{
    public static float[] Apply(float[] guide, float[] p, int w, int h, int radius, double eps)
    {
        var meanI  = BoxFilter(guide, w, h, radius);
        var meanP  = BoxFilter(p, w, h, radius);
        var corrI  = BoxFilter(Mul(guide, guide, w * h), w, h, radius);
        var corrIp = BoxFilter(Mul(guide, p, w * h), w, h, radius);

        int n = w * h;
        var a = new float[n];
        var b = new float[n];
        for (int i = 0; i < n; i++)
        {
            double varI = corrI[i] - (double)meanI[i] * meanI[i];
            double covIp = corrIp[i] - (double)meanI[i] * meanP[i];
            double ai = covIp / (varI + eps);
            a[i] = (float)ai;
            b[i] = (float)(meanP[i] - ai * meanI[i]);
        }

        var meanA = BoxFilter(a, w, h, radius);
        var meanB = BoxFilter(b, w, h, radius);

        var outp = new float[n];
        for (int i = 0; i < n; i++)
            outp[i] = meanA[i] * guide[i] + meanB[i];
        return outp;
    }

    private static float[] Mul(float[] x, float[] y, int n)
    {
        var r = new float[n];
        for (int i = 0; i < n; i++) r[i] = x[i] * y[i];
        return r;
    }

    /// <summary>Mean over a (2*radius+1)^2 window using an integral image (edge-clamped).</summary>
    private static float[] BoxFilter(float[] src, int w, int h, int radius)
    {
        // Integral image with +1 padding row/col.
        var integ = new double[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
        {
            double rowSum = 0;
            for (int x = 0; x < w; x++)
            {
                rowSum += src[y * w + x];
                integ[(y + 1) * (w + 1) + (x + 1)] = integ[y * (w + 1) + (x + 1)] + rowSum;
            }
        }

        var outp = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(h - 1, y + radius);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(w - 1, x + radius);
                double s = integ[(y1 + 1) * (w + 1) + (x1 + 1)]
                         - integ[(y0) * (w + 1) + (x1 + 1)]
                         - integ[(y1 + 1) * (w + 1) + (x0)]
                         + integ[(y0) * (w + 1) + (x0)];
                int count = (y1 - y0 + 1) * (x1 - x0 + 1);
                outp[y * w + x] = (float)(s / count);
            }
        }
        return outp;
    }
}
