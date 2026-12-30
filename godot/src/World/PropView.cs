using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;
using Tree = SkyRacers.Core.Tree;

namespace SkyRacers;

/// <summary>
/// Draws trees, rocks, buildings, bridges, arches and power lines around the camera. Each cell of
/// the prop grid is one object per kind, so whole cells outside the view cost nothing; far cells
/// use simpler shapes.
/// </summary>
public sealed partial class PropView : Node3D
{
    private const double UploadBudgetMs = 1.5;
    private enum Kind { Conifer, Broadleaf, Rock, Walls, Roof, Tower }
    private static readonly double[] DetailLimits = { 240, 900 };

    private sealed class CellData
    {
        public PropCell Cell = null!;
        public float[]?[] Buffers = new float[6][];
        public float[]? Shadows;
    }

    private sealed class CellView
    {
        public Node3D Node = null!;
        public readonly List<(MultiMesh Mesh, Kind Kind)> Parts = new();
        public int Detail = -1;
    }

    private readonly WorldBuilder builder;
    private readonly PropField field;
    private readonly IWorld world;
    private readonly ArrayMesh[][] meshes = new ArrayMesh[6][];
    private readonly Material[] materials;
    private readonly Material structureMaterial;
    private const float ShadowReach = 1100;
    private readonly ShaderMaterial shadowMaterial;
    private readonly ArrayMesh shadowMesh;
    private readonly List<MultiMeshInstance3D> shadowNodes = new();
    private readonly Dictionary<(int, int), CellView?> cells = new();
    private readonly ConcurrentQueue<CellData> finished = new();
    private readonly Dictionary<object, Node3D> structures = new();
    private readonly List<Vec3> pilots = new();
    private double centerX = double.NaN, centerZ;

    public PropView(WorldBuilder builder, IWorld world, PropField field, AirView air, Texture photos)
    {
        this.builder = builder;
        this.world = world;
        this.field = field;
        Name = "Props";
        for (int k = 0; k < 6; k++)
        {
            Func<int, ArrayMesh> make = (Kind)k switch
            {
                Kind.Conifer => PropMeshes.Conifer,
                Kind.Broadleaf => PropMeshes.Broadleaf,
                Kind.Rock => PropMeshes.Rock,
                Kind.Roof => _ => PropMeshes.Roof(),
                _ => _ => PropMeshes.Walls(),
            };
            meshes[k] = k <= (int)Kind.Rock ? new[] { make(0), make(1), make(2) } : new[] { make(0) };
        }
        ShaderMaterial Material(string name)
        {
            var m = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{name}.gdshader") };
            m.SetShaderParameter("noise_map", Noise.Texture);
            return air.Register(m);
        }
        ShaderMaterial leaves = Material("leaves"), rock = Material("solid"), roof = Material("solid"), house = Material("building"), tower = Material("building"), concrete = Material("solid");
        rock.SetShaderParameter("ground_color", photos);
        rock.SetShaderParameter("photo_layer", 2);
        concrete.SetShaderParameter("ground_color", photos);
        concrete.SetShaderParameter("photo_layer", 6);
        concrete.SetShaderParameter("photo_strength", 0.6f);
        roof.SetShaderParameter("photo_strength", 0f);
        tower.SetShaderParameter("tower", true);
        materials = new Godot.Material[] { leaves, leaves, rock, house, roof, tower };
        structureMaterial = concrete;
        shadowMaterial = Material("shadow");
        shadowMaterial.RenderPriority = -90;
        shadowMaterial.SetShaderParameter("reach", ShadowReach);
        var q = new MeshWriter();
        foreach (var (u, v) in new[] { (0f, -1f), (1f, -1f), (1f, 1f), (0f, -1f), (1f, 1f), (0f, 1f) }) q.Add(new Vector3(u, 0, v), Vector3.Up, Colors.White);
        shadowMesh = q.Build();
        Leaves = leaves;
    }

    public ShaderMaterial Leaves { get; }

    /// <summary>For measuring what the soft shadows cost.</summary>
    public bool ShadowsVisible
    {
        set
        {
            foreach (MultiMeshInstance3D s in shadowNodes) if (IsInstanceValid(s)) s.Visible = value;
        }
    }

    /// <summary>How far trees and buildings are drawn.</summary>
    public double ViewDistance { get; set; } = 4400;
    public bool Complete => finished.IsEmpty;

    /// <summary>Other pilots: the obstacles near them are kept in memory.</summary>
    public void SetPilots(IEnumerable<Vec3> positions)
    {
        pilots.Clear();
        pilots.AddRange(positions);
    }

    public void Refresh(Vector3 eye)
    {
        ulong start = Time.GetTicksUsec();
        while (Time.GetTicksUsec() - start < UploadBudgetMs * 1000 && finished.TryDequeue(out CellData? data)) Upload(data);
        if (Math.Abs(eye.X - centerX) < 60 && Math.Abs(eye.Z - centerZ) < 60) return;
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
                builder.Add(d + 150, (w, placement) => finished.Enqueue(Pack(placement.Generate(x, z), w)));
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

    private double Distance(int i, int j) => MathUtil.Hypot(
        Math.Max(Math.Max(i * PropCell.Size - centerX, 0), centerX - (i + 1) * PropCell.Size), Math.Max(Math.Max(j * PropCell.Size - centerZ, 0), centerZ - (j + 1) * PropCell.Size));

    /// <summary>16 floats per instance, as Godot's MultiMesh wants them: a 3x4 matrix by rows, then the color.</summary>
    private static void Put(List<float> b, double x, double y, double z, double turn, double sx, double sy, double sz, Color c)
    {
        double cos = Math.Cos(turn), sin = Math.Sin(turn);
        b.AddRange(new[] { (float)(cos * sx), 0, (float)(sin * sz), (float)x, 0, (float)sy, 0, (float)y, (float)(-sin * sx), 0, (float)(cos * sz), (float)z, c.R, c.G, c.B, 1 });
    }

    /// <summary>What shadow.gdshader needs to know about one object, in place of a matrix.</summary>
    private static void PutShadow(List<float> b, IWorld world, double x, double y, double z, double ox, double oz, double radius, double height, int kind, double depth = 0, double turn = 0)
    {
        const double e = 3;
        double here = world.HeightAt(x, z);
        var n = new Vector3((float)(here - world.HeightAt(x + e, z)), (float)e, (float)(here - world.HeightAt(x, z + e))).Normalized();
        b.AddRange(new[] { (float)radius, n.X, (float)depth, (float)(x - ox), (float)height, n.Y, (float)Math.Cos(turn), (float)Math.Max(here, y), kind, n.Z, (float)-Math.Sin(turn), (float)(z - oz), 1, 1, 1, 1 });
    }

    private static CellData Pack(PropCell cell, IWorld world)
    {
        var shadows = new List<float>();
        double ox = cell.CellX * PropCell.Size, oz = cell.CellZ * PropCell.Size;
        var lists = new List<float>[6];
        for (int k = 0; k < 6; k++) lists[k] = new List<float>();
        foreach (Tree t in cell.Trees)
        {
            double w = t.Height * t.WidthScale;
            PutShadow(shadows, world, t.X, t.Y, t.Z, ox, oz, w * (t.Conifer ? 0.27 : 0.36), t.Height, t.Conifer ? 0 : 1);
            Put(lists[t.Conifer ? 0 : 1], t.X - ox, t.Y, t.Z - oz, t.Rotation, w, t.Height, w, new Color(t.R, t.G, t.B));
        }
        foreach (Rock r in cell.Rocks) PutShadow(shadows, world, r.X, r.Y, r.Z, ox, oz, r.Radius, r.Radius * r.Squash, 2);
        foreach (Rock r in cell.Rocks) Put(lists[2], r.X - ox, r.Y, r.Z - oz, r.Rotation, r.Radius, r.Radius * r.Squash, r.Radius, Colors.White * (float)r.Shade);
        foreach (Building b in cell.Buildings)
        {
            PutShadow(shadows, world, b.X, b.Y, b.Z, ox, oz, b.Width / 2, b.WallHeight + b.RoofHeight * 0.6, 3, b.Depth / 2, b.Heading);
            Put(lists[b.RoofHeight == 0 ? 5 : 3], b.X - ox, b.Y, b.Z - oz, b.Heading, b.Width, b.WallHeight, b.Depth, MeshWriter.Hex(b.WallColor));
            if (b.RoofHeight > 0) Put(lists[4], b.X - ox, b.Y + b.WallHeight, b.Z - oz, b.Heading, b.Width, b.RoofHeight, b.Depth, MeshWriter.Hex(b.RoofColor));
        }
        return new CellData { Cell = cell, Buffers = lists.Select(l => l.Count > 0 ? l.ToArray() : null).ToArray(), Shadows = shadows.Count > 0 ? shadows.ToArray() : null };
    }

    private void Upload(CellData data)
    {
        PropCell cell = data.Cell;
        field.Add(cell);
        var key = (cell.CellX, cell.CellZ);
        if (!cells.TryGetValue(key, out CellView? old) || old is not null) return;
        var view = new CellView { Node = new Node3D { Position = new Vector3((float)(cell.CellX * PropCell.Size), 0, (float)(cell.CellZ * PropCell.Size)) } };
        double low = cell.Trees.Select(t => t.Y).Concat(cell.Rocks.Select(r => r.Y - r.Radius)).Concat(cell.Buildings.Select(b => b.Y)).DefaultIfEmpty(0).Min();
        float size = (float)PropCell.Size;
        var box = new Aabb(new Vector3(-26, (float)low, -26), new Vector3(size + 52, (float)Math.Max(1, cell.MaxTop - low), size + 52));
        for (int k = 0; k < 6; k++)
        {
            if (data.Buffers[k] is not { } buffer) continue;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = meshes[k][0], InstanceCount = buffer.Length / 16 };
            mm.Buffer = buffer;
            view.Node.AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = materials[k], CustomAabb = box, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            view.Parts.Add((mm, (Kind)k));
        }
        if (data.Shadows is { } shade)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = shadowMesh, InstanceCount = shade.Length / 16 };
            mm.Buffer = shade;
            var node = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = shadowMaterial, CustomAabb = box.Grow(20), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = ShadowReach + size };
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
        int detail = distance < DetailLimits[0] ? 0 : distance < DetailLimits[1] ? 1 : 2;
        if (detail == view.Detail) return;
        view.Detail = detail;
        foreach (var (mesh, kind) in view.Parts)
        {
            ArrayMesh[] levels = meshes[(int)kind];
            if (levels.Length > 1) mesh.Mesh = levels[detail];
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
