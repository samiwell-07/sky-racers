using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// The jet's shadow on ground and water. The outline is a flat picture in the plane of the wings; each
/// point of it is carried along the sunlight to the ground, so banking and a low sun bend the shadow
/// as they should.
/// </summary>
public sealed partial class JetShadow : MeshInstance3D
{
    private const int Pixels = 128, Cells = 8, Probes = 4;
    private const float Highest = 900;
    private readonly AirView air;
    private readonly Func<double, double, double> surface;
    private readonly ShaderMaterial material;
    private readonly ArrayMesh mesh = new();
    private readonly float half;
    private readonly Vector3[] pos = new Vector3[(Cells + 1) * (Cells + 1)];
    private readonly Vector2[] uv = new Vector2[(Cells + 1) * (Cells + 1)];
    private static readonly int[] Index = MakeIndex();

    public JetShadow(string id, AirView air, Func<double, double, double> surface)
    {
        this.air = air;
        this.surface = surface;
        Name = "Shadow";
        JetSketch s = JetSketch.Of(id);
        half = Math.Max(s.Size.X, s.Size.Y) * 0.62f;
        material = air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/jet_shadow.gdshader"), RenderPriority = -90 });
        material.SetShaderParameter("outline", Picture(s, half));
        (Mesh, MaterialOverride, CastShadow, ExtraCullMargin, TopLevel, Visible) = (mesh, material, ShadowCastingSetting.Off, 16384, true, false);
    }

    private static ImageTexture Picture(JetSketch s, float half)
    {
        var data = new byte[Pixels * Pixels];
        for (int y = 0; y < Pixels; y++)
        {
            for (int x = 0; x < Pixels; x++)
            {
                int hits = 0;
                for (int k = 0; k < 4; k++) if (s.Covers(new Vector2((x + 0.25f + k % 2 * 0.5f) / Pixels * 2 - 1, (y + 0.25f + k / 2 * 0.5f) / Pixels * 2 - 1) * half)) hits++;
                data[y * Pixels + x] = (byte)(hits * 63.75f);
            }
        }
        var image = Image.CreateFromData(Pixels, Pixels, false, Image.Format.L8, data);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    private static int[] MakeIndex()
    {
        var index = new List<int>();
        for (int j = 0; j < Cells; j++)
        {
            for (int i = 0; i < Cells; i++)
            {
                int a = j * (Cells + 1) + i, b = a + 1, c = a + Cells + 1, d = c + 1;
                index.AddRange(new[] { a, b, c, b, d, c });
            }
        }
        return index.ToArray();
    }

    /// <param name="jet">The jet's pose, or null to hide the shadow.</param>
    /// <param name="center">Middle of the outline, behind the jet's origin (z).</param>
    /// <param name="agl">Height above the ground.</param>
    /// <param name="sun">1 in the sun, 0 in a mountain's shadow.</param>
    public void Refresh(Transform3D? jet, float center, double agl, float sun)
    {
        Vector3 light = air.SunDirection;
        Visible = jet is not null && agl < Highest && sun > 0.05f && light.Y > 0.05f;
        if (!Visible) return;
        Transform3D pose = jet!.Value;
        // A few heights around the shadow's middle are enough: the jet is small next to a hill.
        Vector3 foot = pose.Origin - light * (float)(agl / light.Y);
        float wide = half * 1.5f / Math.Max(0.35f, light.Y), step = wide * 2 / (Probes - 1);
        Span<float> ground = stackalloc float[Probes * Probes];
        for (int j = 0; j < Probes; j++) for (int i = 0; i < Probes; i++) ground[j * Probes + i] = (float)surface(foot.X - wide + i * step, foot.Z - wide + j * step);
        float Height(Span<float> h, float x, float z)
        {
            float u = Math.Clamp((x - foot.X + wide) / step, 0, Probes - 1.001f), v = Math.Clamp((z - foot.Z + wide) / step, 0, Probes - 1.001f);
            int i = (int)u, j = (int)v;
            return Mathf.Lerp(Mathf.Lerp(h[j * Probes + i], h[j * Probes + i + 1], u - i), Mathf.Lerp(h[(j + 1) * Probes + i], h[(j + 1) * Probes + i + 1], u - i), v - j);
        }
        const int n = Cells + 1;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)Cells, v = j / (float)Cells;
                Vector3 p = pose * new Vector3((u * 2 - 1) * half, 0, (v * 2 - 1) * half + center), q = p;
                // Down along the light, twice: the ground there may be higher or lower than below the jet.
                float y = Height(ground, foot.X, foot.Z);
                for (int k = 0; k < 2; k++)
                {
                    q = p - light * ((p.Y - y) / light.Y);
                    y = Height(ground, q.X, q.Z);
                }
                pos[j * n + i] = new Vector3(q.X, y + 0.10f + (float)agl * 0.002f, q.Z);
                uv[j * n + i] = new Vector2(u, v);
            }
        }
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = pos;
        a[(int)Mesh.ArrayType.TexUV] = uv;
        a[(int)Mesh.ArrayType.Index] = Index;
        mesh.ClearSurfaces();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a);
        // The sun is a disc: its half shade gets wider with distance.
        float shade = (float)(agl / light.Y) * 0.0093f;
        material.SetShaderParameter("blur", Mathf.Clamp(Mathf.Log(Math.Max(1, shade / (half * 2 / Pixels))) / Mathf.Log(2), 0, 5.5f));
        material.SetShaderParameter("strength", 0.66f * sun * (float)(1 - MathUtil.Smoothstep(Highest * 0.4, Highest, agl)));
    }

    public override void _ExitTree() => air.Unregister(material);
}