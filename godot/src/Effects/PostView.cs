using System;
using System.Threading.Tasks;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>Volumetric clouds, motion blur and the final look, in one pass over the finished picture.</summary>
public sealed partial class PostView : Node3D
{
    private readonly AirView air;
    private readonly Camera3D camera;
    private readonly ShaderMaterial post, clouds;
    private readonly SubViewport cloudPort, softPort;
    private readonly ColorRect cloudRect, softRect;
    private readonly MeshInstance3D quad, patch;
    private Vector3 lastEye;
    private bool cut = true;

    public PostView(AirView air, Camera3D camera)
    {
        this.air = air;
        this.camera = camera;
        Name = "Post";
        clouds = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/clouds.gdshader") };
        clouds.SetShaderParameter("noise_map", Noise.Texture);
        clouds.SetShaderParameter("puff_map", PuffMap);
        cloudPort = new SubViewport { Disable3D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Size = new Vector2I(480, 270) };
        cloudRect = new ColorRect { Material = clouds };
        cloudPort.AddChild(cloudRect);
        // Inside the other picture, so that it is drawn first.
        softPort = new SubViewport { Disable3D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Size = cloudPort.Size };
        var soften = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/soften.gdshader") };
        softRect = new ColorRect { Material = soften };
        softPort.AddChild(cloudPort);
        softPort.AddChild(softRect);
        AddChild(softPort);
        soften.SetShaderParameter("picture", cloudPort.GetTexture());

        post = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/post.gdshader"), RenderPriority = -100 };
        post.SetShaderParameter("cloud_view", softPort.GetTexture());
        air.Register(post);
        quad = new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(2, 2), FlipFaces = true }, MaterialOverride = post, ExtraCullMargin = 16384, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        camera.AddChild(quad);
        quad.Position = new Vector3(0, 0, -1);
        var depth = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/helmet_depth.gdshader"), RenderPriority = -99 };
        patch = new MeshInstance3D { Mesh = quad.Mesh, MaterialOverride = depth, ExtraCullMargin = 16384, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = quad.Position, Visible = false };
        camera.AddChild(patch);
    }

    /// <summary>Shows the picture as it is, for measuring.</summary>
    public bool SmoothEdges { set => post.SetShaderParameter("smooth_edges", value); }
    public bool Plain { set => post.SetShaderParameter("plain", value); }
    /// <summary>The full-screen pass itself, for measuring.</summary>
    public bool Enabled { get => quad.Visible; set => quad.Visible = value; }
    public float Cover { get; set; } = 0.45f;
    /// <summary>0 = off, 1 = normal, 2 = strong.</summary>
    public float MotionBlur { get; set; } = 1;
    /// <summary>Everything nearer than this stays sharp.</summary>
    public float SharpDistance { get; set; } = 40;
    /// <summary>Streak and reflections of a movie lens: 0 = off, 1 = normal.</summary>
    public float Lens { get; set; } = 1;
    /// <summary>Visible sunbeams: 0 = off, 1 = normal.</summary>
    public float Beams { get; set; } = 1;
    /// <summary>Lightning, 0 = none.</summary>
    public float Flash
    {
        set
        {
            if (Math.Abs(value - flash) < 0.001f) return;
            flash = value;
            post.SetShaderParameter("flash", value);
        }
    }
    private float flash;
    /// <summary>How far the jet's own structure is seen through, 0 to 1.</summary>
    public float Helmet
    {
        set
        {
            if (Math.Abs(value - helmet) < 0.0005f) return;
            helmet = value;
            post.SetShaderParameter("helmet", value);
            patch.Visible = value > 0;
        }
    }
    private float helmet;
    public float Blackout { get; set; }
    public float Redout { get; set; }
    /// <summary>Cloud picture height in pixels, and steps along each ray.</summary>
    public (int Height, int Steps) CloudDetail { get; set; } = (270, 26);

    private double pulseAge = 9, clock;
    private Vector3 pulseAt;

    /// <summary>Sends a shock wave over the picture, starting at this place in the world.</summary>
    public void Pulse(Vector3 at) => (pulseAge, pulseAt) = (0, at);

    /// <summary>Hot air behind the engines, from and to these places; strength 0 = none.</summary>
    public void Heat(Vector3 from, Vector3 to, float radius, float strength)
    {
        if (strength < 0.02f || camera.IsPositionBehind(from) || camera.IsPositionBehind(to))
        {
            post.SetShaderParameter("heat_size", Vector2.Zero);
            return;
        }
        Vector2 size = GetViewport().GetVisibleRect().Size, a = camera.UnprojectPosition(from) / size, b = camera.UnprojectPosition(to) / size;
        float near = Math.Max(1, camera.GlobalPosition.DistanceTo(from)), wide = radius / near / (2 * Mathf.Tan(Mathf.DegToRad(camera.Fov) / 2));
        post.SetShaderParameter("heat_line", new Vector4(a.X, a.Y, b.X, b.Y));
        post.SetShaderParameter("heat_size", new Vector2(Mathf.Clamp(wide, 0.004f, 0.3f), strength));
    }

    /// <summary>Lets go of the camera, before this is replaced.</summary>
    public void Release()
    {
        air.Unregister(post);
        quad.QueueFree();
        patch.QueueFree();
    }

    /// <summary>Call when the camera jumps, so that one frame is not smeared.</summary>
    public void Cut() => cut = true;

    /// <summary>Call after the camera has moved for this frame.</summary>
    public void Refresh(Vector3 wind, double dt)
    {
        Vector2 size = GetViewport().GetVisibleRect().Size;
        float aspect = size.X / Math.Max(1, size.Y), half = Mathf.Tan(Mathf.DegToRad(camera.Fov) / 2);
        var small = new Vector2I(Math.Max(16, (int)(CloudDetail.Height * aspect)), CloudDetail.Height);
        if (cloudPort.Size != small) cloudPort.Size = softPort.Size = small;
        cloudRect.Size = softRect.Size = small;
        cloudPort.RenderTargetUpdateMode = softPort.RenderTargetUpdateMode = Cover > 0.01f ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Once;
        clouds.SetShaderParameter("eye", camera.GlobalPosition);
        clouds.SetShaderParameter("facing", camera.GlobalBasis.Orthonormalized());
        clouds.SetShaderParameter("spread", new Vector2(half * aspect, half));
        clouds.SetShaderParameter("sun_dir", air.SunDirection);
        clouds.SetShaderParameter("cover", Cover);
        var speed = new Vector2(-wind.X, -wind.Z) * 1.5f;
        clouds.SetShaderParameter("cloud_speed", speed);
        clouds.SetShaderParameter("steps", CloudDetail.Steps);
        float reach = 26000 + Math.Clamp(camera.GlobalPosition.Y - 2500, 0, 12000) * 4.5f;
        clouds.SetShaderParameter("reach", reach);
        post.SetShaderParameter("reach", reach);
        air.SetClouds(Cover, speed);

        // Only moving forward blurs: the last position is seen with today's direction, so turning keeps
        // mountains and the horizon sharp. The same at any frame rate: a shutter open for 1/550 s.
        clock = (clock + dt) % 100;
        pulseAge += dt;
        const double pulseTime = 0.55;
        bool pulsing = pulseAge < pulseTime && !camera.IsPositionBehind(pulseAt);
        Vector2 center = pulsing ? camera.UnprojectPosition(pulseAt) / size : Vector2.Zero;
        post.SetShaderParameter("pulse", new Vector3(center.X, center.Y, pulsing ? (float)(pulseAge / pulseTime) : -1));
        post.SetShaderParameter("now", (float)clock);
        Transform3D now = camera.GetCameraTransform();
        var before = new Transform3D(now.Basis, cut ? now.Origin : lastEye);
        post.SetShaderParameter("last_view", camera.GetCameraProjection() * new Projection(before.AffineInverse()));
        post.SetShaderParameter("blur", dt > 0 ? (float)Math.Min(0.8, MotionBlur / 550.0 / dt) : 0f);
        post.SetShaderParameter("longest", 4f + 5f * MotionBlur);
        post.SetShaderParameter("sharp_distance", SharpDistance);
        post.SetShaderParameter("blackout", Blackout);
        post.SetShaderParameter("redout", Redout);
        Vector3 toSun = now.Basis.Inverse() * air.SunDirection;
        // Only a low sun, near the picture, makes beams.
        float low = (float)(1 - MathUtil.Smoothstep(0.25, 0.7, air.SunDirection.Y)) * (1 - air.Night), front = (float)MathUtil.Smoothstep(0.1, 0.45, -toSun.Z);
        Vector2 spot = toSun.Z < -0.05f ? new Vector2(toSun.X / -toSun.Z / (half * aspect), -toSun.Y / -toSun.Z / half) * 0.5f + new Vector2(0.5f, 0.5f) : Vector2.Zero;
        post.SetShaderParameter("lens", Lens * (1 - air.Night));
        post.SetShaderParameter("beams", Beams * low * 0.11f);
        post.SetShaderParameter("sun_spot", new Vector3(spot.X, spot.Y, front > 0 ? front : -1));
        lastEye = now.Origin;
        cut = false;
    }

    private static ImageTexture3D? puffMap;
    /// <summary>Round cloud shapes, shared by everything that is made of vapor.</summary>
    public static ImageTexture3D PuffMap => puffMap ??= MakePuffs();

    /// <summary>A repeating block of round cloud shapes.</summary>
    private static ImageTexture3D MakePuffs()
    {
        const int size = 48;
        var values = new float[size * size * size];
        (int Cells, float Weight)[] octaves = { (4, 0.55f), (8, 0.28f), (16, 0.17f) };
        foreach (var (cells, weight) in octaves)
        {
            var rand = Rng.Mulberry32((uint)(500 + cells));
            var points = new Vector3[cells * cells * cells];
            for (int i = 0; i < points.Length; i++) points[i] = new Vector3((float)rand(), (float)rand(), (float)rand());
            Parallel.For(0, size, z =>
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        Vector3 p = new Vector3(x, y, z) * cells / size;
                        int cx = (int)p.X, cy = (int)p.Y, cz = (int)p.Z;
                        float near = 9;
                        for (int k = 0; k < 27; k++)
                        {
                            int ix = cx + k % 3 - 1, iy = cy + k / 3 % 3 - 1, iz = cz + k / 9 - 1;
                            Vector3 q = points[((iz + cells) % cells * cells + (iy + cells) % cells) * cells + (ix + cells) % cells] + new Vector3(ix, iy, iz);
                            near = Math.Min(near, p.DistanceSquaredTo(q));
                        }
                        values[(z * size + y) * size + x] += (1 - Math.Min(1, Mathf.Sqrt(near))) * weight;
                    }
                }
            });
        }
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (float v in values) (lo, hi) = (Math.Min(lo, v), Math.Max(hi, v));
        var images = new Godot.Collections.Array<Image>();
        for (int z = 0; z < size; z++)
        {
            var bytes = new byte[size * size];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)(255 * (values[z * size * size + i] - lo) / (hi - lo));
            images.Add(Image.CreateFromData(size, size, false, Image.Format.R8, bytes));
        }
        var texture = new ImageTexture3D();
        texture.Create(Image.Format.R8, size, size, size, false, images);
        return texture;
    }
}
