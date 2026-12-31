using System;
using System.Collections.Generic;
using System.Linq;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>A gate's place on the map; Clearance is the free height below it (null = usual).</summary>
public readonly record struct CourseGate(double X, double Z, double? Clearance = null);

/// <summary>Times in seconds per lap.</summary>
public readonly record struct Medals(double Gold, double Silver, double Bronze);

/// <summary>A race course on the map (race/Course.ts). Heights follow from the ground.</summary>
public sealed record CourseDef(string Id, string Name, bool Loop, int DefaultLaps, IReadOnlyList<CourseGate> Gates)
{
    /// <summary>Where the race starts; null = 700 m before the first gate.</summary>
    public (double X, double Z)? Start { get; init; }

    /// <summary>Length of one lap on the map, from gate to gate.</summary>
    public double LapLength
    {
        get
        {
            double length = 0;
            for (int i = 1; i < Gates.Count; i++) length += Hypot(Gates[i].X - Gates[i - 1].X, Gates[i].Z - Gates[i - 1].Z);
            if (Loop && Gates.Count > 1) length += Hypot(Gates[0].X - Gates[^1].X, Gates[0].Z - Gates[^1].Z);
            return length;
        }
    }

    /// <summary>For a jet that flies this course at about this speed (m/s); gold needs a tight line.</summary>
    public Medals MedalsFor(double pace)
    {
        double par = LapLength / pace;
        return new Medals(par * 1.02, par * 1.14, par * 1.32);
    }

    public int Laps(int wanted) => Loop ? Math.Max(1, wanted) : 1;
}

/// <summary>A rectangular gate in the air. It is light, not solid. Normal is the direction to fly through it.</summary>
public sealed record Gate(Vec3 Center, Vec3 Normal, double Width, double Height, double Frame)
{
    /// <summary>To the right when flying through it.</summary>
    public Vec3 Side => new(-Normal.Z, 0, Normal.X);
}

/// <summary>A course placed on the ground of a world.</summary>
public sealed class ResolvedCourse
{
    public const double GateWidth = GateConfig.JetSpan * GateConfig.WidthToSpan, GateHeight = GateConfig.JetHeight * GateConfig.HeightToJetHeight;

    public CourseDef Def { get; }
    public IReadOnlyList<Gate> Gates { get; }
    public Vec3 Start { get; }
    public double Heading { get; }
    /// <summary>How steeply the field comes down to the line; 0 over flat ground.</summary>
    private readonly double slope;

    /// <summary>
    /// A jet's place before the start. The whole field is flying already and reaches its places at the moment the race begins.
    /// </summary>
    /// <param name="slot">0 is in front.</param>
    /// <param name="left">Seconds until the start.</param>
    public (Vec3 At, Quat Turn, Vec3 Velocity) Grid(int slot, double speed, double left)
    {
        double dx = -Math.Sin(Heading), dz = -Math.Cos(Heading), side = (slot % 4 - 1.5) * 38, back = slot * 32 + speed * left, level = 1 / Math.Sqrt(1 + slope * slope);
        return (new Vec3(Start.X - dx * back - dz * side, Start.Y + slope * back, Start.Z - dz * back + dx * side), new Quat().SetFromEulerYXZ(-Math.Atan(slope), Heading, 0), new Vec3(dx * level * speed, -slope * level * speed, dz * level * speed));
    }

    /// <summary>Before a gate, for a jet that crashed on the way to it.</summary>
    public (Vec3 At, double Heading) Before(int gate, HeightField ground)
    {
        if (gate == 0) return (Start.Clone(), Heading);
        Vec3 way = new Vec3().SubVectors(Gates[gate].Center, Gates[gate - 1].Center).SetY(0);
        double far = Math.Min(750, way.Length());
        way.Normalize();
        return (Approach(Gates[gate], way.X, way.Z, far, ground), Math.Atan2(-way.X, -way.Z));
    }

    public ResolvedCourse(CourseDef def, HeightField ground)
    {
        Def = def;
        int n = def.Gates.Count;
        var normals = Normals(def.Gates.Select(g => (g.X, g.Z)).ToArray(), def.Loop);
        var gates = new Gate[n];
        for (int i = 0; i < n; i++)
        {
            CourseGate g = def.Gates[i];
            var (nx, nz) = normals[i];
            // The highest ground below the gate, so that its lower bar never sinks into a bump.
            double top = double.NegativeInfinity;
            foreach (double s in new[] { -1, -0.5, 0, 0.5, 1 }) top = Math.Max(top, ground.GetSurfaceHeight(g.X - nz * s * GateWidth / 2, g.Z + nx * s * GateWidth / 2));
            double bottom = top + (g.Clearance ?? GateConfig.GroundClearance) + GateConfig.Frame;
            gates[i] = new Gate(new Vec3(g.X, bottom + GateHeight / 2, g.Z), new Vec3(nx, 0, nz), GateWidth, GateHeight, GateConfig.Frame);
        }
        Gates = gates;
        Gate first = gates[0];
        double ax = first.Normal.X, az = first.Normal.Z, distance = 700;
        if (def.Start is { } start)
        {
            (ax, az) = (first.Center.X - start.X, first.Center.Z - start.Z);
            distance = Hypot(ax, az);
            (ax, az) = (ax / distance, az / distance);
        }
        Heading = Math.Atan2(-ax, -az);
        Start = Approach(first, ax, az, distance, ground);
        for (double back = 50; back < 1600; back += 50)
            foreach (double side in new[] { -70, 0, 70 }) slope = Math.Max(slope, (ground.GetSurfaceHeight(Start.X - ax * back - az * side, Start.Z - az * back + ax * side) + 60 - Start.Y) / back);
        slope = Math.Min(slope, 0.4);
    }

    /// <summary>A point before a gate from which nothing stands in the way to it: for starts and respawns.</summary>
    public static Vec3 Approach(Gate gate, double dx, double dz, double distance, HeightField ground, double margin = 45)
    {
        double x = gate.Center.X - dx * distance, z = gate.Center.Z - dz * distance, y = gate.Center.Y;
        for (int k = 0; k <= 20; k++) y = Math.Max(y, ground.GetSurfaceHeight(x + (gate.Center.X - x) * k / 20, z + (gate.Center.Z - z) * k / 20) + margin);
        return new Vec3(x, y, z);
    }

    /// <summary>Each gate faces along the middle of the way to it and the way from it.</summary>
    public static (double X, double Z)[] Normals(IReadOnlyList<(double X, double Z)> p, bool loop)
    {
        int n = p.Count;
        var result = new (double, double)[n];
        for (int i = 0; i < n; i++)
        {
            double x = 0, z = 0;
            void Leg((double X, double Z) a, (double X, double Z) b)
            {
                double l = Hypot(b.X - a.X, b.Z - a.Z);
                if (l < 1e-9) return;
                x += (b.X - a.X) / l;
                z += (b.Z - a.Z) / l;
            }
            if (i > 0 || loop) Leg(p[(i + n - 1) % n], p[i]);
            if (i < n - 1 || loop) Leg(p[i], p[(i + 1) % n]);
            double size = Hypot(x, z);
            result[i] = size < 1e-6 ? (0, -1) : (x / size, z / size);
        }
        return result;
    }
}

/// <summary>The two hand-made courses of the Classic Canyon.</summary>
public static class ClassicCourses
{
    public static readonly IReadOnlyList<CourseDef> All = Make();

    private static IReadOnlyList<CourseDef> Make()
    {
        PassArc[] passes = ClassicTerrain.LoopPasses();
        (double, double) start = (Math.Round(ClassicTerrain.RunwayRectOf(RunwayConfig.Default).X), 3300);
        var loop = new List<CourseGate>(Valley(ClassicTerrain.LoopNorth, ClassicTerrain.LoopSouth, 600));
        loop.AddRange(Pass(passes[0], 5));
        foreach (double z in new[] { -2100.0, -1300, -500, 300, 1100, 1900 }) loop.Add(new CourseGate(Math.Round(ClassicTerrain.ValleyCenterX(z) + ClassicTerrain.ReturnOffset), z, 4));
        loop.AddRange(Pass(passes[1], 5));
        return new[]
        {
            new CourseDef("canyon-sprint", "Canyon Sprint", false, 1, Valley(2600, -3300, 600)) { Start = start },
            new CourseDef("canyon-loop", "Canyon Loop", true, 2, loop) { Start = start },
        };
    }

    /// <summary>Gates along the middle of the canyon; bridges get one 225 m before and one behind them.</summary>
    private static List<CourseGate> Valley(double from, double to, double step)
    {
        int dir = Math.Sign(to - from);
        var zs = new List<double>();
        for (double z = from; dir * (to - z) > step * 0.4; z += dir * step) zs.Add(z);
        zs.Add(to);
        foreach (double a in Landmarks.ArchZ)
        {
            if (dir * (a - from) < 0 || dir * (to - a) < 0) continue;
            zs.RemoveAll(z => Math.Abs(z - a) <= 330);
            zs.Add(a - dir * 225);
            zs.Add(a + dir * 225);
        }
        zs.Sort((p, q) => dir * p.CompareTo(q));
        // A straight line between gates that are far apart would cut into the canyon's walls.
        var filled = new List<double>();
        foreach (double z in zs)
        {
            if (filled.Count > 0 && Math.Abs(z - filled[^1]) > step * 1.1)
            {
                double before = filled[^1];
                int n = (int)Math.Ceiling(Math.Abs(z - before) / step);
                for (int k = 1; k < n; k++) filled.Add(before + (z - before) * k / n);
            }
            filled.Add(z);
        }
        return filled.Select(v =>
        {
            double z = v;
            foreach (double p in Landmarks.PowerLineZ) if (Math.Abs(z - p) < 90) z = p - dir * 90;
            return new CourseGate(Math.Round(ClassicTerrain.ValleyCenterX(z)), Math.Round(z));
        }).ToList();
    }

    private static IEnumerable<CourseGate> Pass(PassArc arc, int count) => Enumerable.Range(1, count).Select(i =>
    {
        double a = arc.From + (arc.To - arc.From) * i / (count + 1);
        return new CourseGate(Math.Round(arc.Cx + Math.Cos(a) * arc.Radius), Math.Round(arc.Cz + Math.Sin(a) * arc.Radius), 4);
    });
}
