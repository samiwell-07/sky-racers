using System;
using System.Linq;
using SkyRacers.Core;
using Xunit;
using Xunit.Abstractions;

namespace SkyRacers.Tests;

/// <summary>Every jet flies like its real counterpart: flown here, not just calculated.</summary>
public class RealJetTests
{
    private const double Dt = 1 / 120.0;
    private readonly ITestOutputHelper output;
    public RealJetTests(ITestOutputHelper output) => this.output = output;

    public static TheoryData<string> Ids
    {
        get
        {
            var d = new TheoryData<string>();
            foreach (JetDefinition j in JetCatalog.All) d.Add(j.Id);
            return d;
        }
    }

    /// <summary>Flies level at full throttle for a while, held by a simple autopilot; returns the final Mach number.</summary>
    private static double Level(JetDefinition def, double height, double mach, double seconds)
    {
        var jet = new Aircraft(def);
        jet.Reset(new Vec3(0, height, 0), new Quat(), mach * Air.At(height).SoundSpeed, 1);
        for (double t = 0; t < seconds; t += Dt)
        {
            FlightState s = jet.Flight.State;
            // Asks for a gentle climb or descent back to the height, and steers the G it takes.
            double climb = Math.Clamp((height - s.Position.Y) * 0.15, -20, 20), pull = Math.Clamp(1 + (climb - s.Velocity.Y) * 0.05, 0.2, 1.8);
            jet.FixedUpdate(Dt, new FlightControls { Pitch = Math.Clamp((pull - jet.Flight.Telemetry.GLoad) * 0.25, -0.5, 0.5), Throttle = 1 });
        }
        return jet.Flight.Telemetry.Mach;
    }

    [Theory, MemberData(nameof(Ids))]
    public void TopSpeedsMatchThePublishedOnes(string id)
    {
        JetDefinition def = JetCatalog.Get(id);
        Airframe a = def.Flight.Real!;
        // High up it must gain speed all the way, not only hold it.
        double weakest = Enumerable.Range(0, 60).Select(k => 0.95 + (a.HighMach * 0.96 - 0.95) * k / 59).Min(m => a.HighMach < 1 ? 1 : a.SpareClimb(Math.Min(11000, a.HighAltitude), m));
        double low = Level(def, 100, a.LowMach * 0.93, 200), high = Level(def, a.HighAltitude, a.HighMach * 0.95, 400), slow = Level(def, 100, Math.Min(0.5, a.LowMach * 0.8), 240);
        output.WriteLine($"{def.Name}: sea level Mach {low:0.00} (real {a.LowMach:0.00}), high Mach {high:0.00} (real {a.HighMach:0.00}), from slow flight Mach {slow:0.00}; built-in thrust {a.InstalledShare:P0}, least spare climb at 11 km {weakest:0} m/s, drag {a.ZeroLiftDrag(0.5):0.0000} slow, {a.ZeroLiftDrag(a.LowMach):0.0000} at the low top speed, {a.ZeroLiftDrag(a.HighMach):0.0000} at the high one");
        Assert.InRange(low, a.LowMach * 0.96, a.LowMach * 1.04);
        Assert.InRange(high, a.HighMach * 0.95, a.HighMach * 1.05);
        // It must also get there from slow flight, straight through the speed of sound.
        Assert.InRange(slow, a.LowMach * 0.95, a.LowMach * 1.04);
        // The Blackbird's pilots really had to dip its nose to get through.
        Assert.True(weakest > (id == "sr71" ? -20 : 0), "it cannot get through the speed of sound high up");
        Assert.InRange(a.InstalledShare, 0.45, 1.3);
    }

    [Theory, MemberData(nameof(Ids))]
    public void ClimbAndTurnMatchThePublishedLimits(string id)
    {
        JetDefinition def = JetCatalog.Get(id);
        Airframe a = def.Flight.Real!;
        double climb = Enumerable.Range(20, 80).Select(m => m / 100.0).Where(m => m < Math.Min(1, a.LowMach)).Max(m => a.SpareClimb(0, m));
        if (a.ClimbRate > 0) Assert.InRange(climb, a.ClimbRate * 0.97, a.ClimbRate * 1.03);

        // Pull as hard as possible, fast enough for the full G limit.
        var jet = new Aircraft(def);
        double corner = a.CornerSpeed(def.Flight.MaxG), speed = Math.Min(corner * 1.25, a.LowMach * 0.97 * 340);
        jet.Reset(new Vec3(0, 800, 0), new Quat(), speed, 1);
        double most = 0, turn = 0;
        for (int i = 0; i < 180; i++)
        {
            jet.FixedUpdate(Dt, new FlightControls { Pitch = 1, Throttle = 1 });
            most = Math.Max(most, jet.Flight.Telemetry.GLoad);
            turn = Math.Max(turn, jet.Flight.State.PitchRate);
        }
        // And roll.
        jet.Reset(new Vec3(0, 800, 0), new Quat(), Math.Min(200, speed), 1);
        for (int i = 0; i < 120; i++) jet.FixedUpdate(Dt, new FlightControls { Roll = 1, Throttle = 1 });
        output.WriteLine($"{def.Name}: climb {climb:0} m/s, stall {a.StallSpeed * 3.6:0} km/h, corner {corner * 3.6:0} km/h, pulls {most:0.0} G (limit {def.Flight.MaxG}), turns {turn * 57.3:0} deg/s, rolls {jet.Flight.State.RollRate * 57.3:0} deg/s");
        Assert.InRange(most, def.Flight.MaxG * 0.93, def.Flight.MaxG * 1.07);
        Assert.InRange(jet.Flight.State.RollRate, def.Flight.MaxRollRate * 0.93, def.Flight.MaxRollRate * 1.02);
    }

    [Theory, MemberData(nameof(Ids))]
    public void EveryJetTakesOffOnTheRunway(string id)
    {
        RunwayRect r = new ClassicWorld().Airfield;
        var jet = new Aircraft(JetCatalog.Get(id));
        var ground = new GroundHandling(r);
        double start = r.Z + r.HalfLength - 80;
        jet.Reset(new Vec3(r.X, r.Height + jet.GearHeight, start), new Quat(), 0, 0, true);
        ground.Reset(true, 0);
        for (int i = 0; i < 120 * 60 && (ground.Grounded || i < 10); i++)
        {
            bool fast = jet.Flight.Telemetry.Speed > jet.Flight.Config.Real!.StallSpeed * 1.12;
            jet.FixedUpdate(Dt, new FlightControls { Pitch = fast ? 0.5 : 0, Throttle = 1 });
            ground.Update(jet, Dt);
        }
        double run = start - jet.Position.Z;
        output.WriteLine($"{jet.Definition.Name}: leaves the ground after {run:0} m at {jet.Flight.Telemetry.Speed * 3.6:0} km/h");
        Assert.False(ground.Grounded);
        Assert.InRange(run, 150, 1600);
    }

    [Theory, MemberData(nameof(Ids))]
    public void ShapesAreClosedAndHaveTheRealSize(string id)
    {
        JetDesign d = JetDesign.Get(id);
        double span = Math.Max(d.Wing.Outline.Max(p => p.X), d.Stores.Where(s => s.Pylon == 0).Select(s => s.X + 0.1).DefaultIfEmpty(0).Max()) * 2;
        Assert.InRange(span, d.Span * 0.9, d.Span * 1.03);
        for (int i = 1; i < d.Body.Length; i++) Assert.True(d.Body[i].F > d.Body[i - 1].F, $"{id}: body sections out of order at {d.Body[i].F}");
        foreach (Pod p in d.Pods) for (int i = 1; i < p.Sections.Length; i++) Assert.True(p.Sections[i].F > p.Sections[i - 1].F, $"{id}: pod sections out of order");
        // Standing on its wheels nothing may touch the ground.
        double low = d.Pods.SelectMany(p => p.Sections).Concat(d.Body).Min(s => s.Y - s.Down);
        Assert.True(low > -d.Gear.Height + 0.25, $"{id}: belly at {low}, ground at {-d.Gear.Height}");
        Assert.Equal(Aircraft.PointCount, JetDesign.CollisionPoints(id).Length);
    }
}