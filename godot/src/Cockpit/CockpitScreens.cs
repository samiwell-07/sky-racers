using System;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// The cockpit's live screens: radar, systems, attitude, and a fourth
/// square with the warning lamps (top) and the small text screen (bottom).
/// </summary>
public sealed partial class CockpitScreens : Node
{
    public const int Square = 512;
    private const double PerSecond = 48;
    private readonly SubViewport[] ports;
    private readonly Page[] pages;
    private double clock;
    private int turn;

    public CockpitScreens(FlightData data)
    {
        pages = new Page[] { new RadarPage(data), new SystemsPage(data), new AttitudePage(data), new LampPage(data) };
        ports = new SubViewport[pages.Length];
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].Size = new Vector2(Square, Square);
            ports[i] = new SubViewport { Size = new Vector2I(Square, Square), Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
            ports[i].AddChild(pages[i]);
            AddChild(ports[i]);
        }
    }

    public ViewportTexture Picture(int page) => ports[page].GetTexture();

    /// <summary>Part of the (imagined) common picture that holds a page, for texture coordinates.</summary>
    public static Rect2 Area(int page) => new(page / 4f, 0, 0.25f, 1);

    /// <summary>Redraws one page at a time, so that no single frame takes longer than the others. Attitude has every second turn.</summary>
    public void Refresh(double dt)
    {
        clock += dt * PerSecond;
        if (clock < 1) return;
        clock = Math.Min(clock - 1, 1);
        int page = turn % 2 == 0 ? 2 : new[] { 0, 1, 3 }[turn / 2 % 3];
        turn++;
        pages[page].QueueRedraw();
        ports[page].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }
    private abstract partial class Page : Control
    {
        protected static readonly Color Green = new(0.3f, 1, 0.5f), Dim = new(0.12f, 0.45f, 0.24f), Amber = new(1, 0.72f, 0.2f), Red = new(1, 0.25f, 0.2f), Cyan = new(0.4f, 0.85f, 1), White = new(0.88f, 0.94f, 0.92f);
        protected readonly FlightData D;
        protected Page(FlightData d) => D = d;
        protected void Back(Color c) => DrawRect(new Rect2(0, 0, Square, Square), c);
        protected void Text(float x, float y, string s, int size, Color c, HorizontalAlignment a = HorizontalAlignment.Center) => Ink.Text(this, new Vector2(x, y), s, size, c, a);
    }

    // ------------------------------------------------------------------ radar

    private sealed partial class RadarPage : Page
    {
        public RadarPage(FlightData d) : base(d) { }

        public override void _Draw()
        {
            Back(new Color(0.004f, 0.018f, 0.012f));
            var me = new Vector2(256, 330);
            const float reach = 270;
            float scale = reach / (float)D.RadarRange, sweep = (float)(D.Time * 1.6 % Mathf.Tau);
            for (int i = 0; i < 14; i++)
            {
                float a = sweep - i * 0.035f;
                DrawLine(me, me + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * reach, Green with { A = 0.16f * (1 - i / 14f) }, 9);
            }
            for (int i = 1; i <= 3; i++) Ink.Ring(this, me, reach * i / 3, Dim, i == 3 ? 3 : 2);
            for (int deg = 0; deg < 360; deg += 30)
            {
                float a = Mathf.DegToRad(deg - (float)D.Heading);
                var dir = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
                DrawLine(me + dir * (reach - 12), me + dir * reach, Green, 3, true);
                string name = deg switch { 0 => "N", 90 => "E", 180 => "S", 270 => "W", _ => (deg / 10).ToString("00") };
                Vector2 at = me + dir * (reach - 32);
                if (at.Y < 478) Text(at.X, at.Y, name, deg % 90 == 0 ? 32 : 22, deg == 0 ? Amber : Green);
            }
            foreach (Contact c in D.Contacts)
            {
                Vector2 r = D.Relative(c.At) * scale;
                bool outside = r.Length() > reach - 8;
                if (outside)
                {
                    if (c.Kind is not (ContactKind.NextGate or ContactKind.Enemy or ContactKind.Missile or ContactKind.Airfield)) continue;
                    r = r.Normalized() * (reach - 8);
                }
                Vector2 p = me + new Vector2(r.X, -r.Y);
                Color color = FlightData.ColorOf(c.Kind);
                switch (c.Kind)
                {
                    case ContactKind.Airfield: DrawRect(new Rect2(p - new Vector2(5, 13), new Vector2(10, 26)), color, false, 3); break;
                    case ContactKind.Gate or ContactKind.NextGate: DrawRect(new Rect2(p - new Vector2(10, 10), new Vector2(20, 20)), color, false, c.Kind == ContactKind.NextGate ? 5 : 3); break;
                    default: DrawColoredPolygon(new[] { p + new Vector2(0, -13), p + new Vector2(10, 10), p + new Vector2(-10, 10) }, color); break;
                }
                if (c.Label.Length > 0 && !outside) Text(p.X, p.Y + 28, c.Label, 22, color);
            }
            DrawColoredPolygon(new[] { me + new Vector2(0, -18), me + new Vector2(13, 14), me + new Vector2(0, 6), me + new Vector2(-13, 14) }, White);
            DrawRect(new Rect2(206, 6, 100, 42), new Color(0, 0.03f, 0.02f));
            DrawRect(new Rect2(206, 6, 100, 42), Green, false, 3);
            Text(256, 28, D.Heading.ToString("000"), 36, White);
            Text(16, 28, $"{D.RadarRange / 1000:0} KM", 30, Cyan, HorizontalAlignment.Left);
            Text(496, 28, "RDR", 30, Green, HorizontalAlignment.Right);
            if (D.Gate is { } g) Text(16, 486, $"GATE {g.Distance / 1000:0.0} KM", 28, Green, HorizontalAlignment.Left);
        }
    }

    // ------------------------------------------------------------------ systems

    private sealed partial class SystemsPage : Page
    {
        public SystemsPage(FlightData d) : base(d) { }
        private double left, right;

        private void Dial(Vector2 at, float radius, double value, string name, string number, bool hot)
        {
            const float from = 2.35f, span = 4.7f;
            DrawArc(at, radius, from, from + span, 40, Dim, 12, true);
            DrawArc(at, radius, from + span * 0.86f, from + span, 10, Red with { A = 0.55f }, 12, true);
            float v = Mathf.Clamp((float)value, 0.01f, 1);
            DrawArc(at, radius, from, from + span * v, 40, hot ? Amber : Green, 12, true);
            var dir = Vector2.FromAngle(from + span * v);
            DrawLine(at + dir * radius * 0.55f, at + dir * (radius + 9), White, 5, true);
            Text(at.X, at.Y - 2, number, 42, White);
            Text(at.X, at.Y + radius * 0.72f, name, 24, Green);
        }

        public override void _Draw()
        {
            Back(new Color(0.006f, 0.012f, 0.02f));
            // The two engines never spin exactly alike.
            double target = 0.58 + D.Throttle * 0.42;
            left += (target + Math.Sin(D.Time * 1.7) * 0.004 - left) * 0.09;
            right += (target + Math.Sin(D.Time * 2.3 + 1) * 0.004 - right) * 0.082;
            Text(256, 26, "ENGINE", 28, Cyan);
            Dial(new Vector2(132, 142), 86, left, "RPM L", (left * 100).ToString("0"), D.Afterburner);
            Dial(new Vector2(380, 142), 86, right, "RPM R", (right * 100).ToString("0"), D.Afterburner);
            if (D.Afterburner) Text(256, 142, "A/B", 34, Amber);
            Ink.Line(this, 20, 250, 492, 250, Dim, 3);

            // The jet from above; each part shows its state.
            Color skin = D.Health > 0.7 ? Green : D.Health > 0.35 ? Amber : Red;
            var o = new Vector2(150, 378);
            Vector2[] jet = { new(0, -108), new(9, -70), new(12, -34), new(92, 26), new(92, 42), new(16, 36), new(14, 62), new(44, 88), new(44, 100), new(0, 92), new(-44, 100), new(-44, 88), new(-14, 62), new(-16, 36), new(-92, 42), new(-92, 26), new(-12, -34), new(-9, -70), new(0, -108) };
            for (int i = 0; i < jet.Length; i++) jet[i] = jet[i] * 1.05f + o;
            DrawPolyline(jet, skin, 4, true);
            Text(o.X, o.Y + 6, $"{D.Health * 100:0}%", 32, skin);
            void Wheel(float x, float y)
            {
                bool down = D.Gear > 0.98, moving = D.Gear > 0.02 && !down;
                var r = new Rect2(o + new Vector2(x - 14, y - 11), new Vector2(28, 22));
                if (down) DrawRect(r, Green);
                else DrawRect(r, moving ? (D.Time % 0.5 < 0.25 ? Red : Dim) : Dim, false, 3);
            }
            Wheel(0, -46);
            Wheel(-34, 50);
            Wheel(34, 50);

            void Row(float y, string name, string value, Color c)
            {
                Text(290, y, name, 26, Dim.Lerp(White, 0.45f), HorizontalAlignment.Left);
                Text(496, y, value, 30, c, HorizontalAlignment.Right);
            }
            Row(284, "THR", $"{D.Throttle * 100:0}%", D.Afterburner ? Amber : Green);
            Row(328, "GEAR", D.Gear > 0.98 ? "DOWN" : D.Gear < 0.02 ? "UP" : "MOVE", D.Gear is > 0.02 and < 0.98 ? Amber : Green);
            Row(372, "BRAKE", D.Airbrake ? "OUT" : "IN", D.Airbrake ? Amber : Green);
            Row(416, "LIGHTS", D.Lights ? "ON" : "OFF", D.Lights ? Green : Dim);
            Row(460, "G", D.G.ToString("0.0"), Math.Abs(D.G) > 6 ? Red : Green);
        }
    }

    // ------------------------------------------------------------------ attitude

    private sealed partial class AttitudePage : Page
    {
        public AttitudePage(FlightData d) : base(d) { }

        public override void _Draw()
        {
            const float perDegree = 7.2f;
            Back(new Color(0.02f, 0.11f, 0.3f));
            DrawSetTransform(new Vector2(256, 256), Mathf.DegToRad(-(float)D.Bank));
            float horizon = (float)D.Pitch * perDegree;
            DrawRect(new Rect2(-900, horizon, 1800, 2400), new Color(0.17f, 0.085f, 0.03f));
            DrawRect(new Rect2(-900, horizon - 90, 1800, 90), new Color(0.12f, 0.3f, 0.55f, 0.5f));
            DrawLine(new Vector2(-900, horizon), new Vector2(900, horizon), White, 5);
            for (int p = -90; p <= 90; p += 5)
            {
                float y = horizon - p * perDegree;
                if (p == 0 || Math.Abs(y) > 380) continue;
                float w = p % 10 == 0 ? 74 : 34;
                DrawLine(new Vector2(-w, y), new Vector2(w, y), White, 3, true);
                if (p % 10 != 0) continue;
                Text(-w - 26, y, Math.Abs(p).ToString(), 26, White);
                Text(w + 26, y, Math.Abs(p).ToString(), 26, White);
            }
            DrawSetTransform(Vector2.Zero);
            // Bank scale and its pointer.
            var mid = new Vector2(256, 256);
            foreach (int b in new[] { -60, -45, -30, -20, -10, 0, 10, 20, 30, 45, 60 })
            {
                var dir = Vector2.FromAngle(Mathf.DegToRad(b - 90));
                DrawLine(mid + dir * 206, mid + dir * (b % 30 == 0 ? 232 : 222), White, 4, true);
            }
            var tip = Vector2.FromAngle(Mathf.DegToRad(-(float)D.Bank - 90));
            DrawColoredPolygon(new[] { mid + tip * 204, mid + tip * 180 + tip.Orthogonal() * 13, mid + tip * 180 - tip.Orthogonal() * 13 }, Amber);
            // The jet itself never moves.
            DrawRect(new Rect2(96, 250, 100, 12), Amber);
            DrawRect(new Rect2(316, 250, 100, 12), Amber);
            DrawRect(new Rect2(248, 248, 16, 16), Amber);

            void Box(float x, float w, string label, string value)
            {
                DrawRect(new Rect2(x, 436, w, 66), new Color(0, 0, 0, 0.75f));
                Text(x + w / 2, 450, label, 20, Cyan);
                Text(x + w / 2, 480, value, 38, White);
            }
            Box(10, 150, "KM/H", D.KmH.ToString("0"));
            Box(181, 150, "HDG", D.Heading.ToString("000"));
            Box(352, 150, "ALT M", D.Altitude.ToString("0"));
        }
    }

    // ------------------------------------------------------------------ lamps and small screen

    private sealed partial class LampPage : Page
    {
        public LampPage(FlightData d) : base(d) { }

        public override void _Draw()
        {
            Back(Colors.Black);
            bool blink = D.Time % 0.5 < 0.3;
            (string Text, bool On, Color Color)[] lamps =
            {
                ("MASTER\nCAUTION", (D.Stall || D.PullUp || D.Health < 0.35) && blink, Amber), ("PULL UP", D.PullUp && blink, Red), ("STALL", D.Stall && blink, Red), ("DAMAGE", D.Health < 0.7, D.Health < 0.35 ? Red : Amber),
                ("GEAR", D.Gear > 0.02, D.Gear > 0.98 ? Green : Red), ("SPD BRK", D.Airbrake, Amber), ("A/B", D.Afterburner, Green), ("EXT LT", D.Lights, Green),
            };
            for (int i = 0; i < lamps.Length; i++)
            {
                var r = new Rect2(i % 4 * 128 + 5, i / 4 * 128 + 5, 118, 118);
                var (text, on, color) = lamps[i];
                DrawRect(r, on ? color * 0.9f : new Color(0.028f, 0.03f, 0.03f));
                string[] lines = text.Split('\n');
                for (int k = 0; k < lines.Length; k++) Text(r.GetCenter().X, r.GetCenter().Y + (k - (lines.Length - 1) / 2f) * 28, lines[k], 25, on ? Colors.Black : new Color(0.2f, 0.21f, 0.2f));
            }
            DrawRect(new Rect2(0, 256, 512, 256), new Color(0.015f, 0.05f, 0.022f));
            Text(18, 306, D.Line1.Length > 0 ? D.Line1 : $"AGL {D.Agl:0} M", 62, Green, HorizontalAlignment.Left);
            Text(18, 386, D.Line2.Length > 0 ? D.Line2 : $"V/S {D.Climb:+0;-0;0} M/S", 62, Green, HorizontalAlignment.Left);
            Text(18, 464, $"AOA {D.Aoa:0.0}  G {D.G:0.0}", 54, Dim.Lerp(Green, 0.6f), HorizontalAlignment.Left);
        }
    }
}

/// <summary>The head-up display's picture: 24 degrees wide, drawn to scale with the world outside.</summary>
public sealed partial class HeadUpPicture : SubViewport
{
    private readonly Drawing drawing;

    public HeadUpPicture(FlightData data)
    {
        // Drawn 768 wide, stored smaller: still finer than the screen shows it.
        Size = new Vector2I(560, 560);
        Size2DOverride = new Vector2I(768, 768);
        Size2DOverrideStretch = true;
        Disable3D = true;
        TransparentBg = true;
        RenderTargetUpdateMode = UpdateMode.Once;
        AddChild(drawing = new Drawing(data) { Size = Size2DOverride });
    }

    public void Refresh()
    {
        drawing.QueueRedraw();
        RenderTargetUpdateMode = UpdateMode.Once;
    }

    private sealed partial class Drawing : Control
    {
        private const float PerDegree = 32;
        private static readonly Color Ink1 = Colors.White, Ink2 = new(0.55f, 0.55f, 0.55f);
        private readonly FlightData d;
        public Drawing(FlightData d) => this.d = d;

        private void Text(float x, float y, string s, int size, HorizontalAlignment a = HorizontalAlignment.Center) => Ink.Text(this, new Vector2(x, y), s, size, Ink1, a);

        public override void _Draw()
        {
            var mid = new Vector2(384, 384);
            // Pitch ladder, turned with the horizon.
            DrawSetTransform(mid, Mathf.DegToRad(-(float)d.Bank));
            for (int p = -90; p <= 90; p += 5)
            {
                float y = ((float)d.Pitch - p) * PerDegree;
                if (Math.Abs(y) > 330) continue;
                float w = p == 0 ? 112 : 92, gap = 42;
                foreach (int side in new[] { -1, 1 })
                {
                    if (p >= 0) DrawLine(new Vector2(side * gap, y), new Vector2(side * w, y), Ink1, 3, true);
                    else for (int k = 0; k < 3; k++) DrawLine(new Vector2(side * (gap + k * 18), y), new Vector2(side * (gap + k * 18 + 11), y), Ink1, 3, true);
                    if (p == 0) continue;
                    DrawLine(new Vector2(side * w, y), new Vector2(side * w, y + (p > 0 ? 10 : -10)), Ink1, 3, true);
                    Text(side * (w + 20), y, Math.Abs(p).ToString(), 20);
                }
            }
            DrawSetTransform(Vector2.Zero);

            // Nose, and the marker for where the jet is really going.
            DrawLine(mid - new Vector2(16, 0), mid - new Vector2(6, 0), Ink1, 3);
            DrawLine(mid + new Vector2(6, 0), mid + new Vector2(16, 0), Ink1, 3);
            DrawLine(mid - new Vector2(0, 16), mid - new Vector2(0, 6), Ink1, 3);
            var path = mid + new Vector2(Mathf.Clamp((float)d.PathRight, -6, 6), Mathf.Clamp(-(float)d.PathUp, -6, 9)) * PerDegree;
            Ink.Ring(this, path, 11, Ink1, 3);
            Ink.Line(this, path.X - 32, path.Y, path.X - 11, path.Y, Ink1, 3);
            Ink.Line(this, path.X + 11, path.Y, path.X + 32, path.Y, Ink1, 3);
            Ink.Line(this, path.X, path.Y - 24, path.X, path.Y - 11, Ink1, 3);

            // Speed on the left, height on the right.
            DrawRect(new Rect2(168, 366, 92, 38), Ink1, false, 3);
            Text(252, 386, d.KmH.ToString("0"), 34, HorizontalAlignment.Right);
            DrawRect(new Rect2(508, 366, 100, 38), Ink1, false, 3);
            Text(600, 386, d.Altitude.ToString("0"), 34, HorizontalAlignment.Right);
            Text(168, 350, "KM/H", 18, HorizontalAlignment.Left);
            Text(608, 350, "M", 18, HorizontalAlignment.Right);
            Text(608, 422, $"R {d.Agl:0}", 24, HorizontalAlignment.Right);
            Text(168, 422, $"M {d.Mach:0.00}", 24, HorizontalAlignment.Left);
            Text(168, 450, $"G {d.G:0.0}", 24, HorizontalAlignment.Left);
            Text(168, 478, $"α {d.Aoa:0.0}", 24, HorizontalAlignment.Left);
            if (d.Gear > 0.5) Text(168, 506, "GEAR", 24, HorizontalAlignment.Left);
            if (d.Airbrake) Text(168, 534, "BRAKE", 24, HorizontalAlignment.Left);
            Text(608, 450, $"{d.Throttle * 100:0}%{(d.Afterburner ? " AB" : "")}", 24, HorizontalAlignment.Right);

            // Heading tape along the top.
            const float tape = 205;
            for (int k = -12; k <= 12; k++)
            {
                double deg = Math.Round(d.Heading) + k, off = (deg - d.Heading) * 12;
                if (Math.Abs(off) > 130 || (int)deg % 5 != 0) continue;
                float x = 384 + (float)off;
                bool ten = (int)deg % 10 == 0;
                Ink.Line(this, x, tape, x, tape + (ten ? 14 : 8), Ink1, 3);
                if (ten) Text(x, tape - 14, $"{((int)deg + 360) % 360 / 10:00}", 22);
            }
            DrawColoredPolygon(new[] { new Vector2(384, tape + 18), new Vector2(376, tape + 32), new Vector2(392, tape + 32) }, Ink1);

            if (d.Gate is { } g)
            {
                // A box around the next gate, or an arrow toward it.
                Vector2 off = new Vector2((float)g.Right, -(float)g.Up) * PerDegree;
                if (off.Length() < 200) DrawRect(new Rect2(mid + off - new Vector2(17, 17), new Vector2(34, 34)), Ink1, false, 3);
                else
                {
                    Vector2 dir = off.Normalized(), at = mid + dir * 150;
                    DrawColoredPolygon(new[] { at + dir * 20, at + dir.Orthogonal() * 10, at - dir.Orthogonal() * 10 }, Ink1);
                }
                Text(384, 560, $"{g.Distance / 1000:0.0} KM", 26);
            }
            if (d.PullUp && d.Time % 0.4 < 0.25)
            {
                DrawLine(mid + new Vector2(-90, -90), mid + new Vector2(90, 90), Ink1, 6, true);
                DrawLine(mid + new Vector2(90, -90), mid + new Vector2(-90, 90), Ink1, 6, true);
                Text(384, 490, "PULL UP", 40);
            }
            else if (d.Stall && d.Time % 0.5 < 0.3) Text(384, 490, "STALL", 40);
        }
    }
}
