using System;
using Godot;

namespace SkyRacers;

/// <summary>
/// The fixed parts of the cockpit. Meters from the pilot's eyes: right +X, up +Y, forward -Z.
/// </summary>
public sealed class CockpitParts
{
    public readonly PartWriter Body = new(), Printed = new(), Screens = new(), HudGlass = new(), Canopy = new();
    public readonly CockpitArt Art = new();

    public static readonly Plate Panel = new() { Frame = Facing(new Vector3(0, -0.335f, -0.600f), -8), Size = new Vector2(0.74f, 0.32f), Pixels = new Rect2(4, 4, 1200, 519) };
    public static readonly Plate Left = new() { Frame = Facing(new Vector3(-0.325f, ConsoleY, -0.27f), -90), Size = new Vector2(0.20f, 0.62f), Pixels = new Rect2(1212, 4, 320, 992) };
    public static readonly Plate Right = new() { Frame = Facing(new Vector3(0.325f, ConsoleY, -0.27f), -90), Size = new Vector2(0.20f, 0.62f), Pixels = new Rect2(1540, 4, 320, 992) };

    public const float ConsoleY = -0.345f, RailX = 0.455f, RailY = -0.105f;
    /// <summary>Where the moving parts are fixed.</summary>
    public static readonly Vector3 StickBase = new(0.292f, ConsoleY, -0.492f), ThrottleBase = new(-0.292f, ConsoleY, -0.47f);
    public static readonly Vector2 GearLever = new(-0.106f, -0.085f), LightSwitch = new(-0.196f, -0.092f), Speedometer = new(0.118f, -0.098f), Altimeter = new(0.206f, -0.098f);
    public static readonly Vector2 RadarButton = new(-0.165f, -0.0275f);
    public const float DialRadius = 0.036f;

    private static readonly Look Shell = Look.Grey(0.16f), Dark = Look.Grey(0.042f, Stuff.Plastic), Black = Look.Grey(0.018f, Stuff.Plastic), Steel = Look.Grey(0.48f, Stuff.Metal), Hood = Look.Grey(0.019f, Stuff.Cloth), Rubber = Look.Grey(0.018f, Stuff.Rubber);
    private static readonly Look RedPaint = new(new Color(0.42f, 0.018f, 0.012f)), YellowPaint = new(new Color(0.40f, 0.22f, 0.012f)), Cloth = new(new Color(0.088f, 0.102f, 0.062f), Stuff.Cloth);

    private static Transform3D Facing(Vector3 at, float degrees) => new(new Basis(Vector3.Right, Mathf.DegToRad(degrees)), at);

    public CockpitParts()
    {
        GlareShield();
        HeadUp();
        MainPanel();
        LeftConsole();
        RightConsole();
        Walls();
        Frame();
        SeatAndLegs();
    }

    // ------------------------------------------------------------------ small controls

    /// <summary>Puts the following shapes on a plate, with their Y axis standing out of it.</summary>
    private PartWriter On(Plate p, float x, float y, float z = 0, float turn = 0) =>
        Body.Place(p.Frame * new Transform3D(new Basis(Vector3.Back, turn) * new Basis(Vector3.Right, Mathf.Pi / 2), new Vector3(x, y, z)));

    /// <summary>Same, but keeping the plate's own axes.</summary>
    private PartWriter Flat(Plate p, float x, float y, float z = 0) => Body.Place(p.Frame * new Transform3D(Basis.Identity, new Vector3(x, y, z)));

    private void Knob(Plate p, float x, float y, float r, float h, float turn, string name, int ticks = 7)
    {
        Art.Shade(p, x, y, r * 2, r * 2);
        Art.Ticks(p, x, y, r + 0.0022f, ticks);
        Art.Text(p, x, y - r - 0.0072f, name);
        On(p, x, y, 0, turn);
        Body.Round(new[] { (r * 1.12f, 0f), (r * 1.12f, h * 0.18f), (r, h * 0.26f), (r * 0.94f, h * 0.9f), (r * 0.8f, h), (0f, h) }, 28, Dark, true);
        // The white pointer line on top.
        Body.Box(new Vector3(0, h, -r * 0.45f), new Vector3(0.0011f, 0.0008f, r * 0.75f), 0.0002f, Look.Grey(0.7f, Stuff.Plastic));
    }

    private void Switch(Plate p, float x, float y, bool up, string name, string top = "ON", string bottom = "OFF")
    {
        Art.Shade(p, x, y, 0.011f, 0.011f);
        Art.Text(p, x, y + 0.0165f, top, 0.0034f);
        Art.Text(p, x, y - 0.0165f, bottom, 0.0034f);
        Art.Text(p, x, y - 0.0225f, name);
        On(p, x, y);
        Body.Round(new[] { (0.0062f, 0f), (0.0062f, 0.0016f), (0.0048f, 0.0024f), (0.0048f, 0.0042f), (0.0036f, 0.0052f), (0f, 0.0052f) }, 6, Steel);
        Vector3 tip = new(0, 0.018f, up ? -0.0075f : 0.0075f);
        Body.Rod(new Vector3(0, 0.003f, 0), tip * 0.75f, 0.0013f, Steel, 8);
        Body.Rod(tip * 0.6f, tip, 0.0024f, Steel, 10);
    }

    private void Guarded(Plate p, float x, float y, string name)
    {
        Art.Shade(p, x, y, 0.016f, 0.026f);
        Art.Text(p, x, y - 0.020f, name);
        Flat(p, x, y);
        Body.Box(new Vector3(-0.0065f, 0, 0.007f), new Vector3(0.0016f, 0.026f, 0.014f), 0.0004f, RedPaint);
        Body.Box(new Vector3(0.0065f, 0, 0.007f), new Vector3(0.0016f, 0.026f, 0.014f), 0.0004f, RedPaint);
        Body.Box(new Vector3(0, 0.001f, 0.0145f), new Vector3(0.0146f, 0.024f, 0.0016f), 0.0004f, RedPaint);
    }

    private void Button(Plate p, float x, float y, float w, float h, float z = 0, Look? look = null)
    {
        Flat(p, x, y, z);
        Body.Box(new Vector3(0, 0, 0.0022f), new Vector3(w, h, 0.0044f), 0.0008f, look ?? Look.Grey(0.045f, Stuff.Plastic));
    }

    private void Screws(Plate p, float x, float y, float w, float h, float z = 0)
    {
        for (int k = 0; k < 4; k++)
        {
            On(p, x + (k % 2 == 0 ? -w : w) / 2, y + (k < 2 ? -h : h) / 2, z, k * 1.3f);
            Body.Round(new[] { (0.0024f, 0f), (0.0024f, 0.0007f), (0.0016f, 0.0012f), (0f, 0.0012f) }, 10, Look.Grey(0.2f, Stuff.Metal));
            Body.Box(new Vector3(0, 0.0012f, 0), new Vector3(0.0035f, 0.0002f, 0.0005f), 0.0001f, Black);
        }
    }

    /// <summary>A screen with a thick frame and buttons all around.</summary>
    private void Display(Plate p, float x, float y, float size, float bezel, int page, int buttons)
    {
        float outer = size + bezel * 2, mid = (size + bezel) / 2;
        Art.Shade(p, x, y, outer, outer, 0.9f);
        Flat(p, x, y);
        foreach (int s in new[] { -1, 1 })
        {
            Body.Box(new Vector3(s * mid, 0, 0.007f), new Vector3(bezel, outer, 0.014f), 0.0018f, Dark);
            Body.Box(new Vector3(0, s * mid, 0.007f), new Vector3(size + 0.003f, bezel, 0.0138f), 0.0012f, Dark);
            // The inner edge slopes down to the glass.
            Body.Box(new Vector3(s * (size / 2 - 0.0006f), 0, 0.006f), new Vector3(0.0022f, size, 0.009f), 0.0008f, Black with { Open = 0.6f });
            Body.Box(new Vector3(0, s * (size / 2 - 0.0006f), 0.006f), new Vector3(size, 0.0022f, 0.009f), 0.0008f, Black with { Open = 0.6f });
        }
        Screens.Place(p.Frame * new Transform3D(Basis.Identity, new Vector3(x, y, 0.0055f)));
        Screens.Picture(Vector3.Zero, size, size, CockpitScreens.Area(page), 0.9f);
        for (int i = 0; i < buttons; i++)
        {
            float at = (i - (buttons - 1) / 2f) * size / buttons * 0.92f;
            foreach (int s in new[] { -1, 1 })
            {
                Button(p, x + s * mid, y + at, bezel * 0.52f, 0.0105f, 0.0135f);
                Button(p, x + at, y + s * mid, 0.0105f, bezel * 0.52f, 0.0135f);
            }
        }
        Screws(p, x, y, outer - 0.007f, outer - 0.007f, 0.0138f);
    }

    // ------------------------------------------------------------------ front

    private void GlareShield()
    {
        (float Z, float Y)[] line = { (-0.566f, -0.166f), (-0.556f, -0.160f), (-0.548f, -0.148f), (-0.546f, -0.138f), (-0.552f, -0.130f), (-0.565f, -0.1265f), (-0.66f, -0.1255f), (-0.80f, -0.132f), (-0.95f, -0.146f), (-1.14f, -0.172f) };
        Vector3 At(float u, float v)
        {
            float k = v * (line.Length - 1), x = u * 2 - 1;
            int i = Math.Min((int)k, line.Length - 2);
            var (za, ya) = line[i];
            var (zb, yb) = line[i + 1];
            float z = Mathf.Lerp(za, zb, k - i), y = Mathf.Lerp(ya, yb, k - i), wide = Mathf.Lerp(0.415f, 0.33f, Mathf.Clamp((-z - 0.55f) / 0.6f, 0, 1));
            // Curves down at the sides, and its edge bends around the pilot.
            return new Vector3(x * wide, y - 0.045f * Mathf.Pow(Math.Abs(x), 5), z + 0.035f * Mathf.Pow(Math.Abs(x), 2.5f) * (1 - v));
        }
        Body.Place(Vector3.Zero);
        Body.Sheet(At, 34, line.Length - 1, Hood, p => p + new Vector3(0, 0.35f, 0.75f) - new Vector3(p.X, 0, 0));
        // Stitched seam along the edge and two lengthwise ones.
        for (int i = 0; i < 60; i++)
        {
            float u = (i + 0.5f) / 60;
            Vector3 a = At(u, 5.35f / 9), b = At(u + 0.008f, 5.35f / 9);
            Body.Rod(a + Vector3.Up * 0.0004f, b + Vector3.Up * 0.0004f, 0.0006f, Look.Grey(0.07f, Stuff.Cloth), 5);
        }
        // Warning lamps in the edge: the first row on the left, the second on the right.
        foreach (int s in new[] { -1, 1 })
        {
            var plate = new Plate { Frame = Facing(new Vector3(s * 0.158f, -0.149f, -0.5395f), -6) };
            Flat(plate, 0, 0, -0.005f);
            Body.Box(Vector3.Zero, new Vector3(0.118f, 0.032f, 0.012f), 0.0022f, Dark);
            Screens.Place(plate.Frame * new Transform3D(Basis.Identity, new Vector3(0, 0, 0.0014f)));
            Screens.Picture(Vector3.Zero, 0.108f, 0.027f, new Rect2(0.75f, s < 0 ? 0 : 0.25f, 0.25f, 0.25f));
        }
    }

    private void HeadUp()
    {
        const float half = 0.086f;
        Body.Place(new Vector3(0, -0.119f, -0.70f));
        Body.Box(new Vector3(0, 0, 0), new Vector3(0.150f, 0.030f, 0.190f), 0.006f, Dark);
        Body.Box(new Vector3(0, 0.0155f, 0.012f), new Vector3(0.112f, 0.004f, 0.118f), 0.0016f, Black);
        // The projector's lens.
        Body.Place(new Vector3(0, -0.1012f, -0.688f));
        Body.Round(new[] { (0.045f, 0f), (0.045f, 0.004f), (0.041f, 0.005f), (0.039f, 0.002f), (0f, 0.0035f) }, 36, Look.Grey(0.02f, Stuff.Metal));
        // The glass plate leans toward the pilot, held by two arms.
        Transform3D glass = Facing(new Vector3(0, -0.012f, -0.665f), 16);
        HudGlass.Place(glass);
        HudGlass.Picture(Vector3.Zero, half * 2, 0.196f, new Rect2(0, 0, 1, 1));
        foreach (int s in new[] { -1, 1 })
        {
            Body.Place(glass);
            Body.Box(new Vector3(s * (half + 0.003f), -0.030f, 0), new Vector3(0.0055f, 0.150f, 0.012f), 0.0014f, Dark);
            Body.Box(new Vector3(s * (half - 0.001f), 0.028f, 0), new Vector3(0.009f, 0.010f, 0.007f), 0.0014f, Dark);
            Body.Place(new Vector3(s * (half + 0.003f), -0.112f, -0.70f));
            Body.Box(Vector3.Zero, new Vector3(0.008f, 0.040f, 0.120f), 0.002f, Dark);
        }
    }

    private void MainPanel()
    {
        Plate p = Panel;
        Printed.Place(p.Frame);
        Printed.Picture(Vector3.Zero, p.Size.X, p.Size.Y, p.Area, 0.85f);
        const float screen = 0.150f, bezel = 0.0185f, y = 0.0660f;
        Display(p, -0.165f, y, screen, bezel, 0, 5);
        Display(p, 0.165f, y, screen, bezel, 1, 5);
        // Middle column: text screen, keypad, attitude.
        Art.Shade(p, 0, 0.092f, 0.124f, 0.122f, 0.9f);
        Flat(p, 0, 0.092f);
        Body.Box(new Vector3(0, 0, 0.009f), new Vector3(0.124f, 0.122f, 0.018f), 0.003f, Look.Grey(0.035f, Stuff.Plastic));
        Body.Box(new Vector3(0, 0.033f, 0.0182f), new Vector3(0.114f, 0.048f, 0.0016f), 0.0006f, Black);
        Screens.Place(p.Frame * new Transform3D(Basis.Identity, new Vector3(0, 0.125f, 0.0194f)));
        Screens.Picture(Vector3.Zero, 0.104f, 0.040f, new Rect2(0.75f, 0.5f, 0.25f, 0.5f));
        for (int i = 0; i < 12; i++) Button(p, (i % 4 - 1.5f) * 0.0265f, 0.0845f - i / 4 * 0.0195f, 0.0205f, 0.0145f, 0.0178f, Look.Grey(i % 4 == 3 ? 0.10f : 0.05f, Stuff.Plastic));
        Display(p, 0, -0.0490f, 0.100f, 0.012f, 2, 0);
        Knob(p, -0.044f, -0.128f, 0.0075f, 0.013f, 0.7f, "HSI", 9);
        Knob(p, 0.044f, -0.128f, 0.0075f, 0.013f, -0.5f, "CRS", 9);

        // Left: landing gear, lights.
        Art.Group(p, -0.123f, -0.090f, 0.084f, 0.116f, "LDG GEAR");
        Art.Text(p, GearLever.X, -0.044f, "UP", 0.005f);
        Art.Text(p, GearLever.X, -0.127f, "DOWN", 0.005f);
        Flat(p, GearLever.X, GearLever.Y);
        Body.Box(new Vector3(-0.0065f, 0, 0.002f), new Vector3(0.003f, 0.072f, 0.004f), 0.0008f, Steel);
        Body.Box(new Vector3(0.0065f, 0, 0.002f), new Vector3(0.003f, 0.072f, 0.004f), 0.0008f, Steel);
        Body.Box(new Vector3(0, 0, 0.0005f), new Vector3(0.010f, 0.072f, 0.001f), 0.0002f, Black with { Open = 0.4f });
        Art.Text(p, -0.142f, -0.056f, "NOSE", 0.0036f);
        Art.Text(p, -0.153f, -0.110f, "LEFT", 0.0036f);
        Art.Text(p, -0.131f, -0.110f, "RIGHT", 0.0036f);
        Art.Group(p, -0.210f, -0.090f, 0.080f, 0.116f, "EXT LIGHTS");
        Art.Shade(p, LightSwitch.X, LightSwitch.Y, 0.012f, 0.012f);
        Art.Text(p, LightSwitch.X, LightSwitch.Y + 0.020f, "ON", 0.0040f);
        Art.Text(p, LightSwitch.X, LightSwitch.Y - 0.020f, "OFF", 0.0040f);
        Art.Text(p, LightSwitch.X, LightSwitch.Y - 0.028f, "LAND", 0.0040f);
        On(p, LightSwitch.X, LightSwitch.Y);
        Body.Round(new[] { (0.0070f, 0f), (0.0070f, 0.0018f), (0.0054f, 0.0026f), (0.0054f, 0.0046f), (0f, 0.0050f) }, 6, Steel);
        Switch(p, -0.228f, LightSwitch.Y, true, "NAV");

        // Right: two gauges with real needles.
        foreach (Vector2 at in new[] { Speedometer, Altimeter })
        {
            Art.Shade(p, at.X, at.Y, DialRadius * 2.15f, DialRadius * 2.15f, 0.9f);
            On(p, at.X, at.Y);
            float r = DialRadius;
            Body.Round(new[] { (r + 0.0055f, 0f), (r + 0.0055f, 0.006f), (r + 0.004f, 0.0085f), (r + 0.001f, 0.0085f), (r - 0.0005f, 0.0040f) }, 44, Dark);
            Screws(p, at.X, at.Y, 0.0655f, 0.0655f);
        }
        Art.Dial(p, Speedometer.X, Speedometer.Y, DialRadius, "SPEED", "KM/H x100", 7, 2, 0.86f);
        Art.Dial(p, Altimeter.X, Altimeter.Y, DialRadius, "ALT", "100 M", 10, 1);
        Knob(p, 0.268f, -0.075f, 0.0075f, 0.012f, 0.4f, "BARO", 9);
        Knob(p, 0.268f, -0.118f, 0.0075f, 0.012f, -0.9f, "DIM", 9);
        foreach (int s in new[] { -1, 1 }) Screws(p, 0, 0, 0.610f, 0.300f);
        for (int i = 0; i < 4; i++) Guarded(p, s4(i), 0.118f - i % 2 * 0.052f, i switch { 0 => "MASTER ARM", 1 => "JETT", 2 => "FUEL", _ => "EPU" });
        static float s4(int i) => i < 2 ? -0.280f : 0.280f;
    }

    // ------------------------------------------------------------------ sides

    /// <summary>A plate of controls screwed onto a console.</summary>
    private void Module(Plate p, float y, float h, string name)
    {
        Printed.Place(p.Frame * new Transform3D(Basis.Identity, new Vector3(0, y, 0.0025f)));
        Rect2 a = p.Area;
        Printed.Picture(Vector3.Zero, p.Size.X - 0.014f, h - 0.004f, new Rect2(a.Position.X + a.Size.X * 0.035f, a.Position.Y + a.Size.Y * (0.5f - (y + h / 2 - 0.002f) / p.Size.Y), a.Size.X * 0.93f, a.Size.Y * (h - 0.004f) / p.Size.Y));
        Flat(p, 0, y);
        Body.Box(new Vector3(0, 0, 0.0008f), new Vector3(p.Size.X - 0.014f, h - 0.004f, 0.0030f), 0.0010f, Dark);
        Screws(p, 0, y, p.Size.X - 0.026f, h - 0.016f, 0.0025f);
        if (name.Length > 0) Art.Text(p, 0, y + h / 2 - 0.0085f, name, 0.0055f);
    }

    private void Console(int side)
    {
        float x = side * 0.325f;
        Body.Place(Vector3.Zero);
        Body.Box(new Vector3(x, ConsoleY - 0.20f, -0.17f), new Vector3(0.20f, 0.40f, 0.86f), 0.006f, Look.Grey(0.055f));
        // Its inner edge has a rail.
        Body.Box(new Vector3(side * 0.2275f, ConsoleY + 0.002f, -0.17f), new Vector3(0.007f, 0.010f, 0.86f), 0.002f, Look.Grey(0.03f, Stuff.Plastic));
    }

    private void LeftConsole()
    {
        Plate p = Left;
        Console(-1);
        float t = -(ThrottleBase.Z + 0.27f), x = ThrottleBase.X + 0.325f;
        Module(p, t, 0.215f, "");
        // The throttle's slot, its scale and friction wheel.
        Art.Fill(p, x, t, 0.014f, 0.176f, new Color(0.01f, 0.01f, 0.01f));
        string[] marks = { "IDLE", "", "MIL", "A/B" };
        for (int i = 0; i < 4; i++)
        {
            float y = t - 0.066f + i * 0.044f;
            Art.Line(p, x + 0.010f, y, x + 0.016f, y, 0.0009f, i == 3 ? CockpitArt.Yellow : null);
            if (marks[i].Length > 0) Art.Text(p, x + 0.028f, y, marks[i], 0.0052f, i == 3 ? CockpitArt.Yellow : null);
        }
        Flat(p, x, t);
        foreach (int s in new[] { -1, 1 }) Body.Box(new Vector3(s * 0.0085f, 0, 0.0036f), new Vector3(0.004f, 0.184f, 0.003f), 0.0008f, Rubber);
        Knob(p, -0.066f, t + 0.070f, 0.0105f, 0.018f, 0.9f, "FRICTION");
        Switch(p, -0.076f, t + 0.012f, true, "ENG L");
        Switch(p, -0.050f, t + 0.012f, true, "ENG R");
        Guarded(p, -0.063f, t - 0.052f, "FUEL CUT");
        float next = t - 0.1075f - 0.055f;
        Module(p, next, 0.110f, "RADIO");
        Knob(p, -0.060f, next + 0.010f, 0.011f, 0.017f, 0.3f, "VOL");
        Knob(p, 0.060f, next + 0.010f, 0.011f, 0.017f, -1.1f, "CHAN");
        for (int i = 0; i < 6; i++) Button(p, (i % 3 - 1) * 0.020f, next + 0.016f - i / 3 * 0.018f, 0.014f, 0.011f, 0.0025f);
        next -= 0.115f;
        Module(p, next, 0.120f, "TRIM");
        Knob(p, 0, next + 0.004f, 0.018f, 0.016f, 0, "RUDDER", 11);
        Switch(p, -0.062f, next + 0.004f, false, "AP", "HOLD", "OFF");
        Switch(p, 0.062f, next + 0.004f, true, "SAS");
    }

    private void RightConsole()
    {
        Plate p = Right;
        Console(1);
        float t = -(StickBase.Z + 0.27f);
        Module(p, t, 0.170f, "");
        Art.Shade(p, StickBase.X - 0.325f, t, 0.075f, 0.075f, 0.9f);
        Switch(p, 0.070f, t + 0.052f, true, "GEN 1");
        Switch(p, 0.070f, t - 0.006f, true, "GEN 2");
        Knob(p, 0.070f, t - 0.062f, 0.0095f, 0.015f, 0.6f, "TEMP");
        float next = t - 0.085f - 0.060f;
        Module(p, next, 0.120f, "INTERIOR LIGHTS");
        Knob(p, -0.060f, next + 0.004f, 0.0115f, 0.017f, 0.9f, "PANEL");
        Knob(p, 0, next + 0.004f, 0.0115f, 0.017f, 0.1f, "FLOOD");
        Knob(p, 0.060f, next + 0.004f, 0.0115f, 0.017f, -0.8f, "HUD");
        next -= 0.120f;
        Module(p, next, 0.120f, "OXYGEN");
        // A small pressure gauge and the green lever.
        Art.Dial(p, -0.052f, next, 0.024f, "O2", "BAR", 5, 40);
        On(p, -0.052f, next, 0.0025f);
        Body.Round(new[] { (0.027f, 0f), (0.027f, 0.004f), (0.0245f, 0.005f), (0.0235f, 0.001f) }, 32, Dark);
        Switch(p, 0.020f, next, true, "SUPPLY");
        Switch(p, 0.062f, next, true, "DILUTER", "100%", "NORM");
        // Oxygen hose along the wall.
        Vector3 Hose(float s) => new(0.402f - 0.03f * Mathf.Sin(s * 2.4f), ConsoleY + 0.02f + 0.05f * Mathf.Sin(s * Mathf.Pi), -0.30f + s * 0.42f);
        Body.Place(Vector3.Zero);
        Body.Tube(Hose, 60, 0.0125f, 0.0125f, 12, Look.Grey(0.03f, Stuff.Rubber), s => 1 + 0.09f * (float)((int)(s * 60) % 2));
    }

    private void Walls()
    {
        foreach (int side in new[] { -1, 1 })
        {
            Body.Place(Vector3.Zero);
            Vector3 Wall(float u, float v)
            {
                float z = Mathf.Lerp(-1.34f, 0.50f, u), wide = Width(z);
                return new Vector3(side * (wide - 0.045f * v * v), Mathf.Lerp(Rail(z) - 0.012f, ConsoleY - 0.02f, v), z);
            }
            Body.Sheet(Wall, 26, 5, Shell, q => new Vector3(-side, 0.2f, 0), (_, v) => 1 - 0.55f * v * v);
            // Ribs, a cable run, a grab handle and a small box with a hose clamp.
            for (int i = 0; i < 6; i++)
            {
                float u = 0.38f + i * 0.11f;
                Vector3 a = Wall(u, 0.02f), b = Wall(u, 0.98f), mid = (a + b) / 2;
                Body.Place(new Transform3D(new Basis(Vector3.Back, Mathf.Atan2(b.X - a.X, a.Y - b.Y)), mid));
                Body.Box(Vector3.Zero, new Vector3(0.016f, a.DistanceTo(b), 0.012f), 0.002f, Shell);
            }
            Body.Place(Vector3.Zero);
            foreach (float v in new[] { 0.30f, 0.38f, 0.44f }) Body.Tube(s => Wall(0.3f + s * 0.68f, v) - new Vector3(side * 0.011f, 0.004f * Mathf.Sin(s * 40), 0), 40, 0.0036f, 0.0036f, 7, Look.Grey(v > 0.4f ? 0.12f : 0.02f, Stuff.Rubber), null);
            Vector3 h0 = Wall(0.50f, 0.14f), h1 = Wall(0.57f, 0.14f), off = new(side * -0.026f, 0.004f, 0);
            Look handle = side < 0 ? YellowPaint : Look.Grey(0.03f, Stuff.Rubber);
            Body.Rod(h0, h0 + off, 0.0052f, handle);
            Body.Rod(h1, h1 + off, 0.0052f, handle);
            Body.Rod(h0 + off - new Vector3(0, 0, 0.004f), h1 + off + new Vector3(0, 0, 0.004f), 0.0068f, handle, 14);
        }
        // Front bulkhead and floor, almost black.
        Body.Place(Vector3.Zero);
        Look deep = Look.Grey(0.03f, Stuff.Paint, 0.35f);
        Body.Box(new Vector3(0, -0.60f, -0.66f), new Vector3(0.60f, 0.40f, 0.05f), 0.004f, deep);
        Body.Box(new Vector3(0, -0.80f, -0.20f), new Vector3(1.0f, 0.04f, 1.3f), 0.004f, deep);
        foreach (int side in new[] { -1, 1 })
        {
            // Rudder pedals.
            Body.Place(new Vector3(side * 0.13f, -0.66f, -0.60f), -0.5f);
            Body.Box(Vector3.Zero, new Vector3(0.085f, 0.13f, 0.012f), 0.003f, Look.Grey(0.3f, Stuff.Metal, 0.5f));
        }
    }

    // ------------------------------------------------------------------ canopy

    /// <summary>Half the canopy's width at z.</summary>
    private static float Width(float z) => 0.47f * Mathf.Sqrt(Math.Max(0.02f, 1 - Mathf.Pow((z + 0.05f) / 1.40f, 2)));

    private static float Rise(float z) => 0.43f * Mathf.Sqrt(Math.Max(0.02f, 1 - Mathf.Pow((z - 0.05f) / 1.42f, 2)));

    /// <summary>Height of the canopy's lower edge: it drops toward the nose, for a better view.</summary>
    private static float Rail(float z) => RailY - 0.075f * Mathf.SmoothStep(0.55f, 1.35f, -z);

    private static Vector3 Dome(float z, float angle, float shrink = 1) => new(Mathf.Cos(angle) * Width(z) * shrink, Rail(z) + Mathf.Sin(angle) * Rise(z) * shrink, z);

    private void Frame()
    {
        Canopy.Place(Vector3.Zero);
        Canopy.Sheet((u, v) => Dome(Mathf.Lerp(-1.32f, 0.62f, v), u * Mathf.Pi), 26, 26, Look.Grey(1), p => new Vector3(0, -0.1f, 0) - new Vector3(p.X, p.Y, 0));
        Look frame = Look.Grey(0.032f);
        Body.Place(Vector3.Zero);
        // The bow in front leans back; another arch is behind the seat.
        Vector3 Bow(float s)
        {
            float a = s * Mathf.Pi;
            return Dome(-0.705f + 0.11f * Mathf.Sin(a), a, 0.985f);
        }
        Body.Tube(Bow, 44, 0.0105f, 0.021f, 12, frame);
        Body.Tube(s => Bow(s) * 0.985f, 44, 0.0045f, 0.010f, 8, Rubber);
        Body.Tube(s => Dome(0.42f, s * Mathf.Pi, 0.985f), 36, 0.014f, 0.035f, 10, frame);
        foreach (int side in new[] { -1, 1 })
        {
            Body.Place(Vector3.Zero);
            Body.Tube(s => new Vector3(side * (Width(Mathf.Lerp(-1.36f, 0.62f, s)) - 0.006f), Rail(Mathf.Lerp(-1.36f, 0.62f, s)), Mathf.Lerp(-1.36f, 0.62f, s)), 40, 0.019f, 0.016f, 12, frame);
            // Rubber seal on top of the rail, and latches.
            Body.Tube(s => new Vector3(side * (Width(Mathf.Lerp(-1.36f, 0.62f, s)) - 0.012f), Rail(Mathf.Lerp(-1.36f, 0.62f, s)) + 0.017f, Mathf.Lerp(-1.36f, 0.62f, s)), 40, 0.005f, 0.005f, 8, Rubber);
            for (int i = 0; i < 4; i++)
            {
                float z = -0.50f + i * 0.20f;
                Body.Place(new Vector3(side * (Width(z) - 0.026f), Rail(z) - 0.002f, z));
                Body.Box(Vector3.Zero, new Vector3(0.012f, 0.018f, 0.034f), 0.002f, Look.Grey(0.35f, Stuff.Metal));
                Body.Box(new Vector3(side * -0.005f, 0, 0.004f), new Vector3(0.008f, 0.009f, 0.016f), 0.002f, Dark);
            }
            Body.Place(Vector3.Zero);
            // Mirror hanging from the bow.
            Vector3 at = Bow(side < 0 ? 0.685f : 0.315f) * 0.955f, toEye = (new Vector3(side * 0.05f, 0.05f, 0.6f) - at).Normalized();
            Vector3 right = Vector3.Up.Cross(toEye).Normalized();
            Body.Place(new Transform3D(new Basis(right, toEye.Cross(right), toEye), at));
            Body.Box(new Vector3(0, 0, -0.006f), new Vector3(0.092f, 0.036f, 0.012f), 0.004f, Dark);
            Body.Box(new Vector3(0, 0, 0.0005f), new Vector3(0.084f, 0.029f, 0.0012f), 0.0004f, Look.Grey(0.85f, Stuff.Metal));
            Body.Rod(new Vector3(0, 0.014f, -0.010f), new Vector3(0, 0.034f, -0.014f), 0.004f, Dark);
        }
        // Standby compass at the top of the bow.
        Body.Place(Bow(0.5f) * new Vector3(1, 0.93f, 0.99f));
        Body.Box(Vector3.Zero, new Vector3(0.046f, 0.034f, 0.036f), 0.007f, Dark);
        Body.Box(new Vector3(0, -0.002f, 0.0178f), new Vector3(0.034f, 0.016f, 0.0012f), 0.0004f, Look.Grey(0.10f, Stuff.Plastic));
        for (int i = 0; i < 9; i++) Body.Box(new Vector3((i - 4) * 0.0036f, -0.002f + (i % 2) * 0.0015f, 0.0186f), new Vector3(0.0007f, i % 2 == 0 ? 0.009f : 0.005f, 0.0004f), 0.0001f, Look.Grey(0.75f, Stuff.Plastic));
    }

    private void SeatAndLegs()
    {
        // For looking down and back: seat, headrest with yellow handles, straps, the pilot's legs.
        Body.Place(Vector3.Zero);
        Body.Box(new Vector3(0, -0.60f, 0.10f), new Vector3(0.44f, 0.10f, 0.50f), 0.02f, Look.Grey(0.03f, Stuff.Cloth));
        Body.Place(new Vector3(0, -0.20f, 0.33f), -0.2f);
        Body.Box(Vector3.Zero, new Vector3(0.44f, 0.80f, 0.12f), 0.02f, Look.Grey(0.05f));
        Body.Box(new Vector3(0, 0.22f, -0.07f), new Vector3(0.26f, 0.20f, 0.08f), 0.02f, Look.Grey(0.02f, Stuff.Cloth));
        float Leg(Vector3 q)
        {
            float best = 1;
            foreach (int s in new[] { -1, 1 })
            {
                Vector3 hip = new(s * 0.095f, -0.52f, 0.12f), knee = new(s * 0.145f, -0.465f, -0.36f), foot = new(s * 0.135f, -0.76f, -0.50f);
                best = Math.Min(best, Sculpt.Smin(Sculpt.Rod(q, hip, knee, 0.082f, 0.062f), Sculpt.Rod(q, knee, foot, 0.060f, 0.052f), 0.03f));
            }
            return best + 0.0022f * Mathf.Sin(q.Z * 95 + Mathf.Sin(q.X * 60) * 1.6f) + 0.0018f * Mathf.Sin(q.X * 70 + q.Z * 41);
        }
        Body.Place(Vector3.Zero);
        Body.Sculpted(Leg, new Aabb(new Vector3(-0.23f, -0.80f, -0.60f), new Vector3(0.46f, 0.46f, 0.85f)), 0.011f, Cloth);
        // Upper arms, seen when looking down at the elbows.
        float Arm(Vector3 q)
        {
            float best = 1;
            foreach (int s in new[] { -1, 1 })
            {
                Vector3 elbow = new(s * CockpitView.Elbow.X, CockpitView.Elbow.Y, CockpitView.Elbow.Z), shoulder = new(s * 0.225f, -0.205f, 0.20f);
                best = Math.Min(best, Sculpt.Rod(q, elbow, shoulder, 0.057f, 0.070f));
            }
            return best + 0.0022f * Mathf.Sin(q.Z * 80 - q.Y * 70 + Mathf.Sin(q.X * 50) * 1.4f);
        }
        Body.Sculpted(Arm, new Aabb(new Vector3(-0.43f, -0.38f, -0.13f), new Vector3(0.86f, 0.28f, 0.42f)), 0.010f, Cloth);
        // Ejection handle between the knees.
        Body.Tube(s => new Vector3(Mathf.Cos(s * Mathf.Pi) * 0.035f, -0.53f + Mathf.Sin(s * Mathf.Pi) * 0.075f, -0.16f), 20, 0.0075f, 0.0075f, 10, YellowPaint);
    }
}
