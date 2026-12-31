using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// What streams off a jet: vapor over the wings and around the body, smoke and fire from damage, and
/// sparks from a scrape. It moves with the jet; nothing here costs anything while it does not show.
/// </summary>
public sealed partial class JetAura : Node3D
{
    private readonly AirView air;
    private readonly ShaderMaterial cloud, smoke, fire;
    private readonly MeshInstance3D box;
    private readonly CpuParticles3D trail, flames, sparks;
    private float wing, cone, flown;
    private double scraping;
    /// <summary>For development: fixed amounts of wing cloud and cone.</summary>
    public Vector2? Forced { get; set; }

    public JetAura(JetModel model, AirView air)
    {
        this.air = air;
        Name = "Aura";
        cloud = air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/wing_cloud.gdshader"), RenderPriority = 3 });
        Vector4 e = model.WingEdges;
        float half = model.WingTip.X, front = Math.Min(Math.Min(e.X, e.Y), -2.8f), back = Math.Max(e.Z, e.W) + 3;
        var middle = new Vector3(0, 0.4f, (front + back) / 2);
        var size = new Vector3(half + 0.4f, 5.2f, (back - front) / 2 + 0.3f);
        cloud.SetShaderParameter("puff_map", PostView.PuffMap);
        cloud.SetShaderParameter("edges", e);
        cloud.SetShaderParameter("half_span", half);
        cloud.SetShaderParameter("box_middle", middle);
        cloud.SetShaderParameter("box_half", size);
        AddChild(box = new MeshInstance3D { Mesh = new BoxMesh { Size = size * 2 }, Position = Vector3.Zero, MaterialOverride = cloud, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false });
        // The shader works in jet axes, so the box is moved inside its mesh rather than as a node.
        var moved = new ArrayMesh();
        Godot.Collections.Array a = box.Mesh.SurfaceGetArrays(0);
        Vector3[] corners = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        for (int i = 0; i < corners.Length; i++) corners[i] += middle;
        a[(int)Mesh.ArrayType.Vertex] = corners;
        moved.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a);
        box.Mesh = moved;

        smoke = Puffs.Material(air, 0);
        fire = Puffs.Material(air, 1.1f, 2.6f);
        Vector3 tail = model.Nozzles[0].At + new Vector3(0, 0.4f, -2.5f);
        trail = Puffs.Emitter(smoke, 60, 1.5f, 4.6f, true, false);
        flames = Puffs.Emitter(fire, 26, 0.42f, 2.6f, true, false);
        foreach (CpuParticles3D p in new[] { trail, flames })
        {
            (p.Position, p.EmissionShape, p.EmissionSphereRadius, p.Direction, p.Spread) = (tail, CpuParticles3D.EmissionShapeEnum.Sphere, 0.5f, Vector3.Back, 7);
            (p.InitialVelocityMin, p.InitialVelocityMax, p.Gravity) = (20, 30, new Vector3(0, 1.5f, 0));
            AddChild(p);
        }
        flames.Color = new Color(0.04f, 0.037f, 0.035f, 0.8f);
        sparks = Puffs.Sparks(70, 0.55f, true, false);
        (sparks.Position, sparks.EmissionShape, sparks.EmissionBoxExtents) = (new Vector3(0, -1.0f, 2), CpuParticles3D.EmissionShapeEnum.Box, new Vector3(2.4f, 0.1f, 2));
        (sparks.Direction, sparks.Spread, sparks.InitialVelocityMin, sparks.InitialVelocityMax) = (new Vector3(0, 0.22f, 1).Normalized(), 16, 26, 60);
        AddChild(sparks);
    }

    /// <summary>The cloud flares up at the moment the jet gets faster than sound.</summary>
    public void Burst() => cone = 1.5f;

    /// <summary>The belly or a wing touches the ground.</summary>
    public void Scrape() => scraping = 0.7;

    /// <param name="jet">For G, speed and damage.</param>
    /// <param name="sun">1 in the sun, 0 behind a mountain.</param>
    /// <param name="dt">Seconds since the last frame.</param>
    public void Refresh(Aircraft jet, float sun, double dt)
    {
        FlightTelemetry t = jet.Flight.Telemetry;
        // Air rushing over a hard-working wing cools until its water shows, and around the whole jet right at
        // the speed of sound. Both need damp air, which lies low.
        double damp = 1 - MathUtil.Smoothstep(4500, 8500, jet.Position.Y);
        double pull = MathUtil.Smoothstep(4.2, 7.5, t.GLoad) * MathUtil.Smoothstep(90, 150, t.Speed), rush = MathUtil.Smoothstep(0.935, 0.985, t.Mach) * (1 - MathUtil.Smoothstep(1.02, 1.09, t.Mach)) * damp;
        pull *= damp;
        float follow = (float)MathUtil.DampFactor(7, dt);
        wing += ((float)pull - wing) * follow;
        cone += ((float)rush - cone) * follow;
        if (Forced is { } fixedAt) (wing, cone) = (fixedAt.X, fixedAt.Y);
        flown = (flown + (float)(t.Speed * dt) * 0.3f) % 1000;
        box.Visible = wing > 0.02f || cone > 0.02f;
        if (box.Visible)
        {
            cloud.SetShaderParameter("wing", wing > 0.02f ? wing : 0);
            cloud.SetShaderParameter("cone", cone > 0.02f ? cone : 0);
            cloud.SetShaderParameter("flown", flown);
            cloud.SetShaderParameter("sun_share", sun);
        }

        float health = (float)jet.Damage.Health;
        trail.Emitting = health < 0.7f && t.Speed > 25;
        flames.Emitting = health < 0.36f && t.Speed > 25;
        if (trail.Emitting)
        {
            float bad = Mathf.Clamp((0.7f - health) / 0.4f, 0, 1), grey = Mathf.Lerp(0.42f, 0.045f, bad);
            trail.Color = new Color(grey, grey, grey, Mathf.Lerp(0.22f, 0.7f, bad));
            smoke.SetShaderParameter("sun_share", sun);
        }
        scraping = Math.Max(0, scraping - dt);
        sparks.Emitting = scraping > 0;
    }

    /// <summary>After a respawn: nothing of the old jet may remain.</summary>
    public void Clear()
    {
        wing = cone = 0;
        scraping = 0;
        foreach (CpuParticles3D p in new[] { trail, flames, sparks })
        {
            p.Emitting = false;
            p.Restart();
            p.Emitting = false;
        }
    }

    public override void _ExitTree()
    {
        foreach (ShaderMaterial m in new[] { cloud, smoke, fire }) air.Unregister(m);
    }
}
