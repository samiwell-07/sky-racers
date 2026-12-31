using System;
using System.Threading.Tasks;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// The sea as a real mix of waves. Oceanographers describe a sea by how much energy each wave length
/// carries for a given wind (here: Phillips' spectrum); adding up all those waves with one inverse
/// Fourier transform gives the surface. Three patches of different size overlap, so nothing repeats in
/// sight. Heights are worked out when the wind changes; the movement is done by the shader.
/// </summary>
public static class Sea
{
    public const int Size = 256;
    /// <summary>Width of each patch in meters: long swell, waves, ripples.</summary>
    public static readonly float[] Patches = { 1210, 287, 53 };

    /// <summary>One picture per patch: RG = slope, B = height, A = how sharp the crest is (for foam). Strengths: slope and height of a full channel.</summary>
    public sealed record Result(byte[][] Pictures, Vector2[] Strengths);

    /// <summary>Can run on any thread.</summary>
    public static Result Make(double wind)
    {
        // A sea is never quite flat, and beyond a storm it only gets white.
        double v = Math.Clamp(wind, 2.5, 22), g = 9.81, longest = v * v / g;
        var pictures = new byte[Patches.Length][];
        var strengths = new Vector2[Patches.Length];
        Parallel.For(0, Patches.Length, p =>
        {
            double width = Patches[p], step = Math.PI * 2 / width;
            // Each patch adds only the wave lengths that the next larger one is too coarse for.
            double from = p == 0 ? 0 : Math.PI * 2 / Patches[p - 1] * 14, to = p == Patches.Length - 1 ? double.MaxValue : Math.PI * 2 / width * 14;
            var rand = Rng.Mulberry32((uint)(7100 + p));
            double Bell() => Math.Sqrt(-2 * Math.Log(Math.Max(1e-9, rand()))) * Math.Cos(Math.PI * 2 * rand());
            double[] re = new double[Size * Size], im = new double[Size * Size];
            for (int j = 0; j < Size; j++)
            {
                for (int i = 0; i < Size; i++)
                {
                    double a = Bell(), b = Bell(), kx = (i < Size / 2 ? i : i - Size) * step, ky = (j < Size / 2 ? j : j - Size) * step, k = Math.Sqrt(kx * kx + ky * ky);
                    if (k < 1e-6 || k < from || k >= to) continue;
                    // Waves run mostly along the wind, which blows along the picture's X axis.
                    double along = kx / k, spread = along * along * (along < 0 ? 0.12 : 1) + 0.05;
                    double energy = Math.Exp(-1 / (k * k * longest * longest)) / (k * k * k * k) * spread * Math.Exp(-k * k * 0.0025);
                    double size = Math.Sqrt(energy) * step * 0.09;
                    re[j * Size + i] = a * size;
                    im[j * Size + i] = b * size;
                }
            }
            Transform(re, im);
            // The real part is a full wave field by itself.
            double cell = width / Size, tallest = 1e-6, steepest = 1e-6;
            double At(int x, int y) => re[(y & (Size - 1)) * Size + (x & (Size - 1))];
            var sx = new double[Size * Size];
            var sy = new double[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int o = y * Size + x;
                    sx[o] = (At(x + 1, y) - At(x - 1, y)) / (2 * cell);
                    sy[o] = (At(x, y + 1) - At(x, y - 1)) / (2 * cell);
                    tallest = Math.Max(tallest, Math.Abs(re[o]));
                    steepest = Math.Max(steepest, Math.Max(Math.Abs(sx[o]), Math.Abs(sy[o])));
                }
            }
            // Strongly curved tops are where a wave breaks. Measured in multiples of what is usual here.
            double Bend(int x, int y) => 4 * At(x, y) - At(x + 1, y) - At(x - 1, y) - At(x, y + 1) - At(x, y - 1);
            double usual = 0;
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) usual += Bend(x, y) * Bend(x, y);
            usual = Math.Max(Math.Sqrt(usual / (Size * Size)), 1e-9);
            var data = new byte[Size * Size * 4];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int o = y * Size + x;
                    data[o * 4] = (byte)Math.Clamp(127.5 + sx[o] / steepest * 127, 0, 255);
                    data[o * 4 + 1] = (byte)Math.Clamp(127.5 + sy[o] / steepest * 127, 0, 255);
                    data[o * 4 + 2] = (byte)Math.Clamp(127.5 + re[o] / tallest * 127, 0, 255);
                    data[o * 4 + 3] = (byte)Math.Clamp(127.5 + Bend(x, y) / usual * 32, 0, 255);
                }
            }
            pictures[p] = data;
            strengths[p] = new Vector2((float)steepest, (float)tallest);
        });
        return new Result(pictures, strengths);
    }

    /// <summary>Inverse Fourier transform of a Size x Size field, in place: rows first, then columns.</summary>
    private static void Transform(double[] re, double[] im)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            int stride = pass == 0 ? 1 : Size, next = pass == 0 ? Size : 1;
            Parallel.For(0, Size, line =>
            {
                double[] a = new double[Size], b = new double[Size];
                for (int i = 0, r = 0; i < Size; i++)
                {
                    (a[r], b[r]) = (re[line * next + i * stride], im[line * next + i * stride]);
                    // Count upward with the bits in reverse order.
                    int bit = Size >> 1;
                    for (; (r & bit) != 0; bit >>= 1) r ^= bit;
                    r |= bit;
                }
                for (int half = 1; half < Size; half *= 2)
                {
                    for (int k = 0; k < half; k++)
                    {
                        double angle = Math.PI * k / half, c = Math.Cos(angle), s = Math.Sin(angle);
                        for (int i = k; i < Size; i += half * 2)
                        {
                            double x = a[i + half] * c - b[i + half] * s, y = a[i + half] * s + b[i + half] * c;
                            (a[i + half], b[i + half]) = (a[i] - x, b[i] - y);
                            (a[i], b[i]) = (a[i] + x, b[i] + y);
                        }
                    }
                }
                for (int i = 0; i < Size; i++) (re[line * next + i * stride], im[line * next + i * stride]) = (a[i], b[i]);
            });
        }
    }

    public static ImageTexture Texture(byte[] picture)
    {
        var image = Image.CreateFromData(Size, Size, false, Image.Format.Rgba8, picture);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }
}
