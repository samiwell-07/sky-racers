namespace SkyRacers.Core;

/// <summary>Terrain settings of a world (config/worldConfig.ts). Lengths in meters.</summary>
public sealed record TerrainConfig
{
    public uint Seed { get; init; } = 1337;
    public double ChunkSize { get; init; } = 1000;
    /// <summary>Cells per chunk side at full detail; each LOD halves it.</summary>
    public int ChunkSegments { get; init; } = 64;
    public double[] LodDistances { get; init; } = { 1600, 3600, 7500 };
    public double BaseHeight { get; init; } = 30;
    public double HillHeight { get; init; } = 90;
    public double MountainHeight { get; init; } = 220;
    public double ValleyFloorHeight { get; init; } = 20;
    public double ValleyHalfWidth { get; init; } = 90;
    public double ValleyWallWidth { get; init; } = 170;
    public double ValleyRimBoost { get; init; } = 140;
    public double RiverHalfWidth { get; init; } = 22;
    public double RiverDepth { get; init; } = 7;
    public double WaterLevel { get; init; } = 17;
    public double DetailTextureScale { get; init; } = 24;

    public static readonly TerrainConfig Default = new();
}

/// <summary>The Classic Canyon's runway: centered at Z, lined up with the canyon at AlignZ.</summary>
public sealed record RunwayConfig(double Z, double AlignZ, double Length, double Width, double Height, double Blend)
{
    public static readonly RunwayConfig Default = new(4500, 2600, 1800, 50, 24, 260);
}

public static class GateConfig
{
    public const double JetSpan = 13.2, JetHeight = 4.6;
    public const double WidthToSpan = 5, HeightToJetHeight = 12, Frame = 0.9, GroundClearance = 3;
}

public static class Landmarks
{
    public static readonly double[] ArchZ = { 1250, -1450, -4300 };
    public static readonly double[] PowerLineZ = { 2150, -350, -2700 };
}

public static class SpawnConfig
{
    public const double Z = 3150, HeightAboveGround = 140, Speed = 150, Throttle = 0.55, RespawnDelay = 2.5;
}

/// <summary>Sea level and feature sizes of seeded worlds.</summary>
public static class SeededTerrain
{
    public const double SeaLevel = 0, ContinentScale = 26000, LandThreshold = -0.17, InlandRise = 80, RegionScale = 18000;
    public const double HillScale = 2600, RidgeScale = 4200, MountainHeight = 1000, RiverScale = 16000, LakeScale = 5200;
    public const double WarpScale = 9000, WarpAmount = 1400, SnowLine = 700;
}
