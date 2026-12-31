using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

public enum Quality { Low, Medium, High }
public enum GloveColor { Olive, Sand, Black, Navy, Orange }

/// <summary>Everything the player can change. Saved as settings.json in the game's user folder.</summary>
public sealed class Settings
{
    public string PlayerName { get; set; } = "Pilot";
    public string JetId { get; set; } = "f16";
    public Dictionary<string, JetLook> Looks { get; set; } = new();

    public GloveColor Gloves { get; set; }
    /// <summary>Flights start in the cockpit.</summary>
    public bool CockpitView { get; set; } = true;

    /// <summary>Lowers the resolution for a moment when the frame rate drops below this; 0 = never.</summary>
    public double SmoothGoal { get; set; } = 40;

    public Quality Quality { get; set; } = Quality.Medium;
    /// <summary>0 = off, 1 = normal, 2 = strong.</summary>
    public double BlurStrength { get; set; } = 1;
    public bool Fullscreen { get; set; } = true;
    public bool Sunbeams { get; set; } = true;
    public bool LensFlare { get; set; } = true;
    public double HudScale { get; set; } = 1;
    public bool ShowRadar { get; set; } = true;
    public double RadarRange { get; set; } = 5000;

    public double MasterVolume { get; set; } = 0.7;
    public double EngineVolume { get; set; } = 1;
    public double EffectsVolume { get; set; } = 1;
    public double WarningsVolume { get; set; } = 1;

    public double Sensitivity { get; set; } = 1;
    public bool InvertPitch { get; set; }
    public bool MouseFlight { get; set; }
    public double MouseSensitivity { get; set; } = 1;
    public double DeadZone { get; set; } = 0.12;
    public double Expo { get; set; } = 0.35;
    /// <summary>A physical throttle lever: which axis, and its raw values at idle and full.</summary>
    public bool UseLever { get; set; }
    public int LeverAxis { get; set; } = 2;
    public double LeverIdle { get; set; } = 1;
    public double LeverFull { get; set; } = -1;
    public Dictionary<string, List<long>> Keys { get; set; } = new();
    public Dictionary<string, int> Buttons { get; set; } = new();

    public bool ClassicWorld { get; set; }
    public string Seed { get; set; } = "";
    public double TimeOfDay { get; set; } = 17;
    public double Clouds { get; set; } = 0.45;
    /// <summary>0 = dry, 1 = pouring, with lightning from about one half on.</summary>
    public double Rain { get; set; }
    public double WindSpeed { get; set; } = 6;
    public double WindDirection { get; set; } = 90;
    public double Turbulence { get; set; } = 0.5;
    public bool StartOnRunway { get; set; } = true;

    public int Laps { get; set; } = 2;
    public int Rivals { get; set; } = 3;
    public double RivalSkill { get; set; } = 0.75;
    public bool ShowGhost { get; set; } = true;
    /// <summary>A room opened by the player also lets friends in over the internet, through his router.</summary>
    public bool OpenToInternet { get; set; }
    public string Difficulty { get; set; } = "medium";
    public string Layout { get; set; } = "loop";

    [JsonIgnore] public WeatherSettings Weather => new(WindSpeed, WindDirection, Turbulence);
    [JsonIgnore] public JetLook Look => Looks.GetValueOrDefault(JetId) ?? JetLook.Factory;

    /// <summary>False in development runs, which must not change the player's file.</summary>
    [JsonIgnore] public bool Stored { get; set; } = true;

    /// <summary>Raised after Save().</summary>
    public event Action? Changed;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static string FilePath => ProjectSettings.GlobalizePath("user://settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings()).Renewed();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Settings could not be read, using defaults: {e.Message}");
        }
        return new Settings();
    }

    /// <summary>Jets of earlier versions got new names; their paint moves along.</summary>
    private Settings Renewed()
    {
        JetId = JetCatalog.Get(JetId).Id;
        foreach (string old in new List<string>(Looks.Keys)) if (JetCatalog.Current(old) != old && Looks.Remove(old, out JetLook? look)) Looks.TryAdd(JetCatalog.Current(old), look);
        return this;
    }

    /// <summary>Applies and stores the settings; false if the file could not be written.</summary>
    public bool Save()
    {
        Changed?.Invoke();
        if (!Stored) return true;
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Settings could not be saved: {e.Message}");
            return false;
        }
    }
}
