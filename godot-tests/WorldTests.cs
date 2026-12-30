using System;
using System.Linq;
using System.Text.Json;
using SkyRacers.Core;
using Xunit;

namespace SkyRacers.Tests;

public class WorldTests
{
    private static readonly JsonElement Ref = Reference.Load("worlds");

    private static void Near(double expected, double actual, string what) =>
        Assert.True(Math.Abs(expected - actual) < 1e-6, $"{what}: web {expected}, C# {actual}");

    private static void CheckSamples(IWorld world, JsonElement samples)
    {
        foreach (JsonElement s in samples.EnumerateArray())
        {
            double x = s[0].GetDouble(), z = s[1].GetDouble();
            string at = $"{world.Spec.Key} ({x:0}, {z:0})";
            Near(s[2].GetDouble(), world.HeightAt(x, z), $"{at} height");
            double water = world.WaterLevelAt(x, z);
            if (s[3].ValueKind == JsonValueKind.Null) Assert.True(double.IsNegativeInfinity(water), $"{at} should be dry");
            else Near(s[3].GetDouble(), water, $"{at} water");
            Assert.Equal(s[4].GetString(), world.BiomeAt(x, z).ToString().ToLowerInvariant());
            SurfaceSample surface = world.SurfaceAt(x, z);
            Near(s[5].GetDouble(), surface.Paved, $"{at} paved");
            Near(s[6].GetDouble(), surface.Sand, $"{at} sand");
            Near(s[7].GetDouble(), world.CanyonFactor(x, z), $"{at} canyon");
        }
    }

    [Fact]
    public void ClassicCanyonMatchesTheWebVersion() => CheckSamples(new ClassicWorld(), Ref.GetProperty("classic"));

    [Fact]
    public void SeededWorldsMatchTheWebVersion()
    {
        foreach (JsonElement r in Ref.GetProperty("seeded").EnumerateArray())
        {
            uint seed = r.GetProperty("seed").GetUInt32();
            var world = new SeededWorld(seed);
            JsonElement a = r.GetProperty("airfield");
            Near(a.GetProperty("x").GetDouble(), world.Airfield.X, "airfield x");
            Near(a.GetProperty("z").GetDouble(), world.Airfield.Z, "airfield z");
            Near(a.GetProperty("height").GetDouble(), world.Airfield.Height, "airfield height");
            CheckSamples(world, r.GetProperty("samples"));

            var cities = world.CitiesNear(0, 0, 20000);
            Assert.Equal(r.GetProperty("cities").EnumerateArray().Select(c => c.GetProperty("id").GetInt64()), cities.Select(c => c.Id));
            int i = 0;
            foreach (JsonElement b in r.GetProperty("buildings").EnumerateArray())
            {
                var list = Cities.Buildings(cities[i++], seed);
                Assert.Equal(b.GetProperty("count").GetInt32(), list.Count);
                Near(b.GetProperty("x").GetDouble(), list.Sum(v => v.X), "buildings x");
                Near(b.GetProperty("height").GetDouble(), list.Sum(v => v.Height), "buildings height");
                Assert.Equal(b.GetProperty("walls").GetInt64(), list.Sum(v => (long)v.WallColor));
            }

            var roads = world.RoadsNear(world.Airfield.X, world.Airfield.Z, 9000);
            Assert.Equal(r.GetProperty("roads").GetArrayLength(), roads.Count);
            i = 0;
            foreach (JsonElement e in r.GetProperty("roads").EnumerateArray())
            {
                RoadPiece p = roads[i++];
                double[] actual = { p.RoadA, p.RoadB, p.Index, p.Ax, p.Az, p.Ay, p.By, p.Bridge ? 1 : 0 };
                for (int k = 0; k < actual.Length; k++) Near(e[k].GetDouble(), actual[k], $"seed {seed} road piece {i - 1} (index {p.Index}, {p.RoadA}-{p.RoadB}) [{k}]");
            }

            var bridges = world.BridgesNear(world.Airfield.X, world.Airfield.Z, 20000).Cast<BridgeSpan>().ToList();
            Assert.Equal(r.GetProperty("bridges").GetArrayLength(), bridges.Count);
            i = 0;
            foreach (JsonElement e in r.GetProperty("bridges").EnumerateArray())
            {
                BridgeSpan b = bridges[i++];
                double[] actual = { b.X, b.Z, b.Heading, b.HalfSpan, b.BottomY, b.DeckY, b.OpenHalfWidth, b.Pieces.Count, b.Piers.Count };
                for (int k = 0; k < actual.Length; k++) Near(e[k].GetDouble(), actual[k], $"bridge {b.Key} [{k}]");
            }
        }
    }

    [Fact]
    public void HeightFieldUsesTheSameTrianglesAsTheMesh()
    {
        var cfg = TerrainConfig.Default with { ChunkSize = 100, ChunkSegments = 2 };
        var field = new HeightField(cfg, (x, z) => x == 0 && z == 0 ? 10 : 0);
        Near(10, field.GetHeightAt(0, 0), "vertex");
        Near(5, field.GetHeightAt(25, 0), "edge");
        Near(5, field.GetHeightAt(12.5, 12.5), "cell");
        Near(5, field.GetHeightAt(-12.5, -12.5), "negative cell");
        Near(0, field.GetHeightAt(-37.5, -37.5), "far triangle");
    }
}
