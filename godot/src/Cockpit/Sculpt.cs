using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace SkyRacers;

/// <summary>
/// Sculpting: describe a shape by its distance function (negative inside) and get a smooth mesh.
/// Shapes joined with Smin flow into each other like clay, which boxes and tubes cannot do.
/// </summary>
public static class Sculpt
{
    /// <summary>Union with a soft joint of width k.</summary>
    public static float Smin(float a, float b, float k)
    {
        float h = Math.Max(k - Math.Abs(a - b), 0) / k;
        return Math.Min(a, b) - h * h * k * 0.25f;
    }

    /// <summary>A rod from a to b whose radius goes from ra to rb, with round ends.</summary>
    public static float Rod(Vector3 p, Vector3 a, Vector3 b, float ra, float rb)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0, 1);
        return (p - a - ab * t).Length() - Mathf.Lerp(ra, rb, t);
    }

    /// <summary>A box around the origin with rounded edges.</summary>
    public static float Box(Vector3 p, Vector3 half, float round)
    {
        Vector3 q = p.Abs() - half + Vector3.One * round;
        return q.Max(Vector3.Zero).Length() + Math.Min(Math.Max(q.X, Math.Max(q.Y, q.Z)), 0) - round;
    }

    public readonly record struct Result(Vector3[] Points, Vector3[] Normals, int[] Triangles);

    /// <summary>Turns the shape inside `box` into triangles about `cell` meters wide.</summary>
    public static Result Mesh(Func<Vector3, float> shape, Aabb box, float cell)
    {
        int nx = (int)(box.Size.X / cell) + 2, ny = (int)(box.Size.Y / cell) + 2, nz = (int)(box.Size.Z / cell) + 2;
        var value = new float[nx * ny * nz];
        Vector3 Corner(int i, int j, int k) => box.Position + new Vector3(i, j, k) * cell;
        Parallel.For(0, nz, k =>
        {
            for (int j = 0; j < ny; j++) for (int i = 0; i < nx; i++) value[(k * ny + j) * nx + i] = shape(Corner(i, j, k));
        });

        var id = new int[value.Length];
        Array.Fill(id, -1);
        var points = new List<Vector3>();
        for (int k = 0; k < nz - 1; k++)
        {
            for (int j = 0; j < ny - 1; j++)
            {
                for (int i = 0; i < nx - 1; i++)
                {
                    // One point per cell the surface passes through: the middle of its crossings.
                    Vector3 sum = Vector3.Zero;
                    int count = 0;
                    for (int a = 0; a < 8; a++)
                    {
                        for (int axis = 1; axis < 8; axis <<= 1)
                        {
                            if ((a & axis) != 0) continue;
                            int b = a | axis;
                            float va = value[((k + (a >> 2)) * ny + j + (a >> 1 & 1)) * nx + i + (a & 1)], vb = value[((k + (b >> 2)) * ny + j + (b >> 1 & 1)) * nx + i + (b & 1)];
                            if (va < 0 == vb < 0) continue;
                            sum += new Vector3(a & 1, a >> 1 & 1, a >> 2).Lerp(new Vector3(b & 1, b >> 1 & 1, b >> 2), va / (va - vb));
                            count++;
                        }
                    }
                    if (count == 0) continue;
                    id[(k * ny + j) * nx + i] = points.Count;
                    points.Add(Corner(i, j, k) + sum / count * cell);
                }
            }
        }

        var triangles = new List<int>();
        void Quad(int a, int b, int c, int d)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            triangles.AddRange(new[] { a, b, c, a, c, d });
        }
        for (int k = 1; k < nz - 1; k++)
        {
            for (int j = 1; j < ny - 1; j++)
            {
                for (int i = 1; i < nx - 1; i++)
                {
                    int at = (k * ny + j) * nx + i, x = 1, y = nx, z = nx * ny;
                    bool inside = value[at] < 0;
                    if (inside != value[at + x] < 0) Quad(id[at], id[at - y], id[at - y - z], id[at - z]);
                    if (inside != value[at + y] < 0) Quad(id[at], id[at - x], id[at - x - z], id[at - z]);
                    if (inside != value[at + z] < 0) Quad(id[at], id[at - x], id[at - x - y], id[at - y]);
                }
            }
        }

        Vector3[] p = points.ToArray();
        var normals = new Vector3[p.Length];
        float e = cell * 0.4f;
        Parallel.For(0, p.Length, i => normals[i] = new Vector3(
            shape(p[i] + new Vector3(e, 0, 0)) - shape(p[i] - new Vector3(e, 0, 0)),
            shape(p[i] + new Vector3(0, e, 0)) - shape(p[i] - new Vector3(0, e, 0)),
            shape(p[i] + new Vector3(0, 0, e)) - shape(p[i] - new Vector3(0, 0, e))).Normalized());
        return new Result(p, normals, triangles.ToArray());
    }
}

public enum Stuff { Paint, Plastic, Metal, Cloth, Rubber }

/// <summary>Color (linear), what it is made of, and how much light reaches it (1 = open, 0 = a deep corner).</summary>
public readonly record struct Look(Color Tint, Stuff Stuff = Stuff.Paint, float Open = 1)
{
    public static Look Grey(float v, Stuff stuff = Stuff.Paint, float open = 1) => new(new Color(v, v * 1.02f, v * 1.05f), stuff, open);
}

/// <summary>Builds cockpit parts from rounded shapes. Every shape is placed with <see cref="At"/>.</summary>
public sealed class PartWriter
{
    public readonly MeshWriter Out = new();
    public Transform3D At = Transform3D.Identity;

    /// <summary>Moves the following shapes to `origin`, turned by the given angles (radians).</summary>
    public PartWriter Place(Vector3 origin, float x = 0, float y = 0, float z = 0)
    {
        At = new Transform3D(Basis.FromEuler(new Vector3(x, y, z)), origin);
        return this;
    }

    public PartWriter Place(Transform3D at)
    {
        At = at;
        return this;
    }

    /// <summary>The shader squares colors, so dark tones keep their detail in 8 bits.</summary>
    private static Color Pack(Look l) => new(Mathf.Sqrt(l.Tint.R), Mathf.Sqrt(l.Tint.G), Mathf.Sqrt(l.Tint.B), l.Open);

    private void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Color color, Vector2 ua, Vector2 ub, Vector2 uc)
    {
        // Godot's front faces are clockwise.
        if ((b - a).Cross(c - a).Dot(na + nb + nc) > 0) (b, c, nb, nc, ub, uc) = (c, b, nc, nb, uc, ub);
        Out.Add(At * a, (At.Basis * na).Normalized(), color, ua);
        Out.Add(At * b, (At.Basis * nb).Normalized(), color, ub);
        Out.Add(At * c, (At.Basis * nc).Normalized(), color, uc);
    }

    private void Flat(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Color color, Vector2 uv) => Triangle(a, b, c, n, n, n, color, uv, uv, uv);

    /// <summary>A box with rounded-looking edges; the edges can show wear.</summary>
    public void Box(Vector3 center, Vector3 size, float bevel, Look look)
    {
        Color color = Pack(look);
        Vector2 face = new(0, (int)look.Stuff), edge = new(1, (int)look.Stuff);
        Vector3 h = size / 2, inner = h - Vector3.One * bevel;
        Vector3 P(int corner, int axis)
        {
            Vector3 v = Vector3.Zero;
            for (int k = 0; k < 3; k++) v[k] = ((corner >> k & 1) == 1 ? 1 : -1) * (k == axis ? h[k] : inner[k]);
            return center + v;
        }
        static Vector3 N(int corner, int axis)
        {
            Vector3 v = Vector3.Zero;
            v[axis] = (corner >> axis & 1) == 1 ? 1 : -1;
            return v;
        }
        for (int axis = 0; axis < 3; axis++)
        {
            int u = 1 << (axis + 1) % 3, v = 1 << (axis + 2) % 3;
            for (int side = 0; side < 2; side++)
            {
                int c = side << axis;
                Flat(P(c, axis), P(c | u, axis), P(c | u | v, axis), N(c, axis), color, face);
                Flat(P(c, axis), P(c | u | v, axis), P(c | v, axis), N(c, axis), color, face);
            }
            // The four edges running along this axis.
            int a1 = (axis + 1) % 3, a2 = (axis + 2) % 3;
            for (int k = 0; k < 4; k++)
            {
                int c0 = (k & 1) << a1 | (k >> 1) << a2, c1 = c0 | 1 << axis;
                Triangle(P(c0, a1), P(c1, a1), P(c1, a2), N(c0, a1), N(c1, a1), N(c1, a2), color, edge, edge, edge);
                Triangle(P(c0, a1), P(c1, a2), P(c0, a2), N(c0, a1), N(c1, a2), N(c0, a2), color, edge, edge, edge);
            }
        }
        for (int c = 0; c < 8; c++) Triangle(P(c, 0), P(c, 1), P(c, 2), N(c, 0), N(c, 1), N(c, 2), color, edge, edge, edge);
    }

    /// <summary>A round part around the Y axis from its outline (radius, height), bottom to top.</summary>
    public void Round((float R, float Y)[] outline, int sides, Look look, bool ridged = false)
    {
        Color color = Pack(look);
        for (int i = 0; i < outline.Length - 1; i++)
        {
            var (r0, y0) = outline[i];
            var (r1, y1) = outline[i + 1];
            float slope = Mathf.Atan2(r0 - r1, y1 - y0);
            bool narrow = Mathf.Abs(y1 - y0) + Mathf.Abs(r1 - r0) < 0.0025f;
            var uv = new Vector2(narrow ? 1 : 0, (int)look.Stuff);
            for (int j = 0; j < sides; j++)
            {
                float a0 = j * Mathf.Tau / sides, a1 = (j + 1) * Mathf.Tau / sides;
                float k0 = ridged && j % 2 == 0 ? 0.93f : 1, k1 = ridged && j % 2 == 1 ? 0.93f : 1;
                Vector3 d0 = new(Mathf.Cos(a0), 0, Mathf.Sin(a0)), d1 = new(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                Vector3 n0 = d0 * Mathf.Cos(slope) + Vector3.Up * Mathf.Sin(slope), n1 = d1 * Mathf.Cos(slope) + Vector3.Up * Mathf.Sin(slope);
                if (ridged && Mathf.Abs(slope) < 0.5f) n0 = n1 = (n0 + n1 + (d1 - d0) * (j % 2 == 0 ? 2 : -2)).Normalized();
                Vector3 a = d0 * r0 * k0 + Vector3.Up * y0, b = d1 * r0 * k1 + Vector3.Up * y0, c = d1 * r1 * k1 + Vector3.Up * y1, d = d0 * r1 * k0 + Vector3.Up * y1;
                if (r0 > 0) Triangle(a, b, c, n0, n1, n1, color, uv, uv, uv);
                if (r1 > 0) Triangle(a, c, d, n0, n1, n0, color, uv, uv, uv);
            }
        }
    }

    /// <summary>A straight round rod.</summary>
    public void Rod(Vector3 from, Vector3 to, float radius, Look look, int sides = 12)
    {
        Transform3D keep = At;
        Vector3 y = (to - from).Normalized(), x = y.Cross(Math.Abs(y.Z) > 0.9f ? Vector3.Right : Vector3.Back).Normalized();
        At = keep * new Transform3D(new Basis(x, y, x.Cross(y)), from);
        float length = from.DistanceTo(to), b = Math.Min(radius * 0.25f, length * 0.2f);
        Round(new[] { (0f, 0f), (radius - b, 0f), (radius, b), (radius, length - b), (radius - b, length), (0f, length) }, sides, look);
        At = keep;
    }

    /// <summary>A curved sheet from a grid of points; `outside` tells which side is seen.</summary>
    public void Sheet(Func<float, float, Vector3> at, int across, int along, Look look, Func<Vector3, Vector3> outside, Func<float, float, float>? open = null)
    {
        Vector3 Normal(float u, float v)
        {
            Vector3 n = (at(Math.Min(1, u + 0.01f), v) - at(Math.Max(0, u - 0.01f), v)).Cross(at(u, Math.Min(1, v + 0.01f)) - at(u, Math.Max(0, v - 0.01f))).Normalized();
            return n.Dot(outside(at(u, v))) < 0 ? -n : n;
        }
        var uv = new Vector2(0, (int)look.Stuff);
        for (int i = 0; i < across; i++)
        {
            for (int j = 0; j < along; j++)
            {
                float u0 = i / (float)across, u1 = (i + 1) / (float)across, v0 = j / (float)along, v1 = (j + 1) / (float)along;
                Color color = Pack(look with { Open = look.Open * (open?.Invoke((u0 + u1) / 2, (v0 + v1) / 2) ?? 1) });
                Vector3 a = at(u0, v0), b = at(u1, v0), c = at(u1, v1), d = at(u0, v1), na = Normal(u0, v0), nb = Normal(u1, v0), nc = Normal(u1, v1), nd = Normal(u0, v1);
                Triangle(a, b, c, na, nb, nc, color, uv, uv, uv);
                Triangle(a, c, d, na, nc, nd, color, uv, uv, uv);
            }
        }
    }

    /// <summary>A bent tube along `path` (0..1); a and b are the half sizes across it, b along Z where possible.</summary>
    public void Tube(Func<float, Vector3> path, int segments, float a, float b, int sides, Look look, Func<float, float>? scale = null)
    {
        Color color = Pack(look);
        var uv = new Vector2(0, (int)look.Stuff);
        (Vector3 P, Vector3 N) Ring(int i, int j)
        {
            float s = i / (float)segments, w = j * Mathf.Tau / sides, k = scale?.Invoke(s) ?? 1;
            Vector3 t = (path(Math.Min(1, s + 0.004f)) - path(Math.Max(0, s - 0.004f))).Normalized(), side = Math.Abs(t.Z) > 0.8f ? Vector3.Up : Vector3.Back;
            side = (side - t * side.Dot(t)).Normalized();
            Vector3 up = t.Cross(side);
            return (path(s) + up * Mathf.Cos(w) * a * k + side * Mathf.Sin(w) * b * k, (up * Mathf.Cos(w) * b + side * Mathf.Sin(w) * a).Normalized());
        }
        for (int i = 0; i < segments; i++)
        {
            for (int j = 0; j < sides; j++)
            {
                var (p0, n0) = Ring(i, j);
                var (p1, n1) = Ring(i, j + 1);
                var (p2, n2) = Ring(i + 1, j + 1);
                var (p3, n3) = Ring(i + 1, j);
                Triangle(p0, p1, p2, n0, n1, n2, color, uv, uv, uv);
                Triangle(p0, p2, p3, n0, n2, n3, color, uv, uv, uv);
            }
        }
    }

    /// <summary>A flat picture facing +Z around `center`; `area` is its part of the picture (0..1).</summary>
    public void Picture(Vector3 center, float width, float height, Rect2 area, float open = 1)
    {
        Vector3 r = new(width / 2, 0, 0), u = new(0, height / 2, 0), n = Vector3.Back;
        var color = new Color(1, 1, 1, open);
        Vector2 p = area.Position, e = area.End;
        Triangle(center - r + u, center + r + u, center + r - u, n, n, n, color, p, new(e.X, p.Y), e);
        Triangle(center - r + u, center + r - u, center - r - u, n, n, n, color, p, e, new(p.X, e.Y));
    }

    /// <summary>A sculpted shape. Hollows are darkened.</summary>
    public void Sculpted(Func<Vector3, float> shape, Aabb box, float cell, Look look)
    {
        Sculpt.Result r = Sculpt.Mesh(shape, box, cell);
        var uv = new Vector2(0, (int)look.Stuff);
        for (int i = 0; i < r.Triangles.Length; i += 3)
        {
            int a = r.Triangles[i], b = r.Triangles[i + 1], c = r.Triangles[i + 2];
            Vector3 mid = (r.Points[a] + r.Points[b] + r.Points[c]) / 3, n = (r.Normals[a] + r.Normals[b] + r.Normals[c]).Normalized();
            float open = Mathf.Clamp(shape(mid + n * 0.01f) / 0.01f, 0.25f, 1);
            Triangle(r.Points[a], r.Points[b], r.Points[c], r.Normals[a], r.Normals[b], r.Normals[c], Pack(look with { Open = look.Open * open }), uv, uv, uv);
        }
    }
}
