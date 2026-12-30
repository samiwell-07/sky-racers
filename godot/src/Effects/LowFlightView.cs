using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>What a fast, low jet stirs up: spray over water, dust over land.</summary>
public sealed partial class LowFlightView : Node3D
{
    private readonly CpuParticles3D spray, dust;
    private readonly WorldView world;
    private static GradientTexture2D? puff;

    public LowFlightView(WorldView world)
    {
        this.world = world;
        Name = "LowFlight";
        AddChild(spray = Emitter(130, 0.85f, 3.4f, 7));
        AddChild(dust = Emitter(80, 1.0f, 5.0f, 4));
    }

    private static CpuParticles3D Emitter(int amount, float life, float size, float rise)
    {
        puff ??= new GradientTexture2D
        {
            Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f),
            Gradient = new Gradient { Offsets = new[] { 0f, 0.35f, 1f }, Colors = new[] { new Color(1, 1, 1, 0.75f), new Color(1, 1, 1, 0.38f), new Color(1, 1, 1, 0) } },
        };
        var fade = new Gradient { Offsets = new[] { 0f, 0.08f, 1f }, Colors = new[] { new Color(1, 1, 1, 0), new Color(1, 1, 1, 0.55f), new Color(1, 1, 1, 0) } };
        var grow = new Curve();
        grow.AddPoint(new Vector2(0, 0.25f));
        grow.AddPoint(new Vector2(1, 1));
        return new CpuParticles3D
        {
            Mesh = new QuadMesh { Size = Vector2.One * size },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, BillboardKeepScale = true, VertexColorUseAsAlbedo = true, AlbedoTexture = puff, DisableReceiveShadows = true },
            // Moves along with the jet and streams back from it: at this speed anything left standing in
            // the air would be behind the camera before it is seen.
            Amount = amount, Lifetime = life, LocalCoords = true, Emitting = false, Randomness = 0.6f,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(4.5f, 0.2f, 5),
            Direction = new Vector3(0, rise, 24).Normalized(), Spread = 16, InitialVelocityMin = 17, InitialVelocityMax = 28, Gravity = new Vector3(0, -rise * 0.9f, 0),
            ScaleAmountMin = 0.6f, ScaleAmountMax = 1.8f, ScaleAmountCurve = grow, ColorRamp = fade, AngleMin = 0, AngleMax = 360,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    /// <param name="jet">The jet's position, or null when none is flying.</param>
    public void Refresh(Vec3? jet, double heading, double agl, double speed, bool rolling)
    {
        double low = jet is null || rolling ? 0 : MathUtil.Smoothstep(26, 7, agl) * MathUtil.Smoothstep(70, 150, speed);
        bool on = low > 0.05, wet = false;
        if (on)
        {
            wet = world.World.WaterLevelAt(jet!.X, jet.Z) > world.World.HeightAt(jet.X, jet.Z);
            float y = (float)world.Ground.GetSurfaceHeight(jet.X, jet.Z);
            spray.Position = dust.Position = new Vector3((float)jet.X, y + 0.3f, (float)jet.Z);
            spray.Rotation = dust.Rotation = new Vector3(0, (float)(-heading * MathUtil.Deg2Rad), 0);
            Vector3 light = world.Air.SkyLight + world.Air.SunLight * (0.55f * Math.Max(0.15f, world.Air.SunDirection.Y) * world.Air.SunVisible(spray.Position));
            Color Lit(float r, float g, float b, float alpha) => new(r * light.X, g * light.Y, b * light.Z, alpha * (float)low);
            spray.Color = Lit(0.85f, 0.9f, 0.95f, 0.75f);
            dust.Color = Lit(0.34f, 0.29f, 0.19f, 0.5f);
        }
        spray.Emitting = on && wet;
        dust.Emitting = on && !wet && agl < 18;
    }
}
