using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;
using Tree = SkyRacers.Core.Tree;

namespace SkyRacers;

/// <summary>One cell's props as lists of numbers, packed on a worker thread for Godot's MultiMesh.</summary>
public sealed class CellData
{
    /// <summary>Cells along one side of a merged piece.</summary>
    public const int ChunkCells = 4;
    /// <summary>Drawn far away: conifers, broadleaves, rocks, house walls, gable roofs, low city buildings.</summary>
    public const int FarKinds = 6, TreeKinds = 2;
    public PropCell Cell = null!;
    /// <summary>Up close, measured from the cell's corner: trees by quarter of the cell and kind, and rocks.</summary>
    public readonly float[]?[,] Trees = new float[]?[4, TreeKinds];
    public float[]? Rocks;
    /// <summary>Soft shadows, measured from the corner of the merged piece.</summary>
    public readonly List<float> Shadows = new();
    /// <summary>From afar, measured from the corner of the merged piece. Of a closed forest, only its giants and its edge.</summary>
    public readonly List<float>[] Far = new List<float>[FarKinds];
    public readonly ForestRoof Roof = new();
    /// <summary>Measured from the cell's corner.</summary>
    public Aabb Box;

    /// <summary>16 floats per instance, as Godot's MultiMesh wants them: a 3x4 matrix by rows, then the color.</summary>
    public static void Put(List<float> b, double x, double y, double z, double turn, double sx, double sy, double sz, Color c)
    {
        double cos = Math.Cos(turn), sin = Math.Sin(turn);
        b.AddRange(new[] { (float)(cos * sx), 0, (float)(sin * sz), (float)x, 0, (float)sy, 0, (float)y, (float)(-sin * sx), 0, (float)(cos * sz), (float)z, c.R, c.G, c.B, c.A });
    }

    public static void Put(List<float> b, in Building p, double ox, double oz) =>
        Put(b, p.X - ox, p.Y, p.Z - oz, p.Heading, p.Width, p.WallHeight, p.Depth, MeshWriter.Hex(p.WallColor) with { A = ((int)p.Style + 0.5f) / 8 });

    /// <summary>What shadow.gdshader needs to know about one object, in place of a matrix.</summary>
    private static void PutShadow(List<float> b, IWorld world, double x, double y, double z, double ox, double oz, double radius, double height, int kind, double depth = 0, double turn = 0)
    {
        const double e = 3;
        double here = world.HeightAt(x, z);
        var n = new Vector3((float)(here - world.HeightAt(x + e, z)), (float)e, (float)(here - world.HeightAt(x, z + e))).Normalized();
        b.AddRange(new[] { (float)radius, n.X, (float)depth, (float)(x - ox), (float)height, n.Y, (float)Math.Cos(turn), (float)Math.Max(here, y), kind, n.Z, (float)-Math.Sin(turn), (float)(z - oz), 1, 1, 1, 1 });
    }

    public static CellData Pack(PropCell cell, IWorld world)
    {
        double ox = cell.CellX * PropCell.Size, oz = cell.CellZ * PropCell.Size, half = PropCell.Size / 2;
        var near = new List<float>[4, TreeKinds];
        double px = Math.Floor(cell.CellX / (double)ChunkCells) * ChunkCells * PropCell.Size, pz = Math.Floor(cell.CellZ / (double)ChunkCells) * ChunkCells * PropCell.Size;
        var data = new CellData { Cell = cell };
        List<float>[] far = data.Far;
        for (int k = 0; k < FarKinds; k++) far[k] = new();
        for (int k = 0; k < TreeKinds; k++) for (int q = 0; q < 4; q++) near[q, k] = new();
        List<float> shadows = data.Shadows, stones = new();
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        foreach (Tree t in cell.Trees)
        {
            double w = t.Height * t.WidthScale, x = t.X - ox, z = t.Z - oz;
            int kind = t.Conifer ? 0 : 1;
            var tint = new Color(t.R, t.G, t.B);
            Put(near[(x > half ? 1 : 0) + (z > half ? 2 : 0), kind], x, t.Y, z, t.Rotation, w, t.Height, w, tint);
            // Inside a closed forest only the giants rise above the roof.
            if (t.Cover < 0.5 || t.Height > 44) Put(far[kind], t.X - px, t.Y, t.Z - pz, t.Rotation, w, t.Height, w, tint);
            // No sun reaches the floor of a closed forest, so nothing there throws a shadow of its own.
            if (t.Cover < 0.55) PutShadow(shadows, world, t.X, t.Y, t.Z, px, pz, w * (t.Conifer ? 0.27 : 0.36), t.Height, kind);
            low = Math.Min(low, t.Y);
            high = Math.Max(high, t.Y + t.Height);
        }
        foreach (Rock r in cell.Rocks)
        {
            Color shade = Colors.White * (float)r.Shade;
            Put(stones, r.X - ox, r.Y, r.Z - oz, r.Rotation, r.Radius, r.Radius * r.Squash, r.Radius, shade);
            if (r.Radius > 2.2) Put(far[2], r.X - px, r.Y, r.Z - pz, r.Rotation, r.Radius, r.Radius * r.Squash, r.Radius, shade);
            PutShadow(shadows, world, r.X, r.Y, r.Z, px, pz, r.Radius, r.Radius * r.Squash, 2);
            low = Math.Min(low, r.Y - r.Radius);
            high = Math.Max(high, r.Y + r.Radius);
        }
        foreach (Building b in cell.Buildings)
        {
            // Tall ones throw their shadow through the map in AirView; here only the darkness at their foot.
            if (b.Grounded) PutShadow(shadows, world, b.X, b.Y, b.Z, px, pz, b.Width / 2, b.WallHeight + b.RoofHeight * 0.6, b.Tall ? 4 : 3, b.Depth / 2, b.Heading);
            low = Math.Min(low, b.Y);
            if (b.Tall) continue;
            high = Math.Max(high, b.Y + b.WallHeight + b.RoofHeight);
            Put(far[b.RoofHeight == 0 ? 5 : 3], b, px, pz);
            if (b.RoofHeight > 0) Put(far[4], b.X - px, b.Y + b.WallHeight, b.Z - pz, b.Heading, b.Width, b.RoofHeight, b.Depth, MeshWriter.Hex(b.RoofColor));
        }
        static float[]? Pack(List<float> l) => l.Count > 0 ? l.ToArray() : null;
        data.Rocks = Pack(stones);
        for (int k = 0; k < TreeKinds; k++) for (int q = 0; q < 4; q++) data.Trees[q, k] = Pack(near[q, k]);
        if (cell.Forest is { } woods) data.Roof.Add(woods, new Vector3((float)(ox - px), 0, (float)(oz - pz)), ref low, ref high);
        if (low > high) (low, high) = (0, 1);
        data.Box = new Aabb(new Vector3(-30, (float)low - 4, -30), new Vector3((float)PropCell.Size + 60, (float)(high - low) + 8, (float)PropCell.Size + 60));
        return data;
    }
}

/// <summary>The forest's closed roof as a mesh lying on the ground; canopy.gdshader lifts it.</summary>
public sealed class ForestRoof
{
    private readonly List<Vector3> pos = new(), normal = new();
    private readonly List<Color> color = new();
    private readonly List<int> index = new();

    /// <summary>Adds the roof of one cell whose corner is at `corner`.</summary>
    public void Add(ForestGrid w, Vector3 corner, ref double low, ref double high)
    {
        // Every second point of the grid is enough for a roof.
        const int m = ForestGrid.Points, n = (m - 1) / 2;
        var id = new int[n * n];
        Array.Fill(id, -1);
        int from = pos.Count;
        // Closed only where everything around is: it must never reach over a road or a clearing.
        float Cover(int k) => Math.Min(w.Cover[k], Math.Min(Math.Min(Math.Min(w.Cover[k - 1], w.Cover[k + 1]), Math.Min(w.Cover[k - m], w.Cover[k + m])), Math.Min(Math.Min(w.Cover[k - m - 1], w.Cover[k - m + 1]), Math.Min(w.Cover[k + m - 1], w.Cover[k + m + 1]))));
        int Corner(int i, int j)
        {
            if (id[j * n + i] >= 0) return id[j * n + i];
            int k = (j * 2 + 1) * m + i * 2 + 1;
            float s = (float)ForestGrid.Step * 2;
            pos.Add(corner + new Vector3(i * s, w.Ground[k], j * s));
            normal.Add(new Vector3(w.Ground[k - 1] - w.Ground[k + 1], s, w.Ground[k - m] - w.Ground[k + m]).Normalized());
            color.Add(new Color(Cover(k), w.Conifers[k], w.Height[k]));
            return id[j * n + i] = pos.Count - 1;
        }
        for (int j = 0; j < n - 1; j++)
        {
            for (int i = 0; i < n - 1; i++)
            {
                int k = (j * 2 + 1) * m + i * 2 + 1;
                if (Math.Max(Math.Max(Cover(k), Cover(k + 2)), Math.Max(Cover(k + m * 2), Cover(k + m * 2 + 2))) < 0.1f) continue;
                int a = Corner(i, j), b = Corner(i + 1, j), c = Corner(i, j + 1), d = Corner(i + 1, j + 1);
                index.AddRange(new[] { a, b, c, b, d, c });
            }
        }
        for (int k = from; k < pos.Count; k++)
        {
            low = Math.Min(low, pos[k].Y);
            high = Math.Max(high, pos[k].Y + 40);
        }
    }

    public void Add(ForestRoof other)
    {
        int first = pos.Count;
        pos.AddRange(other.pos);
        normal.AddRange(other.normal);
        color.AddRange(other.color);
        foreach (int i in other.index) index.Add(first + i);
    }

    public Godot.Collections.Array? Build()
    {
        if (index.Count == 0) return null;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normal.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = color.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        return arrays;
    }
}

/// <summary>The far view of 16 cells, merged so that it takes only a handful of draws.</summary>
public sealed class MergedCells
{
    public readonly float[]?[] Buffers = new float[]?[CellData.FarKinds];
    public float[]? Shadows;
    public Godot.Collections.Array? Canopy;
    /// <summary>Measured from the merged piece's corner.</summary>
    public Aabb Box;

    public static MergedCells From(CellData[] cells)
    {
        var m = new MergedCells();
        for (int k = 0; k < CellData.FarKinds; k++)
        {
            var all = new List<float>();
            foreach (CellData c in cells)
            {
                all.AddRange(c.Far[k]);
                c.Far[k] = new List<float>();
            }
            if (all.Count > 0) m.Buffers[k] = all.ToArray();
        }
        var shadows = new List<float>();
        foreach (CellData c in cells)
        {
            shadows.AddRange(c.Shadows);
            c.Shadows.Clear();
            c.Shadows.Capacity = 0;
        }
        if (shadows.Count > 0) m.Shadows = shadows.ToArray();
        var roof = new ForestRoof();
        foreach (CellData c in cells) roof.Add(c.Roof);
        m.Canopy = roof.Build();
        float low = float.MaxValue, high = float.MinValue, size = (float)PropCell.Size * CellData.ChunkCells;
        foreach (CellData c in cells)
        {
            low = Math.Min(low, c.Box.Position.Y);
            high = Math.Max(high, c.Box.End.Y);
        }
        m.Box = new Aabb(new Vector3(-30, low, -30), new Vector3(size + 60, high - low, size + 60));
        return m;
    }
}