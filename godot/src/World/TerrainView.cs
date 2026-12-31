using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Background threads that build pieces of the world, nearest first. Every thread has its own copy
/// of the world, because worlds remember their last sample.
/// </summary>
public sealed class WorldBuilder : IDisposable
{
    private readonly WorldSpec spec;
    private readonly PriorityQueue<Action<IWorld, PropPlacement>, double> jobs = new();
    private readonly SemaphoreSlim waiting = new(0);
    private readonly Thread[] threads;
    private volatile bool stopped;
    public static readonly Dictionary<string, (int, long)> Asked = new();

    public WorldBuilder(WorldSpec spec, int count)
    {
        this.spec = spec;
        threads = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            threads[i] = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = $"world-{i}" };
            threads[i].Start();
        }
    }

    public int Pending
    {
        get { lock (jobs) return jobs.Count; }
    }

    public void Add(double priority, Action<IWorld, PropPlacement> job)
    {
        lock (jobs) jobs.Enqueue(job, priority);
        waiting.Release();
    }

    private void Run()
    {
        IWorld world = GameWorlds.Create(spec);
        var props = new PropPlacement(world);
        while (true)
        {
            waiting.Wait();
            if (stopped) return;
            Action<IWorld, PropPlacement>? job;
            lock (jobs) if (!jobs.TryDequeue(out job, out _)) continue;
            try
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                job(world, props);
                string name = job.Method.DeclaringType?.DeclaringType?.Name + "." + job.Method.Name;
                lock (Asked) Asked[name] = (Asked.GetValueOrDefault(name).Item1 + 1, Asked.GetValueOrDefault(name).Item2 + GC.GetAllocatedBytesForCurrentThread() - before);
            }
            catch (Exception e)
            {
                GD.PushError($"World builder: {e}");
            }
        }
    }

    public void Dispose()
    {
        stopped = true;
        waiting.Release(threads.Length);
    }
}

/// <summary>The worlds as this game builds them: like the web version's, but with eroded mountains, huge cities and tall forests.</summary>
public static class GameWorlds
{
    public static IWorld Create(WorldSpec spec) => spec.IsClassic ? new ClassicWorld { Grand = true } : new SeededWorld(spec.Seed, eroded: true);
}

/// <summary>
/// Draws the ground and water around the camera as a tree of square tiles: small and detailed
/// nearby, large and coarse far away. A tile is replaced only when its successors are ready, so
/// there are never holes.
/// </summary>
public sealed partial class TerrainView : Node3D
{
    private const int CoarsestLevel = 6;
    private const double UploadBudgetMs = 2.5;

    private sealed class Tile
    {
        public bool Requested, Ready;
        public MeshInstance3D? Ground, Water;
        public ulong LastUsed;
    }

    private readonly Dictionary<TileKey, Tile> tiles = new();
    private readonly ConcurrentQueue<TileData> finished = new();
    private readonly WorldBuilder builder;
    private readonly Horizon horizon;
    private readonly Material groundMaterial, waterMaterial, farMaterial;
    private readonly List<TileKey> stale = new();
    private HashSet<Tile> shown = new(), shownBefore = new();
    private ulong frame;

    public TerrainView(WorldBuilder builder, Horizon horizon, Material ground, Material water, Material far)
    {
        this.builder = builder;
        this.horizon = horizon;
        groundMaterial = ground;
        waterMaterial = water;
        farMaterial = far;
        Name = "Terrain";
    }

    /// <summary>How far the ground is drawn near sea level.</summary>
    public double BaseDistance { get; set; } = 24000;
    /// <summary>How far it is drawn now: from high up you see much farther.</summary>
    public double ViewDistance { get; private set; } = 24000;
    public const double FarthestView = 125000;
    /// <summary>A tile splits when it is nearer than its width times this.</summary>
    public double Detail { get; set; } = 1.15;
    public int DrawnTiles => shown.Count;
    /// <summary>True once everything around the camera is drawn at its final detail.</summary>
    public bool Complete { get; private set; }

    public void Refresh(Vector3 eye)
    {
        frame++;
        ulong start = Time.GetTicksUsec();
        while (Time.GetTicksUsec() - start < UploadBudgetMs * 1000 && finished.TryDequeue(out TileData? data)) Upload(data);

        ViewDistance = Math.Min(FarthestView, BaseDistance + Math.Max(0, eye.Y - 400) * 8.5);
        (shown, shownBefore) = (shownBefore, shown);
        shown.Clear();
        Complete = true;
        double size = 1000.0 * (1 << CoarsestLevel);
        int cx = (int)Math.Floor(eye.X / size), cz = (int)Math.Floor(eye.Z / size), reach = (int)Math.Ceiling(ViewDistance / size);
        for (int z = cz - reach; z <= cz + reach; z++)
            for (int x = cx - reach; x <= cx + reach; x++)
                Visit(new TileKey(CoarsestLevel, x, z), eye);
        foreach (Tile t in shownBefore) if (!shown.Contains(t)) SetVisible(t, false);
        foreach (Tile t in shown) if (!shownBefore.Contains(t)) SetVisible(t, true);

        if (frame % 30 != 0) return;
        stale.Clear();
        foreach (var (key, tile) in tiles) if (tile.Ready && frame - tile.LastUsed > 240) stale.Add(key);
        foreach (TileKey key in stale)
        {
            foreach (MeshInstance3D? part in new[] { tiles[key].Ground, tiles[key].Water })
            {
                if (part is null) continue;
                horizon.Remove(part);
                part.QueueFree();
            }
            tiles.Remove(key);
        }
    }

    private bool Wanted(TileKey key, Vector3 eye) => key.Distance(eye.X, eye.Z) < ViewDistance;
    private bool Splits(TileKey key, Vector3 eye) => key.Level > 0 && key.Distance(eye.X, eye.Z) < key.Size * Detail;

    /// <summary>Shows the tile or its children; returns false if part of the area has nothing to show yet.</summary>
    private bool Visit(TileKey key, Vector3 eye)
    {
        if (!Wanted(key, eye)) return true;
        bool splits = Splits(key, eye);
        if (splits)
        {
            bool ready = true;
            for (int k = 0; k < 4; k++) ready &= CanShow(key.Child(k), eye);
            Tile? own = tiles.GetValueOrDefault(key);
            if (ready || own is not { Ready: true })
            {
                bool all = true;
                for (int k = 0; k < 4; k++) all &= Visit(key.Child(k), eye);
                return all;
            }
        }
        Tile tile = Request(key, eye);
        if (tile.Ready) shown.Add(tile);
        if (splits || !tile.Ready) Complete = false;
        return tile.Ready;
    }

    private bool CanShow(TileKey key, Vector3 eye)
    {
        if (!Wanted(key, eye)) return true;
        if (Splits(key, eye))
        {
            bool ready = true;
            for (int k = 0; k < 4; k++) ready &= CanShow(key.Child(k), eye);
            return ready;
        }
        return Request(key, eye).Ready;
    }

    private Tile Request(TileKey key, Vector3 eye)
    {
        if (!tiles.TryGetValue(key, out Tile? tile)) tiles[key] = tile = new Tile();
        tile.LastUsed = frame;
        if (tile.Requested) return tile;
        tile.Requested = true;
        builder.Add(key.Distance(eye.X, eye.Z) + key.Size * 0.1, (world, placement) => finished.Enqueue(TileData.Build(world, placement, key)));
        return tile;
    }

    private static void SetVisible(Tile tile, bool visible)
    {
        if (tile.Ground is not null) tile.Ground.Visible = visible;
        if (tile.Water is not null) tile.Water.Visible = visible;
    }

    private void Upload(TileData data)
    {
        if (!tiles.TryGetValue(data.Key, out Tile? tile)) return;
        tile.Ground = Instance(data.Key, data.Ground, data.GroundBox, data.Key.Level >= TileData.FarLevel ? farMaterial : groundMaterial);
        tile.Water = Instance(data.Key, data.Water, data.WaterBox, waterMaterial);
        tile.Ready = true;
        tile.LastUsed = frame;
    }

    private MeshInstance3D? Instance(TileKey key, Godot.Collections.Array? arrays, Aabb box, Material material)
    {
        if (arrays is null) return null;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        mesh.CustomAabb = box;
        var node = new MeshInstance3D
        {
            Mesh = mesh,
            Position = new Vector3((float)(key.X * key.Size), 0, (float)(key.Z * key.Size)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(node);
        horizon.Add(node, new Aabb(node.Position + box.Position, box.Size));
        return node;
    }
}
