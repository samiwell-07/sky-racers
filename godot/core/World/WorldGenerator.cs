using System;
using System.Collections.Generic;

namespace SkyRacers.Core;

/// <summary>Which world to play. Everything about a world follows from this alone.</summary>
public readonly record struct WorldSpec(bool IsClassic, uint Seed)
{
    public static readonly WorldSpec Classic = new(true, 0);
    public static WorldSpec Seeded(uint seed) => new(false, seed);

    /// <summary>'classic' or 's&lt;seed&gt;': used in course ids, records and lobby settings.</summary>
    public string Key => IsClassic ? "classic" : $"s{Seed}";

    public static WorldSpec? Parse(string key)
    {
        if (key == "classic") return Classic;
        if (key.Length is < 2 or > 11 || key[0] != 's') return null;
        for (int i = 1; i < key.Length; i++) if (key[i] is < '0' or > '9') return null;
        return uint.TryParse(key.AsSpan(1), out uint seed) ? Seeded(seed) : null;
    }
}

public enum Biome { Ocean, Beach, Plains, Hills, Forest, Valley, Mountains, Snow, River, Lake, City }

/// <summary>Asphalt and sand amounts at a point, each 0..1.</summary>
public readonly record struct SurfaceSample(double Paved, double Sand);

/// <summary>A runway along the Z axis; takeoff toward -Z.</summary>
public sealed record RunwayRect(double X, double Z, double HalfWidth, double HalfLength, double Height);

/// <summary>Heading is a rotation about +Y; 0 flies toward -Z.</summary>
public sealed record SpawnPoint(double X, double Z, double Heading);

public sealed record CitySite(long Id, double X, double Z, double Radius, double Heading, double GroundY, double MaxBuildingHeight);

/// <summary>A bridge a jet can fly under. DeckY is the underside of the deck.</summary>
public class BridgeSite
{
    public double X, Z, Heading, HalfSpan, BottomY, DeckY, OpenHalfWidth;
}

/// <summary>
/// A world. All methods depend only on the spec. Instances keep the last sample in memory, so each
/// thread needs its own: get them from <see cref="Worlds.Get"/>.
/// </summary>
public interface IWorld
{
    WorldSpec Spec { get; }
    TerrainConfig Config { get; }
    /// <summary>The Godot version's huge cities and tall forests, instead of exactly the web version's.</summary>
    bool Grand => false;
    /// <summary>Final ground height: what is drawn and collided with.</summary>
    double HeightAt(double x, double z);
    /// <summary>Water surface height, or -Infinity where there is no water.</summary>
    double WaterLevelAt(double x, double z);
    Biome BiomeAt(double x, double z);
    SurfaceSample SurfaceAt(double x, double z);
    /// <summary>0..1: how enclosed the spot is (drives low-level turbulence).</summary>
    double CanyonFactor(double x, double z);
    RunwayRect Airfield { get; }
    SpawnPoint AirSpawn { get; }
    IReadOnlyList<CitySite> CitiesNear(double x, double z, double radius);
    IReadOnlyList<RoadPiece> RoadsNear(double x, double z, double radius);
    IReadOnlyList<BridgeSite> BridgesNear(double x, double z, double radius);
}

/// <summary>The nearest river from some point: distance to its middle, half its width, its water level.</summary>
public readonly record struct RiverPoint(double Distance, double Half, double Level);

/// <summary>Natural terrain, before roads and cities reshape it.</summary>
public interface ITerrainSampler
{
    uint Seed { get; }
    /// <summary>The Godot version's cities, instead of exactly the web version's.</summary>
    bool Grand => false;
    RiverPoint RiverAt(double x, double z) => new(double.PositiveInfinity, 0, 0);
    double BaseHeightAt(double x, double z);
    double WaterLevelAt(double x, double z);
}

public static class Worlds
{
    private const int MaxCached = 4;
    [ThreadStatic] private static List<IWorld>? cache;

    /// <summary>This thread's instance of a world; the least recently used one is dropped.</summary>
    public static IWorld Get(WorldSpec spec)
    {
        cache ??= new List<IWorld>();
        int i = cache.FindIndex(w => w.Spec == spec);
        IWorld world = i >= 0 ? cache[i] : spec.IsClassic ? new ClassicWorld() : new SeededWorld(spec.Seed);
        if (i >= 0) cache.RemoveAt(i);
        else if (cache.Count >= MaxCached) cache.RemoveAt(0);
        cache.Add(world);
        return world;
    }
}
