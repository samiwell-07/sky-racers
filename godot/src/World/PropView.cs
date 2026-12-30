using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Draws trees, rocks, buildings, bridges, arches and power lines around the camera, cell by cell.
/// Near cells show every tree, in four parts with their own level of detail; from farther away a
/// forest is its closed roof, with only edges and giants drawn as trees.
/// </summary>
public sealed partial class PropView : Node3D
{
    private const double UploadBudgetMs = 1.5, NearTrees = 850;
    private const float ShadowReach = 1100;
    private static readonly double[] DetailLimits = { 105, 380 };

    private sealed class CellView
    {
        public CellData Data = null!;
        public Node3D Node = null!, Far = null!;
        public Node3D? Near;
        public readonly List<(MultiMesh Mesh, int Kind, int Quarter)> Parts = new();
        public readonly int[] Detail = { -1, -1, -1, -1 };
        public MultiMesh? Rocks;
    }

    private readonly WorldBuilder builder;
    private readonly PropField field;
    private readonly IWorld world;
    /// <summary>Trees and rocks in three levels of detail.</summary>
    private readonly ArrayMesh[] conifers, broadleaves, rocks;
    private readonly ArrayMesh[] fixedMeshes;
    private readonly Material[] fixedMaterials;
    private readonly Material structureMaterial, canopyMaterial;
    private readonly ShaderMaterial shadowMaterial;
    private readonly ArrayMesh shadowMesh;
    private readonly List<ShaderMaterial> moving = new(), fading = new();
    private readonly List<MultiMeshInstance3D> shadowNodes = new();
    private readonly Dictionary<(int, int), CellView?> cells = new();
    private readonly ConcurrentQueue<CellData> finished = new();
    private readonly Dictionary<object, Node3D> structures = new();
    private readonly List<Vec3> pilots = new();
    private double centerX = double.NaN, centerZ, viewDistance = 4400;

    public PropView(WorldBuilder builder, IWorld world, PropField field, AirView air, Texture photos)
    {
        this.builder = builder;
        this.world = world;
        this.field = field;
        Name = "Props";
        conifers = Enumerable.Range(0, 3).Select(PropMeshes.Conifer).ToArray();
        broadleaves = Enumerable.Range(0, 3).Select(PropMeshes.Broadleaf).ToArray();
        rocks = Enumerable.Range(0, 3).Select(PropMeshes.Rock).ToArray();
        ArrayMesh box = PropMeshes.Walls();
        fixedMeshes = new[] { rocks[0], box, PropMeshes.Roof(), box };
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
        ShaderMaterial rock = Material("solid"), roof = Material("solid"), house = Material("building"), concrete = Material("solid"), canopy = Material("canopy");
        Leaves = Material("leaves");
        moving.Add(Leaves);
        fading.Add(Leaves);
        fading.Add(canopy);
        canopy.SetShaderParameter("crown_map", Noise.Crowns);
        rock.SetShaderParameter("ground_color", photos);
        rock.SetShaderParameter("photo_layer", 2);
        concrete.SetShaderParameter("ground_color", photos);
        concrete.SetShaderParameter("photo_layer", 6);
        concrete.SetShaderParameter("photo_strength", 0.6f);
        roof.SetShaderParameter("photo_strength", 0f);
        house.SetShaderParameter("house", true);
        ShaderMaterial tower = Tower(0);
        fixedMaterials = new Godot.Material[] { rock, house, roof, tower };
        structureMaterial = concrete;
        canopyMaterial = canopy;
        shadowMaterial = Material("shadow");
        shadowMaterial.RenderPriority = -90;
        shadowMaterial.SetShaderParameter("reach", ShadowReach);
        var q = new MeshWriter();
        foreach (var (u, v) in new[] { (0f, -1f), (1f, -1f), (1f, 1f), (0f, -1f), (1f, 1f), (0f, 1f) }) q.Add(new Vector3(u, 0, v), Vector3.Up, Colors.White);
        shadowMesh = q.Build();
        AddChild(Skyline = new SkylineView(builder, world, new Godot.Material[] { tower, Tower(1), Tower(2) }, new[] { box, PropMeshes.RoundTower(), PropMeshes.Walls((float)Building.TaperTop) }));
        ViewDistance = viewDistance;
    }

    /// <summary>Another material that needs to know where the last trees are, or what time it is.</summary>
    public void Tell(ShaderMaterial m)
    {
        moving.Add(m);
        fading.Add(m);
        m.SetShaderParameter("view_distance", (float)viewDistance);
    }

    private ShaderMaterial Leaves { get; }
    public SkylineView Skyline { get; }

    /// <summary>For measuring what the soft shadows cost.</summary>
    public bool ShadowsVisible
    {
        set
        {
            foreach (MultiMeshInstance3D s in shadowNodes) if (IsInstanceValid(s)) s.Visible = value;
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

    public void Refresh(Vector3 eye, double time)
    {
        foreach (ShaderMaterial m in moving) m.SetShaderParameter("now", (float)time);
        Skyline.Refresh(eye);
        ulong start = Time.GetTicksUsec();
        while (Time.GetTicksUsec() - start < UploadBudgetMs * 1000 && finished.TryDequeue(out CellData? data)) Upload(data);
        if (Math.Abs(eye.X - centerX) < 25 && Math.Abs(eye.Z - centerZ) < 25) return;
        centerX = eye.X;
        centerZ = eye.Z;
        int reach = (int)Math.Ceiling(ViewDistance / PropCell.Size), ci = (int)Math.Floor(eye.X / PropCell.Size), cj = (int)Math.Floor(eye.Z / PropCell.Size);
        for (int j = cj - reach; j <= cj + reach; j++)
        {
            for (int i = ci - reach; i <= ci + reach; i++)
            {
                double d = Distance(i, j);
                if (d > ViewDistance || cells.ContainsKey((i, j))) continue;
                cells[(i, j)] = null;
                (int x, int z) = (i, j);
                builder.Add(d + 150, (w, placement) => finished.Enqueue(CellData.Pack(placement.Generate(x, z), w)));
            }
        }
        foreach (var (key, view) in cells.ToList())
        {
            double d = Distance(key.Item1, key.Item2);
            if (d > ViewDistance + PropCell.Size)
            {
                view?.Node.QueueFree();
                cells.Remove(key);
            }
            else if (view is not null) SetDetail(view, d);
        }
        field.Trim(eye.X, eye.Z, ViewDistance + 1200, pilots);
        RefreshStructures(eye);
    }

    private double Distance(double i, double j, double size = PropCell.Size) => MathUtil.Hypot(
        Math.Max(Math.Max(i * size - centerX, 0), centerX - (i + 1) * size), Math.Max(Math.Max(j * size - centerZ, 0), centerZ - (j + 1) * size));

    private static MultiMesh Many(Node3D parent, float[] buffer, ArrayMesh mesh, Material material, Aabb box)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = buffer.Length / 16 };
        mm.Buffer = buffer;
        parent.AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = material, CustomAabb = box, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return mm;
    }

    private ArrayMesh[] Trees(int kind) => kind == 0 ? conifers : broadleaves;

    private void Upload(CellData data)
    {
        PropCell cell = data.Cell;
        field.Add(cell);
        var key = (cell.CellX, cell.CellZ);
        if (!cells.TryGetValue(key, out CellView? old) || old is not null) return;
        var view = new CellView { Data = data, Node = new Node3D { Position = new Vector3((float)(cell.CellX * PropCell.Size), 0, (float)(cell.CellZ * PropCell.Size)) }, Far = new Node3D() };
        view.Node.AddChild(view.Far);
        for (int k = 0; k < CellData.FixedKinds; k++)
        {
            if (data.Fixed[k] is not { } buffer) continue;
            MultiMesh mm = Many(view.Node, buffer, fixedMeshes[k], fixedMaterials[k], data.Box);
            if (k == 0) view.Rocks = mm;
        }
        for (int k = 0; k < CellData.TreeKinds; k++) if (data.Far[k] is { } trees) Many(view.Far, trees, Trees(k)[2], Leaves, data.Box);
        if (data.Canopy is not null)
        {
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, data.Canopy);
            view.Node.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = canopyMaterial, CustomAabb = data.Box, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
        if (data.Shadows is { } shade)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = shadowMesh, InstanceCount = shade.Length / 16 };
            mm.Buffer = shade;
            var node = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = shadowMaterial, CustomAabb = data.Box.Grow(20), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = ShadowReach + (float)PropCell.Size };
            view.Node.AddChild(node);
            shadowNodes.RemoveAll(s => !IsInstanceValid(s));
            shadowNodes.Add(node);
        }
        AddChild(view.Node);
        cells[key] = view;
        SetDetail(view, Distance(cell.CellX, cell.CellZ));
    }

    private void SetDetail(CellView view, double distance)
    {
        PropCell cell = view.Data.Cell;
        if (view.Rocks is not null)
        {
            ArrayMesh wanted = rocks[distance < 240 ? 0 : distance < 900 ? 1 : 2];
            if (view.Rocks.Mesh != wanted) view.Rocks.Mesh = wanted;
        }
        // A little slack, so that a cell on the border does not switch back and forth.
        if (view.Near is null ? distance >= NearTrees : distance > NearTrees + 120)
        {
            if (view.Near is null) return;
            view.Near.QueueFree();
            view.Near = null;
            view.Parts.Clear();
            view.Far.Visible = true;
            return;
        }
        if (view.Near is null)
        {
            view.Near = new Node3D();
            view.Node.AddChild(view.Near);
            float half = (float)PropCell.Size / 2;
            for (int q = 0; q < 4; q++)
            {
                view.Detail[q] = -1;
                Aabb whole = view.Data.Box;
                var box = new Aabb(new Vector3((q & 1) * half - 15, whole.Position.Y, (q >> 1) * half - 15), new Vector3(half + 30, whole.Size.Y, half + 30));
                for (int k = 0; k < CellData.TreeKinds; k++) if (view.Data.Near[q, k] is { } trees) view.Parts.Add((Many(view.Near, trees, Trees(k)[2], Leaves, box), k, q));
            }
            view.Far.Visible = false;
        }
        for (int q = 0; q < 4; q++)
        {
            double d = Distance(cell.CellX * 2 + (q & 1), cell.CellZ * 2 + (q >> 1), PropCell.Size / 2);
            int detail = d < DetailLimits[0] ? 0 : d < DetailLimits[1] ? 1 : 2;
            if (detail == view.Detail[q]) continue;
            view.Detail[q] = detail;
            foreach (var (mesh, kind, quarter) in view.Parts) if (quarter == q) mesh.Mesh = Trees(kind)[detail];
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
