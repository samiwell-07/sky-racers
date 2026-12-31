using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// The hangar: one jet under long lamps, with the evening sun coming through the open door. It has
/// its own small world, so the big one can rest while you paint.
/// </summary>
public sealed partial class HangarView : SubViewportContainer
{
    // Inside sizes in meters; the door is at -Z.
    private const float HalfWidth = 26, HalfDepth = 30, Wall = 8.5f, Roof = 13.5f, LampHeight = 10.6f;

    private readonly SubViewport port;
    private readonly AirView air;
    private readonly Node3D hall = new();
    private readonly Camera3D camera;
    private JetModel? jet, mirrored;
    private readonly Node3D ladder = new();
    /// <summary>Big jets are seen with a wider lens, because the walls leave no room to step back.</summary>
    private float lens = 1;
    private Aircraft? pose;
    private float yaw = 0.75f, pitch = 0.16f, distance = 25.5f, idle = 10;

    public HangarView()
    {
        Name = "Hangar";
        Stretch = true;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Pass;
        port = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible, HandleInputLocally = false };
        AddChild(port);
        air = new AirView(null!);
        port.AddChild(air);
        air.SetTime(16.9);
        air.Sun.DirectionalShadowMaxDistance = 75;
        // The door looks a little past the sun, so the light falls across the jet.
        Vector3 s = air.SunDirection;
        hall.Rotation = new Vector3(0, Mathf.Atan2(-s.X, -s.Z) + 0.42f, 0);
        port.AddChild(hall);
        air.Indoors(new Vector3(0.40f, 0.39f, 0.37f), -hall.Basis.Z, 1.25f);
        hall.AddChild(ladder);
        hall.AddChild(camera = new Camera3D { Fov = 34, Near = 0.3f, Far = 24000, Current = true });
        Build();
    }

    /// <summary>Puts a jet with this paint in the hangar.</summary>
    public void Show(string id, JetLook look)
    {
        jet?.Free();
        mirrored?.Free();
        JetDefinition def = JetCatalog.Get(id);
        pose = new Aircraft(def);
        pose.Reset(new Vec3(), new Quat(), 0, 0, true);
        foreach (bool below in new[] { false, true })
        {
            JetModel m = JetBuilder.Build(def, look, air);
            var stand = new Node3D { Scale = new Vector3(1, below ? -1 : 1, 1) };
            stand.AddChild(m.Root);
            m.Root.Position = new Vector3(0, (float)pose.GearHeight, 0.8f);
            m.Root.TreeExited += stand.QueueFree;
            hall.AddChild(stand);
            m.Pose(pose, 1);
            if (below)
            {
                NoShadow(m.Root);
                mirrored = m;
            }
            else jet = m;
        }
        lens = Mathf.Clamp(Mathf.Max(jet!.Size.Z, jet.Size.X * 1.15f) / 16.5f, 0.9f, 1.95f);
        CanopyShape c = JetDesign.Get(id).Canopy;
        float sill = (float)(pose.GearHeight + c.Y);
        ladder.Position = new Vector3(0, 0, 0.8f + (float)JetDesign.Get(id).Z(c.Peak) + 0.5f);
        ladder.Scale = new Vector3(1, sill / 2.65f, 1);
    }

    private static void NoShadow(Node n)
    {
        if (n is GeometryInstance3D g) g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (Node c in n.GetChildren()) NoShadow(c);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && (m.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0)
        {
            Turn(m.Relative * 0.006f);
            AcceptEvent();
        }
        else if (e is InputEventMouseButton { Pressed: true } b && b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            distance = Mathf.Clamp(distance * (((InputEventMouseButton)e).ButtonIndex == MouseButton.WheelUp ? 0.92f : 1.08f), 12, 27);
            AcceptEvent();
        }
    }

    private void Turn(Vector2 by)
    {
        yaw -= by.X;
        pitch = Mathf.Clamp(pitch + by.Y, 0.03f, 0.55f);
        idle = 0;
    }

    public override void _Process(double dt)
    {
        if (!IsVisibleInTree()) return;
        foreach (int id in Input.GetConnectedJoypads())
        {
            var stick = new Vector2(Input.GetJoyAxis(id, JoyAxis.RightX), Input.GetJoyAxis(id, JoyAxis.RightY));
            if (stick.Length() > 0.2f) Turn(stick * (float)dt * -2);
        }
        // Left alone, the view drifts around the jet.
        idle += (float)dt;
        if (idle > 4) yaw += (float)dt * 0.10f * Mathf.Min(1, (idle - 4) / 2);
        var target = new Vector3(0, 2.3f, 0);
        Vector3 at = target + new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), -Mathf.Cos(yaw) * Mathf.Cos(pitch)) * distance;
        // Never through a wall; toward the door there is no wall.
        at.X = Mathf.Clamp(at.X, -HalfWidth + 1, HalfWidth - 1);
        at.Z = Mathf.Min(at.Z, HalfDepth - 1);
        // The jet stands in the free part of the screen, beside the list.
        camera.Fov = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(17)) * lens));
        camera.HOffset = -0.175f * lens * at.DistanceTo(target);
        camera.LookAtFromPosition(hall.ToGlobal(at), hall.ToGlobal(target), Vector3.Up);
    }

    // ------------------------------------------------------------------ the building

    private ShaderMaterial Surface(bool floor)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/hall.gdshader") };
        m.SetShaderParameter("noise_map", Noise.Texture);
        m.SetShaderParameter("floor_part", floor);
        return air.Register(m);
    }

    private static Color Grey(float v) => new(v, v, v);

    private static void Block(MeshWriter w, Vector3 at, Vector3 size, Color c, float turn = 0)
    {
        Vector3 h = size / 2;
        var t = new Transform3D(new Basis(Vector3.Up, turn), at);
        w.Box(stackalloc[] { t * new Vector3(-h.X, -h.Y, -h.Z), t * new Vector3(h.X, -h.Y, -h.Z), t * new Vector3(h.X, -h.Y, h.Z), t * new Vector3(-h.X, -h.Y, h.Z), t * new Vector3(-h.X, h.Y, -h.Z), t * new Vector3(h.X, h.Y, -h.Z), t * new Vector3(h.X, h.Y, h.Z), t * new Vector3(-h.X, h.Y, h.Z) }, c);
    }

    private void Build()
    {
        var floor = new MeshWriter();
        void Tile(float x0, float z0, float x1, float z1, float y, Color c) => floor.Quad(new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1), c, new Vector3((x0 + x1) / 2, y - 1, (z0 + z1) / 2));
        Tile(-HalfWidth, -HalfDepth, HalfWidth, HalfDepth, 0, Grey(0.23f));
        var yellow = new Color(0.62f, 0.40f, 0.03f);
        // Lead-in line, and a box to park in.
        Tile(-0.09f, -HalfDepth, 0.09f, 12, 0.004f, yellow);
        foreach (int s in new[] { -1, 1 }) Tile(s * 9 - 0.08f, -12, s * 9 + 0.08f, 13, 0.004f, yellow);
        Tile(-9, 12.9f, 9, 13.06f, 0.004f, yellow);
        for (int i = 0; i < 36; i++) Tile(-HalfWidth + i * 1.42f, -HalfDepth + 0.2f, -HalfWidth + i * 1.42f + 0.7f, -HalfDepth + 0.75f, 0.004f, i % 2 == 0 ? yellow : Grey(0.02f));
        hall.AddChild(new MeshInstance3D { Mesh = floor.Build(Surface(true)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        var w = new MeshWriter();
        Vector3 inside = new(0, 4, 0);
        Color wall = new(0.20f, 0.215f, 0.225f), low = new(0.055f, 0.085f, 0.12f), steel = Grey(0.10f);
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color) => w.Quad(a, b, c, d, color, (a + b + c + d) / 4 * 2 - inside);
        foreach (int s in new[] { -1, 1 })
        {
            // Walls: dark below, light above; posts between the sheets.
            Face(new(s * HalfWidth, 0, -HalfDepth), new(s * HalfWidth, 0, HalfDepth), new(s * HalfWidth, 2.2f, HalfDepth), new(s * HalfWidth, 2.2f, -HalfDepth), low);
            Face(new(s * HalfWidth, 2.2f, -HalfDepth), new(s * HalfWidth, 2.2f, HalfDepth), new(s * HalfWidth, Wall, HalfDepth), new(s * HalfWidth, Wall, -HalfDepth), wall);
            for (int i = 0; i <= 10; i++) Block(w, new Vector3(s * (HalfWidth - 0.2f), Wall / 2, -HalfDepth + i * 6), new Vector3(0.4f, Wall, 0.32f), steel);
            Block(w, new Vector3(s * (HalfWidth - 0.1f), 2.2f, 0), new Vector3(0.16f, 0.12f, HalfDepth * 2), new Color(0.6f, 0.3f, 0.04f));
        }
        Face(new(-HalfWidth, 0, HalfDepth), new(HalfWidth, 0, HalfDepth), new(HalfWidth, 2.2f, HalfDepth), new(-HalfWidth, 2.2f, HalfDepth), low);
        Face(new(-HalfWidth, 2.2f, HalfDepth), new(HalfWidth, 2.2f, HalfDepth), new(HalfWidth, Roof, HalfDepth), new(-HalfWidth, Roof, HalfDepth), wall);
        const int arcs = 10;
        Vector3 Arc(int i, float z, float drop = 0)
        {
            float a = Mathf.Pi * i / arcs;
            return new Vector3(-Mathf.Cos(a) * HalfWidth, Wall + Mathf.Sin(a) * (Roof - Wall) - drop, z);
        }
        for (int i = 0; i < arcs; i++) Face(Arc(i, -HalfDepth), Arc(i + 1, -HalfDepth), Arc(i + 1, HalfDepth), Arc(i, HalfDepth), Grey(0.13f));
        for (int k = 0; k <= 10; k++)
        {
            // Trusses: two curved beams with a zigzag between them.
            float z = -HalfDepth + k * 6;
            for (int i = 0; i < arcs; i++)
            {
                w.Beam(Arc(i, z, 0.12f), Arc(i + 1, z, 0.12f), 0.22f, steel);
                w.Beam(Arc(i, z, 0.95f), Arc(i + 1, z, 0.95f), 0.16f, steel);
                w.Beam(Arc(i, z, 0.95f), Arc(i + 1, z, 0.12f), 0.09f, steel);
            }
        }
        // Lamps; alpha 0 makes them glow.
        foreach (int k in new[] { -1, 0, 1 })
        {
            for (int j = 0; j < 5; j++)
            {
                float z = -16 + j * 8;
                Block(w, new Vector3(k * 14, LampHeight + 0.14f, z), new Vector3(0.75f, 0.2f, 5.6f), steel);
                Block(w, new Vector3(k * 14, LampHeight, z), new Vector3(0.55f, 0.1f, 5.4f), new Color(1, 0.96f, 0.88f, 0));
            }
        }
        // Sliding doors, pushed aside.
        foreach (int s in new[] { -1, 1 }) for (int i = 0; i < 2; i++) Block(w, new Vector3(s * (HalfWidth - 1.6f + i * 0.4f), Wall / 2, -HalfDepth - 0.3f - i * 0.3f), new Vector3(3.2f, Wall, 0.22f), new Color(0.16f, 0.18f, 0.20f));
        Things(w);
        var steps = new MeshWriter();
        Ladder(steps);
        ladder.AddChild(new MeshInstance3D { Mesh = steps.Build(Surface(false)), CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided });
        hall.AddChild(new MeshInstance3D { Mesh = w.Build(Surface(false)), CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided });

        // The apron and the grass outside.
        var outside = new MeshWriter();
        void Ground(float x0, float z0, float x1, float z1, float y, Color c) => outside.Quad(new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1), c, new Vector3((x0 + x1) / 2, y - 1, (z0 + z1) / 2));
        Ground(-2600, -5000, 2600, -HalfDepth, -0.12f, new Color(0.10f, 0.115f, 0.045f));
        Ground(-90, -190, 90, -HalfDepth, -0.05f, Grey(0.16f));
        hall.AddChild(new MeshInstance3D { Mesh = outside.Build(Surface(false)), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        Badge();
    }

    /// <summary>Tool cabinets, boxes and barrels.</summary>
    private static void Things(MeshWriter w)
    {
        Color red = new(0.38f, 0.025f, 0.018f), dark = Grey(0.045f), wood = new(0.26f, 0.17f, 0.085f), green = new(0.075f, 0.10f, 0.05f), yellow = new(0.60f, 0.38f, 0.03f);
        for (int i = 0; i < 3; i++)
        {
            float z = 9 + i * 2.1f;
            Block(w, new Vector3(-24.4f, 0.75f, z), new Vector3(0.9f, 1.3f, 1.8f), red);
            for (int k = 0; k < 5; k++) Block(w, new Vector3(-23.94f, 0.3f + k * 0.24f, z), new Vector3(0.03f, 0.03f, 1.5f), Grey(0.4f));
            Block(w, new Vector3(-24.4f, 1.43f, z), new Vector3(0.96f, 0.05f, 1.86f), dark);
        }
        (float X, float Z, float S, float Turn)[] crates = { (22.6f, 19, 1.7f, 0.1f), (22.8f, 21.3f, 1.4f, -0.2f), (20.6f, 20.4f, 1.3f, 0.5f), (22.7f, 19.1f, 1.2f, 0.4f) };
        for (int i = 0; i < crates.Length; i++)
        {
            var (x, z, s, turn) = crates[i];
            float y = i == 3 ? 1.7f + s / 2 : s / 2;
            Block(w, new Vector3(x, y, z), new Vector3(s, s, s), i % 2 == 0 ? wood : green, turn);
            foreach (float k in new[] { -0.42f, 0.42f }) Block(w, new Vector3(x, y + k * s, z), new Vector3(s * 1.03f, s * 0.09f, s * 1.03f), i % 2 == 0 ? wood * 0.6f : dark, turn);
        }
        for (int i = 0; i < 4; i++)
        {
            Vector3 at = new(23.9f - i % 2 * 0.95f, 0, 8.2f + i / 2 * 0.95f);
            for (int j = 0; j < 14; j++)
            {
                float a = j * Mathf.Tau / 14, b = (j + 1) * Mathf.Tau / 14;
                Vector3 p = at + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 0.42f, q = at + new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b)) * 0.42f, up = new(0, 1.15f, 0);
                Color c = i == 1 ? yellow : new Color(0.03f, 0.08f, 0.17f);
                w.Quad(p, q, q + up, p + up, c, at + up / 2);
                w.Triangle(p + up, q + up, at + up, c * 0.8f, at);
            }
        }
    }

    /// <summary>A boarding ladder on wheels beside the cockpit.</summary>
    private static void Ladder(MeshWriter w)
    {
        Color yellow = new(0.60f, 0.38f, 0.03f);
        Vector3 foot = new(-4.6f, 0.1f, 0), top = new(-2.3f, 2.9f, 0);
        foreach (float s in new[] { -0.38f, 0.38f })
        {
            w.Beam(foot + new Vector3(0, 0, s), top + new Vector3(0, 0, s), 0.09f, yellow);
            w.Beam(top + new Vector3(0, 0, s), new Vector3(top.X, 0.1f, top.Z + s), 0.08f, yellow);
            w.Beam(foot + new Vector3(0, 0.9f, s), top + new Vector3(0, 0.9f, s), 0.05f, yellow);
            w.Beam(top + new Vector3(0, 0, s), top + new Vector3(0, 0.9f, s), 0.05f, yellow);
        }
        for (int i = 1; i <= 9; i++) Block(w, foot.Lerp(top, i / 9f), new Vector3(0.3f, 0.04f, 0.76f), Grey(0.3f));
    }

    /// <summary>The team's name, large on the back wall.</summary>
    private void Badge()
    {
        var text = new Label3D { Text = "SKY RACERS", Font = Ui.Slanted, FontSize = 220, PixelSize = 0.0125f, Modulate = new Color(0.52f, 0.52f, 0.50f), OutlineSize = 0, Position = new Vector3(0, 7.2f, HalfDepth - 0.06f), Rotation = new Vector3(0, Mathf.Pi, 0), Shaded = false, DoubleSided = false };
        hall.AddChild(text);
    }
}
