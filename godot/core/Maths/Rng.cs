using System;

namespace SkyRacers.Core;

/// <summary>utils/random.ts and utils/seed.ts: the same seed gives the same numbers as the web version.</summary>
public static class Rng
{
    /// <summary>Small deterministic generator (mulberry32), values in [0, 1).</summary>
    public static Func<double> Mulberry32(uint seed)
    {
        uint a = seed;
        return () =>
        {
            unchecked
            {
                a += 0x6d2b79f5;
                uint t = a;
                t = (t ^ (t >> 15)) * (t | 1);
                t ^= t + (t ^ (t >> 7)) * (t | 61);
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        };
    }

    /// <summary>Any text becomes a 32-bit seed: whole numbers as they are, other text hashed.</summary>
    public static uint SeedFromText(string text)
    {
        string t = text.Trim();
        if (IsShortInteger(t) && long.TryParse(t, out long n) && n >= int.MinValue && n <= uint.MaxValue) return unchecked((uint)n);
        unchecked
        {
            uint h = 0x811c9dc5;
            foreach (char c in t) h = (h ^ c) * 0x01000193;
            return Finish((h ^ (h >> 16)) * 0x85ebca6b);
        }
    }

    public static string RandomSeedText() => ((uint)Random.Shared.NextInt64(0, 4294967296)).ToString();

    /// <summary>An independent seed (one per feature layer) from a world seed.</summary>
    public static uint SubSeed(uint seed, uint salt)
    {
        unchecked { return Finish((seed ^ (salt * 0x9e3779b9)) * 0x85ebca6b); }
    }

    private static uint Finish(uint h)
    {
        unchecked
        {
            h ^= h >> 13;
            h *= 0xc2b2ae35;
            return h ^ (h >> 16);
        }
    }

    private static bool IsShortInteger(string t)
    {
        int start = t.StartsWith('-') ? 1 : 0;
        if (t.Length - start is < 1 or > 10) return false;
        for (int i = start; i < t.Length; i++) if (t[i] is < '0' or > '9') return false;
        return true;
    }
}