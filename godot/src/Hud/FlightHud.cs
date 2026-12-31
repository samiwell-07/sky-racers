using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Everything drawn over the picture while flying. Behind the jet: speed, height, heading, a horizon
/// that matches the real one, radar and jet status. In the cockpit the instruments do that job, so
/// only messages and warnings remain.
/// </summary>
public sealed partial class FlightHud : Control
{
    private static readonly Color Main = new(0.80f, 1.0f, 0.88f), Dim = new(0.80f, 1.0f, 0.88f, 0.72f), Shade = new(0, 0.03f, 0.03f, 0.30f), Amber = new(1, 0.72f, 0.2f), Red = new(1, 0.30f, 0.24f);
    private readonly FlightData d;
    private readonly Camera3D camera;
    private readonly Controls controls;
    private readonly Settings settings;
    private string message = "";
    private double messageLeft;

    public FlightHud(FlightData data, Camera3D camera, Controls controls, Settings settings)
    {
        (d, this.camera, this.controls, this.settings) = (data, camera, controls, settings);
        Name = "Hud";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public bool InCockpit { get; set; }
    public bool ShowHelp { get; set; }
    /// <summary>Seconds until the next try after a crash, or 0.</summary>
    public double RespawnIn { get; set; }
    /// <summary>Lines at the top: race position, lap, time.</summary>
    public readonly List<(string Name, string Value)> Top = new();

    public void Say(string text, double seconds = 2.5) => (message, messageLeft) = (text, seconds);

    public override void _Process(double dt)
    {
        if (!Visible) return;
        messageLeft -= dt;
        QueueRedraw();
    }

    private void Text(float x, float y, string s, int size, Color c, HorizontalAlignment a = HorizontalAlignment.Center, Font? font = null)
    {
        // A soft dark edge keeps it readable over snow and clouds.
        Font f = font ?? Ink.Font;
        const float w = 700;
        var at = new Vector2(a switch { HorizontalAlignment.Center => x - w / 2, HorizontalAlignment.Right => x - w, _ => x }, y + size * 0.36f);
        DrawStringOutline(f, at, s, a, w, size, 5, new Color(0, 0.02f, 0.02f, 0.62f * c.A));
        DrawString(f, at, s, a, w, size, c);
    }

    private void Stroke(Vector2 a, Vector2 b, Color c, float width = 2)
    {
        DrawLine(a, b, new Color(0, 0.02f, 0.02f, 0.28f * c.A), width + 2.5f, true);
        DrawLine(a, b, c, width, true);
    }

    private static readonly double[] Ranges = { 2000, 5000, 10000, 20000 };

    /// <summary>The radar range after `now`.</summary>
    public static double NextRange(double now) => Ranges[(Array.FindIndex(Ranges, r => r >= now - 1) + 1) % Ranges.Length];

    public override void _Draw()
    {
        float scale = (float)settings.HudScale;
        Vector2 size = Size, mid = size / 2;
        if (!InCockpit && RespawnIn <= 0)
        {
            Horizon();
            DrawSetTransform(mid * (1 - scale), 0, Vector2.One * scale);
            Values(mid);
            DrawSetTransform(new Vector2(mid.X * (1 - scale), 0), 0, Vector2.One * scale);
            Heading(new Vector2(mid.X, 44));
            DrawSetTransform(new Vector2(0, size.Y * (1 - scale)), 0, Vector2.One * scale);
            if (settings.ShowRadar) Radar(new Vector2(168, size.Y - 164), 124);
            DrawSetTransform(size * (1 - scale), 0, Vector2.One * scale);
            Status(size - new Vector2(168, 132));
        }
        DrawSetTransform(new Vector2(mid.X * (1 - scale), 0), 0, Vector2.One * scale);
        TopLines(new Vector2(mid.X, InCockpit ? 40 : 128));
        DrawSetTransform(Vector2.Zero);
        DrawTags();
        DrawFight(mid);
        Warnings(mid);
        if (messageLeft > 0) Text(mid.X, size.Y * 0.30f, message, 40, Ui.Text with { A = (float)Math.Min(1, messageLeft * 2) }, font: Ui.Bold);
        Guidance(mid, size.Y - 150);
        if (ShowHelp) KeyCard.Paint(this, controls, mid - KeyCard.Measure(controls) / 2);
    }

    /// <summary>Lines at real angles, so they lie exactly on the horizon outside.</summary>
    private void Horizon()
    {
        Vector3 eye = camera.GlobalPosition, look = -camera.GlobalBasis.Z;
        var flat = new Vector3(look.X, 0, look.Z);
        if (flat.LengthSquared() < 0.01f) return;
        double yaw = Math.Atan2(flat.X, -flat.Z), nose = d.Heading * MathUtil.Deg2Rad;
        Vector2? Spot(double heading, double pitch)
        {
            var dir = new Vector3((float)(Math.Sin(heading) * Math.Cos(pitch)), (float)Math.Sin(pitch), (float)(-Math.Cos(heading) * Math.Cos(pitch)));
            return dir.Dot(look) > 0.3f ? camera.UnprojectPosition(eye + dir * 1000) * (Size / GetViewportRect().Size) : null;
        }
        const double deg = MathUtil.Deg2Rad;
        for (int p = -40; p <= 40; p += 10)
        {
            double w = p == 0 ? 7.5 : 3.0, gap = p == 0 ? 3.2 : 1.5;
            foreach (int s in new[] { -1, 1 })
            {
                if (Spot(yaw + s * gap * deg, p * deg) is not { } a || Spot(yaw + s * (gap + w) * deg, p * deg) is not { } b) continue;
                if (a.DistanceTo(Size / 2) > Size.Y * 0.42f) continue;
                Stroke(a, b, Main with { A = p == 0 ? 0.5f : 0.28f }, p == 0 ? 2 : 1.6f);
                if (p != 0) Text(b.X + s * 20, b.Y, Math.Abs(p).ToString(), 16, Main with { A = 0.4f });
            }
        }
        // Where the jet is really flying to.
        double bank = d.Bank * deg, up = d.PathUp * deg, right = d.PathRight * deg;
        double climb = d.Pitch * deg + up * Math.Cos(bank) - right * Math.Sin(bank), turn = nose + (right * Math.Cos(bank) + up * Math.Sin(bank)) / Math.Max(0.2, Math.Cos(d.Pitch * deg));
        if (d.Speed > 20 && Spot(turn, climb) is { } v)
        {
            DrawArc(v, 9, 0, Mathf.Tau, 24, new Color(0, 0.02f, 0.02f, 0.3f), 5, true);
            DrawArc(v, 9, 0, Mathf.Tau, 24, Main, 2, true);
            Stroke(v - new Vector2(26, 0), v - new Vector2(9, 0), Main);
            Stroke(v + new Vector2(9, 0), v + new Vector2(26, 0), Main);
            Stroke(v - new Vector2(0, 19), v - new Vector2(0, 9), Main);
        }
        if (d.Gate is not null && NextGate is { } g)
        {
            Vector2 c = Size / 2, at = camera.UnprojectPosition(g) * (Size / GetViewportRect().Size);
            bool behind = camera.IsPositionBehind(g);
            if (behind) at = c * 2 - at;
            float edge = Size.Y * 0.36f;
            if (!behind && at.DistanceTo(c) < edge) DrawRect(new Rect2(at - new Vector2(20, 20), new Vector2(40, 40)), Main, false, 2.5f, true);
            else
            {
                Vector2 dir = (at - c).Normalized(), tip = c + dir * edge;
                DrawColoredPolygon(new[] { tip + dir * 26, tip + dir.Orthogonal() * 14, tip - dir.Orthogonal() * 14 }, Amber);
                at = tip - dir * 14;
            }
            Text(at.X, at.Y + 36, $"{d.Gate.Value.Distance:0} m", 20, Main);
        }
    }

    /// <summary>The next gate's place in the world.</summary>
    public Vector3? NextGate { get; set; }

    /// <summary>A soft dark patch behind numbers, so that they can be read over snow and clouds.</summary>
    private void Backing(Rect2 r, bool fadeRight)
    {
        Color dark = new(0, 0.035f, 0.04f, 0.50f), none = dark with { A = 0.10f };
        DrawPolygon(new[] { r.Position, new Vector2(r.End.X, r.Position.Y), r.End, new Vector2(r.Position.X, r.End.Y) }, fadeRight ? new[] { dark, none, none, dark } : new[] { none, dark, dark, none });
    }

    private void Values(Vector2 mid)
    {
        const float w = 176;
        float l = mid.X - 500, r = mid.X + 324, y = mid.Y;
        // Speed on the left.
        Backing(new Rect2(l - 14, y - 58, w + 28, 172), true);
        DrawRect(new Rect2(l - 14, y - 58, 3, 172), d.Afterburner ? Amber : Main);
        Text(l + 4, y - 40, "SPEED", 16, Dim, HorizontalAlignment.Left);
        Text(l + w - 4, y - 40, "KM/H", 16, Dim, HorizontalAlignment.Right);
        Text(l + w - 4, y - 8, d.KmH.ToString("0"), 46, Main, HorizontalAlignment.Right, Ui.Bold);
        Text(l + 4, y + 30, "MACH", 17, Dim, HorizontalAlignment.Left);
        Text(l + w - 4, y + 30, d.Mach.ToString("0.00"), 27, d.Mach >= 1 ? Amber : Main, HorizontalAlignment.Right, Ui.Bold);
        DrawRect(new Rect2(l + 4, y + 52, w - 8, 7), new Color(1, 1, 1, 0.16f));
        DrawRect(new Rect2(l + 4, y + 52, (w - 8) * (float)d.Throttle, 7), d.Afterburner ? Amber : Main);
        DrawRect(new Rect2(l + 4 + (w - 8) * 0.85f, y + 49, 2, 13), Dim);
        Text(l + 4, y + 76, d.Afterburner ? "AFTERBURNER" : $"THRUST {d.Throttle * 100:0}%", 16, d.Afterburner ? Amber : Dim, HorizontalAlignment.Left);
        bool heavy = Math.Abs(d.G) > 6;
        Text(l + 4, y + 99, $"{d.G:0.0} G", heavy ? 24 : 19, heavy ? Amber : Main, HorizontalAlignment.Left, Ui.Bold);
        Text(l + w - 4, y + 99, $"AOA {d.Aoa:0}°", 17, Dim, HorizontalAlignment.Right);
        // Height on the right.
        Backing(new Rect2(r - 14, y - 58, w + 28, 172), false);
        DrawRect(new Rect2(r + w + 11, y - 58, 3, 172), Main);
        Text(r + 4, y - 40, "ALTITUDE", 16, Dim, HorizontalAlignment.Left);
        Text(r + w - 4, y - 40, "M", 16, Dim, HorizontalAlignment.Right);
        Text(r + w - 4, y - 8, d.Altitude.ToString("0"), 46, Main, HorizontalAlignment.Right, Ui.Bold);
        bool low = d.Agl < 40 && !d.Grounded;
        Text(r + 4, y + 30, "GROUND", 17, Dim, HorizontalAlignment.Left);
        Text(r + w - 4, y + 30, $"{Math.Max(0, d.Agl):0}", 27, low ? Amber : Main, HorizontalAlignment.Right, Ui.Bold);
        // Climb: a bar that grows up or down from the middle.
        float climb = (float)Math.Clamp(d.Climb / 200, -1, 1), bar = (w - 8) / 2, center = r + w / 2;
        DrawRect(new Rect2(r + 4, y + 52, w - 8, 7), new Color(1, 1, 1, 0.16f));
        DrawRect(new Rect2(climb < 0 ? center + climb * bar : center, y + 52, Math.Abs(climb) * bar, 7), climb < -0.5f ? Amber : Main);
        DrawRect(new Rect2(center - 1, y + 49, 2, 13), Dim);
        Text(r + 4, y + 76, "CLIMB", 16, Dim, HorizontalAlignment.Left);
        Text(r + w - 4, y + 76, $"{d.Climb:+0;-0;0} M/S", 18, Main, HorizontalAlignment.Right);
    }
    private void Heading(Vector2 at)
    {
        const float per = 7.5f, half = 210;
        for (int k = -30; k <= 30; k++)
        {
            double deg = Math.Round(d.Heading) + k;
            float x = (float)(deg - d.Heading) * per, fade = 1 - Math.Abs(x) / half;
            int n = ((int)deg + 360) % 360;
            if (fade <= 0 || n % 5 != 0) continue;
            bool ten = n % 10 == 0;
            Stroke(new Vector2(at.X + x, at.Y), new Vector2(at.X + x, at.Y + (ten ? 12 : 7)), Main with { A = fade * 0.9f });
            if (!ten || Math.Abs(x) < 34) continue;
            string name = n switch { 0 => "N", 90 => "E", 180 => "S", 270 => "W", _ => (n / 10).ToString("00") };
            Text(at.X + x, at.Y - 15, name, n % 90 == 0 ? 22 : 18, (n % 90 == 0 ? Amber : Main) with { A = fade });
        }
        DrawRect(new Rect2(at.X - 32, at.Y - 32, 64, 30), Shade);
        Text(at.X, at.Y - 17, d.Heading.ToString("000"), 26, Main, font: Ui.Bold);
        DrawColoredPolygon(new[] { at + new Vector2(0, 16), at + new Vector2(-7, 27), at + new Vector2(7, 27) }, Main);
    }

    private void Radar(Vector2 at, float r)
    {
        DrawCircle(at, r, new Color(0, 0.05f, 0.045f, 0.42f), true, -1, true);
        float sweep = (float)(d.Time * 1.6 % Mathf.Tau);
        for (int i = 0; i < 10; i++) DrawLine(at, at + Vector2.FromAngle(sweep - Mathf.Pi / 2 - i * 0.045f) * (r - 2), Main with { A = 0.11f * (1 - i / 10f) }, 5);
        DrawArc(at, r, 0, Mathf.Tau, 64, Main with { A = 0.55f }, 2, true);
        DrawArc(at, r / 2, 0, Mathf.Tau, 48, Main with { A = 0.2f }, 1.5f, true);
        for (int i = 0; i < 4; i++)
        {
            Vector2 dir = Vector2.FromAngle(Mathf.DegToRad(i * 90 - (float)d.Heading - 90));
            Text(at.X + dir.X * (r - 13), at.Y + dir.Y * (r - 13), "NESW"[i].ToString(), 17, i == 0 ? Amber : Dim);
        }
        foreach (Contact c in d.Contacts)
        {
            Vector2 p = d.Relative(c.At) * (float)(r / d.RadarRange);
            bool outside = p.Length() > r - 6;
            if (outside && c.Kind is not (ContactKind.NextGate or ContactKind.Enemy or ContactKind.Missile or ContactKind.Airfield)) continue;
            if (outside) p = p.Normalized() * (r - 6);
            Vector2 q = at + new Vector2(p.X, -p.Y);
            Color color = FlightData.ColorOf(c.Kind);
            if (c.Kind == ContactKind.Airfield) DrawRect(new Rect2(q - new Vector2(3, 8), new Vector2(6, 16)), color, false, 2, true);
            else if (c.Kind is ContactKind.Gate or ContactKind.NextGate) DrawRect(new Rect2(q - new Vector2(5, 5), new Vector2(10, 10)), color, false, c.Kind == ContactKind.NextGate ? 3 : 1.5f, true);
            else DrawColoredPolygon(new[] { q + new Vector2(0, -8), q + new Vector2(6, 6), q + new Vector2(-6, 6) }, color);
            if (c.Label.Length > 0 && !outside && c.Kind is not (ContactKind.Gate or ContactKind.NextGate)) Text(q.X, q.Y + 17, c.Label, 14, color);
        }
        DrawColoredPolygon(new[] { at + new Vector2(0, -10), at + new Vector2(7, 8), at + new Vector2(0, 4), at + new Vector2(-7, 8) }, Colors.White);
        Text(at.X + r - 4, at.Y + r + 8, $"{d.RadarRange / 1000:0} KM", 17, Dim, HorizontalAlignment.Right);
    }

    /// <summary>The jet being flown, for its outline.</summary>
    public string JetId { get; set; } = "f16";

    private void Status(Vector2 at)
    {
        Color skin = d.Health > 0.7 ? Main : d.Health > 0.35 ? Amber : Red;
        JetSketch jet = JetSketch.Of(JetId);
        float scale = Math.Min(128 / jet.Size.X, 136 / jet.Size.Y);
        jet.Draw(this, at + new Vector2(2, 2), scale, new Color(0, 0.02f, 0.02f, 0.55f));
        jet.Draw(this, at, scale, skin.Darkened(0.35f));
        if (d.Health < 0.995) Text(at.X, at.Y + 6, $"{d.Health * 100:0}%", 24, Colors.White, font: Ui.Bold);
        void Flag(float x, string name, bool on, Color c)
        {
            var r = new Rect2(at.X + x - 36, at.Y + 78, 72, 24);
            if (on) DrawStyleBox(Ui.Box(c with { A = 0.85f }, 4), r);
            else DrawStyleBox(Ui.Box(new Color(0, 0.03f, 0.03f, 0.28f), 4), r);
            Ui.Write(this, Ui.Bold, at.X + x, at.Y + 90, name, 15, on ? new Color(0, 0.08f, 0.06f) : Main with { A = 0.42f }, HorizontalAlignment.Center, 100);
        }
        bool moving = d.Gear is > 0.02 and < 0.98;
        Flag(-78, "GEAR", moving ? d.Time % 0.4 < 0.2 : d.Gear > 0.5, moving ? Amber : Main);
        Flag(0, "BRAKE", d.Airbrake, Amber);
        Flag(78, "LIGHTS", d.Lights, Main);
    }
    private void TopLines(Vector2 at)
    {
        if (Top.Count == 0) return;
        float w = Math.Min(190, 1200f / Top.Count);
        float x = at.X - (Top.Count - 1) * w / 2;
        DrawRect(new Rect2(x - w / 2, at.Y - 10, Top.Count * w, 62), Shade);
        foreach (var (name, value) in Top)
        {
            Text(x, at.Y + 4, name, 16, Dim);
            Text(x, at.Y + 32, value, 30, Ui.Text, font: Ui.Bold);
            x += w;
        }
    }

    private void Warnings(Vector2 mid)
    {
        if (RespawnIn > 0)
        {
            Text(mid.X, mid.Y * 0.34f, "CRASHED", 84, Red, font: Ui.Slanted);
            Text(mid.X, mid.Y * 0.34f + 68, $"Back in the air in {RespawnIn:0.0} s", 26, Ui.Text);
            return;
        }
        if (InCockpit) return;
        string warn = d.PullUp ? "PULL UP" : d.Stall ? "STALL" : "";
        if (warn.Length == 0 || d.Time % 0.5 > 0.32) return;
        var r = new Rect2(mid.X - 130, mid.Y + 128, 260, 56);
        DrawRect(r, new Color(0.25f, 0.01f, 0.01f, 0.5f));
        DrawRect(r, Red, false, 2.5f);
        Text(mid.X, mid.Y + 156, warn, 38, Red, font: Ui.Bold);
    }

    /// <summary>What to do next, such as during the first takeoff; empty = nothing.</summary>
    public string Guide { get; set; } = "";
    private string guide = "";
    private float guideShown;

    private void Guidance(Vector2 mid, float bottom)
    {
        // Fades out with its old text before a new one comes in.
        guideShown = Mathf.MoveToward(guideShown, guide == Guide && Guide.Length > 0 ? 1 : 0, (float)GetProcessDeltaTime() * 4);
        if (guideShown <= 0) guide = Guide;
        if (guide.Length == 0 || guideShown <= 0) return;
        float w = Ui.Bold.GetStringSize(guide, fontSize: 24).X + 64;
        DrawStyleBox(Ui.Box(Ui.Glass with { A = 0.72f * guideShown }, 8, 0, Ui.Accent with { A = 0.7f * guideShown }), new Rect2(mid.X - w / 2, bottom - 26, w, 52));
        Ui.Write(this, Ui.Bold, mid.X, bottom, guide, 24, Ui.Text with { A = guideShown }, HorizontalAlignment.Center, 1400);
    }
}