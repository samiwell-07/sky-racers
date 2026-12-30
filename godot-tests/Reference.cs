using System;
using System.IO;
using System.Text.Json;

namespace SkyRacers.Tests;

/// <summary>Values exported from the web version by <c>node godot-tests/reference/export.mjs</c>.</summary>
public static class Reference
{
    public static JsonElement Load(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "reference", name + ".json"))).RootElement;
}