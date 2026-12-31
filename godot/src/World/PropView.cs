using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Draws trees, rocks, buildings, bridges, arches and power lines around the camera. Everything far
/// away is merged into pieces 1.6 km wide, a handful of draws each. The cells right around the camera
/// are drawn on their own, with full detail; the merged pieces leave those cells out in their shaders.
/// </summary>
public sealed partial class PropView : Node3D
{
    private const double UploadBudgetMs = 1.5, NearReach = 620, PrepareReach = NearReach + 260, ChunkSize = PropCell.Size * CellData.ChunkCells;
    private const float ShadowReach = 1000;
    private static readonly double[] DetailLimits = { 95, 300 };

    /// <summary>A cell close enough for full detail. Made ahead of time, shown when it is time.</summary>
    private sealed class NearCell
    {
        public CellData Data = null!;
        public Node3D Node = null!;
        public readonly List<(MultiMesh Mesh, int Kind, int Quarter)> Parts = new();
        public readonly int[] Detail = { -1, -1, -1, -1 };
        public MultiMesh? Rocks;
    }

    private sealed class Chunk
    {
        public readonly CellData?[] Cells = new CellData?[CellData.ChunkCells * CellData.ChunkCells];
        public int Missing = CellData.ChunkCells * CellData.ChunkCells;
        public MergedCells Merged = null!;
        public Node3D? Node;
    }

    private readonly WorldBuilder builder;
    private readonly PropField field;
    private readonly IWorld world;
    private readonly Horizon horizon;
    /// <summary>Trees and rocks in three levels of detail.</summary>
    private readonly ArrayMesh[] conifers, broadleaves, rocks;
    private readonly ArrayMesh[] farMeshes;
    private readonly Material[] farMaterials;
    private readonly Material leaves, rockMaterial, structureMaterial, canopyMaterial;
    private readonly ShaderMaterial shadowMaterial;
    private readonly ArrayMesh shadowMesh;
    private readonly List<ShaderMaterial> moving = new(), fading = new(), leavingOut = new();
    private readonly Dictionary<(int, int), Chunk> chunks = new();
    private readonly Dictionary<(int, int), NearCell> near = new();
    private readonly ConcurrentQueue<((int, int) Key, Chunk Chunk)> finished = new();
    private readonly Dictionary<object, Node3D> structures = new();
    private readonly List<Vec3> pilots = new();
    private double centerX = double.NaN, centerZ, viewDistance = 4400;
    private bool shadowsVisible = true;

    public PropView(WorldBuilder builder, IWorld world, PropField field, AirView air, Horizon horizon, Texture photos)
    {
        this.builder = builder;
        this.world = world;
        this.field = field;
        this.horizon = horizon;
        Name = "Props";
        conifers = Enumerable.Range(0, 4).Select(PropMeshes.Conifer).ToArray();
        broadleaves = Enumerable.Range(0, 4).Select(PropMeshes.Broadleaf).ToArray();
        rocks = Enumerable.Range(0, 3).Select(PropMeshes.Rock).ToArray();
        ArrayMesh box = PropMeshes.Walls();
        ShaderMaterial Material(string name)
        {
            var m = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{name}.gdshader") };
            m.SetShaderParameter("noise_map", Noise.Texture);
            return air.Register(m);
        }
        ShaderMaterial Tower(int form)
        {
            ShaderMaterial m = Material("building");
            m.SetShaderParameter("form", form);
            moving.Add(m);
            return m;
        }
        ShaderMaterial Leaves(bool far)
        {
            ShaderMaterial m = Material(far ? "leaves_far" : "leaves");
            moving.Add(m);
            fading.Add(m);
            if (far) leavingOut.Add(m);
            return m;
        }
        ShaderMaterial Rock(bool far)
        {
            ShaderMaterial m = Material("solid");
            m.SetShaderParameter("ground_color", photos);
            m.SetShaderParameter("photo_layer", 2);
            if (far) leavingOut.Add(m);
            return m;
        }
        ShaderMaterial roof = Material("solid"), house = Material("building"), concrete = Material("solid"), canopy = Material("canopy"), leavesFar = Leaves(true);
        leaves = Leaves(false);
        rockMaterial = Rock(false);
        fading.Add(canopy);
        canopy.SetShaderParameter("crown_map", Noise.Crowns);
        concrete.SetShaderParameter("ground_color", photos);
        concrete.SetShaderParameter("photo_layer", 6);
        concrete.SetShaderParameter("photo_strength", 0.6f);
        roof.SetShaderParameter("photo_strength", 0f);
        house.SetShaderParameter("house", true);
        ShaderMaterial tower = Tower(0);
        // In the order of CellData's far kinds.
        farMeshes = new[] { conifers[3], broadleaves[3], rocks[2], box, PropMeshes.Roof(), box };
        farMaterials = new Godot.Material[] { leavesFar, leavesFar, Rock(true), house, roof, tower };
        structureMaterial = concrete;
        canopyMaterial = canopy;
        shadowMaterial = Material("shadow");
        shadowMaterial.RenderPriority = -90;
        shadowMaterial.SetShaderParameter("reach", ShadowReach);
        var q = new MeshWriter();
        foreach (var (u, v) in new[] { (0f, -1f), (1f, -1f), (1f, 1f), (0f, -1f), (1f, 1f), (0f, 1f) }) q.Add(new Vector3(u, 0, v), Vector3.Up, Colors.White);
        shadowMesh = q.Build();
        AddChild(Skyline = new SkylineView(builder, world, horizon, new Godot.Material[] { tower, Tower(1), Tower(2) }, new[] { box, PropMeshes.RoundTower(), PropMeshes.Walls((float)Building.TaperTop) }));
        ViewDistance = viewDistance;
    }

    /// <summary>Another material that needs to know where the last trees are, or what time it is.</summary>
    public void Tell(ShaderMaterial m)
    {
        moving.Add(m);
        fading.Add(m);
        m.SetShaderParameter("view_distance", (float)viewDistance);
    }

    public SkylineView Skyline { get; }

    /// <summary>For measuring what the soft shadows cost.</summary>
    public bool ShadowsVisible
    {
        set
        {
            shadowsVisible = value;
            foreach (Chunk c in chunks.Values) if (c.Node?.GetNodeOrNull<Node3D>("Shadows") is { } s) s.Visible = value;
        }
    }

    /// <summary>How far trees and houses are drawn.</summary>
    public double ViewDistance
    {
        get => viewDistance;
        set
        {
            viewDistance = value;
            centerX = double.NaN;
            foreach (ShaderMaterial m in fading) m.SetShaderParameter("view_distance", (float)value);
        }
    }

    public bool Complete => finished.IsEmpty && Skyline.Complete;

    /// <summary>Other pilots: the obstacles near them are kept in memory.</summary>
    public void SetPilots(IEnumerable<Vec3> positions)
    {
        pilots.Clear();
        pilots.AddRange(positions);
    }

    private static double Outside(double corner, double size, double at) => Math.Max(Math.Max(corner - at, 0), at - corner - size);

    /// <summary>Distance from the camera to the nearest point of square (i, j) of a grid.</summary>
    private double Distance(double i, double j, double size) => MathUtil.Hypot(Outside(i * size, size, centerX), Outside(j * size, size, centerZ));

    public void Refresh(Vector3 eye, double time)
    {
        foreach (ShaderMaterial m in moving) m.SetShaderParameter("now", (float)time);
        Skyline.Refresh(eye);
        ulong start = Time.GetTicksUsec();
        while (Time.GetTicksUsec() - start < UploadBudgetMs * 1000 && finished.TryDequeue(out var done)) Upload(done.Key, done.Chunk);
        if (Math.Abs(eye.X - centerX) < 25 && Math.Abs(eye.Z - centerZ) < 25)
        {
            Prepare(1);
            return;
        }
        bool first = double.IsNaN(centerX);
        centerX = eye.X;
        centerZ = eye.Z;
        // A little early, so a piece is complete before its first trees grow out of the haze.
        double load = ViewDistance + 500;
        int reach = (int)Math.Ceiling(load / ChunkSize), ci = (int)Math.Floor(eye.X / ChunkSize), cj = (int)Math.Floor(eye.Z / ChunkSize);
        for (int j = cj - reach; j <= cj + reach; j++)
            for (int i = ci - reach; i <= ci + reach; i++)
                if (!chunks.ContainsKey((i, j)) && Distance(i, j, ChunkSize) < load) Request(i, j);
        foreach (var (key, chunk) in chunks.ToList())
        {
            if (Distance(key.Item1, key.Item2, ChunkSize) < load + 600) continue;
            if (chunk.Node is not null) Drop(chunk.Node);
            chunks.Remove(key);
        }
        field.Trim(eye.X, eye.Z, ViewDistance + ChunkSize * 1.5, pilots);
        Prepare(first ? 100 : 1);
        ShowNear();
        RefreshStructures(eye);
    }

    private void Request(int ci, int cj)
    {
        const int n = CellData.ChunkCells;
        var chunk = new Chunk();
        chunks[(ci, cj)] = chunk;
        for (int k = 0; k < n * n; k++)
        {
            int slot = k, i = ci * n + k % n, j = cj * n + k / n;
            builder.Add(Distance(i, j, PropCell.Size) + 150, (w, placement) =>
            {
                chunk.Cells[slot] = CellData.Pack(placement.Generate(i, j), w);
                if (Interlocked.Decrement(ref chunk.Missing) > 0) return;
                chunk.Merged = MergedCells.From(chunk.Cells!);
                finished.Enqueue(((ci, cj), chunk));
            });
        }
    }

    private static (MultiMesh Mesh, MultiMeshInstance3D Node) Many(Node3D parent, float[] buffer, ArrayMesh mesh, Material material, Aabb box)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = buffer.Length / 16 };
        mm.Buffer = buffer;
        var node = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = material, CustomAabb = box, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        parent.AddChild(node);
        return (mm, node);
    }

    private void Drop(Node3D node)
    {
        horizon.Remove(node);
        node.QueueFree();
    }

    private void Upload((int, int) key, Chunk chunk)
    {
        if (chunks.GetValueOrDefault(key) != chunk) return;
        foreach (CellData? c in chunk.Cells) field.Add(c!.Cell);
        MergedCells m = chunk.Merged;
        var node = new Node3D { Position = new Vector3((float)(key.Item1 * ChunkSize), 0, (float)(key.Item2 * ChunkSize)) };
        for (int k = 0; k < CellData.FarKinds; k++) if (m.Buffers[k] is { } buffer) Many(node, buffer, farMeshes[k], farMaterials[k], m.Box);
        if (m.Canopy is not null)
        {
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, m.Canopy);
            node.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = canopyMaterial, CustomAabb = m.Box, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        if (m.Shadows is { } shade)
        {
            MultiMeshInstance3D soft = Many(node, shade, shadowMesh, shadowMaterial, m.Box.Grow(20)).Node;
            soft.Name = "Shadows";
            soft.Visible = shadowsVisible;
            soft.VisibilityRangeEnd = ShadowReach + (float)ChunkSize * 0.75f;
        }
        AddChild(node);
        chunk.Node = node;
        horizon.Add(node, new Aabb(node.Position + m.Box.Position, m.Box.Size));
        // The packed numbers are on the graphics chip now.
        chunk.Merged = null!;
        // Its near cells must not wait for the camera to move.
        Prepare(2);
        ShowNear();
    }

    /// <summary>Data of cell (i, j) if its piece is on screen.</summary>
    private CellData? Loaded(int i, int j)
    {
        const int n = CellData.ChunkCells;
        int ci = (int)Math.Floor(i / (double)n), cj = (int)Math.Floor(j / (double)n);
        return chunks.TryGetValue((ci, cj), out Chunk? c) && c.Node is not null ? c.Cells[(j - cj * n) * n + i - ci * n] : null;
    }

    private IEnumerable<(int I, int J, double Distance)> CellsWithin(double reach)
    {
        int n = (int)Math.Ceiling(reach / PropCell.Size), ci = (int)Math.Floor(centerX / PropCell.Size), cj = (int)Math.Floor(centerZ / PropCell.Size);
        for (int j = cj - n; j <= cj + n; j++)
            for (int i = ci - n; i <= ci + n; i++)
                if (Distance(i, j, PropCell.Size) is var d && d < reach) yield return (i, j, d);
    }

    /// <summary>Makes up to `count` detailed cells that will soon be needed, nearest first.</summary>
    private void Prepare(int count)
    {
        foreach (var (i, j, _) in CellsWithin(PrepareReach).Where(c => !near.ContainsKey((c.I, c.J)) && Loaded(c.I, c.J) is not null).OrderBy(c => c.Distance).Take(count).ToList()) near[(i, j)] = MakeNear(i, j, Loaded(i, j)!);
    }

    private NearCell MakeNear(int i, int j, CellData data)
    {
        var cell = new NearCell { Data = data, Node = new Node3D { Position = new Vector3((float)(i * PropCell.Size), 0, (float)(j * PropCell.Size)), Visible = false } };
        float half = (float)PropCell.Size / 2;
        Aabb whole = data.Box;
        for (int q = 0; q < 4; q++)
        {
            var box = new Aabb(new Vector3((q & 1) * half - 15, whole.Position.Y, (q >> 1) * half - 15), new Vector3(half + 30, whole.Size.Y, half + 30));
            for (int k = 0; k < CellData.TreeKinds; k++) if (data.Trees[q, k] is { } trees) cell.Parts.Add((Many(cell.Node, trees, Trees(k)[2], leaves, box).Mesh, k, q));
        }
        if (data.Rocks is { } stones) cell.Rocks = Many(cell.Node, stones, rocks[1], rockMaterial, whole).Mesh;
        AddChild(cell.Node);
        horizon.Add(cell.Node, new Aabb(cell.Node.Position + whole.Position, whole.Size));
        return cell;
    }

    private ArrayMesh[] Trees(int kind) => kind == 0 ? conifers : broadleaves;

    /// <summary>Shows the detailed cells and tells the merged pieces to leave exactly those out.</summary>
    private void ShowNear()
    {
        foreach (var (key, cell) in near.ToList())
        {
            double d = Distance(key.Item1, key.Item2, PropCell.Size);
            if (d > PrepareReach + 150 || Loaded(key.Item1, key.Item2) is null)
            {
                Drop(cell.Node);
                near.Remove(key);
                continue;
            }
            bool show = d < NearReach;
            if (cell.Node.Visible != show) cell.Node.Visible = show;
            if (show) SetDetail(key.Item1, key.Item2, cell, d);
        }
        foreach (var (i, j, _) in CellsWithin(NearReach))
        {
            // Normally prepared long before; this is for sudden jumps such as a respawn.
            if (near.ContainsKey((i, j)) || Loaded(i, j) is not { } data) continue;
            NearCell cell = near[(i, j)] = MakeNear(i, j, data);
            cell.Node.Visible = true;
            SetDetail(i, j, cell, Distance(i, j, PropCell.Size));
        }
        var around = new Vector3((float)centerX, (float)centerZ, (float)NearReach);
        foreach (ShaderMaterial m in leavingOut) m.SetShaderParameter("leave_out", around);
    }

    private void SetDetail(int i, int j, NearCell cell, double distance)
    {
        if (cell.Rocks is not null)
        {
            ArrayMesh wanted = rocks[distance < 240 ? 0 : 1];
            if (cell.Rocks.Mesh != wanted) cell.Rocks.Mesh = wanted;
        }
        for (int q = 0; q < 4; q++)
        {
            double d = Distance(i * 2 + (q & 1), j * 2 + (q >> 1), PropCell.Size / 2);
            int detail = d < DetailLimits[0] ? 0 : d < DetailLimits[1] ? 1 : 2;
            if (detail == cell.Detail[q]) continue;
            cell.Detail[q] = detail;
            foreach (var (mesh, kind, quarter) in cell.Parts) if (quarter == q) mesh.Mesh = Trees(kind)[detail];
        }
    }

    // ------------------------------------------------------------------ bridges, arches, power lines

    private void RefreshStructures(Vector3 eye)
    {
        var wanted = new HashSet<object>();
        void Want(object key, double x, double z, double extra, Func<Node3D> make)
        {
            if (MathUtil.Hypot(x - eye.X, z - eye.Z) > ViewDistance + extra) return;
            wanted.Add(key);
            if (structures.ContainsKey(key)) return;
            Node3D node = make();
            AddChild(node);
            structures[key] = node;
        }
        foreach (PowerLine l in field.Placement.PowerLines) Want(l, l.Pylons[0].X, l.Pylons[0].Z, 400, () => MakePowerLine(l));
        foreach (Arch a in field.Placement.Arches) Want(a, a.X, a.Z, 500, () => MakeArch(a));
        if (!world.Spec.IsClassic)
            foreach (BridgeSpan b in world.BridgesNear(eye.X, eye.Z, ViewDistance).OfType<BridgeSpan>()) Want(b.Key, b.X, b.Z, b.HalfSpan + 100, () => MakeBridge(b));
        foreach (object key in structures.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            structures[key].QueueFree();
            structures.Remove(key);
        }
    }

    private MeshInstance3D Structure(MeshWriter w, double x, double z) => new()
    {
        Mesh = w.Build(structureMaterial),
        Position = new Vector3((float)x, 0, (float)z),
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
    };

    private Node3D MakeBridge(BridgeSpan b)
    {
        var w = new MeshWriter();
        Color concrete = MeshWriter.Hex(0xb3aea4), asphalt = MeshWriter.Hex(0x3b3c3e), rail = MeshWriter.Hex(0xc4c0b8);
        void Slab(RoadPiece p, double w0, double w1, double bottomA, double topA, double bottomB, double topB, Color c)
        {
            double dx = p.Bx - p.Ax, dz = p.Bz - p.Az, len = Math.Sqrt(dx * dx + dz * dz), nx = -dz / len, nz = dx / len;
            // Slightly longer than the piece, so bends have no gaps.
            double ex = dx / len * 0.35, ez = dz / len * 0.35;
            Vector3 P(double px, double pz, double side, double y) => new((float)(px + nx * side - b.X), (float)y, (float)(pz + nz * side - b.Z));
            double ax = p.Ax - ex, az = p.Az - ez, bx = p.Bx + ex, bz = p.Bz + ez;
            w.Box(stackalloc[] { P(ax, az, w0, bottomA), P(ax, az, w1, bottomA), P(bx, bz, w1, bottomB), P(bx, bz, w0, bottomB), P(ax, az, w0, topA), P(ax, az, w1, topA), P(bx, bz, w1, topB), P(bx, bz, w0, topB) }, c);
        }
        foreach (RoadPiece p in b.Pieces)
        {
            double h = p.HalfWidth;
            Slab(p, -h - 1, h + 1, p.Ay - SettlementMath.DeckThickness, p.Ay - 0.05, p.By - SettlementMath.DeckThickness, p.By - 0.05, concrete);
            Slab(p, -h, h, p.Ay - 0.05, p.Ay + 0.05, p.By - 0.05, p.By + 0.05, asphalt);
            Slab(p, -h - 1, -h - 0.6, p.Ay - 0.05, p.Ay + SettlementMath.ParapetHeight, p.By - 0.05, p.By + SettlementMath.ParapetHeight, rail);
            Slab(p, h + 0.6, h + 1, p.Ay - 0.05, p.Ay + SettlementMath.ParapetHeight, p.By - 0.05, p.By + SettlementMath.ParapetHeight, rail);
        }
        double s = Math.Sin(b.Heading) * SettlementMath.PierHalf, c0 = Math.Cos(b.Heading) * SettlementMath.PierHalf;
        foreach (Pier p in b.Piers)
        {
            Vector3 P(double u, double v, double y) => new((float)(p.X - b.X + s * u + c0 * v), (float)y, (float)(p.Z - b.Z + c0 * u - s * v));
            w.Box(stackalloc[] { P(-1, -1, p.BottomY), P(1, -1, p.BottomY), P(1, 1, p.BottomY), P(-1, 1, p.BottomY), P(-1, -1, p.TopY), P(1, -1, p.TopY), P(1, 1, p.TopY), P(-1, 1, p.TopY) }, concrete);
        }
        return Structure(w, b.X, b.Z);
    }

    private Node3D MakeArch(Arch a)
    {
        var w = new MeshWriter();
        Color stone = MeshWriter.Hex(0x9a948a);
        double cos = Math.Cos(a.Heading), sin = Math.Sin(a.Heading);
        Vector3 P(double u, double y, double v) => new((float)(u * cos + v * sin), (float)y, (float)(-u * sin + v * cos));
        const int parts = 36;
        void Column(double u0, double u1, double b0, double b1)
        {
            const double d = Arch.HalfDepth;
            w.Box(stackalloc[] { P(u0, b0, -d), P(u1, b1, -d), P(u1, b1, d), P(u0, b0, d), P(u0, a.DeckY, -d), P(u1, a.DeckY, -d), P(u1, a.DeckY, d), P(u0, a.DeckY, d) }, stone);
        }
        double o = a.OpenHalfWidth;
        Column(a.ULeft, -o, a.BottomY, a.BottomY);
        Column(o, a.URight, a.BottomY, a.BottomY);
        for (int i = 0; i < parts; i++)
        {
            // More parts near the sides, where the curve is steep.
            double u0 = -o * Math.Cos(i * Math.PI / parts), u1 = -o * Math.Cos((i + 1) * Math.PI / parts);
            Column(u0, u1, Math.Max(a.BottomY, a.OpeningTop(u0)), Math.Max(a.BottomY, a.OpeningTop(u1)));
        }
        return Structure(w, a.X, a.Z);
    }

    private Node3D MakePowerLine(PowerLine l)
    {
        var w = new MeshWriter();
        Color steel = MeshWriter.Hex(0x8b9096), cable = MeshWriter.Hex(0x2b2b2e), orange = MeshWriter.Hex(0xff6a1a);
        double x0 = l.Pylons[0].X, z0 = l.Pylons[0].Z;
        foreach (Pylon p in l.Pylons)
        {
            float cos = (float)Math.Cos(p.Heading), sin = (float)Math.Sin(p.Heading), h = (float)p.Height;
            Vector3 P(float x, float y, float z) => new((float)(p.X - x0) + x * cos + z * sin, (float)p.Y + y, (float)(p.Z - z0) - x * sin + z * cos);
            Vector3 Corner(int k, float y)
            {
                float half = Mathf.Lerp((float)PropShapes.PylonBaseHalf, 1.3f, y / h);
                return P(k is 0 or 1 ? half : -half, y, k is 0 or 3 ? half : -half);
            }
            int levels = Math.Max(3, (int)Math.Round(h / 10));
            for (int k = 0; k < 4; k++)
            {
                w.Beam(Corner(k, 0), Corner(k, h), 0.55f, steel);
                for (int i = 0; i < levels; i++)
                {
                    float y0 = h * i / levels, y1 = h * (i + 1) / levels;
                    w.Beam(Corner(k, y0), Corner((k + 1) % 4, y1), 0.25f, steel);
                    w.Beam(Corner((k + 1) % 4, y0), Corner(k, y1), 0.25f, steel);
                }
            }
            float arm = h - (float)PropShapes.CableDrop + 1.2f;
            w.Beam(P(-10, arm, 0), P(10, arm, 0), 0.7f, steel);
        }
        foreach (var line in l.Cables)
        {
            for (int i = 0; i < line.Length - 1; i++)
            {
                Vector3 V((double X, double Y, double Z) q) => new((float)(q.X - x0), (float)q.Y, (float)(q.Z - z0));
                w.Beam(V(line[i]), V(line[i + 1]) , 0.32f, cable);
                // Orange warning balls, so pilots can see the cables in time.
                if (i % 4 == 2) w.Beam(V(line[i]) + Vector3.Down * 1.1f, V(line[i]) + Vector3.Up * 1.1f, 2.2f, orange);
            }
        }
        return Structure(w, x0, z0);
    }
}
