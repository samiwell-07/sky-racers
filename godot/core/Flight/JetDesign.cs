using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyRacers.Core;

/// <summary>
/// A slice through a body: F meters behind the nose tip, centered at (X, Y), W wide to each side, Up high
/// and Down deep. N and M shape the upper and lower half: 1 = straight sides meeting in a sharp edge,
/// 2 = round, 4 and more = boxy; below 1 the sides cave in, as on a body that flows into a wing.
/// </summary>
public readonly record struct Section(double F, double W, double Up, double Down, double Y = 0, double N = 2, double M = 2, double X = 0);

/// <summary>
/// A tube beside or under the body: an air intake, an engine pod or a fairing. LipDown and LipOut tell how
/// much farther back the lower and the outer edge of an open front lie.
/// </summary>
public sealed record Pod(Section[] Sections)
{
    public bool Mirror { get; init; } = true;
    public bool Open { get; init; }
    public double LipDown { get; init; }
    public double LipOut { get; init; }
    /// <summary>A pointed cone in the intake, reaching this far out of it.</summary>
    public double Spike { get; init; }
    /// <summary>A big fan right behind the opening.</summary>
    public bool Fan { get; init; }
}

/// <summary>A control surface on the wing's trailing edge: center and width along the span, and its chord.</summary>
public sealed record WingControl(double X, double Span, double Chord);

/// <summary>Outline is (distance from the middle, F) around the right wing. Dihedral raises it outward from KinkX on.</summary>
public sealed record WingShape((double X, double F)[] Outline, double Y = 0, double Thickness = 0.28)
{
    public double Dihedral { get; init; }
    public double KinkX { get; init; }
    public WingControl? Aileron { get; init; }
    public WingControl? Flap { get; init; }
    /// <summary>Turns around this point as the jet speeds up, from the drawn position by this many radians.</summary>
    public (double X, double F)? Pivot { get; init; }
    public double Swing { get; init; }
}

/// <summary>A tailplane or small front wing that moves as a whole. Outline is (distance from its root, F).</summary>
public sealed record Stabilizer((double X, double F)[] Outline, double X, double Y, double Dihedral = 0, double Thickness = 0.16);

/// <summary>Outline is (F, height above its root); Cant leans it outward. One in the middle, or a pair.</summary>
public sealed record Fin((double F, double Up)[] Outline, double X, double Y, double Cant = 0, bool Below = false);

public enum Nozzle { Petals, Flat, Fan }

/// <summary>End is where the exhaust leaves.</summary>
public sealed record EngineShape(double X, double Y, double End, double Radius, Nozzle Kind = Nozzle.Petals);

/// <summary>Glass from F0 to F1, highest at Peak; W and H are half its width and its height above Y. Bow is the F of its frame (0 = none).</summary>
public sealed record CanopyShape(double F0, double F1, double Peak, double W, double H, double Y, double Bow = 0, int Seats = 1);

/// <summary>Wheels, and the height of the jet's middle above the ground.</summary>
public sealed record GearShape(double NoseF, double MainF, double MainX, double Height, double NoseWheel = 0.28, double MainWheel = 0.38);

/// <summary>A missile on the right side (mirrored). Pylon 0 = on a rail at the wing tip.</summary>
public readonly record struct Store(double X, double Y, double F, double Pylon = 0.3, bool Large = false);

/// <summary>
/// The shape of a real jet, measured in meters from its nose tip. In the game the jet's axes are: nose
/// toward -Z, up +Y, right wing +X, with the origin at Center.
/// </summary>
public sealed partial record JetDesign
{
    /// <summary>F of the center of gravity, the origin of the finished model.</summary>
    public required double Center { get; init; }
    public required double Length { get; init; }
    public required double Span { get; init; }
    public required Section[] Body { get; init; }
    public Pod[] Pods { get; init; } = Array.Empty<Pod>();
    public required WingShape Wing { get; init; }
    /// <summary>A second, fixed wing part, such as the glove of a swinging wing.</summary>
    public WingShape? Glove { get; init; }
    public Stabilizer? Tail { get; init; }
    public Stabilizer? Canard { get; init; }
    public required Fin[] Fins { get; init; }
    public required EngineShape[] Engines { get; init; }
    public required CanopyShape Canopy { get; init; }
    public required GearShape Gear { get; init; }
    public Store[] Stores { get; init; } = Array.Empty<Store>();
    /// <summary>Length of the thin tube at the nose; 0 = none.</summary>
    public double Probe { get; init; } = 0.7;
    /// <summary>F where the differently colored radar nose ends, and its shade (1 = like the rest).</summary>
    public double Radome { get; init; } = 2;
    public double RadomeShade { get; init; } = 0.8;
    /// <summary>The barrels of a big gun in the nose.</summary>
    public bool Gun { get; init; }

    public double Z(double f) => f - Center;

    /// <summary>Height above the ground of the jet's middle when no design is known (the web version's jets).</summary>
    public const double UsualGearHeight = 2.25;

    private static readonly Vec3[] UsualPoints =
    {
        new(0, 0, -10.2), new(0, -0.9, -3), new(0, -0.9, 4), new(-6.6, 0, 4), new(6.6, 0, 4), new(-3.8, -0.65, 2.2), new(3.8, -0.65, 2.2),
        new(-4.3, -0.05, 8.5), new(4.3, -0.05, 8.5), new(-2.2, 3.7, 7.5), new(2.2, 3.7, 7.5), new(0, -0.5, 9.3),
    };

    public static JetDesign? Find(string id) => All.GetValueOrDefault(id);
    public static JetDesign Get(string id) => Find(JetCatalog.Current(id)) ?? All["f16"];

    /// <summary>Points for collisions, always in the same order: nose, belly, wing tips, wings, tail tips, fin tips, tail.</summary>
    public static Vec3[] CollisionPoints(string id)
    {
        if (Find(id) is not { } d) return UsualPoints;
        double tip = d.Wing.Outline.Max(p => p.X), rise = Math.Tan(d.Wing.Dihedral) * (tip - d.Wing.KinkX), tipF = d.Wing.Outline.Where(p => p.X > tip - 0.2).Average(p => p.F), midF = d.Wing.Outline.Average(p => p.F);
        Section belly = d.Body.OrderBy(s => Math.Abs(s.F - d.Center)).First();
        double low = Math.Min(belly.Y - belly.Down, d.Pods.Where(p => p.Open).SelectMany(p => p.Sections).Select(s => s.Y - s.Down).DefaultIfEmpty(0).Min() * 0.9), front = d.Center - d.Length * 0.22, back = d.Center + d.Length * 0.18;
        Stabilizer aft = d.Tail ?? d.Canard ?? new Stabilizer(new[] { (0.0, d.Length - 1), (1.0, d.Length - 1) }, d.Engines[0].X, 0);
        double aftX = aft.X + aft.Outline.Max(p => p.X), aftF = aft.Outline.Average(p => p.F);
        Fin fin = d.Fins.First(f => !f.Below);
        double up = fin.Outline.Max(p => p.Up), finF = fin.Outline.Where(p => p.Up > up - 0.1).Average(p => p.F), finX = Math.Abs(fin.X) + up * Math.Sin(fin.Cant), finY = fin.Y + up * Math.Cos(fin.Cant);
        Vec3 P(double x, double y, double f) => new(x, y, d.Z(f));
        return new[]
        {
            P(0, d.Body[0].Y, 0), P(0, low, front), P(0, low, back), P(-tip, d.Wing.Y + rise, tipF), P(tip, d.Wing.Y + rise, tipF), P(-tip * 0.55, d.Wing.Y - 0.35, midF), P(tip * 0.55, d.Wing.Y - 0.35, midF),
            P(-aftX, aft.Y, aftF), P(aftX, aft.Y, aftF), P(-finX, finY, finF), P(finX, finY, finF), P(0, -0.3, d.Length - 0.8),
        };
    }
}
