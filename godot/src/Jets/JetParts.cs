using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

// Wings, tails, nozzles, weapons, markings and wheels.
public sealed partial class JetBuilder
{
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
    /// `place` turns (span, chord, height) into a point; `cut` shortens the chord to make room for flaps.
    /// </summary>
    private void Airfoil(MeshWriter w, (double X, double Z)[] outline, double thickness, Func<double, double, double, Vector3> place, Color color, Func<double, double>? cut = null, IEnumerable<double>? breaks = null)
    {
        double min = outline.Min(p => p.X), max = outline.Max(p => p.X);
        var stations = outline.Select(p => p.X).Concat(breaks ?? Array.Empty<double>()).Concat(Enumerable.Range(0, coarse ? 3 : 11).Select(i => min + (max - min) * i / (coarse ? 2 : 10))).Where(x => x >= min && x <= max).Distinct().OrderBy(x => x).ToList();
        for (int i = stations.Count - 2; i > 0; i--) if (stations[i + 1] - stations[i] < 0.006) stations.RemoveAt(i);
        stations[0] = min + 1e-4;
        stations[^1] = max - 1e-4;
        int chord = coarse ? 4 : 9;
        double root = stations.Take(3).Max(x => Edges(outline, x).Back - Edges(outline, x).Front);
        Vector3 At(int i, int j, int half)
        {
            double x = stations[Math.Clamp(i, 0, stations.Count - 1)];
            var (front, back) = Edges(outline, x);
            double shorter = cut?.Invoke(x) ?? 0;
            back -= shorter;
            // More points toward the front, where the section is round.
            double t = j / (double)chord, c = Math.Pow(t, 1.7), length = back - front;
            double thick = thickness * (0.30 + 0.70 * Math.Min(1, length / root)), profile = 5 * (0.2969 * Math.Sqrt(c) - 0.1260 * c - 0.3516 * c * c + 0.2843 * c * c * c - 0.1036 * c * c * c * c);
            if (shorter > 0) profile = Math.Max(profile, 0.34 * Math.Min(1, t * 6));
            // The last row closes the tip.
            return place(x, front + c * length, i >= stations.Count ? 0 : profile * thick * 0.5 * half);
        }
        Vector3 middle = place(stations[stations.Count / 2], 0, 0), up = (place(stations[stations.Count / 2], 0, 1) - middle).Normalized();
        foreach (int half in new[] { 1, -1 })
        {
            Sheet(w, stations.Count + 1, chord + 1, (i, j) =>
            {
                int row = Math.Min(i, stations.Count - 1);
                Vector3 along = At(row, Math.Min(chord, j + 1), half) - At(row, Math.Max(0, j - 1), half), across = At(Math.Min(stations.Count - 1, row + 1), j, half) - At(Math.Max(0, row - 1), j, half), n = along.Cross(across).Normalized();
                if (n.Dot(up) * half < 0) n = -n;
                // Around the front edge both halves meet smoothly.
                if (j == 0) n = (-(At(row, chord, half) - At(row, 0, half)).Normalized() + n * 0.15f).Normalized();
                return new Point(At(i, j, half), n);
            }, color);
        }
    }

    private static double Rise(WingShape s, double x) => s.Y + Math.Tan(s.Dihedral) * Math.Max(0, x - s.KinkX);

    private void Wings()
    {
        WingShape s = d.Wing;
        static bool Inside(WingControl? c, double x) => c is not null && x > c.X - c.Span / 2 && x < c.X + c.Span / 2;
        double Cut(double x) => Inside(s.Aileron, x) ? s.Aileron!.Chord : Inside(s.Flap, x) ? s.Flap!.Chord : 0;
        double[] breaks = new[] { s.Aileron, s.Flap }.Where(c => c is not null).SelectMany(c => new[] { c!.X - c.Span / 2 - 0.006, c.X - c.Span / 2 + 0.006, c.X + c.Span / 2 - 0.006, c.X + c.Span / 2 + 0.006 }).Append(s.KinkX).ToArray();
        foreach (int side in new[] { 1, -1 })
        {
            if (d.Glove is { } g) Airfoil(paint, g.Outline, g.Thickness, (x, f, y) => V(side * x, Rise(g, x) + y, Z(f)), Plain);
            // A swinging wing gets its own node, turning around its pivot.
            Node3D? swing = null;
            Vector3 origin = Vector3.Zero;
            MeshWriter w = paint;
            if (s.Pivot is { } p)
            {
                origin = V(side * p.X, 0, Z(p.F));
                swing = Pivot(origin);
                w = new MeshWriter();
                (side > 0 ? ref model.SwingRight : ref model.SwingLeft) = swing;
                model.Swing = (float)s.Swing;
            }
            Vector3 Place(double x, double f, double y) => V(side * x, Rise(s, x) + y, Z(f)) - origin;
            Airfoil(w, s.Outline, s.Thickness, Place, swing is null ? Plain : Moving, Cut, breaks);
            if (swing is not null) Part(swing, "wing", w, paintMaterial);
            Node3D aileron = Control(s.Aileron, side, swing, origin), flap = Control(s.Flap, side, swing, origin);
            Node3D tail = Whole(d.Tail, side, "stabilizer"), canard = Whole(d.Canard, side, "canard");
            if (side > 0) (model.AileronRight, model.FlapRight, model.StabilizerRight, model.CanardRight) = (aileron, flap, tail, canard);
            else (model.AileronLeft, model.FlapLeft, model.StabilizerLeft, model.CanardLeft) = (aileron, flap, tail, canard);
        }
        double tip = s.Outline.Max(p => p.X) - 0.03, min = s.Outline.Min(p => p.X);
        var (front, back) = Edges(s.Outline, tip);
        model.WingTip = V(tip, Rise(s, tip) + 0.02, Z((front + back) / 2));
        // Where the wing leaves the body, for the vapor above it.
        double near = Math.Min(min + (tip - min) * 0.28, tip);
        var (rootFront, rootBack) = Edges(s.Outline, near);
        model.WingEdges = new Vector4((float)Z(rootFront), (float)Z(front), (float)Z(rootBack), (float)Z(back));
        model.WingHeight = (float)s.Y;
    }

    /// <summary>A tailplane or front wing that turns as a whole.</summary>
    private Node3D Whole(Stabilizer? s, int side, string name)
    {
        if (s is null) return Pivot(Vector3.Zero);
        double middle = (s.Outline.Min(p => p.F) + s.Outline.Max(p => p.F)) / 2;
        Node3D pivot = Pivot(V(side * s.X, s.Y, Z(middle)));
        var w = new MeshWriter();
        // A little root goes into the body, so no gap opens when it moves.
        var outline = s.Outline.Select(p => (p.X, p.F)).Concat(new[] { (-0.18, s.Outline[^1].F - 0.1), (-0.18, s.Outline[0].F + 0.25) }).ToArray();
        Airfoil(w, outline, s.Thickness, (x, f, y) => V(side * x * Math.Cos(s.Dihedral), y + x * Math.Sin(s.Dihedral), f - middle), Moving);
        Part(pivot, name, w, paintMaterial);
        return pivot;
    }

    /// <summary>A flap or aileron hinged along the wing's slanted back edge.</summary>
    private Node3D Control(WingControl? c, int side, Node3D? parent, Vector3 origin)
    {
        if (c is null) return Pivot(Vector3.Zero, 0, parent);
        WingShape wing = d.Wing;
        double lo = c.X - c.Span / 2 + 0.02, hi = c.X + c.Span / 2 - 0.02, zLo = Z(Edges(wing.Outline, lo).Back - c.Chord), zHi = Z(Edges(wing.Outline, hi).Back - c.Chord), mid = (zLo + zHi) / 2, yLo = Rise(wing, lo), yHi = Rise(wing, hi);
        double turn = -Math.Atan2(side * (zHi - zLo), hi - lo), cos = Math.Cos(turn), sin = Math.Sin(turn);
        Node3D hinge = Pivot(V(side * c.X, (yLo + yHi) / 2, mid) - origin, (float)turn, parent), pivot = Pivot(Vector3.Zero, 0, hinge);
        if (parent is null) model.Carried.Add((hinge, hinge.Position.Y, (float)c.X));
        var w = new MeshWriter();
        double root = wing.Outline.Max(p => p.F) - wing.Outline.Min(p => p.F), length = Edges(wing.Outline, c.X).Back - Edges(wing.Outline, c.X).Front, t = Math.Max(0.035, wing.Thickness * (0.30 + 0.70 * Math.Min(1, length / root)) * 0.17);
        Vector3 P(double x, double z, double y)
        {
            double dx = side * (x - c.X), dz = z - mid;
            return V(cos * dx - sin * dz, y + (x < c.X ? yLo : yHi) - (yLo + yHi) / 2, sin * dx + cos * dz);
        }
        (double Z, double Y)[] shape = { (c.Chord, 0.004), (c.Chord * 0.55, t * 0.6), (0.05, t), (-0.02, t * 0.85), (-0.055, t * 0.35), (-0.055, -t * 0.35), (-0.02, -t * 0.85), (0.05, -t), (c.Chord * 0.55, -t * 0.6), (c.Chord, -0.004) };
        Sheet(w, 2, shape.Length, (i, j) =>
        {
            var (z0, y0) = shape[Math.Max(0, j - 1)];
            var (z1, y1) = shape[Math.Min(shape.Length - 1, j + 1)];
            Vector3 n = V(0, z0 - z1, y1 - y0).Normalized();
            return new Point(P(i == 0 ? lo : hi, (i == 0 ? zLo : zHi) + shape[j].Z, shape[j].Y), n);
        }, Moving);
        foreach (bool end in new[] { false, true })
        {
            double x = end ? hi : lo, z0 = end ? zHi : zLo;
            Vector3 inside = P(c.X, mid + 0.1, 0);
            for (int j = 1; j < shape.Length - 1; j++) w.Triangle(P(x, z0 + shape[0].Z, shape[0].Y), P(x, z0 + shape[j].Z, shape[j].Y), P(x, z0 + shape[j + 1].Z, shape[j + 1].Y), Moving, inside);
        }
        Part(pivot, "surface", w, paintMaterial);
        return pivot;
    }

    private Vector3 OnFin(Fin fin, int side, double up, double f, double out_)
    {
        double cos = Math.Cos(fin.Cant), sin = Math.Sin(fin.Cant), h = fin.Below ? -up : up;
        return V(side * (fin.X + Math.Abs(h) * sin + out_ * cos), fin.Y + h * cos - out_ * sin * Math.Sign(h + 1e-9), Z(f));
    }

    private void Tails()
    {
        foreach (Fin fin in d.Fins)
        {
            foreach (int side in fin.X == 0 ? new[] { 1 } : new[] { 1, -1 })
            {
                var outline = fin.Outline.Select(p => (p.Up, p.F)).Concat(new[] { (-0.12, fin.Outline[^1].F - 0.1), (-0.12, fin.Outline[0].F + 0.3) }).ToArray();
                Airfoil(paint, outline, fin.Below ? 0.09 : 0.19, (up, f, y) => OnFin(fin, side, up, f, y), Plain);
                double top = fin.Outline.Max(p => p.Up);
                if (!fin.Below) model.FinTips.Add(OnFin(fin, side, top, fin.Outline.Where(p => p.Up > top - 0.01).Average(p => p.F), 0));
            }
        }
        // The airbrake is a piece of the body's own skin behind the cockpit.
        double f0 = Math.Min(d.Canopy.F1 + 0.35, d.Center + 0.5), f1 = f0 + 1.7;
        Section hinge = body.At(f0);
        Vector3 at = V(0, hinge.Y + hinge.Up, Z(f0));
        Node3D brake = Pivot(at);
        var w = new MeshWriter();
        foreach (bool outer in new[] { true, false })
        {
            Sheet(w, 8, 9, (i, j) =>
            {
                double f = f0 + (f1 - f0) * i / 7, half = 0.36 * (1 - 0.2 * i / 7.0), x = half * (j / 4.0 - 1);
                Section s = body.At(f);
                double y = s.Y + s.Up * Math.Pow(Math.Max(0, 1 - Math.Pow(Math.Abs(x) / s.W, s.N)), 1 / s.N);
                return new Point(V(x, y + (outer ? 0.014 : -0.03), Z(f)) - at, outer ? V(x * 0.5, 1, 0).Normalized() : Vector3.Down);
            }, outer ? Moving : new Color(0.75f, 0.12f, 0.08f, 0.9f));
        }
        Part(brake, "airbrake", w, paintMaterial);
        model.Airbrake = brake;
    }

    // ------------------------------------------------------------------ engines

    private void Exhaust(EngineShape e)
    {
        double r = e.Radius, end = e.End;
        if (e.Kind == Nozzle.Flat)
        {
            FlatNozzle(e);
            return;
        }
        if (e.Kind == Nozzle.Fan)
        {
            Round(paint, e.X, e.Y, new[] { (r * 1.30, end - 0.9), (r * 1.24, end - 0.72) }, Metal, true);
            Round(paint, e.X, e.Y, new[] { (r * 1.02, end - 1.1), (r * 0.98, end - 0.5), (r * 0.80, end - 0.05), (r * 0.76, end) }, Metal);
            Round(paint, e.X, e.Y, new[] { (r * 0.70, end - 0.7), (r * 0.74, end) }, Burnt, true);
            Round(paint, e.X, e.Y, new[] { (r * 0.45, end - 0.5), (r * 0.30, end + 0.05), (0.01, end + 0.32) }, Lip);
            model.Nozzles.Add(new JetNozzle(V(e.X, e.Y, Z(end)), (float)(r * 0.7), 1, false));
            return;
        }
        // Painted ring that comes out of the body, then two rows of overlapping metal petals.
        Round(paint, e.X, e.Y, new[] { (r * 0.90, end - 3.4), (r * 1.05, end - 2.2), (r * 1.06, end - 1.2), (r * 1.0, end - 0.80) }, Plain, around: 36);
        int petals = coarse ? 10 : 20;
        for (int k = 0; k < petals; k++)
        {
            double a0 = Math.PI * 2 * k / petals, a1 = Math.PI * 2 * (k + 0.96) / petals, lift = k % 2 == 0 ? 1.0 : 0.972;
            Vector3 P(double a, double radius, double f) => V(e.X + Math.Cos(a) * radius, e.Y + Math.Sin(a) * radius, Z(f));
            Vector3 inside = V(e.X, e.Y, Z(end - 0.4));
            Color c = k % 2 == 0 ? Metal : Lip;
            paint.Quad(P(a0, r * 0.98 * lift, end - 0.84), P(a1, r * 0.98 * lift, end - 0.84), P(a1, r * 0.90 * lift, end - 0.42), P(a0, r * 0.90 * lift, end - 0.42), c, inside);
            paint.Quad(P(a0, r * 0.90 * lift, end - 0.42), P(a1, r * 0.90 * lift, end - 0.42), P(a1, r * 0.79 * lift, end), P(a0, r * 0.79 * lift, end), c, inside);
        }
        // Inside: burnt liner, flame holders and the turbine's end.
        Round(paint, e.X, e.Y, new[] { (r * 0.62, end - 1.5), (r * 0.70, end - 0.8), (r * 0.66, end - 0.42), (r * 0.775, end) }, Burnt, true, 32);
        Sheet(dark, 2, 25, (i, j) => new Point(V(e.X + Math.Cos(Math.PI * j / 12) * r * 0.62 * i, e.Y + Math.Sin(Math.PI * j / 12) * r * 0.62 * i, Z(end - 1.45)), Vector3.Back), new Color(0.8f, 0.7f, 0.65f));
        foreach (double ring in new[] { 0.24, 0.44 }) Round(dark, e.X, e.Y, new[] { (r * ring, end - 1.36), (r * (ring + 0.05), end - 1.30), (r * (ring + 0.05), end - 1.4) }, new Color(3.5f, 3.0f, 2.6f), around: 20);
        model.Nozzles.Add(new JetNozzle(V(e.X, e.Y, Z(end)), (float)(r * 0.76), 1, true));
    }

    /// <summary>The flat nozzle of a stealth jet: two wedge-shaped flaps between straight side walls.</summary>
    private void FlatNozzle(EngineShape e)
    {
        double w = e.Radius * 1.06, h = e.Radius * 0.74, end = e.End, hinge = end - 1.25;
        var boxy = new SectionCurve(new[] { new Section(end - 3.6, w * 0.9, h * 0.75, h * 0.85, e.Y, 4, 4, e.X), new Section(end - 2.2, w * 1.03, h * 1.02, h * 1.02, e.Y, 6, 6, e.X), new Section(hinge, w * 1.03, h * 0.98, h * 0.98, e.Y, 8, 8, e.X) });
        Loft(paint, boxy, boxy.First, boxy.Last, Plain);
        foreach (int half in new[] { 1, -1 })
        {
            Vector3 P(double x, double y, double f) => V(e.X + x * w, e.Y + half * y * h, Z(f));
            Vector3 inside = V(e.X, e.Y, Z(end - 0.7));
            // Three pointed teeth at the end.
            for (int k = 0; k < 3; k++)
            {
                double a = -1 + k * 2 / 3.0, b = a + 2 / 3.0, m = (a + b) / 2;
                paint.Quad(P(a, 0.98, hinge), P(b, 0.98, hinge), P(b, 0.50, end - 0.22), P(a, 0.50, end - 0.22), k == 1 ? Metal : Lip, inside);
                paint.Triangle(P(a, 0.50, end - 0.22), P(b, 0.50, end - 0.22), P(m, 0.42, end), Metal, inside);
                paint.Quad(P(a, 0.90, hinge), P(b, 0.90, hinge), P(b, 0.46, end - 0.22), P(a, 0.46, end - 0.22), Burnt, P(m, 3, hinge));
                paint.Triangle(P(a, 0.46, end - 0.22), P(b, 0.46, end - 0.22), P(m, 0.40, end), Burnt, P(m, 3, hinge));
            }
            foreach (int s in new[] { 1, -1 })
            {
                paint.Triangle(P(s * 1.03, 0, hinge), P(s * 1.03, 0.98, hinge), P(s * 1.03, 0, end - 0.12), Metal, inside);
                paint.Triangle(P(s * 1.03, 0.98, hinge), P(s * 1.03, 0.48, end - 0.2), P(s * 1.03, 0, end - 0.12), Metal, inside);
                paint.Quad(P(s * 1.0, 0, hinge - 0.3), P(s * 1.0, 0.95, hinge - 0.3), P(s * 1.0, 0.48, end - 0.2), P(s * 1.0, 0, end - 0.12), Burnt, P(s * 3, 0, hinge));
            }
        }
        dark.Quad(V(e.X - w, e.Y - h, Z(hinge)), V(e.X + w, e.Y - h, Z(hinge)), V(e.X + w, e.Y + h, Z(hinge)), V(e.X - w, e.Y + h, Z(hinge)), new Color(0.7f, 0.6f, 0.55f), V(e.X, e.Y, Z(hinge - 1)));
        model.Nozzles.Add(new JetNozzle(V(e.X, e.Y, Z(end - 0.1)), (float)(w * 0.92), 0.46f, true));
    }

    // ------------------------------------------------------------------ weapons and markings

    private void Hang(Store s, int side)
    {
        double r = s.Large ? 0.19 : 0.089, half = s.Large ? 2.0 : 1.82, x = side * s.X, f = s.F;
        var white = new Color(3.9f, 4.0f, 4.0f);
        Round(dark, x, s.Y, new[] { (0.003, f - half), (r * 0.42, f - half + 0.14), (r * 0.8, f - half + 0.34), (r, f - half + 0.58), (r, f + half - 0.04), (r * 0.7, f + half), (0.0, f + half) }, white, around: 14);
        Round(dark, x, s.Y, new[] { (r * 1.03, f - half * 0.42), (r * 1.03, f - half * 0.36) }, new Color(4, 2.4f, 0.4f), around: 14);
        for (int k = 0; k < 4; k++)
        {
            double a = Math.PI / 4 + k * Math.PI / 2, c = Math.Cos(a), n = Math.Sin(a);
            void Vane(double f0, double f1, double f2, double reach)
            {
                Vector3 p = V(x + c * r * 0.8, s.Y + n * r * 0.8, Z(f0)), q = V(x + c * r * 0.8, s.Y + n * r * 0.8, Z(f2)), t = V(x + c * reach, s.Y + n * reach, Z(f1)), u = V(x + c * reach, s.Y + n * reach, Z(f2 - 0.02)), away = V(n, -c, 0);
                dark.Quad(p, q, u, t, white, p + away);
                dark.Quad(p, q, u, t, white, p - away);
            }
            Vane(f - half * 0.12, f + half * 0.10, f + half * 0.16, r + (s.Large ? 0.24 : 0.17));
            Vane(f + half * 0.80, f + half * 0.92, f + half * 0.99, r + (s.Large ? 0.22 : 0.16));
        }
        Color mount = new(3.4f, 3.5f, 3.6f);
        if (s.Pylon > 0)
        {
            double top = s.Y + s.Pylon, low = s.Y + r * 0.9;
            dark.Box(stackalloc[] { V(x - 0.055, low, Z(f - 0.75)), V(x + 0.055, low, Z(f - 0.75)), V(x + 0.055, low, Z(f + 0.85)), V(x - 0.055, low, Z(f + 0.85)), V(x - 0.05, top, Z(f - 0.95)), V(x + 0.05, top, Z(f - 0.95)), V(x + 0.05, top, Z(f + 1.15)), V(x - 0.05, top, Z(f + 1.15)) }, mount);
        }
        else if (s.X > d.Wing.Outline.Max(p => p.X) - 0.3)
        {
            double inner = side * (s.X - r - 0.05);
            dark.Box(stackalloc[] { V(inner - 0.05, s.Y - 0.05, Z(f - 1.2)), V(inner + 0.05, s.Y - 0.05, Z(f - 1.2)), V(inner + 0.05, s.Y - 0.05, Z(f + 1.1)), V(inner - 0.05, s.Y - 0.05, Z(f + 1.1)), V(inner - 0.05, s.Y + 0.05, Z(f - 1.2)), V(inner + 0.05, s.Y + 0.05, Z(f - 1.2)), V(inner + 0.05, s.Y + 0.05, Z(f + 1.1)), V(inner - 0.05, s.Y + 0.05, Z(f + 1.1)) }, mount);
        }
    }

    private void Markings(JetLook look, int accent)
    {
        var strips = new MeshWriter();
        // The dark parts' material multiplies its own color in; this cancels it out.
        Color own = MeshWriter.Hex(0x2b2f33), wanted = MeshWriter.Hex(accent), stripe = new(Math.Min(10, wanted.R / own.R * 0.4f), Math.Min(10, wanted.G / own.G * 0.4f), Math.Min(10, wanted.B / own.B * 0.4f));
        foreach (Fin fin in d.Fins.Where(f => !f.Below))
        {
            var outline = fin.Outline.Select(p => (p.Up, p.F)).ToArray();
            double top = outline.Max(p => p.Up);
            foreach (int side in fin.X == 0 ? new[] { 1 } : new[] { 1, -1 })
            {
                foreach (int face in new[] { 1, -1 })
                {
                    // Unit stripe near the top, lying on the fin's skin.
                    double y0 = top * 0.80, y1 = top * 0.87;
                    var (a0, b0) = Edges(outline, y0);
                    var (a1, b1) = Edges(outline, y1);
                    const int parts = 6;
                    for (int k = 0; k < parts; k++)
                    {
                        double u = 0.06 + 0.88 * k / parts, v = 0.06 + 0.88 * (k + 1) / parts;
                        double Skin(double c, double length) => face * (0.012 + 0.19 * (0.30 + 0.70 * Math.Min(1, length / (outline.Max(p => p.F) - outline.Min(p => p.F)))) * 2.5 * (0.2969 * Math.Sqrt(c) - 0.1260 * c - 0.3516 * c * c + 0.2843 * c * c * c - 0.1036 * c * c * c * c));
                        Vector3 A = OnFin(fin, side, y0, a0 + (b0 - a0) * u, Skin(u, b0 - a0)), B = OnFin(fin, side, y0, a0 + (b0 - a0) * v, Skin(v, b0 - a0)), C = OnFin(fin, side, y1, a1 + (b1 - a1) * v, Skin(v, b1 - a1)), D = OnFin(fin, side, y1, a1 + (b1 - a1) * u, Skin(u, b1 - a1));
                        dark.Quad(A, B, C, D, stripe, OnFin(fin, side, (y0 + y1) / 2, (a0 + b0) / 2, -face));
                    }
                    var (a, b) = Edges(outline, top * 0.5);
                    double center = (a + b) / 2, on = face * 0.10;
                    // A glowing strip for flying in formation at night.
                    Vector3 S(double up, double f) => OnFin(fin, side, up, f, on * 0.98);
                    strips.Quad(S(top * 0.62, center - 0.05), S(top * 0.62, center + 0.05), S(top * 0.74, center + 0.13), S(top * 0.74, center + 0.03), Plain, OnFin(fin, side, top * 0.68, center, -face));
                    if (look.Number.Length == 0) continue;
                    Vector3 outward = V(side * Math.Cos(fin.Cant), -Math.Sin(fin.Cant), 0) * face, along = V(side * Math.Sin(fin.Cant), Math.Cos(fin.Cant), 0);
                    model.Root.AddChild(new Label3D
                    {
                        Text = look.Number, FontSize = 128, PixelSize = 0.0055f, Shaded = true, DoubleSided = false, Modulate = new Color(0.9f, 0.9f, 0.9f), OutlineSize = 10,
                        Transform = new Transform3D(new Basis(along.Cross(outward), along, outward), OnFin(fin, side, top * 0.42, center + 0.1, face * 0.115)),
                    });
                }
            }
        }
        foreach (int side in new[] { 1, -1 })
        {
            foreach (double f in new[] { d.Canopy.F0 - 0.1, d.Engines[0].End - 3.3 })
            {
                Section s = body.At(f);
                Vector3 P(double angle, double at)
                {
                    var (x, y) = Outline(body.At(at), angle);
                    return V(side * (x + 0.012), y + 0.004, Z(at));
                }
                strips.Quad(P(0.30, f), P(0.30, f + 0.75), P(0.46, f + 0.75), P(0.46, f), Plain, V(0, s.Y, Z(f + 0.4)));
            }
        }
        var glow = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.30f, 0.55f, 0.16f), DisableFog = true };
        model.Strips = Part(model.Root, "strips", strips, glow);
        model.Strips.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        model.Strips.Visible = false;
    }

    // ------------------------------------------------------------------ wheels

    private void Gear()
    {
        GearShape g = d.Gear;
        Section nose = body.At(g.NoseF), main = body.At(g.MainF);
        double under = d.Pods.Where(p => p.Open && !p.Mirror && p.Sections[0].F < g.NoseF).Select(p => new SectionCurve(p.Sections).At(g.NoseF)).Select(s => s.Y - s.Down).DefaultIfEmpty(nose.Y - nose.Down).Min();
        Leg(0, under + 0.18, g.NoseF, g.NoseWheel, true);
        double hip = g.MainX < main.W ? main.Y - main.Down * 0.72 : d.Pods.Where(p => p.Mirror && Math.Abs(p.Sections[0].X - g.MainX) < 0.3).Select(p => p.Sections[p.Sections.Length / 2]).Select(s => s.Y - s.Down * 0.6).DefaultIfEmpty(d.Wing.Y - 0.12).Min();
        Leg(-g.MainX, hip, g.MainF, g.MainWheel, false);
        Leg(g.MainX, hip, g.MainF, g.MainWheel, false);
    }

    private void Leg(double x, double y, double f, double wheel, bool nose)
    {
        Node3D pivot = Pivot(V(x, y, Z(f)));
        double length = Math.Max(0.15, d.Gear.Height + y - wheel);
        MeshWriter strut = new() { WideColors = true }, tire = new() { WideColors = true };
        Color bright = new(3.4f, 3.45f, 3.5f), chrome = new(9, 9, 9);
        strut.Beam(V(0, 0.12, 0), V(0, -length * 0.58, 0), 0.15f, bright);
        strut.Beam(V(0, -length * 0.52, 0), V(0, -length, 0), 0.085f, chrome);
        strut.Beam(V(0, -length * 0.5, 0), V(0, 0.05, nose ? 0.7 : -0.7), 0.06f, bright);
        strut.Beam(V(-0.02, -length * 0.62, 0.10), V(-0.02, -length * 0.92, 0.10), 0.035f, bright);
        double gap = nose && length > 0.7 ? 0.13 : 0;
        foreach (int s in gap > 0 ? new[] { 1, -1 } : new[] { 0 })
        {
            double middle = s * gap, wide = nose ? 0.07 : 0.12;
            Vector3 Around(double a, double r, double side) => V(middle + side, -length + Math.Cos(a) * r, Math.Sin(a) * r);
            (double R, double X)[] ring = { (wheel * 0.55, -wide * 0.8), (wheel * 0.88, -wide), (wheel * 0.985, -wide * 0.55), (wheel, 0), (wheel * 0.985, wide * 0.55), (wheel * 0.88, wide), (wheel * 0.55, wide * 0.8) };
            Sheet(tire, ring.Length, 25, (i, j) =>
            {
                double a = Math.PI * 2 * j / 24;
                var (r0, x0) = ring[Math.Max(0, i - 1)];
                var (r1, x1) = ring[Math.Min(ring.Length - 1, i + 1)];
                Vector3 n = V(r0 - r1, 0, 0) + V(0, Math.Cos(a), Math.Sin(a)) * (float)(x1 - x0);
                return new Point(Around(a, ring[i].R, ring[i].X), n.Normalized());
            }, Plain);
            foreach (int face in new[] { -1, 1 })
                Sheet(strut, 3, 19, (i, j) => new Point(Around(Math.PI * 2 * j / 18, i * wheel * 0.29, face * wide * (i == 0 ? 0.45 : i == 1 ? 0.55 : 0.82)), V(face, 0, 0)), bright);
            strut.Beam(V(0, -length, 0), V(middle + 0.01, -length, 0), 0.08f, bright);
        }
        // Door on the leg.
        double door = nose ? 0.17 : 0.24;
        strut.Box(stackalloc[] { V(-door, -length * 0.60, -0.15), V(door, -length * 0.60, -0.15), V(door, -length * 0.60, -0.12), V(-door, -length * 0.60, -0.12), V(-door * 1.15, 0.05, -0.17), V(door * 1.15, 0.05, -0.17), V(door * 1.15, 0.05, -0.14), V(-door * 1.15, 0.05, -0.14) }, new Color(3.6f, 3.7f, 3.8f));
        if (nose)
        {
            // Landing light.
            Ellipsoid(strut, V(0, -length * 0.36, -0.14), V(0.07, 0.07, 0.05), new Color(10, 10, 9.5f), 12, 8);
        }
        Part(pivot, "strut", strut, darkMaterial);
        Part(pivot, "tire", tire, rubberMaterial);
        model.Gear.Add(pivot);
    }
}
