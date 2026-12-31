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

/// <summary>Builds the visible jet from its design: smooth wings, body, engines, gear and moving surfaces.</summary>
public sealed class JetBuilder
{
    private readonly JetDesign d;
    private readonly AirView air;
    private readonly MeshWriter paint = new(), dark = new() { WideColors = true }, cabin = new() { WideColors = true };
    private readonly List<ShaderMaterial> materials = new();
    private readonly JetModel model = new();
    private ShaderMaterial paintMaterial = null!, darkMaterial = null!, rubberMaterial = null!;

    private static readonly Color Plain = Colors.White, Metal = new(0.42f, 0.4f, 0.38f, 0), Lip = new(0.3f, 0.28f, 0.27f, 0);

    private JetBuilder(JetDesign design, AirView air)
    {
        d = design;
        this.air = air;
    }

    public static JetModel Build(JetDefinition jet, JetLook look, AirView air, float ghost = 1) => new JetBuilder(JetDesign.Get(jet.Id), air).Make(jet, look, ghost);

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
        double tail = d.Engines.Max(e => e.Z + e.Length / 2);
        (int a, int b, int c) = look.Wrap switch
        {
            Wrap.Tactical => (0x515e69, 0x374652, 0x738591),
            Wrap.Splinter => (0x7d929a, 0x394751, 0xc3cdd0),
            Wrap.Woodland => (0x637448, 0x393e28, 0x69543c),
            _ => (jet.Paint.Base, jet.Paint.Dark, jet.Paint.Light),
        };
        static Color Rgb(int v) => new(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
        paintMaterial = Material("jet", ("paint_a", Rgb(a)), ("paint_b", Rgb(b)), ("paint_c", Rgb(c)), ("wrap", (int)look.Wrap), ("finish", look.Gloss ? 0.2f : 0.6f), ("tail_z", (float)tail), ("ghost", ghost));
        darkMaterial = Material("part", ("tint", Rgb(0x2b2f33)), ("metal", 0.4f), ("rough", 0.5f));
        rubberMaterial = Material("part", ("tint", Rgb(0x1a1a1b)), ("rough", 0.85f), ("grain", 3f));
        Color glass = look.Canopy switch { CanopyTint.Smoke => Rgb(0x414958), CanopyTint.Amber => Rgb(0xdf952f), CanopyTint.Blue => Rgb(0x4189c0), _ => Rgb(0x6a5526) };
        ShaderMaterial glassMaterial = Material("glass", ("tint", glass));

        Body();
        Wings();
        Tail(jet, look);
        Engines();
        if (d.Stores) Stores();
        Part(model.Root, "body", paint, paintMaterial);
        Part(model.Root, "body-dark", dark, darkMaterial);
        model.Cabin = Part(model.Root, "cabin", cabin, darkMaterial);
        var canopy = new MeshWriter();
        Ellipsoid(canopy, V(0, d.Canopy.Y, d.Canopy.Z), V(d.Canopy.Width, d.Canopy.Height, d.Canopy.Length), Plain, 36, 20);
        model.Canopy = Part(model.Root, "canopy", canopy, glassMaterial);
        model.Canopy.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        Gear();
        model.Materials = materials;
        model.Air = air;
        return model;
    }

    private static MeshInstance3D Part(Node3D parent, string name, MeshWriter w, Material material)
    {
        var node = new MeshInstance3D { Name = name, Mesh = w.Build(material) };
        parent.AddChild(node);
        return node;
    }

    // ------------------------------------------------------------------ shapes

    private static Vector3 V(double x, double y, double z) => new((float)x, (float)y, (float)z);

    /// <summary>A grid of points with smooth normals. Rows and columns run so that the outside is on the left.</summary>
    private static void Surface(MeshWriter w, int rows, int cols, Func<int, int, Vector3> at, Color color, bool closed, bool flip = false)
    {
        var p = new Vector3[rows, cols];
        var n = new Vector3[rows, cols];
        for (int i = 0; i < rows; i++) for (int j = 0; j < cols; j++) p[i, j] = at(i, j);
        for (int i = 0; i < rows; i++)
        {
            for (int j = 0; j < cols; j++)
            {
                int j0 = closed ? (j + cols - 1) % cols : Math.Max(0, j - 1), j1 = closed ? (j + 1) % cols : Math.Min(cols - 1, j + 1);
                Vector3 across = p[i, j1] - p[i, j0], along = p[Math.Min(rows - 1, i + 1), j] - p[Math.Max(0, i - 1), j];
                // At a tip all points of the row are one: use the next row's directions.
                if (across.LengthSquared() < 1e-9f) across = i == 0 ? p[1, j1] - p[1, j0] : p[i - 1, j1] - p[i - 1, j0];
                Vector3 normal = along.Cross(across).Normalized();
                n[i, j] = flip ? -normal : normal;
            }
        }
        int last = closed ? cols : cols - 1;
        for (int i = 0; i < rows - 1; i++)
        {
            for (int j = 0; j < last; j++)
            {
                int k = (j + 1) % cols;
                void Corner(int r, int c) => w.Add(p[r, c], n[r, c], color);
                if (!flip)
                {
                    Corner(i, j); Corner(i, k); Corner(i + 1, j);
                    Corner(i, k); Corner(i + 1, k); Corner(i + 1, j);
                }
                else
                {
                    Corner(i, j); Corner(i + 1, j); Corner(i, k);
                    Corner(i, k); Corner(i + 1, j); Corner(i + 1, k);
                }
            }
        }
    }

    /// <summary>Smooth curve through the profile points (radius by distance forward).</summary>
    private static double Curve((double R, double F)[] p, double f)
    {
        int i = 0;
        while (i < p.Length - 2 && f > p[i + 1].F) i++;
        double h = p[i + 1].F - p[i].F, t = Math.Clamp((f - p[i].F) / h, 0, 1);
        double Slope(int k) => k <= 0 ? (p[1].R - p[0].R) / (p[1].F - p[0].F) : k >= p.Length - 1 ? (p[^1].R - p[^2].R) / (p[^1].F - p[^2].F) : (p[k + 1].R - p[k - 1].R) / (p[k + 1].F - p[k - 1].F);
        double t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * p[i].R + (t3 - 2 * t2 + t) * h * Slope(i) + (-2 * t3 + 3 * t2) * p[i + 1].R + (t3 - t2) * h * Slope(i + 1);
    }

    private static void Ellipsoid(MeshWriter w, Vector3 center, Vector3 half, Color c, int around, int along) =>
        Surface(w, along + 1, around, (i, j) =>
        {
            double a = Math.PI * i / along, b = Math.PI * 2 * j / around;
            return center + V(Math.Sin(a) * Math.Cos(b) * half.X, Math.Sin(a) * Math.Sin(b) * half.Y, Math.Cos(a) * half.Z);
        }, c, true);

    /// <summary>A tube along Z with a radius per point; the outside faces outward when Z falls.</summary>
    private static void Tube(MeshWriter w, double x, double y, (double R, double Z)[] points, Color c, int around = 32, double flatX = 1, double flatY = 1, bool boxy = false) =>
        Surface(w, points.Length, around, (i, j) =>
        {
            double a = Math.PI * 2 * j / around, cos = Math.Cos(a), sin = Math.Sin(a);
            if (boxy)
            {
                cos = Math.Sign(cos) * Math.Pow(Math.Abs(cos), 0.45);
                sin = Math.Sign(sin) * Math.Pow(Math.Abs(sin), 0.45);
            }
            return V(x + cos * points[i].R * flatX, y + sin * points[i].R * flatY, points[i].Z);
        }, c, true);

    // ------------------------------------------------------------------ body

    private double HullRadius(double z) => -z > d.Profile[^1].F ? 0 : Curve(d.Profile, Math.Max(-z, d.Profile[0].F));

    private void Body()
    {
        double front = d.Profile[^1].F, back = d.Profile[0].F;
        const int rows = 56;
        // Slightly squared shoulders and a flatter belly look more like a fighter than an egg.
        Vector3 Hull(double r, double f, double a)
        {
            double cos = Math.Cos(a), sin = Math.Sin(a);
            double x = Math.Sign(cos) * Math.Pow(Math.Abs(cos), 0.86), y = Math.Sign(sin) * Math.Pow(Math.Abs(sin), sin < 0 ? 0.8 : 0.95);
            return V(x * r * d.Width, y * r * d.Height * (sin < 0 ? 0.94 : 1), -f);
        }
        Surface(paint, rows, 44, (i, j) =>
        {
            double f = back + (front - back) * i / (rows - 1);
            return Hull(Curve(d.Profile, f), f, Math.PI * 2 * j / 44);
        }, Plain, true);
        Surface(paint, 14, 44, (i, j) =>
        {
            double t = i / 13.0, f = front + (d.Radome[^1].F - front) * (1 - Math.Pow(1 - t, 1.6));
            return Hull(Math.Max(0, i == 13 ? 0 : Curve(d.Radome, f)), f, Math.PI * 2 * j / 44);
        }, new Color(0.62f, 0.64f, 0.66f), true);
        // Pitot tube on the nose.
        Tube(dark, 0, 0, new[] { (0.028, -d.Radome[^1].F + 0.3), (0.022, -d.Radome[^1].F - 0.75), (0.004, -d.Radome[^1].F - 0.95) }, Plain, 8);

        double spine = HullRadius(0.1) * d.Height * 0.86;
        Ellipsoid(paint, V(0, spine, 0.1), V(d.Canopy.Width * 0.8, 0.26, 4.2), Plain, 24, 24);
        // Cockpit shell, seat and pilot under the glass.
        CanopyShape c = d.Canopy;
        Ellipsoid(cabin, V(0, c.Y - 0.1, c.Z), V(c.Width * 0.94, c.Height * 0.55, c.Length * 0.96), Plain, 28, 16);
        cabin.Box(stackalloc[] { V(-0.24, c.Y, c.Z + 0.35), V(0.24, c.Y, c.Z + 0.35), V(0.24, c.Y, c.Z + 0.6), V(-0.24, c.Y, c.Z + 0.6), V(-0.2, c.Y + c.Height * 0.72, c.Z + 0.55), V(0.2, c.Y + c.Height * 0.72, c.Z + 0.55), V(0.2, c.Y + c.Height * 0.72, c.Z + 0.75), V(-0.2, c.Y + c.Height * 0.72, c.Z + 0.75) }, Plain);
        Ellipsoid(cabin, V(0, c.Y + c.Height * 0.5, c.Z + 0.15), V(0.15, 0.17, 0.18), new Color(5.5f, 5.6f, 5.7f), 16, 12);
        Ellipsoid(cabin, V(0, c.Y + c.Height * 0.47, c.Z + 0.03), V(0.12, 0.09, 0.1), new Color(0.25f, 0.25f, 0.3f), 12, 8);
        // Frame around the glass and one bow in front of the pilot.
        for (int k = 0; k < 2; k++)
        {
            double z = k == 0 ? c.Z - c.Length * 0.42 : c.Z + c.Length * 0.38, s = Math.Sqrt(1 - Math.Pow((z - c.Z) / c.Length, 2)) * 1.012;
            for (int i = 0; i < 14; i++)
            {
                double a0 = Math.PI * i / 14, a1 = Math.PI * (i + 1) / 14;
                cabin.Beam(V(Math.Cos(a0) * c.Width * s, c.Y + Math.Sin(a0) * c.Height * s, z), V(Math.Cos(a1) * c.Width * s, c.Y + Math.Sin(a1) * c.Height * s, z), 0.055f, Plain);
            }
        }

        foreach (IntakeShape q in d.Intakes)
        {
            double f = q.Z - q.Length / 2, b = q.Z + q.Length / 2, side = Math.Sign(q.X) * 0.14;
            // Swept lip: the outer side starts further back.
            Surface(paint, 7, 32, (i, j) =>
            {
                double t = i / 6.0, a = Math.PI * 2 * j / 32, cos = Math.Cos(a), sin = Math.Sin(a);
                double bx = Math.Sign(cos) * Math.Pow(Math.Abs(cos), 0.4), by = Math.Sign(sin) * Math.Pow(Math.Abs(sin), 0.4);
                double r = t < 0.02 ? 0.97 : 1 - 0.3 * Math.Pow(Math.Max(0, 1 - t * 1.0) < 0.35 ? 1 - (1 - t) / 0.35 : 0, 2);
                double z = b + (f - b) * (1 - t) + (1 - t) * 0 + t * 0;
                z = f + (b - f) * t + (1 - t) * (1 - t) * bx * side * 2.2;
                return V(q.X + bx * r * q.Width / 2, q.Y + by * r * q.Height / 2, z);
            }, Plain, true, true);
            Surface(dark, 4, 32, (i, j) =>
            {
                double t = i / 3.0, a = Math.PI * 2 * j / 32, cos = Math.Cos(a), sin = Math.Sin(a);
                double bx = Math.Sign(cos) * Math.Pow(Math.Abs(cos), 0.4), by = Math.Sign(sin) * Math.Pow(Math.Abs(sin), 0.4), r = i == 3 ? 0 : 0.97 - 0.17 * Math.Min(1, t * 1.5);
                return V(q.X + bx * r * q.Width / 2, q.Y + by * r * q.Height / 2, f + Math.Min(t, 0.67) * 2.4 + (1 - t) * (1 - t) * bx * side * 2.2);
            }, new Color(0.35f, 0.35f, 0.36f, 0.35f), true);
        }
        // Small aerials.
        dark.Box(stackalloc[] { V(-0.02, spine + 0.1, 1.2), V(0.02, spine + 0.1, 1.2), V(0.02, spine + 0.1, 1.75), V(-0.02, spine + 0.1, 1.75), V(-0.01, spine + 0.62, 1.6), V(0.01, spine + 0.62, 1.6), V(0.01, spine + 0.62, 1.8), V(-0.01, spine + 0.62, 1.8) }, Plain);
    }

    // ------------------------------------------------------------------ wings and tail

    /// <summary>Front and back edge of an outline at position x along the span.</summary>
    private static (double Front, double Back) Edges((double X, double Z)[] outline, double x)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        for (int i = 0; i < outline.Length; i++)
        {
            var (ax, az) = outline[i];
            var (bx, bz) = outline[(i + 1) % outline.Length];
            if (x < Math.Min(ax, bx) - 1e-7 || x > Math.Max(ax, bx) + 1e-7) continue;
            if (Math.Abs(bx - ax) < 1e-7)
            {
                lo = Math.Min(lo, Math.Min(az, bz));
                hi = Math.Max(hi, Math.Max(az, bz));
                continue;
            }
            double z = az + (bz - az) * (x - ax) / (bx - ax);
            lo = Math.Min(lo, z);
            hi = Math.Max(hi, z);
        }
        return (lo, hi);
    }

    /// <summary>
    /// A wing with a real airfoil: round in front, sharp at the back, thinner toward the tip.
    /// `place` turns (span, chord, thickness) into a point; `cut` shortens the chord (for flaps).
    /// </summary>
    private static void Airfoil(MeshWriter w, (double X, double Z)[] outline, double thickness, Func<double, double, double, Vector3> place, Color color, bool flip, Func<double, double>? cut = null, IEnumerable<double>? breaks = null)
    {
        double min = outline.Min(p => p.X), max = outline.Max(p => p.X);
        var stations = outline.Select(p => p.X).Concat(breaks ?? Array.Empty<double>()).Concat(Enumerable.Range(0, 13).Select(i => min + (max - min) * i / 12)).Where(x => x >= min && x <= max).Distinct().OrderBy(x => x).ToList();
        stations[0] = min + 1e-4;
        stations[^1] = max - 1e-4;
        const int chord = 9, ring = chord * 2;
        double root = Edges(outline, stations[0]).Back - Edges(outline, stations[0]).Front;
        // One extra row closes the tip.
        Surface(w, stations.Count + 1, ring, (i, j) =>
        {
            double x = stations[Math.Min(i, stations.Count - 1)];
            var (front, back) = Edges(outline, x);
            if (cut is not null) back -= cut(x);
            double t = j <= chord ? j / (double)chord : (ring - j) / (double)chord, c = 1 - Math.Cos(t * Math.PI / 2), length = back - front;
            c = t * t * (3 - 2 * t) * 0.5 + t * 0.5;
            double thick = thickness * (0.35 + 0.65 * Math.Min(1, length / root)) * (cut is not null && cut(x) > 0 ? 1.15 : 1);
            double profile = 2.6 * (0.2969 * Math.Sqrt(c) - 0.126 * c - 0.3516 * c * c + 0.2843 * c * c * c - 0.1015 * c * c * c * c) * 1.9;
            if (cut is not null && cut(x) > 0) profile = Math.Max(profile, 0.32);
            double y = i == stations.Count ? 0 : profile * thick * (j <= chord ? 0.5 : -0.5);
            return place(x, front + c * length, y);
        }, color, true, flip);
    }

    private void Wings()
    {
        double Cut(double x) => Inside(d.Aileron, x) ? d.Aileron.Chord : Inside(d.Flap, x) ? d.Flap.Chord : 0;
        static bool Inside(WingControl c, double x) => x > c.X - c.Span / 2 && x < c.X + c.Span / 2;
        var breaks = new[] { d.Aileron, d.Flap }.SelectMany(c => new[] { c.X - c.Span / 2 - 0.004, c.X - c.Span / 2 + 0.004, c.X + c.Span / 2 - 0.004, c.X + c.Span / 2 + 0.004 }).ToArray();
        foreach (int side in new[] { 1, -1 })
        {
            Airfoil(paint, d.Wing, 0.3, (x, z, y) => V(side * x, y, z), Plain, side < 0, Cut, breaks);
            if (d.Canards is { } k) Airfoil(paint, k.Outline, 0.16, (x, z, y) => V(side * (k.X + x), k.Y + y, k.Z + z), Plain, side < 0);
            Node3D aileron = Control(d.Aileron, side), flap = Control(d.Flap, side), stab = Pivot(V(side * d.Stabilizer.X, d.Stabilizer.Y, d.Stabilizer.Z));
            var w = new MeshWriter();
            Airfoil(w, d.Stabilizer.Outline, 0.17, (x, z, y) => V(side * x, y, z), Plain, side < 0);
            Part(stab, "stabilizer", w, paintMaterial);
            if (side > 0) (model.AileronRight, model.FlapRight, model.StabilizerRight) = (aileron, flap, stab);
            else (model.AileronLeft, model.FlapLeft, model.StabilizerLeft) = (aileron, flap, stab);
        }
        double tip = d.Wing.Max(p => p.X) - 0.03;
        var (front, back) = Edges(d.Wing, tip);
        model.WingTip = V(tip, 0.02, (front + back) / 2);
        var (rootFront, rootBack) = Edges(d.Wing, d.Wing.Min(p => p.X) + 1.1);
        model.WingEdges = new Vector4((float)rootFront, (float)front, (float)rootBack, (float)back);
    }

    private Node3D Pivot(Vector3 at, float turn = 0, Node3D? parent = null)
    {
        var node = new Node3D { Position = at, Rotation = new Vector3(0, turn, 0) };
        (parent ?? model.Root).AddChild(node);
        return node;
    }

    /// <summary>A flap or aileron hinged along the wing's slanted back edge.</summary>
    private Node3D Control(WingControl c, int side)
    {
        double lo = c.X - c.Span / 2 + 0.015, hi = c.X + c.Span / 2 - 0.015, zLo = Edges(d.Wing, lo).Back - c.Chord, zHi = Edges(d.Wing, hi).Back - c.Chord;
        double turn = -Math.Atan2(side * (zHi - zLo), hi - lo), cos = Math.Cos(turn), sin = Math.Sin(turn), mid = (zLo + zHi) / 2;
        Node3D pivot = Pivot(Vector3.Zero, 0, Pivot(V(side * c.X, 0, mid), (float)turn));
        var w = new MeshWriter();
        const double t = 0.085;
        Vector3 P(double x, double z, double y)
        {
            double dx = side * (x - c.X), dz = z - mid;
            return V(cos * dx - sin * dz, y, sin * dx + cos * dz);
        }
        // A wedge with a round front.
        Surface(w, 2, 10, (i, j) =>
        {
            double x = i == 0 ? lo : hi, z0 = i == 0 ? zLo : zHi;
            (double z, double y) = j switch { 0 => (c.Chord, 0.0), 1 => (c.Chord * 0.5, t * 0.55), 2 => (0.04, t), 3 => (-0.02, t * 0.8), 4 => (-0.05, t * 0.3), 5 => (-0.05, -t * 0.3), 6 => (-0.02, -t * 0.8), 7 => (0.04, -t), 8 => (c.Chord * 0.5, -t * 0.55), _ => (c.Chord, -0.001) };
            return P(x, z0 + z, y);
        }, Plain, true, side > 0);
        foreach (int end in new[] { 0, 1 })
        {
            double x = end == 0 ? lo : hi, z0 = end == 0 ? zLo : zHi;
            w.Triangle(P(x, z0, t), P(x, z0, -t), P(x, z0 + c.Chord, 0), Plain, P(c.X, mid + 0.1, 0));
        }
        Part(pivot, "surface", w, paintMaterial);
        return pivot;
    }

    private void Tail(JetDefinition jet, JetLook look)
    {
        foreach (Fin f in d.Fins)
        {
            double cos = Math.Cos(f.Cant), sin = Math.Sin(f.Cant);
            Vector3 Place(double up, double aft, double side) => V(f.X + side * cos - up * sin, f.Y + side * sin + up * cos, aft);
            var outline = f.Outline.Select(p => (p.Y, p.Z)).ToArray();
            Airfoil(paint, outline, 0.17, Place, Plain, false);
            double top = f.Outline.Max(p => p.Y);
            model.FinTips.Add(Place(top, f.Outline.Where(p => p.Y == top).Average(p => p.Z), 0));
            // Unit stripe near the top.
            double y0 = top * 0.76, y1 = top * 0.84;
            foreach (int side in new[] { 1, -1 })
            {
                var (a0, b0) = Edges(outline, y0);
                var (a1, b1) = Edges(outline, y1);
                Color stripe = MeshWriter.Hex(0xc8502a);
                Vector3 inside = Place((y0 + y1) / 2, (a0 + b0) / 2, 0);
                dark.Quad(Place(y0, a0 + 0.12, side * 0.075), Place(y0, b0 - 0.12, side * 0.06), Place(y1, b1 - 0.12, side * 0.055), Place(y1, a1 + 0.12, side * 0.07), stripe * 18, inside);
            }
            if (look.Number.Length == 0) continue;
            foreach (int side in new[] { 1, -1 })
            {
                var (a, b) = Edges(outline, top * 0.5);
                var label = new Label3D
                {
                    Text = look.Number, FontSize = 128, PixelSize = 0.006f, Shaded = true, DoubleSided = false, Modulate = new Color(0.9f, 0.9f, 0.9f), OutlineSize = 10,
                    Position = Place(top * 0.5, (a + b) / 2 + 0.1, side * 0.1), Rotation = new Vector3(0, side * Mathf.Pi / 2, 0),
                };
                model.Root.AddChild(label);
            }
        }
        // Airbrake behind the canopy.
        double spine = HullRadius(0.1) * d.Height * 0.86;
        Node3D brake = Pivot(V(0, spine + 0.215, -1.3));
        var w = new MeshWriter();
        float half = (float)d.Canopy.Width * 0.6f;
        w.Box(stackalloc Vector3[] { new(-half, -0.03f, 0), new(half, -0.03f, 0), new(half * 0.8f, -0.03f, 1.8f), new(-half * 0.8f, -0.03f, 1.8f), new(-half, 0.02f, 0), new(half, 0.02f, 0), new(half * 0.8f, 0.02f, 1.8f), new(-half * 0.8f, 0.02f, 1.8f) }, Plain);
        Part(brake, "airbrake", w, paintMaterial);
        model.Airbrake = brake;
    }

    // ------------------------------------------------------------------ engines, stores, gear

    private void Engines()
    {
        foreach (EngineShape e in d.Engines)
        {
            double front = e.Z - e.Length / 2, rear = e.Z + e.Length / 2, r = e.Radius;
            Tube(paint, e.X, e.Y, new[] { (r * 0.93, rear - 0.75), (r * 1.04, rear - 0.95), (r * 1.08, front + 0.4), (r * 1.0, front) }, Plain, 36);
            // Overlapping metal petals around the nozzle.
            const int petals = 18;
            for (int k = 0; k < petals; k++)
            {
                double a0 = Math.PI * 2 * k / petals, a1 = Math.PI * 2 * (k + 0.94) / petals, lift = k % 2 == 0 ? 1.0 : 0.975;
                Vector3 P(double a, double radius, double z) => V(e.X + Math.Cos(a) * radius, e.Y + Math.Sin(a) * radius, z);
                Vector3 inside = V(e.X, e.Y, rear - 0.4);
                Color c = k % 2 == 0 ? Metal : Lip;
                paint.Quad(P(a0, r * 0.97 * lift, rear - 0.78), P(a1, r * 0.97 * lift, rear - 0.78), P(a1, r * 0.86 * lift, rear - 0.38), P(a0, r * 0.86 * lift, rear - 0.38), c, inside);
                paint.Quad(P(a0, r * 0.86 * lift, rear - 0.38), P(a1, r * 0.86 * lift, rear - 0.38), P(a1, r * 0.76 * lift, rear), P(a0, r * 0.76 * lift, rear), c, inside);
            }
            Tube(paint, e.X, e.Y, new[] { (r * 0.6, rear - 0.9), (r * 0.72, rear - 0.35), (r * 0.755, rear) }, new Color(0.2f, 0.17f, 0.15f, 0), 36);
            model.Nozzles.Add((V(e.X, e.Y, rear), (float)(r * 0.74)));
        }
    }

    private void Missile(double x, double y, double z)
    {
        const double r = 0.1, half = 1.6;
        var white = new Color(6.2f, 6.2f, 6.1f);
        Tube(dark, x, y, new[] { (0.06, z + half), (r, z + half - 0.08), (r, z - half + 0.35), (0.085, z - half + 0.15), (0.05, z - half), (0.0, z - half - 0.07) }, white, 14);
        Tube(dark, x, y, new[] { (r * 1.03, z + 0.5), (r * 1.03, z + 0.4) }, new Color(4, 2.4f, 0.4f), 14);
        for (int k = 0; k < 4; k++)
        {
            double a = Math.PI / 4 + k * Math.PI / 2, c = Math.Cos(a), s = Math.Sin(a);
            dark.Triangle(V(x + c * r, y + s * r, z + half - 0.55), V(x + c * r, y + s * r, z + half - 0.05), V(x + c * 0.34, y + s * 0.34, z + half - 0.05), white, V(x - s, y + c, z));
            dark.Triangle(V(x + c * r, y + s * r, z + half - 0.55), V(x + c * r, y + s * r, z + half - 0.05), V(x + c * 0.34, y + s * 0.34, z + half - 0.05), white, V(x + s, y - c, z));
            dark.Triangle(V(x + c * r, y + s * r, z - half + 0.35), V(x + c * r, y + s * r, z - half + 0.6), V(x + c * 0.28, y + s * 0.28, z - half + 0.6), white, V(x - s, y + c, z));
            dark.Triangle(V(x + c * r, y + s * r, z - half + 0.35), V(x + c * r, y + s * r, z - half + 0.6), V(x + c * 0.28, y + s * 0.28, z - half + 0.6), white, V(x + s, y - c, z));
        }
    }

    private void Stores()
    {
        foreach (int side in new[] { 1, -1 })
        {
            foreach (double part in new[] { 0.57, 0.99 })
            {
                double x = d.Wing.Max(p => p.X) * part, z = (Edges(d.Wing, x).Front + Edges(d.Wing, x).Back) / 2;
                bool tip = part > 0.9;
                if (!tip) dark.Box(stackalloc[] { V(side * x - 0.06, -0.44, z - 0.7), V(side * x + 0.06, -0.44, z - 0.7), V(side * x + 0.06, -0.44, z + 0.6), V(side * x - 0.06, -0.44, z + 0.6), V(side * x - 0.05, -0.05, z - 0.4), V(side * x + 0.05, -0.05, z - 0.4), V(side * x + 0.05, -0.05, z + 0.8), V(side * x - 0.05, -0.05, z + 0.8) }, Plain);
                else dark.Box(stackalloc[] { V(side * x - 0.04, -0.05, z - 1), V(side * x + 0.06, -0.05, z - 1), V(side * x + 0.06, -0.05, z + 0.9), V(side * x - 0.04, -0.05, z + 0.9), V(side * x - 0.04, 0.05, z - 1), V(side * x + 0.06, 0.05, z - 1), V(side * x + 0.06, 0.05, z + 0.9), V(side * x - 0.04, 0.05, z + 0.9) }, Plain);
                Missile(side * (x + (tip ? 0.14 : 0)), tip ? 0 : -0.55, z - 0.2);
            }
        }
    }

    private void Gear()
    {
        double gearX = Math.Min(1.35, d.Width * 0.73);
        Leg(0, -0.35, -5.7, 0.35, true);
        Leg(-gearX, -0.45, 1.6, 0.45, false);
        Leg(gearX, -0.45, 1.6, 0.45, false);
    }

    private void Leg(double x, double y, double z, double wheel, bool nose)
    {
        Node3D pivot = Pivot(V(x, y, z));
        double length = Aircraft.GearHeight + y - wheel;
        MeshWriter strut = new() { WideColors = true }, tire = new() { WideColors = true };
        var bright = new Color(4.6f, 4.7f, 4.8f);
        strut.Beam(V(0, 0.1, 0), V(0, -length * 0.55, 0), 0.17f, bright);
        strut.Beam(V(0, -length * 0.5, 0), V(0, -length, 0), 0.1f, new Color(9, 9, 9));
        strut.Beam(V(0, -length * 0.5, 0), V(0, 0, 0.75), 0.07f, bright);
        strut.Beam(V(-0.16, -length, 0), V(0.16, -length, 0), 0.09f, bright);
        Vector3 Around(double a, double r, double side) => V(side, -length + Math.Cos(a) * r, Math.Sin(a) * r);
        (double R, double X)[] ring = { (wheel * 0.55, -0.09), (wheel * 0.9, -0.13), (wheel, -0.08), (wheel, 0.08), (wheel * 0.9, 0.13), (wheel * 0.55, 0.09) };
        Surface(tire, ring.Length, 28, (i, j) => Around(Math.PI * 2 * j / 28, ring[i].R, ring[i].X), Plain, true);
        foreach (int s in new[] { -1, 1 })
            Surface(strut, 2, 20, (i, j) => Around(Math.PI * 2 * j / 20, i == 0 ? 0.001 : wheel * 0.58, s * (i == 0 ? 0.1 : 0.08)), bright, true, s > 0);
        // Door on the leg.
        strut.Box(stackalloc[] { V(-0.2, -length * 0.62, -0.13), V(0.2, -length * 0.62, -0.13), V(0.2, -length * 0.62, -0.1), V(-0.2, -length * 0.62, -0.1), V(-0.24, 0, -0.16), V(0.24, 0, -0.16), V(0.24, 0, -0.13), V(-0.24, 0, -0.13) }, new Color(5, 5.2f, 5.4f));
        Part(pivot, "strut", strut, darkMaterial);
        Part(pivot, "tire", tire, rubberMaterial);
        model.Gear.Add(pivot);
    }
}
