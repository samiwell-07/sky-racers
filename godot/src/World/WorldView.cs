using System;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>A whole world on screen: ground, water, props, air and runway, and the data to fly in it.</summary>
public sealed partial class WorldView : Node3D
{
    private readonly WorldBuilder builder;
    private readonly ShaderMaterial water, ground;
    private Vector3 streetsAt = Vector3.Inf;
    private double seaWind = double.NaN;
    private System.Threading.Tasks.Task<Sea.Result>? newSea;
    private double time;

    public WorldView(WorldSpec spec)
    {
        Name = $"World-{spec.Key}";
        World = GameWorlds.Create(spec);
        Ground = new HeightField(World);
        Props = new PropField(World);
        Collision = new CollisionSystem(Ground, Props);
        builder = new WorldBuilder(spec, Math.Max(2, System.Environment.ProcessorCount - 3));
        Air = new AirView(builder);
        AddChild(Air);
        Air.GroundMapped = Horizon.SetGround;
        Texture photos = GD.Load<Texture>("res://assets/textures/ground_color.webp");
        ground = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/ground.gdshader") };
        ground.SetShaderParameter("ground_color", photos);
        ground.SetShaderParameter("ground_detail", GD.Load<Texture>("res://assets/textures/ground_detail.webp"));
        ground.SetShaderParameter("noise_map", Noise.Texture);
        ground.SetShaderParameter("crown_map", Noise.Crowns);
        Air.LitByLamp(ground);
        water = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
        water.SetShaderParameter("wave_map", Noise.Waves);
        var far = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/far.gdshader") };
        far.SetShaderParameter("noise_map", Noise.Texture);
        Terrain = new TerrainView(builder, Horizon, Air.Register(ground), Air.Register(water), Air.Register(far));
        AddChild(Terrain);
        Trees = new PropView(builder, World, Props, Air, Horizon, photos);
        Trees.Tell(ground);
        AddChild(Trees);
        AddChild(runway = Runway());
    }

    /// <summary>Rain makes ground and roads dark and shiny.</summary>
    public void SetWet(float wet) => ground.SetShaderParameter("wet", wet);

    /// <summary>The water's material, for what happens on its surface.</summary>
    public ShaderMaterial Water => water;

    private StandardMaterial3D edgeLamps = null!;
    private float lampPower = 2.2f;
    private readonly Node3D runway;
    public bool RunwayVisible { set => runway.Visible = value; }
    public Horizon Horizon { get; } = new();
    public IWorld World { get; }
    public HeightField Ground { get; }
    public PropField Props { get; }
    public CollisionSystem Collision { get; }
    public AirView Air { get; }
    public TerrainView Terrain { get; }
    public PropView Trees { get; }
    /// <summary>True when everything near the camera is drawn.</summary>
    public bool Settled => Terrain.Complete && Trees.Complete && builder.Pending == 0;
    public int Pending => builder.Pending;

    /// <summary>Gives the water new waves when the wind has changed. They are worked out in the background.</summary>
    private void MakeSea(double wind)
    {
        if (newSea is null && Math.Abs(wind - seaWind) > 0.4 || double.IsNaN(seaWind))
        {
            seaWind = wind;
            newSea = System.Threading.Tasks.Task.Run(() => Sea.Make(wind));
        }
        if (newSea is not { IsCompleted: true }) return;
        Sea.Result r = newSea.Result;
        newSea = null;
        string[] names = { "sea_long", "sea_mid", "sea_fine" }, sizes = { "long_size", "mid_size", "fine_size" };
        for (int i = 0; i < names.Length; i++)
        {
            water.SetShaderParameter(names[i], Sea.Texture(r.Pictures[i]));
            water.SetShaderParameter(sizes[i], new Vector3(r.Strengths[i].X, r.Strengths[i].Y, 1 / Sea.Patches[i]));
        }
        water.SetShaderParameter("wind_speed", (float)seaWind);
        if (OS.IsDebugBuild() && OS.GetCmdlineUserArgs().Contains("--seainfo"))
        {
            for (int i = 0; i < 3; i++)
            {
                byte[] sharp = r.Pictures[i].Where((_, k) => k % 4 == 3).OrderBy(b => b).ToArray();
                GD.Print($"PRINT sea {Sea.Patches[i]} m at {seaWind} m/s: steepest {r.Strengths[i].X:0.00}, tallest {r.Strengths[i].Y:0.00} m, crest 50/90/97/99.5%: {sharp[sharp.Length / 2]}, {sharp[sharp.Length * 9 / 10]}, {sharp[sharp.Length * 97 / 100]}, {sharp[(int)(sharp.Length * 0.995)]}");
            }
        }
    }

    /// <param name="wind">Its speed in m/s.</param>
    /// <param name="toward">Direction it blows to: degrees, 0 = north, 90 = east.</param>
    public void Refresh(Vector3 eye, double wind, double toward, double dt)
    {
        long t = Clockwork.Start();
        MakeSea(wind);
        Clockwork.Stop("sea", t);
        // Turned up in the dark, as on a real runway.
        float power = 2.2f + 7 * Air.Night;
        if (Math.Abs(power - lampPower) > 0.05f) edgeLamps.AlbedoColor = new Color(power, power, power);
        lampPower = power;
        double angle = toward * MathUtil.Deg2Rad;
        water.SetShaderParameter("wind_dir", new Vector2((float)Math.Sin(angle), (float)-Math.Cos(angle)));
        time = (time + dt) % 3600;
        water.SetShaderParameter("now", (float)time);
        water.SetShaderParameter("wave_strength", (float)(0.45 + Math.Min(1, wind / 16) * 0.85));
        t = Clockwork.Start();
        Terrain.Refresh(eye);
        Clockwork.Stop("terrain", t);
        Air.SetView((float)Terrain.ViewDistance);
        t = Clockwork.Start();
        Trees.Refresh(eye, time);
        Clockwork.Stop("trees", t);
        t = Clockwork.Start();
        if (eye.DistanceTo(streetsAt) > 300) Streets(eye);
        Clockwork.Stop("streets", t);
        t = Clockwork.Start();
        Air.Follow(eye);
        Horizon.Refresh(eye);
        Clockwork.Stop("horizon", t);
    }

    /// <summary>Tells the ground where the four nearest cities are; it draws their streets itself.</summary>
    private void Streets(Vector3 eye)
    {
        streetsAt = eye;
        var place = new Vector3[4];
        var turn = new Vector3[4];
        int i = 0;
        foreach (CitySite c in World.CitiesNear(eye.X, eye.Z, 12000).OrderBy(c => MathUtil.Hypot(c.X - eye.X, c.Z - eye.Z) - c.Radius).Take(4))
        {
            place[i] = new Vector3((float)c.X, (float)c.Z, (float)c.Radius);
            turn[i++] = new Vector3((float)Math.Cos(c.Heading), (float)Math.Sin(c.Heading), (float)c.GroundY);
        }
        ground.SetShaderParameter("city_place", place);
        ground.SetShaderParameter("city_turn", turn);
    }

    /// <summary>Painted markings; the asphalt itself is part of the ground.</summary>
    private Node3D Runway()
    {
        RunwayRect r = World.Airfield;
        var w = new MeshWriter();
        var white = new Color(0.62f, 0.62f, 0.6f);
        void Stripe(double x, double z, double width, double length)
        {
            Vector3 P(double dx, double dz) => new((float)(x + dx * width / 2), 0, (float)(z + dz * length / 2));
            w.Quad(P(-1, -1), P(1, -1), P(1, 1), P(-1, 1), white, new Vector3((float)x, -1, (float)z));
        }
        double half = r.HalfLength;
        foreach (int side in new[] { -1, 1 })
        {
            Stripe(side * (r.HalfWidth - 1.5), 0, 0.9, half * 2 - 20);
            for (int k = 0; k < 8; k++) foreach (int end in new[] { -1, 1 }) Stripe(side * (3.2 + k * 2.6), end * (half - 32), 1.7, 36);
            foreach (int end in new[] { -1, 1 }) Stripe(side * 9, end * (half - 330), 6, 50);
        }
        for (double z = -half + 90; z < half - 80; z += 60) Stripe(0, z, 0.9, 32);
        var material = Air.Register(new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/solid.gdshader") });
        material.SetShaderParameter("photo_strength", 0f);
        Air.LitByLamp(material);
        var node = new Node3D { Position = new Vector3((float)r.X, (float)r.Height + 0.06f, (float)r.Z) };
        node.AddChild(new MeshInstance3D { Mesh = w.Build(material), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // Edge lights: white along the sides, green and red at the ends.
        var lamps = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new SphereMesh { Radius = 0.36f, Height = 0.6f, RadialSegments = 6, Rings = 3 } };
        int rows = (int)(half * 2 / 60) + 1;
        lamps.InstanceCount = rows * 2 + 24;
        int at = 0;
        void Light(double x, double z, Color c)
        {
            lamps.SetInstanceTransform(at, new Transform3D(Basis.Identity, new Vector3((float)x, 0.25f, (float)z)));
            lamps.SetInstanceColor(at++, c);
        }
        for (int i = 0; i < rows; i++) foreach (int side in new[] { -1, 1 }) Light(side * (r.HalfWidth + 1.5), -half + i * 60, new Color(1, 0.86f, 0.6f));
        for (int i = 0; i < 12; i++)
        {
            Light((i - 5.5) * 4, half + 3, new Color(0.2f, 1, 0.35f));
            Light((i - 5.5) * 4, -half - 3, new Color(1, 0.15f, 0.1f));
        }
        node.AddChild(new MultiMeshInstance3D { Multimesh = lamps, MaterialOverride = edgeLamps = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, AlbedoColor = new Color(2.2f, 2.2f, 2.2f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return node;
    }

    public override void _ExitTree() => builder.Dispose();
}
