using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Everything a fight leaves in the air: tracers, missiles and their smoke, flares, bursts, pickups and the wall around it.</summary>
public sealed partial class ArmsView : Node3D
{
    private const int MostRounds = 420, MostFlares = 48;

    private sealed class Rocket
    {
        public required Node3D Body;
        public required Sprite3D Fire;
        public required Trail Smoke;
        public double Gone;
        public bool Here;
    }

    private sealed class Blast
    {
        public required CpuParticles3D Ball, Sparks;
        public required Sprite3D Flash;
        public double Age = 9;
    }

    private readonly AirView air;
    private readonly WeaponSystem arms;
    private readonly MultiMesh tracers;
    private readonly ShaderMaterial smoke, fire, dust, wall;
    private readonly Dictionary<(int, int), Rocket> rockets = new();
    private readonly Dictionary<Flare, Trail> flareSmoke = new();
    private readonly List<(Trail Trail, double Left)> fading = new();
    private readonly Sprite3D[] flares = new Sprite3D[MostFlares];
    private readonly Blast[] blasts = new Blast[5];
    private readonly CpuParticles3D[] hits = new CpuParticles3D[8];
    private readonly List<Node3D> pickups = new();
    private readonly Sprite3D muzzle;
    private readonly Mesh body;
    private readonly StandardMaterial3D paint;
    private double time, muzzleLeft;
    private int nextBlast, nextHit;

    public ArmsView(WeaponSystem arms, AirView air, Vector3 center, float zone)
    {
        (this.arms, this.air) = (arms, air);
        Name = "Arms";
        tracers = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new BoxMesh { Size = Vector3.One }, InstanceCount = MostRounds, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = tracers, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(new Vector3(-40000, -2000, -40000), new Vector3(80000, 40000, 80000)),
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, AlbedoColor = new Color(5, 5, 5), BlendMode = BaseMaterial3D.BlendModeEnum.Add, Transparency = BaseMaterial3D.TransparencyEnum.Alpha },
        });
        smoke = air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/vapor.gdshader") });
        smoke.SetShaderParameter("noise_map", Noise.Texture);
        fire = Puffs.Material(air, 1.25f, 2.4f);
        dust = Puffs.Material(air, 0);
        for (int i = 0; i < blasts.Length; i++)
        {
            CpuParticles3D ball = Puffs.Emitter(fire, 30, 1.7f, 11, false, true), sparks = Puffs.Sparks(70, 1.1f, false, true);
            (ball.EmissionShape, ball.EmissionSphereRadius, ball.Direction, ball.Spread) = (CpuParticles3D.EmissionShapeEnum.Sphere, 2, Vector3.Up, 180);
            (ball.InitialVelocityMin, ball.InitialVelocityMax, ball.DampingMin, ball.DampingMax, ball.Gravity, ball.Color) = (8, 30, 20, 30, new Vector3(0, 2, 0), new Color(0.07f, 0.065f, 0.06f, 0.9f));
            (sparks.Direction, sparks.Spread, sparks.InitialVelocityMin, sparks.InitialVelocityMax) = (Vector3.Up, 180, 25, 110);
            Sprite3D flash = Light(1.2f, new Color(8, 5, 2.4f));
            AddChild(ball);
            AddChild(sparks);
            blasts[i] = new Blast { Ball = ball, Sparks = sparks, Flash = flash };
        }
        for (int i = 0; i < hits.Length; i++)
        {
            CpuParticles3D p = hits[i] = Puffs.Emitter(dust, 9, 1.1f, 3.4f, false, true);
            (p.Direction, p.Spread, p.InitialVelocityMin, p.InitialVelocityMax, p.Gravity, p.Color) = (Vector3.Up, 24, 6, 17, new Vector3(0, -9, 0), new Color(0.38f, 0.33f, 0.26f, 0.7f));
            AddChild(p);
        }
        for (int i = 0; i < MostFlares; i++) flares[i] = Light(0.10f, new Color(9, 6.5f, 4));
        muzzle = Light(0.045f, new Color(7, 4.6f, 1.8f));
        body = new CapsuleMesh { Radius = 0.075f, Height = 3.1f, RadialSegments = 8, Rings = 2 };
        paint = new StandardMaterial3D { AlbedoColor = new Color(0.75f, 0.76f, 0.78f), Roughness = 0.5f };
        wall = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/zone.gdshader") };
        AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = zone, BottomRadius = zone, Height = (float)DogfightRules.Ceiling + 1000, CapTop = false, CapBottom = false, RadialSegments = 96, Rings = 6 }, Position = center with { Y = (float)DogfightRules.Ceiling / 2 - 500 }, MaterialOverride = wall, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        foreach (Pickup p in arms.Pickups) pickups.Add(MakePickup(p));
    }

    private Sprite3D Light(float size, Color c)
    {
        var s = new Sprite3D { Texture = JetView.Glow, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, PixelSize = size, Modulate = c, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(s);
        return s;
    }

    public static readonly (string Name, Color Tone)[] PickupLooks = { ("REPAIR", new Color(0.3f, 1, 0.45f)), ("MISSILES", new Color(1, 0.45f, 0.2f)), ("FLARES", new Color(1, 0.88f, 0.35f)) };

    private Node3D MakePickup(Pickup p)
    {
        var (name, tone) = PickupLooks[(int)p.Kind];
        var node = new Node3D { Position = ToGodot(p.Position) };
        var glow = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = tone * 2.2f, BlendMode = BaseMaterial3D.BlendModeEnum.Add, Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        for (int i = 0; i < 2; i++) node.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 24 - i * 8, OuterRadius = 25.6f - i * 8, Rings = 40, RingSegments = 6 }, MaterialOverride = glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        node.AddChild(new Label3D { Text = name, FontSize = 96, PixelSize = 0.11f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = tone, OutlineSize = 18, Position = new Vector3(0, 34, 0), Font = Ui.Bold });
        AddChild(node);
        return node;
    }

    private static Vector3 ToGodot(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    /// <summary>A burst in the air, from a missile.</summary>
    public void Burst(Vector3 at)
    {
        Blast b = blasts[nextBlast++ % blasts.Length];
        b.Age = 0;
        float sun = air.SunVisible(at);
        fire.SetShaderParameter("sun_share", sun);
        foreach (CpuParticles3D p in new[] { b.Ball, b.Sparks })
        {
            p.Position = at;
            p.Restart();
            p.Emitting = true;
        }
        b.Flash.Position = at;
    }

    /// <summary>A round strikes the ground.</summary>
    public void Strike(Vector3 at)
    {
        CpuParticles3D p = hits[nextHit++ % hits.Length];
        p.Position = at;
        p.Restart();
        p.Emitting = true;
    }

    public void Fire(Vector3 at) => (muzzle.Position, muzzleLeft) = (at, 0.03);

    /// <param name="ahead">Seconds since the last physics step, to draw everything where it is now.</param>
    public void Refresh(Vector3 eye, double ahead, double dt)
    {
        time += dt;
        wall.SetShaderParameter("now", (float)(time % 1000));
        muzzleLeft -= dt;
        muzzle.Visible = muzzleLeft > 0;
        Tracers(eye, ahead);
        foreach (Rocket r in rockets.Values) r.Here = false;
        foreach (Missile m in arms.Missiles) Fly((arms.Self, m.Id), m.Position, m.Velocity, m.Burning, eye, ahead, dt);
        foreach (ForeignMissile m in arms.Foreign) Fly((m.Owner, m.Id), m.Position, m.Velocity, m.Age < MissileRules.BurnTime, eye, ahead, dt);
        foreach (var (key, r) in rockets.ToArray())
        {
            if (r.Here) continue;
            // The smoke stays in the air for a while.
            r.Body.Visible = r.Fire.Visible = false;
            r.Smoke.Step(r.Body.Position, 0, eye, dt);
            if ((r.Gone += dt) < 6) continue;
            foreach (Node n in new Node[] { r.Body, r.Fire, r.Smoke }) n.QueueFree();
            rockets.Remove(key);
        }
        DrawFlares(eye, ahead, dt);
        foreach (Blast b in blasts)
        {
            b.Age += dt;
            float bright = Mathf.Max(0, 1 - (float)b.Age / 0.22f);
            b.Flash.Visible = bright > 0;
            b.Flash.Modulate = new Color(8, 5, 2.4f) * (bright * bright);
        }
        for (int i = 0; i < pickups.Count; i++)
        {
            pickups[i].Visible = arms.Pickups[i].Away <= 0;
            pickups[i].GetChild<Node3D>(0).Rotation = new Vector3((float)time * 0.9f, (float)time * 0.6f, 0);
            pickups[i].GetChild<Node3D>(1).Rotation = new Vector3(1.2f - (float)time * 0.7f, 0, (float)time * 1.1f);
        }
    }

    private void Tracers(Vector3 eye, double ahead)
    {
        int n = 0;
        foreach (Round r in arms.Rounds)
        {
            if (n >= MostRounds) break;
            Vector3 v = ToGodot(r.Velocity), at = ToGodot(r.Position) + v * (float)ahead, dir = v.Normalized();
            // Never thinner than about two dots on the screen.
            float far = at.DistanceTo(eye), wide = Mathf.Max(0.09f, far * 0.0016f), life = Mathf.Clamp(1.15f - (float)(r.Travelled / GunRules.Range), 0, 1);
            Vector3 side = dir.Cross(Math.Abs(dir.Y) < 0.95f ? Vector3.Up : Vector3.Right).Normalized();
            tracers.SetInstanceTransform(n, new Transform3D(new Basis(side * wide, side.Cross(dir) * wide, dir * 17), at));
            tracers.SetInstanceColor(n++, (r.Mine ? new Color(1, 0.62f, 0.22f) : new Color(1, 0.3f, 0.16f)) with { A = life });
        }
        tracers.VisibleInstanceCount = n;
    }

    private void Fly((int, int) key, Vec3 place, Vec3 velocity, bool burning, Vector3 eye, double ahead, double dt)
    {
        Vector3 v = ToGodot(velocity), at = ToGodot(place) + v * (float)ahead, dir = v.Normalized();
        if (!rockets.TryGetValue(key, out Rocket? r))
        {
            var node = new Node3D();
            node.AddChild(new MeshInstance3D { Mesh = body, MaterialOverride = paint, Rotation = new Vector3(Mathf.Pi / 2, 0, 0) });
            foreach (int turn in new[] { 0, 1 }) node.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.62f, 0.015f, 0.32f) }, MaterialOverride = paint, Position = new Vector3(0, 0, 1.3f), Rotation = new Vector3(0, 0, turn * Mathf.Pi / 2) });
            AddChild(node);
            r = rockets[key] = new Rocket { Body = node, Fire = Light(0.05f, new Color(9, 6, 3)), Smoke = new Trail(smoke, 5.5f, 0.5f, 7, 7) };
            AddChild(r.Smoke);
        }
        r.Here = true;
        r.Body.Transform = new Transform3D(Basis.LookingAt(dir, Math.Abs(dir.Y) < 0.99f ? Vector3.Up : Vector3.Right), at);
        r.Fire.Visible = burning;
        r.Fire.Position = at - dir * 1.8f;
        r.Fire.PixelSize = 0.045f * Mathf.Clamp(at.DistanceTo(eye) / 220, 1, 9) * (0.85f + GD.Randf() * 0.3f);
        r.Smoke.Step(at - dir * 2, burning ? 0.95f : 0.12f, eye, dt);
    }

    private void DrawFlares(Vector3 eye, double ahead, double dt)
    {
        int n = 0;
        foreach (Flare f in arms.Flares)
        {
            if (n >= MostFlares) break;
            Vector3 at = ToGodot(f.Position) + ToGodot(f.Velocity) * (float)ahead;
            Sprite3D s = flares[n++];
            float glow = Mathf.Clamp((float)(1 - f.Age / FlareRules.Life) * 2, 0, 1) * (0.75f + GD.Randf() * 0.5f);
            s.Visible = true;
            s.Position = at;
            s.Modulate = new Color(9, 6.5f, 4) * glow;
            s.PixelSize = 0.085f * Mathf.Clamp(at.DistanceTo(eye) / 260, 1, 9);
            if (!flareSmoke.TryGetValue(f, out Trail? t)) AddChild(t = flareSmoke[f] = new Trail(smoke, 2.2f, 0.4f, 4.5f, 4));
            t.Step(at, 0.55f * glow, eye, dt);
        }
        for (; n < MostFlares; n++) flares[n].Visible = false;
        foreach (Flare f in flareSmoke.Keys.Where(f => !arms.Flares.Contains(f)).ToArray())
        {
            fading.Add((flareSmoke[f], 2.3));
            flareSmoke.Remove(f);
        }
        for (int i = fading.Count - 1; i >= 0; i--)
        {
            var (t, left) = fading[i];
            t.Step(t.Head, 0, eye, dt);
            fading[i] = (t, left - dt);
            if (left - dt > 0) continue;
            t.QueueFree();
            fading.RemoveAt(i);
        }
    }

    public override void _ExitTree()
    {
        foreach (ShaderMaterial m in new[] { smoke, fire, dust }) air.Unregister(m);
    }
}
