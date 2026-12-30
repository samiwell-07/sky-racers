using System;
using System.Collections.Generic;
using System.Linq;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>Y is the base of the trunk. R, G, B tint the tree. Cover is how closed the forest around it is (0..1).</summary>
public readonly record struct Tree(bool Conifer, double X, double Y, double Z, double Height, double WidthScale, double Rotation, float R, float G, float B, float Cover = 0)
{
    public double Reach => Height * WidthScale * 0.4;
}

/// <summary>Y is the rock's center; Squash is its height relative to its radius.</summary>
public readonly record struct Rock(double X, double Y, double Z, double Radius, double Squash, double Rotation, double Shade);

/// <summary>Y is the base of the walls. RoofHeight 0 = a flat-roofed city building.</summary>
public readonly record struct Building(double X, double Y, double Z, double Width, double Depth, double WallHeight, double RoofHeight, double Heading, int WallColor, int RoofColor)
{
    /// <summary>Width of a tapered building's top, as a share of its base.</summary>
    public const double TaperTop = 0.5;
    public BuildingShape Shape { get; init; }
    public BuildingStyle Style { get; init; }
    /// <summary>Drawn far away too, as part of the skyline.</summary>
    public bool Tall { get; init; }
    /// <summary>Stands on the ground, not on another part.</summary>
    public bool Grounded { get; init; } = true;
    public double Reach => Hypot(Width, Depth) / 2;

    public bool Contains(double x, double y, double z)
    {
        double height = WallHeight + RoofHeight * 0.6;
        if (y < Y || y > Y + height) return false;
        double shrink = Shape == BuildingShape.Taper ? 1 - (1 - TaperTop) * (y - Y) / height : 1;
        if (Shape == BuildingShape.Round) return Hypot(x - X, z - Z) <= Width / 2;
        return PropShapes.InsideBox(x, y, z, X, Y, Z, Width / 2 * shrink, Depth / 2 * shrink, height, Heading);
    }
}

/// <summary>
/// The forest of one cell on a grid of points 20 m apart, one row more than the cell on each side:
/// how closed it is (0..1), the ground below, and how many of its trees are conifers.
/// </summary>
public sealed class ForestGrid
{
    public const int Points = 23;
    public const double Step = PropCell.Size / 20;
    public readonly float[] Cover = new float[Points * Points], Ground = new float[Points * Points], Conifers = new float[Points * Points], Height = new float[Points * Points];
    public bool Any;

    /// <summary>A value between the grid points; x and z in meters from the cell's corner.</summary>
    public static double At(float[] grid, double x, double z)
    {
        double u = Clamp(x / Step + 1, 0, Points - 1.001), v = Clamp(z / Step + 1, 0, Points - 1.001);
        int i = (int)u, j = (int)v, k = j * Points + i;
        return Lerp(Lerp(grid[k], grid[k + 1], u - i), Lerp(grid[k + Points], grid[k + Points + 1], u - i), v - j);
    }
}

/// <summary>Everything standing in one square cell. Trees and rocks are sorted by Z for fast lookups.</summary>
public sealed class PropCell
{
    public const double Size = 400;
    /// <summary>Largest reach of an obstacle past its own position.</summary>
    private const double Reach = 56, TopStep = 16;
    private const int TopSize = 32;

    public readonly int CellX, CellZ;
    public readonly Tree[] Trees;
    public readonly Rock[] Rocks;
    public readonly Building[] Buildings;
    /// <summary>Null where no forest grows.</summary>
    public ForestGrid? Forest { get; init; }
    public readonly double MaxTop = double.NegativeInfinity;
    private readonly double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
    private readonly double treeReach, rockReach;
    private float[]? tops;

    public PropCell(int cellX, int cellZ, List<Tree> trees, List<Rock> rocks, List<Building> buildings)
    {
        CellX = cellX;
        CellZ = cellZ;
        Trees = trees.OrderBy(t => t.Z).ToArray();
        Rocks = rocks.OrderBy(r => r.Z).ToArray();
        Buildings = buildings.ToArray();
        void Grow(ref double lo, ref double hi, double v, double reach)
        {
            lo = Math.Min(lo, v - reach);
            hi = Math.Max(hi, v + reach);
        }
        foreach (Tree t in Trees)
        {
            Grow(ref minX, ref maxX, t.X, t.Reach);
            Grow(ref minZ, ref maxZ, t.Z, t.Reach);
            treeReach = Math.Max(treeReach, t.Reach);
            MaxTop = Math.Max(MaxTop, t.Y + t.Height);
        }
        foreach (Rock r in Rocks)
        {
            Grow(ref minX, ref maxX, r.X, r.Radius);
            Grow(ref minZ, ref maxZ, r.Z, r.Radius);
            rockReach = Math.Max(rockReach, r.Radius);
            MaxTop = Math.Max(MaxTop, r.Y + r.Radius * r.Squash);
        }
        foreach (Building b in Buildings)
        {
            Grow(ref minX, ref maxX, b.X, b.Reach);
            Grow(ref minZ, ref maxZ, b.Z, b.Reach);
            MaxTop = Math.Max(MaxTop, b.Y + b.WallHeight + b.RoofHeight);
        }
    }

    public ObstacleKind Collide(double x, double y, double z)
    {
        if (y > MaxTop + 1 || x < minX || x > maxX || z < minZ || z > maxZ) return ObstacleKind.None;
        for (int i = FirstAt(Trees, z - treeReach, t => t.Z); i < Trees.Length && Trees[i].Z <= z + treeReach; i++)
        {
            ref readonly Tree t = ref Trees[i];
            if (Math.Abs(x - t.X) <= t.Reach && Math.Abs(z - t.Z) <= t.Reach && HitsTree(t, x, y, z)) return ObstacleKind.Tree;
        }
        for (int i = FirstAt(Rocks, z - rockReach, r => r.Z); i < Rocks.Length && Rocks[i].Z <= z + rockReach; i++)
        {
            ref readonly Rock r = ref Rocks[i];
            double k = r.Radius * 0.9, dx = (x - r.X) / k, dy = (y - r.Y) / (k * r.Squash), dz = (z - r.Z) / k;
            if (dx * dx + dy * dy + dz * dz <= 1) return ObstacleKind.Rock;
        }
        foreach (Building b in Buildings)
        {
            if (Math.Abs(x - b.X) <= b.Reach && Math.Abs(z - b.Z) <= b.Reach && b.Contains(x, y, z)) return ObstacleKind.Building;
        }
        return ObstacleKind.None;
    }

    private static int FirstAt<T>(T[] list, double minZ, Func<T, double> z)
    {
        int lo = 0, hi = list.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (z(list[mid]) < minZ) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static bool HitsTree(in Tree t, double x, double y, double z)
    {
        double h = (y - t.Y) / t.Height;
        if (h < 0 || h > 1) return false;
        double r = Hypot(x - t.X, z - t.Z) / (t.Height * t.WidthScale);
        if (t.Conifer)
        {
            if (h <= PropShapes.ConiferTrunkTop && r <= PropShapes.ConiferTrunkRadius) return true;
            return h >= PropShapes.ConiferCrownBase && r <= PropShapes.ConiferCrownRadius * (1 - (h - PropShapes.ConiferCrownBase) / (1 - PropShapes.ConiferCrownBase));
        }
        if (h <= PropShapes.BroadleafTrunkTop && r <= PropShapes.BroadleafTrunkRadius) return true;
        double crown = PropShapes.BroadleafCrownRadius * 0.9, dy = h - PropShapes.BroadleafCrownCenter;
        return r * r + dy * dy <= crown * crown;
    }

    /// <summary>Highest obstacle top within about `radius` of (x, z), from a coarse grid.</summary>
    public double TopNear(double x, double z, double radius)
    {
        if (x + radius < minX || x - radius > maxX || z + radius < minZ || z - radius > maxZ) return double.NegativeInfinity;
        tops ??= BuildTops();
        double top = double.NegativeInfinity;
        Range(x, z, radius, out int gx0, out int gx1, out int gz0, out int gz1);
        for (int gz = gz0; gz <= gz1; gz++) for (int gx = gx0; gx <= gx1; gx++) top = Math.Max(top, tops[gz * TopSize + gx]);
        return top;
    }

    private void Range(double x, double z, double reach, out int gx0, out int gx1, out int gz0, out int gz1)
    {
        double ox = CellX * Size - Reach, oz = CellZ * Size - Reach;
        gx0 = Math.Max(0, (int)Math.Floor((x - reach - ox) / TopStep));
        gx1 = Math.Min(TopSize - 1, (int)Math.Floor((x + reach - ox) / TopStep));
        gz0 = Math.Max(0, (int)Math.Floor((z - reach - oz) / TopStep));
        gz1 = Math.Min(TopSize - 1, (int)Math.Floor((z + reach - oz) / TopStep));
    }

    private float[] BuildTops()
    {
        var g = new float[TopSize * TopSize];
        Array.Fill(g, float.NegativeInfinity);
        void Stamp(double x, double z, double reach, double top)
        {
            Range(x, z, reach, out int gx0, out int gx1, out int gz0, out int gz1);
            for (int gz = gz0; gz <= gz1; gz++) for (int gx = gx0; gx <= gx1; gx++) g[gz * TopSize + gx] = Math.Max(g[gz * TopSize + gx], (float)top);
        }
        foreach (Tree t in Trees) Stamp(t.X, t.Z, t.Reach, t.Y + t.Height);
        foreach (Rock r in Rocks) Stamp(r.X, r.Z, r.Radius, r.Y + r.Radius * r.Squash);
        foreach (Building b in Buildings) Stamp(b.X, b.Z, Hypot(b.Width, b.Depth) / 2, b.Y + b.WallHeight + b.RoofHeight);
        return g;
    }
}

/// <summary>A pylon; Y is its base and the crossarm runs along its local X.</summary>
public sealed record Pylon(double X, double Y, double Z, double Height, double Heading);

/// <summary>Two pylons on the canyon's rims with three sagging cables between them.</summary>
public sealed class PowerLine
{
    public double Heading, FloorY;
    public Pylon[] Pylons = Array.Empty<Pylon>();
    public (double X, double Y, double Z)[][] Cables = Array.Empty<(double, double, double)[]>();
    public double MinX, MaxX, MinY, MaxY, MinZ, MaxZ;
}

/// <summary>A stone arch across the canyon: local X spans the valley (u), local Z runs along it (w).</summary>
public sealed class Arch
{
    public const double OpenRise = 72, HalfDepth = 8, MaxHalfSpan = 450;
    public double X, Z, Heading, BottomY, DeckY, ULeft, URight, OpenHalfWidth;

    /// <summary>Height of the opening's top at u, or -Infinity outside the opening.</summary>
    public double OpeningTop(double u)
    {
        double t = u / OpenHalfWidth;
        return Math.Abs(t) >= 1 ? double.NegativeInfinity : BottomY + OpenRise * Math.Sqrt(1 - t * t);
    }
}

/// <summary>Tree shapes (as fractions of the height), pylon sizes and shared collision tests.</summary>
public static class PropShapes
{
    public const double ConiferTrunkTop = 0.25, ConiferTrunkRadius = 0.045, ConiferCrownBase = 0.15, ConiferCrownRadius = 0.3;
    public const double BroadleafTrunkTop = 0.5, BroadleafTrunkRadius = 0.06, BroadleafCrownCenter = 0.62, BroadleafCrownRadius = 0.36;
    public const double PylonBaseHalf = 4, PylonArmHalf = 10, CableDrop = 2.5, CableHitRadius = 1.5;
    public static readonly double[] CableOffsets = { -7, 0, 7 };

    /// <summary>Box standing on (ox, oy, oz), turned by heading about +Y.</summary>
    public static bool InsideBox(double x, double y, double z, double ox, double oy, double oz, double halfX, double halfZ, double height, double heading)
    {
        if (y < oy || y > oy + height) return false;
        double dx = x - ox, dz = z - oz, c = Math.Cos(heading), s = Math.Sin(heading);
        return Math.Abs(dx * c - dz * s) <= halfX && Math.Abs(dx * s + dz * c) <= halfZ;
    }

    public static bool Hits(PowerLine line, double x, double y, double z)
    {
        if (x < line.MinX || x > line.MaxX || y < line.MinY || y > line.MaxY || z < line.MinZ || z > line.MaxZ) return false;
        foreach (Pylon p in line.Pylons)
        {
            if (InsideBox(x, y, z, p.X, p.Y, p.Z, PylonBaseHalf + 0.5, PylonBaseHalf + 0.5, p.Height, p.Heading)) return true;
            if (InsideBox(x, y, z, p.X, p.Y + p.Height - CableDrop - 1, p.Z, PylonArmHalf + 0.5, 1, CableDrop + 1, p.Heading)) return true;
        }
        foreach (var cable in line.Cables)
        {
            for (int i = 0; i < cable.Length - 1; i++)
            {
                var (a, b) = (cable[i], cable[i + 1]);
                double sx = b.X - a.X, sy = b.Y - a.Y, sz = b.Z - a.Z, l2 = sx * sx + sy * sy + sz * sz;
                double t = l2 > 0 ? Clamp(((x - a.X) * sx + (y - a.Y) * sy + (z - a.Z) * sz) / l2, 0, 1) : 0;
                double dx = x - a.X - sx * t, dy = y - a.Y - sy * t, dz = z - a.Z - sz * t;
                if (dx * dx + dy * dy + dz * dz <= CableHitRadius * CableHitRadius) return true;
            }
        }
        return false;
    }

    public static bool Hits(Arch arch, double x, double y, double z)
    {
        if (y < arch.BottomY || y > arch.DeckY) return false;
        double dx = x - arch.X, dz = z - arch.Z, c = Math.Cos(arch.Heading), s = Math.Sin(arch.Heading);
        double u = dx * c - dz * s, w = dx * s + dz * c;
        return Math.Abs(w) <= Arch.HalfDepth && u >= arch.ULeft && u <= arch.URight && y >= arch.OpeningTop(u);
    }

    /// <summary>Inside a road bridge's deck (with parapets) or a pier.</summary>
    public static bool Hits(BridgeSpan span, double x, double y, double z)
    {
        double reach = span.HalfSpan + span.HalfWidth + 60;
        if (Math.Abs(x - span.X) > reach || Math.Abs(z - span.Z) > reach) return false;
        foreach (RoadPiece p in span.Pieces)
        {
            if (SettlementMath.SegmentDistance(x, z, p, out double t) > p.HalfWidth + 1) continue;
            double road = p.Ay + (p.By - p.Ay) * t;
            if (y >= road - SettlementMath.DeckThickness && y <= road + SettlementMath.ParapetHeight) return true;
        }
        foreach (Pier p in span.Piers)
            if (InsideBox(x, y, z, p.X, p.BottomY, p.Z, SettlementMath.PierHalf, SettlementMath.PierHalf, p.TopY - p.BottomY, span.Heading)) return true;
        return false;
    }

    /// <summary>Bottom and top of the deck within radius of (x, z), or null if it isn't that close.</summary>
    public static (double Bottom, double Top)? DeckBand(BridgeSpan span, double x, double z, double radius)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (RoadPiece p in span.Pieces)
        {
            if (SettlementMath.SegmentDistance(x, z, p, out _) > p.HalfWidth + 1 + radius) continue;
            lo = Math.Min(lo, Math.Min(p.Ay, p.By));
            hi = Math.Max(hi, Math.Max(p.Ay, p.By));
        }
        return lo > hi ? null : (lo - SettlementMath.DeckThickness, hi + SettlementMath.ParapetHeight);
    }
}
