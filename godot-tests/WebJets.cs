using System.Collections.Generic;
using System.Linq;
using SkyRacers.Core;

namespace SkyRacers.Tests;

/// <summary>The web version's five invented jets, to check that the shared flight code still matches it.</summary>
public static class WebJets
{
    private static readonly IReadOnlyList<JetDefinition> All = new JetDefinition[]
    {
        new("falcon", "F-90 Falcon", "Balanced swept-wing fighter with twin fins and twin engines.",
            FlightConfig.Default, new(0x7b8288, 0x5c6369, 0x959ca1, 0x30353a)),
        new("viper", "V-7 Viper", "Light single-engine, single-fin fighter with clipped swept wings and agile handling.",
            FlightConfig.Default with { MaxRollRate = 4.4, MaxPitchRate = 1.5, MaxThrust = 27, LiftCoefficient = 0.0018, DragCoefficient = 0.00066, RateResponse = 8 },
            new(0x6f7a5a, 0x4e5740, 0x8c946e, 0x2c3024)),
        new("raptor", "R-22 Raptor", "Broad diamond-wing interceptor with twin engines and canted twin fins: fast, heavy handling.",
            FlightConfig.Default with { MaxThrust = 37, DragCoefficient = 0.00057, MaxRollRate = 2.5, MaxPitchRate = 1.0, MaxG = 8, ThrottleRate = 0.8 },
            new(0x596470, 0x3e4650, 0x7b8794, 0x1f242a)),
        new("kestrel", "K-31 Kestrel", "Canard-delta technical racer: strong low-speed lift and responsive controls, but modest speed and acceleration.",
            FlightConfig.Default with
            {
                MaxThrust = 24, ThrottleRate = 0.55, DragCoefficient = 0.00076, LiftCoefficient = 0.002, MaxRollRate = 3.9, MaxPitchRate = 1.45, RateResponse = 7.3,
                MinControlSpeed = 25, FullControlSpeed = 90, StallWarningSpeed = 65, DirectionalStability = 3.6,
            },
            new(0x71818c, 0x4d5c68, 0xa0afb6, 0x233945)),
        new("specter", "S-12 Specter", "Forward-swept pursuit fighter: strong speed and acceleration with moderate agility, below the Raptor in outright pace.",
            FlightConfig.Default with { MaxThrust = 33, ThrottleRate = 0.7, DragCoefficient = 0.00059, MaxRollRate = 3.5, MaxPitchRate = 1.28, RateResponse = 6.5, DirectionalStability = 3.15 },
            new(0x696b7e, 0x454759, 0x9295a7, 0x272938)),
    };

    public static JetDefinition Get(string id) => All.First(j => j.Id == id);
}
