using System;

namespace SkyRacers.Core;

/// <summary>
/// Gullies and sharp ridges running down mountain sides, as if worn by water. Each octave draws
/// stripes along the slope of everything before it, so small gullies branch off the larger ones.
/// </summary>
public sealed class ErosionNoise
{
    private const int Octaves = 5;
    private const double Wavelength = 820, Depth = 62;
    private readonly uint seed;

    public ErosionNoise(uint seed) => this.seed = seed;

    /// <summary>
    /// Height to add at (x, z), mostly negative. (gx, gz) is the slope of the uneroded ground there;
    /// flat ground is left alone.
    /// </summary>
    /// <param name="smallest">Gullies narrower than this (meters) are left out, for tiles too coarse to show them.</param>
    public double At(double x, double z, double gx, double gz, double smallest = 0)
    {
        double steep = MathUtil.Smoothstep(0.08, 0.5, Math.Sqrt(gx * gx + gz * gz));
        if (steep <= 0) return 0;
        double sum = 0, amp = Depth, freq = 1 / Wavelength;
        for (int o = 0; o < Octaves && 1 / freq > smallest; o++)
        {
            double len = Math.Sqrt(gx * gx + gz * gz) + 1e-9;
            double v = Stripes(x * freq, z * freq, -gz / len, gx / len, (uint)o, out double dx, out double dz);
            sum += v * amp;
            gx += dx * amp * freq * 0.9;
            gz += dz * amp * freq * 0.9;
            amp *= 0.5;
            freq *= 2.03;
        }
        return (sum - Depth * 0.35) * steep;
    }

    /// <summary>Blended cosine stripes crossing direction (ax, az), one phase per cell; in [-1, 1] with its gradient.</summary>
    private double Stripes(double px, double pz, double ax, double az, uint octave, out double dx, out double dz)
    {
        double ix = Math.Floor(px), iz = Math.Floor(pz), fx = px - ix, fz = pz - iz;
        double value = 0, weight = 0;
        dx = dz = 0;
        for (int j = -1; j <= 1; j++)
        {
            for (int i = -1; i <= 1; i++)
            {
                uint h = SettlementMath.Hash3(seed + octave * 7919, (int)ix + i, (int)iz + j);
                double rx = fx - i - (h & 0xffff) / 65536.0, rz = fz - j - (h >> 16) / 65536.0;
                double w = Math.Exp(-(rx * rx + rz * rz) * 2.6);
                (double sin, double cos) = Math.SinCos((rx * ax + rz * az) * 2 * Math.PI);
                value += cos * w;
                dx -= sin * 2 * Math.PI * ax * w;
                dz -= sin * 2 * Math.PI * az * w;
                weight += w;
            }
        }
        dx /= weight;
        dz /= weight;
        return value / weight;
    }
}
