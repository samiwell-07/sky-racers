using System;
using System.Collections.Generic;
using static SkyRacers.Core.MathUtil;
using static SkyRacers.Core.SettlementMath;

namespace SkyRacers.Core;

/// <summary>Taper narrows to half its width at the top.</summary>
public enum BuildingShape { Box, Round, Taper }
public enum BuildingStyle { House, Windows, Ribbons, Glass, Balconies, Plain, Mast }

public readonly record struct CityTree(double X, double Z, double Height);

/// <summary>Everything that stands in one city.</summary>
public sealed class CityPlan
{
    public readonly List<CityBuilding> Buildings = new();
    public readonly List<CityTree> Trees = new();
}

/// <summary>
/// Cities of the Godot version: huge ones with clusters of skyscrapers, and smaller towns. Towers are
/// put together from simple solids, so what a jet can hit is exactly what is drawn.
/// </summary>
public static class Megacity
{
    public const double LargestRadius = 2300, SmallestMega = 1400;
    /// <summary>Half the width of a block between the sidewalks.</summary>
    public const double BlockHalf = StreetPitch / 2 - StreetHalfWidth - 4;
    /// <summary>Buildings higher than this are part of the skyline that is seen from far away.</summary>
    public const double SkylineHeight = 26;
    private const double TownChance = 0.8, ParkChance = 0.055;

    private static readonly double[] MegaRadii = { LargestRadius, 2000, 1700, SmallestMega };
    private static readonly double[] TownScales = { 1, 0.75, 0.55 };
    private static readonly int[] Glass = { 0x2f4a60, 0x3d5f73, 0x27404a, 0x4b5a66, 0x5c5347, 0x1f3347, 0x54707a, 0x39424d };
    private static readonly int[] Concrete = { 0xc9c4b8, 0xb5b0a6, 0xd8d3c6, 0x9d9a94, 0xc4b59c, 0xa9adb0, 0xe0dcd2, 0x8f8a80 };
    private static readonly int[] Brick = { 0x8a5a44, 0x9c6b50, 0x7a4d3c, 0xb08a68, 0xa8764f, 0xc7b193 };

    public static bool IsMega(CitySite c) => c.Radius >= SmallestMega;

    /// <summary>A place for a huge city in macro cell (i, j), or null.</summary>
    public static CitySite? Find(ITerrainSampler terrain, long i, long j)
    {
        var rand = Rng.Mulberry32(Hash3(terrain.Seed ^ 0x3e6ac17, (int)(i * 11 + 1), (int)(j * 17 + 9)));
        double heading = rand() * (Math.PI / 2), tall = rand();
        foreach (double radius in MegaRadii)
        {
            for (int attempt = 0; attempt < 14; attempt++)
            {
                double x = JsRound((i + 0.3 + 0.4 * rand()) * MacroCell), z = JsRound((j + 0.3 + 0.4 * rand()) * MacroCell);
                if (GroundFor(terrain, x, z, radius) is { } y) return new CitySite(MacroKey(i, j), x, z, radius, heading, y, JsRound(660 + 180 * tall));
            }
        }
        return null;
    }

    /// <summary>The smaller city of macro cell (i, j), or null.</summary>
    public static CitySite? Town(ITerrainSampler terrain, long i, long j)
    {
        var rand = Rng.Mulberry32(Hash3(terrain.Seed ^ 0x70a21b5, (int)(i * 7 + 3), (int)(j * 13 + 5)));
        if (rand() >= TownChance) return null;
        double wanted = 520 + rand() * 560, heading = rand() * (Math.PI / 2), tall = rand();
        for (int attempt = 0; attempt < 6; attempt++)
        {
            double x = JsRound((i + 0.2 + 0.6 * rand()) * MacroCell), z = JsRound((j + 0.2 + 0.6 * rand()) * MacroCell);
            foreach (double scale in TownScales)
            {
                double radius = Math.Max(420, JsRound(wanted * scale));
                if (GroundFor(terrain, x, z, radius) is { } y) return new CitySite(MacroKey(i, j), x, z, radius, heading, y, JsRound(110 + 200 * tall * radius / 1080));
            }
        }
        return null;
    }

    /// <summary>Street level for a city here, or null. A river may cross it; the sea and lakes may not.</summary>
    private static double? GroundFor(ITerrainSampler terrain, double x, double z, double r)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity, sum = 0, river = double.NegativeInfinity;
        int n = 0, all = 0;
        ReadOnlySpan<(double R, int Count)> rings = stackalloc (double, int)[] { (0, 1), (0.25 * r, 6), (0.5 * r, 10), (0.75 * r, 14), (r, 18), (r + 130, 18) };
        foreach (var (rr, count) in rings)
        {
            for (int k = 0; k < count; k++)
            {
                double a = (double)k / count * Math.PI * 2 + rr * 0.001, px = x + Math.Cos(a) * rr, pz = z + Math.Sin(a) * rr;
                double h = terrain.BaseHeightAt(px, pz), water = terrain.WaterLevelAt(px, pz);
                RiverPoint p = terrain.RiverAt(px, pz);
                all++;
                if (p.Distance < p.Half + 300) river = Math.Max(river, p.Level);
                if (water > h - 1 && p.Distance > p.Half + 20) return null;
                // The valley floor follows its river.
                if (p.Distance < p.Half + 160) continue;
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
                if (hi - lo > 70 + 0.035 * r) return null;
                sum += h;
                n++;
            }
        }
        if (n < all / 2) return null;
        double y = sum / n;
        // Never far above its river, or the river would run through a trench.
        if (!double.IsNegativeInfinity(river)) y = Clamp(y, river + 6, river + 20);
        return hi - y > 110 || y - lo > 90 ? null : y;
    }

    /// <summary>1 on streets and in built-up blocks, 0 in parks and among the gardens at the edge.</summary>
    public static double PavedAt(CitySite city, uint seed, double x, double z)
    {
        double dx = x - city.X, dz = z - city.Z, d = Hypot(dx, dz);
        if (d >= city.Radius) return 0;
        double c = Math.Cos(city.Heading), s = Math.Sin(city.Heading), u = dx * c - dz * s, w = dx * s + dz * c;
        double edge = 1 - Smooth01((d - city.Radius * 0.95) / (city.Radius * 0.05));
        double street = Math.Min(Math.Abs(u - StreetPitch * JsRound(u / StreetPitch)), Math.Abs(w - StreetPitch * JsRound(w / StreetPitch)));
        if (street < StreetHalfWidth) return edge;
        int bu = (int)Math.Floor(u / StreetPitch), bw = (int)Math.Floor(w / StreetPitch);
        if (Hypot((bu + 0.5) * StreetPitch, (bw + 0.5) * StreetPitch) > city.Radius * 0.72) return 0;
        return Rng.Mulberry32(BlockSeed(seed ^ unchecked((uint)city.Id), bu, bw))() < ParkChance ? 0 : edge;
    }

    private static uint BlockSeed(uint key, int bu, int bw) => Hash3(key ^ 0x51c3, bu, bw);

    private readonly record struct Center(double U, double W, double Weight, double Sigma);

    /// <summary>Every building and street tree of the city.</summary>
    public static CityPlan Plan(CitySite city, uint seed)
    {
        var plan = new CityPlan();
        double cos = Math.Cos(city.Heading), sin = Math.Sin(city.Heading), radius = city.Radius;
        uint key = seed ^ unchecked((uint)city.Id);
        bool mega = IsMega(city);
        var pick = Rng.Mulberry32(Hash3(key, 91, 17));
        var centers = new List<Center> { new((pick() - 0.5) * 0.1 * radius, (pick() - 0.5) * 0.1 * radius, 1, (mega ? 0.15 : 0.21) * radius) };
        int more = mega ? 3 : (int)(pick() * 2);
        double turn = pick() * Math.PI * 2;
        for (int k = 0; k < more; k++)
        {
            double a = turn + (k + (pick() - 0.5) * 0.3) * Math.PI * 2 / more, r = radius * (0.34 + 0.16 * pick());
            centers.Add(new Center(Math.Cos(a) * r, Math.Sin(a) * r, 0.5 + 0.32 * pick(), 0.075 * radius));
        }

        (double X, double Z) World(double u, double w) => (city.X + u * cos + w * sin, city.Z - u * sin + w * cos);

        // The building being put together: all its parts stand or fall with this one place.
        double rootX = 0, rootZ = 0, rootHalf = 0;
        bool tall = false;
        void Begin(double u, double w, double width, double depth, double height)
        {
            (rootX, rootZ) = World(u, w);
            rootHalf = Math.Max(width, depth) / 2;
            tall = height > SkylineHeight;
        }
        void Part(double u, double w, double width, double depth, double from, double height, BuildingStyle style, int color, BuildingShape shape = BuildingShape.Box, double roof = 0, double extraTurn = 0, int roofColor = 0x55585c)
        {
            var (x, z) = World(u, w);
            plan.Buildings.Add(new CityBuilding(x, z, width, depth, height, roof, city.Heading + extraTurn, color, roofColor) { Shape = shape, Style = style, Lift = from, RootX = rootX, RootZ = rootZ, RootHalf = rootHalf, Tall = tall });
        }

        void Tower(Func<double> rand, double u, double w, double width, double depth, double height, bool podium, int form)
        {
            Begin(u, w, podium ? 70 : width, podium ? 70 : depth, height);
            double look = rand(), tone = rand(), extra = rand(), size = rand();
            BuildingStyle style = height > 90 ? look < 0.52 ? BuildingStyle.Glass : look < 0.78 ? BuildingStyle.Ribbons : BuildingStyle.Windows : look < 0.4 ? BuildingStyle.Balconies : look < 0.72 ? BuildingStyle.Windows : BuildingStyle.Ribbons;
            int[] palette = style == BuildingStyle.Glass ? Glass : height < 60 && size < 0.45 ? Brick : Concrete;
            int color = palette[(int)(tone * palette.Length)], trim = Concrete[(int)(size * Concrete.Length)];
            if (podium) Part(u, w, 62 + size * 8, 62 + extra * 8, 0, 11 + tone * 17, BuildingStyle.Ribbons, trim);
            double top = height;
            switch (form)
            {
                case 1:
                    // Steps back as it rises, like the towers of old New York.
                    Part(u, w, width, depth, 0, height * 0.46, style, color);
                    Part(u, w, width * 0.8, depth * 0.8, 0, height * 0.72, style, color);
                    Part(u, w, width * 0.6, depth * 0.6, 0, height * 0.91, style, color);
                    Part(u, w, width * 0.38, depth * 0.38, 0, height, style, color);
                    break;
                case 2:
                    Part(u, w, width, width, 0, height * 0.94, style, color, BuildingShape.Round);
                    Part(u, w, width * 0.72, width * 0.72, 0, height, BuildingStyle.Plain, trim, BuildingShape.Round);
                    break;
                case 3:
                    Part(u, w, width * 1.12, depth * 1.12, 0, height * 0.93, style, color, BuildingShape.Taper);
                    Part(u, w, width * 0.4, depth * 0.4, 0, height, BuildingStyle.Plain, trim);
                    break;
                case 4:
                    // Three slabs of different height grown together.
                    Part(u, w, width * 0.6, depth, 0, height, style, color);
                    Part(u, w, width, depth * 0.58, 0, height * 0.85, style, color);
                    Part(u + width * 0.21, w - depth * 0.19, width * 0.5, depth * 0.5, 0, height * 0.66, style == BuildingStyle.Glass ? BuildingStyle.Ribbons : style, trim);
                    break;
                default:
                    Part(u, w, width, depth, 0, height, style, color);
                    if (tall) Part(u + (extra - 0.5) * width * 0.3, w, width * 0.5, depth * 0.45, height, 3.5 + size * 4, BuildingStyle.Plain, trim);
                    break;
            }
            if (height > 230 && (form is 1 or 3 || extra < 0.5)) Part(u, w, 6, 6, top, height * (0.09 + 0.13 * size), BuildingStyle.Mast, 0xc4c8cc, BuildingShape.Taper);
        }

        void Trees(Func<double> rand, double cu, double cw, int count, double half, double low, double high)
        {
            for (int k = 0; k < count; k++)
            {
                var (x, z) = World(cu + (rand() * 2 - 1) * half, cw + (rand() * 2 - 1) * half);
                plan.Trees.Add(new CityTree(x, z, low + rand() * (high - low)));
            }
        }

        int blocks = (int)Math.Ceiling(radius / StreetPitch);
        for (int bw = -blocks; bw < blocks; bw++)
        {
            for (int bu = -blocks; bu < blocks; bu++)
            {
                double cu = (bu + 0.5) * StreetPitch, cw = (bw + 0.5) * StreetPitch, f = Hypot(cu, cw) / radius;
                if (f > 1 - StreetPitch * 0.45 / radius) continue;
                Func<double> rand = Rng.Mulberry32(BlockSeed(key, bu, bw));
                double s = 0;
                Center? landmark = null;
                foreach (Center c in centers)
                {
                    double du = cu - c.U, dw = cw - c.W;
                    s = Math.Max(s, c.Weight * Math.Exp(-(du * du + dw * dw) / (2 * c.Sigma * c.Sigma)));
                    if (Math.Floor(c.U / StreetPitch) == bu && Math.Floor(c.W / StreetPitch) == bw) landmark = c;
                }
                double kind = rand();
                if (landmark is { } mark)
                {
                    // The tallest tower of each cluster has its block to itself.
                    double h = city.MaxBuildingHeight * mark.Weight, wide = Clamp(h * 0.085, 34, 58);
                    Tower(rand, cu, cw, wide, wide, h, true, h > 160 ? 1 + (int)(kind * 3) : 0);
                    continue;
                }
                if (kind < ParkChance)
                {
                    Trees(rand, cu, cw, 30, BlockHalf - 3, 11, 21);
                    continue;
                }
                double lot = BlockHalf / 2;
                if (s > 0.13)
                {
                    double High() => Math.Max(38, city.MaxBuildingHeight * Math.Pow(s, 1.15) * (0.34 + 0.6 * rand() * rand() + 0.1 * rand()) / (1 + s * 0.12));
                    double plan0 = rand();
                    if (plan0 < 0.36)
                    {
                        double h = High() * 1.12, wide = Clamp(26 + h * 0.06, 28, 54);
                        Tower(rand, cu, cw, wide, Clamp(wide * (0.7 + rand() * 0.5), 26, 58), h, true, h > 130 ? (int)(rand() * 5) : h > 60 ? rand() < 0.7 ? 0 : 4 : 0);
                    }
                    else
                    {
                        // Giants and small houses share a block, corner by corner.
                        int giants = plan0 < 0.7 ? 2 : plan0 < 0.86 ? 1 : 3, first = (int)(rand() * 4);
                        for (int k = 0; k < 4; k++)
                        {
                            int corner = (first + k * (giants == 2 ? 3 : 1)) % 4;
                            if (giants == 2) corner = new[] { first, (first + 2) % 4, (first + 1) % 4, (first + 3) % 4 }[k];
                            int[] su = { -1, 1, 1, -1 }, sw = { -1, -1, 1, 1 };
                            double u = cu + su[corner] * (lot + 0.5), w = cw + sw[corner] * (lot + 0.5), width = 24 + rand() * 14, depth = 24 + rand() * 14;
                            if (k < giants)
                            {
                                double h = High();
                                Tower(rand, u, w, width, depth, h, false, h > 120 ? (int)(rand() * 5) : 0);
                            }
                            else if (rand() < 0.88) Tower(rand, u, w, width, depth, 9 + rand() * 17, false, 0);
                        }
                    }
                }
                else if (f < 0.72 || s > 0.045)
                {
                    // Apartment blocks, now and then with a taller one.
                    for (int k = 0; k < 4; k++)
                    {
                        double u = cu + (k % 2 == 0 ? -1 : 1) * (lot + 0.5), w = cw + (k < 2 ? -1 : 1) * (lot + 0.5), width = 22 + rand() * 15, depth = 20 + rand() * 17, r = rand();
                        if (r < 0.1)
                        {
                            Trees(rand, u, w, 5, 15, 8, 15);
                            continue;
                        }
                        double h = r > 0.93 && mega ? 55 + rand() * 65 : (11 + rand() * 24) * (1.15 - 0.4 * f);
                        Tower(rand, u, w, width, depth, h, false, 0);
                    }
                }
                else
                {
                    double third = BlockHalf * 2 / 3;
                    for (int k = 0; k < 9; k++)
                    {
                        double empty = rand(), rw = rand(), rd = rand(), rh = rand(), rr = rand(), rc = rand();
                        double u = cu + (k % 3 - 1) * third, w = cw + (k / 3 - 1) * third;
                        if (empty < 0.2)
                        {
                            Trees(rand, u, w, 3, 9, 7, 14);
                            continue;
                        }
                        double width = 9 + rw * 6, depth = 10 + rd * 7;
                        Begin(u, w, width, depth, 8);
                        Part(u, w, width, depth, 0, 5 + rh * 4, BuildingStyle.House, Cities.HouseWalls[(int)(rc * Cities.HouseWalls.Length)], BuildingShape.Box, 3 + rr * 2, rr < 0.5 ? 0 : Math.PI / 2, Cities.Roofs[(int)(rh * Cities.Roofs.Length)]);
                        if (rd < 0.6) Trees(rand, u + 10, w + 10, 1, 2, 6, 11);
                    }
                }
                // Trees along the sidewalks.
                if (rand() < 0.75)
                {
                    int side = (int)(rand() * 4);
                    for (int k = 0; k < 5; k++)
                    {
                        double along = (k - 2) * 17 + (rand() - 0.5) * 3, edge = BlockHalf + 2;
                        var (x, z) = side switch { 0 => World(cu + along, cw - edge), 1 => World(cu + along, cw + edge), 2 => World(cu - edge, cw + along), _ => World(cu + edge, cw + along) };
                        plan.Trees.Add(new CityTree(x, z, 7 + rand() * 4));
                    }
                }
            }
        }
        return plan;
    }
}
