using System;
using System.Collections.Generic;

namespace SkyRacers.Core;

/// <summary>
/// Covers a square grid with as few triangles as its shape allows: large ones where it is flat, small ones
/// where it is rough, and never a crack between them. Right triangles are halved again and again; one is
/// halved only where the middle of its long side is too far off (after Evans, Kirkpatrick and Townsend,
/// "Right-triangulated irregular networks").
/// </summary>
public static class TriangleNet
{
    public const int Cells = 64, Points = Cells + 1;
    private const int Triangles = Cells * Cells * 2 - 2, Parents = Triangles - Cells * Cells;
    // Both ends of the long side of every possible triangle.
    private static readonly byte[] sides = MakeSides();

    private static byte[] MakeSides()
    {
        var result = new byte[Triangles * 4];
        for (int i = 0; i < Triangles; i++)
        {
            int id = i + 2, ax = 0, ay = 0, bx = 0, by = 0, cx = 0, cy = 0;
            if ((id & 1) != 0) bx = by = cx = Cells;
            else ax = ay = cy = Cells;
            while ((id >>= 1) > 1)
            {
                int mx = (ax + bx) >> 1, my = (ay + by) >> 1;
                if ((id & 1) != 0) (bx, by, ax, ay) = (ax, ay, cx, cy);
                else (ax, ay, bx, by) = (bx, by, cx, cy);
                (cx, cy) = (mx, my);
            }
            (result[i * 4], result[i * 4 + 1], result[i * 4 + 2], result[i * 4 + 3]) = ((byte)ax, (byte)ay, (byte)bx, (byte)by);
        }
        return result;
    }

    [ThreadStatic] private static float[]? space;

    /// <summary>Corner indices (row * Points + column), three per triangle, clockwise as seen from above.</summary>
    /// <param name="index">Filled with the result; what was in it is lost.</param>
    /// <param name="error">How wrong it is to leave out the point `middle` and draw a straight line from `a` to `b` instead; 1 = just acceptable.</param>
    public static void Build(List<int> index, Func<int, int, int, double> error)
    {
        float[] worst = space ??= new float[Points * Points];
        Array.Clear(worst);
        index.Clear();
        for (int i = Triangles - 1; i >= 0; i--)
        {
            int ax = sides[i * 4], ay = sides[i * 4 + 1], bx = sides[i * 4 + 2], by = sides[i * 4 + 3], mx = (ax + bx) >> 1, my = (ay + by) >> 1, cx = mx + my - ay, cy = my + ax - mx, m = my * Points + mx;
            float e = Math.Max(worst[m], (float)error(ay * Points + ax, by * Points + bx, m));
            // A triangle is at least as wrong as the ones inside it.
            if (i < Parents) e = Math.Max(e, Math.Max(worst[((ay + cy) >> 1) * Points + ((ax + cx) >> 1)], worst[((by + cy) >> 1) * Points + ((bx + cx) >> 1)]));
            worst[m] = e;
        }
        void Split(int ax, int ay, int bx, int by, int cx, int cy)
        {
            int mx = (ax + bx) >> 1, my = (ay + by) >> 1;
            if (Math.Abs(ax - cx) + Math.Abs(ay - cy) > 1 && worst[my * Points + mx] > 1)
            {
                Split(cx, cy, ax, ay, mx, my);
                Split(bx, by, cx, cy, mx, my);
                return;
            }
            index.Add(ay * Points + ax);
            index.Add(cy * Points + cx);
            index.Add(by * Points + bx);
        }
        Split(0, 0, Cells, Cells, Cells, 0);
        Split(Cells, Cells, 0, 0, 0, Cells);
    }
}
