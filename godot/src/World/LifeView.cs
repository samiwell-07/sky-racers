using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Things that live in the world by themselves: ships that sail in wide circles on the open sea, and
/// flocks of gulls that scatter when a jet comes close. Where they are depends only on the world and
/// the time, so everyone finds the same ones.
/// </summary>
public sealed partial class LifeView : Node3D
{
    private const double SeaCell = 1700, SkyCell = 1500;
    private const int BirdsPerFlock = 16, Flocks = 6;

    private sealed class Ship
    {
        public MeshInstance3D Node = null!;
        public double X, Z, Radius, Speed, Phase;
        public Vector3 Half;
    }

    private sealed class Flock
    {
        public double X, Y, Z, Radius, Phase;
        public float Fear;
    }

    private readonly WorldView world;
    private readonly ShaderMaterial paint, foam, feathers;
    private readonly (ArrayMesh Hull, ArrayMesh Wake, Vector3 Half, double Speed, double Circle)[] kinds;
    private readonly Dictionary<(int, int), Ship?> ships = new();
    private readonly Dictionary<(int, int), Flock?> flocks = new();
    /// <summary>Airliners on their routes, far above everything.</summary>
    private readonly List<(Node3D Node, double Lane, double Y, double Offset, bool East)> liners = new();
    private readonly ShaderMaterial trail;
    private readonly MultiMeshInstance3D birds;
    private readonly Random random = new(5);
    private readonly float[] beat = new float[BirdsPerFlock * Flocks], lag = new float[BirdsPerFlock * Flocks], wide = new float[BirdsPerFlock * Flocks], high = new float[BirdsPerFlock * Flocks];
    private (int, int) shipsAt = (int.MaxValue, 0), birdsAt = (int.MaxValue, 0);
    private double time;

    public LifeView(WorldView world)
    {
        this.world = world;
        Name = "Life";
        paint = world.Air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/solid.gdshader") });
        paint.SetShaderParameter("photo_strength", 0f);
        foam = world.Air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/ship_wake.gdshader"), RenderPriority = -95 });
        foam.SetShaderParameter("noise_map", Noise.Texture);
        feathers = world.Air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/bird.gdshader") });
        kinds = new[]
        {
            (Freighter(), Wake(15, 420), new Vector3(16, 34, 105), 9.0, 620.0),
            (Ferry(), Wake(10, 300), new Vector3(11, 24, 55), 11.0, 480.0),
            (Trawler(), Wake(4.5f, 90), new Vector3(4, 12, 13), 5.5, 260.0),
            (Yacht(), Wake(2.4f, 46), new Vector3(3, 19, 8), 4.0, 230.0),
        };
        birds = new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = Gull(), InstanceCount = BirdsPerFlock * Flocks, VisibleInstanceCount = 0 },
            MaterialOverride = feathers, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 4000,
        };
        AddChild(birds);
        trail = world.Air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/contrail.gdshader") });
        trail.SetShaderParameter("noise_map", Noise.Texture);
        ArrayMesh liner = Airliner(), line = Contrail();
        for (int i = 0; i < 4; i++)
        {
            var node = new Node3D();
            node.AddChild(new MeshInstance3D { Mesh = liner, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            node.AddChild(new MeshInstance3D { Mesh = line, MaterialOverride = trail, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            AddChild(node);
            liners.Add((node, (i - 1.5) * 7500 + 3000 * random.NextDouble(), 9400 + i * 420, random.NextDouble(), i % 2 == 0));
        }
        for (int i = 0; i < beat.Length; i++) (beat[i], lag[i], wide[i], high[i]) = (random.NextSingle(), random.NextSingle(), random.NextSingle() - 0.5f, random.NextSingle() - 0.5f);
    }

    private static double Chance(int x, int z, int salt) => Rng.Mulberry32((uint)(x * 73856093 ^ z * 19349663 ^ salt * 83492791))();

    // ------------------------------------------------------------------ ships

    private bool OpenSea(double x, double z, double radius, double depth)
    {
        double sea = world.World.Config.WaterLevel;
        for (int i = 0; i < 9; i++)
        {
            double a = i * Math.PI / 4, r = i == 8 ? 0 : radius, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
            if (Math.Abs(world.World.WaterLevelAt(px, pz) - sea) > 0.5 || world.World.HeightAt(px, pz) > sea - depth) return false;
        }
        return true;
    }

    private Ship? Launch(int cx, int cz)
    {
        double luck = Chance(cx, cz, 1);
        int kind = luck < 0.05 ? 0 : luck < 0.10 ? 1 : luck < 0.19 ? 2 : luck < 0.36 ? 3 : -1;
        if (kind < 0) return null;
        var (hull, wake, half, speed, circle) = kinds[kind];
        double x = (cx + 0.2 + 0.6 * Chance(cx, cz, 2)) * SeaCell, z = (cz + 0.2 + 0.6 * Chance(cx, cz, 3)) * SeaCell;
        if (!OpenSea(x, z, circle + half.Z, kind == 0 ? 9 : 4)) return null;
        var node = new MeshInstance3D { Mesh = hull, MaterialOverride = paint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = kind < 2 ? 14000 : 5000 };
        node.AddChild(new MeshInstance3D { Mesh = wake, MaterialOverride = foam, Position = new Vector3(0, 0.35f, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 6500 });
        AddChild(node);
        return new Ship { Node = node, X = x, Z = z, Radius = circle, Speed = speed, Phase = Chance(cx, cz, 4) * Math.PI * 2, Half = half };
    }

    private void Sail(Vector3 eye)
    {
        int cx = (int)Math.Floor(eye.X / SeaCell), cz = (int)Math.Floor(eye.Z / SeaCell);
        const int reach = 5;
        if ((cx, cz) != shipsAt)
        {
            // One new cell per frame at most: asking for depths takes time.
            bool done = true;
            for (int z = cz - reach; z <= cz + reach && done; z++)
            {
                for (int x = cx - reach; x <= cx + reach && done; x++)
                {
                    if (ships.ContainsKey((x, z))) continue;
                    ships[(x, z)] = Launch(x, z);
                    done = false;
                }
            }
            if (done) shipsAt = (cx, cz);
            foreach (var key in new List<(int, int)>(ships.Keys))
            {
                if (Math.Abs(key.Item1 - cx) <= reach + 1 && Math.Abs(key.Item2 - cz) <= reach + 1) continue;
                ships[key]?.Node.QueueFree();
                ships.Remove(key);
            }
        }
        float sea = (float)world.World.Config.WaterLevel;
        foreach (Ship? s in ships.Values)
        {
            if (s is null) continue;
            double a = s.Phase + time * s.Speed / s.Radius;
            float roll = (float)(Math.Sin(time * 0.55 + s.Phase * 7) * 0.9 / (4 + s.Half.X)), pitch = (float)(Math.Sin(time * 0.71 + s.Phase * 3) * 1.1 / (6 + s.Half.Z));
            s.Node.Transform = new Transform3D(new Basis(Vector3.Up, (float)-a) * new Basis(Vector3.Right, pitch) * new Basis(Vector3.Back, roll), new Vector3((float)(s.X + Math.Cos(a) * s.Radius), sea, (float)(s.Z + Math.Sin(a) * s.Radius)));
            // It faces the way it goes: along the circle.
            s.Node.RotateObjectLocal(Vector3.Up, Mathf.Pi);
        }
    }

    /// <summary>For development: what is where.</summary>
    public string Census()
    {
        var text = new System.Text.StringBuilder();
        foreach (Ship? s in ships.Values) if (s is not null) text.Append($"ship {s.Half.Z * 2:0} m at {s.Node.Position.X:0},{s.Node.Position.Z:0}; ");
        foreach (var l in liners) text.Append($"airliner at {l.Node.Position}; ");
        foreach (Flock? f in flocks.Values) if (f is not null) text.Append($"birds at {f.X:0},{f.Y:0},{f.Z:0}; ");
        return text.ToString();
    }

    /// <summary>True if this point is inside a ship.</summary>
    public bool Hits(Vector3 p)
    {
        foreach (Ship? s in ships.Values)
        {
            if (s is null || s.Node.Position.DistanceSquaredTo(p) > 130 * 130) continue;
            Vector3 q = s.Node.Transform.AffineInverse() * p;
            if (Math.Abs(q.X) < s.Half.X && q.Y < s.Half.Y * 0.8f && Math.Abs(q.Z) < s.Half.Z) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ birds

    private Flock? Gather(int cx, int cz)
    {
        if (Chance(cx, cz, 11) > 0.45) return null;
        double x = (cx + Chance(cx, cz, 12)) * SkyCell, z = (cz + Chance(cx, cz, 13)) * SkyCell, y = world.Ground.GetSurfaceHeight(x, z);
        if (y > 260) return null;
        return new Flock { X = x, Z = z, Y = y + 34 + 70 * Chance(cx, cz, 14), Radius = 45 + 70 * Chance(cx, cz, 15), Phase = Chance(cx, cz, 16) * Math.PI * 2 };
    }

    private void Fly(Vector3 eye, Vector3? jet, double dt)
    {
        int cx = (int)Math.Floor(eye.X / SkyCell), cz = (int)Math.Floor(eye.Z / SkyCell);
        if ((cx, cz) != birdsAt)
        {
            birdsAt = (cx, cz);
            flocks.Clear();
            for (int z = cz - 1; z <= cz + 1; z++) for (int x = cx - 1; x <= cx + 1; x++) flocks[(x, z)] = Gather(x, z);
        }
        int at = 0;
        MultiMesh m = birds.Multimesh;
        foreach (Flock? f in flocks.Values)
        {
            if (f is null || at >= Flocks) continue;
            var middle = new Vector3((float)f.X, (float)f.Y, (float)f.Z);
            if (middle.DistanceTo(eye) > 1700) continue;
            bool scared = jet is { } j && j.DistanceTo(middle) < 230;
            f.Fear = Mathf.MoveToward(f.Fear, scared ? 1 : 0, (float)dt * (scared ? 1.6f : 0.12f));
            for (int i = 0; i < BirdsPerFlock; i++)
            {
                int k = at * BirdsPerFlock + i;
                double a = f.Phase + time * 9.5 / f.Radius + lag[k] * 1.1, r = f.Radius * (1 + wide[k] * 0.35) + f.Fear * (40 + 90 * lag[k]);
                var p = new Vector3((float)(f.X + Math.Cos(a) * r), (float)(f.Y + high[k] * 16 + Math.Sin(time * 0.5 + beat[k] * 9) * 3 - f.Fear * 22 * beat[k]), (float)(f.Z + Math.Sin(a) * r));
                m.SetInstanceTransform(k, new Transform3D(new Basis(Vector3.Up, (float)-a + Mathf.Pi) * new Basis(Vector3.Back, 0.3f) * Basis.FromScale(Vector3.One * 1.7f), p));
                m.SetInstanceCustomData(k, new Color(beat[k], Math.Max(f.Fear, (float)MathUtil.Smoothstep(0.2, 0.9, Math.Sin(time * 0.4 + beat[k] * 20))), 0));
            }
            at++;
        }
        m.VisibleInstanceCount = at * BirdsPerFlock;
        birds.Visible = at > 0;
    }

    /// <param name="jet">The flying jet, or null.</param>
    public void Refresh(Vector3 eye, Vector3? jet, double dt)
    {
        time += dt;
        foam.SetShaderParameter("now", (float)(time % 600));
        feathers.SetShaderParameter("now", (float)(time % 600));
        Sail(eye);
        Fly(eye, jet, dt);
        Cruise(eye);
    }

    /// <summary>Each airliner follows a straight airway that comes back every 54 km, at 240 m/s.</summary>
    private void Cruise(Vector3 eye)
    {
        const double loop = 54000, spread = 31000;
        double Near(double v, double around, double every) => around + ((v - around) % every + every * 1.5) % every - every / 2;
        foreach (var (node, lane, y, offset, east) in liners)
        {
            double along = Near((offset * loop + time * 240) * (east ? 1 : -1), eye.X, loop), side = Near(lane, eye.Z, spread);
            node.Position = new Vector3((float)along, (float)y, (float)side);
            node.Rotation = new Vector3(0, east ? -Mathf.Pi / 2 : Mathf.Pi / 2, 0);
            node.Visible = Math.Abs(along - eye.X) < 26000;
        }
    }

    public override void _ExitTree()
    {
        foreach (ShaderMaterial m in new[] { paint, foam, feathers, trail }) world.Air.Unregister(m);
    }

    // ------------------------------------------------------------------ shapes; the bow points to -Z

    private static void Block(MeshWriter w, float x, float y, float z, float dx, float dy, float dz, Color c)
    {
        Vector3 a = new(x - dx / 2, y, z - dz / 2), b = new(x + dx / 2, y + dy, z + dz / 2);
        w.Box(stackalloc[] { a, new(b.X, a.Y, a.Z), new(b.X, a.Y, b.Z), new(a.X, a.Y, b.Z), new(a.X, b.Y, a.Z), new(b.X, b.Y, a.Z), b, new(a.X, b.Y, b.Z) }, c);
    }

    /// <summary>A hull from half its width at points along its length.</summary>
    private static void Hull(MeshWriter w, (float Z, float Half, float Deck)[] line, float draft, Color side, Color deck, Color band)
    {
        for (int i = 0; i < line.Length - 1; i++)
        {
            var (z0, h0, d0) = line[i];
            var (z1, h1, d1) = line[i + 1];
            Vector3 inside = new(0, 0, (z0 + z1) / 2);
            foreach (int s in new[] { 1, -1 })
            {
                float low0 = h0 * 0.82f, low1 = h1 * 0.82f;
                w.Quad(new(s * low0, -draft, z0), new(s * low1, -draft, z1), new(s * h1 * 0.95f, 0.8f, z1), new(s * h0 * 0.95f, 0.8f, z0), band, inside);
                w.Quad(new(s * h0 * 0.95f, 0.8f, z0), new(s * h1 * 0.95f, 0.8f, z1), new(s * h1, d1, z1), new(s * h0, d0, z0), side, inside);
            }
            w.Quad(new(-h0, d0, z0), new(h0, d0, z0), new(h1, d1, z1), new(-h1, d1, z1), deck, new Vector3(0, -50, (z0 + z1) / 2));
        }
        var (z, half, top) = line[^1];
        w.Quad(new(-half, -draft, z), new(half, -draft, z), new(half, top, z), new(-half, top, z), side, new Vector3(0, 0, z - 5));
    }

    private static ArrayMesh Freighter()
    {
        var w = new MeshWriter();
        Color white = new(0.62f, 0.63f, 0.62f), dark = new(0.03f, 0.035f, 0.045f), red = new(0.22f, 0.03f, 0.02f), deck = new(0.16f, 0.07f, 0.045f), glass = new(0.02f, 0.03f, 0.04f);
        Hull(w, new[] { (-104f, 0.4f, 15f), (-92f, 7f, 14f), (-74f, 14f, 11.5f), (-50f, 16f, 11f), (70f, 16f, 11f), (98f, 13f, 12f) }, 6, new Color(0.05f, 0.09f, 0.16f), deck, red);
        Color[] boxes = { new(0.36f, 0.06f, 0.03f), new(0.05f, 0.14f, 0.27f), new(0.42f, 0.30f, 0.06f), new(0.10f, 0.24f, 0.13f), new(0.44f, 0.44f, 0.42f), new(0.30f, 0.11f, 0.03f) };
        Func<double> rand = Rng.Mulberry32(77);
        for (int row = 0; row < 9; row++)
            for (int k = 0; k < 6; k++)
            {
                int tall = 2 + (int)(rand() * 4);
                for (int up = 0; up < tall; up++) Block(w, -13 + k * 5.2f, 11.2f + up * 2.7f, -66 + row * 13.6f, 4.9f, 2.55f, 12.6f, boxes[(int)(rand() * boxes.Length)]);
            }
        Block(w, 0, 11, 76, 28, 17, 13, white);
        Block(w, 0, 28, 74, 33, 4, 8, white);
        Block(w, 0, 29.2f, 69.8f, 32, 1.8f, 0.6f, glass);
        for (int i = 0; i < 4; i++) Block(w, 0, 14 + i * 3.6f, 69.3f, 25, 1.1f, 0.4f, glass);
        Block(w, 0, 28, 86, 7, 10, 6, new Color(0.05f, 0.09f, 0.16f));
        w.Beam(new Vector3(0, 32, 74), new Vector3(0, 42, 74), 0.8f, white);
        w.Beam(new Vector3(0, 14, -96), new Vector3(0, 27, -96), 0.7f, white);
        return w.Build();
    }

    private static ArrayMesh Ferry()
    {
        var w = new MeshWriter();
        Color white = new(0.70f, 0.71f, 0.70f), glass = new(0.02f, 0.035f, 0.05f), blue = new(0.02f, 0.07f, 0.20f);
        Hull(w, new[] { (-54f, 0.4f, 10f), (-46f, 5f, 9.4f), (-32f, 9.6f, 8.6f), (40f, 10.4f, 8.4f), (52f, 9.6f, 8.4f) }, 4, white, new Color(0.24f, 0.25f, 0.24f), blue);
        for (int i = 0; i < 4; i++)
        {
            float back = 44 - i * 5, front = -28 + i * 5, wide = 19 - i * 1.6f;
            Block(w, 0, 8.4f + i * 3, (front + back) / 2, wide, 3, back - front, white);
            Block(w, 0, 9.4f + i * 3, (front + back) / 2, wide + 0.3f, 1.2f, back - front - 3, glass);
        }
        Block(w, 0, 20.4f, -10, 15, 2.6f, 7, white);
        Block(w, 0, 21.2f, -10, 15.3f, 1.1f, 7.3f, glass);
        Block(w, 0, 20.4f, 18, 5, 6.5f, 8, new Color(0.45f, 0.08f, 0.02f));
        return w.Build();
    }

    private static ArrayMesh Trawler()
    {
        var w = new MeshWriter();
        Color white = new(0.60f, 0.60f, 0.57f), glass = new(0.02f, 0.03f, 0.04f), rust = new(0.20f, 0.09f, 0.04f);
        Hull(w, new[] { (-12.5f, 0.2f, 4.6f), (-9.5f, 2.0f, 4.0f), (-5f, 3.3f, 3.0f), (8f, 3.5f, 2.6f), (12f, 3.0f, 2.8f) }, 1.8f, new Color(0.04f, 0.13f, 0.17f), new Color(0.22f, 0.17f, 0.11f), rust);
        Block(w, 0, 2.7f, -3.6f, 4.4f, 3.4f, 4.4f, white);
        Block(w, 0, 4.4f, -3.7f, 4.6f, 1.0f, 4.6f, glass);
        w.Beam(new Vector3(0, 5, -1), new Vector3(0, 12, -1), 0.22f, rust);
        w.Beam(new Vector3(0, 9.5f, -1), new Vector3(0, 6.5f, 9), 0.18f, rust);
        foreach (int s in new[] { -1, 1 }) w.Beam(new Vector3(0, 8, -1), new Vector3(s * 6.5f, 8.8f, 0), 0.16f, rust);
        return w.Build();
    }

    private static ArrayMesh Yacht()
    {
        var w = new MeshWriter();
        Color white = new(0.74f, 0.74f, 0.72f), cloth = new(0.80f, 0.79f, 0.74f);
        Hull(w, new[] { (-7.5f, 0.1f, 1.7f), (-4.5f, 1.2f, 1.45f), (0f, 2.0f, 1.25f), (5f, 1.9f, 1.2f), (7.2f, 1.4f, 1.25f) }, 0.9f, white, new Color(0.34f, 0.22f, 0.11f), new Color(0.02f, 0.06f, 0.16f));
        Block(w, 0, 1.2f, 0.6f, 2.1f, 0.8f, 4.4f, white);
        w.Beam(new Vector3(0, 1.2f, -0.8f), new Vector3(0, 18.5f, -0.8f), 0.16f, new Color(0.35f, 0.35f, 0.36f));
        w.Beam(new Vector3(0, 2.7f, -0.8f), new Vector3(0.9f, 2.7f, 6.2f), 0.12f, new Color(0.35f, 0.35f, 0.36f));
        // Both sails bulge to one side.
        void Sail(Vector3 foot, Vector3 head, Vector3 clew)
        {
            Vector3 belly = (foot + head + clew) / 3 + new Vector3(0.9f, 0, 0);
            foreach (int s in new[] { 1, -1 })
            {
                Vector3 behind = belly - new Vector3(s * 4, 0, 0);
                w.Triangle(foot, head, belly, cloth, behind);
                w.Triangle(head, clew, belly, cloth, behind);
                w.Triangle(clew, foot, belly, cloth, behind);
            }
        }
        Sail(new Vector3(0, 2.9f, -0.6f), new Vector3(0, 18, -0.6f), new Vector3(0.9f, 2.9f, 6));
        Sail(new Vector3(0, 2.0f, -7.0f), new Vector3(0, 16, -1.0f), new Vector3(1.2f, 2.3f, 0.6f));
        return w.Build();
    }

    private static ArrayMesh Airliner()
    {
        var w = new MeshWriter();
        Color white = new(0.72f, 0.73f, 0.74f), grey = new(0.42f, 0.44f, 0.46f), blue = new(0.03f, 0.09f, 0.26f);
        (float Z, float R, float Y)[] body = { (-32, 0.2f, -0.4f), (-30.5f, 1.4f, -0.2f), (-27, 2.6f, 0), (-22, 3.0f, 0), (14, 3.0f, 0), (24, 1.9f, 0.7f), (32, 0.4f, 1.5f) };
        const int sides = 12;
        for (int i = 0; i < body.Length - 1; i++)
        {
            for (int k = 0; k < sides; k++)
            {
                float a = k * Mathf.Tau / sides, b = (k + 1) * Mathf.Tau / sides;
                Vector3 P(float angle, (float Z, float R, float Y) s) => new(Mathf.Cos(angle) * s.R, s.Y + Mathf.Sin(angle) * s.R, s.Z);
                w.Quad(P(a, body[i]), P(b, body[i]), P(b, body[i + 1]), P(a, body[i + 1]), Mathf.Sin((a + b) / 2) < -0.4f ? grey : white, new Vector3(0, 0, (body[i].Z + body[i + 1].Z) / 2));
            }
        }
        void Flat(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float thick, Color color)
        {
            Vector3 n = (b - a).Cross(d - a).Normalized() * thick / 2;
            w.Box(stackalloc[] { a - n, b - n, c - n, d - n, a + n, b + n, c + n, d + n }, color);
        }
        foreach (int s in new[] { 1, -1 })
        {
            Flat(new(s * 2, -1.2f, -9), new(s * 30, 1.6f, 9), new(s * 30, 1.6f, 11.5f), new(s * 2, -1.2f, 6), 0.7f, grey);
            Flat(new(s * 0.5f, 1.6f, 24), new(s * 11, 2.3f, 30.5f), new(s * 11, 2.3f, 32.5f), new(s * 0.5f, 1.6f, 30), 0.4f, grey);
            Block(w, s * 10, -3.6f, -7, 2.8f, 2.8f, 6, white);
        }
        Flat(new(0, 2, 21), new(0, 11.5f, 29), new(0, 11.5f, 33), new(0, 2, 30), 0.5f, blue);
        return w.Build();
    }

    /// <summary>Two trails, 13 km long and widening, each as a cross of a flat and an upright ribbon.</summary>
    private static ArrayMesh Contrail()
    {
        var w = new MeshWriter();
        const float length = 13000;
        float[] at = { 0, 0.01f, 0.03f, 0.08f, 0.18f, 0.35f, 0.6f, 1 };
        foreach (int s in new[] { 1, -1 })
        {
            foreach (bool upright in new[] { false, true })
            {
                for (int i = 0; i < at.Length - 1; i++)
                {
                    (Vector3 A, Vector3 B) Row(float t)
                    {
                        float half = 2 + 46 * Mathf.Sqrt(t), x = s * (10 + 14 * Mathf.Sqrt(t)), z = 14 + t * length;
                        return upright ? (new(x, -half * 0.7f, z), new(x, half * 0.7f, z)) : (new(x - half, 0, z), new(x + half, 0, z));
                    }
                    var (a, b) = Row(at[i]);
                    var (c, d) = Row(at[i + 1]);
                    foreach (var (p, uv) in new[] { (a, new Vector2(0, at[i])), (b, new Vector2(1, at[i])), (d, new Vector2(1, at[i + 1])), (a, new Vector2(0, at[i])), (d, new Vector2(1, at[i + 1])), (c, new Vector2(0, at[i + 1])) }) w.Add(p, Vector3.Up, Colors.White, uv);
                }
            }
        }
        return w.Build();
    }

    /// <summary>A flat V behind the bow.</summary>
    private static ArrayMesh Wake(float half, float length)
    {
        var w = new MeshWriter();
        const int rows = 6;
        for (int i = 0; i < rows; i++)
        {
            float t0 = i / (float)rows, t1 = (i + 1) / (float)rows, bow = -Math.Min(length * 0.25f, half * 6.5f);
            foreach (int s in new[] { 1, -1 })
            {
                float W(float t) => half * 0.5f + t * length * 0.20f;
                Vector3 a = new(0, 0, bow + t0 * length), b = new(s * W(t0), 0, bow + t0 * length), c = new(s * W(t1), 0, bow + t1 * length), d = new(0, 0, bow + t1 * length);
                foreach (var (p, uv) in new[] { (a, new Vector2(0, t0)), (b, new Vector2(1, t0)), (c, new Vector2(1, t1)), (a, new Vector2(0, t0)), (c, new Vector2(1, t1)), (d, new Vector2(0, t1)) }) w.Add(p, Vector3.Up, Colors.White, uv);
            }
        }
        return w.Build();
    }

    private static ArrayMesh Gull()
    {
        var w = new MeshWriter();
        void Tri(Vector3 a, float ca, Vector3 b, float cb, Vector3 c, float cc)
        {
            w.Add(a, Vector3.Up, new Color(ca, 0, 0));
            w.Add(b, Vector3.Up, new Color(cb, 0, 0));
            w.Add(c, Vector3.Up, new Color(cc, 0, 0));
        }
        Tri(new(0, 0, -0.42f), 0, new(0.09f, 0, 0.05f), 0, new(-0.09f, 0, 0.05f), 0);
        Tri(new(0.09f, 0, 0.05f), 0, new(0, 0, 0.5f), 0, new(-0.09f, 0, 0.05f), 0);
        foreach (int s in new[] { 1, -1 })
        {
            Vector3 root = new(s * 0.05f, 0, -0.14f), back = new(s * 0.05f, 0, 0.16f), knee = new(s * 0.5f, 0.05f, -0.22f), knee2 = new(s * 0.5f, 0.05f, 0.08f), tip = new(s * 1.05f, 0, 0.06f);
            Tri(root, 0.05f, knee, 0.5f, back, 0.05f);
            Tri(knee, 0.5f, knee2, 0.5f, back, 0.05f);
            Tri(knee, 0.5f, tip, 1, knee2, 0.5f);
        }
        return w.Build();
    }
}