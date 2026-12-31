using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyRacers.Core;

/// <summary>Factory paint, as 0xRRGGBB.</summary>
public sealed record JetPaint(int Base, int Dark, int Light, int Marking);

/// <summary>A flyable jet.</summary>
public sealed record JetDefinition(string Id, string Name, string Description, FlightConfig Flight, JetPaint Paint)
{
    public string Country { get; init; } = "";
    public int FirstFlight { get; init; }
}

/// <summary>
/// Twelve real jets. Mass, wings, engines, top speed high up, climb and G limit are published figures
/// (Wikipedia's specification tables, December 2026). Where nothing official exists, mostly top speeds
/// at sea level and the climb of the newest jets, a commonly quoted estimate stands in; those are marked.
/// </summary>
public static class JetCatalog
{
    private const double Tonne = 1000, KiloNewton = 1000;

    private static FlightConfig Fly(Airframe a, double maxG, double minG, double pitch, double rollDegrees, double response = 6, double spool = 0.6) => FlightConfig.Default with
    {
        Real = a, MaxG = maxG, MinG = minG, MaxPitchRate = pitch, MaxRollRate = rollDegrees * MathUtil.Deg2Rad, RateResponse = response, ThrottleRate = spool,
        MinControlSpeed = a.StallSpeed * 0.45, FullControlSpeed = Math.Max(95, a.StallSpeed * 1.7), StallWarningSpeed = a.StallSpeed * 1.12,
    };

    public static readonly IReadOnlyList<JetDefinition> All = new JetDefinition[]
    {
        new("f16", "F-16C Fighting Falcon", "Small, light and razor sharp: rolls faster than anything else here and turns at 9 G. One engine, and a cockpit with an open view all around.",
            Fly(new Airframe { Mass = 10.66 * Tonne, WingArea = 27.87, Span = 9.96, DryThrust = 76.3 * KiloNewton, WetThrust = 131.2 * KiloNewton, LowMach = 1.2, HighMach = 2.05, HighAltitude = 12190, ClimbRate = 254, Ceiling = 15240, MaxLift = 1.6, StallAngle = 0.44, CleanDrag = 0.0195 }, 9, -3, 1.35, 324, 8),
            new(0x7d858c, 0x5d656d, 0x98a0a6, 0xb5372a)) { Country = "USA", FirstFlight = 1974 },
        // Sea level speed: estimate.
        new("fa18", "F/A-18E Super Hornet", "The Navy's workhorse. Not the fastest, but it stays in control at very low speeds and points its nose where others stall.",
            Fly(new Airframe { Mass = 18.59 * Tonne, WingArea = 46.5, Span = 13.62, DryThrust = 124.6 * KiloNewton, WetThrust = 195.8 * KiloNewton, LowMach = 1.1, HighMach = 1.8, HighAltitude = 12190, ClimbRate = 228, Ceiling = 15940, MaxLift = 1.85, StallAngle = 0.58, CleanDrag = 0.0225 }, 7.5, -3, 1.25, 225),
            new(0x8a9298, 0x747c83, 0xa0a8ad, 0xc9a227)) { Country = "USA", FirstFlight = 1995 },
        // Climb: estimate.
        new("f22", "F-22A Raptor", "Stealth fighter with enormous thrust. Cruises faster than sound without afterburner and climbs like a rocket.",
            Fly(new Airframe { Mass = 24.48 * Tonne, WingArea = 78.04, Span = 13.56, DryThrust = 232 * KiloNewton, WetThrust = 312 * KiloNewton, LowMach = 1.21, HighMach = 2.25, HighAltitude = 12190, ClimbRate = 320, Ceiling = 19800, MaxLift = 1.75, StallAngle = 0.56, CleanDrag = 0.0170, Efficiency = 0.8 }, 9, -3, 1.3, 230),
            new(0x6a737b, 0x545d66, 0x7f8890, 0x2b5fa8)) { Country = "USA", FirstFlight = 1997 },
        // Sea level speed and climb: estimates.
        new("f35", "F-35A Lightning II", "The newest stealth fighter: one giant engine, lots of thrust, and calm, precise handling. More brawler than sprinter.",
            Fly(new Airframe { Mass = 18.13 * Tonne, WingArea = 42.74, Span = 10.67, DryThrust = 125 * KiloNewton, WetThrust = 191 * KiloNewton, LowMach = 1.06, HighMach = 1.6, HighAltitude = 11000, ClimbRate = 230, Ceiling = 15240, MaxLift = 1.7, StallAngle = 0.56, CleanDrag = 0.0215 }, 9, -3, 1.2, 220),
            new(0x5d656c, 0x4d555c, 0x70787e, 0x2a2f35)) { Country = "USA", FirstFlight = 2006 },
        new("f15", "F-15C Eagle", "Big wings, two huge engines and Mach 2.5. Holds the best climb of all the classic fighters.",
            Fly(new Airframe { Mass = 17.0 * Tonne, WingArea = 56.5, Span = 13.06, DryThrust = 129.8 * KiloNewton, WetThrust = 211.4 * KiloNewton, LowMach = 1.2, HighMach = 2.5, HighAltitude = 13700, ClimbRate = 340.6, Ceiling = 19800, MaxLift = 1.5, StallAngle = 0.46, CleanDrag = 0.0200 }, 9, -3, 1.1, 220),
            new(0x7b8790, 0x59656f, 0x94a0a8, 0x2f7a45)) { Country = "USA", FirstFlight = 1972 },
        // Sea level speed: estimate. The span is a middle position of the swinging wings.
        new("f14", "F-14D Tomcat", "The legend with swinging wings: spread for slow flight, folded back for Mach 2.3. Watch them move as you speed up.",
            Fly(new Airframe { Mass = 24.4 * Tonne, WingArea = 52.5, Span = 14.5, DryThrust = 145.3 * KiloNewton, WetThrust = 239.8 * KiloNewton, LowMach = 1.15, HighMach = 2.34, HighAltitude = 12190, ClimbRate = 229, Ceiling = 16150, MaxLift = 2.0, StallAngle = 0.50, CleanDrag = 0.0205 }, 7.5, -3, 0.95, 180, 5),
            new(0x8b9298, 0x707880, 0xa3a9ad, 0xb5372a)) { Country = "USA", FirstFlight = 1970 },
        new("a10", "A-10C Thunderbolt II", "Slow, tough and at home between the trees. It was built around its gun and turns tightly at speeds where jets fall out of the sky.",
            Fly(new Airframe { Mass = 14.3 * Tonne, WingArea = 47.0, Span = 17.53, DryThrust = 80.6 * KiloNewton, WetThrust = 80.6 * KiloNewton, LowMach = 0.5765, HighMach = 0.58, HighAltitude = 1500, ClimbRate = 30, Ceiling = 13700, MaxLift = 1.8, StallAngle = 0.36, HighBypass = true, Efficiency = 0.85 }, 7.33, -3, 0.95, 140, 5, 0.4),
            new(0x79818a, 0x5c656e, 0x8e969d, 0x8c2f28)) { Country = "USA", FirstFlight = 1972 },
        // No official speed at sea level; its climb figure is for full tanks, so the engines' losses are set directly.
        new("sr71", "SR-71A Blackbird", "The fastest jet ever built: Mach 3.3 at the edge of space. Heavy and stiff down low, so climb high and let it run.",
            Fly(new Airframe { Mass = 48.8 * Tonne, WingArea = 167.2, Span = 16.94, DryThrust = 222.4 * KiloNewton, WetThrust = 302.5 * KiloNewton, LowMach = 1.0, HighMach = 3.3, HighAltitude = 24400, Installed = 0.72, Ceiling = 25900, MaxLift = 1.0, StallAngle = 0.40, CleanDrag = 0.0085, Efficiency = 0.7, ThrottleRatio = 2.05 }, 3.5, -1, 0.55, 90, 3.5, 0.35),
            new(0x14161a, 0x0e1013, 0x1d2026, 0xa02820)) { Country = "USA", FirstFlight = 1964 },
        new("typhoon", "Eurofighter Typhoon", "Europe's dogfighter: a delta wing with small wings in front, very light for its power. Superb in fast, hard turns.",
            Fly(new Airframe { Mass = 13.95 * Tonne, WingArea = 51.2, Span = 10.95, DryThrust = 120.1 * KiloNewton, WetThrust = 179.7 * KiloNewton, LowMach = 1.25, HighMach = 2.35, HighAltitude = 11000, ClimbRate = 315, Ceiling = 16765, MaxLift = 1.45, StallAngle = 0.50, CleanDrag = 0.0185, Efficiency = 0.78 }, 9, -3, 1.4, 250, 8),
            new(0x8d979d, 0x7d878d, 0x9fa8ad, 0x274f9e)) { Country = "Europe", FirstFlight = 1994 },
        // Sea level speed and climb: estimates.
        new("gripen", "JAS 39E Gripen", "Sweden's light fighter, made to take off from ordinary roads. Quick to answer and easy to fly.",
            Fly(new Airframe { Mass = 10.2 * Tonne, WingArea = 31, Span = 8.6, DryThrust = 64 * KiloNewton, WetThrust = 98 * KiloNewton, LowMach = 1.14, HighMach = 2.0, HighAltitude = 15240, ClimbRate = 254, Ceiling = 16000, MaxLift = 1.5, StallAngle = 0.46, CleanDrag = 0.0185 }, 9, -3, 1.4, 260, 8),
            new(0x838d96, 0x737d87, 0x98a2aa, 0xd9b02a)) { Country = "Sweden", FirstFlight = 2017 },
        // Sea level speed and climb: estimates.
        new("su57", "Su-57 Felon", "Russia's stealth fighter: wide, flat and very agile, with thrust that can be steered.",
            Fly(new Airframe { Mass = 24.05 * Tonne, WingArea = 78.8, Span = 14.1, DryThrust = 176.6 * KiloNewton, WetThrust = 284.4 * KiloNewton, LowMach = 1.12, HighMach = 2.0, HighAltitude = 12000, ClimbRate = 300, Ceiling = 18800, MaxLift = 1.75, StallAngle = 0.60, CleanDrag = 0.0180 }, 9, -3, 1.35, 240),
            new(0x6f8794, 0x3f4d5a, 0xa9b8bf, 0xb5372a)) { Country = "Russia", FirstFlight = 2010 },
        // Sea level speed: estimate.
        new("su47", "Su-47 Berkut", "A one-off with wings swept forward. It never went into service, but nothing else looks or turns quite like it.",
            Fly(new Airframe { Mass = 22.0 * Tonne, WingArea = 56, Span = 16.7, DryThrust = 186.2 * KiloNewton, WetThrust = 306 * KiloNewton, LowMach = 1.14, HighMach = 2.07, HighAltitude = 12000, ClimbRate = 233, Ceiling = 18000, MaxLift = 2.0, StallAngle = 0.62, CleanDrag = 0.0215 }, 9, -3, 1.3, 230),
            new(0x23272f, 0x171a20, 0x343a45, 0xc9ced4)) { Country = "Russia", FirstFlight = 1997 },
    };

    /// <summary>The jets of earlier versions of the game, so old settings keep working.</summary>
    private static readonly Dictionary<string, string> Renamed = new() { ["falcon"] = "fa18", ["viper"] = "f16", ["raptor"] = "f22", ["kestrel"] = "gripen", ["specter"] = "su47" };

    public static string Current(string id) => Renamed.GetValueOrDefault(id, id);
    public static JetDefinition Get(string id) => All.FirstOrDefault(j => j.Id == Current(id)) ?? All[0];
}
