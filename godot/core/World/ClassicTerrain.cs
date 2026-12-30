using System;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>A mountain pass: an arc in the XZ plane, x = Cx + r cos(a), z = Cz + r sin(a), From..To.</summary>
public sealed record PassArc(double Cx, double Cz, double Radius, double From, double To);

/// <summary>
/// Heights of the Classic Canyon (world/terrain/HeightField.ts). Courses, records and ghosts depend
/// on this exact shape: do not change it.
/// </summary>
public sealed class ClassicTerrain
{
    /// <summary>Offset of the Canyon Loop's return leg, and where the loop turns around.</summary>
    public const double ReturnOffset = 1900, LoopNorth = 2600, LoopSouth = -2700;
    private const double PassHalfWidth = 75, PassWall = 220;

    private readonly TerrainConfig cfg;
    private readonly RunwayConfig runway;
    private readonly SimplexNoise2D noise;
    private readonly double valleyEdge;
    private readonly RunwayRect rect, approach;
    private readonly (PassArc Arc, double H0, double H1)[] passes;

    public ClassicTerrain(TerrainConfig cfg, RunwayConfig? runwayConfig = null)
    {
        this.cfg = cfg;
        runway = runwayConfig ?? RunwayConfig.Default;
        noise = new SimplexNoise2D(Rng.Mulberry32(cfg.Seed));
        valleyEdge = cfg.ValleyHalfWidth + cfg.ValleyWallWidth;
        rect = RunwayRectOf(runway);
        double end = rect.Z - rect.HalfLength;
        approach = new RunwayRect(rect.X, (end + runway.AlignZ) / 2, 70, (end - runway.AlignZ) / 2, rect.Height);
        PassArc[] arcs = LoopPasses();
        passes = new (PassArc, double, double)[arcs.Length];
        for (int i = 0; i < arcs.Length; i++)
        {
            PassArc a = arcs[i];
            double far = a.From == 0 ? a.From : a.To;
            passes[i] = (a, cfg.ValleyFloorHeight + 4, Math.Min(Base(a.Cx + Math.Cos(far) * a.Radius, a.Cz + Math.Sin(far) * a.Radius), 160));
        }
    }

    /// <summary>X of the canyon centerline at a given Z.</summary>
    public static double ValleyCenterX(double z) => 380 * Math.Sin(z / 950) + 110 * Math.Sin(z / 420 + 1.3) + 12 * Math.Sin(z / 160 + 0.4);

    /// <summary>Unit direction of travel (toward -Z) along the valley.</summary>
    public static (double X, double Z) ValleyDirection(double z)
    {
        double dx = ValleyCenterX(z - 1) - ValleyCenterX(z + 1), len = Hypot(dx, -2);
        return (dx / len, -2 / len);
    }

    public static PassArc[] LoopPasses()
    {
        const double r = ReturnOffset / 2;
        return new[]
        {
            new PassArc(ValleyCenterX(LoopSouth) + r, LoopSouth, r, Math.PI, 2 * Math.PI),
            new PassArc(ValleyCenterX(LoopNorth) + r, LoopNorth, r, 0, Math.PI),
        };
    }

    public static RunwayRect RunwayRectOf(RunwayConfig r) => new(ValleyCenterX(r.AlignZ), r.Z, r.Width / 2, r.Length / 2, r.Height);

    /// <summary>Distance from a point to the runway rectangle (0 inside).</summary>
    public static double DistanceToRunway(double x, double z, RunwayRect r, double margin = 0) =>
        Hypot(Math.Max(0, Math.Abs(x - r.X) - r.HalfWidth - margin), Math.Max(0, Math.Abs(z - r.Z) - r.HalfLength - margin));

    private static (double D, double T) ArcDistance(double x, double z, PassArc arc)
    {
        double dx = x - arc.Cx, dz = z - arc.Cz, a = Math.Atan2(dz, dx);
        while (a < arc.From) a += 2 * Math.PI;
        while (a > arc.From + 2 * Math.PI) a -= 2 * Math.PI;
        if (a <= arc.To) return (Math.Abs(Hypot(dx, dz) - arc.Radius), (a - arc.From) / (arc.To - arc.From));
        double d0 = Hypot(x - (arc.Cx + Math.Cos(arc.From) * arc.Radius), z - (arc.Cz + Math.Sin(arc.From) * arc.Radius));
        double d1 = Hypot(x - (arc.Cx + Math.Cos(arc.To) * arc.Radius), z - (arc.Cz + Math.Sin(arc.To) * arc.Radius));
        return d0 < d1 ? (d0, 0) : (d1, 1);
    }

    /// <summary>Flat terraces separated by steep cliffs.</summary>
    internal static double Terrace(double h, double step)
    {
        double k = h / step;
        return (Math.Floor(k) + Smoothstep(0.7, 1, k - Math.Floor(k))) * step;
    }

    /// <summary>Landscape away from the canyon: plains, hills, massifs and plateaus by region.</summary>
    private double Land(double x, double z, double dx)
    {
        double wx = x + noise.Fbm(x + 7000, z - 2000, 2, 1 / 2500.0) * 450;
        double wz = z + noise.Fbm(x - 4000, z + 9000, 2, 1 / 2500.0) * 450;

        double region = Clamp((noise.Fbm(x - 20000, z + 15000, 2, 1 / 7000.0) * 0.5 + 0.5 - 0.5) * 1.9 + 0.5, 0, 1);
        double mountainous = Smoothstep(0.55, 0.85, region);
        double flat = 1 - Smoothstep(0.18, 0.4, region);
        double plateau = Smoothstep(0.58, 0.72, noise.Fbm(x + 30000, z - 12000, 2, 1 / 4500.0) * 0.5 + 0.5) * (1 - mountainous) * (1 - flat);

        double nearValley = 1 - Smoothstep(valleyEdge + 300, valleyEdge + 1600, dx);
        double hills = (noise.Fbm(wx, wz, 5, 1 / 1400.0) * 0.5 + 0.5) * cfg.HillHeight * (1 - 0.85 * flat * (1 - nearValley));
        double ridges = noise.Ridged(wx + 5000, wz - 3000, 5, 1 / 900.0);
        double ridgeAmount = Math.Max(0.25 + 0.75 * nearValley, (1 - flat) * 0.35 + mountainous * 1.4);
        double h = cfg.BaseHeight * (1 - 0.6 * flat) + hills + ridges * cfg.MountainHeight * ridgeAmount;

        double massif = noise.Ridged(wx - 8000, wz + 6000, 4, 1 / 2600.0);
        h += massif * massif * 900 * mountainous * mountainous;
        h += noise.Fbm(x + 600, z - 900, 2, 1 / 650.0) * 10 * flat;
        if (plateau > 0.001) h = Lerp(h, Terrace(h + 140, 55), plateau);

        const double z0 = LoopSouth - 600, z1 = LoopNorth + 600;
        if (z > z0 - 800 && z < z1 + 800)
        {
            double dRet = Math.Abs(x - ValleyCenterX(z) - ReturnOffset);
            double along = Smoothstep(z0 - 800, z0, z) * (1 - Smoothstep(z1, z1 + 800, z));
            double open = (1 - Smoothstep(350, 900, dRet)) * along;
            if (open > 0) h = Lerp(h, cfg.BaseHeight + hills * 0.8, open);
        }
        return h + cfg.ValleyRimBoost * (1 - Smoothstep(valleyEdge, valleyEdge + 700, dx));
    }

    private double Base(double x, double z)
    {
        double dx = Math.Abs(x - ValleyCenterX(z));
        double ground = Land(x, z, dx);
        double floor = cfg.ValleyFloorHeight + noise.Fbm(x, z, 3, 1 / 350.0) * 3;
        floor -= cfg.RiverDepth * (1 - Smoothstep(cfg.RiverHalfWidth * 0.5, cfg.RiverHalfWidth + 14, dx));
        double h = Lerp(floor, ground, Smoothstep(cfg.ValleyHalfWidth, valleyEdge, dx));
        return h + noise.Fbm(x + 999, z + 999, 3, 1 / 70.0) * 2.5 * Smoothstep(cfg.RiverHalfWidth, cfg.RiverHalfWidth + 30, dx);
    }

    public double HeightAt(double x, double z)
    {
        double h = Base(x, z);
        foreach (var p in passes)
        {
            var (d, t) = ArcDistance(x, z, p.Arc);
            if (d > PassHalfWidth + PassWall) continue;
            // The northern pass runs from the return leg back into the canyon, so its ends swap.
            double floorT = p.Arc.From == 0 ? 1 - t : t;
            double floor = Lerp(p.H0, p.H1, Smoothstep(0.15, 1, floorT)) + noise.Fbm(x, z, 2, 1 / 300.0) * 3;
            if (h > floor) h = Lerp(floor, h, Smoothstep(PassHalfWidth, PassHalfWidth + PassWall, d));
        }
        double dRunway = DistanceToRunway(x, z, rect, 25);
        if (dRunway < runway.Blend) h = Lerp(rect.Height, h, Smoothstep(0, runway.Blend, dRunway));
        double dApproach = DistanceToRunway(x, z, approach);
        if (dApproach < runway.Blend)
        {
            double floor = Lerp(cfg.ValleyFloorHeight + 2, rect.Height, Smoothstep(approach.Z - approach.HalfLength, approach.Z + approach.HalfLength, z));
            if (h > floor) h = Lerp(floor, h, Smoothstep(0, runway.Blend, dApproach));
        }
        return h;
    }
}
