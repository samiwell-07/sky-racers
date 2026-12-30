using System;
using System.Threading.Tasks;

namespace SkyRacers.Core;

/// <summary>
/// The color of the air: sunlight scattered by air molecules and haze, for one sun height. Fills a
/// small table of sky colors that the sky, the distant haze, the water and the clouds all read, so
/// they always agree. Units: a white surface facing an unfiltered sun has brightness SunPower.
/// </summary>
public sealed class Atmosphere
{
    public const int Width = 96, Height = 64;
    public const double SunPower = 3.4;
    private const double Ground = 6360, Top = 6440, Observer = Ground + 0.35, MieG = 0.78;
    private static readonly double[] Rayleigh = { 5.802e-3, 13.558e-3, 33.1e-3 }, Ozone = { 0.650e-3, 1.881e-3, 0.085e-3 };
    private const int MultiSun = 24, MultiHeight = 10;

    private readonly double mieScatter, mieExtinct;
    private readonly double[] multi = new double[MultiSun * MultiHeight * 3];

    /// <summary>RGBA floats, Width x Height. Across: angle from the sun's direction, 0..180°. Up: elevation, 0..90°, finer near the horizon.</summary>
    public float[] Table { get; } = new float[Width * Height * 4];
    /// <summary>Direct sunlight color after crossing the air.</summary>
    public float[] Sun { get; } = new float[3];
    /// <summary>Average brightness of the sky dome: light from all around.</summary>
    public float[] Ambient { get; } = new float[3];

    /// <param name="sunElevation">Radians; below 0 the sun has set.</param>
    /// <param name="haze">1 = clear day; higher is hazier.</param>
    public Atmosphere(double sunElevation, double haze = 1)
    {
        mieScatter = 3.996e-3 * haze;
        mieExtinct = 4.40e-3 * haze;
        FillMultipleScattering();
        double sy = Math.Sin(sunElevation), sx = Math.Cos(sunElevation);
        Parallel.For(0, Height, row =>
        {
            double v = row / (Height - 1.0), elevation = v * v * Math.PI / 2;
            Span<double> color = stackalloc double[3];
            for (int col = 0; col < Width; col++)
            {
                double azimuth = col / (Width - 1.0) * Math.PI, ce = Math.Cos(elevation);
                Sky(Math.Cos(azimuth) * ce, Math.Sin(elevation), Math.Sin(azimuth) * ce, sx, sy, color);
                int o = (row * Width + col) * 4;
                for (int c = 0; c < 3; c++) Table[o + c] = (float)(color[c] * SunPower * Math.PI);
                Table[o + 3] = 1;
            }
        });
        Span<double> t = stackalloc double[3];
        Transmittance(Observer, sy, t);
        for (int c = 0; c < 3; c++) Sun[c] = (float)(t[c] * SunPower);
        double total = 0;
        for (int row = 0; row < Height; row++)
        {
            double v = row / (Height - 1.0), e = v * v * Math.PI / 2, w = Math.Cos(e) * Math.Sin(e) * v;
            total += w * Width;
            for (int col = 0; col < Width; col++) for (int c = 0; c < 3; c++) Ambient[c] += (float)(Table[(row * Width + col) * 4 + c] * w);
        }
        for (int c = 0; c < 3; c++) Ambient[c] /= (float)total;
    }

    /// <summary>Scattering of air and haze and the total loss at height h (km), per km.</summary>
    private void Medium(double r, Span<double> rayleigh, out double mie, Span<double> extinction)
    {
        double h = Math.Max(0, r - Ground), dr = Math.Exp(-h / 8), dm = Math.Exp(-h / 1.2), dz = Math.Max(0, 1 - Math.Abs(h - 25) / 15);
        mie = mieScatter * dm;
        for (int c = 0; c < 3; c++)
        {
            rayleigh[c] = Rayleigh[c] * dr;
            extinction[c] = rayleigh[c] + mieExtinct * dm + Ozone[c] * dz;
        }
    }

    private static double Exit(double r, double mu) => -r * mu + Math.Sqrt(Math.Max(0, r * r * (mu * mu - 1) + Top * Top));
    private static double HitGround(double r, double mu)
    {
        double d = r * r * (mu * mu - 1) + Ground * Ground;
        return mu < 0 && d >= 0 ? -r * mu - Math.Sqrt(d) : -1;
    }

    /// <summary>Share of light left after the path from height r in a direction with vertical part mu.</summary>
    private void Transmittance(double r, double mu, Span<double> result)
    {
        // The sun is half a degree wide, so it sets gradually.
        double horizon = -Math.Sqrt(Math.Max(0, 1 - Ground * Ground / (r * r))), visible = MathUtil.Smoothstep(horizon - 0.012, horizon + 0.004, mu);
        if (visible <= 0)
        {
            result.Clear();
            return;
        }
        const int steps = 24;
        double length = Exit(r, Math.Max(mu, horizon)), m = Math.Max(mu, horizon), last = 0;
        Span<double> depth = stackalloc double[3], ray = stackalloc double[3], ext = stackalloc double[3];
        depth.Clear();
        for (int i = 0; i < steps; i++)
        {
            double next = length * Math.Pow((i + 1.0) / steps, 2), t = (last + next) / 2, dt = next - last;
            last = next;
            Medium(Math.Sqrt(r * r + t * t + 2 * r * m * t), ray, out _, ext);
            for (int c = 0; c < 3; c++) depth[c] += ext[c] * dt;
        }
        for (int c = 0; c < 3; c++) result[c] = Math.Exp(-depth[c]) * visible;
    }

    /// <summary>Light bounced more than once, by sun height and altitude (Hillaire 2020).</summary>
    private void FillMultipleScattering()
    {
        Parallel.For(0, MultiSun, s =>
        {
            double sunMu = s / (MultiSun - 1.0) * 1.3 - 0.3, sunX = Math.Sqrt(Math.Max(0, 1 - sunMu * sunMu));
            Span<double> second = stackalloc double[3], factor = stackalloc double[3], through = stackalloc double[3], ray = stackalloc double[3], ext = stackalloc double[3], sun = stackalloc double[3];
            for (int hi = 0; hi < MultiHeight; hi++)
            {
                double r = Ground + 0.01 + Math.Pow(hi / (MultiHeight - 1.0), 2) * 60;
                second.Clear();
                factor.Clear();
                const int dirs = 48, steps = 14;
                for (int d = 0; d < dirs; d++)
                {
                    double mu = 1 - (2 * d + 1.0) / dirs, phi = d * 2.399963, side = Math.Sqrt(1 - mu * mu), dx = side * Math.Cos(phi);
                    double ground = HitGround(r, mu), length = ground > 0 ? ground : Exit(r, mu);
                    through.Fill(1);
                    for (int i = 0; i < steps; i++)
                    {
                        double t0 = length * Math.Pow(i / (double)steps, 2), t1 = length * Math.Pow((i + 1.0) / steps, 2), t = (t0 + t1) / 2, dt = t1 - t0;
                        double px = dx * t, py = r + mu * t, pr = Math.Sqrt(py * py + side * side * t * t);
                        Medium(pr, ray, out double mie, ext);
                        Transmittance(pr, (px * sunX + py * sunMu) / pr, sun);
                        for (int c = 0; c < 3; c++)
                        {
                            double scatter = ray[c] + mie, seg = Math.Exp(-ext[c] * dt), share = (1 - seg) / ext[c];
                            second[c] += through[c] * scatter * sun[c] * share / (4 * Math.PI);
                            factor[c] += through[c] * scatter * share;
                            through[c] *= seg;
                        }
                    }
                    if (ground <= 0) continue;
                    Transmittance(Ground + 0.01, Math.Max(-1, sunMu), sun);
                    for (int c = 0; c < 3; c++) second[c] += through[c] * sun[c] * Math.Max(0, sunMu) * 0.25 / Math.PI;
                }
                for (int c = 0; c < 3; c++) multi[(s * MultiHeight + hi) * 3 + c] = second[c] / dirs / (1 - factor[c] / dirs);
            }
        });
    }

    private void Multiple(double r, double sunMu, Span<double> result)
    {
        double fs = MathUtil.Clamp((sunMu + 0.3) / 1.3, 0, 1) * (MultiSun - 1), fh = Math.Sqrt(MathUtil.Clamp((r - Ground) / 60, 0, 1)) * (MultiHeight - 1);
        int s = Math.Min((int)fs, MultiSun - 2), h = Math.Min((int)fh, MultiHeight - 2);
        fs -= s;
        fh -= h;
        for (int c = 0; c < 3; c++)
        {
            double At(double[] m, int a, int b) => m[(a * MultiHeight + b) * 3 + c];
            result[c] = MathUtil.Lerp(MathUtil.Lerp(At(multi, s, h), At(multi, s, h + 1), fh), MathUtil.Lerp(At(multi, s + 1, h), At(multi, s + 1, h + 1), fh), fs);
        }
    }

    /// <summary>Light arriving from direction (dx, dy, dz); the sun is at (sx, sy, 0).</summary>
    private void Sky(double dx, double dy, double dz, double sx, double sy, Span<double> color)
    {
        const int steps = 40;
        double length = Exit(Observer, dy), cos = dx * sx + dy * sy;
        double phaseR = 3 / (16 * Math.PI) * (1 + cos * cos);
        double g2 = MieG * MieG, phaseM = 3 / (8 * Math.PI) * ((1 - g2) * (1 + cos * cos)) / ((2 + g2) * Math.Pow(1 + g2 - 2 * MieG * cos, 1.5));
        Span<double> through = stackalloc double[3], ray = stackalloc double[3], ext = stackalloc double[3], sun = stackalloc double[3], many = stackalloc double[3];
        through.Fill(1);
        color.Clear();
        for (int i = 0; i < steps; i++)
        {
            double t0 = length * Math.Pow(i / (double)steps, 2), t1 = length * Math.Pow((i + 1.0) / steps, 2), t = (t0 + t1) / 2, dt = t1 - t0;
            double px = dx * t, py = Observer + dy * t, pz = dz * t, r = Math.Sqrt(px * px + py * py + pz * pz), mu = (px * sx + py * sy) / r;
            Medium(r, ray, out double mie, ext);
            Transmittance(r, mu, sun);
            Multiple(r, mu, many);
            for (int c = 0; c < 3; c++)
            {
                double seg = Math.Exp(-ext[c] * dt), light = sun[c] * (ray[c] * phaseR + mie * phaseM) + many[c] * (ray[c] + mie);
                color[c] += through[c] * light * (1 - seg) / ext[c];
                through[c] *= seg;
            }
        }
    }
}
