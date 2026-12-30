using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace SkyRacers;

/// <summary>
/// How a hand is held. Hand space: the wrist is the origin, fingers point to -Z, the palm faces
/// down (-Y) and the thumb is on the -X side (a right hand; the left one is its mirror image).
/// </summary>
public sealed class HandPose
{
    /// <summary>Three joint angles for each of the four fingers, in radians.</summary>
    public readonly float[] Curl = new float[12];
    /// <summary>How far each finger leans toward the thumb.</summary>
    public readonly float[] Spread = { 0.10f, 0.02f, -0.06f, -0.15f };
    /// <summary>Where the tip of the thumb is, in hand space.</summary>
    public Vector3 Thumb = new(-0.075f, -0.035f, -0.085f);
    public Transform3D Wrist = Transform3D.Identity;

    public HandPose Clone()
    {
        var p = new HandPose { Thumb = Thumb, Wrist = Wrist };
        Curl.CopyTo(p.Curl, 0);
        Spread.CopyTo(p.Spread, 0);
        return p;
    }

    /// <summary>Goes from pose a to pose b (t 0..1), lifting the hand a little on the way.</summary>
    public void Blend(HandPose a, HandPose b, float t, Vector3 lift)
    {
        for (int i = 0; i < 12; i++) Curl[i] = Mathf.Lerp(a.Curl[i], b.Curl[i], t);
        for (int i = 0; i < 4; i++) Spread[i] = Mathf.Lerp(a.Spread[i], b.Spread[i], t);
        Thumb = a.Thumb.Lerp(b.Thumb, t);
        Quaternion q = a.Wrist.Basis.GetRotationQuaternion().Slerp(b.Wrist.Basis.GetRotationQuaternion(), t);
        Wrist = new Transform3D(new Basis(q), a.Wrist.Origin.Lerp(b.Wrist.Origin, t) + lift * Mathf.Sin(t * Mathf.Pi));
    }

    /// <summary>
    /// Closes the fingers around a bar that runs along X at (y, z), like a real grip: each joint
    /// bends until its finger touches the bar.
    /// </summary>
    public HandPose Grip(float y, float z, float radius, int from = 0)
    {
        for (int f = from; f < 4; f++)
        {
            Vector2 p = new(Hand.Knuckles[f].Y, Hand.Knuckles[f].Z), bar = new(y, z);
            float angle = 0;
            for (int j = 0; j < 3; j++)
            {
                float limit = j == 0 ? 1.45f : j == 1 ? 1.8f : 1.15f, bend = 0;
                while (bend < limit)
                {
                    float next = angle + bend + 0.02f;
                    Vector2 end = p + new Vector2(-Mathf.Sin(next), -Mathf.Cos(next)) * Hand.Lengths[f][j];
                    if (Geometry2D.GetClosestPointToSegment(bar, p, end).DistanceTo(bar) < radius + Hand.Radii[f][j]) break;
                    bend += 0.02f;
                }
                Curl[f * 3 + j] = bend;
                angle += bend;
                p += new Vector2(-Mathf.Sin(angle), -Mathf.Cos(angle)) * Hand.Lengths[f][j];
            }
        }
        return this;
    }

    /// <summary>Sets one finger's three joints, in degrees.</summary>
    public HandPose Finger(int f, float a, float b, float c)
    {
        (Curl[f * 3], Curl[f * 3 + 1], Curl[f * 3 + 2]) = (Mathf.DegToRad(a), Mathf.DegToRad(b), Mathf.DegToRad(c));
        return this;
    }
}

/// <summary>A gloved hand with a sleeve: one sculpted skin moved by 17 bones.</summary>
public sealed class Hand
{
    public const int Bones = 17;
    private const int Forearm = 16;
    private const float ArmLength = 0.37f;

    /// <summary>Index, middle, ring and little finger: first joint, bone lengths and glove thickness.</summary>
    public static readonly Vector3[] Knuckles = { new(-0.0305f, 0.005f, -0.094f), new(-0.0085f, 0.008f, -0.098f), new(0.0125f, 0.005f, -0.093f), new(0.0315f, -0.001f, -0.084f) };
    public static readonly float[][] Lengths = { new[] { 0.044f, 0.027f, 0.021f }, new[] { 0.048f, 0.031f, 0.022f }, new[] { 0.044f, 0.029f, 0.022f }, new[] { 0.035f, 0.022f, 0.019f } };
    public static readonly float[][] Radii = { new[] { 0.0112f, 0.0101f, 0.0092f }, new[] { 0.0114f, 0.0103f, 0.0094f }, new[] { 0.0109f, 0.0099f, 0.0090f }, new[] { 0.0099f, 0.0089f, 0.0081f } };
    private static readonly Vector3 ThumbRoot = new(-0.024f, -0.010f, -0.022f);
    private static readonly float[] ThumbLengths = { 0.045f, 0.035f, 0.026f }, ThumbRadii = { 0.0155f, 0.0128f, 0.0112f };
    private static readonly Vector3[] ThumbRest = { new Vector3(-0.66f, -0.26f, -0.70f).Normalized(), new Vector3(-0.46f, -0.24f, -0.86f).Normalized(), new Vector3(-0.32f, -0.22f, -0.92f).Normalized() };
    private static readonly HandPose Rest = MakeRest();
    private static readonly Transform3D[] RestBones = Solve(Rest, new Vector3(0, 0, ArmLength));
    private static readonly Lazy<ArrayMesh> Skin = new(MakeSkin);

    private readonly Color[] rows = new Color[Bones * 3];

    public static ArrayMesh Mesh => Skin.Value;

    private static HandPose MakeRest()
    {
        var p = new HandPose();
        for (int f = 0; f < 4; f++) p.Finger(f, 10, 16, 10);
        (p.Spread[0], p.Spread[1], p.Spread[2], p.Spread[3]) = (0.14f, 0.03f, -0.09f, -0.22f);
        p.Thumb = ThumbRoot + ThumbRest[0] * ThumbLengths[0] + ThumbRest[1] * ThumbLengths[1] + ThumbRest[2] * ThumbLengths[2];
        return p;
    }

    /// <summary>Where every bone is, for a pose and an elbow position in the wrist's surroundings.</summary>
    private static Transform3D[] Solve(HandPose pose, Vector3 elbow)
    {
        var bones = new Transform3D[Bones];
        bones[0] = pose.Wrist;
        for (int f = 0; f < 4; f++)
        {
            Vector3 at = Knuckles[f];
            float angle = 0;
            for (int j = 0; j < 3; j++)
            {
                angle += pose.Curl[f * 3 + j];
                Basis turn = new Basis(Vector3.Up, pose.Spread[f] * (1 - Mathf.Min(angle, 1.4f) * 0.55f)) * new Basis(Vector3.Right, -angle);
                bones[1 + f * 3 + j] = pose.Wrist * new Transform3D(turn, at);
                at += turn * new Vector3(0, 0, -Lengths[f][j]);
            }
        }
        // Thumb: pull the chain toward its target, then back to its root, a few times.
        Span<Vector3> p = stackalloc Vector3[4];
        p[0] = ThumbRoot;
        for (int j = 0; j < 3; j++) p[j + 1] = p[j] + ThumbRest[j] * ThumbLengths[j];
        for (int pass = 0; pass < 10; pass++)
        {
            p[3] = pose.Thumb;
            for (int j = 2; j >= 0; j--) p[j] = p[j + 1] + (p[j] - p[j + 1]).Normalized() * ThumbLengths[j];
            p[0] = ThumbRoot;
            for (int j = 0; j < 3; j++) p[j + 1] = p[j] + (p[j + 1] - p[j]).Normalized() * ThumbLengths[j];
        }
        for (int j = 0; j < 3; j++) bones[13 + j] = pose.Wrist * new Transform3D(new Basis(new Quaternion(ThumbRest[j], (p[j + 1] - p[j]).Normalized())), p[j]);

        Vector3 z = (elbow - pose.Wrist.Origin).Normalized(), y = (pose.Wrist.Basis.Y - z * pose.Wrist.Basis.Y.Dot(z)).Normalized();
        // The sleeve stretches a little, so it always reaches the elbow.
        bones[Forearm] = new Transform3D(new Basis(y.Cross(z), y, z * (elbow.DistanceTo(pose.Wrist.Origin) / ArmLength)), pose.Wrist.Origin);
        return bones;
    }

    /// <summary>Tip of a finger (0..3) in hand space for a pose.</summary>
    public static Vector3 Tip(HandPose pose, int finger)
    {
        HandPose p = pose.Clone();
        p.Wrist = Transform3D.Identity;
        Transform3D last = Solve(p, Vector3.Back)[3 + finger * 3];
        return last * new Vector3(0, -Radii[finger][2] * 0.5f, -Lengths[finger][2] - Radii[finger][2] * 0.7f);
    }

    /// <summary>The bone matrices for the glove shader. `mirror` turns it into a left hand.</summary>
    public Color[] Matrices(HandPose pose, Vector3 elbow, bool mirror)
    {
        Transform3D[] bones = Solve(pose, elbow);
        for (int i = 0; i < Bones; i++)
        {
            Transform3D m = bones[i] * RestBones[i].AffineInverse();
            float s = mirror ? -1 : 1;
            rows[i * 3] = new Color(m.Basis.X.X * s, m.Basis.Y.X * s, m.Basis.Z.X * s, m.Origin.X * s);
            rows[i * 3 + 1] = new Color(m.Basis.X.Y, m.Basis.Y.Y, m.Basis.Z.Y, m.Origin.Y);
            rows[i * 3 + 2] = new Color(m.Basis.X.Z, m.Basis.Y.Z, m.Basis.Z.Z, m.Origin.Z);
        }
        return rows;
    }

    // ------------------------------------------------------------------ the skin

    private static float FingerDistance(Vector3 p, int f)
    {
        float d = 1;
        for (int j = 0; j < 3; j++)
        {
            Transform3D b = RestBones[1 + f * 3 + j];
            Vector3 end = b * new Vector3(0, 0, -Lengths[f][j]);
            float next = j < 2 ? Radii[f][j + 1] : Radii[f][2] * 0.93f;
            d = Sculpt.Smin(d, Sculpt.Rod(p, b.Origin, end, Radii[f][j], next), 0.004f);
            // Padding on the inside of each segment.
            Vector3 pad = b * new Vector3(0, -Radii[f][j] * 0.32f, -Lengths[f][j] * 0.5f);
            d = Sculpt.Smin(d, p.DistanceTo(pad) - Radii[f][j] * 0.86f, 0.006f);
        }
        return d;
    }

    private static float ThumbDistance(Vector3 p)
    {
        float d = 1;
        for (int j = 0; j < 3; j++)
        {
            Transform3D b = RestBones[13 + j];
            d = Sculpt.Smin(d, Sculpt.Rod(p, b.Origin, b.Origin + ThumbRest[j] * ThumbLengths[j], ThumbRadii[j], j < 2 ? ThumbRadii[j + 1] : 0.0104f), 0.006f);
        }
        return d;
    }

    private static float PalmDistance(Vector3 p)
    {
        float d = 1;
        for (int f = 0; f < 4; f++)
        {
            var root = new Vector3(Knuckles[f].X * 0.62f, -0.002f, -0.012f);
            d = Sculpt.Smin(d, Sculpt.Rod(p, root, Knuckles[f] - new Vector3(0, 0.003f, 0), 0.0165f, 0.0128f), 0.013f);
            // Knuckles.
            d = Sculpt.Smin(d, p.DistanceTo(Knuckles[f] + new Vector3(0, 0.0035f, 0.002f)) - 0.0108f, 0.007f);
        }
        // The two cushions of the palm, then the wrist and the glove's cuff.
        d = Sculpt.Smin(d, Sculpt.Rod(p, new Vector3(-0.020f, -0.012f, -0.022f), new Vector3(-0.030f, -0.013f, -0.055f), 0.0165f, 0.0125f), 0.012f);
        d = Sculpt.Smin(d, Sculpt.Rod(p, new Vector3(0.022f, -0.010f, -0.018f), new Vector3(0.026f, -0.009f, -0.062f), 0.0155f, 0.012f), 0.012f);
        var flat = new Vector3(p.X * 0.84f, p.Y * 1.12f, p.Z);
        d = Sculpt.Smin(d, Sculpt.Rod(flat, new Vector3(0, 0, -0.006f), new Vector3(0, 0, 0.075f), 0.0265f, 0.0335f), 0.016f);
        return d;
    }

    private static float Skinned(Vector3 p)
    {
        float d = PalmDistance(p);
        for (int f = 0; f < 4; f++) d = Sculpt.Smin(d, FingerDistance(p, f), 0.0065f);
        return Sculpt.Smin(d, ThumbDistance(p), 0.013f);
    }

    /// <summary>The two bones that move a point of the skin, and the share of the first.</summary>
    private static (int A, int B, float Share) Weights(Vector3 p)
    {
        if (p.Z > -0.006f) return (0, Forearm, 1 - Mathf.SmoothStep(0, 0.045f, p.Z));
        float palm = PalmDistance(p), best = ThumbDistance(p) - 0.002f;
        int first = 13;
        for (int f = 0; f < 4; f++)
        {
            float d = FingerDistance(p, f);
            if (d >= best) continue;
            best = d;
            first = 1 + f * 3;
        }
        bool thumb = first == 13;
        for (int j = 2; j >= 0; j--)
        {
            Transform3D bone = RestBones[first + j];
            Vector3 dir = thumb ? ThumbRest[j] : -bone.Basis.Z, before = j == 0 ? (thumb ? new Vector3(-0.2f, 0, -1).Normalized() : Vector3.Forward) : thumb ? ThumbRest[j - 1] : -RestBones[first + j - 1].Basis.Z;
            float s = (p - bone.Origin).Dot((dir + before).Normalized()), soft = j == 0 ? (thumb ? 0.018f : 0.011f) : 0.0075f;
            if (s < -soft) continue;
            if (j == 0 && s < soft && palm < best - 0.006f) return (0, 0, 1);
            return (first + j, j == 0 ? 0 : first + j - 1, Mathf.SmoothStep(-soft, soft, s));
        }
        return (0, 0, 1);
    }

    private static ArrayMesh MakeSkin()
    {
        Sculpt.Result r = Sculpt.Mesh(Skinned, new Aabb(new Vector3(-0.125f, -0.058f, -0.222f), new Vector3(0.195f, 0.098f, 0.292f)), 0.0027f);
        var color = new Color[r.Points.Length];
        Parallel.For(0, color.Length, i =>
        {
            var (a, b, share) = Weights(r.Points[i]);
            float open = Mathf.Clamp(Skinned(r.Points[i] + r.Normals[i] * 0.011f) / 0.011f, 0.15f, 1);
            color[i] = new Color(a / 255f, b / 255f, share, open);
        });
        var w = new MeshWriter();
        void Corner(int i) => w.Add(r.Points[i], r.Normals[i], color[i]);
        for (int i = 0; i < r.Triangles.Length; i += 3)
        {
            Corner(r.Triangles[i]);
            Corner(r.Triangles[i + 1]);
            Corner(r.Triangles[i + 2]);
        }
        Sleeve(w);
        return w.Build();
    }

    /// <summary>The flight suit's sleeve, with a hem and folds that bunch up at the wrist.</summary>
    private static void Sleeve(MeshWriter w)
    {
        const int around = 40, along = 46;
        const float start = 0.038f, length = 0.34f;
        Vector3 P(int i, int j)
        {
            float t = Math.Max(0, i - 3) / (float)(along - 3), a = j * Mathf.Tau / around, z = start + t * length;
            float bunch = Mathf.Exp(-t * 4.5f), radius = 0.0425f + t * 0.014f;
            radius += Mathf.Sin(z * 118 + Mathf.Sin(a * 2 + 1) * 1.9f + Mathf.Sin(a * 3) * 0.8f) * (0.0012f + 0.0030f * bunch) + Mathf.Sin(z * 47 + a * 2) * 0.0016f;
            // The first rows turn the hem over: inside, edge, outside.
            if (i == 0) (radius, z) = (0.036f, start + 0.022f);
            if (i == 1) (radius, z) = (0.0385f, start + 0.002f);
            if (i == 2) (radius, z) = (radius - 0.0008f, start - 0.001f);
            return new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius * 0.9f, z);
        }
        var color = new Color(Forearm / 255f, Forearm / 255f, 1, 1);
        var uv = new Vector2(1, 0);
        Vector3 N(int i, int j)
        {
            Vector3 n = (P(Math.Min(along, i + 1), j) - P(Math.Max(0, i - 1), j)).Cross(P(i, j + 1) - P(i, j - 1)).Normalized();
            Vector3 radial = new(P(i, j).X, P(i, j).Y, 0);
            return i > 1 && n.Dot(radial) < 0 ? -n : i <= 1 && n.Dot(radial) > 0 ? -n : n;
        }
        for (int i = 0; i < along; i++)
        {
            for (int j = 0; j < around; j++)
            {
                (int I, int J)[] c = { (i, j), (i + 1, j), (i, j + 1), (i, j + 1), (i + 1, j), (i + 1, j + 1) };
                foreach (var (ci, cj) in c) w.Add(P(ci, cj), N(ci, cj), color with { A = ci < 2 ? 0.3f : 1 }, uv);
            }
        }
    }
}
