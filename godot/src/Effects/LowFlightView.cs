using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// What a jet does to the surface below it: spray and a foaming wake on water, dust over land, a ring
/// from a sonic boom, and smoke from the tires at touchdown.
/// </summary>
public sealed partial class LowFlightView : Node3D
{
    private const int WakePoints = 15;
    private const double WakeLife = 6;

    private struct Mark
    {
        public float X, Z, Age, Strength;
    }

    private readonly CpuParticles3D plume, left, right, dust, tires;
    private readonly ShaderMaterial water, earth;
    private readonly WorldView world;
    private readonly Mark[] marks = new Mark[WakePoints];
    private readonly Vector4[] points = new Vector4[16];
    private int count;
    private double ringAge = 99;
    private Vector3 ringAt;

    public LowFlightView(WorldView world)
    {
        this.world = world;
        Name = "LowFlight";
        water = Puffs.Material(world.Air, 0);
        water.SetShaderParameter("airy", 1f);
        earth = Puffs.Material(world.Air, 0);
        // They move along with the jet and stream back from it: at this speed anything left standing in
        // the air would be behind the camera before it is seen.
        plume = Stream(water, 46, 0.85f, 5.4f, new Vector3(2.0f, 0.2f, 3), new Vector3(0, 8, 30), 11);
        left = Stream(water, 34, 0.65f, 4.6f, new Vector3(0.7f, 0.1f, 5), new Vector3(-10, 5, 30), 12);
        right = Stream(water, 34, 0.65f, 4.6f, new Vector3(0.7f, 0.1f, 5), new Vector3(10, 5, 30), 9);
        dust = Stream(earth, 54, 1.0f, 6.5f, new Vector3(4.5f, 0.2f, 5), new Vector3(0, 4, 28), 9);
        tires = Puffs.Emitter(earth, 22, 1.5f, 3.4f, false, true);
        (tires.EmissionShape, tires.EmissionBoxExtents, tires.Direction, tires.Spread) = (CpuParticles3D.EmissionShapeEnum.Box, new Vector3(1.9f, 0.1f, 1.5f), Vector3.Up, 50);
        (tires.InitialVelocityMin, tires.InitialVelocityMax, tires.Gravity, tires.Color) = (1.5f, 5, new Vector3(0, 0.8f, 0), new Color(0.62f, 0.63f, 0.66f, 0.5f));
        AddChild(tires);
    }

    private CpuParticles3D Stream(ShaderMaterial material, int amount, float life, float size, Vector3 box, Vector3 toward, float spread)
    {
        CpuParticles3D p = Puffs.Emitter(material, amount, life, size, true, false);
        (p.EmissionShape, p.EmissionBoxExtents, p.Direction, p.Spread) = (CpuParticles3D.EmissionShapeEnum.Box, box, toward.Normalized(), spread);
        (p.InitialVelocityMin, p.InitialVelocityMax, p.Gravity) = (26, 40, new Vector3(0, -toward.Y * 1.1f, 0));
        AddChild(p);
        return p;
    }

    /// <summary>Sends a ring over the ground or water below a sonic boom.</summary>
    public void Boom(Vector3 at) => (ringAge, ringAt) = (0, at);

    /// <summary>Smoke from tires that start to turn.</summary>
    public void Touchdown(Vector3 at)
    {
        tires.Position = at;
        tires.Restart();
        tires.Emitting = true;
    }

    /// <param name="jet">The jet's position, or null when none is flying.</param>
    public void Refresh(Vec3? jet, double heading, double agl, double speed, double mach, bool rolling, double dt)
    {
        // The faster, the farther down its pressure reaches.
        double reach = 12 + speed * 0.075, low = jet is null || rolling ? 0 : MathUtil.Smoothstep(reach, reach * 0.3, agl) * MathUtil.Smoothstep(70, 170, speed);
        bool on = low > 0.04, wet = false;
        if (on)
        {
            wet = world.World.WaterLevelAt(jet!.X, jet.Z) > world.World.HeightAt(jet.X, jet.Z);
            float y = (float)world.Ground.GetSurfaceHeight(jet.X, jet.Z), turn = (float)(-heading * MathUtil.Deg2Rad), share = world.Air.SunVisible(new Vector3((float)jet.X, y + 2, (float)jet.Z));
            var level = new Transform3D(new Basis(Vector3.Up, turn), new Vector3((float)jet.X, y + 0.3f, (float)jet.Z));
            plume.Transform = level.TranslatedLocal(new Vector3(0, 0, 8));
            left.Transform = level.TranslatedLocal(new Vector3(-5f, 0, 5));
            right.Transform = level.TranslatedLocal(new Vector3(5f, 0, 5));
            dust.Transform = level.TranslatedLocal(new Vector3(0, 0, 6));
            water.SetShaderParameter("sun_share", share);
            earth.SetShaderParameter("sun_share", share);
            plume.Color = new Color(0.86f, 0.91f, 0.95f, 0.62f * (float)low);
            left.Color = right.Color = new Color(0.86f, 0.91f, 0.95f, 0.30f * (float)low);
            dust.Color = new Color(0.30f, 0.25f, 0.17f, 0.42f * (float)low);
        }
        plume.Emitting = left.Emitting = right.Emitting = on && wet;
        dust.Emitting = on && !wet;
        Wake(jet, on && wet ? low : 0, mach, speed, dt);

        ringAge += dt;
        const double ringLife = 1.6;
        float radius = (float)(12 + ringAge * 340), fade = (float)Math.Max(0, 1 - ringAge / ringLife);
        world.Water.SetShaderParameter("boom_ring", ringAge < ringLife ? new Vector4(ringAt.X, ringAt.Z, radius, fade * fade) : Vector4.Zero);
    }

    /// <summary>Remembers the path over the water; the water itself draws the foam and the waves around it.</summary>
    private void Wake(Vec3? jet, double strength, double mach, double speed, double dt)
    {
        for (int i = 0; i < count; i++) marks[i].Age += (float)dt;
        while (count > 0 && marks[0].Age > WakeLife)
        {
            Array.Copy(marks, 1, marks, 0, --count);
        }
        if (jet is not null && (strength > 0 || (count > 0 && marks[count - 1].Strength > 0)))
        {
            var now = new Mark { X = (float)jet.X, Z = (float)jet.Z, Age = 0, Strength = (float)strength };
            // The last mark travels with the jet; every so often it stays behind and a new one takes over.
            double gap = Math.Max(20, speed * WakeLife / (WakePoints - 2));
            if (count >= 2 && MathUtil.Hypot(marks[count - 2].X - now.X, marks[count - 2].Z - now.Z) < gap) marks[count - 1] = now;
            else
            {
                if (count == WakePoints) Array.Copy(marks, 1, marks, 0, --count);
                marks[count++] = now;
            }
        }
        if (count < 2)
        {
            world.Water.SetShaderParameter("wake_count", 0);
            return;
        }
        // The outer waves: slow behind a slow jet, a wide shock wave behind a supersonic one.
        float arm = mach > 1.02 ? (float)Math.Min(260, speed / Math.Sqrt(mach * mach - 1)) : 34;
        Array.Clear(points);
        Vector4 area = new(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        for (int i = 0; i < count; i++)
        {
            Mark m = marks[i];
            float wide = 20 + m.Age * arm;
            points[i] = new Vector4(m.X, m.Z, m.Age, m.Strength);
            area = new Vector4(Math.Min(area.X, m.X - wide), Math.Min(area.Y, m.Z - wide), Math.Max(area.Z, m.X + wide), Math.Max(area.W, m.Z + wide));
        }
        world.Water.SetShaderParameter("wake", points);
        world.Water.SetShaderParameter("wake_area", area);
        world.Water.SetShaderParameter("wake_arm", arm);
        world.Water.SetShaderParameter("wake_count", count);
    }

    /// <summary>After a respawn: the old path ends.</summary>
    public void Clear() => count = 0;

    public override void _ExitTree()
    {
        world.Air.Unregister(water);
        world.Air.Unregister(earth);
    }
}