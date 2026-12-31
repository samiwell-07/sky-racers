using System;
using System.Collections.Generic;
using Godot;

namespace SkyRacers;

/// <summary>Collects triangles with a color per corner and turns them into a mesh.</summary>
public sealed class MeshWriter
{
    private readonly List<Vector3> positions = new(), normals = new();
    private readonly List<Color> colors = new();
    private readonly List<Vector2> uvs = new();

    public int Triangles => positions.Count / 3;
    /// <summary>Colors may go up to 10, for shaders that undo it: stored as the root of a tenth.</summary>
    public bool WideColors { get; init; }

    /// <summary>A corner; give corners clockwise as seen from outside.</summary>
    public void Add(Vector3 p, Vector3 n, Color c, Vector2 uv = default)
    {
        positions.Add(p);
        normals.Add(n);
        colors.Add(c);
        uvs.Add(uv);
    }

    /// <summary>A flat triangle facing away from `inside`.</summary>
    public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color color, Vector3 inside)
    {
        Vector3 n = (b - a).Cross(c - a).Normalized();
        if (n.Dot((a + b + c) / 3 - inside) < 0) n = -n;
        else (b, c) = (c, b);
        Add(a, n, color);
        Add(b, n, color);
        Add(c, n, color);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3 inside)
    {
        Triangle(a, b, c, color, inside);
        Triangle(a, c, d, color, inside);
    }

    /// <summary>A solid from its 8 corners: bottom 0-3 in order around, top 4-7 above them.</summary>
    public void Box(ReadOnlySpan<Vector3> c, Color color)
    {
        Vector3 mid = Vector3.Zero;
        foreach (Vector3 p in c) mid += p / 8;
        Quad(c[0], c[1], c[2], c[3], color, mid);
        Quad(c[4], c[5], c[6], c[7], color, mid);
        for (int i = 0; i < 4; i++) Quad(c[i], c[(i + 1) % 4], c[(i + 1) % 4 + 4], c[i + 4], color, mid);
    }

    /// <summary>A square beam between two points.</summary>
    public void Beam(Vector3 a, Vector3 b, float thickness, Color color)
    {
        Vector3 dir = (b - a).Normalized(), u = dir.Cross(Math.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up).Normalized() * thickness / 2, v = dir.Cross(u.Normalized()) * thickness / 2;
        Box(stackalloc[] { a - u - v, a + u - v, a + u + v, a - u + v, b - u - v, b + u - v, b + u + v, b - u + v }, color);
    }

    public ArrayMesh Build(Material? material = null)
    {
        var mesh = new ArrayMesh();
        if (positions.Count == 0) return mesh;
        // Corners that are the same in every way are stored, and later computed, only once.
        var known = new Dictionary<(Vector3, Vector3, Color, Vector2), int>(positions.Count);
        var index = new int[positions.Count];
        int count = 0;
        for (int i = 0; i < index.Length; i++)
        {
            var corner = (positions[i], normals[i].Snapped(0.0005f), colors[i], uvs[i]);
            if (known.TryGetValue(corner, out int same))
            {
                index[i] = same;
                continue;
            }
            known[corner] = index[i] = count;
            (positions[count], normals[count], colors[count], uvs[count]) = (positions[i], normals[i], colors[i], uvs[i]);
            count++;
        }
        foreach (Action<int, int> cut in new Action<int, int>[] { positions.RemoveRange, normals.RemoveRange, colors.RemoveRange, uvs.RemoveRange }) cut(count, index.Length - count);
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Index] = index;
        a[(int)Mesh.ArrayType.Vertex] = positions.ToArray();
        a[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        a[(int)Mesh.ArrayType.Color] = WideColors ? colors.ConvertAll(c => new Color(Mathf.Sqrt(c.R / 10), Mathf.Sqrt(c.G / 10), Mathf.Sqrt(c.B / 10), c.A)).ToArray() : colors.ToArray();
        a[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a);
        if (material is not null) mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    public static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f).SrgbToLinear();
}
