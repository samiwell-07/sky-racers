using System;
using System.Collections.Generic;
using System.Linq;
using static SkyRacers.Core.MathUtil;
using static SkyRacers.Core.SettlementMath;

namespace SkyRacers.Core;

/// <summary>Routes and builds the roads between cities, with their bridges (settlements/roads.ts).</summary>
public static class Roads
{
    public const double MaxLink = 16000, MaxDetour = 1200, BridgeFill = 7;
    private const double MaxWaterLength = 1600, NodeSpacing = 250, RoadStep = 40, MaxGrade = 0.07, ClimbCost = 12, WaterCost = 4;
    private const double CityExit = 0.95, PierSpacing = 70, LowBridgeClearance = 10;
    private const int LinksPerCity = 2, OffsetSteps = 4;

    private readonly record struct P(double X, double Z);

    /// <summary>The nearest cities within MaxLink: the ones this city has roads to.</summary>
    public static List<CitySite> NearestNeighbours(CitySite city, IEnumerable<CitySite> others) => others
        .Where(o => o.Id != city.Id)
        .Select(o => (City: o, D: Hypot(o.X - city.X, o.Z - city.Z)))
        .Where(o => o.D <= MaxLink)
        .OrderBy(o => o.D).ThenBy(o => o.City.Id)
        .Take(LinksPerCity)
        .Select(o => o.City)
        .ToList();

    private static bool IsWet(ITerrainSampler terrain, double x, double z, double h) => terrain.WaterLevelAt(x, z) > h - 0.5;

    /// <summary>
    /// A path that bends around high ground and water: nodes every ~250 m, each with a sideways
    /// offset chosen for the lowest total of length, climbing and water crossed.
    /// </summary>
    private static List<P> Route(ITerrainSampler terrain, P start, P end)
    {
        double dx = end.X - start.X, dz = end.Z - start.Z, length = Hypot(dx, dz);
        if (length < NodeSpacing * 2) return new List<P> { start, end };
        double nx = -(dz / length), nz = dx / length;
        int nodes = (int)Math.Ceiling(length / NodeSpacing);
        double maxOffset = Math.Min(MaxDetour, length * 0.3);
        const int k = OffsetSteps * 2 + 1;
        double OffsetOf(int o) => (double)(o - OffsetSteps) / OffsetSteps * maxOffset;
        P Pos(int n, int o)
        {
            double t = (double)n / nodes, off = OffsetOf(o);
            return new P(start.X + dx * t + nx * off, start.Z + dz * t + nz * off);
        }
        bool Allowed(int n, int o) => Math.Abs(OffsetOf(o)) <= Math.Min(n, nodes - n) * NodeSpacing * 0.7 + 1e-6;

        var heights = new double[(nodes + 1) * k];
        var wet = new int[(nodes + 1) * k];
        for (int n = 0; n <= nodes; n++)
        {
            for (int o = 0; o < k; o++)
            {
                if (!Allowed(n, o)) continue;
                P p = Pos(n, o);
                double h = heights[n * k + o] = terrain.BaseHeightAt(p.X, p.Z);
                wet[n * k + o] = IsWet(terrain, p.X, p.Z, h) ? 1 : 0;
            }
        }
        var cost = new double[(nodes + 1) * k];
        Array.Fill(cost, double.PositiveInfinity);
        var from = new int[(nodes + 1) * k];
        cost[OffsetSteps] = 0;
        for (int n = 1; n <= nodes; n++)
        {
            for (int o = 0; o < k; o++)
            {
                if (!Allowed(n, o)) continue;
                P p1 = Pos(n, o);
                double h1 = heights[n * k + o];
                for (int p = Math.Max(0, o - 1); p <= Math.Min(k - 1, o + 1); p++)
                {
                    double prev = cost[(n - 1) * k + p];
                    if (double.IsPositiveInfinity(prev)) continue;
                    P p0 = Pos(n - 1, p);
                    double h0 = heights[(n - 1) * k + p];
                    double mx = (p0.X + p1.X) / 2, mz = (p0.Z + p1.Z) / 2, hm = terrain.BaseHeightAt(mx, mz);
                    double seg = Hypot(p1.X - p0.X, p1.Z - p0.Z);
                    double water = (wet[(n - 1) * k + p] + wet[n * k + o] + 2 * (IsWet(terrain, mx, mz, hm) ? 1 : 0)) / 4.0;
                    double c = prev + seg + ClimbCost * (Math.Abs(hm - h0) + Math.Abs(h1 - hm)) + WaterCost * seg * water;
                    if (c >= cost[n * k + o]) continue;
                    cost[n * k + o] = c;
                    from[n * k + o] = p;
                }
            }
        }
        var path = new P[nodes + 1];
        path[0] = start;
        path[nodes] = end;
        int offset = OffsetSteps;
        for (int n = nodes; n > 1; n--)
        {
            offset = from[n * k + offset];
            path[n - 1] = Pos(n - 1, offset);
        }
        return path.ToList();
    }

    /// <summary>Corner cutting (end points kept).</summary>
    private static List<P> Smooth(List<P> path)
    {
        static P Mix(P a, P b, double t) => new(a.X * (1 - t) + b.X * t, a.Z * (1 - t) + b.Z * t);
        for (int pass = 0; pass < 2 && path.Count >= 3; pass++)
        {
            var next = new List<P> { path[0] };
            for (int i = 0; i < path.Count - 1; i++)
            {
                if (i > 0) next.Add(Mix(path[i], path[i + 1], 0.25));
                if (i < path.Count - 2) next.Add(Mix(path[i], path[i + 1], 0.75));
            }
            next.Add(path[^1]);
            path = next;
        }
        return path;
    }

    /// <summary>Points every ~step m along the path (first and last kept).</summary>
    private static List<P> Resample(List<P> path, double step)
    {
        var cum = new double[path.Count];
        for (int i = 1; i < path.Count; i++) cum[i] = cum[i - 1] + Hypot(path[i].X - path[i - 1].X, path[i].Z - path[i - 1].Z);
        double total = cum[^1];
        int count = Math.Max(1, (int)JsRound(total / step)), seg = 0;
        var result = new List<P>(count + 1);
        for (int n = 0; n <= count; n++)
        {
            double s = (double)n / count * total;
            while (seg < path.Count - 2 && cum[seg + 1] < s) seg++;
            P a = path[seg], b = path[seg + 1];
            double len = cum[seg + 1] - cum[seg], t = len > 0 ? (s - cum[seg]) / len : 0;
            result.Add(new P(a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t));
        }
        return result;
    }

    /// <summary>Road heights: the ground smoothed and limited to MaxGrade, then raised over water for the bridges.</summary>
    private static double[] Profile(double[] ground, double[] water, double ds, double startY, double endY)
    {
        int m = ground.Length;
        bool Wet(int i) => water[i] > ground[i] - 0.5;
        var target = new double[m];
        for (int i = 0; i < m; i++) target[i] = Wet(i) ? water[i] + 1 : ground[i];
        var y = new double[m];
        const int w = 5;
        for (int i = 0; i < m; i++)
        {
            double sum = 0;
            int lo = Math.Max(0, i - w), hi = Math.Min(m - 1, i + w);
            for (int k = lo; k <= hi; k++) sum += target[k];
            y[i] = sum / (hi - lo + 1);
        }
        y[0] = startY;
        y[m - 1] = endY;
        double g = MaxGrade * ds;
        for (int pass = 0; pass < 3; pass++)
        {
            for (int i = 1; i < m - 1; i++) y[i] = Math.Min(Math.Max(y[i], y[i - 1] - g), y[i - 1] + g);
            for (int i = m - 2; i > 0; i--) y[i] = Math.Min(Math.Max(y[i], y[i + 1] - g), y[i + 1] + g);
        }
        const double wantDeck = BridgeClearance + DeckThickness + 0.5;
        for (int i = 1; i < m - 1; i++)
        {
            if (!Wet(i)) continue;
            double cap = Math.Min(startY + g * i, endY + g * (m - 1 - i));
            y[i] = Math.Max(y[i], Math.Max(water[i] + LowBridgeClearance + DeckThickness, Math.Min(water[i] + wantDeck, cap)));
        }
        for (int i = 1; i < m - 1; i++) y[i] = Math.Max(y[i], y[i - 1] - g);
        for (int i = m - 2; i > 0; i--) y[i] = Math.Max(y[i], y[i + 1] - g);
        return y;
    }

    private static P ExitToward(CitySite city, CitySite other)
    {
        double d = Hypot(other.X - city.X, other.Z - city.Z), r = city.Radius * CityExit;
        if (d == 0) d = 1;
        return new P(city.X + (other.X - city.X) / d * r, city.Z + (other.Z - city.Z) / d * r);
    }

    /// <summary>The road between two cities, or null if it would cross too much water.</summary>
    public static Road? Build(ITerrainSampler terrain, CitySite c0, CitySite c1)
    {
        var (a, b) = c0.Id < c1.Id ? (c0, c1) : (c1, c0);
        List<P> pts = Resample(Smooth(Route(terrain, ExitToward(a, b), ExitToward(b, a))), RoadStep);
        int m = pts.Count;
        var ground = new double[m];
        var water = new double[m];
        double wetLength = 0, ds = Hypot(pts[1].X - pts[0].X, pts[1].Z - pts[0].Z);
        for (int i = 0; i < m; i++)
        {
            ground[i] = terrain.BaseHeightAt(pts[i].X, pts[i].Z);
            water[i] = terrain.WaterLevelAt(pts[i].X, pts[i].Z);
            if (water[i] > ground[i] - 0.5) wetLength += ds;
        }
        if (wetLength > MaxWaterLength) return null;
        double[] y = Profile(ground, water, ds, a.GroundY, b.GroundY);
        bool Elevated(int i) => water[i] > ground[i] - 0.5 || y[i] - ground[i] > BridgeFill;

        var road = new Road();
        for (int i = 0; i < m - 1; i++)
        {
            P p = pts[i], q = pts[i + 1];
            road.Pieces.Add(new RoadPiece
            {
                Ax = p.X, Az = p.Z, Bx = q.X, Bz = q.Z, Ay = y[i], By = y[i + 1],
                HalfWidth = RoadHalfWidth, Bridge = Elevated(i) || Elevated(i + 1), RoadA = a.Id, RoadB = b.Id, Index = i,
            });
            road.MinX = Math.Min(road.MinX, Math.Min(p.X, q.X));
            road.MaxX = Math.Max(road.MaxX, Math.Max(p.X, q.X));
            road.MinZ = Math.Min(road.MinZ, Math.Min(p.Z, q.Z));
            road.MaxZ = Math.Max(road.MaxZ, Math.Max(p.Z, q.Z));
        }
        for (int i = 0; i < road.Pieces.Count; i++)
        {
            if (!road.Pieces[i].Bridge) continue;
            int j = i;
            while (j + 1 < road.Pieces.Count && road.Pieces[j + 1].Bridge) j++;
            road.Bridges.Add(MakeBridge($"{a.Id}-{b.Id}:{i}", pts, y, ground, water, road.Pieces.GetRange(i, j + 1 - i), i, j + 1));
            i = j;
        }
        return road;
    }

    private static BridgeSpan MakeBridge(string key, List<P> pts, double[] y, double[] ground, double[] water, List<RoadPiece> pieces, int first, int last)
    {
        int w0 = -1, w1 = -1;
        double bottomY = double.NegativeInfinity;
        for (int k = first; k <= last; k++)
        {
            if (water[k] <= ground[k] - 0.5) continue;
            if (w0 < 0) w0 = k;
            w1 = k;
            bottomY = Math.Max(bottomY, water[k]);
        }
        double center = (w0 + w1) / 2.0;
        if (w0 < 0)
        {
            // Over a dip, not water: centred where the road is highest above the ground.
            int top = first;
            bottomY = double.PositiveInfinity;
            for (int k = first; k <= last; k++)
            {
                if (y[k] - ground[k] > y[top] - ground[top]) top = k;
                bottomY = Math.Min(bottomY, ground[k]);
            }
            center = top;
        }
        double ds = Hypot(pts[1].X - pts[0].X, pts[1].Z - pts[0].Z);
        int Segment(double s) => Math.Min(Math.Max((int)Math.Floor(s), 0), pts.Count - 2);
        P At(double s)
        {
            int k = Segment(s);
            return new P(pts[k].X + (pts[k + 1].X - pts[k].X) * (s - k), pts[k].Z + (pts[k + 1].Z - pts[k].Z) * (s - k));
        }
        double ValueAt(double[] arr, double s)
        {
            int k = Segment(s);
            return arr[k] + (arr[k + 1] - arr[k]) * (s - k);
        }
        P c = At(center);
        int k0 = Math.Min((int)Math.Floor(center), pts.Count - 2);
        double open = Math.Min(110, Math.Max(45, (w0 >= 0 ? (w1 - w0) / 2.0 * ds : 0) + 15));
        var piers = new List<Pier>();
        for (int dir = -1; dir <= 1; dir += 2)
        {
            for (double off = open + PierHalf + 1; ; off += PierSpacing)
            {
                double s = center + dir * off / ds;
                if (s <= first + 20 / ds || s >= last - 20 / ds) break;
                P p = At(s);
                double topY = ValueAt(y, s) - DeckThickness, bottom = ValueAt(ground, s) - 2;
                if (topY - bottom > 2) piers.Add(new Pier(p.X, p.Z, bottom, topY));
            }
        }
        return new BridgeSpan
        {
            Key = key, X = c.X, Z = c.Z,
            Heading = Math.Atan2(pts[k0 + 1].X - pts[k0].X, pts[k0 + 1].Z - pts[k0].Z),
            HalfSpan = Math.Max(center - first, last - center) * ds,
            BottomY = bottomY, DeckY = ValueAt(y, center) - DeckThickness, OpenHalfWidth = open,
            HalfWidth = RoadHalfWidth, Pieces = pieces, Piers = piers,
        };
    }
}
