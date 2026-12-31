using System;
using System.Collections.Generic;
using static SkyRacers.Core.MathUtil;

namespace SkyRacers.Core;

public enum GateCrossing { None, Inside, Outside }

public readonly record struct GateResult(bool Happened, bool Missed = false, int Gate = 0, bool LapDone = false, bool Finished = false);

/// <summary>How far one racer is: the player, a computer pilot or a friend (race/RaceProgress.ts).</summary>
public sealed class RaceProgress
{
    public const double MissedGatePenalty = 3;
    /// <summary>Passing a gate's plane up to this far outside of it counts as missing it.</summary>
    public const double MissRadius = 400;

    public RaceProgress(int gates, int laps) => (GateCount, Laps) = (gates, laps);

    public int GateCount { get; }
    public int Laps { get; }
    public int GateIndex { get; private set; }
    public int Lap { get; private set; } = 1;
    public bool Finished { get; private set; }
    /// <summary>With penalties.</summary>
    public double FinishTime { get; private set; }
    public double Penalties { get; private set; }
    public int Missed { get; private set; }
    /// <summary>Race time at each gate, without penalties, and the penalties collected until then.</summary>
    public List<double> Splits { get; } = new();
    public List<double> PenaltySplits { get; } = new();
    public int GatesDone => Splits.Count;

    /// <summary>Whether a straight way crosses the gate's plane forward, and how: through the frame or beside it.</summary>
    /// <param name="t">Where along the way, 0 to 1.</param>
    public static GateCrossing Cross(Vec3 from, Vec3 to, Gate gate, double missRadius, out double t)
    {
        double Ahead(Vec3 p) => (p.X - gate.Center.X) * gate.Normal.X + (p.Z - gate.Center.Z) * gate.Normal.Z;
        double d0 = Ahead(from), d1 = Ahead(to);
        t = 0;
        if (!(d0 < 0 && d1 >= 0)) return GateCrossing.None;
        t = d0 / (d0 - d1);
        double x = from.X + (to.X - from.X) * t - gate.Center.X, y = from.Y + (to.Y - from.Y) * t - gate.Center.Y, z = from.Z + (to.Z - from.Z) * t - gate.Center.Z;
        double u = Math.Abs(x * -gate.Normal.Z + z * gate.Normal.X) - gate.Width / 2 - gate.Frame, v = Math.Abs(y) - gate.Height / 2 - gate.Frame;
        if (u <= 0 && v <= 0) return GateCrossing.Inside;
        return Hypot(Math.Max(u, 0), Math.Max(v, 0)) <= missRadius ? GateCrossing.Outside : GateCrossing.None;
    }

    /// <summary>Checks the way of every point of a jet during one physics step against the next gate.</summary>
    /// <param name="time">Race time at the end of the step.</param>
    public GateResult Update(IReadOnlyList<Vec3> from, IReadOnlyList<Vec3> to, IReadOnlyList<Gate> gates, double time, double dt)
    {
        if (Finished) return default;
        Gate gate = gates[GateIndex];
        double inside = double.PositiveInfinity, outside = double.PositiveInfinity;
        for (int i = 0; i < from.Count; i++)
        {
            GateCrossing c = Cross(from[i], to[i], gate, MissRadius, out double t);
            if (c == GateCrossing.Inside) inside = Math.Min(inside, t);
            else if (c == GateCrossing.Outside) outside = Math.Min(outside, t);
        }
        // Any part of the jet through the opening is enough.
        if (double.IsFinite(inside)) return Advance(false, At(inside));
        if (!double.IsFinite(outside)) return default;
        Penalties += MissedGatePenalty;
        Missed++;
        return Advance(true, At(outside));

        double At(double t) => Math.Max(0, time - dt * (1 - Clamp(t, 0, 1)));
    }

    private GateResult Advance(bool missed, double time)
    {
        int gate = GateIndex;
        Splits.Add(time);
        PenaltySplits.Add(Penalties);
        bool lap = ++GateIndex >= GateCount;
        if (lap && Lap >= Laps)
        {
            Finished = true;
            FinishTime = time + Penalties;
            GateIndex = GateCount - 1;
        }
        else if (lap)
        {
            Lap++;
            GateIndex = 0;
        }
        return new GateResult(true, missed, gate, lap, Finished);
    }

    /// <summary>Takes over how far a friend is, as told by his own game.</summary>
    public void Set(int gatesDone, double penalties, bool finished, double finishTime)
    {
        Penalties = penalties;
        while (Splits.Count < gatesDone) { Splits.Add(0); PenaltySplits.Add(penalties); }
        (Finished, FinishTime) = (finished, finishTime);
        if (finished) (Lap, GateIndex) = (Laps, GateCount - 1);
        else (Lap, GateIndex) = (Math.Min(Laps, gatesDone / GateCount + 1), gatesDone % GateCount);
    }

    /// <summary>For ranking racers during the race: more is further.</summary>
    /// <param name="position">Where the racer is now.</param>
    public double Rank(Vec3 position, IReadOnlyList<Gate> gates)
    {
        if (Finished) return 1e9 - FinishTime;
        Vec3 g = gates[GateIndex].Center;
        double left = Math.Sqrt((g.X - position.X) * (g.X - position.X) + (g.Y - position.Y) * (g.Y - position.Y) + (g.Z - position.Z) * (g.Z - position.Z));
        return GatesDone * 10000.0 - Math.Min(left, 9999);
    }
}

/// <summary>A recorded race, to fly against yourself.</summary>
public sealed class GhostData
{
    public string JetId { get; set; } = "";
    /// <summary>With penalties.</summary>
    public double Time { get; set; }
    public double Interval { get; set; } = 0.05;
    /// <summary>x, y, z and the turn's x, y, z, w for each moment.</summary>
    public List<float> Poses { get; set; } = new();
    public List<double> Splits { get; set; } = new();
    public List<double> Penalties { get; set; } = new();

    private const int Width = 7;
    public int Count => Poses.Count / Width;

    public void Record(double time, Vec3 at, Quat turn)
    {
        while (time >= Count * Interval - 1e-6)
        {
            foreach (double v in new[] { at.X, at.Y, at.Z, turn.X, turn.Y, turn.Z, turn.W }) Poses.Add((float)v);
        }
    }

    /// <summary>Its pose at a moment of the race; false once it is over.</summary>
    public bool Sample(double time, Vec3 at, Quat turn)
    {
        if (Count == 0) return false;
        double f = Math.Max(0, time / Interval);
        int i = Math.Min((int)f, Count - 1), j = Math.Min(i + 1, Count - 1);
        double t = Math.Min(f - i, 1);
        Vec3 P(int k) => new(Poses[k * Width], Poses[k * Width + 1], Poses[k * Width + 2]);
        Quat Q(int k) => new Quat(Poses[k * Width + 3], Poses[k * Width + 4], Poses[k * Width + 5], Poses[k * Width + 6]).Normalize();
        at.LerpVectors(P(i), P(j), t);
        turn.SlerpQuaternions(Q(i), Q(j), t);
        return f < Count - 1;
    }

    /// <summary>Seconds ahead (negative) or behind at a gate; null if the ghost has no time for it.</summary>
    public double? Gap(int gate, double time, double penalties) => gate < Splits.Count && gate < Penalties.Count ? time + penalties - Splits[gate] - Penalties[gate] : null;
}
