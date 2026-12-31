using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

// "--bench": the same five flights every time, with their frame times written to a file.
public sealed partial class Game
{
    private const double BenchSeconds = 4, BenchSpeed = 150;

    private readonly record struct BenchFlight(string Name, Vec3 From, double Yaw, View View);

    private List<BenchFlight>? flights;
    private readonly List<double> times = new();
    private int flightAt = -1, benchSettled;
    private readonly List<double> graphics = new();
    private double benchTime, drawnCpu, drawnGpu, draws, triangles, scales;

    private List<BenchFlight> Flights()
    {
        IWorld w = world.World;
        double Ground(double x, double z) => world.Ground.GetSurfaceHeight(x, z);
        SpawnPoint s = w.AirSpawn;
        CitySite city = w.CitiesNear(s.X, s.Z, 12000).OrderByDescending(c => c.Radius).First();
        var river = Scenery.River(w, s.X, s.Z);
        // The most closed forest along a straight flight north.
        (double X, double Z, double Cover) woods = (s.X, s.Z, -1);
        for (int j = -14; j <= 14; j++)
        {
            for (int i = -14; i <= 14; i++)
            {
                double x = s.X + i * 350, z = s.Z + j * 350, cover = 0;
                for (int k = 0; k < 12; k++) cover += world.Props.Placement.WoodsAt(x, z - k * 130, Ground(x, z - k * 130), 0) / 12;
                if (cover > woods.Cover && city.Radius + 1500 < MathUtil.Hypot(x - city.X, z - city.Z)) woods = (x, z, cover);
            }
        }
        double top = Enumerable.Range(0, 20).Max(k => Ground(woods.X, woods.Z - k * 60));
        var downtown = new Vec3(city.X, city.GroundY + 330, city.Z + city.Radius * 0.75);
        return new List<BenchFlight>
        {
            new("city", downtown, 0, View.Chase),
            new("city, cockpit", downtown, 0, View.Cockpit),
            new("forest", new Vec3(woods.X, top + 85, woods.Z), 0, View.Chase),
            new("valley", new Vec3(river.X, river.Y + 110, river.Z), river.Yaw * MathUtil.Deg2Rad, View.Chase),
            new("sea", new Vec3(-2400, 60, -3000), 60 * MathUtil.Deg2Rad, View.Chase),
            new("base", new Vec3(w.Airfield.X, w.Airfield.Height + 12, w.Airfield.Z + 820), 0, View.Chase),
        };
    }

    /// <summary>Puts the jet where it should be at this moment of the test flight.</summary>
    private void FlyBench()
    {
        if (!options.ContainsKey("bench")) return;
        flights ??= Flights();
        if (flightAt < 0) NextFlight();
        BenchFlight f = flights[Math.Min(flightAt, flights.Count - 1)];
        double far = benchTime * BenchSpeed;
        jet.Reset(new Vec3(f.From.X - Math.Sin(f.Yaw) * far, f.From.Y, f.From.Z - Math.Cos(f.Yaw) * far), new Quat().SetFromEulerYXZ(0.02, f.Yaw, 0), BenchSpeed, 0.8);
    }

    private void NextFlight()
    {
        flightAt++;
        while (options.TryGetValue("flights", out string? only) && flightAt < flights!.Count && !only.Split(";").Contains(flights[flightAt].Name)) flightAt++;
        benchTime = benchSettled = 0;
        times.Clear();
        graphics.Clear();
        drawnCpu = drawnGpu = draws = triangles = scales = 0;
        if (flightAt >= flights!.Count) return;
        view.View = flights[flightAt].View;
        post.Cut();
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
    }

    private void Bench(double dt)
    {
        if (flights is null) return;
        if (benchSettled < 15)
        {
            benchSettled = world.Settled ? benchSettled + 1 : 0;
            if (benchSettled < 15) view.Snap(jetView.Model.Root.GlobalTransform);
            return;
        }
        if (options.ContainsKey("ab"))
        {
            Compare(dt * 1000);
            return;
        }
        benchTime += Math.Min(dt, 0.1);
        times.Add(dt * 1000);
        Rid port = GetViewport().GetViewportRid();
        drawnCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(port) + RenderingServer.GetFrameSetupTimeCpu();
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(port);
        drawnGpu += gpu;
        graphics.Add(gpu);
        draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        scales += GetViewport().Scaling3DScale;
        triangles += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        if (benchTime < BenchSeconds) return;

        times.Sort();
        graphics.Sort();
        double n = times.Count, average = times.Average(), worst = times[(int)(n * 0.98)];
        string line = string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm},{1},\"{2}\",{3:0.0},{4:0.0},{5:0.0},{6:0.0},{7:0},{8:0},{9:0.00}", DateTime.Now, settings.Quality, flights[flightAt].Name, average, worst, drawnCpu / n, drawnGpu / n, draws / n, triangles / n, scales / n);
        string file = options["bench"].Length > 0 ? options["bench"] : ProjectSettings.GlobalizePath("user://bench.csv");
        if (!File.Exists(file)) File.WriteAllText(file, "time,quality,flight,average ms,worst 2% ms,processor ms,graphics ms,draws,triangles,resolution\n");
        File.AppendAllText(file, line + "\n");
        GD.Print($"BENCH {settings.Quality,-6} {flights[flightAt].Name,-14} {average,5:0.0} ms average, {worst,5:0.0} worst 2% | processor {drawnCpu / n,4:0.0}, graphics {drawnGpu / n,4:0.0}, at best {graphics[(int)(n * 0.1)],4:0.0} | {draws / n:0} draws, {triangles / n / 1000:0}k triangles, {world.Horizon.HiddenCount} hidden, resolution {scales / n:0.00}");
        NextFlight();
        if (flightAt >= flights.Count) GetTree().Quit();
    }

    // ------------------------------------------------------------------ "--ab": what does each part cost?

    private List<(string Name, Action<bool> Switch)>? parts;
    private readonly List<(double Gpu, double Triangles)>[] on = { new(), new() };
    private readonly List<double>[] whole = { new(), new() };
    private int partAt, abFrame;

    private List<(string, Action<bool>)> Parts()
    {
        float cover = post.Cover, scale = GetViewport().Scaling3DScale;
        return new List<(string, Action<bool>)>
        {
            ("ground and water", v => world.Terrain.Visible = v),
            ("trees, rocks, houses", v => world.Trees.Visible = v),
            ("skyline", v => world.Trees.Skyline.Visible = v),
            ("soft shadows", v => world.Trees.ShadowsVisible = v),
            ("jet", v => jetView.Visible = v),
            ("cockpit", v => cockpit.Drawn = v),
            ("cockpit screens", v => cockpit.ScreensOn = v),
            ("head-up display", v => cockpit.HeadUpOn = v),
            ("sun shadow map", v => world.Air.Sun.ShadowEnabled = v),
            ("full-screen pass", v => post.Enabled = v),
            ("clouds", v => post.Cover = v ? cover : 0),
            ("glow", v => world.Air.Environment.GlowEnabled = v),
            ("instruments", v => hud.Visible = v),
            ("sky, both uses", v =>
            {
                world.Air.Environment.BackgroundMode = v ? Godot.Environment.BGMode.Sky : Godot.Environment.BGMode.Color;
                world.Air.Environment.ReflectedLightSource = v ? Godot.Environment.ReflectionSource.Sky : Godot.Environment.ReflectionSource.Disabled;
            }),
            ("everything", v => post.Enabled = world.Terrain.Visible = world.Trees.Visible = jetView.Visible = world.Air.Environment.GlowEnabled = v),
            // Anything after "everything" is only for hunting down one suspect.
            ("sky picture", v => world.Air.Environment.BackgroundMode = v ? Godot.Environment.BGMode.Sky : Godot.Environment.BGMode.Color),
            ("sky for reflections", v => world.Air.Environment.ReflectedLightSource = v ? Godot.Environment.ReflectionSource.Sky : Godot.Environment.ReflectionSource.Disabled),
            ("final pass, own work", v => post.Plain = !v),
            ("smooth edges", v => post.SmoothEdges = v),
            ("far land", v => world.Terrain.BaseDistance = v ? 24000 : 15000),
            ("a third of the pixels", v => GetViewport().Scaling3DScale = v ? scale : scale * 0.8165f),
        };
    }

    /// <summary>
    /// Switches one part off and on again every 14 frames while the jet hangs still. Both halves see the
    /// same picture and the same load from other programs, so the difference is really the part's own.
    /// </summary>
    private void Compare(double frame)
    {
        if (parts is null && view.View == View.Cockpit) GD.Print("AB cockpit triangles: " + cockpit.Census);
        parts ??= Parts().FindAll(p => !options.TryGetValue("parts", out string? some) || some.Split(";").Contains(p.Item1));
        const int half = 14, rounds = 6, settle = 4;
        int phaseOf = abFrame / half, side = phaseOf % 2;
        if (abFrame % half == 0) parts[partAt].Switch(side == 0);
        if (abFrame % half >= settle) whole[side].Add(frame);
        if (abFrame % half >= settle) on[side].Add((RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid()), Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame)));
        if (++abFrame < half * rounds * 2) return;
        parts[partAt].Switch(true);
        static double Middle(IEnumerable<double> v) => v.OrderBy(x => x).ElementAt(v.Count() / 2);
        double with = Middle(on[0].Select(v => v.Gpu)), without = Middle(on[1].Select(v => v.Gpu)), t0 = Middle(on[0].Select(v => v.Triangles)), t1 = Middle(on[1].Select(v => v.Triangles));
        GD.Print($"AB {flights![flightAt].Name,-14} {parts[partAt].Name,-22} costs {with - without,5:0.0} of {with:0.0} ms graphics ({(with - without) / with * 100:0}%), {(t0 - t1) / 1000:0}k of {t0 / 1000:0}k triangles | whole frame {whole[0].Average():0.0} with, {whole[1].Average():0.0} without");
        whole[0].Clear();
        whole[1].Clear();
        on[0].Clear();
        on[1].Clear();
        abFrame = 0;
        if (++partAt < parts.Count) return;
        partAt = 0;
        parts = null;
        NextFlight();
        if (flightAt >= flights.Count) GetTree().Quit();
    }
}