using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;
using Tree = SkyRacers.Core.Tree;

namespace SkyRacers;

/// <summary>One cell's props as lists of numbers, packed on a worker thread for Godot's MultiMesh.</summary>
public sealed class CellData
{
    /// <summary>Kinds of trees; the rest stands in <see cref="Fixed"/>.</summary>
    public const int TreeKinds = 2, FixedKinds = 4;
    public PropCell Cell = null!;
    /// <summary>Trees by quarter of the cell, then by kind.</summary>
    public readonly float[]?[,] Near = new float[]?[4, TreeKinds];
    /// <summary>Trees worth drawing beyond the forest's edge, where its closed roof takes over.</summary>
    public readonly float[]?[] Far = new float[]?[TreeKinds];
    /// <summary>Rocks, house walls, gable roofs, low city buildings.</summary>
    public readonly float[]?[] Fixed = new float[]?[FixedKinds];
    public float[]? Shadows;
    public Godot.Collections.Array? Canopy;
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
        var far = new List<float>[TreeKinds];
        var other = new List<float>[FixedKinds];
        for (int k = 0; k < TreeKinds; k++)
        {
            far[k] = new();
            for (int q = 0; q < 4; q++) near[q, k] = new();
        }
        for (int k = 0; k < FixedKinds; k++) other[k] = new();
        var shadows = new List<float>();
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        foreach (Tree t in cell.Trees)
        {
            double w = t.Height * t.WidthScale, x = t.X - ox, z = t.Z - oz;
            int kind = t.Conifer ? 0 : 1;
            var tint = new Color(t.R, t.G, t.B);
            Put(near[(x > half ? 1 : 0) + (z > half ? 2 : 0), kind], x, t.Y, z, t.Rotation, w, t.Height, w, tint);
            // Inside a closed forest only the giants rise above the roof.
            if (t.Cover < 0.5 || t.Height > 44) Put(far[kind], x, t.Y, z, t.Rotation, w, t.Height, w, tint);
            // No sun reaches the floor of a closed forest, so nothing there throws a shadow of its own.
            if (t.Cover < 0.55) PutShadow(shadows, world, t.X, t.Y, t.Z, ox, oz, w * (t.Conifer ? 0.27 : 0.36), t.Height, kind);
            low = Math.Min(low, t.Y);
            high = Math.Max(high, t.Y + t.Height);
        }
        foreach (Rock r in cell.Rocks)
        {
            Put(other[0], r.X - ox, r.Y, r.Z - oz, r.Rotation, r.Radius, r.Radius * r.Squash, r.Radius, Colors.White * (float)r.Shade);
            PutShadow(shadows, world, r.X, r.Y, r.Z, ox, oz, r.Radius, r.Radius * r.Squash, 2);
            low = Math.Min(low, r.Y - r.Radius);
            high = Math.Max(high, r.Y + r.Radius);
        }
        foreach (Building b in cell.Buildings)
        {
            // Tall ones throw their shadow through the map in AirView; here only the darkness at their foot.
            if (b.Grounded) PutShadow(shadows, world, b.X, b.Y, b.Z, ox, oz, b.Width / 2, b.WallHeight + b.RoofHeight * 0.6, b.Tall ? 4 : 3, b.Depth / 2, b.Heading);
            low = Math.Min(low, b.Y);
            if (b.Tall) continue;
            high = Math.Max(high, b.Y + b.WallHeight + b.RoofHeight);
            Put(other[b.RoofHeight == 0 ? 3 : 1], b, ox, oz);
            if (b.RoofHeight > 0) Put(other[2], b.X - ox, b.Y + b.WallHeight, b.Z - oz, b.Heading, b.Width, b.RoofHeight, b.Depth, MeshWriter.Hex(b.RoofColor));
        }
        static float[]? Pack(List<float> l) => l.Count > 0 ? l.ToArray() : null;
        var data = new CellData { Cell = cell, Shadows = Pack(shadows) };
        for (int k = 0; k < TreeKinds; k++)
        {
            data.Far[k] = Pack(far[k]);
            for (int q = 0; q < 4; q++) data.Near[q, k] = Pack(near[q, k]);
        }
        for (int k = 0; k < FixedKinds; k++) data.Fixed[k] = Pack(other[k]);
        if (cell.Forest is { } woods) data.Canopy = Roof(woods, ref low, ref high);
        if (low > high) (low, high) = (0, 1);
        data.Box = new Aabb(new Vector3(-30, (float)low - 4, -30), new Vector3((float)PropCell.Size + 60, (float)(high - low) + 8, (float)PropCell.Size + 60));
        return data;
    }

    /// <summary>The forest's closed roof; canopy.gdshader lifts it off the ground.</summary>
    private static Godot.Collections.Array? Roof(ForestGrid w, ref double low, ref double high)
    {
        const int n = ForestGrid.Points - 2, m = ForestGrid.Points;
        var id = new int[n * n];
        Array.Fill(id, -1);
        var pos = new List<Vector3>();
        var normal = new List<Vector3>();
        var color = new List<Color>();
        var index = new List<int>();
        int Corner(int i, int j)
        {
            if (id[j * n + i] >= 0) return id[j * n + i];
            int k = (j + 1) * m + i + 1;
            float s = (float)ForestGrid.Step;
            pos.Add(new Vector3(i * s, w.Ground[k], j * s));
            normal.Add(new Vector3(w.Ground[k - 1] - w.Ground[k + 1], 2 * s, w.Ground[k - m] - w.Ground[k + m]).Normalized());
            color.Add(new Color(w.Cover[k], w.Conifers[k], w.Height[k]));
            return id[j * n + i] = pos.Count - 1;
        }
        for (int j = 0; j < n - 1; j++)
        {
            for (int i = 0; i < n - 1; i++)
            {
                int k = (j + 1) * m + i + 1;
                if (Math.Max(Math.Max(w.Cover[k], w.Cover[k + 1]), Math.Max(w.Cover[k + m], w.Cover[k + m + 1])) < 0.1f) continue;
                int a = Corner(i, j), b = Corner(i + 1, j), c = Corner(i, j + 1), d = Corner(i + 1, j + 1);
                index.AddRange(new[] { a, b, c, b, d, c });
            }
        }
        if (index.Count == 0) return null;
        foreach (Vector3 p in pos)
        {
            low = Math.Min(low, p.Y);
            high = Math.Max(high, p.Y + 40);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normal.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = color.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        return arrays;
    }
}
