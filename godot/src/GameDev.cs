using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Development options (after "--"). They skip the menus and keep the player's settings file as it is.
///   --shot file.png [--after 0.4,1.2]   fly, save pictures at these seconds, quit
///   --bench [file.csv]                  fly the same five flights as always, save their frame times, quit
///   --bench --ab                        for each flight, what every part of the picture costs, quit
///   --models file.png [--only f16,f15]  draw the jets from five sides, quit
///   --sounds folder                     save every sound as a file, quit
///   --record file.wav                   with --shot: also save what you would hear
///   --profile                           measure what each part of the picture costs, quit
///   --screen main|free|settings|pause|hangar [--tab n]   show that screen instead of flying
///   --seed, --classic, --hour, --clouds, --jet, --view cockpit, --wind, --blur, --quality, --smooth fps   set the scene
///   --base x,y,z                        start here, measured from the middle of the runway
///   --river height, --city height [--out radii], --at x,y,z, --yaw degrees, --speed   set the place
///   --press Enter@1.5,Down@2           press keys at these seconds, like a player
///   --hitches ms                       with --shot: say what the game did in frames slower than this
///   --hide clouds,post,trees,shadows,ground,runway,beams   leave these out, to find where a fault comes from
///   --stick pitch,roll,throttle, --look yaw,pitch, --gear t, --lamps t   fly it
///   --crash t, --scrape t, --hurt t   break it
///   --rain 0..1, --lightning t   weather
///   --boom t   break through the speed of sound
///   --vapor wing,cone   force the vapor on, each 0 to 1
/// </summary>
public sealed partial class Game
{
    private readonly Dictionary<string, string> options = new();
    private bool development;
    private FlightControls? scripted;
    private Vector2? scriptedLook;
    private Profiler? profiler;
    private ModelSheet? models;
    private AudioEffectRecord? recorder;
    private string modelsPath = "";
    private double flown, frames, busy, slowest;
    private int settled, taken;

    private void ReadOptions()
    {
        string[] raw = OS.GetCmdlineUserArgs();
        for (int i = 0; i < raw.Length; i++)
            if (raw[i].StartsWith("--")) options[raw[i][2..]] = i + 1 < raw.Length && !raw[i + 1].StartsWith("--") ? raw[++i] : "";
        development = options.Count > 0;
    }

    private double Number(string name, double fallback) =>
        options.TryGetValue(name, out string? v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : fallback;

    private double[]? Numbers(string name) =>
        options.TryGetValue(name, out string? v) ? v.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray() : null;

    /// <summary>True if development options took over from the normal start.</summary>
    private bool StartDevelopment()
    {
        if (!development) return false;
        settings.Stored = false;
        if (options.TryGetValue("sounds", out string? folder))
        {
            foreach (var (name, (make, loops)) in Synth.All) SoundView.Stream(make(), loops).SaveToWav($"{folder}/{name}.wav");
            Callable.From(() => GetTree().Quit()).CallDeferred();
            return true;
        }
        if (options.ContainsKey("record")) AudioServer.AddBusEffect(0, recorder = new AudioEffectRecord());
        if (options.TryGetValue("models", out string? sheet))
        {
            string[] all = JetCatalog.All.Select(j => j.Id).ToArray();
            AddChild(models = new ModelSheet(options.TryGetValue("only", out string? some) ? some.Split(";") : all));
            modelsPath = sheet;
            return true;
        }
        settings.TimeOfDay = Number("hour", settings.TimeOfDay);
        settings.Clouds = Number("clouds", settings.Clouds);
        settings.Rain = Number("rain", 0);
        settings.BlurStrength = Number("blur", settings.BlurStrength);
        settings.WindSpeed = Number("wind", settings.WindSpeed);
        settings.JetId = options.GetValueOrDefault("jet", settings.JetId);
        settings.CockpitView = options.GetValueOrDefault("view") == "cockpit";
        settings.Quality = Enum.TryParse(options.GetValueOrDefault("quality", "High"), true, out Quality q) ? q : Quality.High;
        settings.SmoothGoal = Number("smooth", 0);
        settings.ClassicWorld = options.ContainsKey("classic");
        settings.Seed = options.GetValueOrDefault("seed", "42");
        if (Numbers("stick") is { } s) scripted = new FlightControls { Pitch = s[0], Roll = s[1], ThrottleLever = s[2] };
        if (Numbers("look") is { } l) scriptedLook = new Vector2((float)l[0], (float)l[1]);
        if (options.ContainsKey("shot") || options.ContainsKey("profile") || options.ContainsKey("bench")) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        GetTree().Root.CloseRequested += () => GetTree().Quit();
        Load(ChosenWorld(), () =>
        {
            Enum.TryParse(options.GetValueOrDefault("screen", "none"), true, out Screen screen);
            if (screen is Screen.None or Screen.Pause) TakeOver();
            else ToMenu();
            if (StartDevelopmentRound()) return;
            if (screen == Screen.Pause) Pause();
            else if (screen is not (Screen.None or Screen.Main)) menus.Open(screen);
            for (int i = 0; i < Number("tab", 0); i++) menus.NextTab();
        });
        return true;
    }

    private (double X, double Y, double Z, double Yaw, bool Ground) DevelopmentPlace((double X, double Y, double Z, double Yaw, bool Ground) at)
    {
        if (options.ContainsKey("river"))
        {
            var v = Scenery.River(world.World, at.X, at.Z);
            at = (v.X, v.Y + Number("river", 60), v.Z, v.Yaw * MathUtil.Deg2Rad, false);
        }
        if (Numbers("at") is { } p) (at.X, at.Y, at.Z) = (p[0], p[1], p[2]);
        if (options.ContainsKey("city") && world.World.CitiesNear(at.X, at.Z, 30000).OrderBy(c => MathUtil.Hypot(c.X - at.X, c.Z - at.Z) - c.Radius * 3).FirstOrDefault() is { } city)
            at = (city.X, city.GroundY + Number("city", 60), city.Z + city.Radius * Number("out", 1), 0, false);
        if (Numbers("base") is { } b)
        {
            // Seen from this place, measured from the middle of the runway.
            RunwayRect a = world.World.Airfield;
            return (a.X + b[0], a.Height + b[1], a.Z + b[2], Number("yaw", 0) * MathUtil.Deg2Rad, false);
        }
        if (options.ContainsKey("runway"))
        {
            RunwayRect r = world.World.Airfield;
            at = (r.X, r.Height + jet.GearHeight, r.Z + r.HalfLength - 80, 0, true);
        }
        at.Yaw += Number("yaw", 0) * MathUtil.Deg2Rad;
        return at;
    }

    /// <summary>For pictures and measurements: the jet waits until the world around it is complete.</summary>
    private bool Frozen => options.ContainsKey("profile") || options.ContainsKey("bench") || (options.ContainsKey("shot") && settled < 12);

    private void Develop(double dt)
    {
        if (models is not null)
        {
            if (models.Save(modelsPath)) GetTree().Quit();
            return;
        }
        if (!development || phase == Phase.Loading) return;
        if (settled < 12 && flown == 0)
        {
            settled = world.Settled ? settled + 1 : 0;
            return;
        }
        if (options.ContainsKey("bench"))
        {
            Bench(dt);
            return;
        }
        if (options.ContainsKey("profile"))
        {
            Profile(dt);
            return;
        }
        foreach (string part in options.GetValueOrDefault("hide", "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "clouds") post.Cover = 0;
            else if (part == "post") post.Enabled = false;
            else if (part == "trees") world.Trees.Visible = false;
            else if (part == "skyline") world.Trees.Skyline.Visible = false;
            else if (part == "shadows") world.Trees.ShadowsVisible = false;
            else if (part == "ground") world.Terrain.Visible = false;
            else if (part == "horizon") world.Horizon.Enabled = false;
            else if (part == "runway") world.RunwayVisible = false;
            else if (part == "beams") post.Beams = 0;
        }
        DevelopRound(dt);
        double before = flown;
        flown += dt;
        bool At(string name) => options.ContainsKey(name) && before < Number(name, 0) && flown >= Number(name, 0);
        if (At("gear")) jet.GearDown = !jet.GearDown;
        if (At("lamps")) jetView.LightsOn = !jetView.LightsOn;
        if (At("crash")) Crash(world.World.WaterLevelAt(jet.Position.X, jet.Position.Z) > world.World.HeightAt(jet.Position.X, jet.Position.Z) ? CrashReason.Water : CrashReason.Ground);
        if (At("scrape")) jetView.Aura?.Scrape();
        if (At("boom")) sonic.Force = true;
        if (At("lightning")) storm.Force = true;
        if (Numbers("vapor") is { } fog && jetView.Aura is { } aura) aura.Forced = new Vector2((float)fog[0], (float)fog[1]);
        if (At("hurt")) jet.Damage.Apply(0.7);
        foreach (string p in options.GetValueOrDefault("press", "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] part = p.Split('@');
            double when = double.Parse(part[1], CultureInfo.InvariantCulture);
            Key key = Enum.Parse<Key>(part[0]);
            if (before < when && flown >= when) Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            if (before < when + 0.12 && flown >= when + 0.12) Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        }
        if (!options.TryGetValue("shot", out string? path)) return;
        Clockwork.On = options.ContainsKey("hitches");
        if (Clockwork.On) RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        if (Clockwork.On && flown > 1.5 && Clockwork.Frame(dt * 1000, Number("hitches", 45)) is { } slow) GD.Print($"HITCH {flown:0.0} s, {slow} | drawing: processor {RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewport().GetViewportRid()) + RenderingServer.GetFrameSetupTimeCpu():0.0}, graphics {RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()):0.0} ms");
        if (recorder is not null && !recorder.IsRecordingActive() && flown > 0.01) recorder.SetRecordingActive(true);
        if (flown > 0.5)
        {
            frames++;
            busy += dt;
            slowest = Math.Max(slowest, dt);
        }
        double[] times = Numbers("after") ?? new[] { 0.4 };
        if (flown < times[taken]) return;
        GD.Print($"SHOT at {time:0.0} s, {data.KmH:0} km/h, {data.G:0.0} G, {world.Terrain.DrawnTiles} tiles, {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)} triangles, {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame)} draws" + (frames > 5 ? $", average {busy / frames * 1000:0.0} ms, slowest {slowest * 1000:0.0} ms" : ""));
        // Several times make several pictures: name.png, name-1.png, ...
        GetViewport().GetTexture().GetImage().SavePng(taken == 0 ? path : path.Replace(".png", $"-{taken}.png"));
        if (options.ContainsKey("census")) lock (WorldBuilder.Asked) GD.Print($"PRINT main thread asked for {GC.GetAllocatedBytesForCurrentThread() / 1048576} MB; " + string.Join("; ", WorldBuilder.Asked.OrderByDescending(p => p.Value.Item2).Take(8).Select(p => $"{p.Key} {p.Value.Item1}x {p.Value.Item2 / 1048576} MB")));
        if (options.ContainsKey("census")) GD.Print($"PRINT sweeps so far: {GC.CollectionCount(0)} small, {GC.CollectionCount(1)} medium, {GC.CollectionCount(2)} big; {GC.GetTotalAllocatedBytes() / 1048576} MB asked for in all, {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms paused");
        if (options.ContainsKey("census")) GD.Print($"PRINT memory: C# {GC.GetTotalMemory(true) / 1048576} MB kept, {GC.GetGCMemoryInfo().TotalCommittedBytes / 1048576} MB reserved; engine {Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576:0} MB; graphics {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576:0} MB, of it textures {Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / 1048576:0} MB, meshes {Performance.GetMonitor(Performance.Monitor.RenderBufferMemUsed) / 1048576:0} MB; whole program {System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 / 1048576} MB");
        if (options.ContainsKey("census")) GD.Print($"PRINT {life.Census()}");
        if (++taken < times.Length) return;
        if (Clockwork.On) GD.Print($"PRINT slow frames: {Clockwork.Summary()}");
        if (recorder is not null) recorder.GetRecording().SaveToWav(options["record"]);
        GetTree().Quit();
    }

    private void Profile(double dt)
    {
        if (profiler is null)
        {
            profiler = new Profiler(GetViewport().GetViewportRid());
            float cover = post.Cover;
            Viewport port = GetViewport();
            float scale = port.Scaling3DScale;
            profiler.Add("clouds", on => post.Cover = on ? cover : 0);
            profiler.Add("full-screen pass", on => post.Enabled = on);
            float beams = post.Beams;
            profiler.Add("sunbeams", on => post.Beams = on ? beams : 0);
            profiler.Add("shadows of trees and buildings", on => world.Trees.ShadowsVisible = on);
            profiler.Add("glow", on => world.Air.Environment.GlowEnabled = on);
            profiler.Add("ground and water", on => world.Terrain.Visible = on);
            profiler.Add("trees and buildings", on => world.Trees.Visible = on);
            profiler.Add("skyline", on => world.Trees.Skyline.Visible = on);
            profiler.Add("jet", on => jetView.Visible = on);
            profiler.Add("instruments on screen", on => hud.Visible = on);
            profiler.Add("anything but the sky", on =>
            {
                post.Cover = on ? cover : 0;
                post.Enabled = world.Terrain.Visible = world.Trees.Visible = jetView.Visible = world.Air.Environment.GlowEnabled = on;
            });
            profiler.Add("sun shadow map", on => world.Air.Sun.ShadowEnabled = on);
            profiler.Add("a third of the pixels", on => port.Scaling3DScale = on ? scale : scale * 0.8165f);
        }
        if (profiler.Step(dt)) GetTree().Quit();
    }
}
