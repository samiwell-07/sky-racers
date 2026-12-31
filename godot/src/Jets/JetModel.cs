using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>The visible jet and its moving parts.</summary>
public sealed class JetModel
{
    public readonly Node3D Root = new() { Name = "Jet" };
    public Node3D StabilizerLeft = null!, StabilizerRight = null!, AileronLeft = null!, AileronRight = null!, FlapLeft = null!, FlapRight = null!, Airbrake = null!;
    public readonly List<Node3D> Gear = new();
    public MeshInstance3D Canopy = null!;
    /// <summary>Pilot, seat and canopy frame: in the cockpit view the detailed cockpit takes their place.</summary>
    public MeshInstance3D Cabin = null!;
    /// <summary>Center of each exhaust opening and its radius.</summary>
    public readonly List<(Vector3 At, float Radius)> Nozzles = new();
    public readonly List<Vector3> FinTips = new();
    /// <summary>Front edge of the wing near the body and at the tip, then its back edge at both (z).</summary>
    public Vector4 WingEdges;
    /// <summary>Right wing tip; the left one is mirrored.</summary>
    public Vector3 WingTip;
    public List<ShaderMaterial> Materials = new();
    public AirView Air = null!;
    private float sunShare = 1;
    /// <summary>1 in the sun, 0 behind a mountain, with a smooth change.</summary>
    public float SunShare => sunShare;

    /// <summary>Moves the surfaces to match the flight.</summary>
    public void Pose(Aircraft jet, double dt)
    {
        FlightState s = jet.Flight.State;
        FlightConfig c = jet.Flight.Config;
        float pitch = (float)(s.PitchRate / c.MaxPitchRate), roll = (float)(s.RollRate / c.MaxRollRate);
        StabilizerRight.Rotation = new Vector3(-pitch * 0.3f - roll * 0.2f, 0, 0);
        StabilizerLeft.Rotation = new Vector3(-pitch * 0.3f + roll * 0.2f, 0, 0);
        AileronLeft.Rotation = new Vector3(roll * 0.35f, 0, 0);
        AileronRight.Rotation = new Vector3(-roll * 0.35f, 0, 0);
        float flaps = (float)jet.GearDeploy * 0.45f + Math.Max(0, pitch) * 0.1f;
        FlapLeft.Rotation = FlapRight.Rotation = new Vector3(flaps, 0, 0);
        Airbrake.Rotation = new Vector3((float)-jet.AirbrakeDeploy * 0.9f, 0, 0);
        foreach (Node3D leg in Gear)
        {
            leg.Rotation = new Vector3((float)(1 - jet.GearDeploy) * Mathf.Pi / 2, 0, 0);
            leg.Visible = jet.GearDeploy > 0.02;
        }
        // Dims smoothly when the jet flies into a mountain's shadow.
        float target = Air.SunVisible(Root.GlobalPosition);
        sunShare += (target - sunShare) * (float)Math.Min(1, dt * 5);
        foreach (ShaderMaterial m in Materials) m.SetShaderParameter("sun_share", sunShare);
    }

    /// <summary>Frees the jet; its materials stop following the time of day.</summary>
    public void Free()
    {
        foreach (ShaderMaterial m in Materials) Air.Unregister(m);
        Root.QueueFree();
    }
}