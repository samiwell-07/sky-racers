using System.Collections.Generic;

namespace SkyRacers.Core;

/// <summary>A control surface on the wing's trailing edge: center and width along the span, and its chord.</summary>
public sealed record WingControl(double X, double Span, double Chord);

public sealed record Stabilizer((double X, double Z)[] Outline, double X, double Y, double Z);

/// <summary>Outline is (aft, up) from the fin's root; Cant leans it outward.</summary>
public sealed record Fin((double Z, double Y)[] Outline, double X, double Y, double Cant);

public sealed record EngineShape(double X, double Y, double Z, double Radius, double Length);
public sealed record IntakeShape(double X, double Y, double Z, double Width, double Height, double Length);

/// <summary>Half sizes of the canopy bubble.</summary>
public sealed record CanopyShape(double Y, double Z, double Width, double Height, double Length);

/// <summary>
/// The shape of a jet in meters (entities/jet/designs): nose toward -Z, up +Y, right wing +X.
/// Profile is (radius, distance forward) from tail to nose.
/// </summary>
public sealed record JetDesign
{
    public required (double R, double F)[] Profile { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required (double R, double F)[] Radome { get; init; }
    public required (double X, double Z)[] Wing { get; init; }
    public required Stabilizer Stabilizer { get; init; }
    public required Fin[] Fins { get; init; }
    public required EngineShape[] Engines { get; init; }
    public required CanopyShape Canopy { get; init; }
    public required IntakeShape[] Intakes { get; init; }
    public Stabilizer? Canards { get; init; }
    public required WingControl Aileron { get; init; }
    public required WingControl Flap { get; init; }
    public bool Stores { get; init; }

    public static JetDesign Get(string id) => All.TryGetValue(id, out JetDesign? d) ? d : All["falcon"];

    private static readonly (double, double)[] FalconFin = { (3.95, -0.18), (5.45, 0.78), (6.38, 3.27), (7.46, 3.27), (7.84, 2.92), (8.04, -0.18) };
    private static readonly (double, double)[] RaptorFin = { (3.7, -0.18), (4.85, 0.62), (6.25, 2.45), (7.28, 2.3), (8.02, -0.18) };

    public static readonly IReadOnlyDictionary<string, JetDesign> All = new Dictionary<string, JetDesign>
    {
        ["falcon"] = new()
        {
            Profile = new[] { (0.98, -8.12), (1.12, -6.94), (1.21, -4.4), (1.24, -1.6), (1.16, 1.65), (0.96, 3.95), (0.77, 5.52), (0.59, 6.85), (0.43, 7.72) },
            Width = 1.43, Height = 0.8,
            Radome = new[] { (0.43, 7.72), (0.33, 8.53), (0.2, 9.32), (0.08, 9.91), (0, 10.22) },
            Wing = new[] { (0.46, -6.48), (1.54, -4.88), (2.67, -1.44), (3.12, -1.52), (6.54, 0.93), (6.54, 2.35), (6.02, 2.76), (3.57, 3.6), (0.46, 5.36) },
            Stabilizer = new(new[] { (-0.8, -1.37), (0.68, -1.0), (3.57, 0.22), (3.4, 1.04), (2.79, 1.42), (-0.8, 0.82) }, 1.12, -0.15, 7.17),
            Fins = new[] { new Fin(FalconFin, -0.96, 0.35, 0.21), new Fin(FalconFin, 0.96, 0.35, -0.21) },
            Engines = new[] { new EngineShape(-0.74, -0.08, 8.15, 0.69, 2.48), new EngineShape(0.74, -0.08, 8.15, 0.69, 2.48) },
            Canopy = new(0.63, -4.83, 0.56, 0.64, 2.25),
            Intakes = new[] { new IntakeShape(-1.46, -0.26, -0.99, 0.94, 1.08, 4.42), new IntakeShape(1.46, -0.26, -0.99, 0.94, 1.08, 4.42) },
            Aileron = new(4.83, 2.12, 0.62), Flap = new(2.52, 1.76, 0.88), Stores = true,
        },
        ["viper"] = new()
        {
            Profile = new[] { (0.72, -6.75), (0.86, -5.8), (0.94, -3.2), (1.01, -0.8), (1, 1.4), (0.91, 3.3), (0.74, 4.7), (0.5, 6.05), (0.49, 6.25) },
            Width = 1.03, Height = 0.85,
            Radome = new[] { (0.49, 6.25), (0.4, 6.85), (0.22, 7.7), (0.08, 8.15), (0, 8.35) },
            Wing = new[] { (0.25, -5.05), (0.96, -3.55), (1.52, -1.42), (5.18, 0.4), (5.18, 2.08), (4.87, 2.46), (1.25, 2.93), (0.25, 3.58) },
            Stabilizer = new(new[] { (-0.58, -1.32), (0.24, -1.05), (2.26, 0.32), (2.19, 1.02), (1.79, 1.3), (-0.58, 0.65) }, 0.76, -0.15, 5.79),
            Fins = new[] { new Fin(new[] { (2.28, -0.1), (4.16, 0.94), (5.47, 3.05), (6.36, 3.05), (6.48, 1.22), (6.78, -0.1) }, 0, 0.32, 0) },
            Engines = new[] { new EngineShape(0, -0.03, 6.85, 0.68, 1.65) },
            Canopy = new(0.64, -3.85, 0.62, 0.76, 1.55),
            Intakes = new[] { new IntakeShape(0, -0.73, -1.65, 1.35, 0.76, 3.35) },
            Aileron = new(3.88, 1.7, 0.52), Flap = new(2.08, 1.35, 0.68),
        },
        ["raptor"] = new()
        {
            Profile = new[] { (0.98, -8.16), (1.13, -7.25), (1.22, -4.8), (1.27, -1.6), (1.26, 1.65), (1.15, 3.75), (0.82, 5.35), (0.53, 7.12), (0.37, 8.28) },
            Width = 1.79, Height = 0.72,
            Radome = new[] { (0.37, 8.28), (0.24, 9.18), (0.09, 10.02), (0, 10.42) },
            Wing = new[] { (0.34, -6.55), (1.46, -5.15), (2.26, -3.32), (2.92, -3.08), (6.7, 0.74), (6.56, 1.58), (3.55, 5.55), (1.77, 5.96), (0.34, 5.82) },
            Stabilizer = new(new[] { (-0.8, -1.2), (0.9, -1.57), (3.25, 0.82), (2.15, 2.12), (-0.8, 1.07) }, 1.35, -0.04, 7.12),
            Fins = new[] { new Fin(RaptorFin, -1.38, 0.31, 0.54), new Fin(RaptorFin, 1.38, 0.31, -0.54) },
            Engines = new[] { new EngineShape(-0.94, -0.06, 8.22, 0.73, 2.46), new EngineShape(0.94, -0.06, 8.22, 0.73, 2.46) },
            Canopy = new(0.54, -4.84, 0.58, 0.51, 1.92),
            Intakes = new[] { new IntakeShape(-1.68, -0.25, -1.31, 1.08, 0.82, 4.65), new IntakeShape(1.68, -0.25, -1.31, 1.08, 0.82, 4.65) },
            Aileron = new(5.13, 2.36, 0.62), Flap = new(2.76, 1.24, 0.78),
        },
        ["kestrel"] = new()
        {
            Profile = new[] { (0.78, -6.85), (0.91, -5.7), (1.01, -3.8), (1.09, -1.6), (1.12, 0.6), (1.03, 2.45), (0.86, 4.15), (0.66, 5.5), (0.43, 6.8) },
            Width = 1.18, Height = 0.88,
            Radome = new[] { (0.43, 6.8), (0.32, 7.52), (0.17, 8.19), (0, 8.75) },
            Wing = new[] { (0.3, -2.63), (1.42, -1.98), (6.68, 3.93), (6.68, 4.53), (0.3, 5.96) },
            Stabilizer = new(new[] { (-0.58, -0.5), (0.54, -0.63), (1.12, -0.66), (0.93, 0.09), (-0.58, 0.6) }, 0.86, -0.1, 6.36),
            Fins = new[] { new Fin(new[] { (1.82, -0.13), (3.41, 0.98), (5.06, 3.23), (5.96, 3.23), (6.68, -0.13) }, 0, 0.31, 0) },
            Engines = new[] { new EngineShape(0, -0.02, 7.05, 0.76, 1.86) },
            Canopy = new(0.64, -4.1, 0.54, 0.64, 1.75),
            Intakes = new[] { new IntakeShape(-1.16, -0.22, -1.54, 0.86, 0.94, 2.7), new IntakeShape(1.16, -0.22, -1.54, 0.86, 0.94, 2.7) },
            Canards = new(new[] { (-0.64, -1.18), (0.34, -1.12), (2.91, 0.28), (2.76, 0.88), (-0.64, 0.68) }, 0.8, 0.31, -4.12),
            Aileron = new(5.01, 2.48, 0.68), Flap = new(2.56, 1.78, 0.94),
        },
        ["specter"] = new()
        {
            Profile = new[] { (1.01, -8.16), (1.13, -7.05), (1.19, -4.7), (1.16, -2.05), (1.02, 0.65), (0.83, 2.45), (0.69, 3.95), (0.56, 5.55), (0.39, 7.12) },
            Width = 1.48, Height = 0.81,
            Radome = new[] { (0.39, 7.12), (0.3, 8.22), (0.18, 9.35), (0.07, 10.12), (0, 10.48) },
            Wing = new[] { (0.32, -0.65), (1.72, 1.82), (6.36, -4.1), (6.68, -4.32), (6.73, -3.2), (6.28, -2.24), (1.65, 5.48), (0.32, 5.64) },
            Stabilizer = new(new[] { (-0.8, -1.08), (0.58, -1.26), (3.04, 0.26), (2.91, 0.92), (1.52, 1.43), (-0.8, 0.75) }, 1.13, -0.08, 7.26),
            Fins = new[] { new Fin(new[] { (2.55, -0.16), (4.74, 0.9), (6.34, 3.48), (7.28, 3.48), (8.14, 0.28), (8.1, -0.16) }, 0, 0.32, 0) },
            Engines = new[] { new EngineShape(-0.77, -0.07, 8.13, 0.69, 2.54), new EngineShape(0.77, -0.07, 8.13, 0.69, 2.54) },
            Canopy = new(0.45, -4.16, 0.47, 0.55, 2.06),
            Intakes = new[] { new IntakeShape(-1.23, -0.24, -0.21, 0.93, 0.84, 4.65), new IntakeShape(1.23, -0.24, -0.21, 0.93, 0.84, 4.65) },
            Aileron = new(5.07, 2.04, 0.54), Flap = new(2.83, 1.74, 0.79),
        },
    };
}
