using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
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

    /// <summary>
    /// Working space that every thread keeps for its next tile. Throwing it away each time made the game
    /// stop for memory sweeps several times per minute.
    /// </summary>
    private sealed class Space
    {
        private const int Side = Cells + 1, Wide = Side + Pad * 2, Count = Side * Side + Cells * 4;
        public readonly double[] H = new double[Wide * Wide], Level = new double[Wide * Wide], Woods = new double[Wide * Wide], Top = new double[Wide * Wide], Wet = new double[Wide * Wide], None = new double[Wide * Wide];
        public readonly SurfaceSample[] Surface = new SurfaceSample[Wide * Wide];
        public readonly Vector3[] At = new Vector3[Count], Normal = new Vector3[Count];
        public readonly Color[] Color = new Color[Count];
        public readonly int[] Id = new int[Side * Side];
        public readonly bool[] Used = new bool[Side * Side];
        public readonly List<Vector3> WaterAt = new(Side * Side), WaterUp = new(Side * Side);
        public readonly List<Color> WaterColor = new(Side * Side);
        public readonly List<int> WaterIndex = new(Cells * Cells * 6), Net = new(Cells * Cells * 6 + Cells * 24);
        public readonly Dictionary<int, (Vector3 At, Vector3 Normal)> Shore = new();
    }

    [ThreadStatic] private static Space? own;

    public static TileData Build(IWorld world, PropPlacement placement, TileKey key)
    {
        double size = key.Size, cell = size / Cells, x0 = key.X * size, z0 = key.Z * size;
        const int n = Cells + 1, m = n + Pad * 2;
        Space s = own ??= new Space();
        double[] h = s.H, level = s.Level, woods = s.Woods;
        SurfaceSample[] surface = s.Surface;
        Array.Clear(surface);
        Array.Clear(woods);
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
        var shore = wet && !deep && key.Level <= 1 ? Shoreline(world, h, level, m, cell, x0, z0) : null;
        if (!deep) data.BuildGround(h, surface, woods, level, m, cell, key.Level, sea, shore);
        // Only near water moves with the waves and needs all its points.
        if (wet) data.BuildWater(h, level, m, cell, sea, shore, key.Level == 0);
        return data;
    }

    /// <summary>
    /// Points of the ground beside a shoreline move sideways until they lie on it. Without this the shore
    /// follows the square grid in steps; with it, it is as smooth as the water's real edge.
    /// </summary>
    private static Dictionary<int, (Vector3 At, Vector3 Normal)> Shoreline(IWorld world, double[] h, double[] level, int m, double cell, double x0, double z0)
    {
        Dictionary<int, (Vector3 At, Vector3 Normal)> shore = own!.Shore;
        shore.Clear();
        const int n = Cells + 1;
        // Too deep for its slope to be within reach of the shore.
        bool Stays(int k) => level[k] > h[k] && level[k] - h[k] > Hypot(h[k + 1] - h[k - 1], h[k + m] - h[k - m]) / 2 * 0.55;
        // On coarser tiles that guess is too bold: there all neighbours have to be wet as well.
        bool Inner(int k) => level[k] > h[k] && level[k - 1] > h[k - 1] && level[k + 1] > h[k + 1] && level[k - m] > h[k - m] && level[k + m] > h[k + m] && level[k - m + 1] > h[k - m + 1] && level[k + m - 1] > h[k + m - 1];
        bool close = cell < 20;
        // The outermost row stays: neighbouring tiles must meet there.
        for (int j = 1; j < n - 1; j++)
        {
            for (int i = 1; i < n - 1; i++)
            {
                int k = (j + Pad) * m + i + Pad;
                bool wet = level[k] > h[k], edge = false;
                double water = wet ? level[k] : double.NegativeInfinity;
                for (int way = 0; way < 6; way++)
                {
                    int q = k + (way switch { 0 => -1, 1 => 1, 2 => -m, 3 => m, 4 => 1 - m, _ => m - 1 });
                    bool other = level[q] > h[q];
                    edge |= other != wet;
                    if (other) water = Math.Max(water, level[q]);
                }
                if (!edge) continue;
                // A narrow river keeps the points in its bed: without them it would have no depth.
                if (wet)
                {
                    bool bed = false;
                    for (int dj = -1; dj <= 1 && !bed; dj++) for (int di = -1; di <= 1 && !bed; di++) bed = close ? Stays(k + dj * m + di) : Inner(k + dj * m + di);
                    if (!bed) continue;
                }
                double x = i * cell, z = j * cell, reach = cell * 0.46;
                bool found = false;
                for (int step = 0; step < 4; step++)
                {
                    const double near = 1.5;
                    double wx = x0 + x, wz = z0 + z, above = world.HeightAt(wx, wz) - water;
                    if (Math.Abs(above) < 0.12)
                    {
                        found = true;
                        break;
                    }
                    double gx = (world.HeightAt(wx + near, wz) - world.HeightAt(wx - near, wz)) / (2 * near), gz = (world.HeightAt(wx, wz + near) - world.HeightAt(wx, wz - near)) / (2 * near), steep = gx * gx + gz * gz;
                    if (steep < 1e-5) break;
                    x -= above * gx / steep;
                    z -= above * gz / steep;
                    double far = Hypot(x - i * cell, z - j * cell);
                    if (far <= reach) continue;
                    x = i * cell + (x - i * cell) * reach / far;
                    z = j * cell + (z - j * cell) * reach / far;
                }
                double side = cell, ax = x0 + x, az = z0 + z, y = found ? water : world.HeightAt(ax, az);
                Vector3 normal = new Vector3((float)(world.HeightAt(ax - side, az) - world.HeightAt(ax + side, az)), (float)(2 * side), (float)(world.HeightAt(ax, az - side) - world.HeightAt(ax, az + side))).Normalized();
                shore[k] = (new Vector3((float)x, (float)y, (float)z), normal);
            }
        }
        return shore;
    }

    /// <summary>
    /// The ground's triangles: from afar, smooth land needs only a few. The nearest tiles keep the full
    /// grid, split like HeightField, because trees stand and jets crash on exactly that.
    /// </summary>
    private static Span<int> Net(double[] h, SurfaceSample[] surface, double[] woods, double[] level, double[]? wet, int m, double cell, int lod, Dictionary<int, (Vector3 At, Vector3 Normal)>? shore)
    {
        if (lod == 0) return GroundIndex;
        // Such a tile is only shown from farther away than 0.85 of its width; a pixel is about 0.0012 of the distance.
        double high = 1 / (cell * Cells * 0.85 * 0.0016), bend = 1 / 0.10;
        const int n = Cells + 1;
        int At(int v) => (v / n + Pad) * m + v % n + Pad;
        List<int> index = own!.Net;
        TriangleNet.Build(index, (va, vb, vm) =>
        {
            int a = At(va), b = At(vb), k = At(vm);
            if (shore is not null && shore.ContainsKey(k)) return 2;
            double Off(double pa, double pb, double p) => Math.Abs((pa + pb) / 2 - p);
            double Slope(int q, int way) => (h[q + way] - h[q - way]) / (2 * cell);
            // Every point along a waterline counts, or rivers would vanish under their own banks.
            bool dry = level[k] <= h[k];
            if (level[a] <= h[a] != dry || level[b] <= h[b] != dry) return 2;
            double worst = Math.Max(Off(h[a], h[b], h[k]) * high, Math.Max(Off(Slope(a, 1), Slope(b, 1), Slope(k, 1)), Off(Slope(a, m), Slope(b, m), Slope(k, m))) * bend);
            worst = Math.Max(worst, Math.Max(Off(surface[a].Paved, surface[b].Paved, surface[k].Paved), Off(surface[a].Sand, surface[b].Sand, surface[k].Sand)) * 5);
            worst = Math.Max(worst, Off(woods[a], woods[b], woods[k]) * 3);
            return wet is null ? worst : Math.Max(worst, Off(wet[a], wet[b], wet[k]) * 20);
        });
        // The skirt hangs from those points of the border that are left.
        bool[] used = own.Used;
        Array.Clear(used);
        foreach (int v in index) used[v] = true;
        int last = 0;
        for (int b = 1; b <= Cells * 4; b++)
        {
            int next = b % (Cells * 4);
            if (!used[Border(next)]) continue;
            int t0 = Border(last), t1 = Border(next), b0 = n * n + last, b1 = n * n + next;
            Add(index, t0, b0, t1, t1, b0, b1);
            last = next;
        }
        return CollectionsMarshal.AsSpan(index);
    }

    /// <summary>Color: paved; sand above one half, forest below; how open to the sky; height above the water / 40.</summary>
    private void BuildGround(double[] h, SurfaceSample[] surface, double[] woods, double[] level, int m, double cell, int lod, double sea, Dictionary<int, (Vector3 At, Vector3 Normal)>? shore = null, double[]? wet = null, double[]? depths = null, double[]? bed = null)
    {
        const int n = Cells + 1;
        Vector3[] pos = own!.At, normal = own.Normal;
        Color[] color = own.Color;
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
                if (shore is not null && shore.TryGetValue(k, out var moved)) (pos[v], normal[v]) = moved;
                // Hollows get less light than ridges: compare with the ground around at two distances.
                double near = (h[k - 1] + h[k + 1] + h[k - m] + h[k + m]) / 4 - y;
                double far = (h[k - 3] + h[k + 3] + h[k - 3 * m] + h[k + 3 * m]) / 4 - y;
                double open = 0.5 - near / cell * 1.1 - far / (cell * 3) * 1.3;
                double water = level[k] > double.NegativeInfinity ? level[k] : sea;
                color[v] = new Color((float)surface[k].Paved, (float)Clamp(0.5 + surface[k].Sand * 0.5 - woods[k] * 0.5, 0, 1), (float)Clamp(open, 0, 1), (float)Clamp((y - water) / 40, 0, 1));
                if (depths is not null) color[v] = color[v] with { R = wet![k] > 0 ? 1 : 0, A = (float)Clamp((depths[k] - bed![k]) / 30, 0, 1) };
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
        Ground = Arrays(pos, normal, color, Net(h, surface, woods, level, wet, m, cell, lod, shore));
        GroundBox = new Aabb(new Vector3(0, (float)lo - drop, 0), new Vector3((float)(cell * Cells), (float)(hi - lo) + drop, (float)(cell * Cells)));
    }

    /// <summary>Land and sea in one. Color: water; sand above one half, forest below; how open to the sky; depth / 30.</summary>
    private void BuildFar(double[] h, SurfaceSample[] surface, double[] woods, double[] level, int m, double cell)
    {
        // Far away the lower water hides under the land, so heights above it are all that counts.
        double[] top = own!.Top, wet = own.Wet;
        for (int k = 0; k < h.Length; k++) top[k] = Math.Max(h[k], double.IsNegativeInfinity(level[k]) ? 0 : level[k]);
        for (int k = 0; k < h.Length; k++) wet[k] = level[k] > h[k] ? 1 + Math.Min(1, (level[k] - h[k]) / 30) * 0.2 : 0;
        // Land and water are one surface here; `wet` keeps the line between them.
        BuildGround(top, surface, woods, own.None, m, cell, Key.Level, 0, null, wet, level, h);
        // The shader lowers far ground because the earth is round.
        GroundBox = GroundBox.Expand(new Vector3(0, GroundBox.Position.Y - 1400, 0));
    }

    /// <summary>Color: depth / 30, how open the water is (1 = sea, small = river), foam near the shore.</summary>
    private void BuildWater(double[] h, double[] level, int m, double cell, double sea, Dictionary<int, (Vector3 At, Vector3 Normal)>? shore, bool fine)
    {
        const int n = Cells + 1;
        int[] id = own!.Id;
        Array.Fill(id, -1);
        List<Vector3> pos = own.WaterAt, normal = own.WaterUp;
        List<Color> color = own.WaterColor;
        List<int> index = own.WaterIndex;
        pos.Clear();
        normal.Clear();
        color.Clear();
        index.Clear();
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
            var place = new Vector3((float)(i * cell), (float)y, (float)(j * cell));
            if (shore is not null && shore.TryGetValue(k, out var moved))
            {
                // Just under the edge of the ground, so that no gap can open.
                place = moved.At with { Y = (float)y };
                depth = Math.Max(0, y - moved.At.Y);
                // Across a narrow river, edges of the mesh run from bank to bank: a pale shore color would draw lines over the water.
                Vector3 down = new Vector3(moved.Normal.X, 0, moved.Normal.Z).Normalized() * (float)(4.2 / cell);
                for (double far = cell * 1.5; far < 75 && depth < 3; far += cell * 0.8)
                {
                    int q = (int)Math.Round(moved.At.X / cell + down.X * far / 4.2) + Pad, r = (int)Math.Round(moved.At.Z / cell + down.Z * far / 4.2) + Pad;
                    if (q < 1 || r < 1 || q >= m - 1 || r >= m - 1) break;
                    if (level[r * m + q] <= h[r * m + q]) depth = 3;
                }
                open = Smoothstep(4, 30, depth) * (Math.Abs(y - sea) < 0.6 ? 1 : 0.12);
            }
            pos.Add(place);
            normal.Add(Vector3.Up);
            color.Add(new Color((float)Clamp(depth / 30, 0, 1), (float)open, (float)(1 - Smoothstep(0, 4, depth)), 1));
            return id[j * n + i] = pos.Count - 1;
        }

        if (fine)
        {
            for (int j = 0; j < Cells; j++)
            {
                for (int i = 0; i < Cells; i++)
                {
                    if (!(Wet(i, j) || Wet(i + 1, j) || Wet(i, j + 1) || Wet(i + 1, j + 1))) continue;
                    int a = Vertex(i, j), b = Vertex(i + 1, j), c = Vertex(i, j + 1), d = Vertex(i + 1, j + 1);
                    Add(index, a, b, c, b, d, c);
                }
            }
        }
        else
        {
            // Everything the picture depends on, per point: whether it is wet, the depth, and the level itself.
            double Look(int v)
            {
                int k = (v / n + Pad) * m + v % n + Pad;
                double depth = level[k] - h[k];
                return depth <= 0 ? -20 : Math.Min(depth, 30) * 0.5 + Smoothstep(4, 30, depth) * 6 + (level[k] - sea) * 2;
            }
            List<int> net = own.Net;
            TriangleNet.Build(net, (a, b, k) => shore is not null && shore.ContainsKey((k / n + Pad) * m + k % n + Pad) ? 2 : Math.Abs((Look(a) + Look(b)) / 2 - Look(k)));
            for (int q = 0; q < net.Count; q += 3)
            {
                int a = net[q], b = net[q + 1], c = net[q + 2];
                if (!(Wet(a % n, a / n) || Wet(b % n, b / n) || Wet(c % n, c / n))) continue;
                index.Add(Vertex(a % n, a / n));
                index.Add(Vertex(b % n, b / n));
                index.Add(Vertex(c % n, c / n));
            }
        }
        if (index.Count == 0) return;
        Water = Arrays(CollectionsMarshal.AsSpan(pos), CollectionsMarshal.AsSpan(normal), CollectionsMarshal.AsSpan(color), CollectionsMarshal.AsSpan(index));
        float size = (float)(cell * Cells);
        WaterBox = new Aabb(new Vector3(0, (float)lo - 3, 0), new Vector3(size, (float)(hi - lo) + 6, size));
    }

    private static Godot.Collections.Array Arrays(Span<Vector3> pos, Span<Vector3> normal, Span<Color> color, Span<int> index)
    {
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = Variant.CreateFrom(pos);
        a[(int)Mesh.ArrayType.Normal] = Variant.CreateFrom(normal);
        a[(int)Mesh.ArrayType.Color] = Variant.CreateFrom(color);
        a[(int)Mesh.ArrayType.Index] = Variant.CreateFrom(index);
        return a;
    }

    private static void Add(List<int> to, int a, int b, int c, int d, int e, int f)
    {
        to.Add(a);
        to.Add(b);
        to.Add(c);
        to.Add(d);
        to.Add(e);
        to.Add(f);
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
