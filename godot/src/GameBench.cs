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
    private double benchTime, drawnCpu, drawnGpu, draws, triangles;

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
        benchTime = benchSettled = 0;
        times.Clear();
        drawnCpu = drawnGpu = draws = triangles = 0;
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
        benchTime += Math.Min(dt, 0.1);
        times.Add(dt * 1000);
        Rid port = GetViewport().GetViewportRid();
        drawnCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(port) + RenderingServer.GetFrameSetupTimeCpu();
        drawnGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(port);
        draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        triangles += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        if (benchTime < BenchSeconds) return;

        times.Sort();
        double n = times.Count, average = times.Average(), worst = times[(int)(n * 0.98)];
        string line = string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm},{1},\"{2}\",{3:0.0},{4:0.0},{5:0.0},{6:0.0},{7:0},{8:0},{9:0.00}", DateTime.Now, settings.Quality, flights[flightAt].Name, average, worst, drawnCpu / n, drawnGpu / n, draws / n, triangles / n, GetViewport().Scaling3DScale);
        string file = options["bench"].Length > 0 ? options["bench"] : ProjectSettings.GlobalizePath("user://bench.csv");
        if (!File.Exists(file)) File.WriteAllText(file, "time,quality,flight,average ms,worst 2% ms,processor ms,graphics ms,draws,triangles,resolution\n");
        File.AppendAllText(file, line + "\n");
        GD.Print($"BENCH {settings.Quality,-6} {flights[flightAt].Name,-14} {average,5:0.0} ms average, {worst,5:0.0} worst 2% | processor {drawnCpu / n,4:0.0}, graphics {drawnGpu / n,4:0.0} | {draws / n:0} draws, {triangles / n / 1000:0}k triangles, {world.Horizon.HiddenCount} pieces hidden");
        NextFlight();
        if (flightAt >= flights.Count) GetTree().Quit();
    }
}
