using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>An exhaust opening. FlatY squeezes it (1 = round); Burner tells whether it can have a flame.</summary>
public readonly record struct JetNozzle(Vector3 At, float Radius, float FlatY, bool Burner);

/// <summary>The visible jet and its moving parts. Parts a jet does not have are empty nodes.</summary>
public sealed class JetModel
{
    public readonly Node3D Root = new() { Name = "Jet" };
    public Node3D StabilizerLeft = null!, StabilizerRight = null!, CanardLeft = null!, CanardRight = null!, AileronLeft = null!, AileronRight = null!, FlapLeft = null!, FlapRight = null!, Airbrake = null!;
    /// <summary>Swinging wings, and how far they turn; null on most jets.</summary>
    public Node3D? SwingLeft, SwingRight;
    public float Swing;
    public readonly List<Node3D> Gear = new();
    public MeshInstance3D Canopy = null!;
    /// <summary>Pilot, seat and canopy frame: in the cockpit view the detailed cockpit takes their place.</summary>
    public MeshInstance3D Cabin = null!;
    /// <summary>Strips that glow at night.</summary>
    public MeshInstance3D Strips = null!;
    public readonly List<JetNozzle> Nozzles = new();
    public readonly List<Vector3> FinTips = new();
    /// <summary>Front edge of the wing near the body and at the tip, then its back edge at both (z).</summary>
    public Vector4 WingEdges;
    public float WingHeight;
    /// <summary>Right wing tip; the left one is mirrored.</summary>
    public Vector3 WingTip;
    /// <summary>Span and length in meters.</summary>
    public Vector3 Size;
    /// <summary>Parts that ride on the bending wing: their usual height and their distance from the middle.</summary>
    public readonly List<(Node3D Part, float Y, float X)> Carried = new();
    /// <summary>How far the wing tips are bent up now, in meters.</summary>
    public float Flex { get; private set; }
    public List<ShaderMaterial> Materials = new();
    public AirView Air = null!;
    private float sentFlex, sentShare = -1, sentGlow;
    private float sunShare = 1, pitch, roll, sweep;
    /// <summary>1 in the sun, 0 behind a mountain, with a smooth change.</summary>
    public float SunShare => sunShare;

    /// <summary>Moves the surfaces to match the flight.</summary>
    public void Pose(Aircraft jet, double dt)
    {
        float quick = (float)MathUtil.DampFactor(11, dt);
        pitch += ((float)jet.Controls.Pitch - pitch) * quick;
        roll += ((float)jet.Controls.Roll - roll) * quick;
        StabilizerRight.Rotation = new Vector3(-pitch * 0.32f - roll * 0.18f, 0, 0);
        StabilizerLeft.Rotation = new Vector3(-pitch * 0.32f + roll * 0.18f, 0, 0);
        CanardLeft.Rotation = CanardRight.Rotation = new Vector3(pitch * 0.38f, 0, 0);
        // Without a tailplane the wing's own surfaces lift the nose.
        float elevon = StabilizerRight.GetChildCount() == 0 ? -pitch * 0.30f : 0;
        AileronLeft.Rotation = new Vector3(roll * 0.36f + elevon, 0, 0);
        AileronRight.Rotation = new Vector3(-roll * 0.36f + elevon, 0, 0);
        float flaps = (float)jet.GearDeploy * 0.50f + Math.Max(0, pitch) * 0.08f + elevon;
        FlapLeft.Rotation = FlapRight.Rotation = new Vector3(flaps, 0, 0);
        Airbrake.Rotation = new Vector3((float)-jet.AirbrakeDeploy * 0.95f, 0, 0);
        if (SwingLeft is not null && SwingRight is not null)
        {
            // The computer of the real one does the same: spread when slow, folded back near the speed of sound.
            float wanted = (float)MathUtil.Smoothstep(0.42, 0.95, jet.Flight.Telemetry.Mach) * (1 - (float)jet.GearDeploy);
            sweep = dt >= 1 ? wanted : Mathf.MoveToward(sweep, wanted, (float)dt * 0.22f);
            SwingRight.Rotation = new Vector3(0, -sweep * Swing, 0);
            SwingLeft.Rotation = new Vector3(0, sweep * Swing, 0);
        }
        foreach (Node3D leg in Gear)
        {
            leg.Rotation = new Vector3((float)(1 - jet.GearDeploy) * Mathf.Pi / 2, 0, 0);
            leg.Visible = jet.GearDeploy > 0.02;
        }
        // Wings bend up when they carry more, by about half a meter at most.
        float bend = (float)Math.Clamp(jet.Flight.Telemetry.GLoad, -3, 9) / 9 * WingTip.X * 0.05f * (1 - (float)jet.GearDeploy * 0.6f);
        Flex += (bend - Flex) * (float)MathUtil.DampFactor(9, dt);
        float share = 1 / Math.Max(1, WingTip.X * WingTip.X);
        foreach (var (part, y, x) in Carried) part.Position = part.Position with { Y = y + Flex * x * x * share };
        // Each change costs an upload: only what can be seen.
        if (Math.Abs(Flex - sentFlex) > 0.004f)
        {
            sentFlex = Flex;
            foreach (ShaderMaterial m in Materials) m.SetShaderParameter("flex", new Vector2(Flex, share));
        }
        if (SwingLeft is not null && SwingRight is not null) (SwingRight.Rotation, SwingLeft.Rotation) = (SwingRight.Rotation with { Z = Flex / WingTip.X }, SwingLeft.Rotation with { Z = -Flex / WingTip.X });
        // Dims smoothly when the jet flies into a mountain's shadow.
        float target = Air.SunVisible(Root.GlobalPosition);
        sunShare += (target - sunShare) * (float)Math.Min(1, dt * 5);
        if (Math.Abs(sunShare - sentShare) < 0.003f) return;
        sentShare = sunShare;
        foreach (ShaderMaterial m in Materials) m.SetShaderParameter("sun_share", sunShare);
    }

    /// <summary>The afterburner's light on the tail.</summary>
    public void Glow(float power)
    {
        if (Math.Abs(power - sentGlow) < 0.01f) return;
        sentGlow = power;
        foreach (ShaderMaterial m in Materials) m.SetShaderParameter("burn", power);
    }

    /// <summary>Frees the jet; its materials stop following the time of day.</summary>
    public void Free()
    {
        foreach (ShaderMaterial m in Materials) Air.Unregister(m);
        Root.QueueFree();
    }
}