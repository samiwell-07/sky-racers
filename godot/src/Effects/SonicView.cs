using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Watches the speed of sound: tells when a jet breaks through it, and draws the rings of vapor it pushes off.</summary>
public sealed partial class SonicView : Node3D
{
    private const double Life = 0.7;
    private readonly AirView air;
    private readonly MeshInstance3D[] rings = new MeshInstance3D[2];
    private readonly ShaderMaterial[] materials = new ShaderMaterial[2];
    private double age = 99;
    private bool slow = true;

    public SonicView(AirView air)
    {
        this.air = air;
        Name = "Sonic";
        for (int i = 0; i < rings.Length; i++)
        {
            materials[i] = air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/shock.gdshader"), RenderPriority = 4 });
            materials[i].SetShaderParameter("noise_map", Noise.Texture);
            AddChild(rings[i] = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = materials[i], CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false });
        }
    }

    /// <summary>For development: breaks the barrier now.</summary>
    public bool Force { get; set; }

    /// <summary>True in the frame in which the jet gets faster than sound.</summary>
    public bool Refresh(FlightTelemetry t, Transform3D jet, float length, float sun, double dt)
    {
        bool boom = Force || (slow && t.Mach >= 1);
        Force = false;
        if (t.Mach >= 1) slow = false;
        else if (t.Mach < 0.97) slow = true;
        if (boom) age = 0;
        age += dt;
        for (int i = 0; i < rings.Length; i++)
        {
            // The second ring comes off the tail a moment later. Both fall behind the jet.
            float f = (float)((age - i * 0.07) / Life);
            rings[i].Visible = f is >= 0 and < 1;
            if (!rings[i].Visible) continue;
            float size = 2.5f + (i == 0 ? 30 : 20) * Mathf.Pow(f, 0.6f);
            rings[i].Transform = new Transform3D(jet.Basis.Orthonormalized().Scaled(Vector3.One * 1), jet * new Vector3(0, 0, length * (i == 0 ? -0.1f : 0.35f) + f * 34)) * new Transform3D(Basis.FromScale(new Vector3(size, size, 1)), Vector3.Zero);
            materials[i].SetShaderParameter("age", f);
            materials[i].SetShaderParameter("sun_share", sun);
        }
        return boom;
    }

    /// <summary>A new flight: starting faster than sound is no boom.</summary>
    public void Clear(double mach) => (slow, age) = (mach < 1, 99);

    public override void _ExitTree()
    {
        foreach (ShaderMaterial m in materials) air.Unregister(m);
    }
}