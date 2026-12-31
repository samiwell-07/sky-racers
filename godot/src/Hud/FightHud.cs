using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>What the pilot has to know in a dogfight.</summary>
public sealed class FightPicture
{
    public double Heat, Lock, Shield;
    public bool Overheated, Locked;
    public int Missiles, Flares;
    /// <summary>Seconds until a pilot outside the zone is lost; null inside.</summary>
    public double? OutsideLeft;
    public (Vector3 At, double Distance)? Incoming;
    /// <summary>Where to aim the gun.</summary>
    public Vector3? Lead;
    public readonly List<(Vector3 At, string Name, double Distance, bool Target, double Health, bool Shield)> Jets = new();
    public double HitAge = 9;

    public void Hit() => HitAge = 0;
}

/// <summary>Marks around other jets, and everything about weapons. Shown in both views, as in a pilot's helmet.</summary>
public sealed partial class FlightHud
{
    /// <summary>Names over rivals and friends.</summary>
    public readonly List<(Vector3 At, string Name, Color Tone, double Distance)> Tags = new();
    public FightPicture? Fight { get; set; }

    /// <summary>Where a place in the world is on the screen; null behind the camera.</summary>
    private Vector2? OnScreen(Vector3 p) => camera.IsPositionBehind(p) ? null : camera.UnprojectPosition(p) * (Size / GetViewportRect().Size);

    private static string Distance(double m) => m < 950 ? $"{m:0} m" : $"{m / 1000:0.0} km";

    private void DrawTags()
    {
        foreach (var (at, name, tone, far) in Tags)
        {
            if (OnScreen(at) is not { } p || far > 9000) continue;
            float a = Mathf.Clamp(1.25f - (float)far / 9000, 0.35f, 1);
            Text(p.X, p.Y - 20, name, 18, tone with { A = a }, font: Ui.Bold);
            Text(p.X, p.Y - 2, Distance(far), 15, tone with { A = a * 0.8f });
        }
    }

    private void DrawFight(Vector2 mid)
    {
        if (Fight is not { } f || RespawnIn > 0) return;
        foreach (var j in f.Jets)
        {
            Color c = j.Target ? f.Locked ? Red : Amber : new Color(1, 0.45f, 0.36f);
            if (OnScreen(j.At) is { } p && new Rect2(Vector2.Zero, Size).HasPoint(p))
            {
                float r = Mathf.Clamp(16000 / (float)Math.Max(j.Distance, 1), 15, 90), k = r * 0.45f;
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sy in new[] { -1, 1 })
                    {
                        Vector2 q = p + new Vector2(sx * r, sy * r);
                        Stroke(q, q - new Vector2(sx * k, 0), c);
                        Stroke(q, q - new Vector2(0, sy * k), c);
                    }
                if (j.Target && f.Locked) DrawPolyline(new[] { p + new Vector2(0, -r * 1.45f), p + new Vector2(r * 1.45f, 0), p + new Vector2(0, r * 1.45f), p + new Vector2(-r * 1.45f, 0), p + new Vector2(0, -r * 1.45f) }, c, 3, true);
                else if (j.Target) DrawArc(p, r * 1.35f, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * (float)f.Lock, 32, c, 3, true);
                Text(p.X, p.Y - r - 14, j.Shield ? $"{j.Name} (shield)" : j.Name, 18, c, font: Ui.Bold);
                Text(p.X, p.Y + r + 13, Distance(j.Distance), 16, c);
                if (j.Health < 0.99) DrawRect(new Rect2(p.X - 22, p.Y + r + 24, 44 * (float)j.Health, 4), j.Health > 0.4 ? c : Red);
            }
            else Pointer(j.At, c, Size.Y * 0.40f, 1);
        }
        if (f.Lead is { } lead && OnScreen(lead) is { } l)
        {
            DrawArc(l, 15, 0, Mathf.Tau, 28, new Color(0, 0.02f, 0.02f, 0.35f), 5.5f, true);
            DrawArc(l, 15, 0, Mathf.Tau, 28, Main, 2.5f, true);
            DrawCircle(l, 2.8f, Main, true, -1, true);
        }
        // Where the gun points.
        if (Nose is { } nose && OnScreen(nose) is { } n)
        {
            foreach (Vector2 d in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down }) Stroke(n + d * 6, n + d * 15, Main);
        }
        if (f.HitAge < 0.3)
        {
            f.HitAge += GetProcessDeltaTime();
            Color c = Colors.White with { A = 1 - (float)f.HitAge / 0.35f };
            foreach (Vector2 d in new Vector2[] { new(1, 1), new(1, -1), new(-1, 1), new(-1, -1) }) Stroke(mid + d * 12, mid + d * 24, c, 3);
        }
        Weapons(f, new Vector2(mid.X, Size.Y - 62));
        double blink = d.Time % 0.36;
        if (f.Incoming is { } m)
        {
            if (blink < 0.24) Text(mid.X, mid.Y - 190, $"MISSILE  {Distance(m.Distance)}", 40, Red, font: Ui.Bold);
            Text(mid.X, mid.Y - 154, $"Turn hard, drop flares: {controls.KeyLabel(GameAction.Flares)}", 20, Ui.Text);
            Pointer(m.At, Red, 118, 1.6f);
        }
        else if (f.OutsideLeft is { } left)
        {
            Text(mid.X, mid.Y - 190, $"BACK TO THE FIGHT  {Math.Ceiling(left):0}", 38, blink < 0.24 ? Red : Amber, font: Ui.Bold);
        }
        else if (f.Shield > 0) Text(mid.X, mid.Y - 190, $"Protected for {Math.Ceiling(f.Shield):0} s", 22, Main);
        else if (f.Locked) Text(mid.X, mid.Y - 190, $"LOCKED: fire with {controls.KeyLabel(GameAction.Missile)}", 26, Red, font: Ui.Bold);
    }

    /// <summary>Straight ahead of the jet, far away.</summary>
    public Vector3? Nose { get; set; }

    /// <summary>An arrow on a circle around the middle, toward something outside the picture.</summary>
    private void Pointer(Vector3 to, Color c, float radius, float size)
    {
        Vector3 v = camera.GlobalTransform.AffineInverse() * to;
        var dir = new Vector2(v.X, -v.Y);
        dir = dir.LengthSquared() < 1e-4f ? Vector2.Down : dir.Normalized();
        Vector2 tip = Size / 2 + dir * radius;
        DrawColoredPolygon(new[] { tip + dir * 24 * size, tip + dir.Orthogonal() * 12 * size, tip - dir.Orthogonal() * 12 * size }, c);
    }

    private void Weapons(FightPicture f, Vector2 at)
    {
        var box = new Rect2(at.X - 270, at.Y - 26, 540, 52);
        DrawStyleBox(Ui.Box(new Color(0, 0.03f, 0.035f, 0.46f), 6), box);
        Color gun = f.Overheated ? Red : f.Heat > 0.7 ? Amber : Main;
        Text(box.Position.X + 16, at.Y, "GUN", 17, Dim, HorizontalAlignment.Left);
        DrawRect(new Rect2(box.Position.X + 60, at.Y - 5, 120, 10), new Color(1, 1, 1, 0.16f));
        DrawRect(new Rect2(box.Position.X + 60, at.Y - 5, 120 * (float)f.Heat, 10), gun);
        if (f.Overheated && d.Time % 0.4 < 0.25) Text(box.Position.X + 120, at.Y, "TOO HOT", 15, Colors.White, font: Ui.Bold);
        Text(at.X - 62, at.Y, "MISSILES", 17, Dim, HorizontalAlignment.Left);
        for (int i = 0; i < MissileRules.Count; i++)
        {
            float x = at.X + 34 + i * 17;
            DrawColoredPolygon(new[] { new Vector2(x, at.Y - 14), new Vector2(x + 4, at.Y - 7), new Vector2(x + 4, at.Y + 13), new Vector2(x - 4, at.Y + 13), new Vector2(x - 4, at.Y - 7) }, i < f.Missiles ? Main : new Color(1, 1, 1, 0.14f));
        }
        Text(at.X + 128, at.Y, "FLARES", 17, Dim, HorizontalAlignment.Left);
        Text(box.End.X - 16, at.Y, f.Flares.ToString(), 28, f.Flares > 5 ? Main : Amber, HorizontalAlignment.Right, Ui.Bold);
    }
}
