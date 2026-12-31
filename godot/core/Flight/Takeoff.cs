using System;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>How far a jet may lift its nose before its tail touches the runway.</summary>
public static class TailRoom
{
    /// <summary>The speed (m/s) that carries the jet at an angle its tail has room for.</summary>
    public static double FlyingSpeed(Aircraft jet)
    {
        if (jet.Flight.Config.Real is not { } real) return 80;
        double angle = Math.Min(MaxPitch(jet, 0) * 0.85, 0.21), lift = real.Lift(angle, 0.25, 1);
        return Math.Max(real.StallSpeed * 1.15, Math.Sqrt(real.Mass * 9.81 / (0.5 * Air.SeaDensity * real.WingArea * lift)));
    }

    /// <summary>Largest safe pitch (radians) with the wheels `above` meters over the ground.</summary>
    public static double MaxPitch(Aircraft jet, double above)
    {
        const double clear = 0.35;
        double max = Math.PI / 2;
        foreach (Vec3 p in jet.Frame)
        {
            if (p.Z <= 0) continue;
            // Height of the point at pitch a: h + y cos a - z sin a. Solved for the pitch where only `clear` is left.
            double h = jet.GearHeight + above - clear, size = Hypot(p.Y, p.Z);
            if (h >= size) continue;
            max = Math.Min(max, Math.Asin(Math.Clamp(h / size, -1, 1)) + Math.Atan2(p.Y, p.Z));
        }
        return Math.Max(0, max);
    }
}

public enum TakeoffHint { None, FullThrust, StayStraight, LiftNose, WheelsUp }

/// <summary>Talks a pilot through a takeoff, one step at a time. Doing just what it says must work with every jet.</summary>
public sealed class TakeoffCoach
{
    private readonly Aircraft jet;
    private double airborne;
    private bool active;

    public TakeoffCoach(Aircraft jet)
    {
        this.jet = jet;
        // Said a little early, because people need time to react. The nose waits until the jet is fast enough.
        LiftSpeed = 0.88 * TailRoom.FlyingSpeed(jet);
    }

    /// <summary>Speed in m/s at which to lift the nose.</summary>
    public double LiftSpeed { get; }

    public void Start(bool onGround) => (active, airborne) = (onGround, 0);

    /// <param name="grounded">The wheels are on the runway.</param>
    /// <param name="height">Of the jet above the ground, in meters.</param>
    public TakeoffHint Next(bool grounded, double height, double dt)
    {
        if (!active) return TakeoffHint.None;
        if (!grounded) airborne += dt;
        if (airborne > 40) active = false;
        if (!grounded) return jet.GearDown && height > jet.GearHeight + 10 && jet.Flight.State.Velocity.Y > 1 ? TakeoffHint.WheelsUp : TakeoffHint.None;
        // Back on the runway after a real flight: that was a landing.
        if (airborne > 4) return TakeoffHint.None;
        if (jet.Flight.State.Throttle < 0.98) return TakeoffHint.FullThrust;
        return jet.Flight.Telemetry.Speed < LiftSpeed ? TakeoffHint.StayStraight : TakeoffHint.LiftNose;
    }
}