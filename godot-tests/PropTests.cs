using System;
using System.Linq;
using System.Text.Json;
using SkyRacers.Core;
using Xunit;

namespace SkyRacers.Tests;

public class PropTests
{
    private static readonly JsonElement Ref = Reference.Load("props");

    private static void Near(JsonElement expected, string what, params double[] actual)
    {
        for (int k = 0; k < actual.Length; k++)
            Assert.True(Math.Abs(expected[k].GetDouble() - actual[k]) < 1e-5, $"{what} [{k}]: web {expected[k].GetDouble()}, C# {actual[k]}");
    }

    private static void CheckCells(IWorld world, JsonElement cells)
    {
        var placement = new PropPlacement(world);
        foreach (JsonElement e in cells.EnumerateArray())
        {
            PropCell c = placement.Generate(e.GetProperty("i").GetInt32(), e.GetProperty("j").GetInt32());
            string at = $"{world.Spec.Key} cell {c.CellX}, {c.CellZ}";
            Near(e.GetProperty("trees"), $"{at} trees", c.Trees.Length, c.Trees.Sum(t => t.X), c.Trees.Sum(t => t.Y), c.Trees.Sum(t => t.Height), c.Trees.Count(t => t.Conifer));
            Near(e.GetProperty("rocks"), $"{at} rocks", c.Rocks.Length, c.Rocks.Sum(r => r.Z), c.Rocks.Sum(r => r.Y));
            Near(e.GetProperty("buildings"), $"{at} buildings", c.Buildings.Length, c.Buildings.Sum(b => b.X), c.Buildings.Sum(b => b.Y), c.Buildings.Sum(b => b.WallHeight), c.Buildings.Sum(b => (double)b.WallColor));
        }
    }

    [Fact]
    public void ClassicPropsMatchTheWebVersion()
    {
        var world = new ClassicWorld();
        CheckCells(world, Ref.GetProperty("classic"));
        var p = new PropPlacement(world);
        for (int i = 0; i < p.PowerLines.Count; i++)
        {
            PowerLine l = p.PowerLines[i];
            Near(Ref.GetProperty("powerLines")[i], $"power line {i}", l.Heading, l.Pylons[0].X, l.Pylons[0].Y, l.Pylons[0].Height, l.Pylons[1].Z, l.Cables[1][16].Y, l.MinX, l.MaxY);
        }
        for (int i = 0; i < p.Arches.Count; i++)
        {
            Arch a = p.Arches[i];
            Near(Ref.GetProperty("arches")[i], $"arch {i}", a.X, a.Heading, a.BottomY, a.DeckY, a.ULeft, a.URight);
        }
    }

    [Fact]
    public void SeededPropsMatchTheWebVersion() => CheckCells(new SeededWorld(42), Ref.GetProperty("seeded"));

    [Fact]
    public void JetsHitWhatTheySeeAndFlyThroughOpenings()
    {
        var field = new PropField(new ClassicWorld());
        ObstacleKind At(double x, double y, double z) => field.Collide(new[] { new Vec3(x, y, z) });
        Arch arch = field.Placement.Arches[0];
        Assert.Equal(ObstacleKind.None, At(arch.X, arch.BottomY + 40, arch.Z));
        Assert.Equal(ObstacleKind.Arch, At(arch.X, arch.DeckY - 1, arch.Z));
        var cable = field.Placement.PowerLines[0].Cables[1][16];
        Assert.Equal(ObstacleKind.PowerLine, At(cable.X, cable.Y, cable.Z));
        Assert.Equal(ObstacleKind.None, At(cable.X, cable.Y - 10, cable.Z));
        PropCell cell = Enumerable.Range(-3, 7).Select(i => field.Cell(i, 0)).First(c => c.Trees.Length > 0 && c.Rocks.Length > 0);
        Tree t = cell.Trees[0];
        Assert.Equal(ObstacleKind.Tree, At(t.X, t.Y + t.Height * 0.1, t.Z));
        Assert.Equal(ObstacleKind.None, At(t.X, t.Y + t.Height + 200, t.Z));
        Assert.True(field.ObstacleTop(t.X, t.Z, 5) >= t.Y + t.Height - 0.01);
    }
}
