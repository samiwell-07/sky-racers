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
        DrawStringOutline(f, at, s, a, w, size, 5, new Color(0, 0.02f, 0.02f, 0.42f * c.A));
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
            Status(size - new Vector2(150, 130));
        }
        DrawSetTransform(new Vector2(mid.X * (1 - scale), 0), 0, Vector2.One * scale);
        TopLines(new Vector2(mid.X, InCockpit ? 40 : 128));
        DrawSetTransform(Vector2.Zero);
        Warnings(mid);
        if (messageLeft > 0) Text(mid.X, size.Y * 0.30f, message, 40, Ui.Text with { A = (float)Math.Min(1, messageLeft * 2) }, font: Ui.Bold);
        if (ShowHelp) Help(mid);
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

    private void Values(Vector2 mid)
    {
        void Frame(float x, float w, string name, string value, bool rightSide)
        {
            var r = new Rect2(x, mid.Y - 24, w, 48);
            DrawRect(r, Shade);
            float edge = rightSide ? r.Position.X : r.End.X, s = rightSide ? 1 : -1;
            DrawPolyline(new[] { new Vector2(edge + s * 14, r.Position.Y), new Vector2(edge, r.Position.Y), new Vector2(edge, mid.Y - 7), new Vector2(edge - s * 9, mid.Y), new Vector2(edge, mid.Y + 7), new Vector2(edge, r.End.Y), new Vector2(edge + s * 14, r.End.Y) }, Main, 2, true);
            Text(rightSide ? r.End.X - 10 : r.End.X - 14, mid.Y, value, 38, Main, HorizontalAlignment.Right, Ui.Bold);
            Text(rightSide ? r.End.X : r.Position.X + 2, r.Position.Y - 13, name, 17, Dim, rightSide ? HorizontalAlignment.Right : HorizontalAlignment.Left);
        }
        float l = mid.X - 470, r2 = mid.X + 340;
        Frame(l, 130, "SPEED  KM/H", d.KmH.ToString("0"), false);
        Frame(r2, 130, "ALTITUDE  M", d.Altitude.ToString("0"), true);
        // Under the speed: throttle.
        float y = mid.Y + 42;
        DrawRect(new Rect2(l, y, 130, 7), Shade);
        DrawRect(new Rect2(l, y, 130 * (float)d.Throttle, 7), d.Afterburner ? Amber : Main);
        DrawRect(new Rect2(l + 130 * 0.85f, y - 3, 2, 13), Dim);
        Text(l, y + 24, $"THR {d.Throttle * 100:0}%", 18, d.Afterburner ? Amber : Main, HorizontalAlignment.Left);
        if (d.Afterburner) Text(l + 130, y + 24, "A/B", 18, Amber, HorizontalAlignment.Right);
        Text(l, y + 48, $"G {d.G:0.0}", 18, Math.Abs(d.G) > 6 ? Amber : Main, HorizontalAlignment.Left);
        Text(l + 130, y + 48, $"AOA {d.Aoa:0}°", 18, Dim, HorizontalAlignment.Right);
        // Under the altitude: height over ground and climb.
        Text(r2 + 130, y + 2, $"GND {Math.Max(0, d.Agl):0}", 20, d.Agl < 30 && !d.Grounded ? Amber : Main, HorizontalAlignment.Right);
        Text(r2 + 130, y + 26, $"{d.Climb:+0;-0;0} M/S", 18, Dim, HorizontalAlignment.Right);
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
            if (outside && c.Kind is not (ContactKind.NextGate or ContactKind.Enemy or ContactKind.Airfield)) continue;
            if (outside) p = p.Normalized() * (r - 6);
            Vector2 q = at + new Vector2(p.X, -p.Y);
            Color color = FlightData.ColorOf(c.Kind);
            if (c.Kind == ContactKind.Airfield) DrawRect(new Rect2(q - new Vector2(3, 8), new Vector2(6, 16)), color, false, 2, true);
            else if (c.Kind is ContactKind.Gate or ContactKind.NextGate) DrawRect(new Rect2(q - new Vector2(5, 5), new Vector2(10, 10)), color, false, c.Kind == ContactKind.NextGate ? 3 : 1.5f, true);
            else DrawColoredPolygon(new[] { q + new Vector2(0, -8), q + new Vector2(6, 6), q + new Vector2(-6, 6) }, color);
            if (c.Label.Length > 0 && !outside) Text(q.X, q.Y + 17, c.Label, 14, color);
        }
        DrawColoredPolygon(new[] { at + new Vector2(0, -10), at + new Vector2(7, 8), at + new Vector2(0, 4), at + new Vector2(-7, 8) }, Colors.White);
        Text(at.X + r - 4, at.Y + r + 8, $"{d.RadarRange / 1000:0} KM", 17, Dim, HorizontalAlignment.Right);
    }

    private static readonly Vector2[] Jet = { new(0, -62), new(5, -40), new(7, -19), new(53, 15), new(53, 24), new(9, 21), new(8, 36), new(25, 50), new(25, 57), new(0, 53), new(-25, 57), new(-25, 50), new(-8, 36), new(-9, 21), new(-53, 24), new(-53, 15), new(-7, -19), new(-5, -40), new(0, -62) };

    private void Status(Vector2 at)
    {
        Color skin = d.Health > 0.7 ? Main : d.Health > 0.35 ? Amber : Red;
        var outline = new Vector2[Jet.Length];
        for (int i = 0; i < Jet.Length; i++) outline[i] = at + Jet[i] * 1.12f;
        DrawColoredPolygon(outline[..^1], skin with { A = 0.13f });
        DrawPolyline(outline, skin, 2, true);
        Text(at.X, at.Y + 6, $"{d.Health * 100:0}%", 22, skin, font: Ui.Bold);
        void Flag(float x, string name, bool on, Color c) => Text(at.X + x, at.Y + 88, name, 18, on ? c : Main with { A = 0.22f });
        bool moving = d.Gear is > 0.02 and < 0.98;
        Flag(-66, "GEAR", moving ? d.Time % 0.4 < 0.2 : d.Gear > 0.5, moving ? Amber : Main);
        Flag(0, "BRAKE", d.Airbrake, Amber);
        Flag(66, "LIGHTS", d.Lights, Main);
    }

    private void TopLines(Vector2 at)
    {
        if (Top.Count == 0) return;
        const float w = 190;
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

    private static readonly GameAction[] Keys =
    {
        GameAction.NoseDown, GameAction.NoseUp, GameAction.RollLeft, GameAction.RollRight, GameAction.ThrottleUp, GameAction.ThrottleDown, GameAction.Airbrake, GameAction.Gear,
        GameAction.Lights, GameAction.Camera, GameAction.LookBack, GameAction.RadarZoom, GameAction.Respawn, GameAction.Pause, GameAction.Fullscreen, GameAction.Help,
    };

    private void Help(Vector2 mid)
    {
        bool pad = controls.PadConnected;
        float w = pad ? 700 : 560, h = 130 + Keys.Length * 34, x = mid.X - w / 2, y = mid.Y - h / 2;
        DrawStyleBox(Ui.Box(Ui.Glass with { A = 0.88f }, 8, 0, Ui.Line), new Rect2(x, y, w, h));
        Ui.Write(this, Ui.Bold, x + 32, y + 42, "CONTROLS", 32, Ui.Text);
        Ui.Write(this, Ink.Font, x + 32, y + 76, "No rudder: roll, then pull to turn. Move the mouse to look around.", 18, Ui.Soft);
        for (int i = 0; i < Keys.Length; i++)
        {
            float line = y + 118 + i * 34;
            Ui.Write(this, Ink.Font, x + 32, line, Controls.Labels[Keys[i]], 20, Ui.Soft);
            Ui.Write(this, Ui.Bold, pad ? x + w - 210 : x + w - 32, line, controls.KeyLabel(Keys[i]), 20, Ui.Text, HorizontalAlignment.Right);
            if (pad) Ui.Write(this, Ui.Bold, x + w - 32, line, controls.ButtonLabel(Keys[i]), 20, Ui.Accent, HorizontalAlignment.Right);
        }
    }
}
