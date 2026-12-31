using System;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>The air at some height, after the International Standard Atmosphere (up to 32 km).</summary>
public readonly record struct Air(double Density, double SoundSpeed, double Pressure, double Temperature)
{
    public const double SeaDensity = 1.225, SeaPressure = 101325, SeaTemperature = 288.15;

    public static Air At(double height)
    {
        double h = Clamp(height, -500, 32000), t, p;
        if (h < 11000)
        {
            t = SeaTemperature - 0.0065 * h;
            p = SeaPressure * Math.Pow(t / SeaTemperature, 5.25588);
        }
        else if (h < 20000)
        {
            t = 216.65;
            p = 22632.1 * Math.Exp(-(h - 11000) / 6341.62);
        }
        else
        {
            t = 216.65 + 0.001 * (h - 20000);
            p = 5474.89 * Math.Pow(t / 216.65, -34.1632);
        }
        return new Air(p / (287.053 * t), Math.Sqrt(1.4 * 287.053 * t), p, t);
    }
}

/// <summary>
/// A real aircraft from its published figures, in SI units. What cannot be looked up (how the drag
/// rises near the speed of sound, how much thrust is lost in the air intakes) is worked out so that
/// the aircraft reaches exactly its published top speeds and climb rate.
/// </summary>
public sealed class Airframe
{
    /// <summary>Weight in the air: empty, half the internal fuel, and a light load.</summary>
    public required double Mass { get; init; }
    public required double WingArea { get; init; }
    public required double Span { get; init; }
    /// <summary>Of all engines together, standing still at sea level: without and with afterburner.</summary>
    public required double DryThrust { get; init; }
    public required double WetThrust { get; init; }
    /// <summary>Top speed at sea level (Mach).</summary>
    public required double LowMach { get; init; }
    /// <summary>Top speed high up (Mach), and the height it is reached at.</summary>
    public required double HighMach { get; init; }
    public double HighAltitude { get; init; } = 12000;
    /// <summary>Best climb at sea level in m/s; 0 when nothing reliable is published.</summary>
    public double ClimbRate { get; init; }
    public double Ceiling { get; init; } = 15000;
    /// <summary>Largest lift coefficient, and the angle of attack where it is reached.</summary>
    public double MaxLift { get; init; } = 1.6;
    public double StallAngle { get; init; } = 0.44;
    /// <summary>Drag of the clean aircraft at low speed.</summary>
    public double CleanDrag { get; init; } = 0.02;
    /// <summary>How well the wing makes lift without drag, 1 = perfect.</summary>
    public double Efficiency { get; init; } = 0.75;
    /// <summary>The engine loses thrust when the air entering it gets hotter than this (relative to sea level).</summary>
    public double ThrottleRatio { get; init; } = 1.07;
    /// <summary>Share of the thrust left once the engines are built in; only used when ClimbRate is 0.</summary>
    public double Installed { get; init; } = 1;
    public bool HasBurner => WetThrust > DryThrust * 1.01;
    /// <summary>Big fans push well standing still, but lose thrust quickly with speed.</summary>
    public bool HighBypass { get; init; }

    private double installed = 1, ram = 1, lowWave, highWave, clean;
    private bool ready;

    public const double Idle = 0.04, Camber = 0.05;
    public double LiftSlope => (MaxLift - Camber) / StallAngle;
    private double Induced => 1 / (Math.PI * Span * Span / WingArea * Efficiency);
    /// <summary>Share of the engines' thrust that is left once they are built in.</summary>
    public double InstalledShare
    {
        get
        {
            Fit();
            return installed;
        }
    }

    /// <summary>Thrust compared with standing still at sea level.</summary>
    private double Lapse(in Air air, double mach)
    {
        // Intakes that adjust themselves feed the engine better the faster it goes; how much is fitted.
        double intake = 1 + (ram - 1) * Smoothstep(LowMach, Lerp(LowMach, HighMach, 0.5), mach);
        double heat = air.Temperature / Air.SeaTemperature * (1 + 0.2 * mach * mach), pressure = air.Pressure / Air.SeaPressure * Math.Pow(1 + 0.2 * mach * mach, 3.5);
        if (HighBypass) return pressure * Math.Max(0.12, 1 - 0.62 * Math.Sqrt(mach));
        return intake * pressure * Math.Exp(-3.54 * Math.Max(0, heat - ThrottleRatio));
    }

    /// <summary>Thrust in newtons; the last 15% of the lever is the afterburner.</summary>
    public double Thrust(double lever, double burnerFrom, in Air air, double mach)
    {
        Fit();
        if (!HasBurner) return DryThrust * (Idle + (1 - Idle) * lever) * Lapse(air, mach) * installed;
        double dry = DryThrust * (Idle + (1 - Idle) * Math.Min(1, lever / burnerFrom)), wet = Clamp((lever - burnerFrom) / (1 - burnerFrom), 0, 1);
        return (dry + (WetThrust - DryThrust) * wet) * Lapse(air, mach) * installed;
    }

    /// <summary>Drag coefficient without lift. It jumps near the speed of sound and falls again beyond it.</summary>
    public double ZeroLiftDrag(double mach)
    {
        Fit();
        double rise = LowMach < 0.9 ? LowMach + 0.02 : 0.86, full = LowMach < 0.9 ? 1.06 : Math.Min(1.06, LowMach), flat = Math.Max(full, LowMach);
        if (mach <= rise) return clean;
        if (mach < full) return clean + (lowWave - clean) * Smoothstep(rise, full, mach);
        // Level up to one published top speed, then down to the other, and a wall beyond it.
        double t = Math.Max(0, mach - flat) / Math.Max(0.05, HighMach - flat), wave = lowWave + (highWave - lowWave) * (1 - Math.Pow(1 - Math.Min(t, 1), 4));
        return Math.Max(clean, wave) * (1 + 6 * Math.Max(0, mach - HighMach) * Math.Max(0, mach - HighMach) * 4);
    }

    /// <summary>Drag coefficient that comes with this much lift.</summary>
    public double LiftDrag(double cl, double mach) => Induced * cl * cl * (1 + 0.9 * Math.Max(0, mach - 1));

    /// <summary>Lift for an angle of attack: straight up to the stall, then falling. Flaps (0..1) add some.</summary>
    public double Lift(double aoa, double mach, double flaps)
    {
        double slope = LiftSlope / (1 + 0.55 * Math.Max(0, mach - 1)), extra = 0.35 * flaps, over = Math.Abs(aoa) - StallAngle;
        double cl = Clamp(Camber + extra + slope * aoa, -MaxLift, MaxLift + extra);
        return over <= 0 ? cl : cl * Clamp(1 - over * 2.2, 0.4, 1);
    }

    /// <summary>Spare power as climb speed (m/s) in level flight at full afterburner.</summary>
    public double SpareClimb(double height, double mach)
    {
        Air air = Air.At(height);
        double v = mach * air.SoundSpeed, q = 0.5 * air.Density * v * v * WingArea, weight = Mass * 9.81, cl = weight / q;
        return v * (Thrust(1, 0.85, air, mach) - (ZeroLiftDrag(mach) + LiftDrag(cl, mach)) * q) / weight;
    }

    /// <summary>Lowest speed that still carries the aircraft at sea level, with flaps.</summary>
    public double StallSpeed => Math.Sqrt(Mass * 9.81 / (0.5 * Air.SeaDensity * WingArea * (MaxLift + 0.35)));

    /// <summary>The slowest speed for the full G limit at sea level: where it turns quickest.</summary>
    public double CornerSpeed(double maxG) => Math.Sqrt(maxG * Mass * 9.81 / (0.5 * Air.SeaDensity * WingArea * MaxLift));

    private double BestClimb()
    {
        double best = 0;
        for (double m = 0.25; m < Math.Min(1.0, LowMach); m += 0.01) best = Math.Max(best, SpareClimb(0, m));
        return best;
    }

    /// <summary>The drag at which thrust and drag are equal at this speed and height.</summary>
    private double Balanced(double height, double mach)
    {
        Air air = Air.At(height);
        double v = mach * air.SoundSpeed, q = 0.5 * air.Density * v * v * WingArea, cl = Mass * 9.81 / q;
        return WetThrust * Lapse(air, mach) * installed / q - LiftDrag(cl, mach);
    }

    private void Fit()
    {
        if (ready) return;
        ready = true;
        void Drag()
        {
            double low = Balanced(0, LowMach);
            // Too slow for the speed of sound: the published top speed tells the ordinary drag instead.
            clean = LowMach < 0.9 ? low : CleanDrag;
            lowWave = LowMach < 0.9 ? low * 3 : Math.Max(low, CleanDrag);
            ram = 1;
            if (HighMach < 1)
            {
                highWave = lowWave;
                return;
            }
            // Beyond the speed of sound no body has less drag than this.
            double least = clean * 1.35, found = Balanced(HighAltitude, HighMach);
            highWave = Math.Max(found, least);
            if (found >= least) return;
            Air thin = Air.At(HighAltitude);
            double v = HighMach * thin.SoundSpeed, q = 0.5 * thin.Density * v * v * WingArea;
            ram = 1 + (least - found) * q / (WetThrust * Lapse(thin, HighMach) * installed);
        }
        installed = ClimbRate > 0 ? 1 : Installed;
        Drag();
        if (ClimbRate <= 0) return;
        double lo = 0.35, hi = 1.6;
        for (int i = 0; i < 40; i++)
        {
            installed = (lo + hi) / 2;
            Drag();
            if (BestClimb() < ClimbRate) lo = installed;
            else hi = installed;
        }
    }
}
