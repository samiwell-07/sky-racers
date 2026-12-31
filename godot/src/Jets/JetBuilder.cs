using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public enum Wrap { Factory, Tactical, Splinter, Woodland }
public enum CanopyTint { Factory, Smoke, Amber, Blue }

/// <summary>How a pilot painted a jet.</summary>
public sealed record JetLook(Wrap Wrap = Wrap.Factory, bool Gloss = false, CanopyTint Canopy = CanopyTint.Factory, string Number = "")
{
    public static readonly JetLook Factory = new();
}

/// <summary>Smooth curves through a body's slices, without overshooting between them.</summary>
public sealed class SectionCurve
{
    private const int Channels = 7;
    private readonly double[] f;
    private readonly double[,] v, slope;

    public SectionCurve(Section[] s)
    {
        int n = s.Length;
        f = s.Select(p => p.F).ToArray();
        v = new double[n, Channels];
        slope = new double[n, Channels];
        for (int i = 0; i < n; i++)
        {
            double[] c = { s[i].W, s[i].Up, s[i].Down, s[i].Y, s[i].N, s[i].M, s[i].X };
            for (int k = 0; k < Channels; k++) v[i, k] = c[k];
        }
        for (int k = 0; k < Channels; k++)
        {
            double Step(int i) => (v[i + 1, k] - v[i, k]) / (f[i + 1] - f[i]);
            for (int i = 0; i < n; i++)
            {
                if (i == 0 || i == n - 1)
                {
                    slope[i, k] = Step(i == 0 ? 0 : n - 2);
                    continue;
                }
                // Level where the curve turns, otherwise the harmonic mean of both sides.
                double a = Step(i - 1), b = Step(i);
                slope[i, k] = a * b <= 0 ? 0 : 2 * a * b / (a + b);
            }
        }
    }

    public double First => f[0];
    public double Last => f[^1];

    public Section At(double x)
    {
        x = Math.Clamp(x, f[0], f[^1]);
        int i = 0;
        while (i < f.Length - 2 && x > f[i + 1]) i++;
        double h = f[i + 1] - f[i], t = (x - f[i]) / h, t2 = t * t, t3 = t2 * t;
        double C(int k) => (2 * t3 - 3 * t2 + 1) * v[i, k] + (t3 - 2 * t2 + t) * h * slope[i, k] + (-2 * t3 + 3 * t2) * v[i + 1, k] + (t3 - t2) * h * slope[i + 1, k];
        return new Section(x, C(0), C(1), C(2), C(3), C(4), C(5), C(6));
    }

    /// <summary>Good places for rows of points: every slice, and `between` more in each gap.</summary>
    public List<double> Rows(int between, double from, double to)
    {
        var rows = new List<double> { from };
        for (int i = 0; i < f.Length - 1; i++)
            for (int k = 0; k <= between; k++)
            {
                double x = f[i] + (f[i + 1] - f[i]) * k / (between + 1.0);
                if (x > from + 0.02 && x < to - 0.02) rows.Add(x);
            }
        rows.Add(to);
        return rows;
    }
}

/// <summary>Builds the visible jet from its design: lofted body, hollow intakes, real wing sections, nozzles, gear and moving parts.</summary>
public sealed partial class JetBuilder
{
    private readonly JetDesign d;
    private readonly AirView air;
    private readonly SectionCurve body;
    private readonly MeshWriter paint = new(), dark = new() { WideColors = true }, cabin = new() { WideColors = true };
    private readonly List<ShaderMaterial> materials = new();
    private readonly JetModel model = new();
    private ShaderMaterial paintMaterial = null!, darkMaterial = null!, rubberMaterial = null!;

    private static readonly Color Plain = Colors.White, Moving = new(1, 1, 1, 0.9f), Metal = new(0.40f, 0.38f, 0.36f, 0), Lip = new(0.29f, 0.27f, 0.26f, 0), Burnt = new(0.17f, 0.145f, 0.13f, 0), Hollow = new(0.10f, 0.10f, 0.105f);

    /// <summary>For parked and distant jets: a seventh of the triangles.</summary>
    private readonly bool coarse;

    private JetBuilder(JetDesign design, AirView air, bool coarse)
    {
        this.coarse = coarse;
        d = design;
        this.air = air;
        body = new SectionCurve(design.Body);
    }

    public static JetModel Build(JetDefinition jet, JetLook look, AirView air, float ghost = 1, bool coarse = false) => new JetBuilder(JetDesign.Get(jet.Id), air, coarse).Make(jet, look, ghost);

    private ShaderMaterial Material(string shader, params (string Name, Variant Value)[] values)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{shader}.gdshader") };
        m.SetShaderParameter("noise_map", Noise.Texture);
        foreach (var (name, value) in values) m.SetShaderParameter(name, value);
        materials.Add(m);
        return air.Register(m);
    }

    private JetModel Make(JetDefinition jet, JetLook look, float ghost)
    {
        (int a, int b, int c) = look.Wrap switch
        {
            Wrap.Tactical => (0x515e69, 0x374652, 0x738591),
            Wrap.Splinter => (0x7d929a, 0x394751, 0xc3cdd0),
            Wrap.Woodland => (0x637448, 0x393e28, 0x69543c),
            _ => (jet.Paint.Base, jet.Paint.Dark, jet.Paint.Light),
        };
        static Color Rgb(int v) => new(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
        paintMaterial = Material("jet", ("paint_a", Rgb(a)), ("paint_b", Rgb(b)), ("paint_c", Rgb(c)), ("wrap", (int)look.Wrap), ("finish", look.Gloss ? 0.2f : 0.6f), ("tail_z", (float)Z(d.Engines.Max(e => e.End))), ("ghost", ghost));
        // Markings: on the wings in front of the flaps, and on the sides behind the cockpit.
        double wx = d.Glove is null ? d.Wing.Outline.Max(p => p.X) * 0.62 : 2.25;
        var (wf, wb) = Edges((d.Glove ?? d.Wing).Outline, wx);
        double chord = wb - wf - (d.Glove is null ? 0.7 : 0), sideF = Math.Min(d.Canopy.F1 + 1.3, d.Center + 0.6), size = Math.Min(d.Body.Max(s => s.Down) * 0.5, 0.42);
        Section flank = body.At(sideF);
        paintMaterial.SetShaderParameter("nation", jet.Country switch { "USA" => jet.Id is "sr71" or "f14" or "f15" ? 1 : 2, "Europe" => 3, "Sweden" => 4, "Russia" => 5, _ => 0 });
        paintMaterial.SetShaderParameter("wing_mark", new Vector3((float)wx, (float)Z(wf + chord * 0.55), (float)Math.Min(0.62, chord * 0.20)));
        paintMaterial.SetShaderParameter("side_mark", new Vector3((float)Z(sideF), (float)(flank.Y - flank.Down * 0.35), jet.Id == "sr71" ? 0 : (float)size));
        darkMaterial = Material("part", ("tint", Rgb(0x2b2f33)), ("metal", 0.4f), ("rough", 0.5f));
        rubberMaterial = Material("part", ("tint", Rgb(0x1a1a1b)), ("rough", 0.85f), ("grain", 3f));
        Color glass = look.Canopy switch { CanopyTint.Smoke => Rgb(0x414958), CanopyTint.Amber => Rgb(0xdf952f), CanopyTint.Blue => Rgb(0x4189c0), _ => Rgb(jet.Id is "f16" or "f22" or "f35" ? 0x7a5f28 : 0x59615c) };
        ShaderMaterial glassMaterial = Material("glass", ("tint", glass));

        Hull();
        foreach (Pod p in d.Pods) foreach (int side in p.Mirror ? new[] { 1, -1 } : new[] { 1 }) Tube(p, side);
        Wings();
        Tails();
        foreach (EngineShape e in d.Engines) Exhaust(e);
        foreach (Store s in d.Stores) foreach (int side in new[] { 1, -1 }) Hang(s, side);
        Cockpit(glassMaterial);
        Markings(look, jet.Paint.Marking);
        Part(model.Root, "body", paint, paintMaterial);
        Part(model.Root, "body-dark", dark, darkMaterial);
        model.Cabin = Part(model.Root, "cabin", cabin, darkMaterial);
        Gear();
        model.Materials = materials;
        model.Air = air;
        model.Size = new Vector3((float)d.Span, 0, (float)d.Length);
        return model;
    }

    private static MeshInstance3D Part(Node3D parent, string name, MeshWriter w, Material material)
    {
        var node = new MeshInstance3D { Name = name, Mesh = w.Build(material) };
        parent.AddChild(node);
        return node;
    }

    private Node3D Pivot(Vector3 at, float turn = 0, Node3D? parent = null)
    {
        var node = new Node3D { Position = at, Rotation = new Vector3(0, turn, 0) };
        (parent ?? model.Root).AddChild(node);
        return node;
    }

    // ------------------------------------------------------------------ shapes

    private double Z(double f) => f - d.Center;
    private static Vector3 V(double x, double y, double z) => new((float)x, (float)y, (float)z);

    private readonly record struct Point(Vector3 P, Vector3 N);

    private static void Triangle(MeshWriter w, in Point a, in Point b, in Point c, Color color)
    {
        Vector3 cross = (b.P - a.P).Cross(c.P - a.P);
        if (cross.LengthSquared() < 1e-13f) return;
        // Godot's front faces are clockwise.
        bool swap = cross.Dot(a.N + b.N + c.N) > 0;
        w.Add(a.P, a.N, color);
        w.Add(swap ? c.P : b.P, swap ? c.N : b.N, color);
        w.Add(swap ? b.P : c.P, swap ? b.N : c.N, color);
    }

    /// <summary>A grid of points; the normals decide which side is seen.</summary>
    private static void Sheet(MeshWriter w, int rows, int cols, Func<int, int, Point> at, Color color)
    {
        var p = new Point[rows, cols];
        for (int i = 0; i < rows; i++) for (int j = 0; j < cols; j++) p[i, j] = at(i, j);
        for (int i = 0; i < rows - 1; i++)
        {
            for (int j = 0; j < cols - 1; j++)
            {
                Triangle(w, p[i, j], p[i, j + 1], p[i + 1, j], color);
                Triangle(w, p[i, j + 1], p[i + 1, j + 1], p[i + 1, j], color);
            }
        }
    }

    /// <summary>A point on a slice's outline: angle 0 = right, 90 degrees = top.</summary>
    private static (double X, double Y) Outline(in Section s, double a)
    {
        double c = Math.Cos(a), k = Math.Sin(a), n = k >= 0 ? s.N : s.M, r = Math.Pow(Math.Pow(Math.Abs(c), n) + Math.Pow(Math.Abs(k), n), -1 / n);
        return (s.X + s.W * c * r, s.Y + (k >= 0 ? s.Up : s.Down) * k * r);
    }

    /// <summary>
    /// A skin over slices from `from` to `to`. The upper and the lower half are separate sheets, so that
    /// a sharp edge between them stays sharp while a round body is smooth all the way around.
    /// </summary>
    /// <param name="shift">Moves points back depending on their place in the slice, for slanted openings.</param>
    /// <param name="grow">Scales the slices, for walls inside or around others.</param>
    private void Loft(MeshWriter w, SectionCurve curve, double from, double to, Color color, int side = 1, Func<double, double, double, double>? shift = null, double grow = 1, bool inside = false, int between = 3, int cols = 14)
    {
        if (coarse) (between, cols) = (between / 3, cols / 2);
        List<double> rows = curve.Rows(between, from, to);
        Vector3 At(double f, double a)
        {
            Section s = curve.At(f);
            s = s with { W = s.W * grow, Up = s.Up * grow, Down = s.Down * grow };
            var (x, y) = Outline(s, a);
            return V(side * x, y, Z(f + (shift?.Invoke(f, x, y) ?? 0)));
        }
        foreach (bool upper in new[] { true, false })
        {
            Sheet(w, rows.Count, cols, (i, j) =>
            {
                double a = (upper ? 0 : Math.PI) + Math.PI * j / (cols - 1), f = rows[i], a0 = a - 0.015, a1 = a + 0.015;
                Section s = curve.At(f);
                // At a sharp edge look to this half's own side only.
                bool sharp = s.N < 1.85 || s.M < 1.85;
                if (sharp && j == 0) a0 = a;
                if (sharp && j == cols - 1) a1 = a;
                Vector3 n = (At(f, a1) - At(f, a0)).Cross(At(Math.Min(f + 0.012, curve.Last), a) - At(Math.Max(f - 0.012, curve.First), a)).Normalized(), p = At(f, a);
                Vector3 outward = p - V(side * s.X, s.Y, Z(f));
                if (n.Dot(outward) < 0 != inside) n = -n;
                return new Point(p, n);
            }, color);
        }
    }

    /// <summary>A round part along the jet from (radius, F) pairs.</summary>
    private void Round(MeshWriter w, double x, double y, (double R, double F)[] line, Color color, bool inside = false, int around = 28, double flatY = 1)
    {
        if (coarse) around = Math.Max(5, around / 3);
        Sheet(w, line.Length, around + 1, (i, j) =>
        {
            double a = Math.PI * 2 * j / around;
            var (r0, f0) = line[Math.Max(0, i - 1)];
            var (r1, f1) = line[Math.Min(line.Length - 1, i + 1)];
            double lean = Math.Atan2(r0 - r1, Math.Max(1e-6, Math.Abs(f1 - f0)) * Math.Sign(f1 - f0 + 1e-9));
            Vector3 n = V(Math.Cos(a) * Math.Cos(lean), Math.Sin(a) * Math.Cos(lean) / flatY, Math.Sin(lean)).Normalized();
            return new Point(V(x + Math.Cos(a) * line[i].R, y + Math.Sin(a) * line[i].R * flatY, Z(line[i].F)), inside ? -n : n);
        }, color);
    }

    private void Ellipsoid(MeshWriter w, Vector3 center, Vector3 half, Color c, int around, int along)
    {
        if (coarse) (around, along) = (around / 2, along / 2);
        Sheet(w, along + 1, around + 1, (i, j) =>
        {
            double a = Math.PI * i / along, b = Math.PI * 2 * j / around;
            Vector3 u = V(Math.Sin(a) * Math.Cos(b), Math.Sin(a) * Math.Sin(b), Math.Cos(a));
            return new Point(center + u * half, (u / half).Normalized());
        }, c);
    }

    // ------------------------------------------------------------------ body and intakes

    private void Hull()
    {
        double split = d.Radome > 0 && d.RadomeShade < 1 ? d.Radome : 0;
        if (split > 0) Loft(paint, body, body.First, split, new Color((float)d.RadomeShade, (float)d.RadomeShade, (float)d.RadomeShade));
        Loft(paint, body, Math.Max(split, body.First), body.Last, Plain, between: 4, cols: 16);
        Section nose = body.At(0), tail = body.At(body.Last);
        if (d.Probe > 0) Round(dark, 0, nose.Y, new[] { (0.030, 0.12), (0.022, -d.Probe * 0.75), (0.010, -d.Probe * 0.78), (0.007, -d.Probe) }, Plain, around: 8);
        // Closes the back between the engines.
        Sheet(dark, 2, 25, (i, j) =>
        {
            var (x, y) = Outline(tail with { W = tail.W * i, Up = tail.Up * i, Down = tail.Down * i }, Math.PI * 2 * j / 24);
            return new Point(V(i == 0 ? 0 : x, i == 0 ? tail.Y : y, Z(body.Last - 0.01)), Vector3.Back);
        }, new Color(1.4f, 1.4f, 1.45f));
        if (d.Gun)
        {
            // Seven barrels, a little left of the middle because the nose wheel sits on the right.
            for (int k = 0; k < 7; k++)
            {
                double a = Math.PI * 2 * k / 7;
                Round(dark, Math.Cos(a) * 0.085, nose.Y - 0.08 + Math.Sin(a) * 0.085, new[] { (0.028, 0.2), (0.028, -0.42), (0.0, -0.42) }, new Color(2.2f, 2.2f, 2.3f), around: 8);
            }
            Round(dark, 0, nose.Y - 0.08, new[] { (0.135, 0.15), (0.135, -0.20), (0.0, -0.20) }, new Color(0.9f, 0.9f, 0.95f), around: 18);
        }
        // Small aerials on the back and belly.
        double behind = Math.Min(d.Canopy.F1 + 1.4, d.Center + 1);
        Blade(behind, true);
        Blade(d.Center - 1.2, false);
    }

    private void Blade(double f, bool top)
    {
        Section s = body.At(f);
        double y = top ? s.Y + s.Up - 0.03 : s.Y - s.Down + 0.03, h = top ? 0.24 : -0.2;
        dark.Box(stackalloc[] { V(-0.016, y, Z(f)), V(0.016, y, Z(f)), V(0.016, y, Z(f + 0.38)), V(-0.016, y, Z(f + 0.38)), V(-0.008, y + h, Z(f + 0.22)), V(0.008, y + h, Z(f + 0.22)), V(0.008, y + h, Z(f + 0.40)), V(-0.008, y + h, Z(f + 0.40)) }, new Color(3, 3.1f, 3.2f));
    }

    private void Tube(Pod p, int side)
    {
        var curve = new SectionCurve(p.Sections);
        Section front = p.Sections[0];
        double f0 = front.F, reach = 1.1 + p.LipDown + p.LipOut;
        double Shift(double f, double x, double y)
        {
            double fade = 1 - MathUtil.Smoothstep(0, reach, f - f0);
            if (fade <= 0) return 0;
            double down = (front.Y + front.Up - y) / (front.Up + front.Down), outward = (x - front.X + front.W) / (2 * front.W);
            return fade * (p.LipDown * Math.Clamp(down, 0, 1) + (p.Mirror ? p.LipOut * Math.Clamp(outward, 0, 1) : 0));
        }
        Loft(paint, curve, curve.First, curve.Last, Plain, side, Shift, between: p.Open ? 4 : 3);
        if (!p.Open) return;

        // The rounded edge, then the hollow duct behind it.
        const double wall = 0.93;
        double depth = p.Fan ? 0.42 : Math.Min(2.6, (curve.Last - f0) * 0.5);
        Sheet(paint, 4, 41, (i, j) =>
        {
            double a = Math.PI * 2 * j / 40, t = i / 3.0, grow = 1 - (1 - wall) * t, bulge = Math.Sin(t * Math.PI) * 0.03;
            var (x, y) = Outline(front with { W = front.W * grow, Up = front.Up * grow, Down = front.Down * grow }, a);
            Vector3 radial = V(side * (x - front.X), y - front.Y, 0).Normalized();
            return new Point(V(side * x, y, Z(f0 + Shift(f0, x, y) - bulge)), (radial * (float)(1 - 2 * t) * 0.8f + Vector3.Forward).Normalized());
        }, new Color(0.9f, 0.9f, 0.9f));
        const int rows = 7;
        Sheet(paint, rows, 41, (i, j) =>
        {
            double a = Math.PI * 2 * j / 40, t = i / (rows - 1.0), grow = wall * (1 - 0.18 * t), n = MathUtil.Lerp(front.N, 2, t), m = MathUtil.Lerp(front.M, 2, t);
            var (x, y) = Outline(front with { W = front.W * grow, Up = front.Up * grow, Down = front.Down * grow, N = n, M = m }, a);
            return new Point(V(side * x, y, Z(f0 + Shift(f0, x, y) * (1 - t) + depth * t)), V(side * (front.X - x), front.Y - y, 0).Normalized());
        }, p.Fan ? new Color(0.5f, 0.5f, 0.52f) : (Hollow * 2.2f) with { A = 1 });
        double back = f0 + depth;
        Vector3 hub = V(side * front.X, front.Y, Z(back));
        Sheet(dark, 2, 33, (i, j) => new Point(i == 0 ? hub : hub + V(Math.Cos(Math.PI * 2 * j / 32) * front.W * 0.8, Math.Sin(Math.PI * 2 * j / 32) * Math.Max(front.Up, front.Down) * 0.8, 0), Vector3.Forward), new Color(0.35f, 0.35f, 0.37f));
        // Fan blades, big ones on an open engine, small ones deep inside an intake.
        int blades = p.Fan ? 26 : 18;
        double r = Math.Min(front.W, Math.Min(front.Up, front.Down)) * (p.Fan ? 0.92 : 0.78);
        for (int k = 0; k < blades; k++)
        {
            double a = Math.PI * 2 * k / blades, b = a + Math.PI * 1.5 / blades;
            Vector3 P(double q, double rr, double z) => hub + V(Math.Cos(q) * rr, Math.Sin(q) * rr, -z);
            dark.Quad(P(a, r * 0.25, 0.10), P(b, r * 0.25, 0.02), P(b, r, 0.02), P(a, r, 0.12), new Color(3.6f, 3.6f, 3.7f), hub + V(0, 0, 1));
        }
        Round(dark, side * front.X, front.Y, new[] { (0.0, back - r * 0.62), (r * 0.12, back - r * 0.5), (r * 0.22, back - r * 0.3), (r * 0.27, back) }, new Color(4.5f, 4.5f, 4.4f), around: 18);
        if (p.Spike <= 0) return;
        Round(paint, side * front.X, front.Y, new[] { (0.004, f0 - p.Spike), (front.W * 0.30, f0 - p.Spike * 0.5), (front.W * 0.58, f0 + 0.05), (front.W * 0.66, f0 + 0.7), (front.W * 0.5, f0 + depth) }, new Color(0.8f, 0.8f, 0.8f), around: 28);
    }

    // ------------------------------------------------------------------ cockpit

    private void Cockpit(ShaderMaterial glassMaterial)
    {
        CanopyShape c = d.Canopy;
        double a = c.Peak - c.F0, b = c.F1 - c.Peak;
        Section S(double f, double w, double h) => new(f, c.W * w, c.H * h, 0.05, c.Y, 2.15, 2);
        var dome = new SectionCurve(new[]
        {
            S(c.F0, .30, .03), S(c.F0 + a * .28, .66, .40), S(c.F0 + a * .55, .88, .74), S(c.F0 + a * .8, .98, .94), S(c.Peak, 1, 1),
            S(c.Peak + b * .22, 1, .98), S(c.Peak + b * .5, c.Seats > 1 ? .98 : .92, c.Seats > 1 ? .96 : .84), S(c.Peak + b * .78, c.Seats > 1 ? .84 : .72, c.Seats > 1 ? .74 : .54), S(c.F1, .34, .10),
        });
        var glass = new MeshWriter();
        List<double> rows = dome.Rows(2, dome.First, dome.Last);
        Vector3 At(double f, double angle)
        {
            var (x, y) = Outline(dome.At(f), angle);
            return V(x, y, Z(f));
        }
        Sheet(glass, rows.Count, 25, (i, j) =>
        {
            double angle = Math.PI * j / 24, f = rows[i];
            Vector3 n = (At(f, angle + 0.02) - At(f, angle - 0.02)).Cross(At(Math.Min(f + 0.02, dome.Last), angle) - At(Math.Max(f - 0.02, dome.First), angle)).Normalized(), p = At(f, angle);
            return new Point(p, n.Dot(p - V(0, c.Y, Z(f))) < 0 ? -n : n);
        }, Plain);
        model.Canopy = Part(model.Root, "canopy", glass, glassMaterial);
        model.Canopy.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        // A dark lining that hides the body's skin under the glass, and the frame along its foot.
        var tub = new Color(0.55f, 0.56f, 0.6f);
        Sheet(cabin, rows.Count, 13, (i, j) =>
        {
            double f = rows[i], angle = Math.PI * j / 12;
            Section s = dome.At(f), hull = body.At(f);
            double sill = Math.Min(hull.Y + hull.Up - c.Y + 0.05, s.Up * 0.9);
            var (x, y) = Outline(s with { W = s.W * 0.94, Up = Math.Max(0.01, sill), N = 3 }, angle);
            return new Point(V(x, y, Z(f)), V(Math.Cos(angle) * 0.4, 1, 0).Normalized());
        }, tub);
        Color frame = new(1.3f, 1.35f, 1.4f);
        void Arch(double f, float thick)
        {
            const int n = 18;
            for (int i = 0; i < n; i++) cabin.Beam(At(f, Math.PI * i / n) * new Vector3(1.012f, 1.004f, 1), At(f, Math.PI * (i + 1) / n) * new Vector3(1.012f, 1.004f, 1), thick, frame);
        }
        if (c.Bow > 0) Arch(c.Bow, 0.055f);
        if (c.Seats > 1) Arch(c.Peak + b * .35, 0.05f);
        Arch(c.Peak + b * .8, 0.05f);
        for (int s = 0; s < c.Seats; s++)
        {
            double f = c.Peak + s * Math.Min(1.55, b * 0.42), y = c.Y + s * 0.04, h = c.H, k = Math.Min(1, h / 0.6);
            // Seat, shoulders, helmet with visor, and the panel in front.
            cabin.Box(stackalloc[] { V(-0.23, y, Z(f + 0.38)), V(0.23, y, Z(f + 0.38)), V(0.23, y, Z(f + 0.62)), V(-0.23, y, Z(f + 0.62)), V(-0.17, y + h * 0.80, Z(f + 0.55)), V(0.17, y + h * 0.80, Z(f + 0.55)), V(0.17, y + h * 0.80, Z(f + 0.74)), V(-0.17, y + h * 0.80, Z(f + 0.74)) }, new Color(1.0f, 1.0f, 1.05f));
            Ellipsoid(cabin, V(0, y + h * 0.16, Z(f + 0.24)), V(0.25, 0.23 * k, 0.17), new Color(1.6f, 1.9f, 1.2f), 16, 10);
            Ellipsoid(cabin, V(0, y + h * 0.54, Z(f + 0.17)), V(0.135 * k, 0.155 * k, 0.165 * k), new Color(5.0f, 5.1f, 5.2f), 18, 12);
            Ellipsoid(cabin, V(0, y + h * 0.51, Z(f + 0.06)), V(0.115 * k, 0.085 * k, 0.095 * k), new Color(0.2f, 0.2f, 0.25f), 14, 8);
            cabin.Box(stackalloc[] { V(-0.30, y, Z(f - 0.95)), V(0.30, y, Z(f - 0.95)), V(0.33, y, Z(f - 0.50)), V(-0.33, y, Z(f - 0.50)), V(-0.22, y + h * 0.26, Z(f - 0.90)), V(0.22, y + h * 0.26, Z(f - 0.90)), V(0.28, y + h * 0.36, Z(f - 0.55)), V(-0.28, y + h * 0.36, Z(f - 0.55)) }, new Color(0.4f, 0.4f, 0.42f));
        }
    }
}
