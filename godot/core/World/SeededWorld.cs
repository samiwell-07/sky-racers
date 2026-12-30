using System;
using System.Collections.Generic;
using static SkyRacers.Core.MathUtil;
using T = SkyRacers.Core.SeededTerrain;

namespace SkyRacers.Core;

/// <summary>
/// Endless world from a 32-bit seed (world/gen/SeededWorld.ts): oceans, plains, hills, mountains,
/// river valleys and lakes. Rivers and lakes sit at a smooth water level that meets the sea at the
/// coast; carving the land below that level is what makes water, so water never floats.
/// </summary>
public sealed class SeededWorld : IWorld
{
    private enum Carve { None, River, Lake }

    /// <summary>Everything worked out at one point, shared by the height, water and surface queries.</summary>
    private struct Sample
    {
        public double X, Z, Land, Level, Natural, Base, Mountain, Hilly, Plateau, RiverDist, RiverHalf, ValleyHalf;
        public Carve Carve;
    }

    private sealed class Sampler : ITerrainSampler
    {
        private readonly SeededWorld world;
        public Sampler(SeededWorld world) => this.world = world;
        public uint Seed => world.Spec.Seed;
        public bool Grand => world.Grand;

        public RiverPoint RiverAt(double x, double z)
        {
            ref readonly Sample p = ref world.At(x, z);
            return p.RiverHalf > 0 ? new RiverPoint(p.RiverDist, p.RiverHalf, p.Level) : new RiverPoint(double.PositiveInfinity, 0, p.Level);
        }
        public double BaseHeightAt(double x, double z) => world.At(x, z).Base;

        public double WaterLevelAt(double x, double z)
        {
            ref readonly Sample p = ref world.At(x, z);
            return p.Base < p.Level ? p.Level : double.NegativeInfinity;
        }
    }

    /// <summary>Farther than this from a river, the valley walls are always above the natural terrain.</summary>
    private const double ValleyReach = 2600;
    private const double RiverDepth = 6, FloorAboveWater = 3.5;
    private readonly SimplexNoiseD warpA, warpB, riverA, riverB;
    private readonly SimplexNoise2D continent, region, hills, ridges, plateaus, lakes, forests;
    private readonly ErosionNoise? erosion;
    private Sample last = new() { X = double.NaN, Z = double.NaN };

    /// <param name="seed">Same seed, same world.</param>
    /// <param name="eroded">The Godot version's look: gullies in the mountains, huge cities, tall forests. Off gives exactly the web version's world.</param>
    public SeededWorld(uint seed, bool eroded = false)
    {
        if (eroded) erosion = new ErosionNoise(Rng.SubSeed(seed, 12));
        Spec = WorldSpec.Seeded(seed);
        Config = TerrainConfig.Default with { Seed = seed, WaterLevel = T.SeaLevel };
        Func<double> R(uint salt) => Rng.Mulberry32(Rng.SubSeed(seed, salt));
        warpA = new(R(1));
        warpB = new(R(2));
        riverA = new(R(3));
        riverB = new(R(4));
        continent = new(R(5));
        region = new(R(6));
        hills = new(R(7));
        ridges = new(R(8));
        plateaus = new(R(9));
        lakes = new(R(10));
        forests = new(R(11));
        Settlements = new Settlements(new Sampler(this));
    }

    /// <summary>Set while building coarse far tiles: gullies smaller than this are skipped, or they would turn into spikes.</summary>
    public double SmallestDetail
    {
        get => smallestDetail;
        set
        {
            if (value != smallestDetail) last.X = double.NaN;
            smallestDetail = value;
        }
    }
    private double smallestDetail;

    public WorldSpec Spec { get; }
    public TerrainConfig Config { get; }
    public bool Grand => erosion is not null;
    public Settlements Settlements { get; }
    public RunwayRect Airfield => Settlements.Airfield;
    public SpawnPoint AirSpawn => Settlements.AirSpawn;

    public double HeightAt(double x, double z) => Settlements.ShapeHeight(x, z, At(x, z).Base);

    public double WaterLevelAt(double x, double z)
    {
        ref readonly Sample p = ref At(x, z);
        double level = p.Level;
        if (p.Base >= level) return double.NegativeInfinity;
        return Settlements.ShapeHeight(x, z, p.Base) < level ? level : double.NegativeInfinity;
    }

    public Biome BiomeAt(double x, double z)
    {
        if (WaterLevelAt(x, z) > double.NegativeInfinity)
        {
            Sample w = At(x, z);
            if (w.Carve == Carve.Lake) return Biome.Lake;
            return w.Carve == Carve.River && w.Land > 0 && w.RiverDist < w.RiverHalf + 2 ? Biome.River : Biome.Ocean;
        }
        foreach (CitySite c in Settlements.CitiesNear(x, z, 0)) if (Hypot(x - c.X, z - c.Z) < c.Radius) return Biome.City;
        Sample p = At(x, z);
        if (SandAt(p) > 0.5) return Biome.Beach;
        if (p.Base > T.SnowLine) return Biome.Snow;
        double canyon = Clamp((p.Natural - p.Base) / 250, 0, 1);
        if (canyon > 0.35 || p.RiverDist < p.ValleyHalf + 60) return Biome.Valley;
        if (p.Mountain > 0.45) return Biome.Mountains;
        if (p.Plateau > 0.5) return Biome.Hills;
        if (p.Land > 0.03 && p.Base - p.Level < 500 && forests.Fbm(x, z, 2, 1 / 3000.0) > 0.12) return Biome.Forest;
        return p.Hilly > 0.5 ? Biome.Hills : Biome.Plains;
    }

    public SurfaceSample SurfaceAt(double x, double z) => new(Settlements.PavedAt(x, z), SandAt(At(x, z)));

    public double CanyonFactor(double x, double z)
    {
        ref readonly Sample p = ref At(x, z);
        return Clamp((p.Natural - p.Base) / 250, 0, 1);
    }

    public IReadOnlyList<CitySite> CitiesNear(double x, double z, double radius) => Settlements.CitiesNear(x, z, radius);
    public IReadOnlyList<RoadPiece> RoadsNear(double x, double z, double radius) => Settlements.RoadsNear(x, z, radius);
    public IReadOnlyList<BridgeSite> BridgesNear(double x, double z, double radius) => Settlements.BridgesNear(x, z, radius);

    /// <summary>Beaches, lake shores and gravel river banks.</summary>
    private static double SandAt(in Sample p)
    {
        double shore = (1 - Smoothstep(p.Level + 1, p.Level + 3, p.Base)) * Smoothstep(p.Level - 6, p.Level - 2, p.Base);
        double bank = p.RiverHalf > 0 ? 1 - Smoothstep(p.RiverHalf + 4, p.RiverHalf + 12, p.RiverDist) : 0;
        return Math.Max(shore, bank);
    }

    private static double Massif(double r) => 1.12 * Math.Pow(r, 1.25);

    /// <summary>Smooth minimum with blend width k.</summary>
    private static double Smin(double a, double b, double k)
    {
        if (k <= 0) return Math.Min(a, b);
        double h = Math.Max(k - Math.Abs(a - b), 0) / k;
        return Math.Min(a, b) - h * h * k * 0.25;
    }

    /// <summary>Ground relative to the water across the coast: sea floor, beach, rising land.</summary>
    private static double CoastProfile(double land) =>
        land < 0 ? -3 - 160 * Smoothstep(0, 0.18, -land) : -3 + 9 * Smoothstep(0, 0.05, land) + 40 * Smoothstep(0.03, 0.4, land);

    /// <summary>The terrain at (x, z), remembered for the next query at the same point.</summary>
    private ref readonly Sample At(double x, double z)
    {
        if (last.X == x && last.Z == z) return ref last;

        const double fw = 1 / T.WarpScale, amount = T.WarpAmount;
        double ua = warpA.Noise(x * fw, z * fw);
        double jxx = 1 + amount * fw * warpA.Dx, jxz = amount * fw * warpA.Dz;
        double ub = warpB.Noise(x * fw, z * fw);
        double jzx = amount * fw * warpB.Dx, jzz = 1 + amount * fw * warpB.Dz;
        double wx = x + amount * ua, wz = z + amount * ub;

        double land = continent.Fbm(wx, wz, 3, 1 / T.ContinentScale, 2.2, 0.45) - T.LandThreshold;
        double up = Math.Max(0, land);
        double level = T.SeaLevel + T.InlandRise * up * up / (up + 0.05);
        double landMask = Smoothstep(0, 0.12, land);

        double m = region.Fbm(wx, wz, 2, 1 / T.RegionScale);
        double mountain = Smoothstep(0.08, 0.42, m) * Smoothstep(0.05, 0.22, land);
        double hilly = Smoothstep(-0.3, 0.1, m);
        double hillN = hills.Fbm(wx, wz, 3, 1 / T.HillScale, 2.1, 0.45) * 0.5 + 0.5;
        double natural = level + CoastProfile(land) + landMask * hillN * Lerp(14, 150, hilly);
        if (mountain > 0)
        {
            double r = ridges.Ridged(wx, wz, 3, 1 / T.RidgeScale, 2.1, 0.5);
            if (erosion is null) natural += mountain * (140 + T.MountainHeight * r * r);
            else
            {
                // Broader massifs with straighter flanks than the web version's needles, then gullies.
                double rx = ridges.Ridged(wx + 25, wz, 3, 1 / T.RidgeScale, 2.1, 0.5), rz = ridges.Ridged(wx, wz + 25, 3, 1 / T.RidgeScale, 2.1, 0.5);
                double peak = Massif(r), k = T.MountainHeight * mountain / 25;
                natural += mountain * (110 + T.MountainHeight * peak + erosion.At(x, z, (Massif(rx) - peak) * k, (Massif(rz) - peak) * k, SmallestDetail));
            }
        }
        double plateau = 0, plateauRoom = hilly * (1 - mountain) * landMask;
        if (plateauRoom > 0)
        {
            plateau = Smoothstep(0.25, 0.42, plateaus.Noise(x / 7000, z / 7000)) * plateauRoom;
            if (plateau > 0) natural = Lerp(natural, level + ClassicTerrain.Terrace(natural - level + 110, 50), plateau);
        }

        // Rivers follow the zero line of a warped noise; distance = |R| / |gradient of R|.
        const double fr = 1 / T.RiverScale;
        double ra = riverA.Noise(wx * fr, wz * fr);
        double gwx = riverA.Dx * fr, gwz = riverA.Dz * fr;
        double rb = riverB.Noise(wx * fr * 2.3, wz * fr * 2.3);
        gwx += 0.3 * riverB.Dx * fr * 2.3;
        gwz += 0.3 * riverB.Dz * fr * 2.3;
        double river = ra + 0.3 * rb, riverGx = gwx * jxx + gwz * jzx, riverGz = gwx * jxz + gwz * jzz, riverSteep = Math.Max(Hypot(riverGx, riverGz), 1e-7);
        double riverDist = Math.Abs(river) / riverSteep;

        double ground = natural;
        Carve carve = Carve.None;
        double riverHalf = 18 + 20 * (1 - Smoothstep(0, 0.4, land));
        double valleyHalf = Lerp(190, 90, mountain);
        if (riverDist < ValleyReach)
        {
            double profile;
            if (riverDist < riverHalf)
            {
                double t = riverDist / riverHalf;
                profile = level - 0.3 - RiverDepth * (1 - t * t);
            }
            else
            {
                double w = Math.Max(0, riverDist - valleyHalf);
                double bank = Smoothstep(riverHalf, riverHalf + 12, riverDist);
                profile = level - 0.3 + bank * (FloorAboveWater + 0.3 + (hillN - 0.5) * 2) + w * Lerp(0.22, 1.5, mountain) + w * w * 0.0006;
                if (erosion is not null && w > 0)
                {
                    // The wall climbs away from the river; gullies run down it.
                    double climb = (Lerp(0.22, 1.5, mountain) + w * 0.0012) * Math.Sign(river) / riverSteep;
                    profile += erosion.At(x, z, riverGx * climb, riverGz * climb, SmallestDetail) * Smoothstep(0, 220, w);
                }
            }
            if (profile < ground) carve = Carve.River;
            ground = Smin(ground, profile, Math.Min(40, Math.Max(0, Math.Min(ground, profile) - level) * 2));
        }

        if (landMask > 0 && mountain < 0.6)
        {
            double q = lakes.Noise(x / T.LakeScale, z / T.LakeScale);
            double bottom = level - 9 + Math.Max(0, 0.64 - q) * 320 + mountain * 3000 + (1 - landMask) * 400;
            double lake = Math.Max(level - 14, bottom);
            if (lake < ground + 40)
            {
                if (lake < ground) carve = Carve.Lake;
                ground = Smin(ground, lake, Math.Min(40, Math.Max(0, Math.Min(ground, lake) - level) * 2));
            }
        }

        last = new Sample
        {
            X = x,
            Z = z,
            Land = land,
            Level = level,
            Natural = natural,
            Base = ground,
            Mountain = mountain,
            Hilly = hilly,
            Plateau = plateau,
            RiverDist = riverDist,
            RiverHalf = riverDist < ValleyReach ? riverHalf : 0,
            ValleyHalf = valleyHalf,
            Carve = carve,
        };
        return ref last;
    }
}
