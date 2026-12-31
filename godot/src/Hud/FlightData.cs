using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public enum ContactKind { Airfield, Gate, NextGate, Rival, Player, Enemy, Missile, Pickup }

public readonly record struct Contact(ContactKind Kind, Vec3 At, string Label = "");

/// <summary>Everything the instruments show, refreshed once per frame. Angles in degrees.</summary>
public sealed class FlightData
{
    public double Speed, Mach, Altitude, Agl, Climb, Heading, Pitch, Bank, G = 1, Aoa, Throttle, Gear, Health = 1, Time;
    /// <summary>Where the jet is really going, relative to its nose: right and up.</summary>
    public double PathRight, PathUp;
    public bool Afterburner, Airbrake, Lights, Stall, PullUp, Grounded, Crashed;
    public double RadarRange = 5000;
    public readonly Vec3 At = new();
    public readonly List<Contact> Contacts = new();
    /// <summary>Distance to the next gate and its direction relative to the nose; null without gates.</summary>
    public (double Distance, double Right, double Up)? Gate;
    /// <summary>One or two short lines for the small screen, such as "LAP 1/2".</summary>
    public string Line1 = "", Line2 = "";

    public double KmH => Speed * 3.6;

    public void Read(Aircraft jet, double agl, bool pullUp, bool grounded, bool lights, double dt)
    {
        FlightState s = jet.Flight.State;
        FlightTelemetry t = jet.Flight.Telemetry;
        Vec3 f = new Vec3(0, 0, -1).ApplyQuaternion(s.Orientation), u = new Vec3(0, 1, 0).ApplyQuaternion(s.Orientation), r = new Vec3(1, 0, 0).ApplyQuaternion(s.Orientation);
        At.Copy(s.Position);
        Time += dt;
        Speed = t.Speed;
        Mach = t.Mach;
        Altitude = s.Position.Y;
        Agl = agl;
        Climb = s.Velocity.Y;
        Heading = (Math.Atan2(f.X, -f.Z) * MathUtil.Rad2Deg + 360) % 360;
        Pitch = Math.Asin(MathUtil.Clamp(f.Y, -1, 1)) * MathUtil.Rad2Deg;
        Bank = Math.Atan2(-r.Y, u.Y) * MathUtil.Rad2Deg;
        // The needle follows smoothly, like a real one.
        G += (t.GLoad - G) * MathUtil.DampFactor(10, dt);
        Aoa = t.Aoa * MathUtil.Rad2Deg;
        double ahead = s.Velocity.Dot(f);
        PathRight = t.Speed > 5 ? Math.Atan2(s.Velocity.Dot(r), ahead) * MathUtil.Rad2Deg : 0;
        PathUp = t.Speed > 5 ? Math.Atan2(s.Velocity.Dot(u), ahead) * MathUtil.Rad2Deg : 0;
        Throttle = s.Throttle;
        Gear = jet.GearDeploy;
        Health = jet.Damage.Health;
        Afterburner = t.Afterburner;
        Airbrake = jet.Airbrake;
        Lights = lights;
        Stall = t.StallWarning && !grounded;
        PullUp = pullUp;
        Grounded = grounded;
    }

    /// <summary>A contact's place on a map with the nose up: right and forward, in meters.</summary>
    public Vector2 Relative(Vec3 p)
    {
        double a = Heading * MathUtil.Deg2Rad, dx = p.X - At.X, dz = p.Z - At.Z;
        return new Vector2((float)(dx * Math.Cos(a) + dz * Math.Sin(a)), (float)(dx * Math.Sin(a) - dz * Math.Cos(a)));
    }

    public static Color ColorOf(ContactKind k) => k switch
    {
        ContactKind.NextGate => new Color(0.35f, 1, 0.55f),
        ContactKind.Gate => new Color(0.2f, 0.6f, 0.4f),
        ContactKind.Rival => new Color(1, 0.72f, 0.25f),
        ContactKind.Player => new Color(0.4f, 0.8f, 1),
        ContactKind.Enemy or ContactKind.Missile => new Color(1, 0.3f, 0.25f),
        ContactKind.Pickup => new Color(0.85f, 0.5f, 1),
        _ => new Color(0.75f, 0.8f, 0.85f),
    };
}

/// <summary>Fonts and drawing helpers shared by the instruments and the HUD.</summary>
public static class Ink
{
    /// <summary>Windows' own road-sign font, close to real instrument lettering.</summary>
    public static readonly Font Font = new SystemFont { FontNames = new[] { "Bahnschrift", "DIN Alternate", "Arial" }, FontWeight = 500, MultichannelSignedDistanceField = false };

    public static void Text(CanvasItem c, Vector2 at, string text, int size, Color color, HorizontalAlignment align = HorizontalAlignment.Center)
    {
        const float width = 400;
        float x = align switch { HorizontalAlignment.Center => at.X - width / 2, HorizontalAlignment.Right => at.X - width, _ => at.X };
        // `at` is the middle of the line, whatever the size.
        c.DrawString(Font, new Vector2(x, at.Y + size * 0.36f), text, align, width, size, color);
    }

    public static void Line(CanvasItem c, float x0, float y0, float x1, float y1, Color color, float width = 2) => c.DrawLine(new Vector2(x0, y0), new Vector2(x1, y1), color, width, true);

    public static void Ring(CanvasItem c, Vector2 at, float radius, Color color, float width = 2) => c.DrawArc(at, radius, 0, Mathf.Tau, 48, color, width, true);
}
