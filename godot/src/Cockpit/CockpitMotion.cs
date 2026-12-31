using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

// Moving the controls and the hands.
public sealed partial class CockpitView
{
    private static readonly Vector3 GripInHand = new(0, -0.036f, -0.080f);

    private static Transform3D Rigid(Vector3 x, Vector3 y, Vector3 at)
    {
        x = x.Normalized();
        y = (y - x * y.Dot(x)).Normalized();
        return new Transform3D(new Basis(x, y, x.Cross(y)), at);
    }

    /// <summary>A hand on a bar: `along` is the bar's direction toward the little finger, `back` where the back of the hand faces.</summary>
    private static Transform3D Holding(Vector3 middle, Vector3 along, Vector3 back)
    {
        Transform3D t = Rigid(along, back, middle);
        t.Origin -= t.Basis * GripInHand;
        return t;
    }

    /// <summary>On the stick (in the stick's own axes): at rest, pulling the trigger, pressing the red button.</summary>
    private static (HandPose, HandPose, HandPose) StickPoses()
    {
        var rest = new HandPose { Wrist = Holding(new Vector3(0, StickHeight, 0), new Vector3(0.05f, -1, 0.14f), new Vector3(0.93f, 0, 0.36f)) };
        rest.Grip(GripInHand.Y, GripInHand.Z, 0.0170f);
        rest.Finger(0, 34, 42, 22);
        rest.Spread[0] = 0.20f;
        rest.Thumb = new Vector3(-0.071f, -0.030f, -0.066f);
        HandPose fire = rest.Clone();
        fire.Finger(0, 40, 56, 30);
        HandPose push = rest.Clone();
        push.Thumb = new Vector3(-0.066f, -0.040f, -0.060f);
        return (rest, fire, push);
    }

    /// <summary>On the throttle, in mirrored axes (the left hand is a mirrored right hand).</summary>
    private static (HandPose, HandPose) ThrottlePoses()
    {
        float c = Mathf.Cos(ThrottleTilt), s = Mathf.Sin(ThrottleTilt);
        var rest = new HandPose { Wrist = Holding(new Vector3(0, ThrottleHeight, 0), new Vector3(c, -s, 0.10f), new Vector3(s, c, 0.16f)) };
        rest.Grip(GripInHand.Y, GripInHand.Z, 0.0185f);
        rest.Thumb = new Vector3(-0.060f, -0.040f, -0.082f);
        HandPose press = rest.Clone();
        press.Thumb = new Vector3(-0.056f, -0.046f, -0.066f);
        return (rest, press);
    }

    /// <summary>Thumb and first two fingers around a small wheel ahead of the hand.</summary>
    private static HandPose Pinch()
    {
        var p = new HandPose();
        p.Finger(0, 38, 46, 20).Finger(1, 44, 48, 22).Finger(2, 58, 62, 30).Finger(3, 64, 66, 32);
        p.Spread[0] = 0.02f;
        p.Thumb = new Vector3(-0.030f, -0.058f, -0.104f);
        return p;
    }

    private static HandPose Point()
    {
        var p = new HandPose();
        p.Finger(0, 14, 14, 8).Finger(1, 62, 88, 50).Finger(2, 68, 92, 52).Finger(3, 72, 92, 52);
        p.Spread[0] = 0.04f;
        p.Thumb = new Vector3(-0.022f, -0.050f, -0.086f);
        return p;
    }

    private static Vector3 Mirror(Vector3 v) => new(-v.X, v.Y, v.Z);

    /// <summary>A pose whose index fingertip (or pinch) is at a spot on the panel, in mirrored axes.</summary>
    private static HandPose At(HandPose shape, Vector3 spot, bool pinch)
    {
        HandPose p = shape.Clone();
        // The hand comes over the throttle: from the side and from above.
        Basis b = new Basis(Vector3.Up, 0.42f) * new Basis(Vector3.Right, pinch ? -0.42f : -0.55f) * new Basis(Vector3.Back, pinch ? -0.95f : -0.35f);
        Vector3 tip = pinch ? (p.Thumb + Hand.Tip(p, 0)) / 2 : Hand.Tip(p, 0);
        p.Wrist = new Transform3D(b, spot - b * tip);
        return p;
    }

    private static Vector3 OnPanel(Vector2 at, float z) => Mirror(CockpitParts.Panel.Frame * new Vector3(at.X, at.Y, z));

    private const float LeverMove = 0.030f;

    /// <summary>The left hand leaves the throttle, moves the gear lever and comes back.</summary>
    private void ReachGear(bool down)
    {
        gearDown = down;
        float from = leverTo * LeverMove, to = (down ? -1 : 1) * LeverMove;
        reach.Enqueue((At(pinchPose, OnPanel(CockpitParts.GearLever + new Vector2(0, from), 0.047f), true), 0.05f, () => leverTo = down ? -1 : 1));
        reach.Enqueue((At(pinchPose, OnPanel(CockpitParts.GearLever + new Vector2(0, to), 0.047f), true), 0.12f, null));
    }

    private void ReachLights(bool on)
    {
        lights = on;
        float y = on ? 0.008f : -0.008f;
        reach.Enqueue((At(pointPose, OnPanel(CockpitParts.LightSwitch - new Vector2(0, y * 1.6f), 0.030f), false), 0.03f, () => switchTo = on ? 1 : -1));
        reach.Enqueue((At(pointPose, OnPanel(CockpitParts.LightSwitch + new Vector2(0, y), 0.028f), false), 0.06f, null));
    }

    /// <summary>Presses the range button under the radar.</summary>
    public void PressRadar()
    {
        if (reach.Count > 2) return;
        reach.Enqueue((At(pointPose, OnPanel(CockpitParts.RadarButton, 0.028f), false), 0f, null));
        reach.Enqueue((At(pointPose, OnPanel(CockpitParts.RadarButton, 0.0195f), false), 0.08f, null));
    }

    /// <summary>Forgets movements in progress, after a respawn.</summary>
    public void Settle(bool gear)
    {
        reach.Clear();
        stepTime = -1;
        gearDown = gear;
        leverAt = leverTo = gear ? -1 : 1;
    }

    /// <param name="c">What the pilot does with the stick.</param>
    /// <param name="gun">The trigger is held.</param>
    /// <param name="missile">The red button is pressed.</param>
    /// <param name="head">The camera's pose from the design eye point.</param>
    /// <param name="jet">The design eye point's pose in the world.</param>
    /// <param name="sun">1 in the sun, 0 behind a mountain.</param>
    /// <param name="dt">Seconds since the last frame.</param>
    public void Refresh(FlightControls c, bool gun, bool missile, Transform3D head, Transform3D jet, float sun, double dt)
    {
        float Glide(float from, double to, double rate) => from + (float)((to - from) * MathUtil.DampFactor(rate, dt));
        pitch = Glide(pitch, c.Pitch, 14);
        roll = Glide(roll, c.Roll, 14);
        lift = Glide(lift, data.Throttle, 9);
        brake = Glide(brake, data.Airbrake ? 1 : 0, 16);
        fire = Glide(fire, gun ? 1 : 0, 26);
        press = Glide(press, missile ? 1 : 0, 26);
        leverAt = Mathf.MoveToward(leverAt, leverTo, (float)dt * 5.5f);
        switchAt = Mathf.MoveToward(switchAt, switchTo, (float)dt * 14);

        // Buffeting shakes the controls and the hands with them.
        float rough = (float)MathUtil.Clamp(Math.Abs(data.Aoa) / 14 + Math.Max(0, data.G - 4) / 9, 0, 1) * 0.0022f;
        Vector3 shake = new Vector3(Mathf.Sin((float)data.Time * 61), Mathf.Sin((float)data.Time * 73 + 1), Mathf.Sin((float)data.Time * 53 + 2)) * rough;
        stick.Transform = new Transform3D(Basis.FromEuler(new Vector3(pitch * 0.17f - 0.06f, 0, -roll * 0.17f)), CockpitParts.StickBase + shake * 0.3f);
        trigger.Rotation = new Vector3(fire * 0.22f, 0, 0);
        throttle.Position = CockpitParts.ThrottleBase + new Vector3(0, 0, Travel * (0.5f - lift));
        throttle.Rotation = new Vector3(0.10f - lift * 0.20f, 0, 0);
        Vector2 g = CockpitParts.GearLever;
        lever.Transform = CockpitParts.Panel.Frame * new Transform3D(new Basis(Vector3.Right, -leverAt * 0.12f), new Vector3(g.X, g.Y + leverAt * LeverMove * 0.88f, 0));
        lightSwitch.Transform = CockpitParts.Panel.Frame * new Transform3D(new Basis(Vector3.Right, -switchAt * 0.38f), new Vector3(CockpitParts.LightSwitch.X, CockpitParts.LightSwitch.Y, 0.003f));

        void Turn(Node3D needle, double value) => needle.Rotation = new Vector3(CockpitParts.Panel.Frame.Basis.GetEuler().X, 0, 0) + new Vector3(0, 0, -CockpitArt.DialAngle((float)value));
        Turn(speedNeedle, MathUtil.Clamp(data.KmH / 1400, 0, 1.03));
        double hundreds = Math.Max(0, data.Altitude) / 100;
        Turn(longNeedle, hundreds % 10 / 10);
        Turn(altNeedle, MathUtil.Clamp(hundreds / 100, 0, 1));
        for (int i = 0; i < 3; i++)
        {
            bool on = data.Gear > 0.985 - i * 0.02;
            gearLamps[i].SetShaderParameter("glow", on ? new Vector3(0.05f, 1.0f, 0.22f) * 1.5f / air.Environment.TonemapExposure : Vector3.Zero);
        }

        MoveHands(shake, (float)dt);
        Locate(head, jet, sun);
        if (ScreensOn) screens.Refresh(dt);
        if (HeadUpOn) headUp.Refresh();
    }

    private void MoveHands(Vector3 shake, float dt)
    {
        if (WantGear is { } want && want != gearDown) ReachGear(want);
        if (data.Lights != lights) ReachLights(data.Lights);

        // Right hand: on the stick, always.
        Transform3D stickAt = stick.Transform;
        right.Blend(stickPose, triggerPose, fire, Vector3.Zero);
        right.Thumb = right.Thumb.Lerp(thumbPose.Thumb, press);
        right.Wrist = stickAt * stickPose.Wrist;
        rightGlove.SetShaderParameter("bones", rightHand.Matrices(right, Elbow + shake, false));

        // Left hand: on the throttle, unless it has something to reach for.
        Transform3D t = throttle.Transform;
        var mirrored = new Transform3D(new Basis(new Quaternion(Vector3.Right, t.Basis.GetEuler().X)), Mirror(t.Origin));
        var home = throttlePose.Clone();
        home.Thumb = throttlePose.Thumb.Lerp(brakePose.Thumb, brake);
        home.Wrist = mirrored * throttlePose.Wrist;
        if (stepTime < 0 && reach.Count > 0) Begin(home);
        if (stepTime >= 0)
        {
            stepTime += dt;
            bool back = step.Pose is null;
            HandPose to = back ? home : step.Pose!;
            float way = leftFrom.Wrist.Origin.DistanceTo(to.Wrist.Origin), duration = 0.10f + way * 1.35f, k = Mathf.Min(1, stepTime / duration);
            k = k * k * k * (k * (k * 6 - 15) + 10);
            left.Blend(leftFrom, to, k, new Vector3(0, 0.26f, 0.10f) * Mathf.Min(way, 0.3f));
            if (stepTime >= duration && !touched)
            {
                touched = true;
                step.Touch?.Invoke();
            }
            if (stepTime >= duration + step.Hold)
            {
                if (back && reach.Count == 0) stepTime = -1;
                else Begin(left);
            }
        }
        else left.Blend(home, home, 0, Vector3.Zero);
        leftGlove.SetShaderParameter("bones", leftHand.Matrices(left, Elbow + shake, true));
    }

    /// <summary>Where the pilot wants the gear lever; the hand goes there when it changes.</summary>
    public bool? WantGear { get; set; }
    /// <summary>For measuring what the live screens cost.</summary>
    public bool ScreensOn { get; set; } = true;
    public bool HeadUpOn { get; set; } = true;

    private void Begin(HandPose from)
    {
        leftFrom.Blend(from, from, 0, Vector3.Zero);
        step = reach.Count > 0 ? reach.Dequeue() : (null!, 0, null);
        stepTime = 0;
        touched = false;
    }

    private void Locate(Transform3D head, Transform3D jet, float sun)
    {
        Transform3D toView = head.AffineInverse();
        float exposure = air.Environment.TonemapExposure;
        // The shade in here should not sink into black when the picture is set for a bright world outside.
        float shade = (air.SkyLight.X * 0.3f + air.SkyLight.Y * 0.5f + air.SkyLight.Z * 0.2f) * exposure, gain = Mathf.Clamp(0.95f / Math.Max(shade, 0.01f), 1, Mathf.Lerp(2.6f, 1.4f, air.Night));
        foreach (ShaderMaterial m in materials)
        {
            m.SetShaderParameter("gain", gain);
            m.SetShaderParameter("to_view", toView);
            m.SetShaderParameter("to_world", jet);
            m.SetShaderParameter("eye", head.Origin);
            m.SetShaderParameter("sun_share", sun);
            m.SetShaderParameter("flood", air.Night * 0.05f);
        }
        display.SetShaderParameter("brightness", 1.7f / exposure);
        hudGlass.SetShaderParameter("brightness", 1.5f / exposure);
        // Keeps every part in the camera's sight without growing the sun's shadow map.
        var near = new Aabb(jet * head.Origin - Vector3.One * 2, Vector3.One * 4);
        foreach (MeshInstance3D p in parts) p.CustomAabb = p.GlobalTransform.AffineInverse() * near;
    }

    public override void _ExitTree()
    {
        foreach (ShaderMaterial m in materials) air.Unregister(m);
    }
}
