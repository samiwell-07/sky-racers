using System;

namespace SkyRacers.Core;

/// <summary>utils/math.ts, plus the JavaScript number rules that differ from .NET's.</summary>
public static class MathUtil
{
    public const double Rad2Deg = 180 / Math.PI;
    public const double Deg2Rad = Math.PI / 180;

    public static double Clamp(double v, double min, double max) => v < min ? min : v > max ? max : v;
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    public static double Smoothstep(double edge0, double edge1, double x)
    {
        double t = Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Frame-rate independent smoothing factor for exponential damping (0..1).</summary>
    public static double DampFactor(double rate, double dt) => 1 - Math.Exp(-rate * dt);

    /// <summary>
    /// Math.hypot, to the last bit: JavaScript divides by the larger value first. World generation
    /// needs this, because a tie between two equally good road routes is decided by that last bit.
    /// </summary>
    public static double Hypot(double x, double y)
    {
        x = Math.Abs(x);
        y = Math.Abs(y);
        double max = x > y ? x : y;
        if (max == 0) return 0;
        x /= max;
        y /= max;
        return Math.Sqrt(x * x + y * y) * max;
    }

    public static double Hypot(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);

    /// <summary>Math.round: halves go up (.NET rounds them to even).</summary>
    public static double JsRound(double v) => Math.Floor(v + 0.5);

    /// <summary>Math.sign: NaN stays NaN (.NET throws).</summary>
    public static double Sign(double v) => v > 0 ? 1 : v < 0 ? -1 : v;
}