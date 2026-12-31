using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// The high buildings of every city within sight. Unlike other props they are drawn all the way to
/// the horizon, in squares of 1.6 km, so a skyline rises out of the haze long before you reach it.
/// </summary>
public sealed partial class SkylineView : Node3D
{
    private const int Cells = 4;
    private const double Size = PropCell.Size * Cells, Reach = 16000;

    private readonly WorldBuilder builder;
    private readonly IWorld world;
    private readonly Horizon horizon;
    private readonly Material[] materials;
    private readonly ArrayMesh[] meshes;
    private readonly Dictionary<(int, int), Node3D?> chunks = new();
    private readonly ConcurrentQueue<((int, int) Key, float[]?[] Buffers, float Low, float High)> finished = new();
    private double centerX = double.NaN, centerZ;

    /// <param name="materials">For box, round and tapered buildings.</param>
    public SkylineView(WorldBuilder builder, IWorld world, Horizon horizon, Material[] materials, ArrayMesh[] meshes)
    {
        (this.builder, this.world, this.horizon, this.materials, this.meshes) = (builder, world, horizon, materials, meshes);
        Name = "Skyline";
    }

    public bool Complete => finished.IsEmpty;

    public void Refresh(Vector3 eye)
    {
        if (finished.TryDequeue(out var done)) Upload(done.Key, done.Buffers, done.Low, done.High);
        if (Math.Abs(eye.X - centerX) < 300 && Math.Abs(eye.Z - centerZ) < 300) return;
        (centerX, centerZ) = (eye.X, eye.Z);
        var wanted = new HashSet<(int, int)>();
        foreach (CitySite c in world.CitiesNear(eye.X, eye.Z, Reach))
        {
            for (int j = Index(c.Z - c.Radius); j <= Index(c.Z + c.Radius); j++)
            {
                for (int i = Index(c.X - c.Radius); i <= Index(c.X + c.Radius); i++)
                {
                    double d = MathUtil.Hypot((i + 0.5) * Size - eye.X, (j + 0.5) * Size - eye.Z);
                    if (d > Reach || !wanted.Add((i, j)) || !chunks.TryAdd((i, j), null)) continue;
                    var key = (i, j);
                    builder.Add(d * 0.35 + 400, (_, placement) => Make(key, placement));
                }
            }
        }
        foreach (var (key, node) in chunks.ToList())
        {
            if (wanted.Contains(key) || MathUtil.Hypot((key.Item1 + 0.5) * Size - eye.X, (key.Item2 + 0.5) * Size - eye.Z) < Reach + 1000) continue;
            if (node is not null)
            {
                horizon.Remove(node);
                node.QueueFree();
            }
            chunks.Remove(key);
        }
    }

    private static int Index(double v) => (int)Math.Floor(v / Size);

    private void Make((int X, int Z) key, PropPlacement placement)
    {
        var lists = new[] { new List<float>(), new List<float>(), new List<float>() };
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        for (int j = 0; j < Cells; j++)
        {
            for (int i = 0; i < Cells; i++)
            {
                foreach (Building b in placement.Skyline(key.X * Cells + i, key.Z * Cells + j))
                {
                    CellData.Put(lists[(int)b.Shape], b, key.X * Size, key.Z * Size);
                    low = Math.Min(low, b.Y);
                    high = Math.Max(high, b.Y + b.WallHeight);
                }
            }
        }
        finished.Enqueue((key, lists.Select(l => l.Count > 0 ? l.ToArray() : null).ToArray(), (float)low, (float)high));
    }

    private void Upload((int X, int Z) key, float[]?[] buffers, float low, float high)
    {
        if (!chunks.TryGetValue(key, out Node3D? old) || old is not null) return;
        var node = new Node3D { Position = new Vector3((float)(key.X * Size), 0, (float)(key.Z * Size)) };
        var box = new Aabb(new Vector3(-50, low, -50), new Vector3((float)Size + 100, Math.Max(1, high - low), (float)Size + 100));
        for (int k = 0; k < buffers.Length; k++)
        {
            if (buffers[k] is not { } buffer) continue;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = meshes[k], InstanceCount = buffer.Length / 16 };
            mm.Buffer = buffer;
            node.AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = materials[k], CustomAabb = box, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        AddChild(node);
        horizon.Add(node, new Aabb(node.Position + box.Position, box.Size));
        chunks[key] = node;
    }
}
