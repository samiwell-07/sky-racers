using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Particle emitters that share one look: fire, smoke, spray and sparks.</summary>
public static class Puffs
{
    /// <param name="local">True: the puffs move along with their parent.</param>
    public static CpuParticles3D Emitter(ShaderMaterial material, int amount, float life, float size, bool local, bool once)
    {
        var grow = new Curve();
        grow.AddPoint(new Vector2(0, 0.28f));
        grow.AddPoint(new Vector2(0.25f, 0.7f));
        grow.AddPoint(new Vector2(1, 1));
        return new CpuParticles3D
        {
            Mesh = new QuadMesh { Size = Vector2.One * size }, MaterialOverride = material, Amount = amount, Lifetime = life, LocalCoords = local, OneShot = once, Emitting = false,
            Explosiveness = once ? 0.92f : 0, Randomness = 0.5f, AngleMin = 0, AngleMax = 360, AngularVelocityMin = -30, AngularVelocityMax = 30,
            ScaleAmountMin = 0.55f, ScaleAmountMax = 1.25f, ScaleAmountCurve = grow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    public static ShaderMaterial Material(AirView air, float heat, float cooling = 2.2f)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/puff.gdshader") };
        m.SetShaderParameter("noise_map", Noise.Texture);
        m.SetShaderParameter("heat", heat);
        m.SetShaderParameter("cooling", cooling);
        return air.Register(m);
    }

    /// <summary>Glowing splinters, drawn out along their path.</summary>
    public static CpuParticles3D Sparks(int amount, float life, bool local, bool once)
    {
        var cool = new Gradient { Offsets = new[] { 0f, 0.3f, 1f }, Colors = new[] { new Color(1, 0.85f, 0.5f), new Color(1, 0.45f, 0.1f), new Color(0.4f, 0.05f, 0.01f, 0) } };
        return new CpuParticles3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.035f, 0.75f, 0.035f) }, Amount = amount, Lifetime = life, LocalCoords = local, OneShot = once, Emitting = false, Explosiveness = once ? 0.85f : 0, Randomness = 0.7f, ParticleFlagAlignY = true,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, AlbedoColor = new Color(7, 7, 7), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add },
            ColorRamp = cool, ScaleAmountMin = 0.5f, ScaleAmountMax = 1.5f, Gravity = new Vector3(0, -9.8f, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }
}

/// <summary>
/// What is left of a jet: a fireball that turns into a column of smoke, sparks, and pieces that fly
/// on, bounce and burn out. Over water most of it is spray.
/// </summary>
public sealed partial class CrashView : Node3D
{
    private const int Pieces = 22;

    private struct Piece
    {
        public Vector3 At, Speed, Axis, Size;
        public float Turn, Spin;
    }

    private readonly AirView air;
    private readonly Func<double, double, double> surface;
    private readonly ShaderMaterial fire, smoke, wreckMaterial;
    private readonly CpuParticles3D ball, column, sparks, spray, ring, leaves;
    private readonly MultiMeshInstance3D wreck;
    private readonly Sprite3D flash;
    private readonly Piece[] pieces = new Piece[Pieces];
    private readonly Random random = new();
    private double age = 99;
    private bool water;

    /// <param name="air">Sun and sky for the smoke.</param>
    /// <param name="surface">Height of ground or water.</param>
    public CrashView(AirView air, Func<double, double, double> surface)
    {
        this.air = air;
        this.surface = surface;
        Name = "Crash";
        fire = Puffs.Material(air, 1.25f, 2.0f);
        smoke = Puffs.Material(air, 0);
        ball = Puffs.Emitter(fire, 46, 2.6f, 15, false, true);
        (ball.EmissionShape, ball.EmissionSphereRadius, ball.Direction, ball.Spread) = (CpuParticles3D.EmissionShapeEnum.Sphere, 3.5f, Vector3.Up, 75);
        (ball.InitialVelocityMin, ball.InitialVelocityMax, ball.DampingMin, ball.DampingMax, ball.Gravity) = (6, 30, 14, 22, new Vector3(0, 5, 0));
        ball.Color = new Color(0.055f, 0.05f, 0.047f, 0.95f);
        column = Puffs.Emitter(smoke, 40, 8, 26, false, true);
        (column.Explosiveness, column.EmissionShape, column.EmissionSphereRadius, column.Direction, column.Spread) = (0.25f, CpuParticles3D.EmissionShapeEnum.Sphere, 4, Vector3.Up, 14);
        (column.InitialVelocityMin, column.InitialVelocityMax, column.DampingMin, column.DampingMax, column.Gravity) = (7, 17, 0.4f, 1.2f, new Vector3(0.6f, 0.5f, 0));
        ring = Puffs.Emitter(smoke, 34, 2.4f, 13, false, true);
        (ring.EmissionShape, ring.EmissionRingAxis, ring.EmissionRingRadius, ring.EmissionRingInnerRadius, ring.EmissionRingHeight) = (CpuParticles3D.EmissionShapeEnum.Ring, Vector3.Up, 4, 2, 0.5f);
        (ring.Direction, ring.Spread, ring.Flatness, ring.InitialVelocityMin, ring.InitialVelocityMax, ring.DampingMin, ring.DampingMax, ring.Gravity) = (Vector3.Right, 180, 0.94f, 16, 34, 16, 24, new Vector3(0, 0.8f, 0));
        spray = Puffs.Emitter(smoke, 60, 2.8f, 9, false, true);
        (spray.EmissionShape, spray.EmissionSphereRadius, spray.Direction, spray.Spread) = (CpuParticles3D.EmissionShapeEnum.Sphere, 3, Vector3.Up, 24);
        (spray.InitialVelocityMin, spray.InitialVelocityMax, spray.Gravity) = (14, 42, new Vector3(0, -17, 0));
        spray.Color = new Color(0.86f, 0.91f, 0.95f, 0.8f);
        leaves = Puffs.Emitter(smoke, 26, 0.9f, 3.2f, false, true);
        (leaves.EmissionShape, leaves.EmissionSphereRadius, leaves.Direction, leaves.Spread) = (CpuParticles3D.EmissionShapeEnum.Sphere, 3, Vector3.Up, 90);
        (leaves.InitialVelocityMin, leaves.InitialVelocityMax, leaves.Gravity, leaves.Color) = (3, 14, new Vector3(0, -7, 0), new Color(0.075f, 0.11f, 0.035f, 0.9f));
        sparks = Puffs.Sparks(120, 1.5f, false, true);
        (sparks.Direction, sparks.Spread, sparks.InitialVelocityMin, sparks.InitialVelocityMax) = (Vector3.Up, 80, 14, 62);
        foreach (Node n in new Node[] { ball, column, ring, spray, leaves, sparks }) AddChild(n);
        flash = new Sprite3D { Texture = JetView.Glow, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, PixelSize = 1.7f, Visible = false, NoDepthTest = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(flash);
        wreckMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/solid.gdshader") };
        wreckMaterial.SetShaderParameter("photo_strength", 0f);
        air.Register(wreckMaterial);
        var w = new MeshWriter();
        // A torn sheet of metal.
        w.Box(stackalloc[] { new Vector3(-0.5f, -0.5f, -0.4f), new Vector3(0.35f, -0.5f, -0.5f), new Vector3(0.5f, -0.4f, 0.3f), new Vector3(-0.3f, -0.5f, 0.5f), new Vector3(-0.35f, 0.5f, -0.5f), new Vector3(0.5f, 0.3f, -0.25f), new Vector3(0.25f, 0.5f, 0.5f), new Vector3(-0.5f, 0.35f, 0.35f) }, Colors.White);
        wreck = new MultiMeshInstance3D { Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = w.Build(), InstanceCount = Pieces }, MaterialOverride = wreckMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        AddChild(wreck);
    }

    private float Any(float lo, float hi) => lo + (float)random.NextDouble() * (hi - lo);

    private static void Burst(CpuParticles3D p, Vector3 at)
    {
        p.Position = at;
        p.Restart();
        p.Emitting = true;
    }

    /// <summary>A jet hits something hard at `at`, still moving with `speed`.</summary>
    public void Explode(Vector3 at, Vector3 speed, bool onWater, JetPaint paint, bool inAir = false)
    {
        water = onWater;
        age = 0;
        float share = air.SunVisible(at);
        fire.SetShaderParameter("sun_share", share);
        smoke.SetShaderParameter("sun_share", share);
        Vector3 on = speed.LimitLength(60) * 0.22f;
        ball.Amount = onWater ? 20 : 46;
        ball.Direction = (Vector3.Up * 12 + on).Normalized();
        column.Color = onWater ? new Color(0.45f, 0.47f, 0.5f, 0.35f) : new Color(0.05f, 0.047f, 0.045f, 0.75f);
        ring.Color = onWater ? new Color(0.86f, 0.91f, 0.95f, 0.7f) : new Color(0.27f, 0.22f, 0.15f, 0.65f);
        Burst(ball, at + Vector3.Up * 2);
        // High up there is neither dust nor a fire that goes on burning.
        if (!inAir)
        {
            Burst(column, at + Vector3.Up * 3);
            Burst(ring, at + Vector3.Up);
        }
        if (onWater) Burst(spray, at);
        else Burst(sparks, at + Vector3.Up);
        flash.Position = at + Vector3.Up * 3;
        wreck.Visible = true;
        Color skin = MeshWriter.Hex(paint.Base), dark = MeshWriter.Hex(paint.Dark), burnt = new(0.02f, 0.019f, 0.018f);
        for (int i = 0; i < Pieces; i++)
        {
            float big = i < 3 ? Any(1.8f, 3.4f) : Any(0.3f, 1.3f);
            pieces[i] = new Piece
            {
                At = at + new Vector3(Any(-2, 2), Any(1, 3), Any(-2, 2)), Speed = speed * Any(0.12f, 0.5f) + new Vector3(Any(-20, 20), Any(8, 34), Any(-20, 20)),
                Axis = new Vector3(Any(-1, 1), Any(-1, 1), Any(-1, 1)).Normalized(), Size = new Vector3(big, big * Any(0.06f, 0.3f), big * Any(0.4f, 1.1f)), Turn = Any(0, 6), Spin = Any(-14, 14),
            };
            wreck.Multimesh.SetInstanceColor(i, (i % 3) switch { 0 => skin, 1 => dark, _ => burnt });
        }
    }

    /// <summary>Twigs and leaves where a wing went through a treetop.</summary>
    public void Rip(Vector3 at)
    {
        smoke.SetShaderParameter("sun_share", air.SunVisible(at));
        Burst(leaves, at);
    }

    public void Refresh(double dt)
    {
        if (age > 12) return;
        age += dt;
        float bright = Mathf.Max(0, 1 - (float)age / 0.32f);
        flash.Visible = bright > 0;
        float power = bright * bright * (water ? 0.35f : 1);
        if (bright > 0) flash.Modulate = new Color(9 * power, 5.4f * power, 2.4f * power);
        if (age > 11.9)
        {
            wreck.Visible = false;
            return;
        }
        float step = (float)Math.Min(dt, 0.05);
        for (int i = 0; i < Pieces; i++)
        {
            ref Piece p = ref pieces[i];
            p.Speed += new Vector3(0, -9.8f, 0) * step - p.Speed * (0.25f * step);
            p.At += p.Speed * step;
            p.Turn += p.Spin * step;
            float ground = (float)surface(p.At.X, p.At.Z);
            if (p.At.Y < ground)
            {
                if (water) p.Speed = new Vector3(0, -1.5f, 0);
                else
                {
                    p.At.Y = ground;
                    p.Speed = new Vector3(p.Speed.X * 0.55f, Math.Abs(p.Speed.Y) * 0.28f, p.Speed.Z * 0.55f);
                    p.Spin *= 0.5f;
                    if (p.Speed.LengthSquared() < 1) p.Speed = Vector3.Zero;
                }
            }
            wreck.Multimesh.SetInstanceTransform(i, new Transform3D(new Basis(p.Axis, p.Turn).Scaled(Vector3.One) * Basis.FromScale(p.Size), p.At));
        }
    }

    public override void _ExitTree()
    {
        foreach (ShaderMaterial m in new[] { fire, smoke, wreckMaterial }) air.Unregister(m);
    }
}
