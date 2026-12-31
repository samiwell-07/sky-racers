using System;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

public enum ObstacleKind { None, Tree, Rock, Building, PowerLine, Arch }

public enum CrashReason { None, Ground, Water, Damage, HardLanding, Rock, Building, PowerLine, Arch }

/// <summary>Solid things standing on the ground.</summary>
public interface IObstacles
{
    /// <summary>The first obstacle any of the points is inside.</summary>
    ObstacleKind Collide(Vec3[] points);
    /// <summary>Highest obstacle top near (x, z), or -Infinity: a quick, cautious answer for the AI pilots.</summary>
    double ObstacleTop(double x, double z, double radius);
    /// <summary>Writes [bottom, top] of each cable, arch or bridge deck near (x, z); returns how many.</summary>
    int HazardBands(double x, double z, double radius, double[] result);
}

public struct CollisionResult
{
    public CrashReason Crash;
    /// <summary>Only wing or tail tips touched the ground; ScrapeDepth is how deep.</summary>
    public bool Scrape;
    public double ScrapeDepth;
    public bool Tree;
}

/// <summary>Finds crashes, scrapes and obstacle hits (systems/CollisionSystem.ts).</summary>
public sealed class CollisionSystem
{
    private readonly Vec3 probe = new();

    public CollisionSystem(HeightField ground, IObstacles? obstacles = null)
    {
        Ground = ground;
        Obstacles = obstacles;
    }

    public HeightField Ground { get; }
    public IObstacles? Obstacles { get; }

    public CollisionResult Check(Vec3[] points)
    {
        var r = new CollisionResult();
        for (int i = 0; i < points.Length; i++)
        {
            Vec3 p = points[i];
            double surface = Ground.GetSurfaceHeight(p.X, p.Z), depth = surface - p.Y;
            if (depth < 0) continue;
            if (Aircraft.IsExtremity(i))
            {
                r.Scrape = true;
                r.ScrapeDepth = Math.Max(r.ScrapeDepth, depth);
                continue;
            }
            r.Crash = surface > Ground.GetHeightAt(p.X, p.Z) + 0.01 ? CrashReason.Water : CrashReason.Ground;
            return r;
        }
        switch (Obstacles?.Collide(points) ?? ObstacleKind.None)
        {
            case ObstacleKind.Tree: r.Tree = true; break;
            case ObstacleKind.Rock: r.Crash = CrashReason.Rock; break;
            case ObstacleKind.Building: r.Crash = CrashReason.Building; break;
            case ObstacleKind.PowerLine: r.Crash = CrashReason.PowerLine; break;
            case ObstacleKind.Arch: r.Crash = CrashReason.Arch; break;
        }
        return r;
    }

    /// <summary>Height above the ground or water straight below.</summary>
    public double AltitudeAboveGround(Vec3 p) => p.Y - Ground.GetSurfaceHeight(p.X, p.Z);

    /// <summary>True if flying straight on would hit the ground within `seconds` (PULL UP warning).</summary>
    public bool TerrainAhead(Vec3 position, Vec3 velocity, double seconds, double margin = 3)
    {
        for (int i = 1; i <= 8; i++)
        {
            probe.Copy(position).AddScaledVector(velocity, seconds * i / 8);
            if (probe.Y < Ground.GetSurfaceHeight(probe.X, probe.Z) + margin) return true;
        }
        return false;
    }
}

public enum ImpactKind { None, Crash, Damage }

public readonly record struct Impact(ImpactKind Kind, CrashReason Reason = CrashReason.None, bool Tree = false, bool Destroyed = false);

/// <summary>Turns collisions into crashes and damage, with the same rules for every pilot.</summary>
public sealed class ImpactTracker
{
    public const double RespawnDelay = SpawnConfig.RespawnDelay, TreeDamage = 0.3, ScrapeDamage = 0.35;
    private const double DamageCooldown = 0.6, ScrapePushUp = 0.4, ScrapeClimb = 3;
    private double cooldown;

    public void Tick(double dt) => cooldown = Math.Max(0, cooldown - dt);
    public void Reset() => cooldown = 0;

    public Impact Apply(in CollisionResult c, Aircraft jet)
    {
        if (c.Crash != CrashReason.None) return new Impact(ImpactKind.Crash, c.Crash);
        if (!(c.Scrape || c.Tree) || cooldown > 0) return default;
        cooldown = DamageCooldown;
        FlightState s = jet.Flight.State;
        if (c.Scrape)
        {
            s.Position.Y += c.ScrapeDepth + ScrapePushUp;
            s.Velocity.Y = Math.Max(s.Velocity.Y, ScrapeClimb);
        }
        bool destroyed = jet.Damage.Apply(c.Tree ? TreeDamage : ScrapeDamage);
        return new Impact(ImpactKind.Damage, CrashReason.None, c.Tree, destroyed);
    }
}

public enum GroundEvent { None, Rolling, Touchdown, HardLanding }

/// <summary>
/// Wheels on the runway (systems/GroundHandling.ts): with the gear down the jet can sit, taxi, take
/// off and land. Roll steers the nose wheel; zero throttle brakes.
/// </summary>
public sealed class GroundHandling
{
    private readonly RunwayRect runway;
    private double? yaw;
    private Aircraft? flyingFor;
    private double flyingSpeed;

    public GroundHandling(RunwayRect runway) => this.runway = runway;

    public bool Grounded { get; private set; }

    /// <param name="onGround">Start on the wheels.</param>
    /// <param name="heading">Heading to hold when starting on the ground.</param>
    public void Reset(bool onGround, double? heading = null)
    {
        Grounded = onGround;
        yaw = onGround ? heading : null;
    }

    public bool IsOverRunway(Vec3 p) => ClassicTerrain.DistanceToRunway(p.X, p.Z, runway, 5) == 0;

    /// <summary>
    /// Low over the runway the flight computer stops the nose before the tail would touch: a key on a
    /// keyboard is always a full pull, and a tail strike right after liftoff would end every flight.
    /// </summary>
    private void GuardTail(Aircraft jet)
    {
        FlightState s = jet.Flight.State;
        double above = s.Position.Y - jet.GearHeight - runway.Height;
        if (jet.Flight.Config.Real is null || above > 25 || !IsOverRunway(s.Position)) return;
        var (pitch, heading, bank) = s.Orientation.ToEulerYXZ();
        double max = TailRoom.MaxPitch(jet, Math.Max(0, above));
        if (pitch <= max || Math.Abs(bank) > 1) return;
        s.Orientation.SetFromEulerYXZ(max, heading, bank);
        s.PitchRate = Math.Min(s.PitchRate, 0);
    }

    /// <summary>Call after each physics step.</summary>
    public GroundEvent Update(Aircraft jet, double dt)
    {
        FlightState s = jet.Flight.State;
        GuardTail(jet);
        if (jet.GearDeploy <= 0.98 || !IsOverRunway(s.Position) || s.Position.Y - jet.GearHeight > runway.Height + 0.05)
        {
            Reset(false);
            return GroundEvent.None;
        }
        GroundEvent result = Grounded ? GroundEvent.Rolling : s.Velocity.Y < -7 ? GroundEvent.HardLanding : GroundEvent.Touchdown;
        Grounded = true;
        s.Position.Y = runway.Height + jet.GearHeight;
        if (s.Velocity.Y < 0) s.Velocity.Y = 0;

        var (pitch, currentYaw, bank) = s.Orientation.ToEulerYXZ();
        double heading = yaw ?? currentYaw;
        double speed = Hypot(s.Velocity.X, s.Velocity.Z);
        if (speed > 1) heading -= jet.Controls.Roll * 0.35 * Math.Min(1, speed / 25) * dt;
        yaw = heading;
        bank -= bank * DampFactor(10, dt);
        // The nose wheel keeps the jet level until it is fast enough to lift off.
        pitch = speed < 40 ? 0 : Math.Max(0, pitch);
        if (jet.Flight.Config.Real is not null)
        {
            if (flyingFor != jet) (flyingFor, flyingSpeed) = (jet, TailRoom.FlyingSpeed(jet));
            pitch = Math.Min(pitch, TailRoom.MaxPitch(jet, 0));
            // Lifted too early, the nose only adds drag and makes the run longer: until then it stays down, or comes down after a landing.
            if (speed < flyingSpeed * 0.96)
            {
                pitch -= pitch * DampFactor(2, dt);
                s.PitchRate = Math.Min(0, s.PitchRate);
            }
        }
        s.Orientation.SetFromEulerYXZ(pitch, heading, bank);
        s.RollRate = 0;
        if (speed < 40 || (pitch <= 0 && s.PitchRate < 0)) s.PitchRate = 0;

        // Tyres don't slide sideways: the velocity stays lined up with the nose.
        double fx = -Math.Sin(heading), fz = -Math.Cos(heading);
        double along = Math.Max(0, s.Velocity.X * fx + s.Velocity.Z * fz - (s.Throttle < 0.02 ? 6 : 0.4) * dt);
        s.Velocity.X = fx * along;
        s.Velocity.Z = fz * along;
        jet.Flight.Telemetry.GLoad = 1;
        jet.Flight.Telemetry.Aoa = 0;
        return result;
    }
}
