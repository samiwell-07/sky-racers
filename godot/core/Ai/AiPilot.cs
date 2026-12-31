using System;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

/// <summary>A point to fly through, and the level direction in which to pass it.</summary>
public readonly record struct Waypoint(Vec3 At, Vec3 Direction)
{
    public static Waypoint Of(Gate g) => new(g.Center, g.Normal);
}

/// <summary>
/// A computer pilot (ai/AIPilot.ts). It flies the same jets by the same rules as the player, with stick
/// and throttle only: it follows a smooth line through the gates, banks until the wings pull where it
/// wants to go, and climbs away from ground, trees and towers ahead.
/// </summary>
public sealed class AiPilot
{
    /// <summary>Half the width of the way that has to be free, and the height kept over solid things and cables.</summary>
    private const double Reach = 11, OverThings = 8, CableMargin = 9, UnderRoom = 14;
    private const double Floor = 18, LowestAim = 25, SweepStep = 0.1, SweepEnd = 2.5, RunOut = 800, FarthestOff = 250;
    private const int SweepEvery = 4, Samples = 24;

    private readonly double skill;
    private readonly uint seed;
    private readonly HeightField ground;
    private readonly IObstacles? things;
    private readonly double[] px = new double[Samples * 2 + 3], pz = new double[Samples * 2 + 3], py = new double[Samples * 2 + 3], bands = new double[16];
    private readonly Vec3 filtered = new(), wobble = new(), wobbleTo = new(), fwd = new(), up = new(), right = new(), air = new(), flow = new(), want = new(), lift = new(), rightL = new(), upL = new();
    private Func<double> rand;
    private Waypoint? current, previous;
    private int count, sweepIn;
    private bool started;
    private double wobbleIn, turnRate, lastHeading = double.NaN, cap, floorPull, sweepDeficit, sweepLow;
    private (double X, double Y, double Z) look;
    private double bendSpeed = double.PositiveInfinity;
    private int bendIn;

    /// <param name="skill">0 to 1: how hard it pulls, how fast it reacts, how straight it flies.</param>
    public AiPilot(double skill, uint seed, HeightField ground, IObstacles? things)
    {
        this.skill = Clamp(skill, 0, 1);
        (this.seed, this.ground, this.things) = (seed, ground, things);
        rand = Rng.Mulberry32(seed);
    }

    /// <summary>Speed in m/s it tries to hold.</summary>
    public double TargetSpeed { get; set; } = 200;

    public void Reset()
    {
        rand = Rng.Mulberry32(seed);
        filtered.Set(0, 0, 0);
        wobble.Set(0, 0, 0);
        wobbleTo.Set(0, 0, 0);
        (current, previous, started, sweepIn, wobbleIn, turnRate, lastHeading) = (null, null, false, 0, 0, 0, double.NaN);
    }

    private static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));
    private double Skilled(double low, double high) => low + (high - low) * skill;

    /// <summary>Adds a smooth curve from one gate to the next to the line; heights ease between them.</summary>
    private void Append(in Waypoint a, in Waypoint b)
    {
        double len = Hypot(b.At.X - a.At.X, b.At.Z - a.At.Z);
        for (int i = count == 0 ? 0 : 1; i <= Samples; i++)
        {
            double t = i / (double)Samples, t2 = t * t, t3 = t2 * t, h00 = 2 * t3 - 3 * t2 + 1, h10 = (t3 - 2 * t2 + t) * len, h01 = -2 * t3 + 3 * t2, h11 = (t3 - t2) * len;
            px[count] = h00 * a.At.X + h10 * a.Direction.X + h01 * b.At.X + h11 * b.Direction.X;
            pz[count] = h00 * a.At.Z + h10 * a.Direction.Z + h01 * b.At.Z + h11 * b.Direction.Z;
            py[count++] = h00 * a.At.Y + h01 * b.At.Y;
        }
    }

    private int nearSegment;
    private double nearShare, nearOff;

    private void FindNearest(double x, double z)
    {
        nearOff = double.PositiveInfinity;
        for (int i = 0; i < count - 1; i++)
        {
            double sx = px[i + 1] - px[i], sz = pz[i + 1] - pz[i], l2 = sx * sx + sz * sz, u = l2 > 1e-9 ? Clamp(((x - px[i]) * sx + (z - pz[i]) * sz) / l2, 0, 1) : 0, d = Hypot(px[i] + sx * u - x, pz[i] + sz * u - z);
            if (d < nearOff) (nearOff, nearSegment, nearShare) = (d, i, u);
        }
    }

    /// <summary>How fast the bends ahead can be flown, seen from here: there is still time to brake for those farther away.</summary>
    private double BendSpeed(double push)
    {
        const double brakes = 7;
        double best = double.PositiveInfinity, way = 0;
        for (int i = nearSegment + 1; i < count - 1 && way < 2400; i++)
        {
            double ax = px[i] - px[i - 1], az = pz[i] - pz[i - 1], bx = px[i + 1] - px[i], bz = pz[i + 1] - pz[i], la = Hypot(ax, az), lb = Hypot(bx, bz);
            way += la;
            double bend = Math.Abs(Math.Atan2(ax * bz - az * bx, ax * bx + az * bz)) / Math.Max(1, (la + lb) / 2);
            if (bend > 1e-6) best = Math.Min(best, Math.Sqrt(push / bend + 2 * brakes * Math.Max(0, way - 120)));
        }
        return best;
    }

    /// <summary>The place on the line this far ahead of the jet; false if the jet is too far off the line.</summary>
    private bool LookAhead(double far)
    {
        if (count < 2 || nearOff > FarthestOff) return false;
        int i = nearSegment;
        double x = px[i] + (px[i + 1] - px[i]) * nearShare, z = pz[i] + (pz[i + 1] - pz[i]) * nearShare, y = py[i] + (py[i + 1] - py[i]) * nearShare;
        for (; i < count - 1; i++)
        {
            double seg = Hypot(px[i + 1] - x, pz[i + 1] - z);
            if (seg >= far)
            {
                double f = seg > 1e-9 ? far / seg : 0;
                look = (x + (px[i + 1] - x) * f, y + (py[i + 1] - y) * f, z + (pz[i + 1] - z) * f);
                return true;
            }
            far -= seg;
            (x, y, z) = (px[i + 1], py[i + 1], pz[i + 1]);
        }
        look = (x, y, z);
        return true;
    }

    /// <param name="jet">The jet it flies.</param>
    /// <param name="gate">Where to go now.</param>
    /// <param name="next">And after that, if known.</param>
    public FlightControls Fly(Aircraft jet, Waypoint gate, Waypoint? next, double dt)
    {
        FlightModel model = jet.Flight;
        FlightState s = model.State;
        FlightConfig c = model.Config;
        FlightModifiers m = model.Modifiers;
        Airframe real = c.Real ?? throw new InvalidOperationException("computer pilots fly real aircraft only");
        Vec3 pos = s.Position;
        double g = c.Gravity;
        double FloorAt(double x, double z)
        {
            double h = ground.GetSurfaceHeight(x, z);
            // Solid things count as raised ground, a little less because less room is needed over them.
            return things is null ? h : Math.Max(h, things.ObstacleTop(x, z, Reach) + OverThings - Floor);
        }
        air.Copy(s.Velocity).Sub(model.Wind);
        double speed = Math.Max(air.Length(), 1);
        flow.Copy(air).DivideScalar(speed);
        fwd.Set(0, 0, -1).ApplyQuaternion(s.Orientation);
        up.Set(0, 1, 0).ApplyQuaternion(s.Orientation);
        right.Set(1, 0, 0).ApplyQuaternion(s.Orientation);

        // Behind the gate already, although the race has not noticed yet: on to the next one.
        Waypoint goal = next is { } n && (pos.X - gate.At.X) * gate.Direction.X + (pos.Z - gate.At.Z) * gate.Direction.Z > 0 ? n : gate;
        if (current is not { } known || Hypot(known.At.X - gate.At.X, known.At.Z - gate.At.Z) > 1)
        {
            // At the start and after a crash, the line begins right here.
            Vec3 level0 = new Vec3(fwd.X, 0, fwd.Z);
            previous = current ?? (level0.LengthSq() > 0.01 ? new Waypoint(pos.Clone(), level0.Normalize()) : null);
            current = gate;
        }
        count = 0;
        Waypoint? last = null;
        if (goal != gate)
        {
            Append(gate, goal);
            last = goal;
        }
        else if (previous is { } old)
        {
            Append(old, gate);
            last = gate;
            if (next is { } then)
            {
                Append(gate, then);
                last = then;
            }
        }
        if (last is { } end)
        {
            (px[count], pz[count], py[count]) = (end.At.X + end.Direction.X * RunOut, end.At.Z + end.Direction.Z * RunOut, end.At.Y);
            count++;
            FindNearest(pos.X, pos.Z);
        }

        // Nobody flies perfectly: the aim drifts slowly, more for weak pilots.
        wobbleIn -= dt;
        if (wobbleIn <= 0)
        {
            double size = (1 - skill) * 7;
            wobbleTo.Set((rand() * 2 - 1) * size, (rand() * 2 - 1) * size * 0.6, 0);
            wobbleIn = 0.8 + rand() * 1.2;
        }
        wobble.Lerp(wobbleTo, 1 - Math.Exp(-1.5 * dt));
        double sideX = -goal.Direction.Z, sideZ = goal.Direction.X, far = Hypot(goal.At.X - pos.X, goal.At.Y - pos.Y, goal.At.Z - pos.Z), fade = Clamp(far / 150, 0.3, 1);
        double aimX = goal.At.X + sideX * wobble.X * fade, aimZ = goal.At.Z + sideZ * wobble.X * fade, aimY = goal.At.Y + wobble.Y * fade;

        // Sideways: arrive at the gate flying along its direction, or follow the line.
        double level = Math.Max(Hypot(s.Velocity.X, s.Velocity.Z), 1), hx = s.Velocity.X / level, hz = s.Velocity.Z / level, heading = Math.Atan2(hx, -hz);
        double sight = Math.Atan2(aimX - pos.X, -(aimZ - pos.Z)), range = Math.Max(Hypot(aimX - pos.X, aimZ - pos.Z), level * 0.5), off = Wrap(sight - heading), arrive = Clamp(Wrap(sight - Math.Atan2(goal.Direction.X, -goal.Direction.Z)), -1.2, 1.2);
        double most = Math.Min(Skilled(4, 8), c.MaxG * 0.9) * g, aSide = Math.Abs(off) > Math.PI / 2 ? Math.Sign(off) * most : Clamp(level * level / range * (3.5 * off + 0.5 * arrive), -most, most);
        if (--bendIn <= 0) (bendIn, bendSpeed) = (6, last is null || nearOff > FarthestOff ? double.PositiveInfinity : BendSpeed(most * 0.7));
        double lookX = aimX, lookZ = aimZ, lead = level * Skilled(1.2, 0.9);
        bool onLine = LookAhead(lead);
        double lineY = look.Y;
        if (onLine)
        {
            (lookX, lookZ) = (look.X + sideX * wobble.X, look.Z + sideZ * wobble.X);
            double lx = lookX - pos.X, lz = lookZ - pos.Z, ld = Math.Max(Hypot(lx, lz), 1), cos = (lx * hx + lz * hz) / ld, sin = (lx * -hz + lz * hx) / ld;
            aSide = cos < 0 ? (sin < 0 ? -1 : 1) * most : Clamp(2 * level * level * sin / ld, -most, most);
        }

        // Up and down: arrive level at the gate's height, or follow the line's height.
        double path = Math.Atan2(s.Velocity.Y, level), rise = Math.Atan2(aimY - pos.Y, range);
        double aUp = Clamp(level * level / range * (3.5 * (rise - path) + 0.5 * rise), -0.7 * g, 2 * g);
        if (onLine)
        {
            double ld = Math.Max(Hypot(lookX - pos.X, lookZ - pos.Z), 1) * 1.5, lookY = Math.Max(lineY + wobble.Y, FloorAt(lookX, lookZ) + LowestAim);
            aUp = Clamp(2 * level * level * Math.Sin(Math.Atan2(lookY - pos.Y, ld) - path) / ld, -1.5 * g, 2 * g);
        }
        want.Set(-hz * aSide, aUp, hx * aSide);

        // Look ahead along the way it will really take, not straight ahead: in a bend that would hit the walls.
        double above = pos.Y - FloorAt(pos.X, pos.Z), lowest = above, deficit = Floor - above, tx = lookX - pos.X, tz = lookZ - pos.Z, tl = Math.Max(Hypot(tx, tz), 1);
        (double X, double Z) Predict(double t)
        {
            double blend = Math.Min(1, t / 1.2), dx = hx * (1 - blend) + tx / tl * blend, dz = hz * (1 - blend) + tz / tl * blend, dl = Math.Max(Hypot(dx, dz), 1e-6), reach = Math.Min(level * t, tl);
            double x = pos.X + dx / dl * reach, z = pos.Z + dz / dl * reach;
            return onLine && LookAhead(level * t) ? (x * (1 - blend) + look.X * blend, z * (1 - blend) + look.Z * blend) : (x, z);
        }
        void Check(double x, double z, double t, double floor)
        {
            double height = pos.Y + s.Velocity.Y * t - floor;
            lowest = Math.Min(lowest, height);
            // What is farther away can still be cleared by a gentle climb later.
            deficit = Math.Max(deficit, Floor - 0.25 * g * t * t - height);
        }
        for (double t = 0.75; t < 2.3; t += 0.75)
        {
            var (x, z) = Predict(t);
            Check(x, z, t, ground.GetSurfaceHeight(x, z));
        }
        if (things is not null && --sweepIn <= 0)
        {
            sweepIn = SweepEvery;
            (cap, floorPull, sweepDeficit, sweepLow) = (double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity);
            for (double t = SweepStep; t <= SweepEnd + 1e-9; t += SweepStep)
            {
                var (x, z) = Predict(t);
                double y = pos.Y + s.Velocity.Y * t, floor = FloorAt(x, z);
                sweepLow = Math.Min(sweepLow, y - floor);
                sweepDeficit = Math.Max(sweepDeficit, Floor - 0.25 * g * t * t - (y - floor));
                int found = things.HazardBands(x, z, Reach, bands);
                for (int k = 0; k < found; k++)
                {
                    double bottom = bands[k * 2] - CableMargin, top = bands[k * 2 + 1] + CableMargin;
                    if (y <= bottom || y >= top) continue;
                    if (bottom - floor >= UnderRoom && y < top - CableMargin) cap = Math.Min(cap, 2 * (bottom - y) / (t * t));
                    else floorPull = Math.Max(floorPull, 2 * (top - y) / (t * t));
                }
            }
        }
        if (!double.IsNaN(lastHeading)) turnRate += (Wrap(heading - lastHeading) / Math.Max(dt, 1e-6) - turnRate) * (1 - Math.Exp(-dt / 0.15));
        lastHeading = heading;
        foreach (double t in stackalloc[] { 0.5, 1, 1.5 })
        {
            double turn = Clamp(turnRate * t, -1.2, 1.2), mid = heading + turn / 2, chord = level * t * (Math.Abs(turn) > 1e-4 ? Math.Sin(turn / 2) / (turn / 2) : 1), x = pos.X + Math.Sin(mid) * chord, z = pos.Z - Math.Cos(mid) * chord;
            Check(x, z, t, FloorAt(x, z));
        }
        if (things is not null)
        {
            lowest = Math.Min(lowest, sweepLow);
            deficit = Math.Max(deficit, sweepDeficit);
            if (floorPull > double.NegativeInfinity) want.Y = Math.Max(want.Y, Math.Min(floorPull, 4 * g));
            else if (cap < double.PositiveInfinity) want.Y = Math.Min(want.Y, Math.Max(cap, -1.5 * g));
        }
        if (deficit > 0) want.Y = Math.Max(want.Y, 0) + Clamp(deficit * 0.8, 0, 4 * g);
        bool danger = lowest < 6 || above < 8;

        if (!started) filtered.Copy(want);
        started = true;
        filtered.Lerp(want, 1 - Math.Exp(-dt / Skilled(0.22, 0.04)));

        // What the wings have to do: all of it, less what thrust, body and gusts already do.
        Air sky = Air.At(pos.Y);
        double mach = speed / sky.SoundSpeed;
        lift.Copy(filtered);
        lift.Y += g;
        lift.AddScaledVector(fwd, -real.Thrust(s.Throttle, c.AfterburnerThreshold, sky, mach) / real.Mass * m.Thrust).AddScaledVector(right, air.Dot(right) * c.SideForce).Sub(model.Gust);
        lift.AddScaledVector(flow, -lift.Dot(flow));
        rightL.CrossVectors(fwd, new Vec3(0, 1, 0));
        if (rightL.LengthSq() < 1e-6) rightL.Copy(right);
        rightL.Normalize();
        upL.CrossVectors(rightL, fwd).Normalize();
        double lr = lift.Dot(rightL), lu = lift.Dot(upL), bankTo, sign = 1;
        if (lu >= 0 || Math.Abs(lr) > -lu * 2) bankTo = Math.Atan2(lr, lu);
        else (bankTo, sign) = (Math.Atan2(-lr, -lu), -1);
        double maxBank = Skilled(1.45, 2.1), pull = Hypot(lr, lu) * sign, bank = Math.Atan2(up.Dot(rightL), up.Dot(upL));
        bankTo = Clamp(bankTo, -maxBank, maxBank);
        if (danger) (bankTo, pull) = (0, 3.5 * g);
        double bankOff = Math.Abs(bank) < 2.2 ? bankTo - bank : Wrap(bankTo - bank), roll = (bankOff * Skilled(3, 5) - s.RollRate * 0.15) / c.MaxRollRate;

        // Pull only as far as the wings already point the right way.
        double q = 0.5 * sky.Density * speed * speed * real.WingArea / real.Mass * m.Lift, aoa = Math.Atan2(-air.Dot(up), air.Dot(fwd)), useful = pull >= 0 ? Math.Max(pull * Math.Cos(bankOff), -g) : pull, cosBank = Math.Cos(bank);
        if (!danger && pull > 0 && cosBank > 0.1) useful = Math.Min(useful, (lu + 2 * g) / cosBank);
        useful = Clamp(useful, c.MinG * g, c.MaxG * g);
        double slope = real.LiftSlope / (1 + 0.55 * Math.Max(0, mach - 1)), zero = Airframe.Camber + 0.35 * m.Flaps, steepest = real.StallAngle * Skilled(0.7, 0.88), aoaTo = Clamp((useful / q - zero) / slope, -0.12, steepest);
        if (danger) aoaTo = Math.Max(aoaTo, Math.Min(steepest, (c.MaxG * g / q - zero) / slope));
        double now = Clamp(q * real.Lift(aoa, mach, m.Flaps), c.MinG * g, c.MaxG * g), pitch = ((now - g * up.Y) / speed + (aoaTo - aoa) * 6) / c.MaxPitchRate;
        if (danger && Math.Abs(bank) > Math.PI / 2) pitch = Math.Min(pitch, 0);
        double hold = Math.Min(TargetSpeed, Math.Max(bendSpeed, 135)), lever = Clamp(0.65 + (hold - speed) * 0.04, 0, 1);
        jet.Airbrake = speed > hold + (jet.Airbrake ? 3 : 14);
        return new FlightControls { Pitch = Clamp(pitch, -1, 1), Roll = Clamp(roll, -1, 1), Throttle = Clamp((lever - s.Throttle) * 6, -1, 1) };
    }
}
