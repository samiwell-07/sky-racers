using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SkyRacers.Core;
using Xunit;
using Xunit.Abstractions;

namespace SkyRacers.Tests;

/// <summary>The Godot version's own cities and forests.</summary>
public class GrandWorldTests
{
    private readonly ITestOutputHelper output;
    public GrandWorldTests(ITestOutputHelper output) => this.output = output;

    private static int Cell(double v) => (int)Math.Floor(v / PropCell.Size);

    private static CitySite? HugeCity(SeededWorld world) =>
        world.CitiesNear(world.Airfield.X, world.Airfield.Z, 4500).Where(Megacity.IsMega).OrderBy(c => MathUtil.Hypot(c.X - world.Airfield.X, c.Z - world.Airfield.Z)).FirstOrDefault();

    [Fact]
    public void AlmostEveryWorldStartsBesideAHugeCity()
    {
        int huge = 0;
        for (uint seed = 1; seed <= 24; seed++)
        {
            var clock = Stopwatch.StartNew();
            var world = new SeededWorld(seed, eroded: true);
            CitySite? city = HugeCity(world);
            if (city is not null) huge++;
            output.WriteLine($"seed {seed}: {(city is null ? "none" : $"radius {city.Radius}, tallest {city.MaxBuildingHeight}, {city.X - world.Airfield.X:0} m east, {city.Z - world.Airfield.Z:0} m south")}, {clock.ElapsedMilliseconds} ms");
        }
        Assert.True(huge >= 20, $"only {huge} of 24");
    }

    [Fact]
    public void TakeoffLeadsPastTheCityAndNothingStandsInTheWay()
    {
        for (uint seed = 1; seed <= 6; seed++)
        {
            var world = new SeededWorld(seed, eroded: true);
            var field = new PropField(world);
            RunwayRect r = world.Airfield;
            for (double z = r.Z + r.HalfLength; z > world.AirSpawn.Z - 2500; z -= 60)
            {
                double climb = Math.Max(0, r.Z + r.HalfLength * 0.2 - z) * 0.1;
                foreach (double x in new[] { r.X - 25, r.X, r.X + 25 })
                    Assert.True(field.ObstacleTop(x, z, 10) < r.Height + Math.Max(3, climb), $"seed {seed}: something stands at {x:0}, {z:0}");
            }
        }
    }

    [Fact]
    public void TowersStandOnTheGroundAndStopJets()
    {
        var world = new SeededWorld(42, eroded: true);
        var field = new PropField(world);
        CitySite city = HugeCity(world)!;
        var parts = new List<Building>();
        int reach = (int)(city.Radius / PropCell.Size) + 1;
        var clock = Stopwatch.StartNew();
        for (int j = -reach; j <= reach; j++) for (int i = -reach; i <= reach; i++) parts.AddRange(field.Cell(Cell(city.X) + i, Cell(city.Z) + j).Buildings);
        output.WriteLine($"{parts.Count} parts, {parts.Count(p => p.Tall)} in the skyline, {clock.ElapsedMilliseconds} ms for {(2 * reach + 1) * (2 * reach + 1)} cells");
        double[] tops = parts.Select(p => p.Y + p.WallHeight - world.HeightAt(p.X, p.Z)).OrderByDescending(h => h).ToArray();
        output.WriteLine($"tallest {string.Join(", ", tops.Take(6).Select(h => h.ToString("0")))}; over 300 m: {tops.Count(h => h > 300)}, over 150 m: {tops.Count(h => h > 150)}, under 30 m: {tops.Count(h => h < 30)}");
        Assert.True(tops[0] > 500);
        Assert.True(tops.Count(h => h < 30) > tops.Count(h => h > 150));
        foreach (Building p in parts)
        {
            if (p.Grounded) Assert.True(p.Y <= world.HeightAt(p.X, p.Z), "a building floats");
            else Assert.True(field.Collide(new[] { new Vec3(p.X, p.Y - 1, p.Z) }) == ObstacleKind.Building, $"the part at {p.Y:0} m rests on nothing");
        }
        Building tower = parts.Where(p => p.Grounded).OrderByDescending(p => p.WallHeight).First();
        ObstacleKind At(double dx, double y) => field.Collide(new[] { new Vec3(tower.X + dx, y, tower.Z) });
        Assert.Equal(ObstacleKind.Building, At(0, tower.Y + tower.WallHeight - 2));
        Assert.Equal(ObstacleKind.None, At(0, tower.Y + tower.WallHeight + 400));
    }

    [Fact]
    public void ForestsAreTallAndClosed()
    {
        var world = new SeededWorld(42, eroded: true);
        var placement = new PropPlacement(world);
        int ci = Cell(world.AirSpawn.X), cj = Cell(world.AirSpawn.Z);
        var clock = Stopwatch.StartNew();
        List<PropCell> cells = Enumerable.Range(-6, 13).SelectMany(i => Enumerable.Range(-6, 13).Select(j => placement.Generate(ci + i, cj + j))).ToList();
        output.WriteLine($"{clock.ElapsedMilliseconds / (double)cells.Count:0.0} ms per cell, most trees in one: {cells.Max(c => c.Trees.Length)}, average {cells.Average(c => c.Trees.Length):0}");
        PropCell densest = cells.OrderByDescending(c => c.Trees.Length).First();
        output.WriteLine($"densest: average height {densest.Trees.Average(t => t.Height):0.0}, tallest {densest.Trees.Max(t => t.Height):0.0}, conifers {densest.Trees.Count(t => t.Conifer)}");
        Assert.True(densest.Trees.Length > 700);
        Assert.True(densest.Trees.Average(t => t.Height) > 22);
        foreach (PropCell c in cells) foreach (Tree t in c.Trees) Assert.True(world.WaterLevelAt(t.X, t.Z) < t.Y + 1, "a tree stands in water");
    }
}
