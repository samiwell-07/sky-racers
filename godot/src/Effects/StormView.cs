using System;
using System.Collections.Generic;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Rain in the air, and lightning with its thunder. Does nothing at all in dry weather.</summary>
public sealed partial class StormView : Node3D
{
    private readonly WorldView world;
    private readonly PostView post;
    private readonly ShaderMaterial rain, bolt;
    private readonly MeshInstance3D sheet, strike;
    private readonly Random random = new();
    private readonly List<(double In, float Loudness, float Pitch)> thunder = new();
    private Vector3 lastEye;
    private double next = 5, flashAge = 9, flown;
    private float flashPower;

    /// <summary>Plays thunder: loudness and pitch.</summary>
    public Action<float, float>? Thunder { get; set; }
    /// <summary>0 = dry, 1 = pouring.</summary>
    public float Amount { get; set; }
    /// <summary>For development: lightning now.</summary>
    public bool Force { get; set; }

    public StormView(WorldView world, PostView post, Camera3D camera)
    {
        (this.world, this.post) = (world, post);
        Name = "Storm";
        rain = world.Air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/rain.gdshader"), RenderPriority = 20 });
        sheet = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(2, 2), FlipFaces = true }, MaterialOverride = rain, ExtraCullMargin = 16384, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        AddChild(sheet);
        bolt = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/bolt.gdshader") };
        strike = new MeshInstance3D { MaterialOverride = bolt, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        AddChild(strike);
        lastEye = camera.GlobalPosition;
    }

    /// <param name="camera">Where it is seen from.</param>
    /// <param name="velocity">Of the jet, in m/s.</param>
    public void Refresh(Camera3D camera, Vector3 velocity, double dt)
    {
        Vector3 eye = camera.GlobalPosition;
        // It rains below the clouds only.
        float here = Amount * (float)(1 - MathUtil.Smoothstep(1500, 2300, eye.Y));
        sheet.Visible = here > 0.02f;
        if (sheet.Visible)
        {
            sheet.GlobalPosition = eye;
            Vector3 meet = velocity + new Vector3(0, 9, 0);
            float speed = Math.Max(3, meet.Length());
            Vector3 toward = meet / speed, across = toward.Cross(Math.Abs(toward.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
            flown = (flown + speed * dt) % 4000;
            rain.SetShaderParameter("toward", toward);
            rain.SetShaderParameter("across", across);
            rain.SetShaderParameter("speed", speed);
            rain.SetShaderParameter("flown", (float)flown);
            rain.SetShaderParameter("amount", here);
        }
        Lightning(eye, dt);
        lastEye = eye;
    }

    private void Lightning(Vector3 eye, double dt)
    {
        flashAge += dt;
        if (Amount > 0.45f || Force) next -= dt;
        if (next <= 0 || Force)
        {
            next = 3 + random.NextDouble() * (22 - 14 * Amount);
            double angle = random.NextDouble() * Math.PI * 2, far = 1400 + Math.Pow(random.NextDouble(), 1.4) * 8000;
            if (Force)
            {
                Vector3 ahead = -GetViewport().GetCamera3D().GlobalBasis.Z;
                (angle, far) = (Math.Atan2(ahead.Z, ahead.X) + 0.25, 2600);
            }
            Force = false;
            double x = eye.X + Math.Cos(angle) * far, z = eye.Z + Math.Sin(angle) * far;
            Draw(new Vector3((float)x, 1450, (float)z), new Vector3((float)x + random.Next(-250, 250), (float)world.Ground.GetSurfaceHeight(x, z), (float)z + random.Next(-250, 250)), eye);
            flashAge = 0;
            flashPower = (float)Math.Clamp(2600 / far, 0.35, 1.3);
            thunder.Add((far / 340, (float)Math.Clamp(1900 / far, 0.12, 1), (float)(1.15 - Math.Min(0.45, far / 16000))));
        }
        // Two or three strokes within a third of a second.
        float t = (float)flashAge, glow = t > 0.5f ? 0 : Mathf.Exp(-t * 22) + 0.8f * Mathf.Exp(-Math.Abs(t - 0.13f) * 40) + 0.5f * Mathf.Exp(-Math.Abs(t - 0.24f) * 34);
        strike.Visible = glow > 0.05f;
        if (strike.Visible) bolt.SetShaderParameter("power", glow * flashPower);
        post.Flash = glow * flashPower;
        for (int i = thunder.Count - 1; i >= 0; i--)
        {
            var (left, loud, pitch) = thunder[i];
            if (left - dt <= 0)
            {
                Thunder?.Invoke(loud, pitch);
                thunder.RemoveAt(i);
            }
            else thunder[i] = (left - dt, loud, pitch);
        }
    }

    /// <summary>A crooked path from the cloud to the ground, with branches, as ribbons that face the eye.</summary>
    private void Draw(Vector3 from, Vector3 to, Vector3 eye)
    {
        var w = new MeshWriter();
        void Path(Vector3 a, Vector3 b, float wide, float bright, int depth)
        {
            const int steps = 14;
            Vector3 last = a;
            float sway = a.DistanceTo(b) * 0.055f;
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                Vector3 p = a.Lerp(b, t) + (i == steps ? Vector3.Zero : new Vector3(random.NextSingle() - 0.5f, (random.NextSingle() - 0.5f) * 0.5f, random.NextSingle() - 0.5f) * sway * 2);
                Vector3 side = (p - last).Cross(eye - p).Normalized() * wide;
                Color c = new(bright, bright, bright);
                foreach (var (at, u) in new[] { (last - side, -1f), (last + side, 1f), (p + side, 1f), (last - side, -1f), (p + side, 1f), (p - side, -1f) }) w.Add(at, Vector3.Up, c, new Vector2(u, 0));
                if (depth < 2 && random.NextDouble() < 0.22) Path(p, p + (b - a) * (0.16f + 0.2f * random.NextSingle()) + new Vector3(random.NextSingle() - 0.5f, 0, random.NextSingle() - 0.5f) * a.DistanceTo(b) * 0.45f, wide * 0.55f, bright * 0.4f, depth + 1);
                last = p;
            }
        }
        Path(from, to, Math.Max(6, eye.DistanceTo(from) * 0.0045f), 1, 0);
        strike.Mesh = w.Build();
    }

    public override void _ExitTree() => world.Air.Unregister(rain);
}