using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public sealed record BestTime(double Time, string Jet, string Day);

/// <summary>Best times, ghosts and invented courses, kept in the game's user folder.</summary>
public sealed class RecordBook
{
    private const int Kept = 5;
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    private readonly Dictionary<string, List<BestTime>> times;
    /// <summary>False in development runs, which must not change the player's records.</summary>
    public bool Stored { get; set; } = true;

    public RecordBook() => times = Read<Dictionary<string, List<BestTime>>>("records.json") ?? new();

    /// <summary>Laps count: a race over two laps is another race than one over three.</summary>
    public static string Key(CourseDef c, int laps) => $"{c.Id}:{laps}";

    public IReadOnlyList<BestTime> Times(string key) => times.TryGetValue(key, out List<BestTime>? l) ? l : Array.Empty<BestTime>();

    /// <summary>Enters a time and returns its place, from 0; -1 if it is not among the best.</summary>
    public int Add(string key, double time, string jet)
    {
        if (!times.TryGetValue(key, out List<BestTime>? list)) times[key] = list = new();
        int at = list.Count(t => t.Time <= time);
        if (at >= Kept) return -1;
        list.Insert(at, new BestTime(time, jet, DateTime.Now.ToString("yyyy-MM-dd")));
        if (list.Count > Kept) list.RemoveAt(Kept);
        if (Stored) Write("records.json", times);
        return at;
    }

    private static string GhostFile(string key) => $"ghosts/{Clean(key)}.json";
    public GhostData? Ghost(string key) => Read<GhostData>(GhostFile(key));
    public void SaveGhost(string key, GhostData g)
    {
        if (Stored) Write(GhostFile(key), g);
    }

    /// <summary>The course of a world: from the shelf, or invented now, which takes a while. Safe on any thread.</summary>
    public static CourseDef Course(WorldSpec world, RaceDifficulty difficulty, bool loop)
    {
        if (world.IsClassic) return ClassicCourses.All.First(c => c.Loop == loop);
        string file = $"courses/{Clean(CourseGenerator.Id(world, difficulty, loop))}.json";
        if (Read<CourseDef>(file) is { Gates.Count: > 1 } known) return known;
        // An own copy of the world: the one on screen is busy.
        IWorld w = GameWorlds.Create(world);
        CourseDef made = new CourseGenerator(w, new HeightField(w), new PropField(w)).Make(difficulty, loop);
        Write(file, made);
        return made;
    }

    private static string Clean(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_'));
    private static string Full(string file) => Path.Combine(OS.GetUserDataDir(), file);

    private static T? Read<T>(string file) where T : class
    {
        try
        {
            return File.Exists(Full(file)) ? JsonSerializer.Deserialize<T>(File.ReadAllText(Full(file)), Json) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            GD.PushWarning($"{file} could not be read: {e.Message}");
            return null;
        }
    }

    private static void Write<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Full(file))!);
            File.WriteAllText(Full(file), JsonSerializer.Serialize(value, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"{file} could not be saved: {e.Message}");
        }
    }
}
