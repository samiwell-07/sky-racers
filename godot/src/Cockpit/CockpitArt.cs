using System;
using System.Collections.Generic;
using Godot;

namespace SkyRacers;

/// <summary>One flat surface with printing on it: where it is in the cockpit and in the picture.</summary>
public sealed class Plate
{
    public Transform3D Frame;
    public Vector2 Size;
    public Rect2 Pixels;
    public Rect2 Area => new(Pixels.Position / CockpitArt.Size2, Pixels.Size / CockpitArt.Size2);

    /// <summary>A place on the plate (meters from its middle, up positive) as a place in the picture.</summary>
    public Vector2 Pixel(float x, float y) => Pixels.Position + new Vector2((x / Size.X + 0.5f) * Pixels.Size.X, (0.5f - y / Size.Y) * Pixels.Size.Y);
    public float Scale => Pixels.Size.X / Size.X;
}

/// <summary>
/// Everything printed on the panels: names, scales, lines, and the soft shade under knobs.
/// The parts add their own printing while they are placed, so labels always line up.
/// </summary>
public sealed partial class CockpitArt
{
    public static readonly Vector2 Size2 = new(2048, 1024);
    public static readonly Color White = new(0.80f, 0.83f, 0.80f), Yellow = new(0.95f, 0.72f, 0.12f), Red = new(0.72f, 0.10f, 0.07f);
    private readonly List<Action<CanvasItem>> marks = new();

    public void Text(Plate p, float x, float y, string text, float height = 0.0042f, Color? color = null) =>
        marks.Add(c => Ink.Text(c, p.Pixel(x, y), text, Math.Max(6, (int)(height * p.Scale * 1.35f)), color ?? White));

    public void Line(Plate p, float x0, float y0, float x1, float y1, float width = 0.0006f, Color? color = null) =>
        marks.Add(c => c.DrawLine(p.Pixel(x0, y0), p.Pixel(x1, y1), color ?? White, width * p.Scale, true));

    /// <summary>A thin frame around a group of controls, with its name in the top edge.</summary>
    public void Group(Plate p, float x, float y, float w, float h, string name)
    {
        float l = x - w / 2, r = x + w / 2, t = y + h / 2, b = y - h / 2, gap = name.Length * 0.0016f + 0.002f;
        Line(p, l, t, x - gap, t);
        Line(p, x + gap, t, r, t);
        Line(p, r, t, r, b);
        Line(p, r, b, l, b);
        Line(p, l, b, l, t);
        Text(p, x, t, name, 0.0045f);
    }

    /// <summary>Soft shade around a part that stands on the surface.</summary>
    public void Shade(Plate p, float x, float y, float w, float h, float strength = 0.75f) => marks.Insert(0, c =>
    {
        Vector2 at = p.Pixel(x, y);
        for (int i = 9; i >= 0; i--)
        {
            float grow = i / 9f * 0.007f;
            var half = new Vector2(w / 2 + grow, h / 2 + grow) * p.Scale;
            var style = new StyleBoxFlat { BgColor = new Color(0.02f, 0.02f, 0.02f, strength * 0.2f) };
            style.SetCornerRadiusAll((int)Math.Min(half.X, half.Y));
            c.DrawStyleBox(style, new Rect2(at - half, half * 2));
        }
    });

    public void Fill(Plate p, float x, float y, float w, float h, Color color) =>
        marks.Add(c => c.DrawRect(new Rect2(p.Pixel(x - w / 2, y + h / 2), new Vector2(w, h) * p.Scale), color));

    /// <summary>Marks around a knob.</summary>
    public void Ticks(Plate p, float x, float y, float radius, int count, float from = -2.4f, float to = 2.4f)
    {
        for (int i = 0; i < count; i++)
        {
            float a = Mathf.Lerp(from, to, count > 1 ? i / (count - 1f) : 0), s = Mathf.Sin(a), k = Mathf.Cos(a);
            Line(p, x + s * radius, y + k * radius, x + s * (radius + 0.0025f), y + k * (radius + 0.0025f), 0.0007f);
        }
    }

    /// <summary>A round gauge's face: numbers from `from` to `to` over 300 degrees.</summary>
    public void Dial(Plate p, float x, float y, float r, string name, string unit, int numbers, float step, float redFrom = 2)
    {
        marks.Add(c =>
        {
            Vector2 at = p.Pixel(x, y);
            float s = p.Scale;
            c.DrawCircle(at, r * s, new Color(0.012f, 0.012f, 0.013f));
            int small = numbers * 5;
            for (int i = 0; i <= small; i++)
            {
                float f = i / (float)small, a = DialAngle(f);
                bool big = i % 5 == 0;
                Vector2 dir = new(Mathf.Sin(a), -Mathf.Cos(a));
                c.DrawLine(at + dir * r * s * (big ? 0.80f : 0.87f), at + dir * r * s * 0.95f, f >= redFrom ? Red : White, s * (big ? 0.0011f : 0.0006f), true);
                if (big) Ink.Text(c, at + dir * r * s * 0.63f, (i / 5 * step).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), (int)(r * s * 0.24f), White);
            }
            Ink.Text(c, at + new Vector2(0, r * s * -0.27f), name, (int)(r * s * 0.17f), White);
            Ink.Text(c, at + new Vector2(0, r * s * 0.34f), unit, (int)(r * s * 0.14f), White);
        });
    }

    /// <summary>Needle angle, clockwise from the top, for a value 0..1.</summary>
    public static float DialAngle(float value) => Mathf.DegToRad(-150 + 300 * value);

    /// <summary>Draws it all once and hands over a picture with smaller versions for a distance.</summary>
    public async void Draw(Node owner, Action<Texture2D> done)
    {
        var port = new SubViewport { Size = (Vector2I)Size2, Disable3D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        port.AddChild(new Canvas(marks) { Size = Size2 });
        owner.AddChild(port);
        for (int i = 0; i < 2; i++) await owner.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!GodotObject.IsInstanceValid(port)) return;
        Image image = port.GetTexture().GetImage();
        image.GenerateMipmaps();
        done(ImageTexture.CreateFromImage(image));
        port.QueueFree();
    }

    private sealed partial class Canvas : Control
    {
        private readonly List<Action<CanvasItem>> marks;
        public Canvas(List<Action<CanvasItem>> marks) => this.marks = marks;
        public override void _Draw()
        {
            foreach (Action<CanvasItem> m in marks) m(this);
        }
    }
}
