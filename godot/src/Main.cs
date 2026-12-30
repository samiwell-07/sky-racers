using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Entry point: owns the settings, the controls, the world and the flight in progress.
/// Development options (after "--"): --shot file.png [--after seconds] saves a picture and quits;
/// --seed, --hour, --clouds, --jet, --view cockpit, --river height, --at x,y,z, --yaw degrees,
/// --stick pitch,roll,throttle set the scene.
/// </summary>
public partial class Main : Node3D
{
    private readonly Dictionary<string, string> args = new();
    private Settings settings = null!;
    private Controls controls = null!;
    private WorldView world = null!;
    private PostView post = null!;
    private readonly FlightCamera view = new();
    private Weather weather = null!;
    private Aircraft jet = null!;
    private JetView jetView = null!;
    private readonly FlightData data = new();
    private CockpitView cockpit = null!;
    private GroundHandling wheels = null!;
    private readonly ImpactTracker impacts = new();
    private readonly GTolerance pilot = new();
    private readonly Vec3[] points = new Vec3[Aircraft.CollisionPoints.Length];
    private double time, respawn;
    private int settled;
    private double slowest;
    private FlightControls? scripted;

    private double Number(string name, double fallback) =>
        args.TryGetValue(name, out string? v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : fallback;

    private double[]? Numbers(string name) =>
        args.TryGetValue(name, out string? v) ? v.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray() : null;

    public override void _Ready()
    {
        string[] raw = OS.GetCmdlineUserArgs();
        for (int i = 0; i < raw.Length; i++)
            if (raw[i].StartsWith("--")) args[raw[i][2..]] = i + 1 < raw.Length && !raw[i + 1].StartsWith("--") ? raw[++i] : "";
        settings = Settings.Load();
        controls = new Controls(settings) { Flying = true };
        AddChild(controls);
        AddChild(view.Camera);

        WorldSpec spec = args.ContainsKey("classic") ? WorldSpec.Classic : WorldSpec.Seeded((uint)Number("seed", 42));
        world = new WorldView(spec);
        AddChild(world);
        world.Air.SetTime(Number("hour", settings.TimeOfDay));
        post = new PostView(world.Air, view.Camera) { Cover = (float)Number("clouds", settings.Clouds) };
        AddChild(post);
        weather = new Weather(world.World, settings.Weather);

        JetDefinition def = JetCatalog.Get(args.GetValueOrDefault("jet", settings.JetId));
        jet = new Aircraft(def);
        jetView = new JetView(def, settings.Look, world.Air);
        AddChild(jetView);
        AddChild(cockpit = new CockpitView(world.Air, data));
        wheels = new GroundHandling(world.World.Airfield);
        if (args.GetValueOrDefault("view") == "cockpit") view.View = View.Cockpit;
        if (Numbers("stick") is { } s) scripted = new FlightControls { Pitch = s[0], Roll = s[1], ThrottleLever = s[2] };
        if (args.ContainsKey("shot") || args.ContainsKey("profile")) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Spawn();
    }

    private void Spawn()
    {
        IWorld w = world.World;
        SpawnPoint s = w.AirSpawn;
        double x = s.X, z = s.Z, y = world.Ground.GetSurfaceHeight(x, z) + SpawnConfig.HeightAboveGround, yaw = s.Heading;
        bool ground = settings.StartOnRunway && !args.ContainsKey("shot");
        if (ground)
        {
            RunwayRect r = w.Airfield;
            (x, y, z) = (r.X, r.Height + Aircraft.GearHeight, r.Z + r.HalfLength - 80);
        }
        if (args.ContainsKey("river"))
        {
            var v = Scenery.River(w, s.X, s.Z);
            (x, y, z, yaw) = (v.X, v.Y + Number("river", 60), v.Z, v.Yaw * MathUtil.Deg2Rad);
        }
        if (Numbers("at") is { } at) (x, y, z) = (at[0], at[1], at[2]);
        yaw += Number("yaw", 0) * MathUtil.Deg2Rad;
        jet.Reset(new Vec3(x, y, z), new Quat().SetFromEulerYXZ(0, yaw, 0), ground ? 0 : Number("speed", SpawnConfig.Speed), ground ? 0 : 0.6, ground);
        wheels.Reset(ground, yaw);
        impacts.Reset();
        pilot.Reset();
        respawn = 0;
        jetView.Visible = true;
        jetView.ResetTrails();
        jetView.Refresh(jet, 1, view.Camera.Position, 0);
        view.Snap(jetView.Model.Root.GlobalTransform);
        post.Cut();
    }

    public override void _PhysicsProcess(double dt)
    {
        // Taking pictures: hold still until the world around is ready.
        if (args.ContainsKey("profile") || (args.ContainsKey("shot") && settled < 12)) return;
        if (respawn > 0)
        {
            respawn -= dt;
            if (respawn <= 0) Spawn();
            return;
        }
        weather.Tick(dt);
        impacts.Tick(dt);
        weather.Apply(jet.Flight, world.Collision.AltitudeAboveGround(jet.Position));
        FlightControls c = scripted ?? controls.Read();
        jet.Airbrake = controls.Held(GameAction.Airbrake);
        jet.FixedUpdate(dt, pilot.Unconscious ? default : c);
        if (wheels.Update(jet, dt) == GroundEvent.HardLanding)
        {
            Crash(CrashReason.HardLanding);
            return;
        }
        jet.WorldPoints(points);
        Impact hit = impacts.Apply(world.Collision.Check(points), jet);
        if (hit.Kind == ImpactKind.Crash || hit.Destroyed) Crash(hit.Reason);
        else if (hit.Kind == ImpactKind.Damage) view.Impulse = 0.8;
    }

    private void Crash(CrashReason reason)
    {
        GD.Print($"Crash: {reason}");
        respawn = ImpactTracker.RespawnDelay;
        jetView.Visible = false;
        view.Impulse = 1.5;
    }

    private static Vector3 ToGodot(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    public override void _Process(double dt)
    {
        time += dt;
        if (controls.Pressed(GameAction.Camera)) view.View = view.View == View.Chase ? View.Cockpit : View.Chase;
        if (controls.Pressed(GameAction.Gear) && !wheels.Grounded) jet.GearDown = !jet.GearDown;
        if (controls.Pressed(GameAction.Lights)) jetView.LightsOn = !jetView.LightsOn;
        if (controls.Pressed(GameAction.Respawn)) Spawn();
        if (controls.Pressed(GameAction.Pause)) GetTree().Quit();

        FlightTelemetry t = jet.Flight.Telemetry;
        double agl = world.Collision.AltitudeAboveGround(jet.Position);
        jetView.Refresh(jet, Engine.GetPhysicsInterpolationFraction(), view.Camera.GlobalPosition, dt);
        CanopyShape canopy = JetDesign.Get(jet.Definition.Id).Canopy;
        view.Refresh(jetView.Model.Root.GlobalTransform, new Vector3(0, (float)(canopy.Y + canopy.Height * 0.55), (float)canopy.Z), t, Numbers("look") is { } l ? new Vector2((float)l[0], (float)l[1]) : controls.Look, agl, world.Ground.GetSurfaceHeight, time, dt);
        bool inside = view.View == View.Cockpit && respawn <= 0;
        jetView.ShowBody = !inside;
        cockpit.Visible = inside;
        world.Air.Sun.DirectionalShadowMaxDistance = inside ? 2.5f : 160;
        data.Read(jet, agl, false, wheels.Grounded, jetView.LightsOn, dt);
        if (inside)
        {
            cockpit.WantGear = jet.GearDown;
            cockpit.Refresh(scripted ?? controls.Read(), controls.Held(GameAction.Gun), controls.Held(GameAction.Missile), view.Head, view.Cabin, jetView.Model.SunShare, dt);
        }
        pilot.Update(respawn > 0 ? 1 : t.GLoad, dt);
        post.Blackout = (float)pilot.Blackout;
        post.Redout = (float)pilot.Redout;
        post.SharpDistance = view.View == View.Chase ? 42 : 4;
        post.MotionBlur = (float)Number("blur", settings.BlurStrength);
        world.Refresh(view.Camera.GlobalPosition, weather.Settings.WindSpeed, dt);
        post.Refresh(ToGodot(weather.Wind), dt);
        TakePicture(dt);
    }

    private Profiler? profiler;

    private void Profile(double dt)
    {
        if (settled < 12)
        {
            settled = world.Settled ? settled + 1 : 0;
            return;
        }
        if (profiler is null)
        {
            profiler = new Profiler(GetViewport().GetViewportRid());
            float cover = post.Cover;
            Viewport port = GetViewport();
            profiler.Add("clouds", on => post.Cover = on ? cover : 0);
            profiler.Add("full-screen pass", on => post.Enabled = on);
            profiler.Add("glow", on => world.Air.Environment.GlowEnabled = on);
            profiler.Add("ground and water", on => world.Terrain.Visible = on);
            profiler.Add("trees and buildings", on => world.Trees.Visible = on);
            profiler.Add("jet", on => jetView.Visible = on);
            profiler.Add("anything but the sky", on =>
            {
                post.Cover = on ? cover : 0;
                post.Enabled = world.Terrain.Visible = world.Trees.Visible = jetView.Visible = world.Air.Environment.GlowEnabled = on;
            });
            profiler.Add("sun shadow map", on => world.Air.Sun.ShadowEnabled = on);
            profiler.Add("a third of the pixels", on => port.Scaling3DScale = on ? 1 : 0.8165f);
            profiler.Add("three quarters of the pixels", on => port.Scaling3DScale = on ? 1 : 0.5f);
        }
        if (profiler.Step(dt)) GetTree().Quit();
    }

    private double flown, frames, busy;
    private int taken;

    private void TakePicture(double dt)
    {
        if (args.ContainsKey("profile"))
        {
            Profile(dt);
            return;
        }
        if (!args.TryGetValue("shot", out string? path)) return;
        if (settled < 12)
        {
            settled = world.Settled ? settled + 1 : 0;
            return;
        }
        double before = flown;
        flown += dt;
        // --gear 0.5 presses the gear button half a second into the flight; --lamps does the lights.
        if (args.ContainsKey("gear") && before < Number("gear", 0) && flown >= Number("gear", 0)) jet.GearDown = !jet.GearDown;
        if (args.ContainsKey("lamps") && before < Number("lamps", 0) && flown >= Number("lamps", 0)) jetView.LightsOn = !jetView.LightsOn;
        if (flown > 0.5)
        {
            frames++;
            busy += dt;
            slowest = Math.Max(slowest, dt);
        }
        double[] times = Numbers("after") ?? new[] { 0.4 };
        if (flown < times[taken]) return;
        GD.Print($"SHOT at {time:0.0} s, {world.Terrain.DrawnTiles} tiles, {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)} triangles, {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} draws" + (frames > 5 ? $", average {busy / frames * 1000:0.0} ms, slowest {slowest * 1000:0.0} ms" : ""));
        // Several times make several pictures: name.png, name-1.png, ...
        GetViewport().GetTexture().GetImage().SavePng(taken == 0 ? path : path.Replace(".png", $"-{taken}.png"));
        if (++taken == times.Length) GetTree().Quit();
    }
}
