using System;
using System.Collections.Generic;
using System.Linq;
using SkyRacers.Core;
using Xunit;
using Xunit.Abstractions;

namespace SkyRacers.Tests;

/// <summary>A beginner at a keyboard who does exactly what the hints on the screen say, and nothing else.</summary>
public class TakeoffTests
{
    private const double Dt = 1 / 120.0;
    private static readonly Lazy<IWorld> World = new(() => new SeededWorld(Rng.SeedFromText("879415828"), eroded: true));
    private readonly ITestOutputHelper output;
    public TakeoffTests(ITestOutputHelper output) => this.output = output;

    public static IEnumerable<object[]> Cases() =>
        from jet in JetCatalog.All from holds in new[] { false, true } from late in new[] { 0.0, 2.0 } select new object[] { jet.Id, holds, late };

    /// <param name="id">The jet.</param>
    /// <param name="holds">Keeps the nose-up key down after liftoff, until told to put the wheels away.</param>
    /// <param name="late">Seconds before the pilot reacts to "lift the nose".</param>
    [Theory, MemberData(nameof(Cases))]
    public void DoingWhatTheHintsSayTakesOff(string id, bool holds, double late)
    {
        IWorld world = World.Value;
        RunwayRect r = world.Airfield;
        var jet = new Aircraft(JetCatalog.Get(id));
        var wheels = new GroundHandling(r);
        var collision = new CollisionSystem(new HeightField(world), new PropField(world));
        var weather = new Weather(world, new WeatherSettings(6, 90, 0.5));
        var coach = new TakeoffCoach(jet);
        var points = new Vec3[Aircraft.PointCount];
        double start = r.Z + r.HalfLength - 80, key = 0, roll = double.NaN, top = 0, told = 0;
        jet.Reset(new Vec3(r.X, r.Height + jet.GearHeight, start), new Quat(), 0, 0, true);
        wheels.Reset(true, 0);
        coach.Start(true);
        for (double t = 0; t < 40; t += Dt)
        {
            double height = collision.AltitudeAboveGround(jet.Position);
            TakeoffHint hint = coach.Next(wheels.Grounded, height, Dt);
            if (hint == TakeoffHint.WheelsUp) jet.GearDown = false;
            if (hint == TakeoffHint.LiftNose) told += Dt;
            bool pull = (hint == TakeoffHint.LiftNose && told > late) || (holds && !wheels.Grounded && jet.GearDown);
            key = Math.Clamp(key + Math.Clamp((pull ? 1 : 0) - key, -12 * Dt, 5 * Dt), 0, 1);
            weather.Tick(Dt);
            weather.Apply(jet.Flight, height);
            jet.FixedUpdate(Dt, new FlightControls { Pitch = key, Throttle = 1 });
            Assert.NotEqual(GroundEvent.HardLanding, wheels.Update(jet, Dt));
            if (!wheels.Grounded && double.IsNaN(roll)) roll = start - jet.Position.Z;
            jet.WorldPoints(points);
            CollisionResult hit = collision.Check(points);
            Assert.True(hit.Crash == CrashReason.None && !hit.Scrape && !hit.Tree, $"hit after {t:0.0} s at {height - jet.GearHeight:0.0} m: {hit.Crash}");
            top = Math.Max(top, height);
        }
        output.WriteLine($"{id,-8} holds {holds,-5} late {late} s: nose up at {coach.LiftSpeed * 3.6:0} km/h, off after {roll:0} m, {top:0} m high after 40 s");
        Assert.False(jet.GearDown);
        Assert.InRange(roll, 100, 1500);
        // The heavy Blackbird leaves the ground after half that time and climbs slowly at first, as the real one did.
        Assert.True(top > (id == "sr71" ? 120 : 250), $"only {top:0} m high after 40 s");
    }
}