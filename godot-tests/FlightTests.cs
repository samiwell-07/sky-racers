using System;
using System.Text.Json;
using SkyRacers.Core;
using Xunit;

namespace SkyRacers.Tests;

public class FlightTests
{
    private const double Dt = 1 / 120.0;
    private static readonly JsonElement Ref = Reference.Load("flight");

    private static void CheckRow(JsonElement row, Aircraft jet, string what)
    {
        FlightState s = jet.Flight.State;
        FlightTelemetry t = jet.Flight.Telemetry;
        double[] actual =
        {
            s.Position.X, s.Position.Y, s.Position.Z, s.Velocity.X, s.Velocity.Y, s.Velocity.Z,
            s.Orientation.X, s.Orientation.Y, s.Orientation.Z, s.Orientation.W, s.Throttle, t.Aoa, t.GLoad,
        };
        for (int k = 0; k < actual.Length; k++)
            Assert.True(Math.Abs(row[k].GetDouble() - actual[k]) < 1e-6, $"{what} [{k}]: web {row[k].GetDouble()}, C# {actual[k]}");
    }

    [Fact]
    public void EveryJetFliesTheSamePathAsInTheWebVersion()
    {
        foreach (JsonElement f in Ref.GetProperty("flights").EnumerateArray())
        {
            string id = f.GetProperty("id").GetString()!;
            var jet = new Aircraft(WebJets.Get(id));
            Assert.Equal(id, jet.Definition.Id);
            jet.Reset(new Vec3(0, 900, 0), new Quat(), 160, 0.5);
            jet.Flight.Wind.Set(6, 0, 2);
            int row = 0;
            for (int i = 0; i < 1800; i++)
            {
                double t = i * Dt;
                jet.Airbrake = i > 1000 && i < 1200;
                jet.FixedUpdate(Dt, new FlightControls { Pitch = Math.Sin(t * 0.7) * 0.8, Roll = Math.Sin(t * 0.45 + 1) * 0.9, Throttle = t < 4 ? 1 : t < 7 ? -1 : 0.4 });
                if (i == 600) jet.Damage.Apply(0.3);
                if (i % 60 == 59) CheckRow(f.GetProperty("rows")[row++], jet, $"{id} at {t:0.0} s");
            }
        }
    }

    [Fact]
    public void TakeoffMatchesTheWebVersion()
    {
        RunwayRect r = new ClassicWorld().Airfield;
        var jet = new Aircraft(WebJets.Get("falcon"));
        var ground = new GroundHandling(r);
        jet.Reset(new Vec3(r.X, r.Height + JetDesign.UsualGearHeight, r.Z + r.HalfLength - 80), new Quat(), 0, 0, true);
        ground.Reset(true, 0);
        int row = 0;
        for (int i = 0; i < 1800; i++)
        {
            double t = i * Dt;
            jet.FixedUpdate(Dt, new FlightControls { Pitch = t > 7 ? 0.5 : 0, Roll = t > 2 && t < 3 ? 0.4 : 0, Throttle = 1 });
            ground.Update(jet, Dt);
            if (i % 60 != 59) continue;
            JsonElement e = Ref.GetProperty("takeoff")[row++];
            CheckRow(e, jet, $"takeoff at {t:0.0} s");
            Assert.Equal(e[13].GetInt32() == 1, ground.Grounded);
        }
        Assert.False(ground.Grounded);
    }
}
