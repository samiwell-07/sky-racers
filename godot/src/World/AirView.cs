using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>
/// Sun, sky, haze and mountain shadows for the current time of day. Every shader that includes
/// air.gdshaderinc gets its values from here, so sky, haze, water and ground always agree.
/// </summary>
public sealed partial class AirView : Node3D
{
    private const int ShadeCells = 384;
    private const double ShadeWidth = 23000, ShadeMove = 2500;

    private readonly List<ShaderMaterial> materials = new();
    private readonly ShaderMaterial skyMaterial;
    private readonly DirectionalLight3D sun;
    private readonly Texture2D placeholder = ImageTexture.CreateFromImage(Image.CreateEmpty(1, 1, false, Image.Format.Rgbah));
    private Texture2D? airTable, shadeMap;
    private Vector3 shadeArea, sunLight = Vector3.One, skyLight = Vector3.One;
    private WorldBuilder builder;
    private float[]? ground;
    private double groundX, groundZ, askedX = double.NaN, askedZ;
    private int request;

    public AirView(WorldBuilder builder)
    {
        this.builder = builder;
        Name = "Air";
        skyMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/sky.gdshader") };
        skyMaterial.SetShaderParameter("noise_map", Noise.Texture);
        Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = skyMaterial, RadianceSize = Sky.RadianceSizeEnum.Size128, ProcessMode = Sky.ProcessModeEnum.Incremental },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            // Glow also makes this renderer keep real brightness until the very end.
            GlowEnabled = true,
            GlowIntensity = 0.55f,
            GlowStrength = 1.05f,
            GlowBloom = 0.02f,
            GlowHdrThreshold = 1.25f,
            GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Additive,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 2.1f,
        };
        AddChild(new WorldEnvironment { Environment = Environment });
        sun = new DirectionalLight3D
        {
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = 160,
            ShadowBias = 0.05f,
            ShadowNormalBias = 1.2f,
        };
        AddChild(sun);
        Register(skyMaterial);
    }

    public Godot.Environment Environment { get; }
    /// <summary>How many materials follow the time of day.</summary>
    public int MaterialCount => materials.Count;
    /// <summary>Unit direction toward the sun.</summary>
    public Vector3 SunDirection { get; private set; } = Vector3.Up;
    public Vector3 SunLight => sunLight;
    public Vector3 SkyLight => skyLight;
    public DirectionalLight3D Sun => sun;
    /// <summary>0 by day, 1 in the dark.</summary>
    public float Night { get; private set; }

    /// <summary>Keeps a material that includes air.gdshaderinc up to date.</summary>
    public ShaderMaterial Register(ShaderMaterial m)
    {
        materials.Add(m);
        Apply(m);
        return m;
    }

    public void Unregister(ShaderMaterial m) => materials.Remove(m);

    private void Apply(ShaderMaterial m)
    {
        m.SetShaderParameter("air_table", airTable ?? placeholder);
        m.SetShaderParameter("shade_map", shadeMap ?? placeholder);
        m.SetShaderParameter("shade_area", shadeArea);
        m.SetShaderParameter("sun_dir", SunDirection);
        m.SetShaderParameter("sun_light", sunLight);
        m.SetShaderParameter("sky_light", skyLight);
        m.SetShaderParameter("haze_density", 0.00013f * haze);
        m.SetShaderParameter("cloud_map", Noise.Texture);
        m.SetShaderParameter("cloud_cover", cloudCover);
        m.SetShaderParameter("cloud_speed", cloudSpeed);
        m.SetShaderParameter("view_limit", viewLimit);
        m.SetShaderParameter("lamps", lamps);
        if (hallPower <= 0) return;
        m.SetShaderParameter("indoor", 1f);
        m.SetShaderParameter("hall_axis", hallDoor);
        m.SetShaderParameter("hall_power", hallPower);
    }

    /// <summary>Lamp light instead of sky light, for the hangar.</summary>
    public void Indoors(Vector3 light, Vector3 door, float power)
    {
        skyLight = light;
        hallDoor = door;
        hallPower = power;
        Environment.TonemapExposure = 1.15f;
        foreach (ShaderMaterial m in materials) Apply(m);
    }

    /// <summary>0..1: how many lamps are lit in windows and streets.</summary>
    private float lamps;
    private Vector3 hallDoor;
    private float hallPower;
    private float haze = 1, cloudCover;

    private float viewLimit = 24000;
    private Vector2 cloudSpeed;

    /// <summary>Tells every shader where the drawn world ends, so that it fades out before.</summary>
    public void SetView(float limit)
    {
        if (Math.Abs(limit - viewLimit) < viewLimit * 0.02f) return;
        viewLimit = limit;
        foreach (ShaderMaterial m in materials) m.SetShaderParameter("view_limit", limit);
    }

    private float lampWas;

    /// <summary>The jet's landing light; power 0 = off.</summary>
    public void SetLandingLight(Vector3 at, Vector3 toward, float power)
    {
        if (power <= 0 && lampWas <= 0) return;
        lampWas = power;
        foreach (ShaderMaterial m in lampMaterials)
        {
            m.SetShaderParameter("lamp_at", new Vector4(at.X, at.Y, at.Z, power));
            m.SetShaderParameter("lamp_dir", toward);
        }
    }

    private readonly List<ShaderMaterial> lampMaterials = new();
    /// <summary>Lets the landing light fall on this material too.</summary>
    public ShaderMaterial LitByLamp(ShaderMaterial m)
    {
        lampMaterials.Add(m);
        return m;
    }

    /// <summary>Moves the clouds' shadows along with the clouds.</summary>
    /// <param name="cover">How much of the sky they cover.</param>
    /// <param name="speed">How the pattern moves, in meters per second.</param>
    public void SetClouds(float cover, Vector2 speed)
    {
        if (Math.Abs(cover - cloudCover) > 0.001f)
        {
            cloudCover = cover;
            foreach (ShaderMaterial m in materials) m.SetShaderParameter("cloud_cover", cover);
        }
        if (speed == cloudSpeed) return;
        cloudSpeed = speed;
        foreach (ShaderMaterial m in materials) m.SetShaderParameter("cloud_speed", speed);
    }

    /// <summary>Hour 0-24: sunrise about 6, sunset about 18. The sun moves from east (+X) to west (-X).</summary>
    /// <param name="hour">Time of day.</param>
    /// <param name="hazeLevel">1 = usual.</param>
    /// <param name="storm">0 = as the clouds are, 1 = dark rain clouds everywhere.</param>
    public void SetTime(double hour, double hazeLevel = 1, double storm = 0)
    {
        haze = (float)(hazeLevel * (1 + storm * 1.5));
        double angle = (hour - 6) / 12 * Math.PI;
        double elevation = Math.Asin(Math.Clamp(Math.Sin(angle) * Math.Sin(62 * MathUtil.Deg2Rad), -1, 1));
        var air = new Atmosphere(elevation, hazeLevel);
        double h = Math.Cos(elevation);
        // North of west at sunset, so the canyon and most runways (north-south) get light from the side and front.
        Vector2 flat = new Vector2((float)Math.Cos(angle), -0.62f).Normalized();
        SunDirection = new Vector3((float)(flat.X * h), (float)Math.Sin(elevation), (float)(flat.Y * h)).Normalized();
        Night = (float)(1 - MathUtil.Smoothstep(-0.16, -0.02, elevation));
        lamps = (float)(1 - MathUtil.Smoothstep(0.0, 0.17, elevation));

        sunLight = new Vector3(air.Sun[0], air.Sun[1], air.Sun[2]);
        skyLight = new Vector3(air.Ambient[0], air.Ambient[1], air.Ambient[2]) * 2.7f;
        // Clouds and bright ground around make real shade less blue than a clear sky alone.
        skyLight = skyLight.Lerp(Vector3.One * (skyLight.X * 0.3f + skyLight.Y * 0.5f + skyLight.Z * 0.2f), 0.45f);
        // The last minutes of sun are deep red in theory; a pilot's eyes adapt to it.
        double low = 1 - MathUtil.Smoothstep(0.0, 0.14, elevation), day = 1 - Night;
        float strength = Math.Max(sunLight.X, 0.0001f);
        sunLight = sunLight.Lerp(new Vector3(1, 0.42f, 0.17f) * strength, (float)(low * 0.75));
        skyLight += new Vector3(0.10f, 0.10f, 0.15f) * (float)(low * day);
        // Eyes open up in the shade of a valley much more than one exposure for the whole picture can.
        skyLight *= 1 + (0.45f + 0.5f * (float)(1 - MathUtil.Smoothstep(0.12, 0.6, elevation))) * (float)day;
        var table = (float[])air.Table.Clone();
        if (storm > 0)
        {
            // Light that comes through thick clouds is weak, grey and comes from everywhere.
            float s = (float)storm;
            float Grey(float r, float g, float b) => r * 0.3f + g * 0.5f + b * 0.2f;
            sunLight *= 1 - 0.80f * s;
            skyLight = skyLight.Lerp(Vector3.One * Grey(skyLight.X, skyLight.Y, skyLight.Z), s * 0.8f);
            double sumR = 0, sumG = 0, sumB = 0;
            for (int i = 0; i < table.Length; i += 4) (sumR, sumG, sumB) = (sumR + table[i], sumG + table[i + 1], sumB + table[i + 2]);
            float mean = Grey((float)sumR, (float)sumG, (float)sumB) / (table.Length / 4f);
            for (int i = 0; i < table.Length; i += 4)
            {
                float own = Grey(table[i], table[i + 1], table[i + 2]), even = Mathf.Lerp(own, mean, 0.7f) * 0.72f;
                table[i] = Mathf.Lerp(table[i], even * 0.95f, s * 0.9f);
                table[i + 1] = Mathf.Lerp(table[i + 1], even, s * 0.9f);
                table[i + 2] = Mathf.Lerp(table[i + 2], even * 1.09f, s * 0.9f);
            }
        }
        // Clouds shine back a little of the light of the towns below them.
        Vector3 dark = new Vector3(0.010f, 0.016f, 0.034f) * Night + new Vector3(0.020f, 0.021f, 0.026f) * (float)(storm * MathUtil.Smoothstep(0.20, 0.0, elevation));
        for (int i = 0; i < table.Length; i += 4)
        {
            table[i] += dark.X;
            table[i + 1] += dark.Y;
            table[i + 2] += dark.Z;
        }
        skyLight += dark * 3.0f;
        Vector3 toLight = SunDirection;
        if (Night > 0.5f)
        {
            // Moonlight from the opposite side.
            sunLight = new Vector3(0.20f, 0.25f, 0.36f) * Night;
            toLight = new Vector3(-SunDirection.X, 0.55f, -SunDirection.Z).Normalized();
            SunDirection = toLight;
        }
        var image = Image.CreateFromData(Atmosphere.Width, Atmosphere.Height, false, Image.Format.Rgbaf, Bytes(table));
        image.Convert(Image.Format.Rgbah);
        airTable = ImageTexture.CreateFromImage(image);

        float power = Math.Max(sunLight.X, Math.Max(sunLight.Y, sunLight.Z));
        sun.LightEnergy = power;
        // Godot expects light colors in sRGB.
        sun.LightColor = power > 0 ? new Color(sunLight.X / power, sunLight.Y / power, sunLight.Z / power).LinearToSrgb() : Colors.Black;
        sun.Visible = power > 0.001f;
        sun.LookAtFromPosition(toLight * 100, Vector3.Zero, Math.Abs(toLight.Y) > 0.99f ? Vector3.Right : Vector3.Up);
        float ambient = Math.Max(skyLight.X, Math.Max(skyLight.Y, skyLight.Z));
        Environment.AmbientLightColor = new Color(skyLight.X / ambient, skyLight.Y / ambient, skyLight.Z / ambient).LinearToSrgb();
        Environment.AmbientLightEnergy = ambient;
        // Like a camera: open the lens at sunset, close it at noon.
        double light = 0.35 * Luma(sunLight) * Math.Max(0.12, toLight.Y) + Luma(skyLight);
        Environment.TonemapExposure = (float)Math.Clamp(1.12 * Math.Pow(light, -0.62), 0.5, 5.5);
        skyMaterial.SetShaderParameter("night", Night);
        if (ground is not null) CastShade();
        foreach (ShaderMaterial m in materials) Apply(m);
    }

    private static double Luma(Vector3 c) => c.X * 0.25 + c.Y * 0.6 + c.Z * 0.15;

    private static byte[] Bytes(float[] values)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>Keeps the map of mountain shadows around the camera; its heights come from the world builder.</summary>
    public void Follow(Vector3 eye)
    {
        if (Math.Abs(eye.X - askedX) < ShadeMove && Math.Abs(eye.Z - askedZ) < ShadeMove) return;
        const double cell = ShadeWidth / ShadeCells;
        askedX = eye.X;
        askedZ = eye.Z;
        double x0 = Math.Floor((eye.X - ShadeWidth / 2) / cell) * cell, z0 = Math.Floor((eye.Z - ShadeWidth / 2) / cell) * cell;
        // The same map twice: with skyscrapers for shadows, without them for hiding what is behind hills.
        float[] heights = new float[ShadeCells * ShadeCells], bare = new float[ShadeCells * ShadeCells];
        int id = ++request, rows = 16, left = ShadeCells / rows;
        for (int part = 0; part < ShadeCells / rows; part++)
        {
            int from = part * rows;
            // After the nearest ground, before the far tiles.
            builder.Add(2500 + part, (world, placement) =>
            {
                for (int j = from; j < from + rows; j++)
                {
                    for (int i = 0; i < ShadeCells; i++)
                    {
                        double x = x0 + (i + 0.5) * cell, z = z0 + (j + 0.5) * cell;
                        heights[j * ShadeCells + i] = bare[j * ShadeCells + i] = (float)Math.Max(world.HeightAt(x, z), world.WaterLevelAt(x, z));
                    }
                }
                // Skyscrapers throw shadows like mountains do.
                foreach (CitySite c in world.CitiesNear(x0 + ShadeWidth / 2, z0 + ShadeWidth / 2, ShadeWidth * 0.72))
                {
                    foreach (CityBuilding b in placement.CityParts(c))
                    {
                        int row = (int)((b.Z - z0) / cell), column = (int)((b.X - x0) / cell);
                        if (!b.Tall || b.Lift > 0 || b.Width < 18 || row < from || row >= from + rows || column < 0 || column >= ShadeCells) continue;
                        heights[row * ShadeCells + column] = Math.Max(heights[row * ShadeCells + column], (float)(c.GroundY + b.Height * (b.Shape == BuildingShape.Taper ? 0.8 : 1)));
                    }
                }
                if (System.Threading.Interlocked.Decrement(ref left) == 0) Callable.From(() => Received(id, heights, bare, x0, z0)).CallDeferred();
            });
        }
    }

    /// <summary>Told about each new height map: heights, points per side, their spacing, and the corner.</summary>
    public Action<float[], int, double, double, double>? GroundMapped { get; set; }

    private void Received(int id, float[] heights, float[] bare, double x0, double z0)
    {
        if (id != request) return;
        Vector3 toward = SunDirection;
        // The long sums happen in the background; only handing over the finished picture has to wait for a frame.
        Task.Run(() =>
        {
            float[] low = Horizon.Lowest(bare, ShadeCells);
            Image shade = ShadeImage(heights, toward);
            Callable.From(() =>
            {
                if (id != request) return;
                long t = Clockwork.Start();
                GroundMapped?.Invoke(low, ShadeCells, ShadeWidth / ShadeCells, x0, z0);
                ground = heights;
                groundX = x0;
                groundZ = z0;
                if (toward == SunDirection) Show(shade);
                else CastShade();
                foreach (ShaderMaterial m in materials) Apply(m);
                Clockwork.Stop("mountain shadows", t);
            }).CallDeferred();
        });
    }

    private void CastShade() => Show(ShadeImage(ground!, SunDirection));

    private void Show(Image shade)
    {
        shadeMap = ImageTexture.CreateFromImage(shade);
        shadeArea = new Vector3((float)groundX, (float)groundZ, (float)ShadeWidth);
    }

    /// <summary>For each point, the height at which the sun clears every mountain in its way.</summary>
    private static Image ShadeImage(float[] h, Vector3 toward)
    {
        const int n = ShadeCells;
        const double cell = ShadeWidth / n;
        double flat = Math.Sqrt(toward.X * toward.X + toward.Z * toward.Z);
        var limit = new float[n * n];
        Array.Fill(limit, -1000f);
        if (flat > 0.001)
        {
            // One step toward the sun crosses exactly one row or column, so a single sweep is enough.
            double ux = toward.X / flat, uz = toward.Z / flat, major = Math.Max(Math.Abs(ux), Math.Abs(uz));
            ux /= major;
            uz /= major;
            double fall = Math.Max(toward.Y, 0.01) / flat * cell / major;
            bool byRow = Math.Abs(uz) >= Math.Abs(ux);
            int dir = (byRow ? uz : ux) > 0 ? -1 : 1, start = dir < 0 ? n - 2 : 1;
            for (int a = start; a >= 0 && a < n; a += dir)
            {
                for (int b = 0; b < n; b++)
                {
                    double s = b + (byRow ? ux : uz);
                    int s0 = (int)Math.Floor(s);
                    if (s0 < 0 || s0 + 1 >= n) continue;
                    float f = (float)(s - s0);
                    int q0 = byRow ? (a - dir) * n + s0 : s0 * n + a - dir, q1 = byRow ? q0 + 1 : q0 + n;
                    float top0 = Math.Max(h[q0], limit[q0]), top1 = Math.Max(h[q1], limit[q1]);
                    limit[byRow ? a * n + b : b * n + a] = (float)(top0 + (top1 - top0) * f - fall);
                }
            }
        }
        var data = new float[n * n * 2];
        for (int i = 0; i < h.Length; i++)
        {
            data[i * 2] = h[i];
            data[i * 2 + 1] = limit[i];
        }
        var image = Image.CreateFromData(n, n, false, Image.Format.Rgf, Bytes(data));
        // Half floats can be smoothed on every graphics chip.
        image.Convert(Image.Format.Rgh);
        return image;
    }

    /// <summary>1 in sunlight, 0 behind a mountain: for objects lit by Godot's own materials.</summary>
    public float SunVisible(Vector3 p)
    {
        if (ground is null) return 1;
        // Same test as the shader, by walking toward the sun over the height map.
        const double cell = ShadeWidth / ShadeCells;
        double clear = 40;
        for (double d = 60; d < 9000; d *= 1.25)
        {
            Vector3 q = p + SunDirection * (float)d;
            int i = (int)((q.X - groundX) / cell), j = (int)((q.Z - groundZ) / cell);
            if (i < 0 || j < 0 || i >= ShadeCells || j >= ShadeCells) break;
            clear = Math.Min(clear, q.Y - ground[j * ShadeCells + i] + 10);
        }
        return (float)MathUtil.Smoothstep(-15, 15, clear);
    }

    /// <summary>Points at another world's builder and forgets the old mountains.</summary>
    public void Reset(WorldBuilder next)
    {
        builder = next;
        request++;
        ground = null;
        askedX = double.NaN;
        shadeArea = Vector3.Zero;
        foreach (ShaderMaterial m in materials) Apply(m);
    }
}

/// <summary>Seamless noise and wave textures shared by the shaders, made once at startup.</summary>
public static class Noise
{
    private static ImageTexture? noise, waves, crowns;

    /// <summary>Four different cloudy patterns, one per channel, each covering the full 0..1 range.</summary>
    public static ImageTexture Texture => noise ??= MakeNoise(256);

    /// <summary>Treetops from above: RG = slope, B = height, A = a random value per tree. Covers 88 m.</summary>
    public static ImageTexture Crowns => crowns ??= MakeCrowns(256);

    private static ImageTexture MakeCrowns(int size)
    {
        const int cells = 10;
        var rand = Rng.Mulberry32(8123);
        var trees = new (float X, float Y, float R, float Top, float Id)[cells * cells];
        for (int i = 0; i < trees.Length; i++) trees[i] = (i % cells + 0.5f + (float)(rand() - 0.5) * 0.75f, i / cells + 0.5f + (float)(rand() - 0.5) * 0.75f, 0.58f + (float)rand() * 0.34f, 0.62f + (float)rand() * 0.38f, (float)rand());
        var height = new float[size * size];
        var id = new float[size * size];
        Parallel.For(0, size, y =>
        {
            for (int x = 0; x < size; x++)
            {
                float px = x * cells / (float)size, py = y * cells / (float)size;
                foreach (var t in trees)
                {
                    float dx = Math.Abs(px - t.X), dy = Math.Abs(py - t.Y);
                    (dx, dy) = (Math.Min(dx, cells - dx), Math.Min(dy, cells - dy));
                    // Uneven round heaps of leaves.
                    float a = Mathf.Atan2(dy, dx), r = t.R * (1 + 0.13f * Mathf.Sin(a * 5 + t.Id * 20) + 0.07f * Mathf.Sin(a * 11 + t.Id * 50)), h = t.Top * (1 - (dx * dx + dy * dy) / (r * r));
                    if (h <= height[y * size + x]) continue;
                    height[y * size + x] = h;
                    id[y * size + x] = t.Id;
                }
            }
        });
        var data = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float At(int dx, int dy) => height[(y + dy + size) % size * size + (x + dx + size) % size];
                int o = (y * size + x) * 4;
                data[o] = (byte)Math.Clamp(127.5f - (At(1, 0) - At(-1, 0)) * 420, 0, 255);
                data[o + 1] = (byte)Math.Clamp(127.5f - (At(0, 1) - At(0, -1)) * 420, 0, 255);
                data[o + 2] = (byte)(height[y * size + x] * 255);
                data[o + 3] = (byte)(id[y * size + x] * 255);
            }
        }
        return Finish(size, data);
    }

    /// <summary>Sea waves: RG = slope, B = height, A = fine noise.</summary>
    public static ImageTexture Waves => waves ??= MakeWaves(256);

    private static ImageTexture Finish(int size, byte[] data)
    {
        var image = Image.CreateFromData(size, size, false, Image.Format.Rgba8, data);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>Repeating value noise with several octaves, stretched to 0..1.</summary>
    internal static float[] Tileable(int size, int cells, int octaves, uint seed)
    {
        var result = new float[size * size];
        float amp = 1;
        for (int o = 0; o < octaves; o++, cells *= 2, amp *= 0.52f)
        {
            var rand = Rng.Mulberry32(seed + (uint)o * 101);
            var grid = new float[cells * cells];
            for (int i = 0; i < grid.Length; i++) grid[i] = (float)rand();
            for (int y = 0; y < size; y++)
            {
                double gy = y * cells / (double)size;
                int y0 = (int)gy % cells, y1 = (y0 + 1) % cells;
                float ty = (float)SettlementMath.Smooth01(gy - Math.Floor(gy));
                for (int x = 0; x < size; x++)
                {
                    double gx = x * cells / (double)size;
                    int x0 = (int)gx % cells, x1 = (x0 + 1) % cells;
                    float tx = (float)SettlementMath.Smooth01(gx - Math.Floor(gx));
                    float a = Mathf.Lerp(grid[y0 * cells + x0], grid[y0 * cells + x1], tx), b = Mathf.Lerp(grid[y1 * cells + x0], grid[y1 * cells + x1], tx);
                    result[y * size + x] += Mathf.Lerp(a, b, ty) * amp;
                }
            }
        }
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (float v in result) (lo, hi) = (Math.Min(lo, v), Math.Max(hi, v));
        for (int i = 0; i < result.Length; i++) result[i] = (result[i] - lo) / (hi - lo);
        return result;
    }

    private static ImageTexture MakeNoise(int size)
    {
        var data = new byte[size * size * 4];
        Parallel.For(0, 4, c =>
        {
            float[] v = Tileable(size, c == 3 ? 3 : 5, 6, (uint)(900 + c * 37));
            for (int i = 0; i < v.Length; i++) data[i * 4 + c] = (byte)(v[i] * 255);
        });
        return Finish(size, data);
    }

    private static ImageTexture MakeWaves(int size)
    {
        // Many small sine waves around one wind direction, sharpened at the crests.
        var rand = Rng.Mulberry32(4711);
        const int count = 70;
        var kx = new int[count];
        var ky = new int[count];
        var phase = new double[count];
        var amp = new double[count];
        for (int i = 0; i < count; i++)
        {
            double length = 2 + Math.Pow(rand(), 1.6) * 26, angle = 0.9 + (rand() + rand() + rand() - 1.5) * 1.5;
            kx[i] = (int)Math.Round(Math.Cos(angle) * length);
            ky[i] = (int)Math.Round(Math.Sin(angle) * length);
            phase[i] = rand() * Math.PI * 2;
            amp[i] = Math.Pow(Math.Max(1, Math.Sqrt(kx[i] * kx[i] + ky[i] * ky[i])), -1.25);
        }
        var height = new double[size * size];
        Parallel.For(0, size, y =>
        {
            for (int x = 0; x < size; x++)
            {
                double h = 0;
                for (int i = 0; i < count; i++) h += (1 - Math.Abs(Math.Sin(Math.PI * (kx[i] * x + ky[i] * y) / size + phase[i]))) * amp[i];
                height[y * size + x] = h;
            }
        });
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (double v in height) (lo, hi) = (Math.Min(lo, v), Math.Max(hi, v));
        for (int i = 0; i < height.Length; i++) height[i] = (height[i] - lo) / (hi - lo);
        float[] fine = Tileable(size, 24, 4, 77);
        var data = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double At(int dx, int dy) => height[(y + dy + size) % size * size + (x + dx + size) % size];
                int o = (y * size + x) * 4;
                data[o] = (byte)Math.Clamp(127.5 + (At(1, 0) - At(-1, 0)) * 900, 0, 255);
                data[o + 1] = (byte)Math.Clamp(127.5 + (At(0, 1) - At(0, -1)) * 900, 0, 255);
                data[o + 2] = (byte)(height[y * size + x] * 255);
                data[o + 3] = (byte)(fine[y * size + x] * 255);
            }
        }
        return Finish(size, data);
    }
}
