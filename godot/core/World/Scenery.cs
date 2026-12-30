using System;

namespace SkyRacers.Core;

/// <summary>Finds good places to look at: rivers running between mountains.</summary>
public static class Scenery
{
    /// <summary>A point over the water in the most dramatic valley near (x, z), and the yaw (degrees) looking down it.</summary>
    public static (double X, double Y, double Z, double Yaw) River(IWorld world, double x, double z, double reach = 14000)
    {
        double best = double.NegativeInfinity, bx = x, bz = z;
        for (double dz = -reach; dz <= reach; dz += 140)
        {
            for (double dx = -reach; dx <= reach; dx += 140)
            {
                double px = x + dx, pz = z + dz;
                if (double.IsNegativeInfinity(world.WaterLevelAt(px, pz))) continue;
                double walls = 0, low = double.PositiveInfinity;
                for (int k = 0; k < 8; k++)
                {
                    double h = world.HeightAt(px + Math.Cos(k * Math.PI / 4) * 700, pz + Math.Sin(k * Math.PI / 4) * 700);
                    walls += h;
                    low = Math.Min(low, h);
                }
                double score = walls / 8 - low * 2 - MathUtil.Hypot(dx, dz) * 0.008;
                if (score > best) (best, bx, bz) = (score, px, pz);
            }
        }
        double water = Math.Max(world.WaterLevelAt(bx, bz), world.HeightAt(bx, bz)), yaw = 0, open = double.PositiveInfinity;
        for (int k = 0; k < 36; k++)
        {
            double a = k * Math.PI / 18, sum = 0;
            for (double d = 200; d <= 2600; d += 300) sum += world.HeightAt(bx - Math.Sin(a) * d, bz - Math.Cos(a) * d) / (1 + d / 2000);
            if (sum < open) (open, yaw) = (sum, a * MathUtil.Rad2Deg);
        }
        return (bx, water, bz, yaw);
    }
}