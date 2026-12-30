using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyRacers.Core;

/// <summary>The original hand-made canyon (world/gen/ClassicWorld.ts).</summary>
public sealed class ClassicWorld : IWorld
{
    private readonly Func<double, double, double> height;
    private BridgeSite[]? arches;

    /// <param name="config">Terrain settings (default: the real canyon).</param>
    /// <param name="heightFn">Replaces the ground in tests; water, airfield and props stay classic.</param>
    public ClassicWorld(TerrainConfig? config = null, Func<double, double, double>? heightFn = null)
    {
        Config = config ?? TerrainConfig.Default;
        height = heightFn ?? new ClassicTerrain(Config).HeightAt;
        Airfield = ClassicTerrain.RunwayRectOf(RunwayConfig.Default);
        AirSpawn = new SpawnPoint(Airfield.X, SpawnConfig.Z, 0);
    }

    public WorldSpec Spec => WorldSpec.Classic;
    public bool Grand { get; init; }
    public TerrainConfig Config { get; }
    public RunwayRect Airfield { get; }
    public SpawnPoint AirSpawn { get; }
    public double HeightAt(double x, double z) => height(x, z);

    public double WaterLevelAt(double x, double z) =>
        Math.Abs(x - ClassicTerrain.ValleyCenterX(z)) < Config.RiverHalfWidth + 12 && ClassicTerrain.DistanceToRunway(x, z, Airfield, 25) > 40
            ? Config.WaterLevel
            : double.NegativeInfinity;

    public Biome BiomeAt(double x, double z)
    {
        if (WaterLevelAt(x, z) > double.NegativeInfinity) return Biome.River;
        if (Math.Abs(x - ClassicTerrain.ValleyCenterX(z)) < Config.ValleyHalfWidth + Config.ValleyWallWidth) return Biome.Valley;
        double h = HeightAt(x, z);
        return h > 700 ? Biome.Snow : h > 320 ? Biome.Mountains : h < 60 ? Biome.Plains : Biome.Hills;
    }

    public SurfaceSample SurfaceAt(double x, double z) => default;
    public double CanyonFactor(double x, double z) => 1 - MathUtil.Smoothstep(150, 400, Math.Abs(x - ClassicTerrain.ValleyCenterX(z)));
    public IReadOnlyList<CitySite> CitiesNear(double x, double z, double radius) => Array.Empty<CitySite>();
    public IReadOnlyList<RoadPiece> RoadsNear(double x, double z, double radius) => Array.Empty<RoadPiece>();

    /// <summary>The stone arches across the canyon.</summary>
    public IReadOnlyList<BridgeSite> BridgesNear(double x, double z, double radius)
    {
        arches ??= Landmarks.ArchZ.Select(az =>
        {
            double ax = ClassicTerrain.ValleyCenterX(az), floor = HeightAt(ax, az);
            var (dx, dz) = ClassicTerrain.ValleyDirection(az);
            return new BridgeSite { X = ax, Z = az, Heading = Math.Atan2(-dx, -dz), HalfSpan = 300, BottomY = floor - 6, DeckY = floor + 84, OpenHalfWidth = 80 };
        }).ToArray();
        return arches.Where(b => MathUtil.Hypot(b.X - x, b.Z - z) <= radius + b.HalfSpan).ToList();
    }
}
