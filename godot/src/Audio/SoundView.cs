using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using SkyRacers.Core;

namespace SkyRacers;

/// <summary>What the ears of the pilot need to know about one frame.</summary>
public readonly record struct Hearing(double Throttle, bool Afterburner, double Speed, double Mach, double Density, double G, double Aoa, double Airbrake, bool Inside, bool Rolling, bool Stall, bool PullUp, bool Scraping, double Rain = 0, bool Gun = false, double Seeking = 0, bool Locked = false, bool Inbound = false);

/// <summary>Plays everything you hear. The sounds are made in the background when the game starts.</summary>
public sealed partial class SoundView : Node
{
    private static readonly string[] Buses = { "Engine", "Effects", "Warnings" };
    private readonly Dictionary<string, AudioStreamPlayer> loops = new();
    private readonly Dictionary<string, AudioStreamWav> streams = new();
    private readonly List<AudioStreamPlayer> shots = new();
    private readonly Dictionary<string, Task<float[]>> making = new();
    private readonly AudioEffectLowPassFilter engineAir = new() { CutoffHz = 9000 }, effectsAir = new() { CutoffHz = 9000 };
    /// <summary>After a very loud moment everything else sounds quieter for a while, as it does to real ears.</summary>
    private double deaf;
    private double rpm, burn, rush, muffle, pitchBase = 1, whine = 1;
    private bool lit;
    private int nextShot;

    public SoundView()
    {
        Name = "Sound";
        ProcessMode = ProcessModeEnum.Always;
        foreach (string bus in Buses)
        {
            if (AudioServer.GetBusIndex(bus) >= 0) continue;
            AudioServer.AddBus();
            AudioServer.SetBusName(AudioServer.BusCount - 1, bus);
        }
        AudioServer.AddBusEffect(AudioServer.GetBusIndex("Engine"), engineAir);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex("Effects"), effectsAir);
        // Crashes and booms never get louder than the speakers can take.
        AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -0.8f });
        foreach (var (name, (make, _)) in Synth.All) making[name] = Task.Run(make);
        for (int i = 0; i < 12; i++)
        {
            shots.Add(new AudioStreamPlayer());
            AddChild(shots[i]);
        }
        MenuItem.Sounds = used => Play(used ? "choose" : "tick", used ? 0.5f : 0.35f, bus: "Effects");
    }

    private static string BusOf(string name) => name switch
    {
        "turbine" or "roar" or "burner" or "ignite" => "Engine",
        "stall" or "pullup" or "seeking" or "locked" or "inbound" => "Warnings",
        _ => "Effects",
    };

    /// <summary>Slider levels, 0 to 1. Ears hear steps of loudness, not of power: hence the square.</summary>
    public void SetVolumes(double all, double engine, double effects, double warnings)
    {
        void Set(int bus, double v)
        {
            AudioServer.SetBusMute(bus, v < 0.005);
            AudioServer.SetBusVolumeDb(bus, Mathf.LinearToDb((float)Math.Max(0.0001, v * v)));
        }
        Set(0, all);
        Set(AudioServer.GetBusIndex("Engine"), engine);
        Set(AudioServer.GetBusIndex("Effects"), effects);
        Set(AudioServer.GetBusIndex("Warnings"), warnings);
    }

    /// <summary>Big engines sound deeper; engines that blow much air past the core howl more.</summary>
    public void SetJet(JetDefinition jet)
    {
        int engines = JetDesign.Get(jet.Id).Engines.Length;
        double each = (jet.Flight.Real?.WetThrust ?? 100000) / engines;
        pitchBase = Math.Clamp(Math.Pow(100000 / each, 0.28), 0.72, 1.3);
        whine = jet.Flight.Real?.HighBypass == true ? 1.9 : 1;
    }

    /// <summary>Plays a short sound once.</summary>
    public void Play(string name, float volume = 1, float pitch = 1, string? bus = null)
    {
        if (!streams.TryGetValue(name, out AudioStreamWav? stream)) return;
        if (name is "boom" or "explosion") deaf = Math.Max(deaf, volume);
        AudioStreamPlayer p = shots[nextShot++ % shots.Count];
        (p.Stream, p.Bus, p.VolumeDb, p.PitchScale) = (stream, bus ?? BusOf(name), Mathf.LinearToDb(Math.Max(0.0001f, volume)), pitch);
        p.Play();
    }

    private void Loop(string name, double volume, double pitch = 1)
    {
        if (!loops.TryGetValue(name, out AudioStreamPlayer? p)) return;
        bool heard = volume > 0.002;
        if (heard)
        {
            p.VolumeDb = Mathf.LinearToDb((float)(volume * (1 - 0.72 * Math.Min(1, deaf))));
            p.PitchScale = (float)Math.Clamp(pitch, 0.2, 3);
        }
        if (heard != p.Playing)
        {
            // Not always from the same point, so that two flights never start exactly alike.
            if (heard) p.Play((float)(GD.Randf() * p.Stream.GetLength()));
            else p.Stop();
        }
    }

    public static AudioStreamWav Stream(float[] v, bool loops)
    {
        var data = new byte[v.Length * 2];
        for (int i = 0; i < v.Length; i++)
        {
            short s = (short)Math.Clamp(v[i] * 32767, -32767, 32767);
            data[i * 2] = (byte)s;
            data[i * 2 + 1] = (byte)(s >> 8);
        }
        var stream = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Synth.Rate, Data = data };
        if (loops) (stream.LoopMode, stream.LoopBegin, stream.LoopEnd) = (AudioStreamWav.LoopModeEnum.Forward, 0, v.Length);
        return stream;
    }

    private void Collect()
    {
        foreach (string name in new List<string>(making.Keys))
        {
            if (!making[name].IsCompleted) continue;
            bool endless = Synth.All[name].Loops;
            if (making[name].IsCompletedSuccessfully)
            {
                streams[name] = Stream(making[name].Result, endless);
                if (endless)
                {
                    var p = new AudioStreamPlayer { Stream = streams[name], Bus = BusOf(name) };
                    loops[name] = p;
                    AddChild(p);
                }
            }
            else GD.PushError($"Sound {name}: {making[name].Exception}");
            making.Remove(name);
        }
    }

    /// <summary>Call every frame; null when no jet is flying.</summary>
    public void Refresh(Hearing? now, double dt)
    {
        if (making.Count > 0) Collect();
        deaf *= Math.Exp(-dt * 1.5);
        if (now is not { } h)
        {
            double fade = MathUtil.DampFactor(5, dt);
            rpm -= rpm * fade;
            burn -= burn * fade;
            rush -= rush * fade;
            lit = false;
            Mix(new Hearing(), 0);
            return;
        }
        rpm += (0.36 + 0.64 * Math.Clamp(h.Throttle, 0, 1) - rpm) * MathUtil.DampFactor(2.2, dt);
        burn += ((h.Afterburner ? 1 : 0) - burn) * MathUtil.DampFactor(h.Afterburner ? 7 : 3.5, dt);
        // What counts for the noise of the air is its pressure, not only how fast it goes by.
        rush += (Math.Sqrt(Math.Max(0, h.Density) / 1.225) * h.Speed / 300 - rush) * MathUtil.DampFactor(6, dt);
        if (h.Afterburner && !lit) Play("ignite", 0.8f, (float)pitchBase);
        lit = h.Afterburner;
        Mix(h, 1);
    }

    private void Mix(in Hearing h, double on)
    {
        // Faster than sound, the engines' noise stays behind: outside it fades, in the cockpit only the part that comes through the metal is left.
        double ahead = MathUtil.Smoothstep(0.99, 1.05, h.Mach), low = MathUtil.Clamp(rush, 0, 1.6), power = rpm * rpm;
        muffle += ((h.Inside ? 1 : 0) - muffle) * 0.2;
        engineAir.CutoffHz = (float)Mathf.Lerp(Mathf.Lerp(11000, 2300, (float)muffle), 1100, (float)(ahead * 0.8));
        effectsAir.CutoffHz = (float)Mathf.Lerp(12000, 5200, (float)muffle);
        double outside = 1 - muffle * 0.35;
        Loop("turbine", (0.05 + 0.16 * rpm) * whine * (1 - ahead * 0.5) * Math.Min(1, rpm * 3), (0.46 + 0.86 * rpm) * pitchBase);
        Loop("roar", 0.52 * power * outside * (1 - ahead * 0.62), (0.72 + 0.42 * rpm) * pitchBase);
        Loop("burner", 0.72 * burn * outside * (1 - ahead * 0.55), (0.92 + 0.10 * rpm) * pitchBase);
        double steep = MathUtil.Smoothstep(0.12, 0.35, Math.Abs(h.Aoa)), pull = MathUtil.Smoothstep(3, 8, Math.Abs(h.G)), barrier = MathUtil.Smoothstep(0.90, 0.99, h.Mach) * (1 - MathUtil.Smoothstep(1.0, 1.06, h.Mach));
        Loop("wind", Math.Min(0.75, 0.34 * low * low + 0.10 * pull * low + 0.22 * h.Airbrake * low), 0.62 + 0.62 * low);
        Loop("buffet", (Math.Max(steep * 0.8, pull * 0.45) + barrier * 0.7 + h.Airbrake * 0.35) * Math.Min(1, low * 1.6) * 0.55 + (h.Rolling ? Math.Min(0.28, h.Speed / 260) : 0), 0.85 + 0.3 * low);
        Loop("rain", h.Rain * (0.10 + 0.24 * Math.Min(1, low)) * (0.55 + 0.45 * muffle), 0.8 + 0.35 * low);
        Loop("hum", on * muffle * 0.055);
        Loop("cannon", h.Gun ? 0.55 : 0);
        Loop("seeking", h.Seeking > 0 && !h.Locked && !h.Inbound ? 0.16 : 0, 0.8 + 0.5 * h.Seeking);
        Loop("locked", h.Locked && !h.Inbound ? 0.13 : 0);
        Loop("inbound", h.Inbound ? 0.34 : 0);
        Loop("scrape", h.Scraping ? 0.6 : 0);
        Loop("stall", h.Stall && !h.PullUp ? 0.30 : 0);
        Loop("pullup", h.PullUp ? 0.38 : 0);
    }

    /// <summary>Silence at once, for a new world.</summary>
    public void Hush()
    {
        (rpm, burn, rush) = (0, 0, 0);
        foreach (AudioStreamPlayer p in loops.Values) p.Stop();
        foreach (AudioStreamPlayer p in shots) p.Stop();
    }
}