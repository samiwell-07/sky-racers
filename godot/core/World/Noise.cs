using System;

namespace SkyRacers.Core;

/// <summary>Seeded 2D simplex noise, roughly in [-1, 1] (utils/noise.ts).</summary>
public sealed class SimplexNoise2D
{
    internal static readonly double F2 = 0.5 * (Math.Sqrt(3) - 1);
    internal static readonly double G2 = (3 - Math.Sqrt(3)) / 6;
    private static readonly double[] Gx = { 1, -1, 1, -1, 1, -1, 0, 0 };
    private static readonly double[] Gy = { 1, 1, -1, -1, 0, 0, 1, -1 };
    private readonly byte[] perm;

    public SimplexNoise2D(Func<double> random) => perm = Permutation(random);

    internal static byte[] Permutation(Func<double> random)
    {
        var p = new byte[256];
        for (int i = 0; i < 256; i++) p[i] = (byte)i;
        for (int i = 255; i > 0; i--)
        {
            int j = (int)Math.Floor(random() * (i + 1));
            (p[i], p[j]) = (p[j], p[i]);
        }
        var perm = new byte[512];
        for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
        return perm;
    }

    public double Noise(double x, double y)
    {
        double s = (x + y) * F2;
        double i = Math.Floor(x + s), j = Math.Floor(y + s), t = (i + j) * G2;
        double x0 = x - (i - t), y0 = y - (j - t);
        int i1 = x0 > y0 ? 1 : 0, j1 = 1 - i1;
        double x1 = x0 - i1 + G2, y1 = y0 - j1 + G2, x2 = x0 - 1 + 2 * G2, y2 = y0 - 1 + 2 * G2;
        int ii = (int)((long)i & 255), jj = (int)((long)j & 255);
        double n = 0;
        double t0 = 0.5 - x0 * x0 - y0 * y0;
        if (t0 > 0) n += Corner(t0, perm[ii + perm[jj]] & 7, x0, y0);
        double t1 = 0.5 - x1 * x1 - y1 * y1;
        if (t1 > 0) n += Corner(t1, perm[ii + i1 + perm[jj + j1]] & 7, x1, y1);
        double t2 = 0.5 - x2 * x2 - y2 * y2;
        if (t2 > 0) n += Corner(t2, perm[ii + 1 + perm[jj + 1]] & 7, x2, y2);
        return 70 * n;
    }

    private static double Corner(double t, int g, double x, double y)
    {
        t *= t;
        return t * t * (Gx[g] * x + Gy[g] * y);
    }

    /// <summary>Sum of octaves, roughly in [-1, 1].</summary>
    public double Fbm(double x, double y, int octaves, double frequency, double lacunarity = 2, double gain = 0.5)
    {
        double amp = 1, freq = frequency, sum = 0, norm = 0;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * Noise(x * freq, y * freq);
            norm += amp;
            amp *= gain;
            freq *= lacunarity;
        }
        return sum / norm;
    }

    /// <summary>Ridged multifractal: sharp mountain crests, in [0, 1].</summary>
    public double Ridged(double x, double y, int octaves, double frequency, double lacunarity = 2, double gain = 0.5)
    {
        double amp = 1, freq = frequency, sum = 0, norm = 0;
        for (int o = 0; o < octaves; o++)
        {
            double r = 1 - Math.Abs(Noise(x * freq, y * freq));
            sum += amp * r * r;
            norm += amp;
            amp *= gain;
            freq *= lacunarity;
        }
        return sum / norm;
    }
}

/// <summary>Simplex noise that also leaves its exact gradient in Dx, Dz after each call.</summary>
public sealed class SimplexNoiseD
{
    private static readonly double[] Gx = { 1, -1, 1, -1, 1, -1, 0, 0 };
    private static readonly double[] Gz = { 1, 1, -1, -1, 0, 0, 1, -1 };
    private readonly byte[] perm;
    public double Dx, Dz;

    public SimplexNoiseD(Func<double> random) => perm = SimplexNoise2D.Permutation(random);

    public double Noise(double x, double y)
    {
        double g2 = SimplexNoise2D.G2;
        double s = (x + y) * SimplexNoise2D.F2;
        double i = Math.Floor(x + s), j = Math.Floor(y + s), t = (i + j) * g2;
        double x0 = x - (i - t), y0 = y - (j - t);
        int i1 = x0 > y0 ? 1 : 0, j1 = 1 - i1;
        int ii = (int)((long)i & 255), jj = (int)((long)j & 255);
        double n = 0, gx = 0, gy = 0;
        for (int c = 0; c < 3; c++)
        {
            double cx = c == 0 ? x0 : c == 1 ? x0 - i1 + g2 : x0 - 1 + 2 * g2;
            double cy = c == 0 ? y0 : c == 1 ? y0 - j1 + g2 : y0 - 1 + 2 * g2;
            double tt = 0.5 - cx * cx - cy * cy;
            if (tt <= 0) continue;
            int oi = c == 0 ? 0 : c == 1 ? i1 : 1, oj = c == 0 ? 0 : c == 1 ? j1 : 1;
            int g = perm[ii + oi + perm[jj + oj]] & 7;
            double dot = Gx[g] * cx + Gz[g] * cy, t2 = tt * tt, t4 = t2 * t2;
            n += t4 * dot;
            double k = 8 * t2 * tt * dot;
            gx += t4 * Gx[g] - k * cx;
            gy += t4 * Gz[g] - k * cy;
        }
        Dx = 70 * gx;
        Dz = 70 * gy;
        return 70 * n;
    }
}
