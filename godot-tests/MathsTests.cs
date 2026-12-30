using System;
using System.Linq;
using System.Text.Json;
using SkyRacers.Core;
using Xunit;

namespace SkyRacers.Tests;

public class MathsTests
{
    private static readonly JsonElement Ref = Reference.Load("maths");

    private static double[] Numbers(JsonElement e, string name) => e.GetProperty(name).EnumerateArray().Select(v => v.GetDouble()).ToArray();
    private static Quat ToQuat(double[] n) => new(n[0], n[1], n[2], n[3]);

    private static void Near(double[] expected, params double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++) Assert.True(Math.Abs(expected[i] - actual[i]) < 1e-12, $"[{i}] {expected[i]} != {actual[i]}");
    }

    [Fact]
    public void RandomNumbersMatchTheWebVersion()
    {
        var next = Rng.Mulberry32(987654321);
        foreach (double expected in Numbers(Ref, "random")) Assert.Equal(expected, next());
    }

    [Fact]
    public void SeedsMatchTheWebVersion()
    {
        foreach (var s in Ref.GetProperty("seeds").EnumerateArray())
            Assert.Equal(s.GetProperty("seed").GetUInt32(), Rng.SeedFromText(s.GetProperty("text").GetString()!));
        foreach (var s in Ref.GetProperty("subSeeds").EnumerateArray())
            Assert.Equal(s.GetProperty("seed").GetUInt32(), Rng.SubSeed(3735928559, s.GetProperty("salt").GetUInt32()));
    }

    [Fact]
    public void RotationsMatchThreeJs()
    {
        foreach (var r in Ref.GetProperty("rotations").EnumerateArray())
        {
            Quat a = ToQuat(Numbers(r, "a")), b = ToQuat(Numbers(r, "b"));
            double[] v = Numbers(r, "v");
            Quat p = a.Clone().Multiply(b), s = a.Clone().Slerp(b, r.GetProperty("t").GetDouble());
            Vec3 rotated = new Vec3(v[0], v[1], v[2]).ApplyQuaternion(a);
            var e = a.ToEulerYXZ();
            Quat back = new Quat().SetFromEulerYXZ(e.X, e.Y, e.Z);
            Near(Numbers(r, "product"), p.X, p.Y, p.Z, p.W);
            Near(Numbers(r, "slerp"), s.X, s.Y, s.Z, s.W);
            Near(Numbers(r, "rotated"), rotated.X, rotated.Y, rotated.Z);
            Near(Numbers(r, "euler"), e.X, e.Y, e.Z);
            Near(Numbers(r, "back"), back.X, back.Y, back.Z, back.W);
        }
    }
}