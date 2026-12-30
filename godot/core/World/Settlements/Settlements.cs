using System;
using System.Collections.Generic;
using System.Linq;
using static SkyRacers.Core.MathUtil;
using static SkyRacers.Core.SettlementMath;

namespace SkyRacers.Core;

/// <summary>
/// Cities, roads, bridges and the airfield of a seeded world (settlements/layer.ts). Everything is
/// worked out on demand per 7 km cell and kept in size-limited caches.
/// </summary>
public sealed class Settlements
{
    /// <summary>Air start distance in front of the runway's -Z end.</summary>
    public const double AirSpawnDistance = 1250;
    private const double CityBlendMax = 400, RoadShoulder = 4, RoadBlendMax = 140, AirfieldBlendMax = 450;
    /// <summary>Farthest a road shapes the ground from its center line.</summary>
    private const double RoadReach = RoadHalfWidth + RoadShoulder + RoadBlendMax;
    private const double Bin = 250;
    private const int Bins = 28;
    /// <summary>How many cells around a city to search for its neighbours.</summary>
    private const int LinkCells = 3;

    /// <summary>What shapes the ground inside one macro cell; pieces are binned for point queries.</summary>
    private sealed class Cell
    {
        public List<CitySite> Cities = new();
        public List<RoadPiece> Pieces = new();
        public List<BridgeSpan> Bridges = new();
        public RoadPiece[][] Binned = Array.Empty<RoadPiece[]>();
    }

    private readonly ITerrainSampler terrain;
    private readonly BoundedCache<long, CitySite?> cityCache = new(4096);
    private readonly BoundedCache<long, List<CitySite>> linkCache = new(2048);
    private readonly BoundedCache<(long, long), Road?> roadCache = new(1024);
    private readonly BoundedCache<long, Cell> cellCache = new(96);
    private long lastKey = -1;
    private Cell lastCell = new();
    /// <summary>The huge city beside the main airfield; only with a grand terrain.</summary>
    private readonly CitySite? home;

    public Settlements(ITerrainSampler terrain)
    {
        this.terrain = terrain;
        if (terrain.Grand) home = FindHome();
        Airfield = PickAirfield();
        AirSpawn = new SpawnPoint(Airfield.X, Airfield.Z - Airfield.HalfLength - AirSpawnDistance, 0);
    }

    public RunwayRect Airfield { get; }
    public SpawnPoint AirSpawn { get; }

    private static long CellIndex(double v) => (long)Math.Floor(v / MacroCell);

    private static bool Overlaps(double minX, double maxX, double minZ, double maxZ, double x0, double z0) =>
        maxX >= x0 && minX <= x0 + MacroCell && maxZ >= z0 && minZ <= z0 + MacroCell;

    /// <summary>City of macro cell (i, j), or null.</summary>
    public CitySite? CityAt(long i, long j)
    {
        long key = MacroKey(i, j);
        return cityCache.TryGet(key, out CitySite? city) ? city : cityCache.Add(key, terrain.Grand ? GrandCity(i, j) : Cities.InCell(terrain, i, j));
    }

    /// <summary>The largest of the four sites around the origin, or the first one a little farther out.</summary>
    private CitySite? FindHome()
    {
        CitySite? best = null;
        for (int j = -1; j <= 0; j++)
            for (int i = -1; i <= 0; i++)
                if (Megacity.Find(terrain, i, j) is { } c && c.Radius > (best?.Radius ?? 0)) best = c;
        for (int ring = 1; ring <= 3 && best is null; ring++)
            for (int j = -ring - 1; j <= ring && best is null; j++)
                for (int i = -ring - 1; i <= ring && best is null; i++)
                    if (Math.Max(Math.Abs(i + 0.5), Math.Abs(j + 0.5)) == ring + 0.5) best = Megacity.Find(terrain, i, j);
        return best;
    }

    /// <summary>Huge cities stand at least two cells apart, with towns in between.</summary>
    private CitySite? GrandCity(long i, long j)
    {
        long key = MacroKey(i, j);
        if (home?.Id == key) return home;
        var (hi, hj) = home is null ? (0, 0) : CellOf(home.Id);
        if (((i - hi) & 1) == 0 && ((j - hj) & 1) == 0 && Hash3(terrain.Seed ^ 0x44c1, (int)i, (int)j) % 100 < 45 && Megacity.Find(terrain, i, j) is { } huge) return huge;
        return Megacity.Town(terrain, i, j);
    }

    /// <summary>The cities this one has roads to.</summary>
    public IReadOnlyList<CitySite> Neighbours(CitySite city)
    {
        if (linkCache.TryGet(city.Id, out List<CitySite> links)) return links;
        var (ci, cj) = CellOf(city.Id);
        var others = new List<CitySite>();
        for (long j = cj - LinkCells; j <= cj + LinkCells; j++)
            for (long i = ci - LinkCells; i <= ci + LinkCells; i++)
                if (CityAt(i, j) is { } c) others.Add(c);
        return linkCache.Add(city.Id, Roads.NearestNeighbours(city, others));
    }

    private Road? RoadBetween(CitySite a, CitySite b)
    {
        var key = a.Id < b.Id ? (a.Id, b.Id) : (b.Id, a.Id);
        return roadCache.TryGet(key, out Road? road) ? road : roadCache.Add(key, Roads.Build(terrain, a, b));
    }

    public List<CitySite> CitiesNear(double x, double z, double radius)
    {
        var result = new List<CitySite>();
        double reach = radius + (terrain.Grand ? Megacity.LargestRadius : 1200);
        for (long j = CellIndex(z - reach); j <= CellIndex(z + reach); j++)
            for (long i = CellIndex(x - reach); i <= CellIndex(x + reach); i++)
                if (CityAt(i, j) is { } c && Hypot(c.X - x, c.Z - z) <= radius + c.Radius) result.Add(c);
        return result;
    }

    public List<RoadPiece> RoadsNear(double x, double z, double radius)
    {
        var result = new List<RoadPiece>();
        var seen = new HashSet<RoadPiece>();
        foreach (Cell cell in CellsNear(x, z, radius))
            foreach (RoadPiece p in cell.Pieces)
                if (SegmentDistance(x, z, p, out _) <= radius + p.HalfWidth && seen.Add(p)) result.Add(p);
        return result;
    }

    public List<BridgeSpan> BridgesNear(double x, double z, double radius)
    {
        var result = new List<BridgeSpan>();
        foreach (Cell cell in CellsNear(x, z, radius))
            foreach (BridgeSpan b in cell.Bridges)
                if (Hypot(b.X - x, b.Z - z) <= radius + b.HalfSpan + b.HalfWidth && !result.Contains(b)) result.Add(b);
        return result;
    }

    /// <summary>Flattens natural height h under city blocks, roads and the airfield.</summary>
    public double ShapeHeight(double x, double z, double h)
    {
        Cell cell = CellAt(x, z);
        double y = h;
        foreach (CitySite c in cell.Cities)
        {
            double d = Hypot(x - c.X, z - c.Z), blend = Math.Min(CityBlendMax, 150 + 0.6 * Math.Abs(c.GroundY - h));
            if (d >= c.Radius + blend) continue;
            double share = 1 - Smooth01((d - c.Radius) / blend);
            // A river keeps its bed; the street level ends at a quay.
            if (terrain.Grand && terrain.RiverAt(x, z) is var river && river.Distance < river.Half + 34) share *= Smooth01((river.Distance - river.Half - 14) / 20);
            y += (c.GroundY - y) * share;
        }
        foreach (RoadPiece p in cell.Binned[BinOf(x, z)])
        {
            double d = SegmentDistance(x, z, p, out double t);
            if (d >= RoadReach) continue;
            double roadY = p.Ay + (p.By - p.Ay) * t, fill = roadY - h;
            // Under a bridge or viaduct the ground goes back to its natural height.
            double fade = 1 - Smooth01((fill - Roads.BridgeFill) / 4);
            if (fade <= 0) continue;
            double core = p.HalfWidth + RoadShoulder, blend = Math.Min(RoadBlendMax, 25 + 0.8 * Math.Abs(fill));
            if (d < core + blend) y += (roadY - y) * (1 - Smooth01((d - core) / blend)) * fade;
        }
        RunwayRect a = Airfield;
        double dx = Math.Abs(x - a.X) - a.HalfWidth - Airfields.MarginX, dz = Math.Abs(z - a.Z) - a.HalfLength - Airfields.MarginZ;
        if (dx < AirfieldBlendMax && dz < AirfieldBlendMax)
        {
            double d = Hypot(Math.Max(0, dx), Math.Max(0, dz)), blend = Math.Min(AirfieldBlendMax, 150 + Math.Abs(a.Height - h));
            if (d < blend) y += (a.Height - y) * (1 - Smooth01(d / blend));
        }
        return y;
    }

    /// <summary>0..1 pavement: roads, city streets, runway and apron.</summary>
    public double PavedAt(double x, double z)
    {
        double paved = Airfields.PavedAt(Airfield, x, z);
        if (paved >= 1) return 1;
        Cell cell = CellAt(x, z);
        foreach (CitySite c in cell.Cities) paved = Math.Max(paved, terrain.Grand ? Megacity.PavedAt(c, terrain.Seed, x, z) : Cities.PavedAt(c, x, z));
        foreach (RoadPiece p in cell.Binned[BinOf(x, z)])
        {
            if (paved >= 1) break;
            if (p.Bridge) continue;
            double d = SegmentDistance(x, z, p, out _);
            if (d < p.HalfWidth + 1.5) paved = Math.Max(paved, 1 - Smooth01((d - p.HalfWidth) / 1.5));
        }
        return paved;
    }

    private static int BinOf(double x, double z)
    {
        int bi = Math.Min(Bins - 1, (int)((x - Math.Floor(x / MacroCell) * MacroCell) / Bin));
        int bj = Math.Min(Bins - 1, (int)((z - Math.Floor(z / MacroCell) * MacroCell) / Bin));
        return bj * Bins + bi;
    }

    private IEnumerable<Cell> CellsNear(double x, double z, double radius)
    {
        for (long j = CellIndex(z - radius); j <= CellIndex(z + radius); j++)
            for (long i = CellIndex(x - radius); i <= CellIndex(x + radius); i++)
                yield return CellFor(i, j);
    }

    private Cell CellAt(double x, double z)
    {
        long i = CellIndex(x), j = CellIndex(z), key = MacroKey(i, j);
        if (key == lastKey) return lastCell;
        Cell cell = CellFor(i, j);
        lastKey = key;
        return lastCell = cell;
    }

    private Cell CellFor(long i, long j)
    {
        long key = MacroKey(i, j);
        return cellCache.TryGet(key, out Cell cell) ? cell : cellCache.Add(key, BuildCell(i, j));
    }

    private Cell BuildCell(long i, long j)
    {
        double x0 = i * MacroCell, z0 = j * MacroCell;
        var cell = new Cell();
        for (int dj = -1; dj <= 1; dj++)
        {
            for (int di = -1; di <= 1; di++)
            {
                if (CityAt(i + di, j + dj) is not { } c) continue;
                double r = c.Radius + CityBlendMax;
                if (Overlaps(c.X - r, c.X + r, c.Z - r, c.Z + r, x0, z0)) cell.Cities.Add(c);
            }
        }
        cell.Cities.Sort((a, b) => a.Id.CompareTo(b.Id));

        var seen = new HashSet<(long, long)>();
        const double pre = Roads.MaxDetour + RoadReach + 200;
        for (int dj = -LinkCells; dj <= LinkCells; dj++)
        {
            for (int di = -LinkCells; di <= LinkCells; di++)
            {
                if (CityAt(i + di, j + dj) is not { } a) continue;
                foreach (CitySite b in Neighbours(a))
                {
                    if (!seen.Add(a.Id < b.Id ? (a.Id, b.Id) : (b.Id, a.Id))) continue;
                    if (!Overlaps(Math.Min(a.X, b.X) - pre, Math.Max(a.X, b.X) + pre, Math.Min(a.Z, b.Z) - pre, Math.Max(a.Z, b.Z) + pre, x0, z0)) continue;
                    if (RoadBetween(a, b) is not { } road) continue;
                    if (!Overlaps(road.MinX - RoadReach, road.MaxX + RoadReach, road.MinZ - RoadReach, road.MaxZ + RoadReach, x0, z0)) continue;
                    foreach (RoadPiece p in road.Pieces)
                        if (Overlaps(Math.Min(p.Ax, p.Bx) - RoadReach, Math.Max(p.Ax, p.Bx) + RoadReach, Math.Min(p.Az, p.Bz) - RoadReach, Math.Max(p.Az, p.Bz) + RoadReach, x0, z0)) cell.Pieces.Add(p);
                    foreach (BridgeSpan s in road.Bridges)
                    {
                        double r = s.HalfSpan + s.HalfWidth + 20;
                        if (Overlaps(s.X - r, s.X + r, s.Z - r, s.Z + r, x0, z0)) cell.Bridges.Add(s);
                    }
                }
            }
        }
        cell.Pieces.Sort(RoadPiece.Compare);

        var bins = new List<RoadPiece>[Bins * Bins];
        static int Low(double v) => Math.Max(0, (int)Math.Floor(v / Bin));
        static int High(double v) => Math.Min(Bins - 1, (int)Math.Floor(v / Bin));
        foreach (RoadPiece p in cell.Pieces)
        {
            for (int bj = Low(Math.Min(p.Az, p.Bz) - RoadReach - z0); bj <= High(Math.Max(p.Az, p.Bz) + RoadReach - z0); bj++)
                for (int bi = Low(Math.Min(p.Ax, p.Bx) - RoadReach - x0); bi <= High(Math.Max(p.Ax, p.Bx) + RoadReach - x0); bi++)
                    (bins[bj * Bins + bi] ??= new List<RoadPiece>()).Add(p);
        }
        cell.Binned = Array.ConvertAll(bins, b => b?.ToArray() ?? Array.Empty<RoadPiece>());
        return cell;
    }

    /// <summary>Next to the city nearest the origin where the ground allows it.</summary>
    private RunwayRect PickAirfield()
    {
        if (home is not null && Airfields.NearCity(terrain, home, CitiesNear(home.X, home.Z, 6000)) is { } beside) return beside;
        var found = new List<CitySite>();
        for (int ring = 0; ring <= 6 && found.Count == 0; ring++)
        {
            bool any = false;
            for (int j = -ring - 1; j <= ring; j++)
                for (int i = -ring - 1; i <= ring; i++)
                    if (Math.Max(Math.Abs(i + 0.5), Math.Abs(j + 0.5)) == ring + 0.5 && CityAt(i, j) is not null) any = true;
            if (!any) continue;
            // One ring more: a city there can still be nearer.
            for (int j = -ring - 2; j <= ring + 1; j++)
                for (int i = -ring - 2; i <= ring + 1; i++)
                    if (CityAt(i, j) is { } c) found.Add(c);
        }
        foreach (CitySite city in found.OrderBy(c => Hypot(c.X, c.Z)).ThenBy(c => c.Id).Take(3))
            if (Airfields.NearCity(terrain, city, CitiesNear(city.X, city.Z, 6000)) is { } rect) return rect;
        return Airfields.OnSpiral(terrain);
    }
}
