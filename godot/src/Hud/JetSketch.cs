using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>A jet's outline from above, nose up, taken from its real shape. Used on cards and instruments.</summary>
public sealed class JetSketch
{
    private static readonly Dictionary<string, JetSketch> made = new();
    private readonly List<Vector2[]> parts = new();

    /// <summary>Length and span in meters.</summary>
    public Vector2 Size { get; }

    public static JetSketch Of(string id)
    {
        id = JetCatalog.Current(id);
        return made.TryGetValue(id, out JetSketch? s) ? s : made[id] = new JetSketch(JetDesign.Get(id));
    }

    private JetSketch(JetDesign d)
    {
        Size = new Vector2((float)d.Length, (float)d.Span);
        double middle = d.Length / 2;
        Vector2 P(double x, double f) => new((float)x, (float)(f - middle));
        void Both(IEnumerable<(double X, double F)> outline)
        {
            (double X, double F)[] o = outline.ToArray();
            foreach (int side in new[] { 1, -1 }) parts.Add(o.Select(p => P(side * p.X, p.F)).ToArray());
        }
        void Tube(Section[] s, bool mirror)
        {
            foreach (int side in mirror ? new[] { 1, -1 } : new[] { 1 })
                parts.Add(s.Select(p => P(side * (p.X - p.W), p.F)).Concat(s.Reverse().Select(p => P(side * (p.X + p.W), p.F))).ToArray());
        }
        Tube(d.Body, false);
        foreach (Pod p in d.Pods) Tube(p.Sections, p.Mirror);
        // The wing starts in the middle of the body, so that no gap shows between them.
        void Wing(WingShape w) => Both(new[] { (0.0, w.Outline[0].F) }.Concat(w.Outline).Append((0.0, w.Outline[^1].F)));
        Wing(d.Wing);
        if (d.Glove is { } g) Wing(g);
        foreach (Stabilizer? s in new[] { d.Tail, d.Canard }) if (s is not null) Both(s.Outline.Select(p => (p.X + s.X - 0.2, p.F)));
        foreach (EngineShape e in d.Engines) parts.Add(new[] { P(e.X - e.Radius, e.End - 3), P(e.X + e.Radius, e.End - 3), P(e.X + e.Radius * 0.8, e.End), P(e.X - e.Radius * 0.8, e.End) });
    }

    /// <summary>True if a point (meters from the middle, nose toward -Y) lies inside the outline.</summary>
    public bool Covers(Vector2 p)
    {
        foreach (Vector2[] part in parts) if (Geometry2D.IsPointInPolygon(p, part)) return true;
        return false;
    }

    /// <param name="scale">Pixels per meter.</param>
    public void Draw(CanvasItem c, Vector2 at, float scale, Color color)
    {
        foreach (Vector2[] part in parts)
        {
            var p = new Vector2[part.Length];
            for (int i = 0; i < p.Length; i++) p[i] = at + part[i] * scale;
            c.DrawColoredPolygon(p, color);
        }
    }
}

/// <summary>All jets side by side; left and right pick one.</summary>
public sealed partial class JetStrip : MenuItem
{
    private static readonly JetDefinition[] Jets = JetCatalog.All.ToArray();
    private readonly Func<string> now;
    private readonly Action<string> pick;
    private int under = -1;

    public JetStrip(Func<string> now, Action<string> pick) : base("Left and right: another jet.")
    {
        (this.now, this.pick) = (now, pick);
        CustomMinimumSize = new Vector2(0, 168);
        MouseExited += () =>
        {
            under = -1;
            QueueRedraw();
        };
    }

    private int Index => Math.Max(0, Array.FindIndex(Jets, j => j.Id == JetCatalog.Current(now())));
    private float Wide => Size.X / Jets.Length;

    private void Go(int i)
    {
        Sounds?.Invoke(true);
        pick(Jets[(i + Jets.Length) % Jets.Length].Id);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_left", true) || e.IsActionPressed("ui_right", true))
        {
            AcceptEvent();
            Go(Index + (e.IsAction("ui_left") ? -1 : 1));
        }
        else if (e is InputEventMouseMotion m && under != (int)(m.Position.X / Wide))
        {
            under = (int)(m.Position.X / Wide);
            QueueRedraw();
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } b)
        {
            AcceptEvent();
            Go((int)Math.Clamp(b.Position.X / Wide, 0, Jets.Length - 1));
        }
    }

    /// <summary>"F-16C Fighting Falcon" becomes "F-16C".</summary>
    public static string Short(JetDefinition j) => j.Name.StartsWith("Eurofighter") ? "Typhoon" : j.Name.StartsWith("JAS") ? "JAS 39E" : j.Name.Split(' ')[0];

    public override void _Draw()
    {
        int chosen = Index;
        float scale = (Wide - 16) / 20f;
        for (int i = 0; i < Jets.Length; i++)
        {
            bool on = i == chosen;
            var r = new Rect2(i * Wide + 3, 0, Wide - 6, Size.Y);
            DrawStyleBox(Ui.Box(on ? new Color(0.10f, 0.075f, 0.05f, 0.92f) : Ui.Glass with { A = i == under ? 0.92f : 0.66f }, 6, 0, on ? Ui.Accent with { A = 0.55f + 0.45f * Hot } : i == under ? Ui.Soft with { A = 0.6f } : null), r);
            JetSketch s = JetSketch.Of(Jets[i].Id);
            // Big ones are drawn a little smaller than true, or the small ones would be dots.
            float fit = Math.Min((Wide - 14) / s.Size.Y, 116 / s.Size.X), even = Math.Min(fit, scale * 1.25f);
            fit = Mathf.Lerp(even, fit, 0.6f);
            s.Draw(this, new Vector2(r.GetCenter().X, 68), fit, on ? Ui.Accent : i == under ? Ui.Text : new Color(0.62f, 0.67f, 0.72f));
            Ui.Write(this, Ui.Bold, r.GetCenter().X, Size.Y - 20, Short(Jets[i]), 17, on ? Colors.White : Ui.Soft, HorizontalAlignment.Center, Wide);
        }
    }
}

/// <summary>Every key and button, in a card.</summary>
public sealed partial class KeyCard : Control
{
    private static readonly GameAction[] Keys =
    {
        GameAction.NoseDown, GameAction.NoseUp, GameAction.RollLeft, GameAction.RollRight, GameAction.ThrottleUp, GameAction.ThrottleDown, GameAction.Airbrake, GameAction.Gear,
        GameAction.Lights, GameAction.Camera, GameAction.LookBack, GameAction.RadarZoom, GameAction.Respawn, GameAction.Pause, GameAction.Fullscreen, GameAction.Help,
    };
    private readonly Controls controls;

    public KeyCard(Controls controls)
    {
        this.controls = controls;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = Measure(controls);
    }

    public static Vector2 Measure(Controls controls) => new(controls.PadConnected ? 700 : 560, 130 + Keys.Length * 34);

    public static void Paint(CanvasItem c, Controls controls, Vector2 at)
    {
        bool pad = controls.PadConnected;
        Vector2 size = Measure(controls);
        float x = at.X, y = at.Y, w = size.X;
        c.DrawStyleBox(Ui.Box(Ui.Glass with { A = 0.88f }, 8, 0, Ui.Line), new Rect2(at, size));
        Ui.Write(c, Ui.Bold, x + 32, y + 42, "CONTROLS", 32, Ui.Text);
        Ui.Write(c, Ink.Font, x + 32, y + 76, "No rudder: roll, then pull to turn. Move the mouse to look around.", 18, Ui.Soft);
        for (int i = 0; i < Keys.Length; i++)
        {
            float line = y + 118 + i * 34;
            if (i % 2 == 0) c.DrawRect(new Rect2(x + 16, line - 17, w - 32, 34), new Color(1, 1, 1, 0.03f));
            Ui.Write(c, Ink.Font, x + 32, line, Controls.Labels[Keys[i]], 20, Ui.Soft);
            Ui.Write(c, Ui.Bold, pad ? x + w - 210 : x + w - 32, line, controls.KeyLabel(Keys[i]), 20, Ui.Text, HorizontalAlignment.Right);
            if (pad) Ui.Write(c, Ui.Bold, x + w - 32, line, controls.ButtonLabel(Keys[i]), 20, Ui.Accent, HorizontalAlignment.Right);
        }
    }

    public override void _Draw() => Paint(this, controls, Vector2.Zero);
}

/// <summary>The chosen jet and its figures, for the corner of the main menu and the loading screen.</summary>
public sealed partial class JetCard : Control
{
    private readonly JetDefinition jet;
    private readonly string pilot;

    public JetCard(JetDefinition jet, string pilot)
    {
        (this.jet, this.pilot) = (jet, pilot);
        CustomMinimumSize = new Vector2(500, 132);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Draw()
    {
        DrawStyleBox(Ui.Box(Ui.Glass with { A = 0.62f }, 8, 0, Ui.Line), new Rect2(Vector2.Zero, Size));
        JetSketch s = JetSketch.Of(jet.Id);
        s.Draw(this, new Vector2(66, Size.Y / 2), Math.Min(104 / s.Size.X, 104 / s.Size.Y), Ui.Accent);
        Airframe? a = jet.Flight.Real;
        Ui.Write(this, Ink.Font, 134, 28, pilot, 18, Ui.Soft);
        Ui.Write(this, Ui.Bold, 134, 58, jet.Name, 23, Ui.Text);
        if (a is not null) Ui.Write(this, Ink.Font, 134, 90, $"Mach {a.HighMach:0.00}   ·   {jet.Flight.MaxG:0.#} G   ·   {a.WetThrust / a.Mass / 9.81:0.00} thrust/weight", 18, Ui.Soft);
    }
}