using System;
using System.Collections.Generic;
using System.Linq;

namespace SkyRacers.Core;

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
    /// <summary>How many points of the airframe are checked for collisions.</summary>
    public const int PointCount = 12;
    private readonly Vec3[] frame;
    /// <summary>Its collision points, in the jet's own axes.</summary>
    public IReadOnlyList<Vec3> Frame => frame;

    /// <summary>Wing, stabilizer and fin tips: touching the ground with these is a scrape, not a crash.</summary>
    public static bool IsExtremity(int point) => point is >= 3 and <= 10;

    private readonly Vec3 prevPosition = new();
    private readonly Quat prevOrientation = new();
    private double airbrakeDeploy;

    public Aircraft(JetDefinition definition)
    {
        Definition = definition;
        Flight = new FlightModel(definition.Flight);
        frame = JetDesign.CollisionPoints(definition.Id);
        GearHeight = JetDesign.Find(definition.Id)?.Gear.Height ?? JetDesign.UsualGearHeight;
    }

    /// <summary>Bottom of the wheels below the jet's origin.</summary>
    public double GearHeight { get; }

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
        m.Flaps = GearDeploy;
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
        for (int i = 0; i < PointCount; i++) (result[i] ??= new Vec3()).Copy(frame[i]).ApplyQuaternion(q).Add(p);
    }

    private static double MoveToward(double value, double target, double maxDelta) =>
        value < target ? Math.Min(target, value + maxDelta) : Math.Max(target, value - maxDelta);
}
