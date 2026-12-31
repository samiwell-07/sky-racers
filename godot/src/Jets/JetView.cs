using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>A ribbon that stays in the air behind a moving point and fades out.</summary>
public sealed partial class Trail : MeshInstance3D
{
    private struct Puff
    {
        public Vector3 At;
        public float Age, Strength, Length;
    }

    private readonly List<Puff> puffs = new();
    private readonly ArrayMesh mesh = new();
    private readonly float life, startWidth, endWidth, spacing;
    private float length;
    // Kept between frames, so that nothing has to be thrown away.
    private Vector3[] pos = Array.Empty<Vector3>();
    private Color[] color = Array.Empty<Color>();
    private Vector2[] uv = Array.Empty<Vector2>();

    public Trail(Material material, float life, float startWidth, float endWidth, float spacing = 5)
    {
        (this.life, this.startWidth, this.endWidth, this.spacing) = (life, startWidth, endWidth, spacing);
        Mesh = mesh;
        MaterialOverride = material;
        TopLevel = true;
        ExtraCullMargin = 16384;
        CastShadow = ShadowCastingSetting.Off;
    }

    public void Clear() => puffs.Clear();
    /// <summary>Where it was last fed.</summary>
    public Vector3 Head { get; private set; }

    /// <param name="head">Where the trail starts now.</param>
    /// <param name="strength">0..1; 0 adds nothing.</param>
    /// <param name="eye">Camera position: the ribbon faces it.</param>
    /// <param name="dt">Seconds since the last call.</param>
    public void Step(Vector3 head, float strength, Vector3 eye, double dt)
    {
        Head = head;
        for (int i = 0; i < puffs.Count; i++)
        {
            Puff p = puffs[i];
            p.Age += (float)dt;
            puffs[i] = p;
        }
        while (puffs.Count > 0 && puffs[0].Age > life) puffs.RemoveAt(0);
        float moved = puffs.Count > 0 ? puffs[^1].At.DistanceTo(head) : float.MaxValue;
        if (moved > 400) puffs.Clear();
        if (moved > spacing && (strength > 0.01f || (puffs.Count > 0 && puffs[^1].Strength > 0)))
        {
            length += Math.Min(moved, 100);
            puffs.Add(new Puff { At = head, Strength = strength, Length = length });
        }
        mesh.ClearSurfaces();
        if (puffs.Count < 2) return;
        int n = puffs.Count + 1;
        if (pos.Length != n * 2) (pos, color, uv) = (new Vector3[n * 2], new Color[n * 2], new Vector2[n * 2]);
        for (int i = 0; i < n; i++)
        {
            Puff p = i < puffs.Count ? puffs[i] : new Puff { At = head, Strength = strength, Length = length + moved };
            Vector3 before = i > 0 ? puffs[i - 1].At : p.At, after = i + 1 < puffs.Count ? puffs[i + 1].At : head;
            Vector3 side = (after - before).Cross(eye - p.At).Normalized();
            float f = p.Age / life, w = Mathf.Lerp(startWidth, endWidth, Mathf.Sqrt(f)) / 2;
            pos[i * 2] = p.At - side * w;
            pos[i * 2 + 1] = p.At + side * w;
            color[i * 2] = color[i * 2 + 1] = new Color(1, 1, 1, p.Strength * (1 - f) * (1 - f));
            uv[i * 2] = new Vector2(0, p.Length / 6);
            uv[i * 2 + 1] = new Vector2(1, p.Length / 6);
        }
        var a = new Godot.Collections.Array();
        a.Resize((int)Mesh.ArrayType.Max);
        a[(int)Mesh.ArrayType.Vertex] = pos;
        a[(int)Mesh.ArrayType.Color] = color;
        a[(int)Mesh.ArrayType.TexUV] = uv;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.TriangleStrip, a);
    }
}

/// <summary>A flying jet as the player sees it: the model, its flames, vapor and lights.</summary>
public sealed partial class JetView : Node3D
{
    private readonly ShaderMaterial flame, vapor;
    private readonly Node3D flames = new();
    private readonly Trail left, right;
    /// <summary>Whirls that roll up at the wing roots in a hard pull, and frozen exhaust high up.</summary>
    private readonly Trail[] roots = new Trail[2], frost = new Trail[2];
    private readonly Vector3 root;
    private readonly List<(Sprite3D Light, bool Blinks, float Phase)> lights = new();
    private readonly AirView air;
    private readonly Vec3 at = new();
    private readonly Quat turn = new();
    private double burn, spike, time;
    private bool lit;

    /// <param name="ghost">Below 1 it is see-through, without vapor and flames.</param>
    /// <param name="coarse">A cheaper model, for everyone but the player.</param>
    /// <param name="aura">With vapor, damage smoke and sparks.</param>
    public JetView(JetDefinition jet, JetLook look, AirView air, float ghost = 1, bool coarse = false, bool aura = true)
    {
        this.air = air;
        Model = JetBuilder.Build(jet, look, air, ghost, coarse);
        AddChild(Model.Root);
        flame = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/flame.gdshader") };
        foreach (JetNozzle n in Model.Nozzles)
            if (n.Burner) flames.AddChild(new MeshInstance3D { Mesh = FlameMesh(n.Radius), MaterialOverride = flame, Position = n.At - new Vector3(0, 0, 0.25f), Scale = new Vector3(1, n.FlatY, 1), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        Model.Root.AddChild(flames);
        vapor = air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/vapor.gdshader") });
        vapor.SetShaderParameter("noise_map", Noise.Texture);
        left = new Trail(vapor, 0.9f, 0.10f, 1.15f);
        right = new Trail(vapor, 0.9f, 0.10f, 1.15f);
        AddChild(left);
        AddChild(right);
        Vector3 tip = Model.WingTip;
        root = new Vector3(tip.X * 0.27f, Model.WingHeight + 0.55f, Mathf.Lerp(Model.WingEdges.X, Model.WingEdges.Z, 0.25f));
        for (int i = 0; i < 2; i++)
        {
            AddChild(roots[i] = new Trail(vapor, 0.30f, 0.30f, 1.7f, 2.5f));
            AddChild(frost[i] = new Trail(vapor, 24, 0.9f, 15, 34));
        }
        Lamp(new Vector3(-tip.X, tip.Y + 0.1f, tip.Z), new Color(1, 0.08f, 0.05f), false, 0);
        Lamp(new Vector3(tip.X, tip.Y + 0.1f, tip.Z), new Color(0.1f, 1, 0.3f), false, 0);
        foreach (Vector3 fin in Model.FinTips) Lamp(fin, new Color(1, 1, 1), true, fin.X);
        if (ghost < 1) flames.Visible = false;
        else if (aura) Model.Root.AddChild(Aura = new JetAura(Model, air));
    }

    public JetModel Model { get; }
    /// <summary>Vapor, damage smoke and sparks; ghosts have none.</summary>
    public JetAura? Aura { get; }
    public bool LightsOn { get; set; } = true;
    /// <summary>How hot the exhaust is, 0 to 1, and where it leaves the jet.</summary>
    public float Heat { get; private set; }
    public Vector3 Exhaust => Model.Root.GlobalTransform * new Vector3(0, Model.Nozzles[0].At.Y, Model.Nozzles[0].At.Z);
    /// <summary>The whole jet; its trails stay in any case.</summary>
    public bool ShowBody { get => Model.Root.Visible; set => Model.Root.Visible = value; }

    private float helmet;

    /// <summary>How far the pilot sees through the jet, 0 to 1.</summary>
    public void SetHelmet(float open)
    {
        if (Math.Abs(open - helmet) < 0.0005f) return;
        helmet = open;
        foreach (ShaderMaterial m in Model.Materials) m.SetShaderParameter("helmet", open);
        foreach (Node n in Model.Root.GetChildren()) if (n is Label3D number) number.Visible = open <= 0;
    }

    /// <summary>Makes room for the detailed cockpit around the pilot's eyes (jet axes); null closes the jet again.</summary>
    public void OpenCockpit(Vector3? eye)
    {
        bool open = eye is not null;
        if (Model.Cabin.Visible != open) return;
        Model.Cabin.Visible = Model.Canopy.Visible = !open;
        foreach (ShaderMaterial m in Model.Materials)
        {
            m.SetShaderParameter("cut_at", (eye ?? Vector3.Zero) + new Vector3(0, -0.35f, -0.4f));
            m.SetShaderParameter("cut_half", open ? new Vector3(0.50f, 0.55f, 1.05f) : Vector3.Zero);
            m.SetShaderParameter("close_up", open ? 5f : 1f);
        }
    }

    private static GradientTexture2D? glow;
    /// <summary>A soft round light.</summary>
    public static GradientTexture2D Glow => glow ??= new GradientTexture2D
        {
            Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f),
            Gradient = new Gradient { Offsets = new[] { 0f, 0.12f, 0.4f, 1f }, Colors = new[] { new Color(1, 1, 1), new Color(1, 1, 1, 0.8f), new Color(1, 1, 1, 0.15f), new Color(1, 1, 1, 0) } },
        };

    private void Lamp(Vector3 p, Color c, bool blinks, float phase)
    {
        var s = new Sprite3D { Texture = Glow, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, PixelSize = 0.016f, Modulate = c * 2.5f, Position = p, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        Model.Root.AddChild(s);
        if (!blinks) Model.Carried.Add((s, p.Y, p.X));
        lights.Add((s, blinks, phase));
    }

    private static ArrayMesh FlameMesh(float radius)
    {
        var w = new MeshWriter();
        const int rows = 10, sides = 18;
        Vector3 P(int i, int j, out Vector3 n)
        {
            float t = i / (float)rows, a = j * Mathf.Tau / sides, r = radius * (0.92f + 0.16f * Mathf.Sin(t * 3)) * (1 - t * t * 0.72f);
            n = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0.12f).Normalized();
            return new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, t * 7.5f);
        }
        for (int i = 0; i < rows; i++)
        {
            for (int j = 0; j < sides; j++)
            {
                Vector3 a = P(i, j, out Vector3 na), b = P(i, j + 1, out Vector3 nb), c = P(i + 1, j, out Vector3 nc), d = P(i + 1, j + 1, out Vector3 nd);
                Vector2 u0 = new(0, i / (float)rows), u1 = new(0, (i + 1) / (float)rows);
                w.Add(a, na, Colors.White, u0); w.Add(c, nc, Colors.White, u1); w.Add(b, nb, Colors.White, u0);
                w.Add(b, nb, Colors.White, u0); w.Add(c, nc, Colors.White, u1); w.Add(d, nd, Colors.White, u1);
            }
        }
        return w.Build();
    }

    public void ResetTrails()
    {
        left.Clear();
        right.Clear();
        foreach (Trail t in roots) t.Clear();
        foreach (Trail t in frost) t.Clear();
        Aura?.Clear();
    }

    /// <summary>Places the jet between the last two physics steps (alpha 0..1) and animates it.</summary>
    public void Refresh(Aircraft jet, double alpha, Vector3 eye, double dt)
    {
        time += dt;
        jet.Interpolate(alpha, at, turn);
        Model.Root.Transform = new Transform3D(new Basis(new Quaternion((float)turn.X, (float)turn.Y, (float)turn.Z, (float)turn.W)), new Vector3((float)at.X, (float)at.Y, (float)at.Z));
        Model.Pose(jet, dt);

        FlightTelemetry t = jet.Flight.Telemetry;
        double throttle = jet.Flight.State.Throttle, target = t.Afterburner ? 0.75 + 0.25 * (throttle - 0.85) / 0.15 : Math.Max(0, throttle - 0.6) * 0.5;
        burn += (target - burn) * Math.Min(1, dt * 8);
        // It lights with a bang: longer and brighter for a moment.
        if (t.Afterburner && !lit) spike = 0.55;
        lit = t.Afterburner;
        spike *= Math.Exp(-dt * 5);
        Heat = (float)(Math.Clamp(throttle, 0, 1) * 0.4 + burn * 0.6);
        flame.SetShaderParameter("power", (float)(burn * (1 + spike)));
        Model.Glow((float)(burn * (1 + spike)));
        flame.SetShaderParameter("now", (float)(time % 100));
        foreach (Node child in flames.GetChildren()) ((MeshInstance3D)child).Visible = burn > 0.03 && helmet <= 0;

        Model.Strips.Visible = LightsOn && helmet <= 0 && air.Night > 0.25f;
        float wet = (float)Math.Max(MathUtil.Smoothstep(3.6, 6.5, t.GLoad), MathUtil.Smoothstep(0.16, 0.26, Math.Abs(t.Aoa)) * MathUtil.Smoothstep(80, 140, t.Speed));
        if (dt > 0) Aura?.Refresh(jet, Model.SunShare, dt);
        Transform3D pose = Model.Root.GlobalTransform;
        Vector3 tip = Model.WingTip + new Vector3(0, Model.Flex, 0);
        // Whirls need a wing that meets the air at a steep angle, and damp air.
        float whirl = (float)(MathUtil.Smoothstep(0.13, 0.27, t.Aoa) * MathUtil.Smoothstep(75, 130, t.Speed) * (1 - MathUtil.Smoothstep(4500, 8500, at.Y))), ice = (float)(MathUtil.Smoothstep(7600, 8600, at.Y) * (1 - MathUtil.Smoothstep(17000, 20000, at.Y))) * 0.75f;
        for (int i = 0; i < 2; i++)
        {
            int side = i == 0 ? 1 : -1;
            roots[i].Step(pose * (root * new Vector3(side, 1, 1)), whirl * 0.62f, eye, dt);
            Vector3 pipe = Model.Nozzles[i % Model.Nozzles.Count].At;
            if (i < Model.Nozzles.Count) frost[i].Step(pose * (pipe + new Vector3(0, 0, 9)), ice, eye, dt);
        }
        right.Step(pose * tip, wet, eye, dt);
        left.Step(pose * new Vector3(-tip.X, tip.Y, tip.Z), wet, eye, dt);

        foreach (var (light, blinks, phase) in lights)
        {
            light.Visible = LightsOn && helmet <= 0 && (!blinks || (time * 1.1 + phase * 0.1) % 1 < 0.08);
            // Lamps shrink on screen with distance, but never vanish completely.
            light.PixelSize = 0.012f * Mathf.Clamp(light.GlobalPosition.DistanceTo(eye) / 60, 1, 14);
        }
    }

    public override void _ExitTree()
    {
        Model.Free();
        air.Unregister(vapor);
    }
}
