using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers;

/// <summary>A square of ground: Level 0 is 1 km wide and full detail; each level up is twice as wide.</summary>
public readonly record struct TileKey(int Level, int X, int Z)
{
    public double Size => 1000.0 * (1 << Level);
    public TileKey Child(int k) => new(Level - 1, X * 2 + (k & 1), Z * 2 + (k >> 1));

    /// <summary>Distance from (x, z) to the nearest point of the tile.</summary>
    public double Distance(double x, double z) => Hypot(
        Math.Max(Math.Max(X * Size - x, 0), x - (X + 1) * Size), Math.Max(Math.Max(Z * Size - z, 0), z - (Z + 1) * Size));
}

/// <summary>Mesh data of one tile, relative to its corner. Built on worker threads.</summary>
public sealed class TileData
{
    public const int Cells = 64;
    /// <summary>From this level on (seen only from 18 km and more) land and sea are one simple surface.</summary>
    public const int FarLevel = 4;
    /// <summary>Extra heights around the tile, for normals and shading that match the neighbours.</summary>
    private const int Pad = 3;

    public TileKey Key;
    /// <summary>Null when the ground is far under water.</summary>
    public Godot.Collections.Array? Ground, Water;
    public Aabb GroundBox, WaterBox;

    private static readonly int[] GroundIndex = MakeGroundIndex();

    public static TileData Build(IWorld world, PropPlacement placement, TileKey key)
    {
        double size = key.Size, cell = size / Cells, x0 = key.X * size, z0 = key.Z * size;
        const int n = Cells + 1, m = n + Pad * 2;
        var h = new double[m * m];
        var level = new double[m * m];
        var surface = new SurfaceSample[m * m];
        bool wet = false, deep = true;
        double sea = world.Config.WaterLevel;
        if (world is SeededWorld seeded) seeded.SmallestDetail = key.Level == 0 ? 0 : cell * 2.6;
        for (int j = 0; j < m; j++)
        {
            for (int i = 0; i < m; i++)
            {
                int k = j * m + i;
                double x = x0 + (i - Pad) * cell, z = z0 + (j - Pad) * cell;
                h[k] = world.HeightAt(x, z);
                bool ring = i >= Pad - 1 && i <= Pad + n && j >= Pad - 1 && j <= Pad + n;
                level[k] = ring ? world.WaterLevelAt(x, z) : double.NegativeInfinity;
                if (ring) surface[k] = world.SurfaceAt(x, z);
                if (i < Pad || i >= Pad + n || j < Pad || j >= Pad + n) continue;
                wet |= level[k] > h[k];
                deep &= level[k] - h[k] > 25;
            }
        }

        if (world is SeededWorld restore) restore.SmallestDetail = 0;

        var data = new TileData { Key = key };
        var woods = new double[m * m];
        if (!deep && world.Grand)
        {
            IReadOnlyList<CitySite> cities = world.CitiesNear(x0 + size / 2, z0 + size / 2, size * 0.75);
            for (int j = Pad; j < Pad + n; j++)
            {
                for (int i = Pad; i < Pad + n; i++)
                {
                    int k = j * m + i;
                    if (level[k] > h[k] - 0.5) continue;
                    double slope = Hypot(h[k + 1] - h[k - 1], h[k + m] - h[k - m]) / (2 * cell);
                    woods[k] = placement.ForestAt(x0 + (i - Pad) * cell, z0 + (j - Pad) * cell, h[k], slope, surface[k].Paved, cities);
                }
            }
        }
        if (key.Level >= FarLevel)
        {
            data.BuildFar(h, surface, woods, level, m, cell);
            return data;
        }
        if (!deep) data.BuildGround(h, surface, woods, level, m, cell, key.Level, sea);
        if (wet) data.BuildWater(h, level, m, cell, sea);
        return data;
    }

    /// <summary>Color: paved; sand above one half, forest below; how open to the sky; height above the water / 40.</summary>
    private void BuildGround(double[] h, SurfaceSample[] surface, double[] woods, double[] level, int m, double cell, int lod, double sea)
    {
        const int n = Cells + 1;
        int count = n * n + Cells * 4;
        var pos = new Vector3[count];
        var normal = new Vector3[count];
        var color = new Color[count];
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                int k = (j + Pad) * m + i + Pad, v = j * n + i;
                double y = h[k];
                lo = Math.Min(lo, y);
                hi = Math.Max(hi, y);
                pos[v] = new Vector3((float)(i * cell), (float)y, (float)(j * cell));
                normal[v] = new Vector3((float)(h[k - 1] - h[k + 1]), (float)(2 * cell), (float)(h[k - m] - h[k + m])).Normalized();
                // Hollows get less light than ridges: compare with the ground around at two distances.
                double near = (h[k - 1] + h[k + 1] + h[k - m] + h[k + m]) / 4 - y;
                double far = (h[k - 3] + h[k + 3] + h[k - 3 * m] + h[k + 3 * m]) / 4 - y;
                double open = 0.5 - near / cell * 1.1 - far / (cell * 3) * 1.3;
                double water = level[k] > double.NegativeInfinity ? level[k] : sea;
                color[v] = new Color((float)surface[k].Paved, (float)Clamp(0.5 + surface[k].Sand * 0.5 - woods[k] * 0.5, 0, 1), (float)Clamp(open, 0, 1), (float)Clamp((y - water) / 40, 0, 1));
            }
        }
        // A skirt hides the cracks between tiles of different detail.
        float drop = (float)(cell * 0.8 + 4);
        for (int b = 0; b < Cells * 4; b++)
        {
            int src = Border(b), dst = n * n + b;
            pos[dst] = pos[src] - new Vector3(0, drop, 0);
            normal[dst] = normal[src];
            color[dst] = color[src];
        }
        Ground = Arrays(pos, normal, color, GroundIndex);
        GroundBox = new Aabb(new Vector3(0, (float)lo - drop, 0), new Vector3((float)(cell * Cells), (float)(hi - lo) + drop, (float)(cell * Cells)));
    }

    /// <summary>Land and sea in one. Color: water; sand above one half, forest below; how open to the sky; depth / 30.</summary>
    private void BuildFar(double[] h, SurfaceSample[] surface, double[] woods, double[] level, int m, double cell)
    {
        // Far away the lower water hides under the land, so heights above it are all that counts.
        var top = new double[h.Length];
        for (int k = 0; k < h.Length; k++) top[k] = Math.Max(h[k], double.IsNegativeInfinity(level[k]) ? 0 : level[k]);
        BuildGround(top, surface, woods, level, m, cell, Key.Level, 0);
        var color = Ground![(int)Mesh.ArrayType.Color].AsColorArray();
        const int n = Cells + 1;
        Color Mixed(int i, int j)
        {
            int k = (j + Pad) * m + i + Pad;
            double depth = level[k] - h[k];
            return color[j * n + i] with { R = depth > 0 ? 1 : 0, A = (float)Clamp(depth / 30, 0, 1) };
        }
        var mixed = new Color[color.Length];
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) mixed[j * n + i] = Mixed(i, j);
        for (int b = 0; b < Cells * 4; b++) mixed[n * n + b] = mixed[Border(b)];
        Ground[(int)Mesh.ArrayType.Color] = mixed;
        // The shader lowers far ground because the earth is round.
        GroundBox = GroundBox.Expand(new Vector3(0, GroundBox.Position.Y - 1400, 0));
    }

    /// <summary>Color: depth / 30, how open the water is (1 = sea, small = river), foam near the shore.</summary>
    private void BuildWater(double[] h, double[] level, int m, double cell, double sea)
    {
        const int n = Cells + 1;
        var id = new int[n * n];
        Array.Fill(id, -1);
        var pos = new List<Vector3>();
        var color = new List<Color>();
        var index = new List<int>();
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        bool Wet(int i, int j) => level[(j + Pad) * m + i + Pad] > h[(j + Pad) * m + i + Pad];

        int Vertex(int i, int j)
        {
            if (id[j * n + i] >= 0) return id[j * n + i];
            int k = (j + Pad) * m + i + Pad;
            double y = level[k];
            if (double.IsNegativeInfinity(y))
            {
                // Dry corner: carry the water into the bank, where the ground hides it.
                double sum = 0;
                int count = 0;
                for (int dj = -1; dj <= 1; dj++)
                {
                    for (int di = -1; di <= 1; di++)
                    {
                        double l = level[k + dj * m + di];
                        if (l <= h[k + dj * m + di]) continue;
                        sum += l;
                        count++;
                    }
                }
                y = count > 0 ? sum / count : sea;
            }
            lo = Math.Min(lo, y);
            hi = Math.Max(hi, y);
            double depth = Math.Max(0, y - h[k]), open = Smoothstep(4, 30, depth) * (Math.Abs(y - sea) < 0.6 ? 1 : 0.12);
            pos.Add(new Vector3((float)(i * cell), (float)y, (float)(j * cell)));
            color.Add(new Color((float)Clamp(depth / 30, 0, 1), (float)open, (float)(1 - Smoothstep(0, 4, depth)), 1));
            return id[j * n + i] = pos.Count - 1;
        }

        for (int j = 0; j < Cells; j++)
        {
            for (int i = 0; i < Cells; i++)
            {
                if (!(Wet(i, j) || Wet(i + 1, j) || Wet(i, j + 1) || Wet(i + 1, j + 1))) continue;
                int a = Vertex(i, j), b = Vertex(i + 1, j), c = Vertex(i, j + 1), d = Vertex(i + 1, j + 1);
                index.AddRange(new[] { a, b, c, b, d, c });
            }
        }
        if (index.Count == 0) return;
        var normal = new Vector3[pos.Count];
        Array.Fill(normal, Vector3.Up);
        Water = Arrays(pos.ToArray(), normal, color.ToArray(), index.ToArray());
        float size = (float)(cell * Cells);
        WaterBox = new Aabb(new Vector3(0, (float)lo - 3, 0), new Vector3(size, (float)(hi - lo) + 6, size));
    }

    private static Godot.Collections.Array Arrays(Vector3[] pos, Vector3[] normal, Color[] color, int[] index)
    {
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = pos;
        a[(int)Mesh.ArrayType.Normal] = normal;
        a[(int)Mesh.ArrayType.Color] = color;
        a[(int)Mesh.ArrayType.Index] = index;
        return a;
    }

    /// <summary>Vertex on the tile's edge, going round it once.</summary>
    private static int Border(int b)
    {
        const int n = Cells + 1;
        int i = b % Cells;
        return (b / Cells) switch
        {
            0 => i,
            1 => i * n + Cells,
            2 => Cells * n + Cells - i,
            _ => (Cells - i) * n,
        };
    }

    private static int[] MakeGroundIndex()
    {
        const int n = Cells + 1;
        var index = new List<int>();
        for (int j = 0; j < Cells; j++)
        {
            for (int i = 0; i < Cells; i++)
            {
                int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                // Split along (i+1, j) -> (i, j+1), like HeightField. Godot's front faces are clockwise.
                index.AddRange(new[] { a, b, c, b, d, c });
            }
        }
        for (int k = 0; k < Cells * 4; k++)
        {
            int next = (k + 1) % (Cells * 4), t0 = Border(k), t1 = Border(next), b0 = n * n + k, b1 = n * n + next;
            index.AddRange(new[] { t0, b0, t1, t1, b0, b1 });
        }
        return index.ToArray();
    }
}
