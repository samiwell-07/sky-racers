using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace SkyRacers;

/// <summary>Finds out what the game was doing in frames that took too long ("--hitches 45": print frames slower than 45 ms).</summary>
public static class Clockwork
{
    private static readonly Dictionary<string, double> spent = new();
    private static readonly Dictionary<string, (int Count, double Worst)> blame = new();
    private static int collections;
    private static long lastFrame;
    private static uint faults;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size, PageFaults;
        public nuint PeakWorkingSet, WorkingSet, A, B, C, D, Pagefile, PeakPagefile;
    }

    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern bool GetProcessMemoryInfo(nint process, out Counters counters, uint size);

    public static bool On { get; set; }

    public static long Start() => On ? Stopwatch.GetTimestamp() : 0;

    public static void Stop(string name, long start)
    {
        if (On) spent[name] = spent.GetValueOrDefault(name) + Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>Call once per frame; returns a line about the frame if it was slower than `limit`.</summary>
    public static string? Frame(double ms, double limit)
    {
        // The engine reports long frames as shorter than they were: measure them here.
        long tick = Stopwatch.GetTimestamp();
        if (lastFrame != 0) ms = Stopwatch.GetElapsedTime(lastFrame, tick).TotalMilliseconds;
        lastFrame = tick;
        GetProcessMemoryInfo(Process.GetCurrentProcess().Handle, out Counters memory, (uint)System.Runtime.InteropServices.Marshal.SizeOf<Counters>());
        uint missing = memory.PageFaults - faults;
        faults = memory.PageFaults;
        int now = GC.CollectionCount(0);
        bool swept = now != collections;
        collections = now;
        string? line = null;
        if (ms > limit)
        {
            line = $"{ms:0} ms: " + string.Join(", ", spent.Where(p => p.Value > 1.5).OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value:0.0}")) + (swept ? ", memory sweep" : "") + $", {missing} memory pages fetched, {memory.WorkingSet / 1048576} MB in use";
            foreach (var (name, value) in spent.Where(p => p.Value > 3)) blame[name] = (blame.GetValueOrDefault(name).Count + 1, Math.Max(blame.GetValueOrDefault(name).Worst, value));
        }
        spent.Clear();
        return line;
    }

    public static string Summary() => string.Join("; ", blame.OrderByDescending(p => p.Value.Count).Select(p => $"{p.Key}: {p.Value.Count} times, up to {p.Value.Worst:0.0} ms"));
}