using System;
using System.Collections.Generic;

namespace SkyRacers.Core;

/// <summary>
/// A world's ground on a regular grid. GetHeightAt() uses the same triangles as the full-detail
/// terrain, so collision matches what is drawn.
/// </summary>
public sealed class HeightField
{
    private readonly Dictionary<long, double> cache = new();
    private readonly Func<double, double, double> height;

    public HeightField(IWorld world)
    {
        World = world;
        height = world.HeightAt;
        CellSize = world.Config.ChunkSize / world.Config.ChunkSegments;
    }

    /// <summary>The Classic Canyon with its ground replaced (tests).</summary>
    public HeightField(TerrainConfig config, Func<double, double, double> heightFn) : this(new ClassicWorld(config, heightFn)) { }

    public double CellSize { get; }
    public IWorld World { get; }
    public TerrainConfig Config => World.Config;
    public RunwayRect Runway => World.Airfield;

    /// <summary>Height at grid vertex (i, j) = world (i * CellSize, j * CellSize).</summary>
    public double HeightAtVertex(long i, long j)
    {
        long key = (i << 32) ^ (j & 0xffffffffL);
        if (cache.TryGetValue(key, out double h)) return h;
        if (cache.Count > 200000) cache.Clear();
        return cache[key] = height(i * CellSize, j * CellSize);
    }

    public double GetHeightAt(double x, double z)
    {
        double gx = x / CellSize, gz = z / CellSize;
        long i = (long)Math.Floor(gx), j = (long)Math.Floor(gz);
        double fx = gx - i, fz = gz - j;
        double h10 = HeightAtVertex(i + 1, j), h01 = HeightAtVertex(i, j + 1);
        // Triangles split along (i+1, j) -> (i, j+1), like the terrain mesh.
        if (fx + fz <= 1)
        {
            double h00 = HeightAtVertex(i, j);
            return h00 + (h10 - h00) * fx + (h01 - h00) * fz;
        }
        double h11 = HeightAtVertex(i + 1, j + 1);
        return h11 + (h01 - h11) * (1 - fx) + (h10 - h11) * (1 - fz);
    }

    public double WaterLevelAt(double x, double z) => World.WaterLevelAt(x, z);
    public bool IsWater(double x, double z) => World.WaterLevelAt(x, z) > double.NegativeInfinity;

    /// <summary>Ground, or the water surface where it is higher.</summary>
    public double GetSurfaceHeight(double x, double z) => Math.Max(GetHeightAt(x, z), World.WaterLevelAt(x, z));
}
