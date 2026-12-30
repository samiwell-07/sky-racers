using System;
using System.Collections.Generic;
using static SkyRacers.Core.MathUtil;
using static SkyRacers.Core.SettlementMath;

namespace SkyRacers.Core;

/// <summary>Width runs along the building's local X, Depth along local Z. RoofHeight 0 = flat roof.</summary>
public sealed record CityBuilding(double X, double Z, double Width, double Depth, double Height, double RoofHeight, double Heading, int WallColor, int RoofColor)
{
    public BuildingShape Shape { get; init; }
    public BuildingStyle Style { get; init; } = BuildingStyle.Windows;
    /// <summary>Height of this part's bottom above the street.</summary>
    public double Lift { get; init; }
    /// <summary>The whole building this is a part of: its middle and half its widest side.</summary>
    public double RootX { get; init; }
    public double RootZ { get; init; }
    public double RootHalf { get; init; }
    /// <summary>Belongs to the skyline that is drawn far away too.</summary>
    public bool Tall { get; init; }
}

/// <summary>Where cities stand, their streets and their buildings (settlements/cities.ts, cityLayout.ts).</summary>
public static class Cities
{
    private const double CityChance = 0.8, MinRadius = 400, DryMargin = 150;
    private const int Attempts = 5;
    /// <summary>Share of the radius that is downtown (towers) and midtown (flat-roofed blocks).</summary>
    public const double Downtown = 0.32, Midtown = 0.62;
    private const double MaxFootprint = 34, LotHalf = StreetPitch / 2 - StreetHalfWidth - 4;

    private static readonly double[] Scales = { 1, 0.75, 0.55 };
    private static readonly int[] TowerColors = { 0x8fa3b8, 0x6f8296, 0xb8b2a6, 0x9aa7a8, 0x56677a, 0xc9c1b0, 0x7d8a8f };
    private static readonly int[] BlockColors = { 0xc8bca8, 0xa89a88, 0xd6d0c4, 0x9b8f84, 0xb5a48c, 0x8d98a0 };
    internal static readonly int[] HouseWalls = { 0xf1ece0, 0xe8dcc0, 0xd9d2c5, 0xb8562f, 0xc9b48f };
    internal static readonly int[] Roofs = { 0x7a2e22, 0x5b4a42, 0x8a3b26, 0x4c5156 };

    /// <summary>Ground level of a city of radius r at (x, z), or null if the spot is not fairly flat dry land.</summary>
    private static double? EvaluateSpot(ITerrainSampler terrain, double x, double z, double r)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity, sum = 0;
        int n = 0;
        ReadOnlySpan<(double R, int Count)> rings = stackalloc (double, int)[] { (0, 1), (0.5 * r, 6), (r, 10), (r + DryMargin, 12) };
        foreach (var (rr, count) in rings)
        {
            for (int k = 0; k < count; k++)
            {
                double a = (double)k / count * Math.PI * 2 + rr * 0.001;
                double px = x + Math.Cos(a) * rr, pz = z + Math.Sin(a) * rr;
                double h = terrain.BaseHeightAt(px, pz);
                if (terrain.WaterLevelAt(px, pz) > h - 2) return null;
                if (rr > r) continue;
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
                if (hi - lo > 25 + 0.03 * r) return null;
                sum += h;
                n++;
            }
        }
        return sum / n;
    }

    /// <summary>The city of macro cell (i, j), or null.</summary>
    public static CitySite? InCell(ITerrainSampler terrain, long i, long j)
    {
        var rand = Rng.Mulberry32(Hash3(terrain.Seed, (int)(i * 7 + 3), (int)(j * 13 + 5)));
        if (rand() >= CityChance) return null;
        double baseRadius = 400 + rand() * 800;
        double heading = rand() * (Math.PI / 2);
        double towerRoll = rand();
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            double x = JsRound((i + 0.2 + 0.6 * rand()) * MacroCell);
            double z = JsRound((j + 0.2 + 0.6 * rand()) * MacroCell);
            foreach (double scale in Scales)
            {
                double radius = Math.Max(MinRadius, JsRound(baseRadius * scale));
                if (EvaluateSpot(terrain, x, z, radius) is not { } groundY)
                {
                    if (radius == MinRadius) break;
                    continue;
                }
                double size = (radius - MinRadius) / 800;
                return new CitySite(MacroKey(i, j), x, z, radius, heading, groundY, JsRound(120 + 80 * towerRoll * (0.5 + 0.5 * size)));
            }
        }
        return null;
    }

    /// <summary>0..1 pavement of the city's streets and downtown plazas.</summary>
    public static double PavedAt(CitySite city, double x, double z)
    {
        double dx = x - city.X, dz = z - city.Z, d = Hypot(dx, dz);
        if (d >= city.Radius) return 0;
        double edge = 1 - Smooth01((d - city.Radius * 0.93) / (city.Radius * 0.07));
        if (d < city.Radius * Downtown * 0.8) return edge;
        double c = Math.Cos(city.Heading), s = Math.Sin(city.Heading);
        double u = dx * c - dz * s, w = dx * s + dz * c;
        double du = Math.Abs(u - StreetPitch * JsRound(u / StreetPitch)), dw = Math.Abs(w - StreetPitch * JsRound(w / StreetPitch));
        return (1 - Smooth01((Math.Min(du, dw) - StreetHalfWidth) / 1.5)) * edge;
    }

    /// <summary>Every building of the city.</summary>
    public static List<CityBuilding> Buildings(CitySite city, uint seed)
    {
        var result = new List<CityBuilding>();
        double cos = Math.Cos(city.Heading), sin = Math.Sin(city.Heading);
        void Add(double u, double w, double width, double depth, double height, double roof, double heading, int wall, int roofColor) =>
            result.Add(new CityBuilding(city.X + u * cos + w * sin, city.Z - u * sin + w * cos, width, depth, height, roof, heading, wall, roofColor));

        int n = (int)Math.Ceiling(city.Radius / StreetPitch);
        for (int bw = -n; bw < n; bw++)
        {
            for (int bu = -n; bu < n; bu++)
            {
                double cu = (bu + 0.5) * StreetPitch, cw = (bw + 0.5) * StreetPitch;
                double f = Hypot(cu, cw) / city.Radius;
                if (f > 1 - StreetPitch * 0.45 / city.Radius) continue;
                var rand = Rng.Mulberry32(Hash3(seed ^ unchecked((uint)city.Id), bu, bw));
                if (f < Midtown)
                {
                    bool downtown = f < Downtown;
                    int[] palette = downtown ? TowerColors : BlockColors;
                    for (int k = 0; k < 4; k++)
                    {
                        double empty = rand(), rw = rand(), rd = rand(), rh = rand(), rj = rand(), rc = rand();
                        if (empty < (downtown ? 0.12 : 0.15)) continue;
                        double width = 18 + rw * (MaxFootprint - 18), depth = 18 + rd * (MaxFootprint - 18);
                        double u = cu + (k % 2 == 0 ? -1 : 1) * (LotHalf / 2) + (rj - 0.5) * Math.Max(0, LotHalf - width - 2);
                        double w = cw + (k < 2 ? -1 : 1) * (LotHalf / 2) + (rc - 0.5) * Math.Max(0, LotHalf - depth - 2);
                        double height = downtown
                            ? city.MaxBuildingHeight * (0.3 + 0.7 * rh * rh) * (1 - 0.45 * (f / Downtown))
                            : 14 + rh * 36 * (1 - 0.5 * ((f - Downtown) / (Midtown - Downtown)));
                        Add(u, w, width, depth, height, 0, city.Heading, palette[(int)(rc * palette.Length)], 0x55585c);
                    }
                    continue;
                }
                const double lot = LotHalf * 2 / 3;
                for (int k = 0; k < 9; k++)
                {
                    double empty = rand(), rw = rand(), rd = rand(), rh = rand(), rr = rand(), rc = rand();
                    if (empty < 0.25) continue;
                    Add(cu + (k % 3 - 1) * lot, cw + (k / 3 - 1) * lot, 9 + rw * 5, 10 + rd * 6, 5 + rh * 3, 3 + rr * 1.5,
                        city.Heading + (rr < 0.5 ? 0 : Math.PI / 2), HouseWalls[(int)(rc * HouseWalls.Length)], Roofs[(int)(rh * Roofs.Length)]);
                }
            }
        }
        return result;
    }
}
