using System;
using System.Collections.Generic;
using System.Linq;
using static SkyRacers.Core.MathUtil;
using static SkyRacers.Core.SettlementMath;

namespace SkyRacers.Core;

/// <summary>Picks and paves the main airfield of a seeded world (settlements/airfield.ts).</summary>
public static class Airfields
{
    private const double HalfLength = 900, HalfWidth = 25;
    /// <summary>Flattened area around the runway (shoulders, taxiway, apron).</summary>
    public const double MarginX = 170, MarginZ = 100;
    private static readonly double[] Across = { -1, -0.5, 0, 0.5, 1 };
    private static readonly double[] Distances = { 350, 900, 1600 };

    private readonly record struct Spot(double X, double Z, double Relief, double Height, double Score);

    private static Spot? Evaluate(ITerrainSampler terrain, double x, double z, double penalty)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity, sum = 0, water = double.NegativeInfinity;
        int n = 0;
        for (int k = -6; k <= 6; k++)
        {
            double pz = z + k / 6.0 * (HalfLength + MarginZ);
            foreach (double sx in Across)
            {
                double px = x + sx * (HalfWidth + MarginX);
                double h = terrain.BaseHeightAt(px, pz), w = terrain.WaterLevelAt(px, pz);
                if (w > h - 2) return null;
                water = Math.Max(water, w);
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
                sum += h;
                n++;
            }
        }
        return new Spot(x, z, hi - lo, Math.Max(sum / n, water + 3), hi - lo + penalty);
    }

    /// <summary>The flattest dry spot on rings around the city, clear of every city; null if none is acceptable.</summary>
    public static RunwayRect? NearCity(ITerrainSampler terrain, CitySite city, IReadOnlyList<CitySite> cities)
    {
        Spot? best = null;
        foreach (double extra in Distances)
        {
            for (int k = 0; k < 16; k++)
            {
                double a = k / 16.0 * Math.PI * 2, ca = Math.Cos(a), sa = Math.Sin(a);
                double reach = Math.Min(
                    Math.Abs(ca) > 1e-6 ? (HalfWidth + MarginX) / Math.Abs(ca) : double.PositiveInfinity,
                    Math.Abs(sa) > 1e-6 ? (HalfLength + MarginZ) / Math.Abs(sa) : double.PositiveInfinity);
                double d = city.Radius + extra + reach;
                double x = JsRound(city.X + ca * d), z = JsRound(city.Z + sa * d);
                if (cities.Any(c => DistanceToCity(x, z, c) < 150)) continue;
                // Never take off straight into skyscrapers: the city lies to the left or right.
                if (terrain.Grand && cities.Any(c => c.Z < z && z - c.Z < c.Radius + 7000 && Math.Abs(c.X - x) < c.Radius + 260)) continue;
                // Better with the skyline in front of the pilot than behind.
                double behind = terrain.Grand && city.Z > z ? 24 : 0;
                if (Evaluate(terrain, x, z, extra * 0.01 + behind) is { } spot && (best is null || spot.Score < best.Value.Score)) best = spot;
            }
            if (best is { Relief: < 30 } && (!terrain.Grand || best.Value.Score < 40)) break;
        }
        return best is not { Relief: <= 80 } b ? null : new RunwayRect(b.X, b.Z, HalfWidth, HalfLength, b.Height);
    }

    private static double DistanceToCity(double x, double z, CitySite c) =>
        Hypot(Math.Max(0, Math.Abs(c.X - x) - HalfWidth - MarginX), Math.Max(0, Math.Abs(c.Z - z) - HalfLength - MarginZ)) - c.Radius;

    /// <summary>With no usable city near the origin: the flattest dry spot on a spiral.</summary>
    public static RunwayRect OnSpiral(ITerrainSampler terrain)
    {
        Spot? best = null;
        for (int i = 0; i < 400; i++)
        {
            double r = 500 * Math.Sqrt(i), a = i * 2.399963;
            if (Evaluate(terrain, JsRound(Math.Cos(a) * r), JsRound(Math.Sin(a) * r), r * 0.002) is not { } spot) continue;
            if (best is null || spot.Score < best.Value.Score) best = spot;
            if (best.Value.Score < 8) break;
        }
        Spot b = best ?? new Spot(0, 0, 0, terrain.BaseHeightAt(0, 0), 0);
        return new RunwayRect(b.X, b.Z, HalfWidth, HalfLength, Math.Max(b.Height, 2));
    }

    private static double RectPaved(double x, double z, double cx, double cz, double hx, double hz) =>
        1 - Smooth01(Math.Max(Math.Abs(x - cx) - hx, Math.Abs(z - cz) - hz) / 1.5);

    /// <summary>Runway with shoulders, a parallel taxiway and an apron on the +X side.</summary>
    public static double PavedAt(RunwayRect a, double x, double z)
    {
        if (Math.Abs(x - a.X) > a.HalfWidth + 170 || Math.Abs(z - a.Z) > a.HalfLength + 20) return 0;
        return Math.Max(
            Math.Max(RectPaved(x, z, a.X, a.Z, a.HalfWidth + 10, a.HalfLength + 10), RectPaved(x, z, a.X + a.HalfWidth + 45, a.Z, 10, a.HalfLength)),
            Math.Max(RectPaved(x, z, a.X + a.HalfWidth + 25, a.Z, 25, 12), RectPaved(x, z, a.X + a.HalfWidth + 105, a.Z, 60, 200)));
    }
}
