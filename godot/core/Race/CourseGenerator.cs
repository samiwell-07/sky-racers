using System;
using System.Collections.Generic;
using System.Linq;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

public enum RaceDifficulty { Easy, Medium, Hard }

/// <summary>
/// Invents a race course for any world (race/CourseGenerator.ts). The same world, difficulty and layout
/// always give the same gates. Many routes are tried; those that no jet could fly are dropped, and the
/// most interesting one wins. If none is left, a high and safe round is flown.
/// </summary>
public sealed class CourseGenerator
{
    /// <summary>Raise this when the generator changes, so that old records are not compared with new courses.</summary>
    public const int Version = 2;
    /// <summary>Speed (m/s) at which turns are measured in G.</summary>
    public const double RaceSpeed = 200;
    private const int Candidates = 36;
    private const double SprintLead = 1100, LoopLead = 700, QueryRadius = 14000, CenterOffset = GateConfig.Frame + ResolvedCourse.GateHeight / 2;

    private sealed record Rules((int Low, int High) Gates, double Spacing, double LoopSpacing, double MaxG, double Wander, (double Low, double High) Clearance, double Margin, double MaxSlope, double MaxDescent, double MaxGradeChange, double MaxCrest, double MaxClearance);

    private static readonly Rules[] All =
    {
        new((8, 10), 1500, 1500, 3.5, 300, (45, 90), 40, 0.12, 0.06, 0.06, 0.035, 320),
        new((12, 14), 1050, 950, 4.6, 460, (18, 60), 30, 0.16, 0.07, 0.08, 0.045, 300),
        new((16, 20), 800, 700, 5.6, 560, (12, 50), 24, 0.2, 0.08, 0.1, 0.055, 280),
    };

    private readonly IWorld world;
    private readonly HeightField ground;
    private readonly IObstacles? obstacles;
    private readonly IReadOnlyList<CitySite> cities;
    private readonly Dictionary<(int, int), double> surfaces = new(), tops = new();

    /// <param name="obstacles">Buildings and trees, so that no way between gates leads through them.</param>
    public CourseGenerator(IWorld world, HeightField ground, IObstacles? obstacles)
    {
        (this.world, this.ground, this.obstacles) = (world, ground, obstacles);
        SpawnPoint s = world.AirSpawn;
        cities = world.CitiesNear(s.X, s.Z, QueryRadius).ToArray();
    }

    public static string Id(WorldSpec world, RaceDifficulty difficulty, bool loop) => $"gen:{world.Key}:{(loop ? "loop" : "sprint")}:{difficulty.ToString().ToLowerInvariant()}:v{Version}";

    private readonly record struct Style(double Valley, double Water, double City, double Smooth, double LowBias, double Bend, double Wavelength, double Phase, int Side, double Ecc, double Veer);
    private readonly record struct BasePoint(double X, double Z, double Tx, double Tz);
    private sealed record Route((double X, double Z)[] Points, double[] Clearance, double[] Heights);

    public CourseDef Make(RaceDifficulty difficulty, bool loop)
    {
        Rules p = All[(int)difficulty];
        if (loop) p = p with { Spacing = p.LoopSpacing };
        uint seed = Rng.SubSeed(world.Spec.IsClassic ? 0x5ca1ab1e : world.Spec.Seed, (uint)((loop ? 20 : 10) + (int)difficulty));
        (Route Route, double Score, string Theme)? best = null;
        for (uint c = 0; c < Candidates; c++)
        {
            Func<double> rand = Rng.Mulberry32(Rng.SubSeed(seed, c + 1));
            if (Build(p, loop, difficulty, rand) is not { } route || Loads(route, p, loop) is not { } loads) continue;
            var (score, theme) = Score(route, loads, p, loop, difficulty);
            if (best is null || score > best.Value.Score) best = (route, score, theme);
        }
        Route r = best?.Route ?? Safe(p, loop);
        string name = $"{best?.Theme ?? "Airfield"} {(loop ? "Circuit" : "Sprint")}";
        SpawnPoint s = world.AirSpawn;
        return new CourseDef(Id(world.Spec, difficulty, loop), name, loop, loop ? difficulty == RaceDifficulty.Easy ? 3 : 2 : 1, r.Points.Select((g, i) => new CourseGate(g.X, g.Z, Math.Ceiling(r.Clearance[i]))).ToArray()) { Start = (Math.Round(s.X), Math.Round(s.Z)) };
    }

    // ------------------------------------------------------------------ what is where

    /// <summary>Ground or water on a coarse grid, remembered.</summary>
    private double Surface(double x, double z)
    {
        var key = ((int)Math.Round(x / 8), (int)Math.Round(z / 8));
        if (surfaces.TryGetValue(key, out double h)) return h;
        return surfaces[key] = Math.Max(world.HeightAt(key.Item1 * 8, key.Item2 * 8), world.WaterLevelAt(key.Item1 * 8, key.Item2 * 8));
    }

    private bool InCity(double x, double z, double beyond = 0) => cities.Any(c => Hypot(x - c.X, z - c.Z) < c.Radius + 30 + beyond);

    /// <summary>The highest solid thing within a wing's reach.</summary>
    private double Top(double x, double z)
    {
        var key = ((int)Math.Round(x / 16), (int)Math.Round(z / 16));
        if (tops.TryGetValue(key, out double t)) return t;
        double px = key.Item1 * 16, pz = key.Item2 * 16;
        return tops[key] = Math.Max(Surface(px, pz), obstacles?.ObstacleTop(px, pz, 22) ?? double.NegativeInfinity);
    }

    private double Footprint((double X, double Z) p, (double X, double Z) n)
    {
        double top = double.NegativeInfinity;
        foreach (double s in new[] { -1, -0.5, 0, 0.5, 1 }) top = Math.Max(top, ground.GetSurfaceHeight(p.X - n.Z * s * ResolvedCourse.GateWidth / 2, p.Z + n.X * s * ResolvedCourse.GateWidth / 2));
        return top;
    }

    // ------------------------------------------------------------------ routes

    private (double X, double Z, double Dx, double Dz) Spawn()
    {
        SpawnPoint s = world.AirSpawn;
        return (s.X, s.Z, -Math.Sin(s.Heading), -Math.Cos(s.Heading));
    }

    /// <summary>Without looking at the ground: a winding line for sprints, an uneven circle for loops.</summary>
    private BasePoint[] BasePath(Rules p, bool loop, int n, Style style)
    {
        var (sx, sz, dx, dz) = Spawn();
        var result = new BasePoint[n];
        if (loop)
        {
            double length = n * p.Spacing, radius = length / (2 * Math.PI), lead = Math.Min(LoopLead, p.Spacing * 0.75), step = (length - 2 * lead) / (n - 1);
            double ux = -dz * style.Side, uz = dx * style.Side, cx = sx - ux * radius, cz = sz - uz * radius;
            (double X, double Z) At(double a)
            {
                double rho = radius * (1 + style.Ecc * (Math.Cos(2 * a + style.Phase) - Math.Cos(style.Phase)));
                return (cx + rho * (ux * Math.Cos(a) + dx * Math.Sin(a)), cz + rho * (uz * Math.Cos(a) + dz * Math.Sin(a)));
            }
            for (int i = 0; i < n; i++)
            {
                double a = (lead + i * step) / radius;
                var (q, q0, q1) = (At(a), At(a - 0.01), At(a + 0.01));
                double l = Hypot(q1.X - q0.X, q1.Z - q0.Z);
                result[i] = new BasePoint(q.X, q.Z, (q1.X - q0.X) / l, (q1.Z - q0.Z) / l);
            }
            return result;
        }
        double h0 = Math.Atan2(dx, dz);
        double Heading(double d)
        {
            double v = Clamp((d - SprintLead) / 3000, 0, 1);
            return h0 + style.Veer * v * v * (3 - 2 * v) + style.Bend * (Math.Sin(2 * Math.PI * d / style.Wavelength + style.Phase) - Math.Sin(style.Phase));
        }
        double x = sx, z = sz, at = 0;
        const double pace = 20;
        for (int i = 0; i < n; i++)
        {
            for (double target = SprintLead + i * p.Spacing; at < target; at += pace)
            {
                double h = Heading(at + pace / 2);
                x += Math.Sin(h) * pace;
                z += Math.Cos(h) * pace;
            }
            result[i] = new BasePoint(x, z, Math.Sin(Heading(at)), Math.Cos(Heading(at)));
        }
        return result;
    }

    private Route? Build(Rules p, bool loop, RaceDifficulty difficulty, Func<double> rand)
    {
        bool easy = difficulty == RaceDifficulty.Easy, hard = difficulty == RaceDifficulty.Hard;
        int n = p.Gates.Low + (int)(rand() * (p.Gates.High - p.Gates.Low + 1));
        var style = new Style(0.5 + rand() * 1.5, rand() * 1.2, easy ? rand() * 0.3 : rand() * 0.8, hard ? 0.2 + rand() * 0.4 : 0.6 + rand() * 0.8, hard ? 1.2 + rand() * 2 : 0.7 + rand() * 1.2,
            (rand() - 0.5) * (easy ? 0.8 : 1.4), 4000 + rand() * 6000, rand() * Math.PI * 2, rand() < 0.5 ? 1 : -1, rand() * (easy ? 0.08 : hard ? 0.3 : 0.2), (rand() - 0.5) * Math.PI * 1.2);
        BasePoint[] path = BasePath(p, loop, n, style);
        var (sx, sz, _, _) = Spawn();
        var points = new (double X, double Z)[n];
        double before = 0;
        const int options = 7;
        for (int i = 0; i < n; i++)
        {
            BasePoint b = path[i];
            bool end = i == 0 || (loop && i == n - 1);
            double limit = end ? p.Spacing * 0.12 : p.Wander, delta = end ? limit : p.Wander * 0.6, lowest = double.PositiveInfinity;
            var choice = new (double O, double X, double Z, double Ground, bool Water, bool City)[options];
            for (int k = 0; k < options; k++)
            {
                double o = Clamp(before + (k / (options - 1.0) * 2 - 1) * delta + (rand() - 0.5) * delta * 0.3, -limit, limit), x = Math.Round(b.X - b.Tz * o), z = Math.Round(b.Z + b.Tx * o), h = Surface(x, z);
                lowest = Math.Min(lowest, h);
                choice[k] = (o, x, z, h, !double.IsNegativeInfinity(world.WaterLevelAt(x, z)), InCity(x, z));
            }
            double most = double.NegativeInfinity;
            var pick = choice[0];
            (double X, double Z) last = i > 0 ? points[i - 1] : (sx, sz), last2 = i > 1 ? points[i - 2] : (sx, sz);
            foreach (var c in choice)
            {
                double s = -style.Valley * (c.Ground - lowest) / 60 + (c.Water ? style.Water : 0) + (c.City ? style.City : 0) - style.Smooth * Math.Abs(c.O - before) / Math.Max(1, delta) + rand() * 0.3;
                if (i > 0 && Load((last2.X, 0, last2.Z), (last.X, 0, last.Z), (c.X, 0, c.Z)) > p.MaxG * 0.8) s -= 100;
                if (s <= most) continue;
                most = s;
                pick = c;
            }
            points[i] = (pick.X, pick.Z);
            before = pick.O;
        }
        var normals = ResolvedCourse.Normals(points, loop);
        double[] floor = points.Select((q, i) => Footprint(q, normals[i])).ToArray();
        double[] clearance = points.Select((q, i) => Math.Max(p.Clearance.Low + (p.Clearance.High - p.Clearance.Low) * Math.Pow(rand(), style.LowBias), Top(q.X, q.Z) - floor[i] + 10)).ToArray();
        double[] heights = floor.Select((f, i) => f + clearance[i] + CenterOffset).ToArray();
        void Raise(int i, double by)
        {
            clearance[i] += by;
            heights[i] += by;
        }
        // Lift gates until every straight way between two of them is free.
        int legs = loop ? n : n - 1;
        bool free = false;
        for (int pass = 0; pass < 6 && !free; pass++)
        {
            free = true;
            for (int a = 0; a < legs; a++)
            {
                int b = (a + 1) % n;
                double need = Shortfall(points[a], heights[a], points[b], heights[b], p.Margin);
                if (need <= 0.5) continue;
                free = false;
                Raise(a, need + 2);
                Raise(b, need + 2);
                if (clearance[a] > p.MaxClearance || clearance[b] > p.MaxClearance) return null;
            }
        }
        if (!free) return null;
        // And again until there is no sharp dip or crest: pilots push over late.
        double Far(int a, int b) => Math.Max(1, Hypot(points[b].X - points[a].X, points[b].Z - points[a].Z));
        for (int pass = 0; pass < 40; pass++)
        {
            bool changed = false;
            for (int i = loop ? 0 : 1; i < (loop ? n : n - 1); i++)
            {
                int a = (i + n - 1) % n, b = (i + 1) % n;
                double d1 = Far(a, i), d2 = Far(i, b), g1 = (heights[i] - heights[a]) / d1, g2 = (heights[b] - heights[i]) / d2, excess = g2 > g1 ? g2 - g1 - p.MaxGradeChange : g1 - g2 - p.MaxCrest;
                if (excess <= 1e-4) continue;
                double by = excess / (1 / d1 + 1 / d2) + 0.01;
                if (g2 > g1) Raise(i, by);
                else
                {
                    Raise(a, by);
                    Raise(b, by);
                }
                changed = true;
            }
            if (!changed) break;
        }
        return clearance.All(c => c <= p.MaxClearance) ? new Route(points, clearance, heights) : null;
    }

    private double Shortfall((double X, double Z) a, double ya, (double X, double Z) b, double yb, double margin)
    {
        int m = Math.Max(2, (int)Math.Ceiling(Hypot(b.X - a.X, b.Z - a.Z) / 40));
        double need = 0;
        for (int k = 1; k < m; k++)
        {
            double t = k / (double)m;
            need = Math.Max(need, Top(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t) + margin - (ya + (yb - ya) * t));
        }
        return need;
    }

    // ------------------------------------------------------------------ judging

    /// <summary>G needed to fly through three points at race speed.</summary>
    public static double Load((double X, double Y, double Z) a, (double X, double Y, double Z) b, (double X, double Y, double Z) c)
    {
        static double Length(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);
        double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
        double cross = Length(uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
        if (cross < 1e-9) return 0;
        double radius = Length(ux, uy, uz) * Length(c.X - b.X, c.Y - b.Y, c.Z - b.Z) * Length(vx, vy, vz) / (2 * cross);
        return RaceSpeed * RaceSpeed / (radius * 9.81);
    }

    /// <summary>The G of every turn, or null if this route cannot be flown at this difficulty.</summary>
    private List<double>? Loads(Route r, Rules p, bool loop)
    {
        int n = r.Points.Length;
        (double X, double Y, double Z) C(int i) => (r.Points[(i + n) % n].X, r.Heights[(i + n) % n], r.Points[(i + n) % n].Z);
        var loads = new List<double>();
        for (int i = loop ? 0 : 1; i < (loop ? n : n - 1); i++) loads.Add(Load(C(i - 1), C(i), C(i + 1)));
        var (sx, sz, _, _) = Spawn();
        loads.Add(Load((sx, r.Heights[0], sz), C(0), C(1)));
        if (loads.Any(g => !(g <= p.MaxG))) return null;
        int legs = loop ? n : n - 1;
        for (int a = 0; a < legs; a++)
        {
            double Grade(int i, out double far)
            {
                var (q, w) = (C(i), C(i + 1));
                far = Math.Max(1, Hypot(w.X - q.X, w.Z - q.Z));
                return (w.Y - q.Y) / far;
            }
            double grade = Grade(a, out double h);
            if (h < p.Spacing * 0.45 || h > p.Spacing * 2.2 || grade > p.MaxSlope || -grade > p.MaxDescent) return null;
            if (!loop && a + 1 >= legs) continue;
            double next = Grade(a + 1, out _);
            if (next - grade > p.MaxGradeChange + 0.005 || grade - next > p.MaxCrest + 0.005) return null;
        }
        for (int i = 0; i < n; i++)
            for (int j = i + 2; j < n; j++)
                if (!(loop && i == 0 && j == n - 1) && Hypot(r.Points[i].X - r.Points[j].X, r.Points[i].Z - r.Points[j].Z) < p.Spacing * 0.6) return null;
        return loop || Hypot(r.Points[^1].X - sx, r.Points[^1].Z - sz) >= n * p.Spacing * 0.45 ? loads : null;
    }

    private (double Score, string Theme) Score(Route r, List<double> loads, Rules p, bool loop, RaceDifficulty difficulty)
    {
        double n = r.Points.Length, water = 0, city = 0, canyon = 0;
        var biomes = new Dictionary<Biome, int>();
        foreach (var (x, z) in r.Points)
        {
            Biome b = world.BiomeAt(x, z);
            biomes[b] = biomes.GetValueOrDefault(b) + 1;
            if (!double.IsNegativeInfinity(world.WaterLevelAt(x, z))) water++;
            if (InCity(x, z)) city++;
            canyon += world.CanyonFactor(x, z) / n;
        }
        double mean = r.Heights.Average(), uneven = Math.Sqrt(r.Heights.Average(h => (h - mean) * (h - mean))), hardest = loads.OrderByDescending(g => g).Take(Math.Max(1, (int)Math.Ceiling(loads.Count / 3.0))).Average(), low = r.Clearance.Average(c => Math.Exp(-c / 40));
        var (turn, height, near, things, variety, valley) = difficulty switch { RaceDifficulty.Easy => (-0.6, 0.2, 0.1, 0.4, 0.8, 0.6), RaceDifficulty.Medium => (0.8, 0.5, 0.6, 0.6, 0.6, 0.8), _ => (2.0, 0.8, 1.0, 1.0, 0.4, 1.0) };
        double score = turn * (loads.Average() + hardest) / (2 * p.MaxG) + height * Math.Min(1, uneven / 120) + near * low + things * Math.Min(1, (city + water * 0.5) / n) + variety * Math.Min(1, biomes.Count / 5.0) + valley * canyon;
        double Share(params Biome[] which) => which.Sum(b => biomes.GetValueOrDefault(b)) / n;
        string theme = city >= 2 ? "Skyline" : water / n >= 0.35 ? Share(Biome.Ocean, Biome.Beach) > Share(Biome.River, Biome.Lake) ? "Coastal" : "River" : canyon >= 0.45 ? "Canyon" : Share(Biome.Mountains, Biome.Snow) >= 0.35 ? "Ridge"
            : Share(Biome.Valley) >= 0.3 ? "Valley" : Share(Biome.Forest) >= 0.35 ? "Forest" : Share(Biome.Hills) >= 0.35 ? "Hill" : loop ? "Meadow" : "Plains";
        return (score, theme);
    }

    /// <summary>A round or a line at one height above everything.</summary>
    private Route Safe(Rules p, bool loop)
    {
        int n = p.Gates.Low;
        if (loop) p = p with { Spacing = Math.Max(p.Spacing, 2 * Math.PI * RaceSpeed * RaceSpeed / (9.81 * p.MaxG * 0.7) / n) };
        var points = BasePath(p, loop, n, new Style(0, 0, 0, 0, 1, 0, 5000, 0, 1, 0, 0)).Select(b => (Math.Round(b.X), Math.Round(b.Z))).ToArray();
        var normals = ResolvedCourse.Normals(points, loop);
        double[] floor = points.Select((q, i) => Footprint(q, normals[i])).ToArray();
        var (sx, sz, _, _) = Spawn();
        var way = points.Prepend((sx, sz)).Concat(loop ? new[] { points[0] } : Array.Empty<(double, double)>()).ToArray();
        double top = floor.Max();
        for (int k = 1; k < way.Length; k++)
        {
            var (a, b) = (way[k - 1], way[k]);
            int m = Math.Max(2, (int)Math.Ceiling(Hypot(b.Item1 - a.Item1, b.Item2 - a.Item2) / 40));
            for (int j = 0; j <= m; j++) top = Math.Max(top, Top(a.Item1 + (b.Item1 - a.Item1) * j / m, a.Item2 + (b.Item2 - a.Item2) * j / m));
        }
        double y = top + p.Margin + 60;
        return new Route(points, floor.Select(f => y - CenterOffset - f).ToArray(), points.Select(_ => y).ToArray());
    }
}
