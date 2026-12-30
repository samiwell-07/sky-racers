using System;
using System.Collections.Generic;
using Godot;

namespace SkyRacers;

/// <summary>
/// Development tool ("--profile"): switches parts of the picture off one at a time and prints how
/// much frame time each one costs. The jet must hold still while it runs.
/// </summary>
public sealed class Profiler
{
    private const double Settle = 0.4, Measure = 1.2;
    private readonly List<(string Name, Action<bool> Switch)> parts = new();
    private readonly Rid viewport;
    private int at = -1;
    private double clock, sum, full;
    private int frames;

    public Profiler(Rid viewport)
    {
        this.viewport = viewport;
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
    }

    /// <param name="name">Printed next to the result.</param>
    /// <param name="onOff">Called with false to switch the part off, then with true.</param>
    public void Add(string name, Action<bool> onOff) => parts.Add((name, onOff));

    private string Split() => $" [drawing: processor {RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport) + RenderingServer.GetFrameSetupTimeCpu():0.0} ms, graphics {RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport):0.0} ms]";

    /// <summary>Call every frame; returns true when all parts are measured.</summary>
    public bool Step(double dt)
    {
        clock += dt;
        if (clock > Settle)
        {
            sum += dt;
            frames++;
        }
        if (clock < Settle + Measure) return false;
        double ms = sum / frames * 1000;
        if (at < 0)
        {
            full = ms;
            GD.Print($"PROFILE everything on: {ms:0.0} ms{Split()}");
        }
        else
        {
            GD.Print($"PROFILE without {parts[at].Name}: {ms:0.0} ms (costs {full - ms:0.0} ms){Split()}");
            parts[at].Switch(true);
        }
        clock = sum = 0;
        frames = 0;
        if (++at == parts.Count) return true;
        parts[at].Switch(false);
        return false;
    }
}