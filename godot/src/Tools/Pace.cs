using System;
using Godot;

namespace SkyRacers;

/// <summary>
/// Keeps the flight smooth: when the graphics chip cannot keep up, the world is drawn with fewer
/// pixels, and with more again when there is time to spare. Text and instruments stay sharp.
/// It looks at the graphics time only, because fewer pixels do not help a busy processor.
/// </summary>
public sealed class Pace
{
    private static readonly float[] Steps = { 1, 0.9f, 0.8f, 0.7f };
    /// <summary>Never fewer pixels than this share of the window's height.</summary>
    private const float Least = 0.6f;
    private readonly Viewport port;
    private double sum, clock, spare, patience = 4;
    private int frames, step, skip;
    private bool raised;

    public Pace(Viewport port)
    {
        this.port = port;
        RenderingServer.ViewportSetMeasureRenderTime(port.GetViewportRid(), true);
    }

    /// <summary>Frames per second to aim for; 0 always draws at the full resolution of the quality level.</summary>
    public double Goal { get; set; } = 40;
    /// <summary>The quality level's own resolution, as a share of the window's.</summary>
    public float Full { get; set; } = 1;

    /// <summary>Starts over at full resolution.</summary>
    public void Reset()
    {
        step = 0;
        patience = 4;
        Apply();
    }

    private void Apply()
    {
        float scale = Math.Max(Math.Min(Full, Least), Full * Steps[step]);
        if (!Mathf.IsEqualApprox(port.Scaling3DScale, scale)) port.Scaling3DScale = scale;
        sum = clock = spare = 0;
        frames = 0;
        // The first frames after a change are not typical.
        skip = 6;
    }

    /// <summary>Call once per frame of flight.</summary>
    public void Refresh(double dt)
    {
        if (Goal <= 0)
        {
            if (step != 0) Reset();
            return;
        }
        if (skip > 0)
        {
            skip--;
            return;
        }
        sum += RenderingServer.ViewportGetMeasuredRenderTimeGpu(port.GetViewportRid());
        clock += dt;
        frames++;
        if (clock < 0.8 || frames < 8) return;
        // A little less than the whole frame: showing it takes time too.
        double average = sum / frames, room = 1000 / Goal * 0.92;
        clock = sum = 0;
        frames = 0;
        if (average > room && step < Steps.Length - 1)
        {
            // Going up was a mistake: wait longer before the next try, so it does not swing back and forth.
            if (raised) patience = Math.Min(60, patience * 2.5);
            raised = false;
            step++;
            Apply();
        }
        else if (step > 0 && average * Math.Pow(Steps[step - 1] / Steps[step], 1.6) < room * 0.94)
        {
            spare += 0.8;
            if (spare < patience) return;
            raised = true;
            step--;
            Apply();
        }
        else spare = 0;
    }
}
