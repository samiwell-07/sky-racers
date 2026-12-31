using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>The inside of the jet from the pilot's eyes: panels, live instruments, controls and hands.</summary>
public sealed partial class CockpitView : Node3D
{
    private const float StickHeight = 0.098f, ThrottleHeight = 0.086f, Travel = 0.120f, ThrottleTilt = 0.62f;

    /// <summary>The right elbow; the left one is its mirror image.</summary>
    public static readonly Vector3 Elbow = new(0.352f, -0.292f, -0.055f);

    private readonly AirView air;
    private readonly FlightData data;
    private readonly CockpitScreens screens;
    private readonly HeadUpPicture headUp;
    private readonly List<ShaderMaterial> materials = new();
    private readonly List<MeshInstance3D> parts = new();
    private readonly ShaderMaterial cabin, printed, display, hudGlass, canopy, leftGlove, rightGlove;
    private readonly Node3D stick, throttle, trigger, lever, lightSwitch, speedNeedle, altNeedle, longNeedle;
    private readonly ShaderMaterial[] gearLamps = new ShaderMaterial[3];
    private readonly Hand leftHand = new(), rightHand = new();
    private readonly HandPose stickPose, triggerPose, thumbPose, throttlePose, brakePose, pinchPose, pointPose;
    private readonly HandPose left = new(), right = new(), leftFrom = new();
    private readonly Queue<(HandPose Pose, float Hold, Action? Touch)> reach = new();
    private (HandPose Pose, float Hold, Action? Touch) step;
    private float stepTime = -1, pitch, roll, lift, brake, fire, press, leverAt = 1, leverTo = 1, switchAt = 1, switchTo = 1;
    private bool gearDown, lights = true, touched;

    public CockpitView(AirView air, FlightData data)
    {
        this.air = air;
        this.data = data;
        Name = "Cockpit";
        AddChild(screens = new CockpitScreens(data));
        AddChild(headUp = new HeadUpPicture(data));
        cabin = Material("cabin");
        printed = Material("cabin", ("has_art", true));
        display = Material("screen", ("page_0", screens.Picture(0)), ("page_1", screens.Picture(1)), ("page_2", screens.Picture(2)), ("page_3", screens.Picture(3)));
        hudGlass = Material("cockpit_glass", ("picture", headUp.GetTexture()), ("head_up", true));
        canopy = Material("canopy_glass");
        leftGlove = Material("glove");
        rightGlove = Material("glove");
        canopy.RenderPriority = 1;
        hudGlass.RenderPriority = 2;

        var p = new CockpitParts();
        Part(this, p.Body, cabin);
        Part(this, p.Printed, printed);
        Part(this, p.Screens, display);
        Part(this, p.HudGlass, hudGlass, false);
        Part(this, p.Canopy, canopy, false);
        p.Art.Draw(this, picture => printed.SetShaderParameter("art", picture));

        stick = Stick(out trigger);
        throttle = Throttle();
        lever = GearLever();
        lightSwitch = SwitchLever(CockpitParts.Panel, CockpitParts.LightSwitch);
        speedNeedle = Needle(CockpitParts.Speedometer, 0.90f, 0.0015f);
        altNeedle = Needle(CockpitParts.Altimeter, 0.60f, 0.0024f);
        longNeedle = Needle(CockpitParts.Altimeter, 0.90f, 0.0013f);
        GearLamps();

        (stickPose, triggerPose, thumbPose) = StickPoses();
        (throttlePose, brakePose) = ThrottlePoses();
        pinchPose = Pinch();
        pointPose = Point();
        Glove(leftGlove, true);
        Glove(rightGlove, false);
    }

    /// <summary>Colors of the gloves: fabric and leather (linear).</summary>
    public void SetGloves(Color fabric, Color leather)
    {
        foreach (ShaderMaterial m in new[] { leftGlove, rightGlove })
        {
            m.SetShaderParameter("fabric", new Vector3(fabric.R, fabric.G, fabric.B));
            m.SetShaderParameter("leather", new Vector3(leather.R, leather.G, leather.B));
        }
    }

    // ------------------------------------------------------------------ building

    private ShaderMaterial Material(string shader, params (string Name, Variant Value)[] values)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{shader}.gdshader") };
        m.SetShaderParameter("noise_map", Noise.Texture);
        foreach (var (name, value) in values) m.SetShaderParameter(name, value);
        materials.Add(m);
        return air.Register(m);
    }

    private MeshInstance3D Part(Node3D parent, PartWriter w, ShaderMaterial m, bool shadow = true)
    {
        var node = new MeshInstance3D { Mesh = w.Out.Build(), MaterialOverride = m, CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off };
        parent.AddChild(node);
        parts.Add(node);
        triangles.Add((parent == this ? $"part {parts.Count}" : parent.Name, w.Out.Triangles));
        return node;
    }

    private float rain, helmet;
    private double blown;
    /// <summary>How far the cockpit is seen through, 0 to 1.</summary>
    public float Helmet
    {
        set
        {
            if (Math.Abs(value - helmet) < 0.0005f) return;
            helmet = value;
            foreach (ShaderMaterial m in materials) m.SetShaderParameter("helmet", value);
        }
    }
    /// <summary>Drops on the canopy: 0 = dry.</summary>
    public float Rain
    {
        set
        {
            rain = value;
            canopy.SetShaderParameter("rain", value);
        }
    }

    /// <summary>Lets the wind push the drops back over the glass.</summary>
    public void BlowDrops(double speed, double dt)
    {
        if (rain <= 0) return;
        blown = (blown + dt * (0.05 + Math.Min(speed, 320) * 0.0045)) % 60;
        canopy.SetShaderParameter("blown", (float)blown);
    }

    private readonly List<(string, int)> triangles = new();
    /// <summary>For measuring: how many triangles each part has, and switching all of them off.</summary>
    public string Census => string.Join(", ", triangles) + $", hand {Hand.Mesh.SurfaceGetArrayIndexLen(0) / 3}";
    public bool Drawn { set => parts.ForEach(p => p.Visible = value); }

    private Node3D Pivot(Transform3D at, Node3D? parent = null)
    {
        var node = new Node3D { Transform = at };
        (parent ?? this).AddChild(node);
        return node;
    }

    private void Glove(ShaderMaterial m, bool isLeft)
    {
        var node = new MeshInstance3D { Name = isLeft ? "LeftHand" : "RightHand", Mesh = Hand.Mesh, MaterialOverride = m };
        AddChild(node);
        parts.Add(node);
    }

    private Node3D Stick(out Node3D triggerNode)
    {
        Node3D pivot = Pivot(new Transform3D(Basis.Identity, CockpitParts.StickBase));
        Look grip = Look.Grey(0.020f, Stuff.Rubber), hard = Look.Grey(0.030f, Stuff.Plastic), steel = Look.Grey(0.45f, Stuff.Metal);
        var w = new PartWriter();
        // Rubber boot, then a molded grip with finger ridges and a wide head for the thumb.
        w.Round(new[] { (0.036f, 0.001f), (0.035f, 0.007f), (0.029f, 0.009f), (0.030f, 0.014f), (0.023f, 0.017f), (0.024f, 0.022f), (0.017f, 0.026f), (0.015f, 0.034f), (0f, 0.034f) }, 32, Look.Grey(0.015f, Stuff.Rubber));
        float Shape(Vector3 q)
        {
            float t = Mathf.Clamp((q.Y - 0.045f) / 0.105f, 0, 1);
            var flat = new Vector3(q.X * 1.12f, q.Y, (q.Z + 0.004f * Mathf.Sin(t * 5.5f)) * 0.90f);
            float d = Sculpt.Rod(flat, new Vector3(0, 0.045f, 0.001f), new Vector3(0, 0.138f, 0), 0.0165f, 0.0175f);
            d += 0.0009f * Mathf.Sin((q.Y - 0.05f) * 285) * Mathf.Clamp(-q.Z * 90, 0, 1);
            d = Sculpt.Smin(d, Sculpt.Box(q - new Vector3(0, 0.044f, 0.002f), new Vector3(0.021f, 0.006f, 0.022f), 0.005f), 0.008f);
            Vector3 head = new Basis(Vector3.Right, -0.42f) * (q - new Vector3(-0.001f, 0.153f, -0.003f));
            return Sculpt.Smin(d, Sculpt.Box(head, new Vector3(0.0205f, 0.0135f, 0.0235f), 0.009f), 0.012f);
        }
        w.Sculpted(Shape, new Aabb(new Vector3(-0.036f, 0.030f, -0.042f), new Vector3(0.074f, 0.152f, 0.088f)), 0.0032f, grip);
        // Thumb controls on the head, which faces up and back.
        Transform3D top = new(new Basis(Vector3.Right, 0.42f), new Vector3(-0.001f, 0.153f, -0.003f));
        w.Place(top * new Transform3D(Basis.Identity, new Vector3(0, 0.0125f, -0.008f)));
        w.Round(new[] { (0.0060f, 0f), (0.0060f, 0.0015f), (0.0035f, 0.0030f), (0.0048f, 0.0060f), (0.0040f, 0.0078f), (0f, 0.0070f) }, 16, hard, true);
        w.Place(top * new Transform3D(Basis.Identity, new Vector3(-0.0115f, 0.0118f, 0.006f)));
        w.Round(new[] { (0.0048f, 0f), (0.0048f, 0.0022f), (0.0038f, 0.0032f), (0f, 0.0034f) }, 16, new Look(new Color(0.50f, 0.02f, 0.012f), Stuff.Plastic));
        w.Place(top * new Transform3D(Basis.Identity, new Vector3(0.0105f, 0.0118f, 0.007f)));
        w.Round(new[] { (0.0040f, 0f), (0.0040f, 0.0024f), (0.0030f, 0.0036f), (0f, 0.0038f) }, 12, steel, true);
        w.Place(new Vector3(-0.0195f, 0.142f, 0.004f), 0, 0, 1.35f);
        w.Round(new[] { (0.0042f, 0f), (0.0042f, 0.0030f), (0.0032f, 0.0042f), (0f, 0.0044f) }, 14, steel, true);
        Part(pivot, w, cabin);

        triggerNode = Pivot(new Transform3D(Basis.Identity, new Vector3(0, 0.145f, -0.0205f)), pivot);
        var t = new PartWriter();
        t.Tube(s => new Vector3(0, -s * 0.030f, -0.0065f - 0.0035f * Mathf.Sin(s * 3.1f) + s * s * 0.002f), 12, 0.0026f, 0.0038f, 10, steel);
        Part(triggerNode, t, cabin);
        return pivot;
    }

    private Node3D Throttle()
    {
        Node3D pivot = Pivot(new Transform3D(Basis.Identity, CockpitParts.ThrottleBase));
        Look grip = Look.Grey(0.022f, Stuff.Rubber), hard = Look.Grey(0.035f, Stuff.Plastic), steel = Look.Grey(0.45f, Stuff.Metal);
        Vector3 axis = new(-Mathf.Cos(ThrottleTilt), -Mathf.Sin(ThrottleTilt), 0), middle = new(0, ThrottleHeight, 0);
        float Shape(Vector3 q)
        {
            Vector3 a = middle - axis * 0.046f, b = middle + axis * 0.044f;
            float d = Sculpt.Rod(q, a, b, 0.0195f, 0.0170f);
            // The inner end is a block with switches for the thumb.
            Vector3 k = new Basis(Vector3.Back, ThrottleTilt).Inverse() * (q - (a - axis * 0.004f));
            d = Sculpt.Smin(d, Sculpt.Box(k, new Vector3(0.0125f, 0.0200f, 0.0235f), 0.008f), 0.010f);
            return Sculpt.Smin(d, Sculpt.Rod(q, middle + axis * 0.012f, new Vector3(0, 0.012f, 0.002f), 0.0135f, 0.0085f), 0.014f);
        }
        var w = new PartWriter();
        w.Sculpted(Shape, new Aabb(new Vector3(-0.075f, 0.002f, -0.040f), new Vector3(0.150f, 0.150f, 0.080f)), 0.0032f, grip);
        w.Box(new Vector3(0, 0.006f, 0), new Vector3(0.012f, 0.016f, 0.030f), 0.002f, steel);
        // Switches on the inner face.
        Transform3D face = new Transform3D(new Basis(Vector3.Back, ThrottleTilt - Mathf.Pi / 2), middle - axis * 0.0625f);
        w.Place(face * new Transform3D(Basis.Identity, new Vector3(0, -0.0006f, 0.010f)));
        w.Round(new[] { (0.0052f, 0f), (0.0052f, 0.0016f), (0.0030f, 0.0032f), (0.0046f, 0.0062f), (0f, 0.0070f) }, 14, hard, true);
        w.Place(face * new Transform3D(Basis.Identity, new Vector3(0, 0.0004f, -0.008f)));
        w.Box(Vector3.Zero, new Vector3(0.009f, 0.0056f, 0.012f), 0.0014f, steel);
        Part(pivot, w, cabin);
        return pivot;
    }

    private Node3D GearLever()
    {
        Vector2 at = CockpitParts.GearLever;
        Node3D pivot = Pivot(CockpitParts.Panel.Frame * new Transform3D(Basis.Identity, new Vector3(at.X, at.Y, 0)));
        var w = new PartWriter();
        w.Rod(new Vector3(0, 0, -0.002f), new Vector3(0, 0, 0.040f), 0.0032f, Look.Grey(0.5f, Stuff.Metal));
        // A small clear-red wheel, so the hand knows it without looking.
        w.Place(new Vector3(-0.0075f, 0, 0.044f), 0, 0, -Mathf.Pi / 2);
        w.Round(new[] { (0f, 0f), (0.0085f, 0f), (0.0125f, 0.002f), (0.0140f, 0.005f), (0.0140f, 0.010f), (0.0125f, 0.013f), (0.0085f, 0.015f), (0f, 0.015f) }, 30, new Look(new Color(0.55f, 0.025f, 0.015f), Stuff.Plastic));
        Part(pivot, w, cabin);
        return pivot;
    }

    private Node3D SwitchLever(Plate plate, Vector2 at)
    {
        Node3D pivot = Pivot(plate.Frame * new Transform3D(Basis.Identity, new Vector3(at.X, at.Y, 0.003f)));
        var w = new PartWriter();
        Look steel = Look.Grey(0.5f, Stuff.Metal);
        w.Rod(Vector3.Zero, new Vector3(0, 0, 0.018f), 0.0017f, steel, 8);
        w.Rod(new Vector3(0, 0, 0.013f), new Vector3(0, 0, 0.025f), 0.0031f, steel, 12);
        Part(pivot, w, cabin);
        return pivot;
    }

    private Node3D Needle(Vector2 at, float length, float width)
    {
        float r = CockpitParts.DialRadius * length, z = 0.0016f + width;
        Node3D pivot = Pivot(CockpitParts.Panel.Frame * new Transform3D(Basis.Identity, new Vector3(at.X, at.Y, z)));
        var w = new PartWriter();
        w.Box(new Vector3(0, r * 0.42f, 0), new Vector3(width, r * 1.16f, 0.0006f), 0.0002f, Look.Grey(0.85f, Stuff.Plastic));
        w.Place(Vector3.Zero, Mathf.Pi / 2);
        w.Round(new[] { (0.0036f, 0f), (0.0036f, 0.0010f), (0f, 0.0014f) }, 16, Look.Grey(0.03f, Stuff.Plastic));
        Part(pivot, w, cabin);
        return pivot;
    }

    /// <summary>Three green lights that glow when each wheel is down.</summary>
    private void GearLamps()
    {
        Node3D pivot = Pivot(CockpitParts.Panel.Frame);
        Vector2[] at = { new(-0.142f, -0.068f), new(-0.153f, -0.098f), new(-0.131f, -0.098f) };
        for (int i = 0; i < 3; i++)
        {
            var w = new PartWriter();
            w.Place(new Vector3(at[i].X, at[i].Y, 0), Mathf.Pi / 2);
            w.Round(new[] { (0.0062f, 0f), (0.0062f, 0.0030f), (0.0050f, 0.0036f), (0.0040f, 0.0050f), (0f, 0.0062f) }, 18, new Look(new Color(0.02f, 0.10f, 0.03f), Stuff.Plastic));
            Part(pivot, w, gearLamps[i] = Material("cabin"));
        }
    }
}
