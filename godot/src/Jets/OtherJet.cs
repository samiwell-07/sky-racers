using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Someone else in the air: a computer pilot in a race, a ghost, or a friend.</summary>
public sealed class OtherJet
{
    public OtherJet(int id, string pilot, JetDefinition jet, JetLook look, AirView air, bool aura, float ghost = 1)
    {
        (Id, Pilot) = (id, pilot);
        Jet = new Aircraft(jet);
        Fighter = new Combatant(id) { Alive = false };
        View = new JetView(jet, look, air, ghost, true, aura) { Visible = false };
    }

    public int Id { get; }
    public string Pilot { get; }
    public Aircraft Jet { get; }
    public JetView View { get; }
    public RaceProgress? Race { get; set; }
    /// <summary>Flies it, if no person does.</summary>
    public AiPilot? Brain { get; set; }
    /// <summary>What a friend's game tells about his flight.</summary>
    public PoseBuffer Poses { get; } = new();
    public Combatant Fighter { get; }
    public int Slot { get; set; }
    /// <summary>In the air; false after a crash and before the first word from a friend.</summary>
    public bool Flying { get; set; }
    /// <summary>Seconds until a crashed computer pilot is back.</summary>
    public double Away { get; set; }
    public bool Shield { get; private set; }
    private readonly Vec3[] before = new Vec3[Aircraft.PointCount], after = new Vec3[Aircraft.PointCount];

    public Vector3 Place => View.Model.Root.GlobalPosition;

    /// <summary>One physics step of a friend.</summary>
    public void Follow(double now, double dt)
    {
        if (Poses.At(now) is not { } p) return;
        if (p.Alive && !Flying) View.ResetTrails();
        (Flying, Shield) = (p.Alive, p.Shield);
        View.LightsOn = p.Lights;
        Jet.Follow(p, dt);
        Fighter.Position.Copy(p.At);
        Fighter.Velocity.Copy(p.Velocity);
        Fighter.Orientation.Copy(p.Turn);
        (Fighter.Hot, Fighter.Alive) = (p.Afterburner, p.Alive && !p.Shield);
    }

    /// <summary>After one step of a computer pilot: has he passed a gate?</summary>
    public void CountGates(IReadOnlyList<Gate> gates, double time, double dt)
    {
        Jet.WorldPoints(before, true);
        Jet.WorldPoints(after);
        Race!.Update(before, after, gates, time, dt);
    }

    public void Show(double alpha, Vector3 eye, double dt)
    {
        View.Visible = Flying;
        if (Flying) View.Refresh(Jet, alpha, eye, dt);
    }
}
