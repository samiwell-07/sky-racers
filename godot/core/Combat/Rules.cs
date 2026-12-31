using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyRacers.Core;

/// <summary>The gun (combat/types.ts).</summary>
public static class GunRules
{
    /// <summary>Rounds per second.</summary>
    public const double Rate = 25;
    /// <summary>Added to the jet's own speed (m/s).</summary>
    public const double MuzzleSpeed = 1050;
    public const double Range = 1600;
    /// <summary>Health per hit; an intact jet has 1.</summary>
    public const double Damage = 0.05;
    public const double HeatPerShot = 0.014, CoolRate = 0.22;
    /// <summary>An overheated gun is silent until it has cooled down to this.</summary>
    public const double Recovered = 0.35;
    /// <summary>Half the cone the rounds spread into (radians).</summary>
    public const double Spread = 0.003;
    /// <summary>About half a wingspan (m).</summary>
    public const double HitRadius = 7;
}

public static class MissileRules
{
    public const int Count = 4;
    /// <summary>Half of the seeker's field of view.</summary>
    public const double SeekerAngle = 28 * MathUtil.Deg2Rad;
    /// <summary>In flight the seeker turns further than it can look before the launch.</summary>
    public const double TrackAngle = SeekerAngle * 1.6;
    /// <summary>Half of the square around the nose the target has to stay in for a lock.</summary>
    public const double LockAngle = 10 * MathUtil.Deg2Rad;
    public const double LockTime = 1.2, LockRange = 4500;
    /// <summary>A target with its afterburner on is hotter and locks faster.</summary>
    public const double HotLock = 1.5;
    /// <summary>The fuse is armed after this way (m).</summary>
    public const double MinRange = 250;
    public const double BoostSpeed = 480, BurnTime = 5, MaxLife = 16, MaxG = 30, NavGain = 4;
    public const double FuseRadius = 16, Damage = 0.85, Reload = 1, EjectSpeed = 25;
    /// <summary>Drag after the motor has burnt out (1/m).</summary>
    public const double Drag = 6e-5;
}

public static class FlareRules
{
    public const int Count = 30, Salvo = 2;
    public const double Cooldown = 0.4, Life = 4, DecoyChance = 0.75;
    /// <summary>A jet with its afterburner on outshines its flares.</summary>
    public const double HotFactor = 0.6;
    /// <summary>Flares lose the jet's speed within a second or two, then fall (1/m).</summary>
    public const double Drag = 0.012;
}

/// <summary>Everyone against everyone, 2 to 4 pilots, only online.</summary>
public static class DogfightRules
{
    public const int MinPlayers = 2, MaxPlayers = 4, DefaultKills = 3;
    public const double Ceiling = 9000, OutOfZoneSeconds = 10, RespawnDelay = 3;
    public const double SpawnMargin = 900, SpawnHeight = 700;
    /// <summary>A crash within this time after being hit counts for the attacker.</summary>
    public const double KillCreditSeconds = 10;
    /// <summary>Just after a respawn nothing can hurt you.</summary>
    public const double ShieldSeconds = 4;

    /// <summary>6 km across for two pilots, 2 km more for each further one.</summary>
    public static double ZoneRadius(int players) => 3000 + 1000 * Math.Max(0, Math.Min(players, MaxPlayers) - 2);

    /// <summary>Evenly around the edge, facing the middle.</summary>
    public static (double X, double Z, double Heading) Place(double cx, double cz, int slot, int players)
    {
        double a = Math.PI * 2 * slot / Math.Max(players, 2), r = ZoneRadius(players) - SpawnMargin;
        return (cx + Math.Sin(a) * r, cz + Math.Cos(a) * r, a);
    }
}

public enum PickupKind : byte { Repair, Missiles, Flares }

/// <summary>A glowing sphere that repairs or refills; back some time after it was taken.</summary>
public sealed class Pickup
{
    public const double Radius = 38, BackAfter = 25;
    public required PickupKind Kind { get; init; }
    public required Vec3 Position { get; init; }
    /// <summary>Seconds until it is back.</summary>
    public double Away { get; set; }

    /// <summary>Six of them on two rings around the middle, the same for everyone.</summary>
    public static Pickup[] Around(double cx, double cz, double zone, HeightField ground) => Enumerable.Range(0, 6).Select(i =>
    {
        double a = i / 6.0 * Math.PI * 2 + 0.4, r = zone * (i % 2 == 0 ? 0.30 : 0.58), x = cx + Math.Sin(a) * r, z = cz + Math.Cos(a) * r, top = double.NegativeInfinity;
        for (int k = 0; k < 9; k++) top = Math.Max(top, ground.GetSurfaceHeight(x + (k % 3 - 1) * 160, z + (k / 3 - 1) * 160));
        return new Pickup { Kind = (PickupKind)(i % 3), Position = new Vec3(x, top + 170 + 90 * (i % 2), z) };
    }).ToArray();
}

public enum DeathCause : byte { Gun, Missile, Zone, Crash }

/// <summary>Anything a missile can fly to: a jet or a flare.</summary>
public interface ITarget
{
    Vec3 Position { get; }
    Vec3 Velocity { get; }
    bool Alive { get; }
}

/// <summary>A jet in the fight: the player's or a friend's.</summary>
public sealed class Combatant : ITarget
{
    public Combatant(int id) => Id = id;
    public int Id { get; }
    public Vec3 Position { get; } = new();
    public Vec3 Velocity { get; } = new();
    public Quat Orientation { get; } = new();
    public bool Hot { get; set; }
    public bool Alive { get; set; } = true;
}

public enum CombatKind : byte { Shot, GunHit, Launch, Track, End, Flares, Destroyed, Respawned, Pickup }

/// <summary>
/// What pilots tell each other in a fight. The shooter decides whether he hit, because he aimed at what he saw;
/// the pilot who was hit takes the damage and says when he is destroyed.
/// </summary>
/// <param name="Target">The pilot meant, or -1.</param>
/// <param name="Id">Number of the missile or of the pickup, or how many flares.</param>
public sealed record CombatMessage(CombatKind Kind, int Target = -1, int Id = 0, Vec3? At = null, Vec3? Velocity = null, double Damage = 0, DeathCause Cause = DeathCause.Crash);
