using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>The gates of a race: the next one bright, the one after it weaker, the others only just visible.</summary>
public sealed partial class GateView : Node3D
{
    private readonly List<(MeshInstance3D Frame, MeshInstance3D Curtain)> gates = new();
    private readonly ShaderMaterial next = Make(new Color(0.20f, 1.0f, 0.45f), 2.6f), then = Make(new Color(1.0f, 0.62f, 0.16f, 0.85f), 1.5f), rest = Make(new Color(0.75f, 0.88f, 1.0f, 0.34f), 1.0f), flash = Make(new Color(0.7f, 1, 0.8f, 0.8f), 2.2f);
    private double time, flashLeft;
    private int flashed = -1;

    private static ShaderMaterial Make(Color tone, float power)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/gate.gdshader") };
        m.SetShaderParameter("tone", tone);
        m.SetShaderParameter("power", power);
        return m;
    }

    public GateView(ResolvedCourse course)
    {
        Name = "Gates";
        ArrayMesh frame = Frame((float)ResolvedCourse.GateWidth / 2, (float)ResolvedCourse.GateHeight / 2), curtain = Curtain((float)ResolvedCourse.GateWidth / 2, (float)ResolvedCourse.GateHeight / 2);
        foreach (Gate g in course.Gates)
        {
            var place = new Node3D { Position = new Vector3((float)g.Center.X, (float)g.Center.Y, (float)g.Center.Z), Rotation = new Vector3(0, (float)Math.Atan2(-g.Normal.X, -g.Normal.Z), 0) };
            var f = new MeshInstance3D { Mesh = frame, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 60 };
            var c = new MeshInstance3D { Mesh = curtain, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            place.AddChild(f);
            place.AddChild(c);
            AddChild(place);
            gates.Add((f, c));
        }
    }

    /// <summary>A tube around the opening; its thickness is made by the shader.</summary>
    private static ArrayMesh Frame(float w, float h)
    {
        var mesh = new MeshWriter();
        Vector2[] corner = { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) };
        Vector2[] ring = { new(1, 1), new(1, -1), new(-1, -1), new(-1, 1) };
        for (int i = 0; i < 4; i++)
        {
            Vector2 a = corner[i], b = corner[(i + 1) % 4];
            for (int k = 0; k < 4; k++)
            {
                Vector2 r0 = ring[k], r1 = ring[(k + 1) % 4];
                Vector3 P(Vector2 c) => new(c.X * w, c.Y * h, 0);
                Vector3 N(Vector2 c, Vector2 r) => new(c.X * r.X, c.Y * r.X, r.Y);
                foreach (var (c, r) in new[] { (a, r0), (b, r0), (b, r1), (a, r0), (b, r1), (a, r1) }) mesh.Add(P(c), N(c, r), Colors.Black);
            }
        }
        return mesh.Build();
    }

    private static ArrayMesh Curtain(float w, float h)
    {
        var mesh = new MeshWriter();
        foreach (Vector2 c in new Vector2[] { new(0, 0), new(1, 0), new(1, 1), new(0, 0), new(1, 1), new(0, 1) }) mesh.Add(new Vector3((c.X * 2 - 1) * w, (c.Y * 2 - 1) * h, 0), Vector3.Back, new Color(1, 0, 0), c);
        return mesh.Build();
    }

    /// <summary>Lights up a gate that was just passed.</summary>
    public void Flash(int gate) => (flashed, flashLeft) = (gate, 0.35);

    /// <param name="at">Number of the next gate.</param>
    /// <param name="last">This is the last lap: what lies behind the last gate does not count.</param>
    /// <param name="over">The race is finished.</param>
    public void Refresh(int at, bool loop, bool last, bool over, double dt)
    {
        time = (time + dt) % 1000;
        flashLeft -= dt;
        next.SetShaderParameter("now", (float)time);
        int n = gates.Count;
        for (int i = 0; i < n; i++)
        {
            bool done = over || i < at && (!loop || last);
            ShaderMaterial m = i == flashed && flashLeft > 0 ? flash : over ? rest : i == at ? next : i == at + 1 || loop && !last && i == (at + 1) % n ? then : rest;
            var (frame, curtain) = gates[i];
            frame.Visible = !done || m == flash;
            frame.MaterialOverride = m;
            curtain.Visible = i == at && !over;
            curtain.MaterialOverride = next;
        }
    }
}
