using System;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>Wind speed in m/s; Direction is where it blows toward (0 = north, 90 = east); Turbulence 0..1.</summary>
public sealed record WeatherSettings(double WindSpeed, double WindDirection, double Turbulence)
{
    public static readonly WeatherSettings Calm = new(0, 0, 0);
}

/// <summary>Wind and gusts (world/environment/Weather.ts): strongest low down in canyons.</summary>
public sealed class Weather
{
    private readonly IWorld world;
    private double time;

    public Weather(IWorld world, WeatherSettings settings)
    {
        this.world = world;
        Settings = settings;
    }

    public WeatherSettings Settings { get; set; }

    public Vec3 Wind
    {
        get
        {
            double a = Settings.WindDirection * Deg2Rad;
            return new Vec3(Math.Sin(a), 0, -Math.Cos(a)).MultiplyScalar(Settings.WindSpeed);
        }
    }

    public void Tick(double dt) => time += dt;

    /// <summary>0..1 at a position `agl` meters above the ground.</summary>
    public double TurbulenceAt(Vec3 p, double agl)
    {
        double low = 1 - Smoothstep(30, 250, agl);
        return Settings.Turbulence * (0.25 + 0.75 * Math.Max(world.CanyonFactor(p.X, p.Z) * low, low * 0.5));
    }

    /// <summary>Sets wind and gusts on a jet; `phase` keeps several jets from shaking in step.</summary>
    public void Apply(FlightModel model, double agl, double phase = 0)
    {
        double t = time + phase, k = TurbulenceAt(model.State.Position, agl);
        double G(double a, double b, double c) => Math.Sin(t * a + phase) * 0.6 + Math.Sin(t * b + 1.7) * 0.3 + Math.Sin(t * c + 4.1) * 0.1;
        model.Wind.Copy(Wind);
        model.Gust.Set(G(1.3, 3.7, 9.1) * 2.5, G(1.9, 5.3, 11.7) * 4, G(1.1, 4.3, 8.3) * 2.5).MultiplyScalar(k);
        model.TurbulencePitch = G(2.3, 6.1, 13.3) * 0.05 * k;
        model.TurbulenceRoll = G(2.9, 7.7, 15.1) * 0.1 * k;
    }
}

/// <summary>What sustained G does to the pilot (effects/GTolerance.ts): tunnel vision, then passing out.</summary>
public sealed class GTolerance
{
    private const double BlackoutOnset = 6.4, RedoutOnset = -2, Lag = 1.2, OutSeconds = 2.5;
    private double g = 1, outTime;

    /// <summary>0..1: how dark, or how red, the view is.</summary>
    public double Blackout { get; private set; }
    public double Redout { get; private set; }
    public bool Unconscious => outTime > 0;

    public void Reset()
    {
        g = 1;
        outTime = Blackout = Redout = 0;
    }

    public void Update(double load, double dt)
    {
        dt = Clamp(dt, 0, 0.25);
        if (!double.IsFinite(load) || dt <= 0) return;
        g += (load - g) * DampFactor(1 / Lag, dt);
        if (outTime > 0)
        {
            outTime = Math.Max(0, outTime - dt);
            Blackout = outTime > 0 ? 1 : 0.999;
        }
        else Blackout += g > BlackoutOnset ? (g - BlackoutOnset) * 0.065 * dt : -(0.35 + (BlackoutOnset - g) * 0.08) * dt;
        Redout += g < RedoutOnset ? (RedoutOnset - g) * 0.45 * dt : -(0.35 + (g - RedoutOnset) * 0.08) * dt;
        Blackout = Clamp(Blackout, 0, 1);
        Redout = Clamp(Redout, 0, 1);
        if (Blackout >= 1 && outTime == 0) outTime = OutSeconds;
    }
}
