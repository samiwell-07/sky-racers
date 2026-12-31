using System;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>Flight tuning (config/flightConfig.ts). SI units; forces are accelerations.</summary>
public sealed record FlightConfig
{
    public double Gravity { get; init; } = 9.81;
    public double MaxThrust { get; init; } = 30;
    public double ThrottleRate { get; init; } = 0.6;
    public double AfterburnerThreshold { get; init; } = 0.85;

    /// <summary>Lift = LiftCoefficient * speed² * CL, with CL = Cl0 + ClAlpha * angle of attack.</summary>
    public double LiftCoefficient { get; init; } = 0.0016;
    public double Cl0 { get; init; } = 0.25;
    public double ClAlpha { get; init; } = 4.5;
    public double StallAngle { get; init; } = 0.3;
    public double PostStallLift { get; init; } = 0.35;

    public double DragCoefficient { get; init; } = 0.00062;
    public double InducedDrag { get; init; } = 0.0004;
    public double SideForce { get; init; } = 2.5;

    public double MaxPitchRate { get; init; } = 1.2;
    public double MaxRollRate { get; init; } = 3.2;
    public double RateResponse { get; init; } = 6;
    public double MinControlSpeed { get; init; } = 30;
    public double FullControlSpeed { get; init; } = 110;
    public double MinControlAuthority { get; init; } = 0.15;

    public double DirectionalStability { get; init; } = 3;
    public double StallPitchDown { get; init; } = 4;
    public bool AlphaLimiter { get; init; } = true;
    public double MaxG { get; init; } = 9;
    public double StallWarningSpeed { get; init; } = 75;
    /// <summary>Largest pull the other way.</summary>
    public double MinG { get; init; } = -3;

    /// <summary>
    /// A real aircraft: it then decides about thrust, lift and drag, and speeds in this file count as
    /// indicated ones, which grow smaller in thin air. Null flies exactly like the web version.
    /// </summary>
    public Airframe? Real { get; init; }

    public static readonly FlightConfig Default = new();
}

/// <summary>Pilot inputs, each -1..1: pitch + = nose up, roll + = right, throttle + = forward. There is no yaw.</summary>
public struct FlightControls
{
    public double Pitch, Roll, Throttle;
    /// <summary>Position 0..1 of a physical throttle lever; replaces Throttle when set.</summary>
    public double? ThrottleLever;
}

public sealed class FlightState
{
    public readonly Vec3 Position = new(), Velocity = new();
    /// <summary>Body axes: forward = -Z, up = +Y, right = +X.</summary>
    public readonly Quat Orientation = new();
    public double PitchRate, RollRate, Throttle;
}

public sealed class FlightTelemetry
{
    public double Speed, Aoa, Sideslip, GLoad = 1, Mach;
    public bool Stalled, StallWarning, Afterburner;
}

/// <summary>Performance multipliers from damage, gear and airbrake (1 = normal).</summary>
public sealed class FlightModifiers
{
    public double Thrust = 1, Lift = 1, Drag = 1, Roll = 1, Pitch = 1;
    /// <summary>0..1, only for real aircraft.</summary>
    public double Flaps;
}

/// <summary>
/// Jet flight model (physics/FlightModel.ts). The stick commands pitch and roll rates; turns come
/// from banking, and the nose follows the flight path. Past the stall angle, lift collapses.
/// </summary>
public sealed class FlightModel
{
    private const double MinAeroSpeed = 8, LeverFollowScale = 2;
    private readonly Vec3 air = new(), fwd = new(), up = new(), right = new(), vDir = new(), liftDir = new(), accel = new(), omega = new();
    private readonly Quat dq = new();

    public FlightModel(FlightConfig config) => Config = config;

    public FlightConfig Config { get; set; }
    public FlightState State { get; } = new();
    public FlightTelemetry Telemetry { get; } = new();
    public FlightModifiers Modifiers { get; } = new();
    /// <summary>Steady wind (m/s) and gust acceleration (m/s²).</summary>
    public Vec3 Wind { get; } = new();
    public Vec3 Gust { get; } = new();
    /// <summary>Turbulence, in rad/s.</summary>
    public double TurbulencePitch, TurbulenceRoll;

    public void Reset(Vec3 position, Quat orientation, double speed, double throttle)
    {
        State.Position.Copy(position);
        State.Orientation.Copy(orientation).Normalize();
        State.Velocity.Set(0, 0, -1).ApplyQuaternion(State.Orientation).MultiplyScalar(speed);
        State.PitchRate = State.RollRate = 0;
        State.Throttle = Clamp(throttle, 0, 1);
        UpdateTelemetry(0, 1, false, 0);
    }

    /// <summary>CL: straight up to the stall angle, then dropping sharply.</summary>
    public static double Lift(double aoa, FlightConfig c)
    {
        double max = c.Cl0 + c.ClAlpha * c.StallAngle, linear = Clamp(c.Cl0 + c.ClAlpha * aoa, -max, max);
        double over = Math.Abs(aoa) - c.StallAngle;
        return over <= 0 ? linear : linear * Clamp(1 - over * 4, c.PostStallLift, 1);
    }

    /// <summary>Keeps the stick from pulling past ~92% of the stall angle.</summary>
    public static double LimitPitchRate(double rate, double aoa, FlightConfig c)
    {
        if (!c.AlphaLimiter || rate == 0) return rate;
        double limit = c.StallAngle * 0.92, fadeStart = limit * 0.75, dir = Sign(rate), toward = dir * aoa;
        if (toward <= fadeStart) return rate;
        return toward >= limit ? -dir * (toward - limit) * 10 : rate * ((limit - toward) / (limit - fadeStart));
    }

    public void Step(double dt, in FlightControls controls)
    {
        FlightState s = State;
        FlightConfig c = Config;
        FlightModifiers m = Modifiers;

        if (controls.ThrottleLever is { } lever && double.IsFinite(lever))
        {
            double step = c.ThrottleRate * LeverFollowScale * dt;
            s.Throttle = Clamp(s.Throttle + Clamp(Clamp(lever, 0, 1) - s.Throttle, -step, step), 0, 1);
        }
        else
        {
            s.Throttle = Clamp(s.Throttle + Clamp(controls.Throttle, -1, 1) * c.ThrottleRate * dt, 0, 1);
        }

        fwd.Set(0, 0, -1).ApplyQuaternion(s.Orientation);
        up.Set(0, 1, 0).ApplyQuaternion(s.Orientation);
        right.Set(1, 0, 0).ApplyQuaternion(s.Orientation);
        air.Copy(s.Velocity).Sub(Wind);
        double speed = air.Length(), vF = air.Dot(fwd), vU = air.Dot(up), vR = air.Dot(right);
        // Parked in a crosswind the airflow is sideways; that must not read as a stall.
        bool flowing = speed > MinAeroSpeed;
        double aoa = flowing ? Math.Atan2(-vU, vF) : 0, sideslip = flowing ? Math.Atan2(vR, vF) : 0;
        bool stalled = Math.Abs(aoa) > (c.Real?.StallAngle ?? c.StallAngle);
        Air sky = c.Real is null ? default : Air.At(s.Position.Y);
        double indicated = c.Real is null ? speed : speed * Math.Sqrt(sky.Density / Air.SeaDensity), mach = c.Real is null ? 0 : speed / sky.SoundSpeed;
        double moment = Clamp(indicated / c.FullControlSpeed, 0, 1), limit = double.NaN, lowest = 0, path = 0;

        double thrust = c.Real is { } engine ? engine.Thrust(s.Throttle, c.AfterburnerThreshold, sky, mach) / engine.Mass : s.Throttle * c.MaxThrust;
        accel.Set(0, -c.Gravity, 0).AddScaledVector(fwd, thrust * m.Thrust);
        double cl = c.Real is null ? Lift(aoa, c) : c.Real.Lift(aoa, mach, m.Flaps);
        if (speed > 1)
        {
            vDir.Copy(air).DivideScalar(speed);
            // Lift is perpendicular to the flight path, in the plane of the jet's up axis.
            liftDir.Copy(up).AddScaledVector(vDir, -up.Dot(vDir));
            if (c.Real is { } real)
            {
                // Air pressure on the wings, as acceleration.
                double q = 0.5 * sky.Density * speed * speed * real.WingArea / real.Mass, lift = Clamp(q * m.Lift * cl, c.MinG * c.Gravity * 1.15, c.MaxG * c.Gravity * 1.05);
                if (liftDir.LengthSq() > 1e-8) accel.AddScaledVector(liftDir.Normalize(), lift);
                double broadside = 1.3 * Math.Max(0, Math.Abs(Math.Sin(aoa)) - Math.Sin(real.StallAngle));
                accel.AddScaledVector(vDir, -q * (real.ZeroLiftDrag(mach) * m.Drag + real.LiftDrag(lift / q, mach) + broadside));
                // The angles at which the wings pull as hard as the jet may, and how fast the flight path turns now.
                double slope = real.LiftSlope / (1 + 0.55 * Math.Max(0, mach - 1)), zero = Airframe.Camber + 0.35 * m.Flaps;
                limit = Math.Min(real.StallAngle * 0.95, (c.MaxG * c.Gravity / (q * m.Lift) - zero) / slope);
                lowest = Math.Max(-real.StallAngle * 0.6, (c.MinG * c.Gravity / (q * m.Lift) - zero) / slope);
                path = (lift - up.Y * c.Gravity) / Math.Max(speed, 25);
            }
            else if (liftDir.LengthSq() > 1e-8)
            {
                double max = c.MaxG * c.Gravity;
                accel.AddScaledVector(liftDir.Normalize(), Clamp(c.LiftCoefficient * m.Lift * speed * speed * cl, -max, max));
            }
            if (c.Real is null) accel.AddScaledVector(vDir, -((c.DragCoefficient * m.Drag + c.InducedDrag * cl * cl) * speed * speed));
            accel.AddScaledVector(right, -vR * c.SideForce);
        }
        accel.Add(Gust);
        double gLoad = (accel.X * up.X + (accel.Y + c.Gravity) * up.Y + accel.Z * up.Z) / c.Gravity;

        s.Velocity.AddScaledVector(accel, dt);
        s.Position.AddScaledVector(s.Velocity, dt);

        double authority = Clamp((indicated - c.MinControlSpeed) / Math.Max(1, c.FullControlSpeed - c.MinControlSpeed), c.MinControlAuthority, 1);
        double response = DampFactor(c.RateResponse, dt);
        s.PitchRate += (Clamp(controls.Pitch, -1, 1) * c.MaxPitchRate * m.Pitch * authority - s.PitchRate) * response;
        if (double.IsNaN(limit)) s.PitchRate = LimitPitchRate(s.PitchRate, aoa, c);
        // Fly by wire: the nose turns no faster than the wings can follow without breaking the G limit.
        else if (!stalled) s.PitchRate = Clamp(s.PitchRate, Math.Min(0, path + 6 * (lowest - aoa)), Math.Max(0, path + 6 * (limit - aoa)));
        s.RollRate += (Clamp(controls.Roll, -1, 1) * c.MaxRollRate * m.Roll * authority - s.RollRate) * response;

        double pitchRate = s.PitchRate + TurbulencePitch;
        // Stalled: the nose is pushed back toward the flight path.
        if (stalled) pitchRate -= Sign(aoa) * (Math.Abs(aoa) - (c.Real?.StallAngle ?? c.StallAngle) + 0.05) * c.StallPitchDown * Math.Max(moment, 0.3);
        omega.Set(pitchRate, -sideslip * c.DirectionalStability * moment, -(s.RollRate + TurbulenceRoll));
        double angle = omega.Length() * dt;
        if (angle > 1e-9) s.Orientation.Multiply(dq.SetFromAxisAngle(omega.Normalize(), angle)).Normalize();

        UpdateTelemetry(aoa, gLoad, stalled, sideslip);
        if (c.Real is null) return;
        Telemetry.Mach = mach;
        Telemetry.StallWarning = stalled || Math.Abs(aoa) > c.Real.StallAngle * 0.97 || indicated < c.StallWarningSpeed;
    }

    private void UpdateTelemetry(double aoa, double gLoad, bool stalled, double sideslip)
    {
        FlightTelemetry t = Telemetry;
        t.Speed = State.Velocity.Length();
        t.Aoa = aoa;
        t.Sideslip = sideslip;
        t.GLoad = gLoad;
        t.Stalled = stalled;
        t.StallWarning = stalled || Math.Abs(aoa) > Config.StallAngle * 0.96 || t.Speed < Config.StallWarningSpeed;
        t.Afterburner = State.Throttle >= Config.AfterburnerThreshold && Config.Real is not { HasBurner: false };
    }
}
