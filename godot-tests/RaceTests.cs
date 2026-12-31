using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SkyRacers.Core;
using Xunit;
using Xunit.Abstractions;

namespace SkyRacers.Tests;

public class RaceTests
{
    private const double Dt = 1 / 120.0;
    private readonly ITestOutputHelper output;
    public RaceTests(ITestOutputHelper output) => this.output = output;

    private static Gate Simple() => new(new Vec3(0, 100, 0), new Vec3(0, 0, -1), 66, 55, 0.9);

    [Theory]
    [InlineData(0, 100, 10, -10, GateCrossing.Inside)]
    [InlineData(33.5, 127, 10, -10, GateCrossing.Inside)]
    [InlineData(40, 100, 10, -10, GateCrossing.Outside)]
    [InlineData(500, 100, 10, -10, GateCrossing.None)]
    [InlineData(0, 100, -10, 10, GateCrossing.None)]
    public void GatesCountOnlyForwardAndNearby(double x, double y, double fromZ, double toZ, GateCrossing expected) =>
        Assert.Equal(expected, RaceProgress.Cross(new Vec3(x, y, fromZ), new Vec3(x, y, toZ), Simple(), RaceProgress.MissRadius, out _));

    [Fact]
    public void AMissedGateCostsThreeSecondsAndTheRaceGoesOn()
    {
        Gate[] gates = { Simple(), Simple() with { Center = new Vec3(0, 100, -500) } };
        var p = new RaceProgress(2, 2);
        GateResult Pass(double x, double z, double time) => p.Update(new[] { new Vec3(x, 100, z + 5) }, new[] { new Vec3(x, 100, z - 5) }, gates, time, 0.1);
        Assert.False(Pass(0, 0, 1).Missed);
        Assert.True(Pass(60, -500, 3).LapDone);
        Assert.Equal((2, 0, 1), (p.Lap, p.GateIndex, p.Missed));
        Pass(0, 0, 5);
        Assert.True(Pass(0, -500, 7).Finished);
        // The gate lies in the middle of the last step of 0.1 s.
        Assert.Equal(7 - 0.05 + 3, p.FinishTime, 6);
    }

    [Fact]
    public void AGhostComesBackWhereItWasRecorded()
    {
        var ghost = new GhostData();
        for (double t = 0; t < 2; t += Dt) ghost.Record(t, new Vec3(t * 100, 50, 0), new Quat());
        var at = new Vec3();
        Assert.True(ghost.Sample(1.23, at, new Quat()));
        Assert.Equal(123, at.X, 0);
        Assert.False(ghost.Sample(5, at, new Quat()));
    }

    /// <summary>Races of computer pilots: every jet, on courses of all kinds, in different worlds.</summary>
    public static IEnumerable<object[]> Races()
    {
        string[] jets = JetCatalog.All.Select(j => j.Id).ToArray(), seeds = { "879415828", "42" };
        int k = 0;
        foreach (string seed in seeds)
            foreach (RaceDifficulty d in Enum.GetValues<RaceDifficulty>())
                foreach (bool loop in new[] { false, true })
                    yield return new object[] { seed, d, loop, jets[k++ % jets.Length] };
    }

    [Theory, MemberData(nameof(Races))]
    public void ComputerPilotsFinishCleanRaces(string seed, RaceDifficulty difficulty, bool loop, string id)
    {
        IWorld world = new SeededWorld(Rng.SeedFromText(seed), eroded: true);
        var ground = new HeightField(world);
        var things = new PropField(world);
        var clock = Stopwatch.StartNew();
        CourseDef def = new CourseGenerator(world, ground, things).Make(difficulty, loop);
        double made = clock.Elapsed.TotalSeconds;
        var course = new ResolvedCourse(def, ground);
        var jet = new Aircraft(JetCatalog.Get(id));
        var collision = new CollisionSystem(ground, things);
        var pilot = new AiPilot(0.8, 5, ground, things) { TargetSpeed = AiSpeed.For(jet.Definition, difficulty) };
        var progress = new RaceProgress(course.Gates.Count, 1);
        jet.Reset(course.Start, new Quat().SetFromEulerYXZ(0, course.Heading, 0), Math.Min(180, pilot.TargetSpeed), 0.7);
        Vec3[] before = new Vec3[Aircraft.PointCount], after = new Vec3[Aircraft.PointCount];
        string end = "";
        bool crashed = false;
        double time = 0, top = 0;
        for (; time < 600 && !progress.Finished; time += Dt)
        {
            Gate gate = course.Gates[progress.GateIndex], next = course.Gates[(progress.GateIndex + 1) % course.Gates.Count];
            jet.FixedUpdate(Dt, pilot.Fly(jet, Waypoint.Of(gate), loop || progress.GateIndex + 1 < course.Gates.Count ? Waypoint.Of(next) : null, Dt));
            jet.WorldPoints(before, true);
            jet.WorldPoints(after);
            if (progress.Update(before, after, course.Gates, time + Dt, Dt).Missed)
            {
                Vec3 off = new Vec3().SubVectors(jet.Position, gate.Center);
                end += $" [gate {progress.GatesDone}: {off.Dot(gate.Side):0} m aside, {off.Y:0} m up, {jet.Flight.Telemetry.Speed:0} m/s]";
            }
            top = Math.Max(top, jet.Flight.Telemetry.GLoad);
            CollisionResult hit = collision.Check(after);
            if (hit.Crash == CrashReason.None && !hit.Scrape && !hit.Tree) continue;
            crashed = true;
            end += $" hit {(hit.Tree ? "a tree" : hit.Scrape ? "the ground with a wing" : hit.Crash)} before gate {progress.GateIndex + 1}";
            break;
        }
        output.WriteLine($"{def.Name} ({difficulty}, seed {seed}), {id}: {def.Gates.Count} gates, {def.LapLength / 1000:0.0} km, made in {made:0.0} s, flown in {time:0} s, gold {def.MedalsFor(pilot.TargetSpeed).Gold:0}, missed {progress.Missed}, up to {top:0.0} G {end}");
        Assert.False(crashed, end);
        Assert.True(progress.Finished, $"stuck before gate {progress.GateIndex + 1}");
        // The SR-71 turns too wide for this and never races on its own.
        Assert.InRange(progress.Missed, 0, id == "sr71" ? 3 : 1);
    }
}
