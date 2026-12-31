using System;

namespace SkyRacers.Core;

/// <summary>How fast a computer pilot flies a course.</summary>
public static class AiSpeed
{
    /// <summary>Where the jet turns best, but never slower than a race should be, and slower where the gates stand close together.</summary>
    public static double For(JetDefinition jet, RaceDifficulty difficulty)
    {
        if (jet.Flight.Real is not { } real) return 170;
        double limit = difficulty switch { RaceDifficulty.Easy => 270, RaceDifficulty.Medium => 235, _ => 215 }, fastest = real.LowMach * 340 * 0.9;
        // A jet that cannot pull hard has to take its turns slower.
        double turn = Math.Sqrt(jet.Flight.MaxG / 9);
        return Math.Min(Math.Min(limit * Math.Max(0.8, turn), fastest), Math.Max(150, real.CornerSpeed(jet.Flight.MaxG) * 1.35));
    }
}