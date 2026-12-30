using System;
using System.Collections.Generic;

namespace SkyRacers.Core;

/// <summary>A straight piece of road, about 40 m long, with its surface height at both ends.</summary>
public sealed class RoadPiece
{
    public double Ax, Az, Bx, Bz, Ay, By, HalfWidth;
    /// <summary>On a bridge or viaduct: the ground under it stays natural.</summary>
    public bool Bridge;
    /// <summary>The road's two cities (A &lt; B) and the position along it: the order pieces shape the ground in.</summary>
    public long RoadA, RoadB;
    public int Index;

    public static int Compare(RoadPiece a, RoadPiece b)
    {
        int c = a.RoadA.CompareTo(b.RoadA);
        if (c == 0) c = a.RoadB.CompareTo(b.RoadB);
        return c != 0 ? c : a.Index.CompareTo(b.Index);
    }
}

/// <summary>A square bridge pier, from its footing up to the underside of the deck.</summary>
public sealed record Pier(double X, double Z, double BottomY, double TopY);

/// <summary>A road bridge or viaduct with its deck pieces and piers.</summary>
public sealed class BridgeSpan : BridgeSite
{
    public string Key = "";
    /// <summary>Half width of the road; the deck is 1 m wider on each side.</summary>
    public double HalfWidth;
    public IReadOnlyList<RoadPiece> Pieces = Array.Empty<RoadPiece>();
    public IReadOnlyList<Pier> Piers = Array.Empty<Pier>();
}

public sealed class Road
{
    public List<RoadPiece> Pieces = new();
    public List<BridgeSpan> Bridges = new();
    public double MinX = double.PositiveInfinity, MaxX = double.NegativeInfinity, MinZ = double.PositiveInfinity, MaxZ = double.NegativeInfinity;
}

/// <summary>Shared sizes and helpers of roads and cities (settlements/types.ts).</summary>
public static class SettlementMath
{
    /// <summary>Size of the macro grid: about one city candidate per cell.</summary>
    public const double MacroCell = 7000;
    public const double RoadHalfWidth = 7, DeckThickness = 2.5, ParapetHeight = 1.2, BridgeClearance = 35, PierHalf = 2.5;
    public const double StreetPitch = 110, StreetHalfWidth = 9;

    /// <summary>Id of macro cell (i, j) and of its city.</summary>
    public static long MacroKey(long i, long j) => (i + 32768) * 65536 + (j + 32768);
    public static (long I, long J) CellOf(long id) => (id / 65536 - 32768, id % 65536 - 32768);

    public static uint Hash3(uint seed, int a, int b)
    {
        unchecked
        {
            uint h = (seed ^ 0x2c1b3c6d) * 0x85ebca6b;
            h = (h ^ ((uint)a * 0x27d4eb2d)) * 0xc2b2ae35;
            h = (h ^ ((uint)b * 0x165667b1)) * 0x9e3779b1;
            h ^= h >> 15;
            h *= 0x85ebca6b;
            return h ^ (h >> 13);
        }
    }

    public static double Smooth01(double t)
    {
        double c = t < 0 ? 0 : t > 1 ? 1 : t;
        return c * c * (3 - 2 * c);
    }

    /// <summary>Distance from (x, z) to segment a-b; t is the nearest point's position along it (0..1).</summary>
    public static double SegmentDistance(double x, double z, RoadPiece p, out double t)
    {
        double sx = p.Bx - p.Ax, sz = p.Bz - p.Az, l2 = sx * sx + sz * sz;
        t = l2 > 0 ? ((x - p.Ax) * sx + (z - p.Az) * sz) / l2 : 0;
        t = t < 0 ? 0 : t > 1 ? 1 : t;
        double dx = p.Ax + sx * t - x, dz = p.Az + sz * t - z;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}

/// <summary>Dictionary with a size limit: the oldest entry goes first (values can be recomputed).</summary>
internal sealed class BoundedCache<TKey, TValue> where TKey : notnull
{
    private readonly Dictionary<TKey, TValue> map = new();
    private readonly Queue<TKey> order = new();
    private readonly int max;

    public BoundedCache(int max) => this.max = max;
    public bool TryGet(TKey key, out TValue value) => map.TryGetValue(key, out value!);

    public TValue Add(TKey key, TValue value)
    {
        if (map.Count >= max) map.Remove(order.Dequeue());
        if (map.TryAdd(key, value)) order.Enqueue(key);
        return value;
    }
}
