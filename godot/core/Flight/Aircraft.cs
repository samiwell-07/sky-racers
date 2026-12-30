using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyRacers.Core;

/// <summary>Factory paint, as 0xRRGGBB.</summary>
public sealed record JetPaint(int Base, int Dark, int Light, int Marking);

/// <summary>A flyable jet. Speed, Agility and Acceleration are 1-5 ratings for the menu.</summary>
public sealed record JetDefinition(string Id, string Name, string Description, FlightConfig Flight, JetPaint Paint, int Speed, int Agility, int Acceleration);

/// <summary>The five jets (entities/jet/jetCatalog.ts).</summary>
public static class JetCatalog
{
    public static readonly IReadOnlyList<JetDefinition> All = new JetDefinition[]
    {
        new("falcon", "F-90 Falcon", "Balanced swept-wing fighter with twin fins and twin engines.",
            FlightConfig.Default, new(0x7b8288, 0x5c6369, 0x959ca1, 0x30353a), 3, 3, 3),
        new("viper", "V-7 Viper", "Light single-engine, single-fin fighter with clipped swept wings and agile handling.",
            FlightConfig.Default with { MaxRollRate = 4.4, MaxPitchRate = 1.5, MaxThrust = 27, LiftCoefficient = 0.0018, DragCoefficient = 0.00066, RateResponse = 8 },
            new(0x6f7a5a, 0x4e5740, 0x8c946e, 0x2c3024), 2, 5, 3),
        new("raptor", "R-22 Raptor", "Broad diamond-wing interceptor with twin engines and canted twin fins: fast, heavy handling.",
            FlightConfig.Default with { MaxThrust = 37, DragCoefficient = 0.00057, MaxRollRate = 2.5, MaxPitchRate = 1.0, MaxG = 8, ThrottleRate = 0.8 },
            new(0x596470, 0x3e4650, 0x7b8794, 0x1f242a), 5, 2, 5),
        new("kestrel", "K-31 Kestrel", "Canard-delta technical racer: strong low-speed lift and responsive controls, but modest speed and acceleration.",
            FlightConfig.Default with
            {
                MaxThrust = 24, ThrottleRate = 0.55, DragCoefficient = 0.00076, LiftCoefficient = 0.002, MaxRollRate = 3.9, MaxPitchRate = 1.45, RateResponse = 7.3,
                MinControlSpeed = 25, FullControlSpeed = 90, StallWarningSpeed = 65, DirectionalStability = 3.6,
            },
            new(0x71818c, 0x4d5c68, 0xa0afb6, 0x233945), 1, 4, 2),
        new("specter", "S-12 Specter", "Forward-swept pursuit fighter: strong speed and acceleration with moderate agility, below the Raptor in outright pace.",
            FlightConfig.Default with { MaxThrust = 33, ThrottleRate = 0.7, DragCoefficient = 0.00059, MaxRollRate = 3.5, MaxPitchRate = 1.28, RateResponse = 6.5, DirectionalStability = 3.15 },
            new(0x696b7e, 0x454759, 0x9295a7, 0x272938), 4, 3, 4),
    };

    public static JetDefinition Get(string id) => All.FirstOrDefault(j => j.Id == id) ?? All[0];
}

/// <summary>Airframe health, 1 = intact. Damage weakens the controls and adds drag; 0 is destroyed.</summary>
public sealed class DamageModel
{
    public double Health { get; private set; } = 1;
    public bool Destroyed => Health <= 0;
    public void Reset() => Health = 1;

    /// <summary>Returns true if this hit destroyed the jet.</summary>
    public bool Apply(double amount)
    {
        Health = Math.Max(0, Health - amount);
        return Destroyed;
    }

    /// <summary>Repairs; a destroyed jet stays destroyed.</summary>
    public void Heal(double amount)
    {
        if (!Destroyed) Health = Math.Min(1, Health + amount);
    }
}

/// <summary>
/// A jet without its looks: physics, damage, gear and airbrake (the simulation half of
/// entities/jet/Jet.ts). The player, AI pilots and tests all use it.
/// </summary>
public sealed class Aircraft
{
    /// <summary>Bottom of the wheels below the jet's origin.</summary>
    public const double GearHeight = 2.25;

    /// <summary>Airframe points used for collision, in the jet's own axes.</summary>
    public static readonly Vec3[] CollisionPoints =
    {
        new(0, 0, -10.2), new(0, -0.9, -3), new(0, -0.9, 4), new(-6.6, 0, 4), new(6.6, 0, 4), new(-3.8, -0.65, 2.2), new(3.8, -0.65, 2.2),
        new(-4.3, -0.05, 8.5), new(4.3, -0.05, 8.5), new(-2.2, 3.7, 7.5), new(2.2, 3.7, 7.5), new(0, -0.5, 9.3),
    };

    /// <summary>Wing, stabilizer and fin tips: touching the ground with these is a scrape, not a crash.</summary>
    public static bool IsExtremity(int point) => point is >= 3 and <= 10;

    private readonly Vec3 prevPosition = new();
    private readonly Quat prevOrientation = new();
    private double airbrakeDeploy;

    public Aircraft(JetDefinition definition)
    {
        Definition = definition;
        Flight = new FlightModel(definition.Flight);
    }

    public JetDefinition Definition { get; }
    public FlightModel Flight { get; }
    public DamageModel Damage { get; } = new();
    public FlightControls Controls { get; private set; }
    public Vec3 Position => Flight.State.Position;
    public bool GearDown { get; set; }
    /// <summary>0 = up, 1 = down.</summary>
    public double GearDeploy { get; private set; }
    public bool Airbrake { get; set; }
    public double AirbrakeDeploy => airbrakeDeploy;

    public void Reset(Vec3 position, Quat orientation, double speed, double throttle, bool gearDown = false)
    {
        Flight.Reset(position, orientation, speed, throttle);
        prevPosition.Copy(position);
        prevOrientation.Copy(Flight.State.Orientation);
        GearDown = gearDown;
        GearDeploy = gearDown ? 1 : 0;
        Airbrake = false;
        airbrakeDeploy = 0;
        Controls = default;
        Damage.Reset();
        ApplyModifiers();
    }

    public void FixedUpdate(double dt, in FlightControls controls)
    {
        prevPosition.Copy(Flight.State.Position);
        prevOrientation.Copy(Flight.State.Orientation);
        Controls = controls;
        GearDeploy = MoveToward(GearDeploy, GearDown ? 1 : 0, dt / 3);
        airbrakeDeploy = MoveToward(airbrakeDeploy, Airbrake ? 1 : 0, dt * 2);
        ApplyModifiers();
        Flight.Step(dt, controls);
    }

    private void ApplyModifiers()
    {
        FlightModifiers m = Flight.Modifiers;
        double h = Damage.Health;
        m.Roll = 0.5 + 0.5 * h;
        m.Pitch = 0.7 + 0.3 * h;
        m.Lift = 0.85 + 0.15 * h;
        m.Thrust = 0.8 + 0.2 * h;
        m.Drag = 1 + GearDeploy * 0.7 + airbrakeDeploy * 2.2 + (1 - h) * 0.5;
    }

    /// <summary>Pose between the last two physics steps (alpha 0..1), for smooth drawing.</summary>
    public void Interpolate(double alpha, Vec3 position, Quat orientation)
    {
        position.LerpVectors(prevPosition, Flight.State.Position, alpha);
        orientation.SlerpQuaternions(prevOrientation, Flight.State.Orientation, alpha);
    }

    /// <summary>Collision points in the world, now or before the last physics step.</summary>
    public void WorldPoints(Vec3[] result, bool previous = false)
    {
        Vec3 p = previous ? prevPosition : Flight.State.Position;
        Quat q = previous ? prevOrientation : Flight.State.Orientation;
        for (int i = 0; i < CollisionPoints.Length; i++) (result[i] ??= new Vec3()).Copy(CollisionPoints[i]).ApplyQuaternion(q).Add(p);
    }

    private static double MoveToward(double value, double target, double maxDelta) =>
        value < target ? Math.Min(target, value + maxDelta) : Math.Max(target, value - maxDelta);
}
