using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public enum View { Chase, Cockpit }

/// <summary>The camera: behind the jet, or at the pilot's eyes.</summary>
public sealed class FlightCamera
{
    private const float LookDown = 6, ChaseFov = 68, CockpitFov = 66, SpeedFov = 8, HeadDown = 6;
    private Quaternion smooth = Quaternion.Identity;
    private Vector3 position, sway;
    private float fov = ChaseFov;

    public FlightCamera()
    {
        Camera = new Camera3D { Near = 0.08f, Far = 24000, Fov = ChaseFov, KeepAspect = Camera3D.KeepAspectEnum.Height };
    }

    public Camera3D Camera { get; }
    public View View { get; set; } = View.Chase;
    /// <summary>The pilot's usual eye point in the world, and the camera measured from it.</summary>
    public Transform3D Cabin { get; private set; } = Transform3D.Identity;
    public Transform3D Head { get; private set; } = Transform3D.Identity;
    /// <summary>Added by crashes and hits; fades by itself.</summary>
    public double Impulse { get; set; }

    /// <summary>Length of the jet in meters: big ones are seen from farther away.</summary>
    public float JetLength { get; set; } = 18;
    /// <summary>Extra distance from speed and from accelerating, in meters.</summary>
    private float behind;
    private float Distance => 6 + JetLength * 0.9f + behind;
    private Vector3 Offset => new(0, 1.2f + JetLength * 0.21f, Distance);

    /// <summary>Jumps to its place behind the jet, without gliding there.</summary>
    public void Snap(Transform3D jet)
    {
        smooth = jet.Basis.GetRotationQuaternion();
        position = jet.Origin + smooth * Offset;
        sway = Vector3.Zero;
        behind = 5;
    }

    /// <summary>After a crash: looks at the wreck from a safe place, drifting slowly around it.</summary>
    /// <param name="wreck">What to look at.</param>
    /// <param name="course">Direction the jet was flying in.</param>
    /// <param name="after">Seconds since the crash.</param>
    /// <param name="surface">Ground or water height.</param>
    /// <param name="dt">Seconds since the last frame.</param>
    public void Watch(Vector3 wreck, Vector3 course, double after, Func<double, double, double> surface, double dt)
    {
        Vector3 back = -new Vector3(course.X, 0, course.Z).Normalized();
        if (!back.IsFinite() || back.LengthSquared() < 0.5f) back = Vector3.Back;
        Vector3 at = wreck + back.Rotated(Vector3.Up, 0.5f + (float)after * 0.09f) * (58 + (float)after * 4) + Vector3.Up * 17;
        // A hill in between: go higher until the wreck is in sight.
        for (int k = 1; k <= 6; k++)
        {
            Vector3 p = at.Lerp(wreck, k / 7f);
            at.Y = Math.Max(at.Y, wreck.Y + ((float)surface(p.X, p.Z) + 4 - wreck.Y) / (1 - k / 7f));
        }
        at.Y = Math.Max(at.Y, (float)surface(at.X, at.Z) + 4);
        Impulse = Math.Max(0, Impulse - dt * 1.2);
        Camera.Fov = fov = ChaseFov;
        Camera.LookAtFromPosition(at, wreck + Vector3.Up * 6, Vector3.Up);
        Camera.Position += Camera.Basis * Shake(after + 3, null, 1000, Impulse) * 0.6f;
    }

    /// <param name="jet">The jet's pose on screen.</param>
    /// <param name="eye">The pilot's eyes in the jet's axes.</param>
    /// <param name="t">For speed and G effects.</param>
    /// <param name="look">Where the pilot looks: yaw left, pitch up.</param>
    /// <param name="agl">Height above ground.</param>
    /// <param name="surface">Ground or water height, so the camera stays above it.</param>
    /// <param name="time">Seconds, for the shaking.</param>
    /// <param name="dt">Seconds since the last frame.</param>
    public void Refresh(Transform3D jet, Vector3 eye, FlightTelemetry t, Vector2 look, double agl, Func<double, double, double> surface, double time, double dt)
    {
        Quaternion turn = jet.Basis.GetRotationQuaternion();
        Impulse = Math.Max(0, Impulse - dt * 1.5);
        Vector3 shake = Shake(time, t, agl, Impulse);
        // Falls back a little as the jet gets faster, as if it were hard to keep up.
        behind += ((float)Math.Clamp(t.Speed / 30, 0, 13) - behind) * (float)MathUtil.DampFactor(1.2, dt);
        if (View == View.Chase)
        {
            smooth = smooth.Slerp(turn, (float)MathUtil.DampFactor(7, dt)).Normalized();
            // Looking around swings the camera around the jet.
            Quaternion around = smooth * new Quaternion(Vector3.Up, look.X) * new Quaternion(Vector3.Right, look.Y * 0.6f);
            Vector3 wanted = jet.Origin + around * Offset;
            position = wanted;
            position.Y = Math.Max(position.Y, (float)surface(position.X, position.Z) + 2);
            float ahead = Distance * Mathf.Tan(Mathf.DegToRad(LookDown)) * 4 * Math.Max(0, 1 - Math.Abs(look.X));
            Vector3 target = jet.Origin + smooth * new Vector3(0, 0, -ahead);
            Camera.LookAtFromPosition(position, target, smooth * Vector3.Up);
            Camera.Position += Camera.Basis * shake;
        }
        else
        {
            // The head gives a little: down when pulling G, sideways when rolling.
            var push = new Vector3(0, (float)Math.Clamp(-(t.GLoad - 1) * 0.006, -0.05, 0.03), (float)Math.Clamp((t.GLoad - 1) * 0.002, -0.01, 0.02));
            sway = sway.Lerp(push, (float)MathUtil.DampFactor(6, dt));
            Quaternion head = new Quaternion(Vector3.Up, look.X) * new Quaternion(Vector3.Right, look.Y - Mathf.DegToRad(HeadDown));
            // Turning the head also moves the eyes a little.
            var lean = new Vector3(-Mathf.Sin(look.X) * 0.05f, 0, (1 - Mathf.Cos(look.X)) * -0.04f);
            Head = new Transform3D(new Basis(head), sway + lean + shake * 0.03f);
            Cabin = new Transform3D(new Basis(turn), jet.Origin + turn * eye);
            Camera.Transform = new Transform3D(new Basis(turn * head), Cabin * Head.Origin);
        }
        float fast = (float)MathUtil.Clamp((t.Speed - 120) / 330, 0, 1);
        float wide = View == View.Chase ? ChaseFov + SpeedFov * fast : CockpitFov + SpeedFov * 0.4f * fast;
        fov += (wide - fov) * (float)MathUtil.DampFactor(3, dt);
        Camera.Fov = fov;
    }

    /// <summary>
    /// Shaking from the air and from hits. It is strongest right below the speed of sound, where shock
    /// waves dance over the wings, and nearly gone beyond it.
    /// </summary>
    private static Vector3 Shake(double time, FlightTelemetry? t, double agl, double impulse)
    {
        double speed = t?.Speed ?? 0, mach = t?.Mach ?? 0, low = MathUtil.Clamp(1 - Math.Max(agl, 0) / 40, 0, 1);
        double barrier = MathUtil.Smoothstep(0.88, 0.99, mach) * (1 - MathUtil.Smoothstep(1.0, 1.06, mach)), strain = MathUtil.Smoothstep(5, 9, t?.GLoad ?? 1);
        double amp = 0.17 * barrier + 0.05 * MathUtil.Clamp(speed / 450, 0, 1) + 0.10 * low * low * MathUtil.Clamp((speed - 80) / 160, 0, 1) + 0.05 * strain + impulse * 0.6;
        double Wobble(double a, double seed) => Math.Sin(a * 13.1 + seed) * 0.5 + Math.Sin(a * 23.7 + seed * 2.3) * 0.3 + Math.Sin(a * 41.3 + seed * 4.1) * 0.2;
        return new Vector3((float)(Wobble(time, 0) * amp), (float)(Wobble(time * 1.13, 1.7) * amp), (float)(Wobble(time * 0.87, 3.9) * amp * 0.4));
    }
}