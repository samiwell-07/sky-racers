using System;
using System.Collections.Generic;
using System.Linq;
using SkyRacers.Core;
using Xunit;

namespace SkyRacers.Tests;

public class TriangleNetTests
{
    private const int N = TriangleNet.Points;

    private static double Area(int a, int b, int c) => ((b % N - a % N) * (c / N - a / N) - (c % N - a % N) * (b / N - a / N)) / 2.0;

    private static List<int> Build(Func<int, int, int, double> error)
    {
        var index = new List<int>();
        TriangleNet.Build(index, error);
        return index;
    }

    /// <summary>The whole square is covered exactly once, and no corner lies on another triangle's side.</summary>
    private static void AssertWhole(List<int> index)
    {
        double sum = 0;
        var edges = new HashSet<(int, int)>();
        for (int i = 0; i < index.Count; i += 3)
        {
            double area = Area(index[i], index[i + 1], index[i + 2]);
            Assert.True(area > 0, "all triangles are seen from above");
            sum += Math.Abs(area);
            for (int k = 0; k < 3; k++) Assert.True(edges.Add((index[i + k], index[i + (k + 1) % 3])), "no side is used twice");
        }
        Assert.Equal(TriangleNet.Cells * TriangleNet.Cells, sum, 6);
        foreach (var (a, b) in edges)
        {
            bool rim = (a % N == b % N && a % N is 0 or N - 1 && b % N == a % N) || (a / N == b / N && a / N is 0 or N - 1);
            if (!rim) Assert.True(edges.Contains((b, a)), "every inner side has a neighbour, so there is no crack");
        }
    }

    [Fact]
    public void FlatGroundNeedsTwoTriangles() => Assert.Equal(6, Build((_, _, _) => 0).Count);

    [Fact]
    public void RoughGroundKeepsEveryPoint()
    {
        List<int> index = Build((_, _, _) => 2);
        Assert.Equal(TriangleNet.Cells * TriangleNet.Cells * 6, index.Count);
        AssertWhole(index);
    }

    [Fact]
    public void AHillIsFineOnlyWhereItBends()
    {
        double Height(int k) => 40 * Math.Exp(-((k % N - 20) * (k % N - 20) + (k / N - 30) * (k / N - 30)) / 60.0);
        List<int> index = Build((a, b, m) => Math.Abs((Height(a) + Height(b)) / 2 - Height(m)) / 0.5);
        Assert.InRange(index.Count / 3, 100, 3000);
        AssertWhole(index);
    }
}
