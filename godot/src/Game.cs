using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public enum Phase { Loading, Menu, Hangar, Flying, Paused }

/// <summary>
/// The game itself: builds worlds, runs the flight, and switches between flying, menus and hangar.
/// Development options are in GameDev.cs.
/// </summary>
public sealed partial class Game : Node3D
{
    private Settings settings = null!;
    private Controls controls = null!;
    private readonly FlightCamera view = new();
    private readonly FlightData data = new();
    private readonly ImpactTracker impacts = new();
    private readonly GTolerance pilot = new();
    private readonly Vec3[] points = new Vec3[Aircraft.PointCount];
    private Menus menus = null!;
    private FlightHud hud = null!;
    private HangarView? hangar;
    private Pace pace = null!;

    // The world and what flies in it; replaced as a whole when another world is chosen.
    private Node3D? scene;
    private WorldView world = null!;
    private PostView post = null!;
    private Weather weather = null!;
    private Aircraft jet = null!;
    private JetView jetView = null!;
    private CockpitView cockpit = null!;
    private GroundHandling wheels = null!;
    private LowFlightView stirred = null!;
    private SonicView sonic = null!;
    private JetShadow shadow = null!;
    private LifeView life = null!;
    private StormView storm = null!;
    private BaseView airbase = null!;
    private CrashView crash = null!, wrecks = null!;
    private SoundView sound = null!;
    /// <summary>Black for a moment when the scene changes, so that nothing jumps.</summary>
    private ColorRect curtain = null!;
    private double curtainLeft = 0.6;
    private TakeoffCoach coach = null!;
    /// <summary>How far the pilot sees through the cockpit, 0 to 1.</summary>
    private float helmet;
    private double scraping;
    private Vector3 wreckAt, wreckCourse;
    private WorldSpec shownWorld;

    private Phase phase = Phase.Loading;
    private Action? whenReady;
    private int waited, mostPending;
    private double time, respawn, orbitHeight;
    private FlightControls stick;

    public override void _Ready()
    {
        // Building worlds and sounds keeps every thread busy; messages from friends must get through all the same.
        System.Threading.ThreadPool.GetMinThreads(out int workers, out int ports);
        System.Threading.ThreadPool.SetMinThreads(Math.Max(workers, System.Environment.ProcessorCount + 8), Math.Max(ports, 8));
        ReadOptions();
        settings = Settings.Load();
        pace = new Pace(GetViewport());
        controls = new Controls(settings);
        AddChild(controls);
        AddChild(sound = new SoundView());
        AddChild(view.Camera);
        var layer = new CanvasLayer();
        AddChild(layer);
        hud = new FlightHud(data, view.Camera, controls, settings) { Visible = false };
        layer.AddChild(hud);
        menus = new Menus(settings, controls)
        {
            Fly = StartFlight, Resume = Resume, Restart = StartOver, Leave = ToMenu, Quit = () => GetTree().Quit(),
            Race = StartRace, Again = StartOver, Standings = Standings, Doing = () => loadingText, Net = online, OpenRoom = HostRoom, Join = JoinRoom, LeaveRoom = () => LeaveRoom(), BackToRoom = () => net?.Back(),
            Changed = ApplySettings, ShowJet = (id, look) => hangar?.Show(id, look), Opened = ScreenOpened, Progress = () => mostPending == 0 ? 0 : 1 - world.Pending / (float)mostPending,
        };
        layer.AddChild(menus);
        curtain = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
        curtain.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(curtain);
        view.View = settings.CockpitView ? View.Cockpit : View.Chase;
        if (StartDevelopment()) return;
        Load(ChosenWorld(), ToMenu);
    }

    // ------------------------------------------------------------------ worlds

    private WorldSpec ChosenWorld()
    {
        if (settings.ClassicWorld) return WorldSpec.Classic;
        if (settings.Seed.Trim().Length == 0) settings.Seed = GD.Randi().ToString();
        return WorldSpec.Seeded(Rng.SeedFromText(settings.Seed));
    }

    /// <summary>Shows the loading screen, builds the world, then calls `ready`.</summary>
    private void Load(WorldSpec spec, Action ready)
    {
        phase = Phase.Loading;
        whenReady = () =>
        {
            Build(spec);
            whenReady = ready;
        };
        waited = 0;
        controls.Flying = false;
        hud.Visible = false;
        menus.Open(Screen.Loading);
    }

    private void Build(WorldSpec spec)
    {
        if (scene is not null)
        {
            RemoveChild(scene);
            post.Release();
            scene.QueueFree();
        }
        shownWorld = spec;
        scene = new Node3D { Name = "Scene" };
        AddChild(scene);
        world = new WorldView(spec);
        scene.AddChild(world);
        post = new PostView(world.Air, view.Camera);
        scene.AddChild(post);
        weather = new Weather(world.World, Winds);
        wheels = new GroundHandling(world.World.Airfield);
        scene.AddChild(stirred = new LowFlightView(world));
        scene.AddChild(sonic = new SonicView(world.Air));
        scene.AddChild(life = new LifeView(world));
        scene.AddChild(airbase = new BaseView(world));
        scene.AddChild(storm = new StormView(world, post, view.Camera) { Thunder = (loud, pitch) => sound.Play("thunder", loud, pitch) });
        scene.AddChild(crash = new CrashView(world.Air, world.Ground.GetSurfaceHeight));
        scene.AddChild(wrecks = new CrashView(world.Air, world.Ground.GetSurfaceHeight));
        cockpit = new CockpitView(world.Air, data) { Visible = false };
        scene.AddChild(cockpit);
        jet = null!;
        MakeJet();
        ApplySettings();
        orbitHeight = FlyoverHeight();
        waited = mostPending = 0;
        SpawnPoint s = world.World.AirSpawn;
        view.Camera.Position = new Vector3((float)s.X, (float)orbitHeight, (float)s.Z);
    }

    /// <summary>The chosen jet in its chosen paint.</summary>
    private void MakeJet()
    {
        JetDefinition def = JetCatalog.Get(MyJet);
        if (jet is not null)
        {
            scene!.RemoveChild(jetView);
            jetView.QueueFree();
            scene.RemoveChild(shadow);
            shadow.QueueFree();
        }
        jet = new Aircraft(def);
        coach = new TakeoffCoach(jet);
        jetView = new JetView(def, settings.Looks.GetValueOrDefault(def.Id) ?? JetLook.Factory, world.Air);
        scene!.AddChild(jetView);
        scene.AddChild(shadow = new JetShadow(def.Id, world.Air, world.Ground.GetSurfaceHeight));
        view.JetLength = jetView.Model.Size.Z;
        hud.JetId = def.Id;
        sound.SetJet(def);
    }

    private void ApplySettings()
    {
        sound.SetVolumes(settings.MasterVolume, settings.EngineVolume, settings.EffectsVolume, settings.WarningsVolume);
        if (scene is null) return;
        world.Air.SetTime(Hour, 1, MathUtil.Smoothstep(0, 0.6, Rainfall));
        // Rain needs clouds to fall from.
        post.Cover = (float)Math.Max(Cloudiness, Rainfall > 0 ? 0.70 + Rainfall * 0.22 : 0);
        storm.Amount = (float)Rainfall;
        cockpit.Rain = (float)Rainfall;
        world.SetWet((float)MathUtil.Smoothstep(0, 0.5, Rainfall));
        post.MotionBlur = (float)settings.BlurStrength;
        post.Lens = settings.LensFlare ? 1 : 0;
        post.Beams = settings.Sunbeams && settings.Quality != Quality.Low ? 1 : 0;
        weather.Settings = Winds;
        data.RadarRange = settings.RadarRange;
        (Color fabric, Color leather) = settings.Gloves switch
        {
            GloveColor.Sand => (new Color(0.30f, 0.225f, 0.13f), new Color(0.13f, 0.085f, 0.045f)),
            GloveColor.Black => (new Color(0.022f, 0.022f, 0.024f), new Color(0.034f, 0.033f, 0.033f)),
            GloveColor.Navy => (new Color(0.028f, 0.045f, 0.095f), new Color(0.040f, 0.040f, 0.044f)),
            GloveColor.Orange => (new Color(0.52f, 0.13f, 0.016f), new Color(0.045f, 0.041f, 0.038f)),
            _ => (new Color(0.092f, 0.108f, 0.066f), new Color(0.052f, 0.047f, 0.041f)),
        };
        cockpit.SetGloves(fabric, leather);
        if (jet.Definition.Id != JetCatalog.Get(MyJet).Id) MakeJet();
        ApplyQuality();
        if (development) return;
        var mode = settings.Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed;
        if (DisplayServer.WindowGetMode() != mode) DisplayServer.WindowSetMode(mode);
    }

    private void ApplyQuality()
    {
        Viewport port = GetViewport();
        (float pixels, int cloudRows, int cloudSteps, int shadow, double detail, double trees) = settings.Quality switch
        {
            Quality.Low => (0.67f, 180, 16, 1024, 0.7, 2600),
            Quality.High => (1f, 400, 32, 4096, 1.3, 5200),
            _ => (0.85f, 288, 24, 2048, 0.85, 3800),
        };
        pace.Full = pixels;
        pace.Goal = settings.SmoothGoal;
        pace.Reset();
        port.AnisotropicFilteringLevel = settings.Quality switch { Quality.Low => Viewport.AnisotropicFiltering.Disabled, Quality.High => Viewport.AnisotropicFiltering.Anisotropy4X, _ => Viewport.AnisotropicFiltering.Anisotropy2X };
        RenderingServer.DirectionalSoftShadowFilterSetQuality(settings.Quality == Quality.High ? RenderingServer.ShadowQuality.SoftLow : RenderingServer.ShadowQuality.SoftVeryLow);
        // The final pass smooths edges itself, at a tenth of the price.
        port.Msaa3D = Viewport.Msaa.Disabled;
        post.CloudDetail = (cloudRows, cloudSteps);
        RenderingServer.DirectionalShadowAtlasSetSize(shadow, true);
        world.Terrain.Detail = detail;
        world.Trees.ViewDistance = trees;
    }

    // ------------------------------------------------------------------ screens

    private void ScreenOpened(Screen s)
    {
        bool inside = s == Screen.Hangar;
        online.Search(s == Screen.Online);
        if (inside && hangar is null)
        {
            hangar = new HangarView();
            menus.GetParent().AddChild(hangar);
            menus.GetParent().MoveChild(hangar, 0);
        }
        if (inside == (phase == Phase.Hangar)) return;
        // Only one of the two worlds is drawn at a time.
        if (hangar is not null) hangar.Visible = inside;
        GetViewport().Disable3D = inside;
        if (inside) phase = Phase.Hangar;
        else if (phase == Phase.Hangar)
        {
            phase = Phase.Menu;
            MakeJet();
            ApplySettings();
            net?.SendProfile(Hello);
        }
    }

    private void ToMenu()
    {
        controls.Flying = false;
        controls.Clear();
        Input.MouseMode = Input.MouseModeEnum.Visible;
        hud.Visible = false;
        respawn = 0;
        phase = Phase.Menu;
        autopilot = null;
        if (!roundOn && (mode != GameMode.Free || course is not null))
        {
            ClearRound();
            (mode, rules) = (GameMode.Free, null);
        }
        ApplySettings();
        cockpit.Visible = false;
        jetView.Visible = jetView.ShowBody = true;
        jetView.OpenCockpit(null);
        jetView.ResetTrails();
        world.Air.Sun.DirectionalShadowMaxDistance = 160;
        post.Blackout = post.Redout = 0;
        menus.Close();
        menus.Open(Screen.Main);
        post.Cut();
        curtainLeft = 0.6;
    }

    private void StartFlight()
    {
        WorldSpec spec = ChosenWorld();
        settings.Save();
        ClearRound();
        (mode, rules) = (GameMode.Free, null);
        if (scene is null || spec != shownWorld)
        {
            Load(spec, TakeOver);
            return;
        }
        TakeOver();
    }

    /// <summary>Hands the jet to the player.</summary>
    private void TakeOver()
    {
        // Tidies up while the screen is dark, and asks for no big sweep during the flight.
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        ApplySettings();
        view.View = rules?.View switch { ForcedView.Cockpit => View.Cockpit, ForcedView.Outside => View.Chase, _ => settings.CockpitView ? View.Cockpit : View.Chase };
        view.Camera.HOffset = 0;
        countdown = mode == GameMode.Free ? 0 : go is > 0 ? go.Value : StartCountdown;
        if (mode == GameMode.Race) ResetRace();
        Spawn();
        Resume();
        curtainLeft = 0.6;
    }

    /// <summary>The same flight or race once more.</summary>
    private void StartOver()
    {
        if (mode == GameMode.Race && net is null)
        {
            countdown = StartCountdown;
            ResetRace();
        }
        Spawn();
        Resume();
    }

    private void Resume()
    {
        menus.Close();
        if (!roundOver) autopilot = null;
        controls.Clear();
        controls.Flying = true;
        hud.Visible = true;
        Input.MouseMode = development ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
        phase = Phase.Flying;
    }

    private void Pause()
    {
        // Friends do not stand still: online the flight goes on.
        if (net is null) phase = Phase.Paused;
        else TakeStick();
        controls.Flying = false;
        hud.Visible = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        menus.Open(Screen.Pause);
    }

    // ------------------------------------------------------------------ flying

    private void Spawn()
    {
        var (x, y, z, yaw, ground) = StartPlace();
        jet.Reset(new Vec3(x, y, z), new Quat().SetFromEulerYXZ(0, yaw, 0), ground ? 0 : Number("speed", StartSpeed), ground ? 0 : 0.6, ground);
        wheels.Reset(ground, yaw);
        coach.Start(ground);
        helmet = 0;
        impacts.Reset();
        pilot.Reset();
        respawn = 0;
        outside = 0;
        weapons?.Refill();
        if (mode == GameMode.Dogfight) shieldLeft = DogfightRules.ShieldSeconds;
        stick = default;
        cockpit.Settle(ground);
        jetView.Visible = true;
        jetView.ResetTrails();
        stirred.Clear();
        sonic.Clear(jet.Flight.Telemetry.Speed / Air.At(y).SoundSpeed);
        jetView.Refresh(jet, 1, view.Camera.Position, 0);
        view.Snap(jetView.Model.Root.GlobalTransform);
        post.Cut();
    }

    /// <summary>Fast enough for this jet to turn hard right away.</summary>
    private double StartSpeed => jet.Definition.Flight.Real is { } real ? Math.Clamp(real.CornerSpeed(jet.Definition.Flight.MaxG) * 1.05, 120, 220) : SpawnConfig.Speed;

    private (double X, double Y, double Z, double Yaw, bool Ground) StartPlace()
    {
        IWorld w = world.World;
        if (Racing)
        {
            var (at, heading) = countdown > 0 ? (course!.Grid(mySlot, raceSpeed, countdown).At, course.Heading) : course!.Before(race!.GateIndex, world.Ground);
            return (at.X, at.Y, at.Z, heading, false);
        }
        if (weapons is not null)
        {
            var (at, turn, _) = FightPlace(countdown);
            return (at.X, at.Y, at.Z, turn.ToEulerYXZ().Y, false);
        }
        // Friends start side by side.
        int slot = roundOn ? mySlot : 0;
        if (settings.StartOnRunway && !development)
        {
            RunwayRect r = w.Airfield;
            return (r.X + (roundOn ? (slot % 2 * 2 - 1) * 11 : 0), r.Height + jet.GearHeight, r.Z + r.HalfLength - 80 - slot / 2 * 45, 0, true);
        }
        SpawnPoint s = w.AirSpawn;
        s = s with { X = s.X + Math.Cos(s.Heading) * slot * 45, Z = s.Z - Math.Sin(s.Heading) * slot * 45 };
        return DevelopmentPlace((s.X, world.Ground.GetSurfaceHeight(s.X, s.Z) + SpawnConfig.HeightAboveGround, s.Z, s.Heading, false));
    }

    public override void _PhysicsProcess(double dt)
    {
        if (phase != Phase.Flying || Frozen) return;
        TellPose(dt);
        if (Racing && countdown <= 0) raceTime += dt;
        MoveOthers(dt);
        if (countdown > 0)
        {
            weather.Tick(dt);
            CountDown(dt);
            return;
        }
        StepFight(dt);
        if (respawn > 0)
        {
            respawn -= dt;
            if (respawn <= 0) Spawn();
            return;
        }
        weather.Tick(dt);
        impacts.Tick(dt);
        weather.Apply(jet.Flight, world.Collision.AltitudeAboveGround(jet.Position));
        stick = scripted ?? (autopilot is not { } ai ? controls.Read() : wheels.Grounded ? default : Steer(ai, jet, race is { Finished: true } || selfFlown ? race : null, dt));
        if (pilot.Unconscious) stick = default;
        long started = Clockwork.Start();
        if (!HandsOff) jet.Airbrake = controls.Held(GameAction.Airbrake);
        jet.FixedUpdate(dt, stick);
        GroundEvent ground = wheels.Update(jet, dt);
        if (ground == GroundEvent.Touchdown) sound.Play("tires", 0.6f);
        if (ground == GroundEvent.Touchdown) stirred.Touchdown(ToGodot(jet.Position) + new Vector3(0, (float)(0.2 - jet.GearHeight), 0));
        if (ground == GroundEvent.HardLanding)
        {
            Crash(CrashReason.HardLanding);
            return;
        }
        jet.WorldPoints(points);
        Clockwork.Stop("physics", started);
        if (Racing) CountMyGates(dt);
        if (airbase.Hits(points) || jet.Position.Y < world.World.Config.WaterLevel + 45 && life.Hits(ToGodot(jet.Position)))
        {
            Crash(CrashReason.Building);
            return;
        }
        Impact hit = impacts.Apply(world.Collision.Check(points), jet);
        if (hit.Kind == ImpactKind.Crash || hit.Destroyed) Crash(hit.Reason);
        else if (hit.Kind == ImpactKind.Damage)
        {
            view.Impulse = 0.8;
            sound.Play("hit", hit.Tree ? 0.9f : 0.6f);
            if (!hit.Tree) scraping = 0.5;
            hud.Say(hit.Tree ? "Hit a tree" : "Scraped the ground", 1.5);
            if (hit.Tree) crash.Rip(jetView.Model.Root.GlobalPosition);
            else jetView.Aura?.Scrape();
        }
    }

    private void Crash(CrashReason reason)
    {
        if (development) GD.Print($"Crash: {reason}");
        respawn = ImpactTracker.RespawnDelay;
        pilot.Reset();
        Vec3 p = jet.Position, v = jet.Flight.State.Velocity;
        wreckAt = new Vector3((float)p.X, Math.Max((float)p.Y, (float)world.Ground.GetSurfaceHeight(p.X, p.Z)), (float)p.Z);
        wreckCourse = ToGodot(v);
        sound.Play(reason == CrashReason.Water ? "splash" : "explosion");
        crash.Explode(wreckAt, wreckCourse, reason == CrashReason.Water, jet.Definition.Paint, p.Y > world.Ground.GetSurfaceHeight(p.X, p.Z) + 25);
        TellLoss();
        post.Cut();
        jetView.Visible = false;
        view.Impulse = 1.5;
    }

    private static Vector3 ToGodot(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    public override void _Process(double dt)
    {
        Listen();
        curtainLeft = Math.Max(0, curtainLeft - Math.Min(dt, 0.05));
        curtain.Color = new Color(0, 0, 0, phase == Phase.Loading ? 0 : (float)Math.Min(1, curtainLeft / 0.45));
        curtain.Visible = curtainLeft > 0;
        if (controls.Pressed(GameAction.Fullscreen) && phase == Phase.Flying)
        {
            settings.Fullscreen = !settings.Fullscreen;
            ApplySettings();
        }
        switch (phase)
        {
            case Phase.Loading when whenReady is null && scene is null:
                break;
            case Phase.Loading:
                Loading(dt);
                break;
            case Phase.Menu:
                time += dt;
                Flyover(dt);
                break;
            case Phase.Flying:
                time += dt;
                FlyBench();
                if (menus.Current == Screen.None) Buttons();
                long started = Clockwork.Start();
                Show(dt);
                Clockwork.Stop("everything per frame", started);
                pace.Refresh(dt);
                break;
            case Phase.Paused:
                post.Refresh(ToGodot(weather.Wind), 0);
                break;
        }
        sound.Refresh(phase == Phase.Flying && respawn <= 0 ? Heard(dt) : null, dt);
        Develop(dt);
    }

    /// <summary>The words for the takeoff coach's hints.</summary>
    private string Guide(double agl, double dt)
    {
        string Key(GameAction a) => controls.PadConnected && Controls.HasButton(a) ? controls.ButtonLabel(a) : controls.KeyLabel(a);
        return coach.Next(wheels.Grounded, agl, dt) switch
        {
            TakeoffHint.FullThrust => $"Hold {Key(GameAction.ThrottleUp)} for full thrust",
            TakeoffHint.StayStraight => $"Stay straight. Lift the nose at {Math.Round(coach.LiftSpeed * 0.36) * 10:0} km/h",
            TakeoffHint.LiftNose => $"Now hold {Key(GameAction.NoseUp)} to lift the nose",
            TakeoffHint.WheelsUp => $"You are flying! Wheels up: {Key(GameAction.Gear)}",
            _ => "",
        };
    }
    private Hearing Heard(double dt)
    {
        FlightTelemetry t = jet.Flight.Telemetry;
        scraping = Math.Max(0, scraping - dt);
        return new Hearing(jet.Flight.State.Throttle, t.Afterburner, t.Speed, t.Mach, Air.At(jet.Position.Y).Density, t.GLoad, t.Aoa, jet.AirbrakeDeploy, view.View == View.Cockpit, wheels.Grounded, data.Stall, data.PullUp, scraping > 0, jet.Position.Y < 2100 ? Rainfall : 0,
            weapons is { Gun.Overheated: false } && !HandsOff && respawn <= 0 && controls.Held(GameAction.Gun), roundOver ? 0 : weapons?.Seeker.Progress ?? 0, !roundOver && weapons?.Seeker.Locked == true, !roundOver && weapons?.Incoming is not null);
    }

    private void Loading(double dt)
    {
        // One frame first, so the loading screen itself is seen.
        if (++waited < 3) return;
        if (waited == 3)
        {
            Action build = whenReady!;
            whenReady = null;
            build();
            waited = 3;
            return;
        }
        world.Refresh(view.Camera.GlobalPosition, weather.Settings.WindSpeed, weather.Settings.WindDirection, dt);
        mostPending = Math.Max(mostPending, world.Pending);
        if (waited <= 8 || !Prepared() || phase != Phase.Loading || !world.Settled && go is null) return;
        Action ready = whenReady!;
        whenReady = null;
        ready();
    }

    private void Buttons()
    {
        if (controls.Pressed(GameAction.Camera) && rules is not { View: not ForcedView.Any }) view.View = view.View == View.Chase ? View.Cockpit : View.Chase;
        if (controls.Pressed(GameAction.Gear) && !wheels.Grounded)
        {
            jet.GearDown = !jet.GearDown;
            sound.Play("gear", 0.5f, jet.GearDown ? 1 : 1.07f);
        }
        if (controls.Pressed(GameAction.Lights))
        {
            jetView.LightsOn = !jetView.LightsOn;
            sound.Play("click", 0.6f);
        }
        if (controls.Pressed(GameAction.Respawn) && mode != GameMode.Dogfight && countdown <= 0) Spawn();
        if (controls.Pressed(GameAction.Help)) hud.ShowHelp = !hud.ShowHelp;
        if (controls.Pressed(GameAction.RadarZoom))
        {
            data.RadarRange = settings.RadarRange = FlightHud.NextRange(settings.RadarRange);
            cockpit.PressRadar();
            sound.Play("click", 0.5f, 1.2f);
        }
        if (controls.Pressed(GameAction.Pause)) Pause();
    }

    /// <summary>Draws the flight: jet, camera, cockpit, instruments, air.</summary>
    private void Show(double dt)
    {
        FlightTelemetry t = jet.Flight.Telemetry;
        double agl = world.Collision.AltitudeAboveGround(jet.Position);
        long began0 = Clockwork.Start();
        jetView.Refresh(jet, Engine.GetPhysicsInterpolationFraction(), view.Camera.GlobalPosition, dt);
        Clockwork.Stop("jet", began0);
        CanopyShape canopy = JetDesign.Get(jet.Definition.Id).Canopy;
        var eye = new Vector3(0, (float)(canopy.Y + canopy.H * 0.62), (float)JetDesign.Get(jet.Definition.Id).Z(canopy.Peak));
        view.Refresh(jetView.Model.Root.GlobalTransform, eye, t, scriptedLook ?? controls.Look, agl, world.Ground.GetSurfaceHeight, time, dt);
        if (respawn > 0) view.Watch(wreckAt, wreckCourse, ImpactTracker.RespawnDelay - respawn, world.Ground.GetSurfaceHeight, dt);
        crash.Refresh(dt);
        bool inside = view.View == View.Cockpit && respawn <= 0, pullUp = respawn <= 0 && !wheels.Grounded && world.Collision.TerrainAhead(jet.Position, jet.Flight.State.Velocity, 2.5);
        // In the air, looking away from the instruments, the helmet shows what is outside: through the walls,
        // the seat and the jet itself, from cameras all around it. On the ground it stays off.
        Vector2 look = scriptedLook ?? controls.Look;
        bool flying = inside && !wheels.Grounded && agl > jet.GearHeight + 4;
        float away = flying ? (float)Math.Max(MathUtil.Smoothstep(0.75, 1.10, Math.Abs(look.X)), MathUtil.Smoothstep(0.80, 1.05, Math.Abs(look.Y))) : 0;
        helmet = Mathf.MoveToward(helmet, away, (float)dt * 3.5f);
        jetView.SetHelmet(inside ? helmet : 0);
        post.Helmet = inside ? helmet : 0;
        // From the cockpit you see your own wings only over the shoulder.
        jetView.ShowBody = !inside || Math.Abs(view.Head.Basis.GetEuler().Y) > 0.6f;
        jetView.OpenCockpit(inside ? eye : null);
        cockpit.Visible = inside;
        world.Air.Sun.DirectionalShadowMaxDistance = inside ? 2.5f : 160;
        data.Read(jet, agl, pullUp, wheels.Grounded, jetView.LightsOn, dt);
        Contacts();
        ShowOthers(dt);
        hud.Nose = jetView.Model.Root.GlobalTransform * new Vector3(0, 0, -1200);
        if (inside)
        {
            long began1 = Clockwork.Start();
            cockpit.Helmet = helmet;
            cockpit.WantGear = jet.GearDown;
            cockpit.Refresh(stick, controls.Held(GameAction.Gun), controls.Held(GameAction.Missile), view.Head, view.Cabin, jetView.Model.SunShare, dt);
            cockpit.BlowDrops(t.Speed, dt);
            Clockwork.Stop("cockpit", began1);
        }
        stirred.Refresh(respawn > 0 ? null : jet.Position, data.Heading, agl, t.Speed, t.Mach, wheels.Grounded, dt);
        Transform3D pose = jetView.Model.Root.GlobalTransform;
        if (respawn <= 0 && sonic.Refresh(t, pose, jetView.Model.Size.Z, jetView.Model.SunShare, dt)) Boom(pose, agl);
        sonic.Visible = !inside;
        JetDesign shape = JetDesign.Get(jet.Definition.Id);
        shadow.Refresh(respawn > 0 ? null : pose, (float)(shape.Length / 2 - shape.Center), agl, jetView.Model.SunShare);
        post.Heat(jetView.Exhaust, pose * new Vector3(0, 0, jetView.Model.Size.Z * 0.5f + 11), 1.7f, inside || respawn > 0 ? 0 : jetView.Heat);
        hud.InCockpit = view.View == View.Cockpit;
        hud.RespawnIn = respawn;
        hud.Guide = respawn > 0 || countdown > 0 || HandsOff ? "" : Guide(agl, dt);
        pilot.Update(respawn > 0 ? 1 : t.GLoad, dt);
        post.Blackout = (float)pilot.Blackout;
        post.Redout = (float)pilot.Redout;
        view.Camera.Far = (float)world.Terrain.ViewDistance * 1.15f;
        view.Camera.Near = inside ? 0.4f : 1;
        post.SharpDistance = inside ? 14 : 20 + jetView.Model.Size.Z * 1.3f;
        world.Refresh(view.Camera.GlobalPosition, weather.Settings.WindSpeed, weather.Settings.WindDirection, dt);
        long began = Clockwork.Start();
        life.Refresh(view.Camera.GlobalPosition, respawn > 0 ? null : pose.Origin, dt);
        Clockwork.Stop("life", began);
        airbase.Refresh(ToGodot(weather.Wind), dt);
        float dim = Math.Max(world.Air.Night, (float)MathUtil.Smoothstep(1.2, 0.3, world.Air.SunLight.X + world.Air.SkyLight.X));
        world.Air.SetLandingLight(pose * new Vector3(0, -1.1f, -(float)shape.Center * 0.45f), (pose.Basis * new Vector3(0, -0.10f, -1)).Normalized(), respawn <= 0 && jetView.LightsOn && jet.GearDeploy > 0.6 ? dim * 8f : 0);
        storm.Refresh(view.Camera, respawn > 0 ? Vector3.Zero : ToGodot(jet.Flight.State.Velocity), dt);
        post.Refresh(ToGodot(weather.Wind), dt);
    }

    /// <summary>Faster than sound: the air lets go with a bang.</summary>
    private void Boom(Transform3D pose, double agl)
    {
        view.Impulse = Math.Max(view.Impulse, 0.75);
        post.Pulse(pose.Origin);
        jetView.Aura?.Burst();
        // In the cockpit you only feel it; the bang itself stays outside.
        sound.Play("boom", view.View == View.Cockpit ? 0.4f : 0.95f);
        hud.Say("MACH 1", 1.8);
        if (agl < 260) stirred.Boom(pose.Origin);
    }

    public override void _ExitTree() => online.Dispose();

    private void Contacts()
    {
        data.Contacts.Clear();
        RunwayRect r = world.World.Airfield;
        data.Contacts.Add(new Contact(ContactKind.Airfield, new Vec3(r.X, r.Height, r.Z), "BASE"));
        FightContacts();
    }

    // ------------------------------------------------------------------ behind the main menu

    private const double FlyoverRadius = 1100, FlyoverSpeed = 118;
    private float flyoverShift = -5.2f;

    /// <summary>One height at which a circle around the start clears every hill.</summary>
    private double FlyoverHeight()
    {
        SpawnPoint s = world.World.AirSpawn;
        double top = 0;
        for (int i = 0; i < 64; i++)
        {
            double a = i / 64.0 * Math.PI * 2;
            foreach (double r in new[] { 0.94, 1, 1.06 }) 
            {
                double x = s.X + Math.Sin(a) * FlyoverRadius * r, z = s.Z + Math.Cos(a) * FlyoverRadius * r;
                top = Math.Max(top, Math.Max(world.Ground.GetSurfaceHeight(x, z), world.Props.ObstacleTop(x, z, 25)));
            }
        }
        return top + 60;
    }

    /// <summary>The player's jet flies a wide circle while a slow camera moves around it.</summary>
    private void Flyover(double dt)
    {
        SpawnPoint s = world.World.AirSpawn;
        double a = time * FlyoverSpeed / FlyoverRadius, bob = Math.Sin(time * 0.31) * 8;
        var at = new Vec3(s.X + Math.Sin(a) * FlyoverRadius, orbitHeight + bob, s.Z + Math.Cos(a) * FlyoverRadius);
        // Flying counterclockwise seen from above: the nose is a quarter turn ahead.
        jet.Reset(at, new Quat().SetFromEulerYXZ(0.05, a - Math.PI / 2, 0.62 + Math.Sin(time * 0.5) * 0.05), FlyoverSpeed, 0.7);
        jetView.Refresh(jet, 1, view.Camera.GlobalPosition, dt);
        jetView.ShowBody = true;
        double turn = 0.9 + Math.Sin(time * 0.055) * 1.5, lift = 0.16 + Math.Sin(time * 0.043 + 1) * 0.12;
        Transform3D pose = jetView.Model.Root.GlobalTransform;
        var level = new Basis(Vector3.Up, (float)(a - Math.PI / 2));
        Vector3 offset = level * new Vector3((float)(Math.Sin(turn) * Math.Cos(lift)), (float)Math.Sin(lift), (float)(Math.Cos(turn) * Math.Cos(lift))) * (10 + jetView.Model.Size.Z * 0.88f);
        view.Camera.Fov = 42;
        // Keeps the jet in the free part of the picture, beside the menu.
        float aside = menus.Current is Screen.Settings or Screen.FreeFlight ? 0.31f : 0.20f;
        flyoverShift = Mathf.Lerp(flyoverShift, -aside * offset.Length(), (float)MathUtil.DampFactor(4, dt));
        view.Camera.HOffset = flyoverShift;
        view.Camera.LookAtFromPosition(pose.Origin + offset, pose.Origin + Vector3.Up * 0.6f, Vector3.Up);
        weather.Tick(dt);
        post.SharpDistance = 60;
        world.Refresh(view.Camera.GlobalPosition, weather.Settings.WindSpeed, weather.Settings.WindDirection, dt);
        life.Refresh(view.Camera.GlobalPosition, null, dt);
        storm.Refresh(view.Camera, Vector3.Zero, dt);
        airbase.Refresh(ToGodot(weather.Wind), dt);
        post.Refresh(ToGodot(weather.Wind), dt);
    }
}
