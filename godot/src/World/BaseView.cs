using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// The air base on the paved apron beside the runway: open hangars, a control tower, fuel tanks, a turning
/// radar, parked jets, and a windsock that shows the real wind. Seeded worlds only; the classic canyon
/// has no room for it.
/// </summary>
public sealed partial class BaseView : Node3D
{
    private static readonly string[] Parked = { "f16", "a10", "typhoon", "f15" };
    private readonly WorldView world;
    private readonly List<(Vector3 Low, Vector3 High)> solids = new();
    private readonly List<JetModel> jets = new();
    private readonly Node3D radar = new(), sock = new();
    private readonly List<Node3D> rings = new();
    private readonly MeshInstance3D lamps;
    private readonly Node3D? pools;
    private readonly Vector3 origin;
    private double time;

    public BaseView(WorldView world)
    {
        this.world = world;
        Name = "Base";
        RunwayRect r = world.World.Airfield;
        origin = new Vector3((float)r.X, (float)r.Height, (float)r.Z);
        Position = origin;
        ShaderMaterial paint = world.Air.LitByLamp(world.Air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/solid.gdshader") }));
        paint.SetShaderParameter("photo_strength", 0f);
        lamps = new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, AlbedoColor = new Color(3, 3, 3), DisableFog = true } };
        AddChild(lamps);
        Windsock(paint, new Vector3((float)r.HalfWidth + 16, 0, (float)r.HalfLength - 170));
        if (world.World.Spec.IsClassic) return;

        var w = new MeshWriter();
        var lit = new MeshWriter();
        float back = (float)r.HalfWidth + 150, front = (float)r.HalfWidth + 45;
        foreach (float z in new[] { -150f, -88f, -26f }) Hangar(w, lit, new Vector3(back, 0, z));
        Tower(w, lit, new Vector3(back - 6, 0, 62));
        Tanks(w, new Vector3(back + 2, 0, 128));
        Radar(w, paint, new Vector3(back - 2, 0, 176));
        Markings(w, front);
        foreach (float z in new[] { -185f, 35f, 95f, 190f }) Mast(w, lit, new Vector3(back - 28, 0, z));
        AddChild(new MeshInstance3D { Mesh = w.Build(paint), CastShadow = GeometryInstance3D.ShadowCastingSetting.On, VisibilityRangeEnd = 9000 });
        lamps.Mesh = lit.Build();
        lamps.VisibilityRangeEnd = 9000;

        // Pools of light under the masts and in front of the hangars.
        pools = new Node3D { Visible = false };
        AddChild(pools);
        var shine = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BlendMode = BaseMaterial3D.BlendModeEnum.Add, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoTexture = JetView.Glow, AlbedoColor = new Color(0.40f, 0.34f, 0.24f), DisableFog = true };
        foreach (var (x, z, size) in new[] { (back - 46, -185f, 90f), (back - 46, 35f, 90f), (back - 46, 95f, 90f), (back - 46, 190f, 90f), (back - 40, -119f, 100f), (back - 40, -57f, 100f), (back, -150f, 46f), (back, -88f, 46f), (back, -26f, 46f) })
            pools.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(size, size) }, MaterialOverride = shine, Position = new Vector3(x, 0.16f, z), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 5000 });
    }

    public override void _Ready()
    {
        if (world.World.Spec.IsClassic) return;
        float front = (float)world.World.Airfield.HalfWidth + 45;
        for (int i = 0; i < Parked.Length; i++)
        {
            JetDefinition def = JetCatalog.Get(Parked[i]);
            JetModel m = JetBuilder.Build(def, new JetLook(Number: (11 + i * 7).ToString()), world.Air, coarse: true);
            var pose = new Aircraft(def);
            pose.Reset(new Vec3(), new Quat(), 0, 0, true);
            AddChild(m.Root);
            // Noses toward the taxiway, a little turned, as on a real flight line.
            m.Root.Transform = new Transform3D(new Basis(Vector3.Up, 1.22f), new Vector3(front + 48, (float)pose.GearHeight, -150 + i * 34));
            m.Pose(pose, 1);
            Far(m.Root);
            jets.Add(m);
            Solid(m.Root.Position + new Vector3(-7, -2, -7), m.Root.Position + new Vector3(7, 2.5f, 7));
        }
    }

    private static void Far(Node n)
    {
        if (n is GeometryInstance3D g) g.VisibilityRangeEnd = n is Label3D ? 350 : 1500;
        foreach (Node c in n.GetChildren()) Far(c);
    }

    private void Solid(Vector3 low, Vector3 high) => solids.Add((origin + low, origin + high));

    /// <summary>True if any of these points of a jet is inside a building or a parked jet.</summary>
    public bool Hits(Vec3[] points)
    {
        if (Math.Abs(points[0].X - origin.X) > 400 || points[0].Y > origin.Y + 80) return false;
        foreach (Vec3 p in points)
            foreach (var (a, b) in solids)
                if (p.X > a.X && p.X < b.X && p.Y > a.Y && p.Y < b.Y && p.Z > a.Z && p.Z < b.Z) return true;
        return false;
    }

    /// <param name="wind">Where the air moves to, in m/s.</param>
    public void Refresh(Vector3 wind, double dt)
    {
        time += dt;
        radar.Rotation = new Vector3(0, (float)(time * 1.1 % (Math.PI * 2)), 0);
        float speed = new Vector2(wind.X, wind.Z).Length(), flutter = (float)Math.Sin(time * 5.3) * 0.05f + (float)Math.Sin(time * 8.9) * 0.03f;
        if (speed > 0.2f) sock.Rotation = new Vector3(0, Mathf.Atan2(-wind.X, -wind.Z) + flutter, 0);
        // It hangs down when it is calm and stands straight out from about 8 m/s on.
        float droop = Mathf.Lerp(1.35f, 0.04f, Mathf.Clamp(speed / 8, 0, 1)), y = 0, along = 0;
        for (int i = 0; i < rings.Count; i++)
        {
            float a = droop * (0.55f + 0.18f * i) + flutter * i * 0.6f;
            rings[i].Position = new Vector3(0, y, -along);
            rings[i].Rotation = new Vector3(-Math.Min(a, 1.5f), 0, 0);
            y -= Mathf.Sin(Math.Min(a, 1.5f)) * 0.8f;
            along += Mathf.Cos(Math.Min(a, 1.5f)) * 0.8f;
        }
        bool dark = world.Air.Night > 0.1f || world.Air.SunLight.X + world.Air.SkyLight.X < 0.8f;
        if (lamps.Visible != dark) lamps.Visible = dark;
        if (pools is not null) pools.Visible = dark;
    }

    public override void _ExitTree()
    {
        foreach (JetModel m in jets) foreach (ShaderMaterial s in m.Materials) world.Air.Unregister(s);
    }

    // ------------------------------------------------------------------ buildings; -X is toward the runway

    private static readonly Color Concrete = new(0.34f, 0.34f, 0.33f), Steel = new(0.20f, 0.23f, 0.25f), Pale = new(0.46f, 0.47f, 0.46f), Dark = new(0.022f, 0.025f, 0.03f), Yellow = new(0.62f, 0.42f, 0.03f), White = new(0.62f, 0.62f, 0.60f), Red = new(0.46f, 0.045f, 0.03f), Green = new(0.15f, 0.19f, 0.13f);

    private static void Block(MeshWriter w, Vector3 at, float dx, float dy, float dz, Color c)
    {
        Vector3 a = at - new Vector3(dx / 2, 0, dz / 2), b = at + new Vector3(dx / 2, dy, dz / 2);
        w.Box(stackalloc[] { a, new(b.X, a.Y, a.Z), new(b.X, a.Y, b.Z), new(a.X, a.Y, b.Z), new(a.X, b.Y, a.Z), new(b.X, b.Y, a.Z), b, new(a.X, b.Y, b.Z) }, c);
    }

    private static void Tube(MeshWriter w, Vector3 at, float r0, float r1, float high, Color side, Color top, int sides = 18)
    {
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.Tau / sides, b = (i + 1) * Mathf.Tau / sides;
            Vector3 p = new(Mathf.Cos(a), 0, Mathf.Sin(a)), q = new(Mathf.Cos(b), 0, Mathf.Sin(b)), up = new(0, high, 0);
            w.Quad(at + p * r0, at + q * r0, at + q * r1 + up, at + p * r1 + up, side, at + up / 2);
            w.Triangle(at + p * r1 + up, at + q * r1 + up, at + up, top, at);
        }
    }

    /// <summary>A vaulted hangar with its doors open toward the apron.</summary>
    private void Hangar(MeshWriter w, MeshWriter lit, Vector3 at)
    {
        const float half = 25, deep = 36, wall = 4.5f, top = 14.5f, thick = 0.7f;
        const int arcs = 14;
        Vector3 Arc(int i, float x, float inset)
        {
            float a = Mathf.Pi * i / arcs;
            return at + new Vector3(x, wall + Mathf.Sin(a) * (top - wall - inset), -Mathf.Cos(a) * (half - inset));
        }
        Vector3 inside = at + new Vector3(0, 3, 0);
        for (int i = 0; i < arcs; i++)
        {
            Color shell = i % 2 == 0 ? Green : Green * 0.86f;
            w.Quad(Arc(i, -deep / 2, 0), Arc(i + 1, -deep / 2, 0), Arc(i + 1, deep / 2, 0), Arc(i, deep / 2, 0), shell, inside);
            // The inside, seen through the door, and the edge between both.
            w.Quad(Arc(i, -deep / 2, thick), Arc(i + 1, -deep / 2, thick), Arc(i + 1, deep / 2, thick), Arc(i, deep / 2, thick), Steel * 0.35f, at + new Vector3(0, 60, (Arc(i, 0, 0).Z - at.Z) * 3));
            w.Quad(Arc(i, -deep / 2, 0), Arc(i + 1, -deep / 2, 0), Arc(i + 1, -deep / 2, thick), Arc(i, -deep / 2, thick), Pale, at + new Vector3(10, 3, 0));
            w.Triangle(Arc(i, deep / 2, 0), Arc(i + 1, deep / 2, 0), at + new Vector3(deep / 2, wall, 0), Green * 0.8f, inside);
            w.Triangle(Arc(i, deep / 2 - 0.4f, thick), Arc(i + 1, deep / 2 - 0.4f, thick), at + new Vector3(deep / 2 - 0.4f, wall, 0), Steel * 0.4f, at + new Vector3(deep, 3, 0));
        }
        foreach (int s in new[] { -1, 1 })
        {
            Block(w, at + new Vector3(0, 0, s * (half - thick / 2)), deep, wall, thick, Green * 0.9f);
            // Sliding doors, pushed to the sides.
            Block(w, at + new Vector3(-deep / 2 - 0.8f, 0, s * (half - 3.4f)), 0.5f, 9.2f, 7, Pale);
            Block(w, at + new Vector3(-deep / 2 - 1.5f, 0, s * (half - 5.2f)), 0.5f, 9.2f, 7, Pale * 0.92f);
        }
        Block(w, at + new Vector3(deep / 2 - 0.2f, 0, 0), 0.4f, wall, half * 2, Green * 0.8f);
        Block(w, at + new Vector3(0, 0.03f, 0), deep, 0.03f, half * 2 - 2, Concrete * 0.7f);
        // Things standing inside.
        Block(w, at + new Vector3(9, 0, -14), 3, 2.2f, 6, Red);
        Block(w, at + new Vector3(12, 0, 12), 5, 1.4f, 2.5f, Yellow);
        for (int i = -1; i <= 1; i++) Block(lit, at + new Vector3(-4, 11.4f, i * 9), 16, 0.12f, 0.6f, new Color(1, 0.92f, 0.76f));
        // Walls are solid; flying through the open door is allowed for those who dare.
        Solid(at + new Vector3(-deep / 2, 0, -half), at + new Vector3(deep / 2, 9, -half + 2.4f));
        Solid(at + new Vector3(-deep / 2, 0, half - 2.4f), at + new Vector3(deep / 2, 9, half));
        Solid(at + new Vector3(deep / 2 - 2, 0, -half), at + new Vector3(deep / 2 + 1, top, half));
        Solid(at + new Vector3(-deep / 2, 12.5f, -half * 0.6f), at + new Vector3(deep / 2, top + 0.5f, half * 0.6f));
    }

    private void Tower(MeshWriter w, MeshWriter lit, Vector3 at)
    {
        Block(w, at + new Vector3(8, 0, 0), 20, 7, 26, Pale);
        for (int i = 0; i < 6; i++)
        {
            Block(w, at + new Vector3(-2.1f, 3.6f, -10 + i * 4), 0.2f, 1.6f, 2.4f, Dark);
            if (i % 3 != 1) Block(lit, at + new Vector3(-2.24f, 3.7f, -10 + i * 4), 0.06f, 1.4f, 2.1f, new Color(0.50f, 0.36f, 0.20f));
        }
        Tube(w, at, 3.6f, 3.0f, 27, Pale, Pale, 12);
        Tube(w, at + new Vector3(0, 26, 0), 3.4f, 6.2f, 2.4f, White, Concrete, 8);
        // Leaning glass all around, posts at the corners, and a flat roof.
        Tube(w, at + new Vector3(0, 28.4f, 0), 5.3f, 6.1f, 3.4f, Dark, Dark, 8);
        Tube(lit, at + new Vector3(0, 28.7f, 0), 5.42f, 5.6f, 0.7f, new Color(0.16f, 0.30f, 0.20f), Colors.Black, 8);
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.Tau / 8;
            Vector3 d = new(Mathf.Cos(a), 0, Mathf.Sin(a));
            w.Beam(at + d * 5.35f + new Vector3(0, 28.4f, 0), at + d * 6.15f + new Vector3(0, 31.8f, 0), 0.3f, White);
        }
        Tube(w, at + new Vector3(0, 31.8f, 0), 6.9f, 6.6f, 0.9f, White, Concrete, 8);
        w.Beam(at + new Vector3(1, 32.6f, 1), at + new Vector3(1, 41, 1), 0.22f, Red);
        w.Beam(at + new Vector3(-2, 32.6f, 0), at + new Vector3(-2, 36, 0), 0.14f, White);
        Block(lit, at + new Vector3(1, 41, 1), 0.7f, 0.7f, 0.7f, new Color(1.6f, 0.07f, 0.04f));
        Solid(at + new Vector3(-6, 0, -6), at + new Vector3(6, 41, 6));
        Solid(at + new Vector3(-2, 0, -13), at + new Vector3(18, 7, 13));
    }

    private void Tanks(MeshWriter w, Vector3 at)
    {
        foreach (int s in new[] { -1, 1 })
        {
            Vector3 p = at + new Vector3(0, 0, s * 13);
            Tube(w, p, 9, 9, 9, White, Pale, 22);
            Tube(w, p + new Vector3(0, 9, 0), 9, 1, 1.6f, Pale, Pale, 22);
            w.Beam(p + new Vector3(-9.2f, 0, 0), p + new Vector3(-9.2f, 10, 0), 0.4f, Yellow);
            Solid(p + new Vector3(-9, 0, -9), p + new Vector3(9, 10.5f, 9));
        }
        Block(w, at + new Vector3(-13, 0, 0), 3, 2.4f, 5, Red);
        // A tanker waiting beside them.
        Vector3 t = at + new Vector3(-26, 0, 8);
        Block(w, t + new Vector3(0, 0.7f, -3.4f), 2.4f, 2.1f, 2.2f, Yellow);
        Block(w, t + new Vector3(0, 1.7f, -4.52f), 2.1f, 0.9f, 0.1f, Dark);
        Block(w, t + new Vector3(0, 0.9f, 1.2f), 2.3f, 2.0f, 6.4f, White);
        foreach (float z in new[] { -3.2f, 1.8f, 3.4f }) Block(w, t + new Vector3(0, 0, z), 2.5f, 0.9f, 0.9f, Dark);
    }

    private void Radar(MeshWriter w, Material paint, Vector3 at)
    {
        Tube(w, at, 2.4f, 1.3f, 13, Pale, Concrete, 10);
        Solid(at + new Vector3(-5, 0, -5), at + new Vector3(5, 19, 5));
        radar.Position = at + new Vector3(0, 13, 0);
        AddChild(radar);
        var d = new MeshWriter();
        // A curved reflector with ribs behind it and a horn in front.
        const int n = 10;
        for (int i = 0; i < n; i++)
        {
            Vector3 P(int k, float y)
            {
                float a = (k / (float)n - 0.5f) * 1.5f;
                return new Vector3(Mathf.Sin(a) * 7, y, -Mathf.Cos(a) * 7 + 6.2f - Math.Abs(y - 2.4f) * 0.25f);
            }
            foreach (int s in new[] { 1, -1 }) for (int k = 0; k < 2; k++) d.Quad(P(i, 0.6f + k * 1.8f), P(i + 1, 0.6f + k * 1.8f), P(i + 1, 2.4f + k * 1.8f), P(i, 2.4f + k * 1.8f), White * (i % 2 == 0 ? 1 : 0.9f), new Vector3(0, 2, s * 40));
        }
        d.Beam(new Vector3(0, 0, 0), new Vector3(0, 2.4f, -0.8f), 0.6f, Steel);
        d.Beam(new Vector3(0, 0.6f, 0), new Vector3(0, 1.8f, 4.6f), 0.25f, Steel);
        Block(d, new Vector3(0, 1.5f, 4.6f), 1.4f, 0.6f, 0.6f, Yellow);
        radar.AddChild(new MeshInstance3D { Mesh = d.Build(paint), VisibilityRangeEnd = 5000 });
    }

    private void Mast(MeshWriter w, MeshWriter lit, Vector3 at)
    {
        w.Beam(at, at + new Vector3(0, 19, 0), 0.45f, Steel);
        Block(w, at + new Vector3(-0.2f, 18.6f, 0), 0.7f, 1.2f, 3.6f, Steel);
        for (int i = 0; i < 4; i++) Block(lit, at + new Vector3(-0.66f, 18.8f, -1.35f + i * 0.9f), 0.12f, 0.75f, 0.7f, new Color(1.5f, 1.35f, 1.05f));
        Solid(at + new Vector3(-0.6f, 0, -1.8f), at + new Vector3(0.6f, 20, 1.8f));
    }

    /// <summary>Yellow lines: along the taxiway, and to each parking place.</summary>
    private static void Markings(MeshWriter w, float taxi)
    {
        void Stripe(Vector3 a, Vector3 b, float wide)
        {
            Vector3 side = (b - a).Cross(Vector3.Up).Normalized() * wide / 2, up = new(0, 0.05f, 0);
            w.Quad(a - side + up, a + side + up, b + side + up, b - side + up, Yellow, (a + b) / 2 - new Vector3(0, 5, 0));
        }
        Stripe(new(taxi, 0, -880), new(taxi, 0, 880), 0.6f);
        Stripe(new(taxi - 44, 0, 0), new(taxi, 0, 0), 0.6f);
        for (int i = 0; i < Parked.Length; i++)
        {
            Stripe(new(taxi, 0, -168 + i * 34), new(taxi + 24, 0, -159 + i * 34), 0.45f);
            Stripe(new(taxi + 24, 0, -159 + i * 34), new(taxi + 55, 0, -147.5f + i * 34), 0.45f);
        }
        foreach (float z in new[] { -200f, 200f }) Stripe(new(taxi + 12, 0, z), new(taxi + 118, 0, z), 0.5f);
    }

    /// <summary>A striped sleeve on a pole that points where the wind blows.</summary>
    private void Windsock(Material paint, Vector3 at)
    {
        var pole = new MeshWriter();
        pole.Beam(at, at + new Vector3(0, 6.2f, 0), 0.16f, White);
        AddChild(new MeshInstance3D { Mesh = pole.Build(paint), VisibilityRangeEnd = 2500 });
        sock.Position = at + new Vector3(0, 6, 0);
        AddChild(sock);
        for (int i = 0; i < 5; i++)
        {
            var w = new MeshWriter();
            float r0 = 0.55f - i * 0.07f, r1 = r0 - 0.07f;
            Color c = i % 2 == 0 ? new Color(0.72f, 0.13f, 0.02f) : White;
            for (int k = 0; k < 10; k++)
            {
                float a = k * Mathf.Tau / 10, b = (k + 1) * Mathf.Tau / 10;
                Vector3 P(float angle, float r, float z) => new(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, z);
                w.Quad(P(a, r0, 0), P(b, r0, 0), P(b, r1, -0.82f), P(a, r1, -0.82f), c, new Vector3(0, 0, -0.4f));
                w.Quad(P(a, r0 * 0.97f, 0), P(b, r0 * 0.97f, 0), P(b, r1 * 0.97f, -0.82f), P(a, r1 * 0.97f, -0.82f), c * 0.5f, P((a + b) / 2, 30, -0.4f));
            }
            var ring = new Node3D();
            ring.AddChild(new MeshInstance3D { Mesh = w.Build(paint), VisibilityRangeEnd = 2500 });
            sock.AddChild(ring);
            rings.Add(ring);
        }
    }
}
