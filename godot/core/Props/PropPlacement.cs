using System;
using System.Collections.Generic;
using System.Linq;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>
/// Decides where trees, rocks, buildings, power lines and arches stand (world/props/propsPlacement.ts).
/// The same cell always gets the same props. Uses its world, so each thread needs its own instance.
/// </summary>
public sealed class PropPlacement
{
    private const double CorridorHalfWidth = 55, MaxTreeAltitude = 430, MaxTreeSlope = 0.6, SettlementMargin = 60;

    /// <summary>Rotated rectangle without props; U across and W along, both from (X, Z).</summary>
    private readonly record struct Zone(double X, double Z, double Heading, double UMin, double UMax, double WHalf, bool Inclusive)
    {
        private readonly double cos = Math.Cos(Heading), sin = Math.Sin(Heading);
        public readonly double Reach = Hypot(Math.Max(-UMin, UMax), WHalf);

        public bool Contains(double x, double z, double margin)
        {
            double dx = x - X, dz = z - Z, r = Reach + margin * Math.Sqrt(2) + 1;
            if (dx * dx + dz * dz > r * r) return false;
            double u = dx * cos - dz * sin, w = Math.Abs(dx * sin + dz * cos);
            return Inclusive
                ? u >= UMin - margin && u <= UMax + margin && w <= WHalf + margin
                : u > UMin - margin && u < UMax + margin && w < WHalf + margin;
        }
    }

    private readonly IWorld world;
    private readonly bool classic;
    private readonly uint seed;
    private readonly SimplexNoise2D forest;
    private readonly List<Zone> clearZones = new(), featureZones = new();
    private readonly Dictionary<long, List<CityBuilding>> cityBuildings = new();

    public PropPlacement(IWorld world)
    {
        this.world = world;
        classic = world.Spec.IsClassic;
        seed = world.Config.Seed;
        forest = new SimplexNoise2D(Rng.Mulberry32(seed ^ 0x5eed7ee5));
        RunwayRect a = world.Airfield;
        clearZones.Add(classic
            ? new Zone(a.X, a.Z, 0, -140, 140, a.HalfLength + 300, true)
            // Includes the taxiway and apron on the +X side.
            : new Zone(a.X + 70, a.Z, 0, -a.HalfWidth - 125, a.HalfWidth + 125, a.HalfLength + 300, true));
        if (!classic) return;
        PowerLines = Landmarks.PowerLineZ.Select(MakePowerLine).ToArray();
        Arches = Landmarks.ArchZ.Select(MakeArch).ToArray();
        foreach (PowerLine l in PowerLines)
        {
            Pylon p = l.Pylons[0], q = l.Pylons[1];
            featureZones.Add(new Zone((p.X + q.X) / 2, (p.Z + q.Z) / 2, l.Heading, -20, 20, Hypot(q.X - p.X, q.Z - p.Z) / 2 + 15, false));
        }
        foreach (Arch h in Arches) featureZones.Add(new Zone(h.X, h.Z, h.Heading, h.ULeft - 8, h.URight + 8, Arch.HalfDepth + 8, false));
    }

    public IReadOnlyList<PowerLine> PowerLines { get; } = Array.Empty<PowerLine>();
    public IReadOnlyList<Arch> Arches { get; } = Array.Empty<Arch>();

    private static uint HashCell(uint seed, int cx, int cz)
    {
        unchecked
        {
            uint h = (seed ^ 0x9e3779b9) * 0x85ebca6b;
            h = (h ^ ((uint)cx * 0x27d4eb2d)) * 0xc2b2ae35;
            h = (h ^ ((uint)cz * 0x165667b1)) * 0x9e3779b1;
            return h ^ (h >> 15);
        }
    }

    /// <summary>Distance to the canyon's center line: exact to ~2 m below 320 m, otherwise at least 320.</summary>
    private double CenterlineDistance(double x, double z)
    {
        if (!classic) return double.PositiveInfinity;
        double d0 = Math.Abs(x - ClassicTerrain.ValleyCenterX(z));
        // The line never leans more than ~40 degrees, so far away the exact distance does not matter.
        if (d0 * 0.75 >= 330) return d0 * 0.75;
        double window = Math.Min(d0, 320), best = d0, bestDz = 0;
        for (double dz = -window; dz <= window; dz += 16)
        {
            double d = Hypot(x - ClassicTerrain.ValleyCenterX(z + dz), dz);
            if (d >= best) continue;
            best = d;
            bestDz = dz;
        }
        for (double dz = bestDz - 16; dz <= bestDz + 16; dz += 2) best = Math.Min(best, Hypot(x - ClassicTerrain.ValleyCenterX(z + dz), dz));
        return best;
    }

    private double SlopeAt(double x, double z) =>
        Hypot(world.HeightAt(x + 3, z) - world.HeightAt(x - 3, z), world.HeightAt(x, z + 3) - world.HeightAt(x, z - 3)) / 6;

    private static bool Excluded(List<Zone> zones, double x, double z, double margin)
    {
        foreach (Zone zone in zones) if (zone.Contains(x, z, margin)) return true;
        return false;
    }

    private List<Zone> ZonesNear(List<Zone> zones, double x0, double z0) => zones.FindAll(e =>
        Hypot(Math.Max(Math.Max(x0 - e.X, 0), e.X - (x0 + PropCell.Size)), Math.Max(Math.Max(z0 - e.Z, 0), e.Z - (z0 + PropCell.Size))) <= e.Reach + 64);

    /// <summary>Everything standing in cell (cellX, cellZ).</summary>
    public PropCell Generate(int cellX, int cellZ)
    {
        const double size = PropCell.Size, area = size * size;
        var rand = Rng.Mulberry32(HashCell(seed, cellX, cellZ));
        double x0 = cellX * size, z0 = cellZ * size;
        List<Zone> zones = ZonesNear(clearZones, x0, z0), features = ZonesNear(featureZones, x0, z0);
        double reach = size * Math.Sqrt(0.5) + SettlementMargin + 30;
        IReadOnlyList<CitySite> cities = world.CitiesNear(x0 + size / 2, z0 + size / 2, reach);
        IReadOnlyList<RoadPiece> roads = world.RoadsNear(x0 + size / 2, z0 + size / 2, reach);

        bool Blocked(double x, double z, double margin, double ground)
        {
            if (classic) return false;
            foreach (CitySite c in cities)
            {
                double r = c.Radius + 20 + margin, dx = x - c.X, dz = z - c.Z;
                if (dx * dx + dz * dz < r * r) return true;
            }
            foreach (RoadPiece r in roads) if (SettlementMath.SegmentDistance(x, z, r, out _) < r.HalfWidth + 4 + margin) return true;
            return world.WaterLevelAt(x, z) > ground - 0.3;
        }

        var trees = new List<Tree>();
        var rocks = new List<Rock>();
        var buildings = new List<Building>();

        // Every candidate always uses the same number of random values, whether it is kept or not.
        int treeCount = (int)JsRound(area / 550);
        for (int i = 0; i < treeCount; i++)
        {
            double x = x0 + rand() * size, z = z0 + rand() * size;
            double accept = rand(), rKind = rand(), rHeight = rand(), rWidth = rand(), rTurn = rand(), t0 = rand(), t1 = rand(), t2 = rand();
            double dist = CenterlineDistance(x, z);
            if (dist < CorridorHalfWidth + 4) continue;
            double density = Smoothstep(-0.25, 0.35, forest.Fbm(x, z, 3, 1 / 650.0));
            double prob = Math.Min(1, density * 0.9 + 0.65 * (1 - Smoothstep(110, 280, dist)));
            if (accept >= prob) continue;
            double ground = world.HeightAt(x, z);
            if (ground > MaxTreeAltitude) continue;
            prob *= 1 - Smoothstep(330, MaxTreeAltitude, ground);
            if (accept >= prob) continue;
            bool conifer = rKind < 0.3 + 0.55 * Smoothstep(60, 320, ground);
            double height = conifer ? 9 + rHeight * 13 : 7 + rHeight * 8, widthScale = 0.8 + rWidth * 0.45;
            double crown = height * widthScale * (conifer ? PropShapes.ConiferCrownRadius : PropShapes.BroadleafCrownRadius);
            if (dist < CorridorHalfWidth + crown + 4) continue;
            if (Excluded(zones, x, z, crown + 5) || Excluded(features, x, z, crown) || Blocked(x, z, crown, ground)) continue;
            double slope = SlopeAt(x, z);
            if (slope > MaxTreeSlope || accept >= prob * (1 - Smoothstep(0.35, MaxTreeSlope, slope))) continue;
            trees.Add(conifer
                ? new Tree(true, x, ground - 0.4, z, height, widthScale, rTurn * Math.PI * 2, (float)(0.8 + t0 * 0.3), (float)(0.85 + t1 * 0.3), (float)(0.8 + t2 * 0.25))
                : new Tree(false, x, ground - 0.4, z, height, widthScale, rTurn * Math.PI * 2, (float)(0.85 + t0 * 0.4), (float)(0.85 + t1 * 0.3), (float)(0.75 + t2 * 0.3)));
        }

        int rockCount = (int)JsRound(area / 5000);
        for (int i = 0; i < rockCount; i++)
        {
            double x = x0 + rand() * size, z = z0 + rand() * size;
            double accept = rand(), rSize = rand(), rSquash = rand(), rTurn = rand(), rShade = rand();
            double radius = rSize < 0.85 ? 1.5 + rSize * 4 : 6 + (rSize - 0.85) * 20;
            if (accept >= 0.85 || CenterlineDistance(x, z) < CorridorHalfWidth + radius + 4) continue;
            if (Excluded(zones, x, z, radius + 5) || Excluded(features, x, z, radius)) continue;
            double ground = world.HeightAt(x, z);
            if (ground > 650 || Blocked(x, z, radius, ground)) continue;
            if (accept >= 0.15 && accept >= 0.15 + 0.7 * Smoothstep(0.25, 0.8, SlopeAt(x, z))) continue;
            double squash = 0.55 + rSquash * 0.35;
            rocks.Add(new Rock(x, ground + radius * squash * 0.3, z, radius, squash, rTurn * Math.PI * 2, 0.75 + rShade * 0.35));
        }

        double rFarm = rand(), fx = x0 + 40 + rand() * (size - 80), fz = z0 + 40 + rand() * (size - 80), farmHeading = rand() * Math.PI * 2;
        var fr = new double[18];
        for (int k = 0; k < fr.Length; k++) fr[k] = rand();
        if (rFarm < 0.32 && !Excluded(zones, fx, fz, 40) && !Excluded(features, fx, fz, 40) && CenterlineDistance(fx, fz) > 320
            && world.HeightAt(fx, fz) < 280 && SlopeAt(fx, fz) < 0.12 && !Blocked(fx, fz, SettlementMargin, world.HeightAt(fx, fz)))
        {
            int count = 1 + (int)(fr[0] * 3);
            for (int b = 0; b < count; b++)
            {
                double R(int k) => fr[b * 6 + k];
                bool barn = b > 0 && R(1) < 0.6;
                double width = barn ? 12 + R(2) * 6 : 8 + R(2) * 4, depth = barn ? 18 + R(3) * 8 : 10 + R(3) * 4;
                double wall = barn ? 6 + R(4) * 3 : 5 + R(4) * 2, roof = barn ? 4 + R(5) * 2 : 3 + R(5) * 2;
                double heading = farmHeading + (b == 0 ? 0 : Math.PI / 2 * JsRound(R(1) * 3));
                double angle = farmHeading + b * 2.1, off = b == 0 ? 0 : 24 + R(5) * 10;
                double x = fx + Math.Cos(angle) * off, z = fz + Math.Sin(angle) * off;
                if (Excluded(zones, x, z, 15) || SlopeAt(x, z) > 0.2 || Blocked(x, z, 15, world.HeightAt(x, z))) continue;
                double foot = LowestCorner(x, z, width, depth, heading) - 0.5;
                int wallColor = barn ? (R(2) < 0.5 ? 0x9c3b2a : 0x8a6a4a) : Cities.HouseWalls[(int)(R(2) * Cities.HouseWalls.Length)];
                buildings.Add(new Building(x, foot, z, width, depth, wall + (world.HeightAt(x, z) - foot), roof, heading, wallColor, Cities.Roofs[(int)(R(3) * Cities.Roofs.Length)]));
            }
        }
        if (!classic) AddCityBuildings(buildings, cities, roads, zones, x0, z0);
        return new PropCell(cellX, cellZ, trees, rocks, buildings);
    }

    private double LowestCorner(double x, double z, double width, double depth, double heading)
    {
        double c = Math.Cos(heading), s = Math.Sin(heading), low = double.PositiveInfinity;
        for (int k = 0; k < 4; k++)
        {
            double wx = (k is 1 or 2 ? 1 : -1) * width / 2, wz = (k >= 2 ? 1 : -1) * depth / 2;
            low = Math.Min(low, world.HeightAt(x + wx * c + wz * s, z - wx * s + wz * c));
        }
        return low;
    }

    /// <summary>City buildings centered in this cell, except on a road, in water or on the airfield.</summary>
    private void AddCityBuildings(List<Building> result, IReadOnlyList<CitySite> cities, IReadOnlyList<RoadPiece> roads, List<Zone> zones, double x0, double z0)
    {
        foreach (CitySite city in cities)
        {
            if (!cityBuildings.TryGetValue(city.Id, out List<CityBuilding>? list))
            {
                if (cityBuildings.Count >= 48) cityBuildings.Clear();
                cityBuildings[city.Id] = list = Cities.Buildings(city, seed);
            }
            foreach (CityBuilding b in list)
            {
                if (b.X < x0 || b.X >= x0 + PropCell.Size || b.Z < z0 || b.Z >= z0 + PropCell.Size) continue;
                double half = Hypot(b.Width, b.Depth) / 2;
                if (Excluded(zones, b.X, b.Z, half) || roads.Any(r => SettlementMath.SegmentDistance(b.X, b.Z, r, out _) < r.HalfWidth + half + 2)) continue;
                double foot = LowestCorner(b.X, b.Z, b.Width, b.Depth, b.Heading), ground = world.HeightAt(b.X, b.Z);
                if (world.WaterLevelAt(b.X, b.Z) > foot - 0.3) continue;
                foot -= 0.5;
                result.Add(new Building(b.X, foot, b.Z, b.Width, b.Depth, b.Height + (ground - foot), b.RoofHeight, b.Heading, b.WallColor, b.RoofColor));
            }
        }
    }

    /// <summary>Pylons on both rims, cables at least 70 m above the canyon floor.</summary>
    private PowerLine MakePowerLine(double z)
    {
        const int samples = 32;
        double cx = ClassicTerrain.ValleyCenterX(z), floor = world.HeightAt(cx, z);
        var (dx, dz) = ClassicTerrain.ValleyDirection(z);
        double px = -dz, pz = dx, heading = Math.Atan2(-dz, dx);
        var pylons = new Pylon[2];
        for (int i = 0; i < 2; i++)
        {
            double side = i * 2 - 1, offset = 110;
            while (offset < 300 && world.HeightAt(cx + px * side * offset, z + pz * side * offset) < floor + 55) offset += 5;
            double x = cx + px * side * offset, zz = z + pz * side * offset, ground = world.HeightAt(x, zz);
            pylons[i] = new Pylon(x, ground - 1, zz, Math.Max(ground + 30, floor + 82) - (ground - 1) + PropShapes.CableDrop, heading);
        }
        Pylon p0 = pylons[0], p1 = pylons[1];
        double a0 = p0.Y + p0.Height - PropShapes.CableDrop, a1 = p1.Y + p1.Height - PropShapes.CableDrop;
        var under = new double[samples + 1];
        for (int i = 0; i <= samples; i++)
        {
            double t = i / (double)samples;
            under[i] = world.HeightAt(p0.X + (p1.X - p0.X) * t, p0.Z + (p1.Z - p0.Z) * t);
        }
        double CableY(double t, double sag) => a0 + (a1 - a0) * t - sag * 4 * t * (1 - t);
        bool Clears(double sag)
        {
            for (int i = 0; i <= samples; i++)
            {
                double y = CableY(i / (double)samples, sag);
                if (y < floor + 70 || y < under[i] + 12) return false;
            }
            return true;
        }
        // The deepest sag that still leaves enough room below.
        double lo = 0, hi = 150;
        if (Clears(0))
        {
            if (Clears(hi)) lo = hi;
            else
            {
                for (int i = 0; i < 24; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (Clears(mid)) lo = mid;
                    else hi = mid;
                }
            }
        }
        var line = new PowerLine
        {
            Heading = heading,
            FloorY = floor,
            Pylons = pylons,
            Cables = PropShapes.CableOffsets.Select(o => Enumerable.Range(0, samples + 1).Select(i =>
            {
                double t = i / (double)samples;
                return (p0.X + (p1.X - p0.X) * t + dx * o, CableY(t, lo), p0.Z + (p1.Z - p0.Z) * t + dz * o);
            }).ToArray()).ToArray(),
        };
        var points = line.Cables.SelectMany(c => c).Concat(pylons.SelectMany(p => new[] { (p.X, p.Y, p.Z), (p.X, p.Y + p.Height, p.Z) })).ToList();
        line.MinX = points.Min(p => p.Item1) - 15;
        line.MaxX = points.Max(p => p.Item1) + 15;
        line.MinY = points.Min(p => p.Item2) - 5;
        line.MaxY = points.Max(p => p.Item2) + 5;
        line.MinZ = points.Min(p => p.Item3) - 15;
        line.MaxZ = points.Max(p => p.Item3) + 15;
        return line;
    }

    private Arch MakeArch(double z)
    {
        double cx = ClassicTerrain.ValleyCenterX(z), floor = world.HeightAt(cx, z), deck = floor + 84;
        var (dx, dz) = ClassicTerrain.ValleyDirection(z);
        double px = -dz, pz = dx;
        double Reach(double side)
        {
            for (double u = 90; u < Arch.MaxHalfSpan; u += 5)
                if (world.HeightAt(cx + px * side * u, z + pz * side * u) >= deck + 3) return Math.Min(u + 12, Arch.MaxHalfSpan);
            return Arch.MaxHalfSpan;
        }
        return new Arch { X = cx, Z = z, Heading = Math.Atan2(-pz, px), BottomY = floor - 6, DeckY = deck, ULeft = -Reach(-1), URight = Reach(1), OpenHalfWidth = 80 };
    }
}

/// <summary>
/// The solid props of a world. Cells made in the background are handed over with Add(); a cell that
/// is needed sooner is made on the spot, so collision never depends on what is drawn.
/// </summary>
public sealed class PropField : IObstacles
{
    private const double CollisionReach = 26, ObstacleReach = 32;
    private readonly IWorld world;
    private readonly Dictionary<(int, int), PropCell> cells = new();

    public PropField(IWorld world)
    {
        this.world = world;
        Placement = new PropPlacement(world);
    }

    public PropPlacement Placement { get; }

    public void Add(PropCell cell) => cells.TryAdd((cell.CellX, cell.CellZ), cell);
    public bool Has(int i, int j) => cells.ContainsKey((i, j));

    /// <summary>Forgets cells farther than `distance` from (x, z), except near `keep` (other pilots).</summary>
    public void Trim(double x, double z, double distance, IReadOnlyList<Vec3> keep)
    {
        static bool Near(PropCell c, double px, double pz, double d) => Hypot((c.CellX + 0.5) * PropCell.Size - px, (c.CellZ + 0.5) * PropCell.Size - pz) < d;
        foreach (PropCell c in cells.Values.Where(c => !Near(c, x, z, distance) && !keep.Any(k => Near(c, k.X, k.Z, 1500))).ToList()) cells.Remove((c.CellX, c.CellZ));
    }

    public PropCell Cell(int i, int j)
    {
        if (!cells.TryGetValue((i, j), out PropCell? cell)) cells[(i, j)] = cell = Placement.Generate(i, j);
        return cell;
    }

    private static int Index(double v) => (int)Math.Floor(v / PropCell.Size);

    public ObstacleKind Collide(Vec3[] points)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity, minY = double.PositiveInfinity;
        foreach (Vec3 p in points)
        {
            minX = Math.Min(minX, p.X);
            maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y);
            minZ = Math.Min(minZ, p.Z);
            maxZ = Math.Max(maxZ, p.Z);
        }
        for (int j = Index(minZ - CollisionReach); j <= Index(maxZ + CollisionReach); j++)
        {
            for (int i = Index(minX - CollisionReach); i <= Index(maxX + CollisionReach); i++)
            {
                PropCell cell = Cell(i, j);
                if (minY > cell.MaxTop + 1) continue;
                foreach (Vec3 p in points) if (cell.Collide(p.X, p.Y, p.Z) is var hit and not ObstacleKind.None) return hit;
            }
        }
        foreach (PowerLine l in Placement.PowerLines) foreach (Vec3 p in points) if (PropShapes.Hits(l, p.X, p.Y, p.Z)) return ObstacleKind.PowerLine;
        foreach (Arch a in Placement.Arches) foreach (Vec3 p in points) if (PropShapes.Hits(a, p.X, p.Y, p.Z)) return ObstacleKind.Arch;
        foreach (BridgeSpan b in RoadBridges((minX + maxX) / 2, (minZ + maxZ) / 2, Hypot(maxX - minX, maxZ - minZ) / 2 + 2))
            foreach (Vec3 p in points) if (PropShapes.Hits(b, p.X, p.Y, p.Z)) return ObstacleKind.Arch;
        return ObstacleKind.None;
    }

    private IEnumerable<BridgeSpan> RoadBridges(double x, double z, double radius) =>
        world.Spec.IsClassic ? Array.Empty<BridgeSpan>() : world.BridgesNear(x, z, radius).OfType<BridgeSpan>();

    public double ObstacleTop(double x, double z, double radius)
    {
        double top = double.NegativeInfinity, reach = radius + ObstacleReach;
        for (int j = Index(z - reach); j <= Index(z + reach); j++)
        {
            for (int i = Index(x - reach); i <= Index(x + reach); i++)
            {
                PropCell cell = Cell(i, j);
                if (cell.MaxTop > top) top = Math.Max(top, cell.TopNear(x, z, radius));
            }
        }
        double arm = radius + PropShapes.PylonArmHalf + 1;
        foreach (PowerLine l in Placement.PowerLines) foreach (Pylon p in l.Pylons) if (Math.Abs(x - p.X) <= arm && Math.Abs(z - p.Z) <= arm) top = Math.Max(top, p.Y + p.Height);
        double pier = radius + SettlementMath.PierHalf * Math.Sqrt(2);
        foreach (BridgeSpan b in RoadBridges(x, z, radius + 1)) foreach (Pier p in b.Piers) if (Math.Abs(x - p.X) <= pier && Math.Abs(z - p.Z) <= pier) top = Math.Max(top, p.TopY);
        return top;
    }

    public int HazardBands(double x, double z, double radius, double[] result)
    {
        int n = 0;
        void Band(double bottom, double top)
        {
            if (n * 2 + 1 >= result.Length) return;
            result[n * 2] = bottom;
            result[n * 2 + 1] = top;
            n++;
        }
        foreach (BridgeSpan b in RoadBridges(x, z, radius + 1)) if (PropShapes.DeckBand(b, x, z, radius) is { } band) Band(band.Bottom, band.Top);
        foreach (PowerLine l in Placement.PowerLines)
        {
            if (x < l.MinX - radius || x > l.MaxX + radius || z < l.MinZ - radius || z > l.MaxZ + radius) continue;
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity, reach = radius + PropShapes.CableHitRadius;
            foreach (var cable in l.Cables)
            {
                for (int k = 0; k < cable.Length - 1; k++)
                {
                    var (a, c) = (cable[k], cable[k + 1]);
                    double sx = c.X - a.X, sz = c.Z - a.Z, l2 = sx * sx + sz * sz;
                    double t = l2 > 0 ? Clamp(((x - a.X) * sx + (z - a.Z) * sz) / l2, 0, 1) : 0, dx = a.X + sx * t - x, dz = a.Z + sz * t - z;
                    if (dx * dx + dz * dz > reach * reach) continue;
                    lo = Math.Min(lo, Math.Min(a.Y, c.Y));
                    hi = Math.Max(hi, Math.Max(a.Y, c.Y));
                }
            }
            if (lo <= hi) Band(lo - PropShapes.CableHitRadius, hi + PropShapes.CableHitRadius);
        }
        foreach (Arch a in Placement.Arches)
        {
            double dx = x - a.X, dz = z - a.Z, c = Math.Cos(a.Heading), s = Math.Sin(a.Heading), u = dx * c - dz * s, w = dx * s + dz * c;
            if (Math.Abs(w) > Arch.HalfDepth + radius || u < a.ULeft - radius || u > a.URight + radius) continue;
            bool open = u - radius > -a.OpenHalfWidth && u + radius < a.OpenHalfWidth;
            Band(open ? Math.Min(a.OpeningTop(u - radius), a.OpeningTop(u + radius)) : a.BottomY, a.DeckY);
        }
        return n;
    }
}
