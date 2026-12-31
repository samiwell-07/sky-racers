using System;
using System.Collections.Generic;
using Godot;

namespace SkyRacers;

/// <summary>
/// Finds out what hides behind mountains, from a coarse map of the ground, and does not draw it.
/// Careful on purpose: the map holds the lowest ground around each point and the eye is lifted a
/// little, so something is skipped only when it is well out of sight.
/// </summary>
public sealed class Horizon
{
    private const float EyeLift = 14, Clearance = 8;
    private const int Rounds = 4;

    private sealed class Item
    {
        public Node3D Node = null!;
        public Aabb Box;
        public bool Hidden;
        public readonly List<GeometryInstance3D> Parts = new();
    }

    private readonly List<Item> items = new();
    private readonly Dictionary<Node3D, Item> byNode = new();
    private float[]? low;
    private int size, turn;
    private double x0, z0, cell;

    public bool Enabled { get; set; } = true;
    /// <summary>How many of the watched pieces are out of sight right now.</summary>
    public int HiddenCount { get; private set; }

    /// <summary>Watches a piece of the world. Its drawn children must all exist already.</summary>
    /// <param name="box">In world space.</param>
    public void Add(Node3D node, Aabb box)
    {
        var item = new Item { Node = node, Box = box };
        if (node is GeometryInstance3D self) item.Parts.Add(self);
        foreach (Node c in node.GetChildren()) if (c is GeometryInstance3D g) item.Parts.Add(g);
        items.Add(item);
        byNode[node] = item;
    }

    public void Remove(Node3D node)
    {
        if (!byNode.Remove(node, out Item? item)) return;
        // Order does not matter: fill the gap with the last one.
        int at = items.IndexOf(item);
        items[at] = items[^1];
        items.RemoveAt(items.Count - 1);
    }

    /// <summary>The lowest ground around each of `n` by `n` points. Can run on any thread.</summary>
    public static float[] Lowest(float[] heights, int n)
    {
        var next = new float[n * n];
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                float v = float.MaxValue;
                for (int b = Math.Max(0, j - 1); b <= Math.Min(n - 1, j + 1); b++)
                    for (int a = Math.Max(0, i - 1); a <= Math.Min(n - 1, i + 1); a++) v = Math.Min(v, heights[b * n + a]);
                next[j * n + i] = v;
            }
        }
        return next;
    }

    /// <summary>A new map from <see cref="Lowest"/>: points `step` meters apart from (x, z) on.</summary>
    public void SetGround(float[] lowest, int n, double step, double x, double z) => (low, size, cell, x0, z0) = (lowest, n, step, x, z);

    public void Forget() => low = null;

    /// <summary>Checks a quarter of all pieces each frame.</summary>
    public void Refresh(Vector3 eye)
    {
        turn = (turn + 1) % Rounds;
        eye.Y += EyeLift;
        int hidden = 0;
        for (int k = 0; k < items.Count; k++)
        {
            Item item = items[k];
            if (k % Rounds == turn)
            {
                bool hide = Enabled && low is not null && item.Node.Visible && IsHidden(eye, item.Box);
                if (hide != item.Hidden)
                {
                    item.Hidden = hide;
                    // Layers instead of Visible, which already has its own meaning for these nodes.
                    foreach (GeometryInstance3D g in item.Parts) g.Layers = hide ? 0u : 1u;
                }
            }
            if (item.Hidden) hidden++;
        }
        HiddenCount = hidden;
    }

    private bool IsHidden(Vector3 eye, Aabb box)
    {
        float dx = Math.Max(Math.Max(box.Position.X - eye.X, 0), eye.X - box.End.X), dz = Math.Max(Math.Max(box.Position.Z - eye.Z, 0), eye.Z - box.End.Z);
        if (dx * dx + dz * dz < 350 * 350) return false;
        // Every point of a grid over the top has to be out of sight.
        int points = box.Size.X > 1000 ? 5 : 3;
        for (int j = 0; j < points; j++)
            for (int i = 0; i < points; i++)
                if (!Blocked(eye, box.Position + new Vector3(box.Size.X * i / (points - 1), box.Size.Y, box.Size.Z * j / (points - 1)))) return false;
        return true;
    }

    private bool Blocked(Vector3 from, Vector3 to)
    {
        float dx = to.X - from.X, dz = to.Z - from.Z, length = MathF.Sqrt(dx * dx + dz * dz);
        for (float d = 90; d < length - 60; d *= 1.09f)
        {
            float t = d / length;
            int i = (int)((from.X + dx * t - x0) / cell), j = (int)((from.Z + dz * t - z0) / cell);
            if (i < 0 || j < 0 || i >= size || j >= size) return false;
            if (low![j * size + i] - Clearance > from.Y + (to.Y - from.Y) * t) return true;
        }
        return false;
    }
}
