using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>The shapes of trees and rocks in levels of detail: 0 to 2, and 3 for trees seen only from afar. Trees are 1 m high and get scaled.</summary>
public static class PropMeshes
{
    /// <summary>Spruce: a trunk under drooping, jagged tiers of branches.</summary>
    public static ArrayMesh Conifer(int detail)
    {
        var w = new MeshWriter();
        if (detail == 3) return Far(0.31f, 0.10f, 0.10f, 1, new Color(0.050f, 0.088f, 0.036f), new Color(0.030f, 0.056f, 0.025f));
        int tiers = detail == 0 ? 7 : detail == 1 ? 3 : 1, spikes = detail == 0 ? 9 : detail == 1 ? 6 : 5;
        var bark = new Color(0.075f, 0.05f, 0.035f);
        if (detail < 2) Cone(w, 0, 0.32f, 0.022f, 0.016f, detail == 0 ? 5 : 3, bark);
        var rand = Rng.Mulberry32(31);
        for (int t = 0; t < tiers; t++)
        {
            float f = t / (float)tiers, bottom = 0.13f + f * 0.8f, height = tiers == 1 ? 0.87f : 0.36f * (1 - f * 0.55f), top = Math.Min(1, bottom + height);
            float radius = 0.29f * Mathf.Pow(1 - f, 0.85f) + 0.02f;
            var tip = new Vector3(0, top, 0);
            float turn = (float)rand() * 6;
            int points = detail == 2 ? spikes : spikes * 2;
            for (int i = 0; i < points; i++)
            {
                Vector3 P(int k, out Color c)
                {
                    k %= points;
                    bool outer = detail == 2 || k % 2 == 0;
                    float a = turn + k * Mathf.Tau / points, r = radius * (outer ? 1 : 0.52f) * (0.88f + 0.24f * Frac(Mathf.Sin(k * 12.9f + t * 7.1f) * 437.5f));
                    // Tips droop and catch the light; the gaps between branches are dark.
                    c = outer ? new Color(0.062f, 0.105f, 0.042f) : new Color(0.016f, 0.034f, 0.016f);
                    return new Vector3(Mathf.Cos(a) * r, bottom + (outer ? -0.028f : 0.03f), Mathf.Sin(a) * r);
                }
                Vector3 p0 = P(i, out Color c0), p1 = P(i + 1, out Color c1);
                Vector3 Soft(Vector3 p) => new Vector3(p.X, radius * 0.75f, p.Z).Normalized();
                var c2 = new Color(0.04f, 0.075f, 0.032f);
                w.Add(p0, Soft(p0), c0);
                w.Add(tip, Soft((p0 + p1) / 2), c2);
                w.Add(p1, Soft(p1), c1);
            }
        }
        return w.Build();
    }

    /// <summary>Birch or oak: a trunk with a few uneven balls of leaves.</summary>
    public static ArrayMesh Broadleaf(int detail)
    {
        var w = new MeshWriter();
        if (detail == 3) return Far(0.33f, 0.56f, 0.24f, 0.95f, new Color(0.088f, 0.126f, 0.034f), new Color(0.042f, 0.060f, 0.018f));
        if (detail < 2) Cone(w, 0, 0.5f, 0.032f, 0.02f, detail == 0 ? 5 : 3, new Color(0.13f, 0.105f, 0.08f));
        int balls = detail == 0 ? 12 : detail == 1 ? 3 : 1;
        for (int b = 0; b < balls; b++)
        {
            float a = b * 2.4f, off = balls == 1 ? 0 : detail == 0 ? 0.10f + 0.11f * Frac(b * 0.618f) : 0.13f;
            var center = new Vector3(Mathf.Cos(a) * off, 0.62f + (balls > 1 ? Mathf.Sin(b * 1.9f) * (detail == 0 ? 0.19f : 0.12f) : 0), Mathf.Sin(a) * off);
            Ball(w, center, balls == 1 ? 0.33f : detail == 0 ? 0.165f + 0.05f * Frac(b * 0.377f) : 0.225f, 0, 0.22f, (p, n) =>
            {
                float shade = Mathf.Clamp(0.45f + (p.Y - 0.45f) * 1.3f, 0.25f, 1) * (0.75f + 0.5f * Frac(Mathf.Sin(p.X * 91 + p.Z * 53) * 91.7f));
                return new Color(0.105f, 0.15f, 0.04f) * shade;
            }, 0.7f);
        }
        return w.Build();
    }

    /// <summary>A tree of ten triangles: a ring of five corners, one above and one below it.</summary>
    private static ArrayMesh Far(float radius, float ring, float bottom, float top, Color light, Color dark)
    {
        var w = new MeshWriter();
        Vector3 up = new(0, top, 0), down = new(0, bottom, 0);
        for (int i = 0; i < 5; i++)
        {
            Vector3 At(int k) => new(Mathf.Cos(k % 5 * Mathf.Tau / 5) * radius * (k % 5 % 2 == 0 ? 1.06f : 0.92f), ring, Mathf.Sin(k % 5 * Mathf.Tau / 5) * radius);
            Vector3 a = At(i), b = At(i + 1);
            Vector3 Round(Vector3 p) => new Vector3(p.X, radius * 0.55f, p.Z).Normalized();
            w.Add(a, Round(a), light);
            w.Add(up, Vector3.Up, light * 1.05f);
            w.Add(b, Round(b), light);
            if (ring - bottom < 0.05f) continue;
            w.Add(a, Round(a), light);
            w.Add(b, Round(b), light);
            w.Add(down, Vector3.Up, dark);
        }
        return w.Build();
    }

    public static ArrayMesh Rock(int detail)
    {
        var w = new MeshWriter();
        Ball(w, Vector3.Zero, 1, detail == 0 ? 2 : detail == 1 ? 1 : 0, 0.3f, (p, n) => Colors.White * (0.75f + 0.25f * n.Y), 0);
        return w.Build();
    }

    private static float Frac(float v) => v - Mathf.Floor(v);

    private static void Cone(MeshWriter w, float y0, float y1, float r0, float r1, int sides, Color c)
    {
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * Mathf.Tau / sides, a1 = (i + 1) * Mathf.Tau / sides;
            Vector3 d0 = new(Mathf.Cos(a0), 0, Mathf.Sin(a0)), d1 = new(Mathf.Cos(a1), 0, Mathf.Sin(a1));
            Vector3 p = d0 * r0 + Vector3.Up * y0, q = d1 * r0 + Vector3.Up * y0, r = d1 * r1 + Vector3.Up * y1, s = d0 * r1 + Vector3.Up * y1;
            w.Add(p, d0, c);
            w.Add(s, d0, c);
            w.Add(q, d1, c);
            w.Add(q, d1, c);
            w.Add(s, d0, c);
            w.Add(r, d1, c);
        }
    }

    /// <summary>An uneven ball. `soft` blends flat faces (0) into round shading (1).</summary>
    private static void Ball(MeshWriter w, Vector3 center, float radius, int splits, float rough, Func<Vector3, Vector3, Color> color, float soft)
    {
        float g = (1 + Mathf.Sqrt(5)) / 2;
        Vector3[] v = { new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g), new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1) };
        int[] f = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
        Vector3 Shape(Vector3 d)
        {
            Vector3 q = d * 2.3f + center * 11;
            float bump = Mathf.Sin(q.X * 2.1f + q.Y * 1.3f) * Mathf.Sin(q.Y * 1.9f + q.Z * 1.7f) * 0.6f + Mathf.Sin(q.Z * 3.7f + q.X * 2.9f) * 0.4f;
            return d * radius * (1 + bump * rough);
        }
        void Face(Vector3 a, Vector3 b, Vector3 c, int level)
        {
            if (level > 0)
            {
                Vector3 ab = (a + b).Normalized(), bc = (b + c).Normalized(), ca = (c + a).Normalized();
                Face(a, ab, ca, level - 1);
                Face(ab, b, bc, level - 1);
                Face(ca, bc, c, level - 1);
                Face(ab, bc, ca, level - 1);
                return;
            }
            Vector3 p = Shape(a), q = Shape(b), r = Shape(c), n = (q - p).Cross(r - p).Normalized();
            if (n.Dot(p + q + r) < 0) n = -n;
            void Corner(Vector3 at, Vector3 round) => w.Add(center + at, n.Lerp(round, soft).Normalized(), color(center + at, n));
            Corner(p, a);
            Corner(r, c);
            Corner(q, b);
        }
        for (int i = 0; i < f.Length; i += 3) Face(v[f[i]].Normalized(), v[f[i + 1]].Normalized(), v[f[i + 2]].Normalized(), splits);
    }

    /// <summary>A 1 x 1 x 1 building with its base at the origin; UV2-free: the shader works from the position.</summary>
    /// <param name="top">Width of the top as a share of the base.</param>
    public static ArrayMesh Walls(float top = 1)
    {
        var w = new MeshWriter();
        float t = top / 2;
        w.Box(stackalloc Vector3[] { new(-0.5f, 0, -0.5f), new(0.5f, 0, -0.5f), new(0.5f, 0, 0.5f), new(-0.5f, 0, 0.5f), new(-t, 1, -t), new(t, 1, -t), new(t, 1, t), new(-t, 1, t) }, Colors.White);
        return w.Build();
    }

    /// <summary>A round tower 1 m wide and high.</summary>
    public static ArrayMesh RoundTower()
    {
        const int sides = 20;
        var w = new MeshWriter();
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.Tau / sides, b = (i + 1) * Mathf.Tau / sides;
            Vector3 n = new(Mathf.Cos(a), 0, Mathf.Sin(a)), m = new(Mathf.Cos(b), 0, Mathf.Sin(b)), p = n / 2, q = m / 2;
            w.Add(p, n, Colors.White);
            w.Add(q + Vector3.Up, m, Colors.White);
            w.Add(q, m, Colors.White);
            w.Add(p, n, Colors.White);
            w.Add(p + Vector3.Up, n, Colors.White);
            w.Add(q + Vector3.Up, m, Colors.White);
            w.Triangle(p + Vector3.Up, q + Vector3.Up, Vector3.Up, Colors.White, Vector3.Zero);
        }
        return w.Build();
    }

    /// <summary>A gable roof with small overhangs, ridge along Z.</summary>
    public static ArrayMesh Roof()
    {
        var w = new MeshWriter();
        Vector3 a = new(-0.55f, 0, -0.54f), b = new(0.55f, 0, -0.54f), c = new(0.55f, 0, 0.54f), d = new(-0.55f, 0, 0.54f), e = new(0, 1, -0.54f), f = new(0, 1, 0.54f), mid = new(0, 0.3f, 0);
        w.Quad(a, d, f, e, Colors.White, mid);
        w.Quad(b, c, f, e, Colors.White, mid);
        w.Triangle(a, b, e, Colors.White, mid);
        w.Triangle(d, c, f, Colors.White, mid);
        return w.Build();
    }
}
